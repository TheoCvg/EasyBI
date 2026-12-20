using EasyBI.Resources;

namespace EasyBI;

/// <summary>
/// The measures of a query whose formula reads several models (<c>[Amount] / [budgets.Amount]</c>). Each value they read is asked to its own
/// model, under the filters that model gets, and the formula is computed from these values: for a group, for a total, over periods put together.
/// </summary>
/// <param name="own">The model of the query.</param>
/// <param name="calculations">The measures of the report that the query brings, those of the other models with their name in front.</param>
/// <param name="models">The model of the query and those related to it.</param>
internal sealed class MixedMeasures(string own, IReadOnlyList<CalculatedMeasure> calculations, IReadOnlyList<ModelMetadata> models)
{
    private readonly Dictionary<(string Model, string Name, bool IsDeclared), bool> _known = [];

    /// <summary>The values that a measure is computed from, by their place among those asked, and its formula over them; none for a value as it is.</summary>
    public sealed record Mix(IReadOnlyList<int> Values, string? Formula);

    /// <summary>Those of a query; null when every formula only reads its own model.</summary>
    public static MixedMeasures? Of(string own, IReadOnlyList<CalculatedMeasure>? calculations, Func<IEnumerable<ModelMetadata>> models) =>
        calculations is not { Count: > 0 } || !calculations.Any(c => MeasureFormula.References(c.Formula).Any(r => r.Contains('.'))) ? null
        : new MixedMeasures(own, calculations, [.. models()]) is var mixed && calculations.Any(c => mixed.IsMixed(c.Name)) ? mixed : null;

    /// <summary>Whether a measure, as the query names it, reads another model than its own, maybe through others.</summary>
    public bool IsMixed(string measure)
    {
        var (model, name) = Locate(own, measure);
        return IsMixed(model, name, isDeclared: false);
    }

    /// <summary>The query of the values its measures are computed from, and how each measure is.</summary>
    public (AnalyticQuery Query, IReadOnlyList<Mix> Measures) Separate(AnalyticQuery query)
    {
        var values = new List<MeasureRef>();
        var parts = new List<CalculatedMeasure>();
        var mixes = query.Measures.Select(measure =>
        {
            if (!IsMixed(measure.Measure)) return new Mix([IndexOf(measure)], null);
            var (model, name) = Locate(own, measure.Measure);
            var used = new List<int>();
            return new Mix(used, Expand(model, name, isDeclared: false, used, []));
        }).ToArray();
        // The others stay: a value may be one of them
        return (query with { Measures = values, Calculations = [.. calculations.Where(c => !IsMixed(c.Name)), .. parts] }, mixes);

        int IndexOf(MeasureRef value)
        {
            if (values.FindIndex(v => v.Key == value.Key) is var known and >= 0) return known;
            values.Add(value);
            return values.Count - 1;
        }

        // The formula with the place of each of its values, "[0] / [1]", those of the mixed measures it uses included
        string Expand(string model, string name, bool isDeclared, List<int> used, IReadOnlyList<(string, string, bool)> path)
        {
            if (path.Contains((model, name, isDeclared))) throw new VisualQueryException(Strings.Format(Strings.FormulaCycle, string.Join(" → ", path.Select(p => p.Item2).Append(name))));
            var (formula, isReport) = FormulaOf(model, name, isDeclared)!.Value;
            return MeasureFormula.ReplaceValues(formula, (field, text) =>
            {
                MeasureRef value;
                if (field is not null)
                {
                    var (owner, read) = Locate(model, field);
                    // Under its own name, a redefinition reads the measure of the model
                    var reads = isReport && (owner, read) == (model, name);
                    if (IsMixed(owner, read, reads)) return "(" + Expand(owner, read, reads, used, [.. path, (model, name, isDeclared)]) + ")";
                    value = new(RelatedSemanticModel.NameIn(own, owner, read));
                }
                else
                {
                    // An aggregation reads the rows of one model: a measure there
                    var owners = MeasureFormula.References(text).Select(r => Locate(model, r).Model).Distinct().ToArray();
                    if (owners.Length > 1) throw new VisualQueryException(Strings.Format(Strings.FormulaSeveralModels, text));
                    var owner = owners.FirstOrDefault() ?? model;
                    var part = MeasureFormula.Rename(text, r => Locate(model, r).Name);
                    var known = parts.FirstOrDefault(p => p.Model == owner && p.Formula == part);
                    if (known is null) parts.Add(known = new() { Name = RelatedSemanticModel.NameIn(own, owner, $"\u0001part{parts.Count}"), Model = owner, Formula = part });
                    value = new(known.Name);
                }
                var index = IndexOf(value);
                if (!used.Contains(index)) used.Add(index);
                return $"[{used.IndexOf(index)}]";
            });
        }
    }

    private bool IsMixed(string model, string name, bool isDeclared)
    {
        var key = (model, name, isDeclared);
        if (_known.TryGetValue(key, out var known)) return known;
        // A loop is none by itself
        _known[key] = false;
        if (FormulaOf(model, name, isDeclared) is not { } found) return false;
        var values = MeasureFormula.MeasuresOf(found.Formula);
        return _known[key] = MeasureFormula.References(found.Formula).Any(reference =>
        {
            var (owner, read) = Locate(model, reference);
            return owner != model || values.Contains(reference) && IsMixed(owner, read, found.IsReport && read == name);
        });
    }

    // What computes a measure: the report, unless it only renames the one of the model (isDeclared: the model in any case)
    private (string Formula, bool IsReport)? FormulaOf(string model, string name, bool isDeclared)
    {
        var declared = models.FirstOrDefault(m => m.Name == model)?.Fields.FirstOrDefault(f => f.Name == name);
        if (!isDeclared && Find(model, name) is { } measure && (declared is null || !MeasureFormula.IsOnly(measure.Formula, name))) return (measure.Formula, true);
        return declared?.Formula is { } formula ? (formula, false) : null;
    }

    private CalculatedMeasure? Find(string model, string name) => calculations.FirstOrDefault(c => c.Model == model && c.Name == RelatedSemanticModel.NameIn(own, model, name));

    private (string Model, string Name) Locate(string model, string name) =>
        RelatedSemanticModel.Locate(model, name, models.Select(m => m.Name), n => Find(model, n) is not null || models.FirstOrDefault(m => m.Name == model)?.Fields.Any(f => f.Name == n) == true);
}
