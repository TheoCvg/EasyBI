using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace EasyBI.Wpf.Editor;

/// <summary>A theme in small: the page, a visual on it, a text in its font and its first colors.</summary>
public sealed class ReportThemePreview : FrameworkElement
{
    private const int ShownColors = 6;

    /// <summary>The theme shown; null for the application's look.</summary>
    public static readonly DependencyProperty ThemeProperty = DependencyProperty.Register(
        nameof(Theme), typeof(ReportTheme), typeof(ReportThemePreview), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>The application's own colors (<see cref="EasyBIContext.Theme"/>); null for the resources'.</summary>
    public static readonly DependencyProperty ApplicationThemeProperty = DependencyProperty.Register(
        nameof(ApplicationTheme), typeof(BiTheme), typeof(ReportThemePreview), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly DependencyProperty BackgroundProbeProperty = DependencyProperty.Register(
        "BackgroundProbe", typeof(object), typeof(ReportThemePreview), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public ReportThemePreview()
    {
        (Width, Height, SnapsToDevicePixels) = (132, 72, true);
        SetResourceReference(BackgroundProbeProperty, EasyBITheme.BackgroundBrushKey);
    }

    public ReportTheme? Theme
    {
        get => (ReportTheme?)GetValue(ThemeProperty);
        set => SetValue(ThemeProperty, value);
    }

    public BiTheme? ApplicationTheme
    {
        get => (BiTheme?)GetValue(ApplicationThemeProperty);
        set => SetValue(ApplicationThemeProperty, value);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        // Not the theme of the report around it: the one it shows
        var isDark = EasyBITheme.IsDark(this);
        var application = EasyBITheme.ApplicationTheme(this, ApplicationTheme);
        var theme = Theme?.Over(application, isDark) ?? application;
        var page = ThemeColor.Brush(theme, Theme?.PageBackground(isDark)) ?? TryFindResource(EasyBITheme.BackgroundBrushKey) as Brush;
        var line = new Pen(ThemeColor.Brush(theme, theme.GridLine), 1);
        drawingContext.DrawRoundedRectangle(page, line, new Rect(0.5, 0.5, Math.Max(0, ActualWidth - 1), Math.Max(0, ActualHeight - 1)), 4, 4);
        var card = new Rect(8.5, 8.5, Math.Max(0, ActualWidth - 17), Math.Max(0, ActualHeight - 17));
        drawingContext.DrawRoundedRectangle(ThemeColor.Brush(theme, theme.Background), line, card, 3, 3);
        var text = new FormattedText("Aa", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(ThemeFont.Of(theme) ?? SystemFonts.MessageFontFamily, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 15,
            ThemeColor.Brush(theme, theme.Foreground) ?? Brushes.Black, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        drawingContext.DrawText(text, new Point(card.X + 6, card.Y + 4));
        var width = (card.Width - 40) / ShownColors;
        for (var i = 0; i < ShownColors && width > 3; i++)
        {
            // Bars of several heights, as a chart has
            var height = (card.Height - 12) * (0.45 + 0.55 * ((i * 3 + 2) % 5) / 4);
            drawingContext.DrawRectangle(ThemeColor.Brush(theme, theme.ColorAt(i)), null, new Rect(card.X + 34 + i * width, card.Bottom - 6 - height, width - 2, height));
        }
    }
}
