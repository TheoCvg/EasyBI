using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace EasyBI.Wpf;

/// <summary>
/// A border taking the look a visual asks for (<see cref="VisualFormat.Frame"/>): its background, its border and its corners replace
/// those of the element, which come back without them. The template of a dashboard item draws its card with it.
/// </summary>
public class VisualFrame : Border
{
    /// <summary>What the visual asks for; null keeps the look of the element.</summary>
    public static readonly DependencyProperty FormatProperty = DependencyProperty.Register(
        nameof(Format), typeof(FrameFormat), typeof(VisualFrame), new PropertyMetadata(null, (d, _) => ((VisualFrame)d).Update()));

    /// <summary>
    /// The visual it frames, which takes the look of the report's theme (<see cref="EasyBITheme.ReportThemeProperty"/>) where it chooses none; null
    /// for what shows no visual and keeps the look of the element.
    /// </summary>
    public static readonly DependencyProperty VisualProperty = DependencyProperty.Register(
        nameof(Visual), typeof(VisualDefinition), typeof(VisualFrame), new PropertyMetadata(null, (d, _) => ((VisualFrame)d).Update()));

    /// <summary>Whose colors the theme's names stand for (<see cref="EasyBIContext.Theme"/>).</summary>
    public static readonly DependencyProperty ContextProperty = DependencyProperty.Register(
        nameof(Context), typeof(EasyBIContext), typeof(VisualFrame), new PropertyMetadata(null, OnContextChanged));

    // Follow the theme: they take its resources
    private static readonly DependencyProperty ForegroundProbeProperty = DependencyProperty.Register(
        "ForegroundProbe", typeof(object), typeof(VisualFrame), new PropertyMetadata(null, (d, _) => ((VisualFrame)d).Update()));

    private static readonly DependencyProperty PaletteProbeProperty = DependencyProperty.Register(
        "PaletteProbe", typeof(object), typeof(VisualFrame), new PropertyMetadata(null, (d, _) => ((VisualFrame)d).Update()));

    private static readonly DependencyProperty BackgroundProbeProperty = DependencyProperty.Register(
        "BackgroundProbe", typeof(object), typeof(VisualFrame), new PropertyMetadata(null, (d, _) => ((VisualFrame)d).Update()));

    // What is asked for: the visual's own look over its theme's
    private FrameFormat? _look;
    private BiTheme? _surface;

    static VisualFrame()
    {
        Override(BackgroundProperty, (frame, value) => frame.BrushOf(frame._look?.Background) ?? frame.BrushOf(frame._surface?.Background) ?? value);
        Override(BorderBrushProperty, (frame, value) => frame.BrushOf(frame._look?.BorderColor)
            ?? frame.BrushOf(frame._surface is { } surface ? ValueStyler.Mix(surface.Background, surface.Foreground, 0.15) : null) ?? value);
        Override(BorderThicknessProperty, (frame, value) => frame._look switch
        {
            { BorderWidth: { } width } => new Thickness(Math.Max(0, width)),
            // A color is asked for a border to show
            { BorderColor: not null } when value is Thickness { Left: 0, Top: 0, Right: 0, Bottom: 0 } => new Thickness(1),
            _ => value,
        });
        Override(CornerRadiusProperty, (frame, value) => frame._look?.CornerRadius is { } radius ? new CornerRadius(Math.Max(0, radius)) : value);

        static void Override(DependencyProperty property, Func<VisualFrame, object?, object?> coerce) =>
            property.OverrideMetadata(typeof(VisualFrame), new FrameworkPropertyMetadata { CoerceValueCallback = (d, value) => coerce((VisualFrame)d, value) });
    }

    public VisualFrame()
    {
        SetResourceReference(ForegroundProbeProperty, EasyBITheme.ForegroundBrushKey);
        SetResourceReference(PaletteProbeProperty, EasyBITheme.ChartPaletteKey);
        SetResourceReference(BackgroundProbeProperty, EasyBITheme.BackgroundBrushKey);
    }

    public FrameFormat? Format
    {
        get => (FrameFormat?)GetValue(FormatProperty);
        set => SetValue(FormatProperty, value);
    }

    public VisualDefinition? Visual
    {
        get => (VisualDefinition?)GetValue(VisualProperty);
        set => SetValue(VisualProperty, value);
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == EasyBITheme.ReportThemeProperty) Update();
    }

    public EasyBIContext? Context
    {
        get => (EasyBIContext?)GetValue(ContextProperty);
        set => SetValue(ContextProperty, value);
    }

    private static void OnContextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var frame = (VisualFrame)d;
        if (e.OldValue is EasyBIContext old) WeakEventManager<EasyBIContext, EventArgs>.RemoveHandler(old, nameof(EasyBIContext.Changed), frame.OnChanged);
        if (e.NewValue is EasyBIContext context) WeakEventManager<EasyBIContext, EventArgs>.AddHandler(context, nameof(EasyBIContext.Changed), frame.OnChanged);
        frame.Update();
    }

    // The application gave another theme
    private void OnChanged(object? sender, EventArgs e)
    {
        if (Dispatcher.CheckAccess()) Update();
        else Dispatcher.BeginInvoke(Update);
    }

    private void Update()
    {
        var theme = Visual is null ? null : EasyBITheme.GetReportTheme(this);
        var own = Format ?? Visual?.Format?.Frame;
        _look = theme is null ? own : new VisualFormat { Frame = own }.Over(theme.DefaultsOf(Visual!.Type)).Frame;
        _surface = theme is not null && EasyBITheme.HasSurface(this, theme) ? EasyBITheme.ChartTheme(this, Context?.Theme) : null;
        CoerceValue(BackgroundProperty);
        CoerceValue(BorderBrushProperty);
        CoerceValue(BorderThicknessProperty);
        CoerceValue(CornerRadiusProperty);
    }

    private Brush? BrushOf(string? color) => ThemeColor.Brush(EasyBITheme.ChartTheme(this, Context?.Theme), color);
}

/// <summary>The font of a theme (<see cref="BiTheme.FontFamily"/>) for WPF.</summary>
internal static class ThemeFont
{
    /// <summary>The font family, null when the theme leaves it to the application.</summary>
    public static FontFamily? Of(BiTheme theme) => string.IsNullOrWhiteSpace(theme.FontFamily) ? null : new FontFamily(theme.FontFamily);
}

/// <summary>Colors of a report as WPF brushes.</summary>
internal static class ThemeColor
{
    /// <summary>A color of the theme (<see cref="ThemeColors"/>) or <c>#RRGGBB</c>; null for none, or one that cannot be read (a report written by hand).</summary>
    public static SolidColorBrush? Brush(BiTheme theme, string? color)
    {
        if (theme.Resolve(color) is not { Length: > 0 } hex) return null;
        try
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            return brush;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>The same color as #RRGGBB (#AARRGGBB when it lets see through), which every library reads; null as above.</summary>
    public static string? Hex(BiTheme theme, string? color) =>
        Brush(theme, color)?.Color is not { } read ? null : read.A == 255 ? $"#{read.R:X2}{read.G:X2}{read.B:X2}" : read.ToString(CultureInfo.InvariantCulture);
}
