using System.Windows;

namespace EasyBI.Wpf.Tests;

/// <summary>A renderer of the given types that never draws: what the designer offers depends on it.</summary>
internal sealed class FakeRenderer(string name, params VisualType[] types) : IVisualRenderer
{
    public string Name => name;

    public RendererCapabilities Capabilities { get; } = new(types.ToHashSet());

    public FrameworkElement Render(VisualDescription visual, IVisualHost host) => throw new NotSupportedException();
}
