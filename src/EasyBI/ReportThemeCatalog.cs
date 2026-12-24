using EasyBI.Resources;

namespace EasyBI;

/// <summary>
/// The themes the end user picks for a report. EasyBI's come first; an application adds its own, in C# or from a file
/// (<c>catalog.Add(ReportSerializer.DeserializeTheme(json))</c>), changes or removes EasyBI's. A report keeps the whole theme it was given: when an
/// entry changes, <see cref="UpdateOf"/> tells the reports that have the former one.
/// </summary>
public sealed class ReportThemeCatalog
{
    private readonly List<ReportTheme> _themes;

    public ReportThemeCatalog() => _themes =
    [
        // Palettes checked for contrast and for the common color blindnesses, on both backgrounds
        Theme(ReportThemeIds.Ocean, nameof(Strings.ThemeOcean),
            ["#007FA8", "#B08A1E", "#A8478A", "#E0803A", "#3B5FC0", "#2A9D74"], "#F1F7FA", "#FFFFFF", "#12303D",
            ["#2A97BF", "#B08A1E", "#C05FA5", "#D9773A", "#6C86E0", "#2F9E78"], "#0E1B22", "#15262F", "#E3EEF3"),
        Theme(ReportThemeIds.Forest, nameof(Strings.ThemeForest),
            ["#2F7D4F", "#6A4FB0", "#C2542F", "#3F74B5", "#D08A1E", "#A8478A"], "#F4F7F1", "#FFFFFF", "#1F3327",
            ["#3E9A64", "#8B74D8", "#D5694A", "#5588CC", "#C98A25", "#BE5CA0"], "#131A15", "#1C261F", "#E6EEE7"),
        Theme(ReportThemeIds.Sunset, nameof(Strings.ThemeSunset),
            ["#C8452F", "#3F6FB8", "#2E9478", "#8A4BA8", "#D18A1C", "#D1568C"], "#FCF6F1", "#FFFFFF", "#3B2420",
            ["#DB5F49", "#5585D0", "#2E9A7D", "#A266C2", "#BF8022", "#DB689B"], "#1E1619", "#2A2024", "#F3E9E6"),
        Theme(ReportThemeIds.ColorBlind, nameof(Strings.ThemeColorBlind),
            ["#0072B2", "#E69F00", "#CC79A7", "#D55E00", "#56B4E9", "#009E73"], null, null, null,
            ["#2A8FD0", "#C98A00", "#CC79A7", "#D9661A", "#4FA3DA", "#1E9E78"], null, null, null,
            // Blue and orange rather than green and red
            ("#0072B2", "#8A5F00", "#B84F00"), ("#56B4E9", "#E69F00", "#F08A4B")),
    ];

    private ReportThemeCatalog(List<ReportTheme> themes) => _themes = themes;

    /// <summary>The catalog of the application, used unless a context is given another one: add your themes to it at startup.</summary>
    public static ReportThemeCatalog Default { get; } = new();

    /// <summary>A catalog of these themes only.</summary>
    /// <exception cref="ArgumentException">A theme has no id, or an id is there twice.</exception>
    public static ReportThemeCatalog From(IEnumerable<ReportTheme> themes)
    {
        var catalog = new ReportThemeCatalog([]);
        foreach (var theme in themes)
        {
            if (string.IsNullOrWhiteSpace(theme.Id)) throw new ArgumentException("A theme of a catalog needs an id.", nameof(themes));
            if (catalog.Find(theme.Id) is not null) throw new ArgumentException($"The theme '{theme.Id}' is declared twice.", nameof(themes));
            catalog._themes.Add(theme);
        }
        return catalog;
    }

    public IReadOnlyList<ReportTheme> Themes => _themes;

    public ReportTheme? Find(string id) => _themes.Find(t => t.Id == id);

    /// <summary>Adds a theme of the application.</summary>
    /// <exception cref="ArgumentException">Its id has no prefix (<c>acme.brand</c>).</exception>
    /// <exception cref="InvalidOperationException">Its id is already declared: use <see cref="Replace"/>.</exception>
    public ReportThemeCatalog Add(ReportTheme theme)
    {
        if (theme.Id.IndexOf('.') <= 0 || theme.Id.EndsWith(".", StringComparison.Ordinal))
            throw new ArgumentException($"The id of a theme declared by an application has a prefix, such as 'company.brand': '{theme.Id}' has none.", nameof(theme));
        if (Find(theme.Id) is not null) throw new InvalidOperationException($"The theme '{theme.Id}' is already declared: replace it instead.");
        _themes.Add(theme);
        return this;
    }

    /// <summary>Changes a theme, in its place.</summary>
    /// <exception cref="InvalidOperationException">No theme has its id.</exception>
    public ReportThemeCatalog Replace(ReportTheme theme)
    {
        var index = _themes.FindIndex(t => t.Id == theme.Id);
        if (index < 0) throw new InvalidOperationException($"The theme '{theme.Id}' is not declared: add it instead.");
        _themes[index] = theme;
        return this;
    }

    /// <summary>Stops offering a theme. The reports that have it keep it.</summary>
    /// <returns>False when the catalog does not have it.</returns>
    public bool Remove(string id) => _themes.RemoveAll(t => t.Id == id) > 0;

    /// <summary>
    /// The theme as the catalog has it now, when a report holds a former version of it: <c>report with { Theme = catalog.UpdateOf(report.Theme) ?? report.Theme }</c>.
    /// Null when it is up to date, customized, or not in the catalog.
    /// </summary>
    public ReportTheme? UpdateOf(ReportTheme? theme) =>
        theme is { Id.Length: > 0 } && Find(theme.Id) is { } current && !ReportTheme.AreSame(current, theme) ? current : null;

    private static ReportTheme Theme(string id, string name, string[] palette, string? page, string? visual, string? text,
        string[] darkPalette, string? darkPage, string? darkVisual, string? darkText,
        (string Success, string Warning, string Error)? status = null, (string Success, string Warning, string Error)? darkStatus = null) => new()
    {
        Id = id,
        Name = Strings.Localized(name),
        Colors = new() { Palette = palette, PageBackground = page, VisualBackground = visual, Text = text, Success = status?.Success, Warning = status?.Warning, Error = status?.Error },
        Dark = new() { Palette = darkPalette, PageBackground = darkPage, VisualBackground = darkVisual, Text = darkText, Success = darkStatus?.Success, Warning = darkStatus?.Warning, Error = darkStatus?.Error },
    };
}

/// <summary>The ids of EasyBI's themes (<see cref="ReportThemeCatalog"/>).</summary>
public static class ReportThemeIds
{
    public const string Ocean = "Ocean";
    public const string Forest = "Forest";
    public const string Sunset = "Sunset";

    /// <summary>Colors told apart with the common color blindnesses.</summary>
    public const string ColorBlind = "ColorBlind";
}
