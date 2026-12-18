namespace EasyBI;

/// <summary>A number of fields, between two limits.</summary>
/// <param name="Min">The fewest fields.</param>
/// <param name="Max">The most fields; null without limit.</param>
public sealed record FieldCount(int Min = 0, int? Max = null)
{
    public static FieldCount None { get; } = new(0, 0);

    public static FieldCount AtLeast(int count) => new(count);

    public static FieldCount AtMost(int count) => new(0, count);

    public static FieldCount Exactly(int count) => new(count, count);

    public bool Includes(int count) => count >= Min && !(count > Max);
}

/// <summary>What a visual shows besides the fields of a model.</summary>
public enum VisualContent { Text, Image, Variable }

/// <summary>
/// What a visual must be, described as data rather than code, so that every client checks it the same way: which
/// visuals an option applies to (<see cref="RendererOption.AppliesTo"/>), what a type requires
/// (<see cref="VisualRule"/>). A visual matches when it meets everything the condition says; what is null is not checked.
/// </summary>
public sealed record VisualCondition
{
    /// <summary>The visual is of one of these types.</summary>
    public IReadOnlyList<VisualType>? Types { get; init; }

    /// <summary>The number of fields on the axis.</summary>
    public FieldCount? Axis { get; init; }

    /// <summary>The number of fields in the legend.</summary>
    public FieldCount? Legend { get; init; }

    /// <summary>The number of measures.</summary>
    public FieldCount? Values { get; init; }

    /// <summary>The number of fields of the axis, the legend and the values together.</summary>
    public FieldCount? Fields { get; init; }

    /// <summary>The visual keeps at most this many items when it has a Top N; one without a Top N matches.</summary>
    public int? MaxTop { get; init; }

    /// <summary>The visual has this content.</summary>
    public VisualContent? Content { get; init; }

    /// <summary>The visuals drawn on two axes: bars, stacked bars, lines, areas and points.</summary>
    public static VisualCondition Cartesian { get; } = new() { Types = [.. VisualType.BuiltIn.Where(t => t.IsCartesian())] };

    public static VisualCondition OfType(params VisualType[] types) => new() { Types = types };

    public bool Matches(VisualDefinition visual)
    {
        var (axis, legend, values) = (visual.Axis.Count, visual.Legend is null ? 0 : 1, visual.Values.Count);
        return Types?.Contains(visual.Type) != false
            && Axis?.Includes(axis) != false
            && Legend?.Includes(legend) != false
            && Values?.Includes(values) != false
            && Fields?.Includes(axis + legend + values) != false
            && !(visual.Top > MaxTop)
            && Content switch
            {
                VisualContent.Text => visual.Text is not null,
                VisualContent.Image => visual.Image is not null,
                VisualContent.Variable => !string.IsNullOrEmpty(visual.Variable),
                _ => true,
            };
    }
}

/// <summary>A rule of a visual type: what its visuals must be, and what the end user is told otherwise.</summary>
/// <param name="Requires">What the visual must be to be drawn.</param>
/// <param name="Message">Shown instead of the visual when it is not.</param>
public sealed record VisualRule(VisualCondition Requires, LocalizedText Message);
