# Dates and numbers on the axis

A horizontal axis places its values **side by side**, like the bars of regions, or **along a scale**, like dates on a
calendar: the place of a month without data stays empty, and the labels are round dates, as many as fit.

```csharp
new VisualDefinition
{
    Model = "sales",
    Type = VisualType.Bar,
    Axis = [new("Date", DateGrain.Month)],
    Values = [new("Amount")],
    AxisScale = AxisScale.Continuous,   // (1)!
};
```

1. Bars stand side by side unless the visual asks for a scale.

| `AxisScale` | The axis |
|---|---|
| `Auto` | A scale for lines and areas over dates, in their order; categories otherwise. |
| `Categories` | Always side by side, in the order of the visual's sort, each with its label. |
| `Continuous` | A scale of dates or numbers, in their order whatever the sort. |

In the designer, this is the **Horizontal axis** setting of the visual, shown when its axis holds a single field of dates
or numbers.

`Auto` keeps categories when the chart also has bars, or when it is sorted on something else than its dates (on a
measure, or from the latest date). Whatever the setting, an axis keeps its categories when it holds
[several fields](axis-fields.md), texts, an empty value or a single value; so do pies, donuts and waterfalls.

??? info "For connector authors"
    `X.Kind` of the description is `Date` or `Number`, and each point tells where it stands (`PointDescription.X`): for a
    date, milliseconds since 1970 (`DatePosition`). `ChartFitting.DateTicks` gives the labels of the dates for the part of
    the axis that shows, `ChartFitting.CategoryWidth` the room of the bars.
