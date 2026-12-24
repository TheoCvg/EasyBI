using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace EasyBI.Wpf.Renderers;

/// <summary>Built-in renderer: one card per measure. No charting library needed.</summary>
public sealed class KpiRenderer : IVisualRenderer
{
    public string Name => "EasyBI KPI";

    public RendererCapabilities Capabilities { get; } = new(new HashSet<VisualType> { VisualType.Kpi });

    public FrameworkElement Render(VisualDescription visual, IVisualHost host)
    {
        var panel = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        for (var i = 0; i < visual.Values.Count; i++)
        {
            var shown = visual.Values[i];
            var value = shown.Value;
            var accent = (Color)ColorConverter.ConvertFromString(host.Theme.ColorAt(i));
            var card = new StackPanel { Margin = new Thickness(24, 12, 24, 12) };
            var text = new TextBlock
            {
                Text = value is null ? "—" : ValueFormatter.Format(value.Value, shown.Format),
                FontSize = host.Theme.Sized(40),
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(accent),
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            // A change shows its trend: in the measures' color when it goes the measure's favorable way, in the error color otherwise
            if (shown.Change is { } favorable && value is { } change && change != 0)
            {
                text.Text = (change > 0 ? "▲ " : "▼ ") + text.Text;
                var good = change > 0 == (favorable == Favorable.Higher);
                text.Themed(TextBlock.ForegroundProperty, good ? EasyBITheme.MeasureBrushKey : EasyBITheme.ErrorBrushKey);
            }
            // The measure's format: its color (a matching rule's first), weight and icon; scales and bars need several values
            if (shown.Style?.In(host.Theme) is { } style)
            {
                if (FormattedValue.Brush(style.Foreground) is { } foreground) text.Foreground = foreground;
                if (style.IsBold) text.FontWeight = FontWeights.Bold;
                if (style.IsItalic) text.FontStyle = FontStyles.Italic;
                if (style.Icon is { } icon)
                {
                    text.Inlines.Clear();
                    text.Inlines.Add(new System.Windows.Documents.Run(icon + " ") { Foreground = FormattedValue.Brush(style.IconColor) });
                    text.Inlines.Add(new System.Windows.Documents.Run(value is null ? "—" : ValueFormatter.Format(value.Value, shown.Format)));
                }
            }
            card.Children.Add(text);
            card.Children.Add(new TextBlock
            {
                Text = shown.Caption,
                FontSize = host.Theme.Sized(14),
                HorizontalAlignment = HorizontalAlignment.Center,
            }.Themed(TextBlock.ForegroundProperty, EasyBITheme.MutedForegroundBrushKey));
            panel.Children.Add(card);
        }
        return new Viewbox { Child = panel, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
    }
}
