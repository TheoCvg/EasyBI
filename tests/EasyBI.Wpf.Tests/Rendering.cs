using System.Windows;
using System.Windows.Controls;

namespace EasyBI.Wpf.Tests;

internal static class RendererExtensions
{
    /// <summary>Draws a visual nobody acts on.</summary>
    public static FrameworkElement Draw(this IVisualRenderer renderer, VisualDescription visual, BiTheme? theme = null, params DataSelection[] highlight) =>
        renderer.Render(visual, new VisualHost(visual, theme) { Highlight = highlight });
}

/// <summary>Keeps what it was last asked to draw, so that a test can act like the user of its chart.</summary>
internal sealed class RecordingRenderer : IVisualRenderer
{
    public VisualDescription? Visual { get; private set; }

    public IVisualHost? Host { get; private set; }

    public string Name => "Recording";

    public RendererCapabilities Capabilities { get; } = new(new HashSet<VisualType> { VisualType.Bar });

    public int Category(string name) => Visual!.X!.Categories.ToList().IndexOf(name);

    public FrameworkElement Render(VisualDescription visual, IVisualHost host)
    {
        (Visual, Host) = (visual, host);
        return new Border();
    }
}
