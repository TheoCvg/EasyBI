# Scatter charts

A scatter chart crosses **two measures**: revenue against margin, one point per customer. A third measure can give the
size of the points, and a legend their color.

```csharp
new VisualDefinition
{
    Title = "Customers: revenue and margin",
    Model = "sales",
    Type = VisualType.Scatter,
    Axis = [new("Customer")],        // (1)!
    Legend = new("Region"),          // (2)!
    X = new("Amount"),
    Values = [new("Margin")],        // (3)!
    Size = new("Quantity"),          // (4)!
};
```

1. The detail: a point per customer. Without it, there is a point per value of the legend.
2. Optional: the color of the points.
3. The vertical axis. With several measures, each one is a series.
4. Optional: the area of a point follows its value.

## In the designer

The wells of the type **Points** are *Detail*, *Legend*, *X axis*, *Y axis* and *Size*. X axis and Size take one measure: a
new one replaces it. A measure moves from one to another by dragging its chip, with its settings.

- **Tooltips** show the detail, then the measures of the three wells.
- A **click** on a point filters the other visuals on its detail (and its legend).
- Points that cover each other let see through when they have a size; a click takes the one whose center is the closest.

## Without a measure on X

The points stand on the categories of the *Detail* well, as bars would:

```csharp
Type = VisualType.Scatter, Axis = [new("Region")], Values = [new("Amount")],
```

This is also how a measure is drawn as points in a [combined chart](combined-charts.md). With a measure on X, the series
are all points: their categories have no order to draw a line along.

??? info "For connector authors"
    `X.Kind` of the description is `Number`, `X.MeasureKey` names the measure, and each point has its place (`PointDescription.X`) and its `Size`.
    `ChartFitting.PointSize(visual.Size, point.Size)` gives its diameter. The n-th point of a series is still the one
    of the n-th category, which names it: `host.Select` and `host.TooltipFor` take its index.
