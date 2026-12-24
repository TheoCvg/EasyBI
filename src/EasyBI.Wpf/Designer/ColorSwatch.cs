using System.Windows;
using System.Windows.Media;

namespace EasyBI.Wpf.Designer;

/// <summary>A small square of a color of a report: one of the theme's (<see cref="ThemeColors"/>) as it shows now, or #RRGGBB; empty for none.</summary>
public sealed class ColorSwatch : FrameworkElement
{
    public static readonly DependencyProperty ColorProperty = DependencyProperty.Register(
        nameof(Color), typeof(string), typeof(ColorSwatch), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Whose colors the names stand for; null for those of the control's theme.</summary>
    public static readonly DependencyProperty ThemeProperty = DependencyProperty.Register(
        nameof(Theme), typeof(BiTheme), typeof(ColorSwatch), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly DependencyProperty OutlineProperty = DependencyProperty.Register(
        "Outline", typeof(Brush), typeof(ColorSwatch), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly DependencyProperty PaletteProbeProperty = DependencyProperty.Register(
        "PaletteProbe", typeof(object), typeof(ColorSwatch), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public ColorSwatch()
    {
        (Width, Height, SnapsToDevicePixels) = (14, 14, true);
        SetResourceReference(OutlineProperty, EasyBITheme.BorderStrongBrushKey);
        SetResourceReference(PaletteProbeProperty, EasyBITheme.ChartPaletteKey);
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == EasyBITheme.ReportThemeProperty) InvalidateVisual();
    }

    public string? Color
    {
        get => (string?)GetValue(ColorProperty);
        set => SetValue(ColorProperty, value);
    }

    public BiTheme? Theme
    {
        get => (BiTheme?)GetValue(ThemeProperty);
        set => SetValue(ThemeProperty, value);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        // "custom" and a color being typed are none
        var name = Color is { } color && (color.StartsWith("#", StringComparison.Ordinal) || EasyBITheme.ChartTheme(this, Theme).Resolve(color) is ['#', ..]) ? color : null;
        var fill = ThemeColor.Brush(EasyBITheme.ChartTheme(this, Theme), name);
        drawingContext.DrawRoundedRectangle(fill, new Pen((Brush?)GetValue(OutlineProperty), 1), new Rect(0.5, 0.5, Math.Max(0, ActualWidth - 1), Math.Max(0, ActualHeight - 1)), 2, 2);
    }
}
