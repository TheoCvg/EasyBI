using EasyBI.Wpf.Designer;
using EasyBI.Wpf.Renderers;

namespace EasyBI.Wpf.Tests;

/// <summary>Charts are drawn with LiveCharts2 until the application plugs in renderers of its own.</summary>
public class DefaultRendererTests
{
    [Fact]
    public void Without_a_plugged_in_renderer_LiveCharts2_draws_the_charts()
    {
        var context = EasyBIContext.Create();

        var renderer = Assert.IsType<LiveCharts2Renderer>(Assert.Single(context.Renderers));
        Assert.Same(renderer, context.ActiveRenderer);
        Assert.Same(renderer, context.ResolveRenderer(VisualType.Bar));
        Assert.IsType<KpiRenderer>(context.ResolveRenderer(VisualType.Kpi));
    }

    [Fact]
    public void Without_a_plugged_in_renderer_the_designer_offers_every_type()
    {
        Assert.All(new DesignerViewModel(EasyBIContext.Create()).TypeOptions, o => Assert.True(o.IsAvailable, o.Label));
    }

    [Fact]
    public void A_plugged_in_renderer_replaces_the_default_one()
    {
        var bars = new FakeRenderer("bars", VisualType.Bar);
        var context = EasyBIContext.Create().UseRenderer(bars);

        Assert.Same(bars, Assert.Single(context.Renderers));
        Assert.Same(bars, context.ActiveRenderer);
        Assert.Null(context.ResolveRenderer(VisualType.Pie));
    }

    [Fact]
    public void Assigning_the_default_renderer_back_changes_nothing_and_a_renderer_plugged_in_later_replaces_it()
    {
        var context = EasyBIContext.Create();
        var changes = 0;
        context.Changed += (_, _) => changes++;

        context.ActiveRenderer = context.ActiveRenderer; // what a picker bound to it does
        Assert.Equal(0, changes);

        var bars = new FakeRenderer("bars", VisualType.Bar);
        context.UseRenderer(bars);
        Assert.Same(bars, context.ActiveRenderer);
    }

    [Fact]
    public void LiveCharts2_plugged_in_with_another_renderer_draws_what_the_other_cannot()
    {
        var bars = new FakeRenderer("bars", VisualType.Bar);
        var liveCharts = new LiveCharts2Renderer();
        var context = EasyBIContext.Create().UseRenderer(bars).UseRenderer(liveCharts);

        Assert.Same(bars, context.ResolveRenderer(VisualType.Bar));
        Assert.Same(liveCharts, context.ResolveRenderer(VisualType.Pie));
    }
}
