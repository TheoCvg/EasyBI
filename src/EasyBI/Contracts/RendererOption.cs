using System.Globalization;

namespace EasyBI;

public enum RendererOptionKind
{
    /// <summary>On or off (a check box); the value is a <see cref="bool"/>.</summary>
    Toggle,

    /// <summary>One of <see cref="RendererOption.Choices"/> (a list); the value is the choice's <see cref="string"/>.</summary>
    Choice,

    /// <summary>A number; the value is a <see cref="double"/>.</summary>
    Number,

    /// <summary>A text (a text box); the value is a <see cref="string"/>.</summary>
    Text,
}

/// <summary>A value offered by a <see cref="RendererOptionKind.Choice"/> option.</summary>
/// <param name="Value">Value stored in the report: keep it stable.</param>
/// <param name="Label">Text shown to the end user.</param>
public sealed record RendererChoice(string Value, LocalizedText Label);

/// <summary>
/// A setting a renderer offers to the end user, such as a scroll bar under the chart. The renderer declares it in
/// <see cref="RendererCapabilities.Options"/>; the designer shows it and saves its value with the visual, the renderer
/// reads the value when it draws (<c>visual.GetRendererOption&lt;bool&gt;(Name, "scrollable")</c>). It is plain data, which
/// travels as JSON (<see cref="DataSerializer"/>).
/// </summary>
/// <param name="Key">Identifier of the option, stored in the report: keep it stable.</param>
/// <param name="Kind">How the designer edits it, and the type of its value.</param>
/// <param name="Label">Text shown to the end user.</param>
public sealed record RendererOption(string Key, RendererOptionKind Kind, LocalizedText Label)
{
    private readonly object? _default;

    /// <summary>Longer explanation (tooltip); null for none.</summary>
    public LocalizedText? Description { get; init; }

    /// <summary>Value used while the user has not set one: a bool, a choice's value, a double or a text, by <see cref="Kind"/>.</summary>
    public object? Default
    {
        get => _default;
        // A number is always a double, whatever the type it is written with, in code or in JSON
        init => _default = value is IConvertible number and not (bool or string) ? number.ToDouble(CultureInfo.InvariantCulture) : value;
    }

    public IReadOnlyList<RendererChoice> Choices { get; init; } = [];

    public double? Minimum { get; init; }

    public double? Maximum { get; init; }

    /// <summary>Visuals the option applies to (<see cref="VisualCondition.Cartesian"/>...); null for every visual the renderer draws.</summary>
    public VisualCondition? AppliesTo { get; init; }

    public static RendererOption Toggle(string key, LocalizedText label, bool @default = false, VisualCondition? appliesTo = null) =>
        new(key, RendererOptionKind.Toggle, label) { Default = @default, AppliesTo = appliesTo };

    public static RendererOption Choice(string key, LocalizedText label, IReadOnlyList<RendererChoice> choices, string? @default = null,
        VisualCondition? appliesTo = null) =>
        new(key, RendererOptionKind.Choice, label) { Choices = choices, Default = @default ?? choices.FirstOrDefault()?.Value, AppliesTo = appliesTo };

    public static RendererOption Number(string key, LocalizedText label, double @default, double? minimum = null, double? maximum = null,
        VisualCondition? appliesTo = null) =>
        new(key, RendererOptionKind.Number, label) { Default = @default, Minimum = minimum, Maximum = maximum, AppliesTo = appliesTo };

    public static RendererOption Text(string key, LocalizedText label, string @default = "", VisualCondition? appliesTo = null) =>
        new(key, RendererOptionKind.Text, label) { Default = @default, AppliesTo = appliesTo };
}
