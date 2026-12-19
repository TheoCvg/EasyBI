using EasyBI.Resources;

namespace EasyBI;

/// <summary>
/// The visual types and their definitions (<see cref="VisualTypeDefinition"/>), in the order of the designer's gallery:
/// EasyBI's, then those an application <see cref="Add"/>s. A type it does not know (from a report written by another
/// application) gets a definition with the default rules.
/// </summary>
public sealed class VisualTypeCatalog
{
    private readonly List<VisualTypeDefinition> _definitions;
    private readonly bool _isReadOnly;

    /// <summary>A catalog of EasyBI's types, to which an application adds its own.</summary>
    public VisualTypeCatalog() : this(BuiltIn(), isReadOnly: false)
    {
    }

    private VisualTypeCatalog(IEnumerable<VisualTypeDefinition> definitions, bool isReadOnly)
    {
        _definitions = [.. definitions];
        _isReadOnly = isReadOnly;
    }

    /// <summary>
    /// A catalog of these types only, such as those a server sends (<see cref="DataSerializer.DeserializeVisualTypes"/>).
    /// </summary>
    /// <exception cref="ArgumentException">A type is there twice.</exception>
    public static VisualTypeCatalog From(IEnumerable<VisualTypeDefinition> definitions)
    {
        var catalog = new VisualTypeCatalog(definitions, isReadOnly: false);
        if (catalog._definitions.GroupBy(d => d.Type).FirstOrDefault(g => g.Count() > 1) is { } twice)
            throw new ArgumentException($"The visual type '{twice.Key}' is declared twice.", nameof(definitions));
        return catalog;
    }

    /// <summary>EasyBI's own types, read-only: what is used without an application's catalog.</summary>
    public static VisualTypeCatalog Default { get; } = new(BuiltIn(), isReadOnly: true);

    public IReadOnlyList<VisualTypeDefinition> Definitions => _definitions;

    public bool Contains(VisualType type) => _definitions.Any(d => d.Type == type);

    public VisualTypeDefinition Get(VisualType type) => _definitions.Find(d => d.Type == type) ?? new(type, type.Id);

    /// <summary>
    /// Declares a type of the application. Its id has a prefix, such as <c>company.treemap</c>, so that it never takes
    /// the name of a type EasyBI adds later.
    /// </summary>
    /// <exception cref="ArgumentException">The id has no prefix.</exception>
    /// <exception cref="InvalidOperationException">The type is already declared (<see cref="Replace"/> changes it).</exception>
    public VisualTypeCatalog Add(VisualTypeDefinition definition)
    {
        ThrowIfReadOnly();
        var id = definition.Type.Id;
        if (id.IndexOf('.') is <= 0 || id.EndsWith('.'))
            throw new ArgumentException($"The id of a visual type declared by an application has a prefix, such as 'company.{id}': '{id}' has none.", nameof(definition));
        if (Contains(definition.Type)) throw new InvalidOperationException($"The visual type '{id}' is already declared: replace its definition instead.");
        _definitions.Add(definition);
        return this;
    }

    /// <summary>Changes the definition of a type, EasyBI's or the application's (its name, its section, its rules...).</summary>
    /// <exception cref="InvalidOperationException">The catalog does not have the type.</exception>
    public VisualTypeCatalog Replace(VisualTypeDefinition definition)
    {
        ThrowIfReadOnly();
        var index = _definitions.FindIndex(d => d.Type == definition.Type);
        if (index < 0) throw new InvalidOperationException($"The visual type '{definition.Type}' is not declared: add it instead.");
        _definitions[index] = definition;
        return this;
    }

    /// <summary>
    /// Takes a type out of the designer's gallery (its <see cref="VisualTypeDefinition.Group"/> becomes null): the end
    /// user no longer picks it, the visuals of this type still show.
    /// </summary>
    public VisualTypeCatalog Hide(VisualType type) => Replace(Get(type) with { Group = null });

    private void ThrowIfReadOnly()
    {
        if (_isReadOnly) throw new InvalidOperationException("The default catalog cannot change: change the catalog of the application (EasyBIContext.VisualTypes).");
    }

    private static IEnumerable<VisualTypeDefinition> BuiltIn()
    {
        var category = new VisualWell { MinFields = 1, MaxFields = 1, Caption = Text(nameof(Strings.WellCategory)) };
        var value = new VisualWell { MinFields = 1, MaxFields = 1, Caption = Text(nameof(Strings.WellValue)) };
        var rows = new VisualWell { MaxFields = 3, Caption = Text(nameof(Strings.WellRows)) };

        yield return Chart(VisualType.Bar, nameof(Strings.VisualTypeBar), VisualTypeGroup.Comparison);
        yield return Chart(VisualType.StackedBar, nameof(Strings.VisualTypeStackedBar), VisualTypeGroup.Comparison);
        yield return Chart(VisualType.Scatter, nameof(Strings.VisualTypeScatter), VisualTypeGroup.Comparison) with
        {
            Axis = new() { MaxFields = 3, Caption = Text(nameof(Strings.WellDetail)) },
            Values = new() { MinFields = 1, Caption = Text(nameof(Strings.WellY)) },
            X = new() { MaxFields = 1 },
            Size = new() { MaxFields = 1 },
        };
        yield return Chart(VisualType.Line, nameof(Strings.VisualTypeLine), VisualTypeGroup.Trend);
        yield return Chart(VisualType.Area, nameof(Strings.VisualTypeArea), VisualTypeGroup.Trend);
        foreach (var (type, caption) in new (VisualType, string)[]
                 {
                     (VisualType.Pie, nameof(Strings.VisualTypePie)),
                     (VisualType.Donut, nameof(Strings.VisualTypeDonut)),
                 })
        {
            yield return Chart(type, caption, VisualTypeGroup.Composition) with
            {
                Axis = category,
                Legend = VisualWell.Unused,
                Values = value,
                Rules = [new(new() { Axis = FieldCount.Exactly(1), Legend = FieldCount.None, Values = FieldCount.Exactly(1) }, Text(nameof(Strings.ValidationPie)))],
            };
        }
        yield return Chart(VisualType.Waterfall, nameof(Strings.VisualTypeWaterfall), VisualTypeGroup.Composition) with
        {
            Axis = new() { MinFields = 1, MaxFields = 3 },
            Legend = VisualWell.Unused,
            Values = value,
            Rules = [new(new() { Axis = FieldCount.AtLeast(1), Legend = FieldCount.None, Values = FieldCount.Exactly(1) }, Text(nameof(Strings.ValidationWaterfall)))],
        };
        yield return new(VisualType.Kpi, Text(nameof(Strings.VisualTypeKpi)))
        {
            Group = VisualTypeGroup.IndicatorsAndTables,
            Axis = VisualWell.Unused,
            Legend = VisualWell.Unused,
            Format = FormatTarget.Kpi,
            Rules = [new(new() { Axis = FieldCount.None, Legend = FieldCount.None }, Text(nameof(Strings.ValidationKpi)))],
        };
        yield return new(VisualType.Gauge, Text(nameof(Strings.VisualTypeGauge)))
        {
            Group = VisualTypeGroup.IndicatorsAndTables,
            Axis = VisualWell.Unused,
            Legend = VisualWell.Unused,
            Values = value,
            Format = FormatTarget.Kpi,
            Rules = [new(new() { Axis = FieldCount.None, Legend = FieldCount.None, Values = FieldCount.Exactly(1) }, Text(nameof(Strings.ValidationGauge)))],
        };
        yield return new(VisualType.Table, Text(nameof(Strings.VisualTypeTable)))
        {
            Group = VisualTypeGroup.IndicatorsAndTables,
            Axis = rows with { MaxFields = 8 },
            Legend = VisualWell.Unused,
            Values = new(),
            Format = FormatTarget.Grid,
            Rules = [new(new() { Fields = FieldCount.AtLeast(1) }, Text(nameof(Strings.ValidationEmptyTable)))],
        };
        yield return new(VisualType.Matrix, Text(nameof(Strings.VisualTypeMatrix)))
        {
            Group = VisualTypeGroup.IndicatorsAndTables,
            Axis = rows with { MaxFields = 7 },
            Legend = new() { MaxFields = 1, Caption = Text(nameof(Strings.WellColumns)) },
            Format = FormatTarget.Grid,
        };
        // Content: written in the dashboard, not built from fields
        yield return Content(VisualType.Text, nameof(Strings.VisualTypeText));
        yield return Content(VisualType.Image, nameof(Strings.VisualTypeImage)) with
        {
            Rules = [new(new() { Content = VisualContent.Image }, Text(nameof(Strings.ValidationNoImage)))],
        };
        yield return Content(VisualType.Variable, nameof(Strings.VisualTypeVariable)) with
        {
            Rules = [new(new() { Content = VisualContent.Variable }, Text(nameof(Strings.ValidationNoVariable)))],
        };
    }

    private static LocalizedText Text(string key) => Strings.Localized(key);

    private static VisualTypeDefinition Chart(VisualType type, string caption, VisualTypeGroup group) =>
        new(type, Text(caption)) { Group = group, HasTooltips = true };

    private static VisualTypeDefinition Content(VisualType type, string caption) =>
        new(type, Text(caption)) { Axis = VisualWell.Unused, Legend = VisualWell.Unused, Values = VisualWell.Unused };
}
