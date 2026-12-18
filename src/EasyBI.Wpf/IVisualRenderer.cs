using System.Windows;

namespace EasyBI.Wpf;

/// <summary>
/// Contract implemented by a charting connector (LiveCharts2, OxyPlot, ScottPlot...).
/// It receives a visual already described, ready to draw: its only job is to translate it for its library. It reads the
/// description only, never the report.
/// </summary>
public interface IVisualRenderer
{
    string Name { get; }

    RendererCapabilities Capabilities { get; }

    /// <summary>Draws <paramref name="visual"/>, and reports what the user does with it to <paramref name="host"/>.</summary>
    FrameworkElement Render(VisualDescription visual, IVisualHost host);
}
