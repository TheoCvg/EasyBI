# Chart connectors

A connector draws EasyBI's visuals with a charting library. EasyBI comes with two, which draw the same visual their own
way: LiveCharts2, the default one, and OxyPlot.

<div class="grid" markdown>

![Revenue by region and channel drawn by LiveCharts2](../images/customization/renderer-livecharts2.png)

![Revenue by region and channel drawn by OxyPlot](../images/customization/renderer-oxyplot.png)

</div>

## Choosing the connector

Without any setting, `EasyBI.Wpf` draws the charts with LiveCharts2. To draw them with OxyPlot, add the
`EasyBI.Wpf.OxyPlot` package and plug its renderer in (namespace `EasyBI.Wpf.Renderers`, like `LiveCharts2Renderer`):

```csharp
EasyBIContext.Create()
    .AddModel(model)
    .UseRenderer(new OxyPlotRenderer());
```

`UseRenderer` replaces the default: only the renderers you plug in, and EasyBI's built-in ones (KPI, gauge, table,
matrix, text, image), draw. Plug in several, `LiveCharts2Renderer` among them if you want it, to switch at run time with
`EasyBIContext.ActiveRenderer`; the first one plugged in is active.

## Writing a connector

| EasyBI does | The connector does |
|---|---|
| Queries, pivots, sorts, applies filters and time calculations | Draws the description with its library |
| Picks the renderer for each visual | Declares the types it draws |
| Builds tooltips, legends' pages, colors of conditional formats | Shows them |
| Turns clicks into cross-filtering | Reports clicks with `host.Select` |

A connector implements a single interface. It receives the `VisualDescription` of a visual, **ready to draw**, and the
`IVisualHost` it is drawn in:

```csharp
public sealed class MyRenderer : IVisualRenderer
{
    public string Name => "MyLib";
    public RendererCapabilities Capabilities { get; } = new(new HashSet<VisualType> { VisualType.Bar });
    public FrameworkElement Render(VisualDescription visual, IVisualHost host) { /* visual.X, visual.Y, visual.Series */ }
}
```

A connector can also draw a type of its own, which it declares in `Capabilities.VisualTypes`: see
[Custom visual types](visual-types.md).

### The description

It is data only, whatever the library, and [travels as JSON](../reference/data-format.md#description): a connector reads
nothing else.

| Part | What it holds |
|---|---|
| `X` | The horizontal axis: its `Caption`, its `Kind` (`Category`, or `Date` and `Number` for a [scale](../visuals/axis-scale.md)), the text of each category (`Categories`), and their `Levels` when it has several fields |
| `Y` | The value axes: the left one, then the right one when a series uses it, with their `Caption`, their `Format` and the bound to hold (`Minimum`, `Maximum`; null leaves it to the library). Any axis can be hidden (`IsHidden`) and says whether it draws grid lines (`HasGridLines`) |
| `Series` | Each with its `Name`, its own `Type` (one chart can mix bars, lines, areas and points), its `Format`, whether it uses the `SecondaryAxis`, the `Color` chosen for it, where its data labels stand (`LabelPosition`, null for none), and a point per category |
| `Series[].Points` | The `Value` (null when missing), the `Color` of a conditional format or of its category, the `Label` to write, and for a waterfall where the bar starts (`Start`, `End`) and which one is the total (`IsTotal`, not to be selected); on a scale, where it stands (`X`); its `Size` |
| `Size` | What the size of the points stands for, when they have one |
| `Legend` | The side the visual wants |
| `Bands`, `Outlines` | The zones to shade and the stacks to frame |
| `Values`, `Gauge`, `Table`, `Matrix`, `Text`, `Image` | What the visuals that are no charts show |

`VisualPipeline.DescribeAsync(model, visual)` describes a visual without a view, and a `VisualHost` is a host to draw it
with, in a test or an export:

```csharp
var visual = await VisualPipeline.DescribeAsync(model, definition);
var chart = new MyRenderer().Render(visual, new VisualHost(visual, theme) { Selected = element => ... });
```

### Look

A connector says in `Capabilities.Features` which parts of the [look of a visual](../visuals/format.md) it draws (`FormatFeature.Axes`,
`DataLabels`, `Colors`): the editor greys the settings of the others. The title and the frame are drawn around it.

`ChartFitting` says when there is no room for the titles of the value axes (`ShowValueAxisTitles`) and which data labels to write so
that they do not cover each other (`DataLabelStep`: those of every n-th category). `BiTheme.TextOn(color)` is a text color readable on a bar.

### Colors

Colors come from `host.Theme`: series take `ColorOf(series, index)`, the color chosen for them or that of the palette, text `Foreground`, axis labels `MutedForeground`, grid
lines `GridLine`, tooltips `Background` (each one null when the theme does not set it: keep the library's default).
Draw on a transparent background, so that the chart sits on the theme's surface.

A color of the description (`ColorRef`) may name one of the theme, so that another theme asks nothing of the engine:
`host.Theme.ColorOf(point.Color)` gives it, null for the color of the series.

### Tooltips, legend and labels

**Tooltips** are EasyBI's: a connector replaces its library's tooltip (or tracker) with a `ChartTooltipHost`
(EasyBI.Wpf), and shows in it, while the pointer moves over the chart, the content of the hovered category and series:

```csharp
var tooltip = new ChartTooltipHost(view);
view.MouseMove += (_, e) => tooltip.Show(HitTest(e.GetPosition(view)) is { } hit
    ? host.TooltipFor(hit.Category, [hit.Series])   // EasyBI: the visual's settings and the application's changes
    : null);                                           // null hides it
```

**Legends** follow `ChartFitting` (EasyBI), which gives the place of the legend and its pages for the chart's size,
the visual's choice and the size of the library's entries (`LegendMetrics`). The host
turns the pages through `host.LegendPager`: a connector shows the entries of its page and fits again when it changes.

```csharp
void Fit()
{
    var fit = ChartFitting.Cartesian(visual, view.ActualWidth, view.ActualHeight, MyMetrics);
    var shown = ChartFitting.LegendEntries(fit, host.LegendPager);   // also tells the pager where the legend is
    for (var i = 0; i < series.Count; i++) series[i].ShowInLegend = shown(i);
}
view.SizeChanged += (_, _) => Fit();
if (host.LegendPager is { } pager) pager.Changed += (_, _) => Fit();
```

The same fit says how the **category labels** show: at an angle (`LabelRotation`: 0, -45 or -90 for upright), every
n-th one (`LabelStep`), and shortened with an ellipsis when that is the only way to show them all
(`ChartFitting.Shorten(label, fit)`, which keeps a label that fits as it is):

```csharp
axis.LabelsAngle = fit.LabelRotation;
axis.Labels = [.. visual.X!.Categories.Select((c, i) => i % fit.LabelStep == 0 ? ChartFitting.Shorten(c, fit) : "")];
```

### Dates and numbers on the horizontal axis

When `X.Kind` is not `Category`, each point stands at its `X` instead of its index: a number, or for a date a number of
milliseconds since 1970 (`DatePosition.ToDate`). Indexes still name the elements: `host.Select` and `host.TooltipFor` take
the place of the point in its series. A connector that ignores `Kind` still draws a readable chart, its categories side by
side, except for a [scatter chart](../visuals/scatter.md) with a measure on X (`X.MeasureKey` names it).

```csharp
var place = point.X ?? index;                                          // the same code for categories and scales
var diameter = ChartFitting.PointSize(visual.Size, point.Size);        // the area follows the value
var barRoom = ChartFitting.CategoryWidth(visual);                      // 1 on categories
var labels = ChartFitting.ScaleTicks(visual.X, from, to, fit.PlotWidth); // round dates or numbers, as many as fit
```

Ask for the labels again when the chart is resized or zoomed.

### Which renderer draws

`EasyBIContext.ResolveRenderer` negotiates capabilities: the active renderer if it supports every type the
visual uses (the visual's and its measures'), otherwise another one of `EasyBIContext.Renderers`, otherwise a built-in
one. The designer disables the types that no renderer can draw.

## Renderer options

A connector offers settings of its own to the end user by declaring them in its capabilities: the designer shows them
in the "Options" section of its properties panel (`DesignerPropertySections.Options`) for the visuals they apply to, as
a check box, a list, a number box or a text box, and saves their values with the visual.

```csharp
public RendererCapabilities Capabilities { get; } = new(marks)
{
    Options =
    [
        RendererOption.Toggle("scrollable", new("Scroll bar", ("fr", "Barre de défilement")), appliesTo: VisualCondition.Cartesian),
        RendererOption.Choice("curve", "Curve", [new("straight", "Straight"), new("smooth", "Smooth")]),
        RendererOption.Number("barWidth", "Bar width", 48, minimum: 4, maximum: 120),
        RendererOption.Text("watermark", "Watermark"),
    ],
};

public FrameworkElement Render(VisualDescription visual, IVisualHost host)
{
    var scrollable = visual.GetRendererOption<bool>(Name, "scrollable");   // EasyBI
    ...
}
```

- Labels are `LocalizedText`s: a string, or a text and its translations, which follow the EasyBI language (see
  [Localization](localization.md#texts-described-as-data)).
- `appliesTo` is a `VisualCondition`: `VisualCondition.Cartesian`, `VisualCondition.OfType(VisualType.Pie)`, or a number
  of fields (`new() { Legend = FieldCount.AtLeast(1) }`).
- Values are stored in `VisualDefinition.Extensions`, one JSON object per renderer under its name
  (`"LiveCharts2": {"scrollable":true}` in the report); a value equal to the option's default is not stored. The settings of a
  renderer are kept while another one draws the visual. `WithRendererOption` sets one in code.
- The LiveCharts2 connector offers **Scroll bar** (`LiveCharts2Renderer.ScrollableOption`) on cartesian charts: the chart
  shows the first 20 categories (`ScrollWindow`) above a small chart of all of them, where a band marks the visible
  ones; dragging on it scrolls, the mouse wheel on the chart zooms.
