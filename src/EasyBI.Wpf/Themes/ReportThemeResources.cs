using System.Windows;
using System.Windows.Media;

namespace EasyBI.Wpf;

/// <summary>
/// The resources of <see cref="EasyBITheme"/> as a report's theme gives them, for one visual: what is drawn in it with the keys of the theme
/// follows the report, while the controls around it keep the application's look.
/// </summary>
internal sealed class ReportThemeResources
{
    private readonly FrameworkElement _element;
    private ResourceDictionary? _resources;
    private string _shown = "";
    private bool _updating;

    public ReportThemeResources(FrameworkElement element) => _element = element;

    /// <summary>Gives the element the resources of its report theme (<see cref="EasyBITheme.ReportThemeProperty"/>), and none without a theme.</summary>
    public void Update(BiTheme? application)
    {
        // Its own changes tell the element that its resources changed
        if (_updating) return;
        _updating = true;
        try
        {
            Replace(application);
        }
        finally
        {
            _updating = false;
        }
    }

    private void Replace(BiTheme? application)
    {
        var theme = EasyBITheme.GetReportTheme(_element);
        // What the visual was given last time is not the application's
        if (_resources is not null) _element.Resources.MergedDictionaries.Remove(_resources);
        var own = EasyBITheme.ApplicationTheme(_element, application);
        var colors = theme?.Over(own, EasyBITheme.IsDark(_element));
        var isOnSurface = theme is not null && EasyBITheme.HasSurface(_element, theme);
        // Of the application too: what is the same as its own is not in them
        var shown = colors is null ? "" : string.Join("|", Key(colors), Key(own), isOnSurface.ToString());
        if (shown != _shown || _resources is null) _resources = colors is null ? null : Resources(colors, own, isOnSurface);
        _shown = shown;
        if (_resources is not null) _element.Resources.MergedDictionaries.Add(_resources);
    }

    private static string Key(BiTheme colors) =>
        string.Join("|", [.. colors.Palette, colors.Foreground, colors.MutedForeground, colors.GridLine, colors.Background, colors.Success, colors.Warning, colors.Error]);

    private static ResourceDictionary Resources(BiTheme colors, BiTheme application, bool isOnSurface)
    {
        var resources = new ResourceDictionary();
        // What the theme leaves to the application goes on following it
        if (colors.Foreground != application.Foreground) Add(EasyBITheme.ForegroundBrushKey, colors.Foreground);
        if (colors.MutedForeground != application.MutedForeground) Add(EasyBITheme.MutedForegroundBrushKey, colors.MutedForeground);
        if (colors.GridLine != application.GridLine) Add(EasyBITheme.GridLineBrushKey, colors.GridLine);
        if (colors.Success != application.Success)
        {
            Add(EasyBITheme.SuccessBrushKey, colors.Success);
            Add(EasyBITheme.MeasureBrushKey, colors.Success);
        }
        if (colors.Warning != application.Warning) Add(EasyBITheme.WarningBrushKey, colors.Warning);
        if (colors.Error != application.Error) Add(EasyBITheme.ErrorBrushKey, colors.Error);
        if (!colors.Palette.SequenceEqual(application.Palette))
        {
            var palette = new ChartPalette();
            foreach (var color in colors.Palette)
                if (ThemeColor.Brush(colors, color) is { } brush) palette.Add(brush.Color);
            resources[EasyBITheme.ChartPaletteKey] = palette;
        }
        if (!isOnSurface) return resources;

        // The surfaces the theme does not name come from its own
        var (surface, text, accent) = (colors.Background, colors.Foreground, colors.ColorAt(0));
        if (surface != application.Background) Add(EasyBITheme.SurfaceBrushKey, surface);
        Add(EasyBITheme.SurfaceAltBrushKey, ValueStyler.Mix(surface, text, 0.04));
        Add(EasyBITheme.HoverBrushKey, ValueStyler.Mix(surface, text, 0.1));
        Add(EasyBITheme.BorderBrushKey, ValueStyler.Mix(surface, text, 0.15));
        Add(EasyBITheme.BorderStrongBrushKey, ValueStyler.Mix(surface, text, 0.3));
        Add(EasyBITheme.DisabledForegroundBrushKey, ValueStyler.Mix(surface, text, 0.4));
        Add(EasyBITheme.AccentBrushKey, accent);
        Add(EasyBITheme.AccentHoverBrushKey, ValueStyler.Mix(accent, text, 0.2));
        Add(EasyBITheme.AccentForegroundBrushKey, BiTheme.TextOn(accent));
        Add(EasyBITheme.AccentSoftBrushKey, ValueStyler.Mix(surface, accent, 0.15));
        Add(EasyBITheme.AccentSoftBorderBrushKey, ValueStyler.Mix(surface, accent, 0.35));
        return resources;

        void Add(ComponentResourceKey key, string? color)
        {
            if (ThemeColor.Brush(colors, color) is { } brush) resources[key] = brush;
        }
    }
}
