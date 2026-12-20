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
            var formula = FormulaOf(model, name, isDeclared)!;
            return MeasureFormula.ReplaceValues(formula, (field, text) =>
            {
                MeasureRef value;
                if (field is not null)
                {
                    var (owner, read) = Locate(model, field);
                    // Under its own name, a redefinition reads the measure of the model; through others too
                    var reads = IsDeclared(owner, read) && ((owner, read) == (model, name) || path.Any(p => (p.Item1, p.Item2) == (owner, read)));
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
        if (_known.TryGetValue((model, name, isDeclared), out var known)) return known;
        // Every measure it uses, once each: a loop is none by itself
        var (seen, pending) = (new HashSet<(string, string, bool)>(), new Queue<(string Model, string Name, bool IsDeclared)>([(model, name, isDeclared)]));
        var isMixed = false;
        while (!isMixed && pending.Count > 0)
        {
            var next = pending.Dequeue();
            if (!seen.Add(next) || FormulaOf(next.Model, next.Name, next.IsDeclared) is not { } formula) continue;
            isMixed = MeasureFormula.References(formula).Any(r => Locate(next.Model, r).Model != next.Model);
            foreach (var read in MeasureFormula.MeasuresOf(formula)) pending.Enqueue((next.Model, read, read == next.Name));
        }
        return _known[(model, name, isDeclared)] = isMixed;
    }

    private bool IsDeclared(string model, string name) => models.FirstOrDefault(m => m.Name == model)?.Fields.Any(f => f.Name == name) == true;

    // What computes a measure: the report, unless it only renames the one of the model (isDeclared: the model in any case)
    private string? FormulaOf(string model, string name, bool isDeclared)
    {
        var declared = models.FirstOrDefault(m => m.Name == model)?.Fields.FirstOrDefault(f => f.Name == name);
        return !isDeclared && Find(model, name) is { } measure && (declared is null || !MeasureFormula.IsOnly(measure.Formula, name)) ? measure.Formula : declared?.Formula;
    }

    private CalculatedMeasure? Find(string model, string name) => calculations.FirstOrDefault(c => c.Model == model && c.Name == RelatedSemanticModel.NameIn(own, model, name));

    private (string Model, string Name) Locate(string model, string name) =>
        RelatedSemanticModel.Locate(model, name, models.Select(m => m.Name), n => Find(model, n) is not null || IsDeclared(model, n));
}
