using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Media;

namespace EasyBI.Wpf;

/// <summary>
/// The resources every EasyBI control draws with, looked up dynamically: an application restyles EasyBI by defining
/// these keys in its resources (all of them or a few), and switches theme at runtime by replacing the dictionary that
/// defines them. Without any, the light theme applies (<see cref="EasyBIThemeDictionary"/> offers light and dark).
/// <code>
/// &lt;SolidColorBrush x:Key="{x:Static bi:EasyBITheme.AccentBrushKey}" Color="#7C3AED" /&gt;
/// </code>
/// Brushes are <c>Brush</c>es, <see cref="ChartPaletteKey"/> a <see cref="ChartPalette"/>, <see cref="CornerRadiusKey"/>
/// a <c>CornerRadius</c>. Standard controls inside EasyBI (buttons, combo boxes...) have no explicit style: they take
/// the application's implicit styles, so a control library styles them too.
/// </summary>
public static class EasyBITheme
{
    /// <summary>Behind the dashboard, the designer and the filter bar.</summary>
    public static ComponentResourceKey BackgroundBrushKey { get; } = Key("Background");

    /// <summary>Cards (dashboard items, designer preview), popups and toolbars.</summary>
    public static ComponentResourceKey SurfaceBrushKey { get; } = Key("Surface");

    /// <summary>Secondary surfaces: field lists, designer shelves, empty items.</summary>
    public static ComponentResourceKey SurfaceAltBrushKey { get; } = Key("SurfaceAlt");

    /// <summary>Borders of cards, shelves and separators.</summary>
    public static ComponentResourceKey BorderBrushKey { get; } = Key("Border");

    /// <summary>Borders that must stand out: empty items, free spaces.</summary>
    public static ComponentResourceKey BorderStrongBrushKey { get; } = Key("BorderStrong");

    /// <summary>Main text.</summary>
    public static ComponentResourceKey ForegroundBrushKey { get; } = Key("Foreground");

    /// <summary>Secondary text: headers, hints, icons, axis labels.</summary>
    public static ComponentResourceKey MutedForegroundBrushKey { get; } = Key("MutedForeground");

    /// <summary>Text of what is unavailable.</summary>
    public static ComponentResourceKey DisabledForegroundBrushKey { get; } = Key("DisabledForeground");

    /// <summary>Selection, primary actions, drop indicators.</summary>
    public static ComponentResourceKey AccentBrushKey { get; } = Key("Accent");

    /// <summary>The accent under the pointer.</summary>
    public static ComponentResourceKey AccentHoverBrushKey { get; } = Key("AccentHover");

    /// <summary>Text and icons on the accent.</summary>
    public static ComponentResourceKey AccentForegroundBrushKey { get; } = Key("AccentForeground");

    /// <summary>A light tint of the accent: field chips, highlighted places.</summary>
    public static ComponentResourceKey AccentSoftBrushKey { get; } = Key("AccentSoft");

    /// <summary>Border of <see cref="AccentSoftBrushKey"/> areas.</summary>
    public static ComponentResourceKey AccentSoftBorderBrushKey { get; } = Key("AccentSoftBorder");

    /// <summary>A second tint, for filter chips.</summary>
    public static ComponentResourceKey SecondarySoftBrushKey { get; } = Key("SecondarySoft");

    /// <summary>Border of <see cref="SecondarySoftBrushKey"/> areas.</summary>
    public static ComponentResourceKey SecondarySoftBorderBrushKey { get; } = Key("SecondarySoftBorder");

    /// <summary>Background of small buttons under the pointer.</summary>
    public static ComponentResourceKey HoverBrushKey { get; } = Key("Hover");

    /// <summary>Error messages.</summary>
    public static ComponentResourceKey ErrorBrushKey { get; } = Key("Error");

    /// <summary>Good values (conditional formats: the "success" color, high icons).</summary>
    public static ComponentResourceKey SuccessBrushKey { get; } = Key("Success");

    /// <summary>Values to watch (conditional formats: the "warning" color, middle icons).</summary>
    public static ComponentResourceKey WarningBrushKey { get; } = Key("Warning");

    /// <summary>The Σ of measures in field lists.</summary>
    public static ComponentResourceKey MeasureBrushKey { get; } = Key("Measure");

    /// <summary>Functions (SUM, IF...) and keywords (AND, OR...) in a formula.</summary>
    public static ComponentResourceKey FormulaFunctionBrushKey { get; } = Key("FormulaFunction");

    /// <summary>Dimensions in a formula and in the formula editor's lists (measures take <see cref="MeasureBrushKey"/>).</summary>
    public static ComponentResourceKey FormulaDimensionBrushKey { get; } = Key("FormulaDimension");

    /// <summary>Texts and dates ("North") in a formula.</summary>
    public static ComponentResourceKey FormulaTextBrushKey { get; } = Key("FormulaText");

    /// <summary>Numbers in a formula.</summary>
    public static ComponentResourceKey FormulaNumberBrushKey { get; } = Key("FormulaNumber");

    /// <summary>Grid lines of charts and tables.</summary>
    public static ComponentResourceKey GridLineBrushKey { get; } = Key("GridLine");

    /// <summary>Colors of the series of charts, in order (a <see cref="ChartPalette"/>).</summary>
    public static ComponentResourceKey ChartPaletteKey { get; } = Key("ChartPalette");

    /// <summary>Rounding of cards and chips (a <c>CornerRadius</c>).</summary>
    public static ComponentResourceKey CornerRadiusKey { get; } = Key("CornerRadius");

    /// <summary>
    /// The theme of the report an element shows (<see cref="ReportDefinition.Theme"/>), inherited by its descendants: visuals are drawn with it. A
    /// dashboard and an editor set it for theirs; an application sets it around the visuals it shows on their own, or as the look of the reports
    /// without a theme.
    /// </summary>
    public static readonly DependencyProperty ReportThemeProperty = DependencyProperty.RegisterAttached(
        "ReportTheme", typeof(ReportTheme), typeof(EasyBITheme), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits));

    public static ReportTheme? GetReportTheme(DependencyObject element) => (ReportTheme?)element.GetValue(ReportThemeProperty);

    public static void SetReportTheme(DependencyObject element, ReportTheme? value) => element.SetValue(ReportThemeProperty, value);

    /// <summary>Whether the application is dark at an element: a report theme then gives its <see cref="ReportTheme.Dark"/> colors.</summary>
    internal static bool IsDark(FrameworkElement element) =>
        element.TryFindResource(BackgroundBrushKey) is SolidColorBrush { Color: var color } && (0.299 * color.R) + (0.587 * color.G) + (0.114 * color.B) < 128;

    /// <summary>Whether a report theme says what visuals are drawn on, or in which color they are written: the surfaces are then its own.</summary>
    internal static bool HasSurface(FrameworkElement element, ReportTheme theme) =>
        (IsDark(element) && theme.Dark is { } dark ? dark : theme.Colors) is { } colors && (colors.VisualBackground is not null || colors.Text is not null);

    /// <summary>
    /// The colors and the font charts are drawn with at <paramref name="element"/>: those of the report's theme
    /// (<see cref="ReportThemeProperty"/>), then those of <paramref name="theme"/> (an application's <see cref="EasyBIContext.Theme"/>), then the
    /// resources'.
    /// </summary>
    public static BiTheme ChartTheme(FrameworkElement element, BiTheme? theme = null)
    {
        var application = ApplicationTheme(element, theme);
        return GetReportTheme(element)?.Over(application, IsDark(element)) ?? application;
    }

    /// <summary>The colors at an element without those of the report's theme.</summary>
    internal static BiTheme ApplicationTheme(FrameworkElement element, BiTheme? theme)
    {
        theme ??= BiTheme.Default;
        var palette = !ReferenceEquals(theme, BiTheme.Default) ? theme.Palette
            : element.TryFindResource(ChartPaletteKey) is ChartPalette { Count: > 0 } colors ? colors.Select(Hex).ToArray()
            : theme.Palette;
        string? Color(ComponentResourceKey key) => element.TryFindResource(key) is SolidColorBrush brush ? Hex(brush.Color) : null;
        return theme with
        {
            Palette = palette,
            Foreground = theme.Foreground ?? Color(ForegroundBrushKey),
            MutedForeground = theme.MutedForeground ?? Color(MutedForegroundBrushKey),
            GridLine = theme.GridLine ?? Color(GridLineBrushKey),
            Background = theme.Background ?? Color(SurfaceBrushKey),
            Success = theme.Success ?? Color(SuccessBrushKey),
            Warning = theme.Warning ?? Color(WarningBrushKey),
            Error = theme.Error ?? Color(ErrorBrushKey),
        };
    }

    private static string Hex(Color color) => $"#{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}";

    private static ComponentResourceKey Key(string id) => new(typeof(EasyBITheme), id);
}

/// <summary>Colors of chart series, in order; declared in XAML as a list of <c>Color</c>s.</summary>
public sealed class ChartPalette : Collection<Color>
{
}

public enum EasyBIThemeMode { Light, Dark }

/// <summary>
/// EasyBI's own themes, to merge in the application's resources; change <see cref="Mode"/> to switch at runtime.
/// <code>
/// &lt;ResourceDictionary.MergedDictionaries&gt;
///     &lt;bi:EasyBIThemeDictionary Mode="Dark" /&gt;
/// &lt;/ResourceDictionary.MergedDictionaries&gt;
/// </code>
/// </summary>
public class EasyBIThemeDictionary : ResourceDictionary
{
    private EasyBIThemeMode _mode;

    public EasyBIThemeDictionary() => Load();

    public EasyBIThemeMode Mode
    {
        get => _mode;
        set
        {
            if (_mode == value) return;
            _mode = value;
            Load();
        }
    }

    // Replacing the merged dictionary notifies every dynamic reference: open views follow at once
    private void Load()
    {
        MergedDictionaries.Clear();
        // Loaded like a control's XAML: works without an Application too (tests, other hosts)
        MergedDictionaries.Add((ResourceDictionary)Application.LoadComponent(new Uri($"/EasyBI.Wpf;component/Themes/{_mode}.xaml", UriKind.Relative)));
    }
}
