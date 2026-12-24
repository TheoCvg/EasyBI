using System.Text.Json;
using System.Text.Json.Serialization;

namespace EasyBI;

/// <summary>
/// The look of a whole report, like Power BI's report themes: its colors, its font and the default look of its visuals. A report holds
/// its theme (<see cref="ReportDefinition.Theme"/>), so that it looks the same in every application; what the theme leaves out is the
/// application's. It is also a file of its own (<see cref="ReportSerializer.SerializeTheme"/>).
/// </summary>
/// <remarks>What a visual chooses comes first, then <see cref="Types"/>, then <see cref="Visuals"/>, then the application.</remarks>
public sealed record ReportTheme
{
    /// <summary>The size of the plain texts of a visual when nothing says otherwise; the other texts keep their proportion to it.</summary>
    public const double DefaultFontSize = 12;

    /// <summary>The entry of the <see cref="ReportThemeCatalog"/> the theme comes from; empty for one the end user customized.</summary>
    public string Id
    {
        get => _id;
        // A file may say null
        init => _id = value ?? "";
    }

    private readonly string _id = "";

    /// <summary>What the end user reads; null for a theme without a name.</summary>
    public LocalizedText? Name { get; init; }

    /// <summary>The colors, over a light application; over a dark one too unless <see cref="Dark"/> gives others.</summary>
    public ReportThemeColors? Colors { get; init; }

    /// <summary>
    /// The colors over a dark application. The palette and the colors of good, warning and bad values it leaves out are those of
    /// <see cref="Colors"/>; the texts, grid lines and backgrounds it leaves out are the application's.
    /// </summary>
    public ReportThemeColors? Dark { get; init; }

    /// <summary>The font of the visuals; null for the application's.</summary>
    public ReportThemeFont? Font { get; init; }

    /// <summary>The default look of every visual showing data. Texts, images and variables only take that of their type.</summary>
    public VisualFormat? Visuals { get; init; }

    /// <summary>The default look of a type of visual, by its id (<c>Bar</c>, <c>Kpi</c>, <c>Text</c>), over <see cref="Visuals"/>.</summary>
    public IReadOnlyDictionary<string, VisualFormat>? Types { get; init; }

    /// <summary>The look a visual of a type has without choosing anything; null for none.</summary>
    public VisualFormat? DefaultsOf(VisualType type)
    {
        var common = type.IsContent() ? null : Visuals;
        var own = Types?.FirstOrDefault(t => string.Equals(t.Key, type.Id, StringComparison.OrdinalIgnoreCase)).Value;
        return own is null ? common : own.Over(common);
    }

    /// <summary>The visual with the look it has in the report: what it does not choose is the theme's.</summary>
    public VisualDefinition Apply(VisualDefinition visual) =>
        DefaultsOf(visual.Type) is not { } defaults ? visual : visual with { Format = visual.Format is { } format ? format.Over(defaults) : defaults };

    /// <summary>The colors and the font visuals are drawn with, in an application whose own are <paramref name="application"/>.</summary>
    /// <param name="application">What the theme leaves out.</param>
    /// <param name="isDark">Whether the application is dark (<see cref="Dark"/>).</param>
    public BiTheme Over(BiTheme application, bool isDark)
    {
        var own = isDark && Dark is { } dark ? dark : Colors;
        var palette = Readable(own?.Palette) ?? Readable(Colors?.Palette) ?? application.Palette;
        var (background, text) = (Readable(own?.VisualBackground), Readable(own?.Text));
        var hasSurface = HasSurface(isDark);
        var surface = background ?? application.Background ?? "#FFFFFF";
        // A text that reads on the background of the theme, whatever the application's
        var foreground = text ?? (background is null ? application.Foreground : BiTheme.TextOn(background));
        return application with
        {
            Palette = palette,
            Background = background ?? application.Background,
            Foreground = foreground,
            MutedForeground = Readable(own?.MutedText) ?? (hasSurface ? ValueStyler.Mix(surface, foreground, 0.65) : application.MutedForeground),
            GridLine = Readable(own?.GridLine) ?? (hasSurface ? ValueStyler.Mix(surface, foreground, 0.15) : application.GridLine),
            Success = Readable(own?.Success) ?? Readable(Colors?.Success) ?? application.Success,
            Warning = Readable(own?.Warning) ?? Readable(Colors?.Warning) ?? application.Warning,
            Error = Readable(own?.Error) ?? Readable(Colors?.Error) ?? application.Error,
            FontFamily = string.IsNullOrWhiteSpace(Font?.Family) ? application.FontFamily : Font!.Family,
            FontSize = Font?.Size is { } size ? Compat.Clamp(size, 6, 48) : application.FontSize,
        };
    }

    /// <summary>Whether the theme says what visuals are drawn on, or in which color they are written: their surfaces are then its own.</summary>
    /// <param name="isDark">Whether the application is dark (<see cref="Dark"/>).</param>
    public bool HasSurface(bool isDark)
    {
        var own = isDark && Dark is { } dark ? dark : Colors;
        return (Readable(own?.VisualBackground) ?? Readable(own?.Text)) is not null;
    }

    /// <summary>What the page is drawn on, as <c>#RRGGBB</c>; null for the application's background.</summary>
    /// <param name="isDark">Whether the application is dark (<see cref="Dark"/>).</param>
    public string? PageBackground(bool isDark) => Readable((isDark && Dark is { } dark ? dark : Colors)?.PageBackground);

    /// <summary>Whether two themes say the same, whatever the instances they are made of.</summary>
    public static bool AreSame(ReportTheme? one, ReportTheme? other) =>
        ReferenceEquals(one, other)
        || one is not null && other is not null && JsonSerializer.Serialize(one, ReportSerializer.Options) == JsonSerializer.Serialize(other, ReportSerializer.Options);

    // A theme may be written by hand: a color that cannot be read is left out
    private static string? Readable(string? color) => color is not null && ValueStyler.IsHex(color) ? color : null;

    private static IReadOnlyList<string>? Readable(IReadOnlyList<string>? palette) =>
        palette?.Select(c => Readable(c)).OfType<string>().ToArray() is { Length: > 0 } colors ? colors : null;
}

/// <summary>The colors of a <see cref="ReportTheme"/>, as <c>#RRGGBB</c>. What is null is the application's.</summary>
public sealed record ReportThemeColors
{
    /// <summary>The colors of the series, in order; the first one is also the accent. They start again after the last one.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Palette { get; init; }

    /// <summary>Good values of conditional formats.</summary>
    public string? Success { get; init; }

    /// <summary>Values to watch.</summary>
    public string? Warning { get; init; }

    /// <summary>Bad values.</summary>
    public string? Error { get; init; }

    /// <summary>Titles, legends, figures; null for one that reads on <see cref="VisualBackground"/>, when there is one.</summary>
    public string? Text { get; init; }

    /// <summary>Axis labels, captions, headers.</summary>
    public string? MutedText { get; init; }

    /// <summary>Grid lines of charts and tables.</summary>
    public string? GridLine { get; init; }

    /// <summary>Behind the visuals.</summary>
    public string? PageBackground { get; init; }

    /// <summary>What visuals are drawn on.</summary>
    public string? VisualBackground { get; init; }
}

/// <summary>The font of a <see cref="ReportTheme"/>.</summary>
public sealed record ReportThemeFont
{
    /// <summary>Its name, or several separated by commas: the first one installed is used (<c>Segoe UI, Arial</c>).</summary>
    public string? Family { get; init; }

    /// <summary>
    /// The size of plain texts (<see cref="ReportTheme.DefaultFontSize"/> by default), in device-independent pixels: titles, axis titles and figures
    /// follow in proportion, unless a format gives their size.
    /// </summary>
    public double? Size { get; init; }
}
