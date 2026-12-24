# Look of a visual

The title, the frame, the axes, the data labels and the colors of a visual are set in the **Format** tab of the editor, or in code with
`VisualDefinition.Format`. Everything is optional: what is not set takes the look of the [theme of the report](../customization/report-themes.md), then
EasyBI's.

```csharp
new VisualDefinition
{
    Title = "Revenue by region",
    Model = "sales",
    Axis = [new("Region")],
    Values = [new("Amount")],
    Format = new VisualFormat
    {
        Title = new() { Subtitle = "In euros", FontSize = 18, Alignment = TextAlign.Center },
        Frame = new() { Background = "#FFF8E7", CornerRadius = 12 },
        YAxis = new() { Title = "Revenue", Minimum = 0, NumberFormat = "#,##0,K" },
        DataLabels = new() { IsShown = true },
        Colors = [new("Region", "#D64550") { Value = "North" }],
    },
}
```

## The Format tab

Its settings are in cards that unfold. The search box shows only the settings matching a text. **↺** gives a card its default settings
back (those of the report's theme, if it has one), in one change that can be undone; for the title, it restores the look and keeps the texts.

| Card | Settings |
|---|---|
| Title | Title, subtitle (both can show [variables](../guide/variables.md)), size, alignment, color |
| Visual | Sort, Top N, scale of a gauge |
| Horizontal axis | Show, title, [scale](axis-scale.md), grid lines; minimum, maximum and number format when it is an axis of numbers |
| Value axis, Right axis | Show, title, minimum, maximum, number format, grid lines |
| Legend | [Its place](legends.md) |
| Data labels | Show, position, number format |
| Colors | One per series or category |
| Tooltips | [What they show](tooltips.md) |
| Background and border | Background, border, rounded corners |
| Renderer options | The [options of the connector](../customization/connectors.md#renderer-options) |

A card only shows when the type of the visual uses it. A setting that the renderer does not draw is greyed. The colors of the values
by rules stay with [each value](conditional-formatting.md).

## Axes

- Hiding an axis hides its labels and its title, and gives their room to the plot. Its grid lines are a setting of their own.
- The minimum and the maximum apply to an axis of numbers. Bounds that contradict each other are ignored.
- A small chart leaves the titles of its axes out.

## Data labels

The values are written on the bars, the points and the slices. `Position` is `Auto`, `OutsideEnd`, `InsideEnd`, `Center` or
`InsideBase`; the bars of a stack write theirs inside, and a waterfall over its steps. Labels that would cover each other are left out.

## Colors

A color goes with **its value**, not with its place: "North" keeps its color whatever the sort and the filters. `DataColor` names

- a value of the legend, or of the axis when it has a single field and the chart a single value: `new("Region", "#D64550") { Value = "North" }`
  (`Value` is the invariant text of the value, empty for a missing one);
- a measure, by its key: `new("Amount", "accent")`;
- a value of the legend for one measure among several: `new("Channel", "#D64550") { Value = "Web", Measure = "Amount" }`.

A color is `#RRGGBB`, or one of the theme's, which follows light and dark themes: `accent`, `success`, `warning`, `error`, `muted`, and
the colors of the charts from `series1` (`ThemeColors.Series(1)`). The color of a [conditional format](conditional-formatting.md) wins
over the one of a category.

The steps of a waterfall keep the colors of their direction.

## Number formats

They are those of .NET: `#,##0.00`, `0.0%`, `#,##0,K` for thousands. A comma before the decimal point divides by a thousand:
`#,##0,.0K`.

## Background and border

On a dashboard, the frame of the visual replaces the look of its card. A `VisualView` of your own draws it around its content; set
`ShowFrame="False"` when what holds the view does it, with a `VisualFrame`.
