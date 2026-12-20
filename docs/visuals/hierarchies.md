# Hierarchies

A hierarchy is a list of columns from the widest to the finest: *region, city, shop*, or *year, quarter, month, day*. On the
axis of a visual, it shows its first level, and users go down from there: the years, then the quarters of 2024, then
the months of its second quarter.

## Dates have one

A date put on an axis in the designer, or made into a visual on a dashboard, opens on its years. In code, the field names the hierarchy:

```csharp
Axis = [new("Date", DateGrain.Year) { Hierarchy = "Date" }],
```

The field itself is the level the visual opens on: with `DateGrain.Month`, the months of every year, then the days. Without
`Hierarchy`, the axis only has this level.

## Declare yours

```csharp
SemanticModel.For(sales, "sales")
    .Hierarchy("Geography", "Geography", s => s.Region, s => s.City, s => s.Shop)
    .Hierarchy("Calendar", "Date", new FieldRef("Date", DateGrain.Year), new FieldRef("Date", DateGrain.Month))
```

The first text is what users read, the second the name that reports save. A hierarchy under the name of a column of dates
replaces the one the column has by itself. The levels are columns of the model: declare or hide the columns first.

Users find the hierarchies in the field list, between the columns and the measures, and drop them on the axis of a visual.
`Drilling.Reference(hierarchy)` makes the field of an axis from one.

## Built by your users

**+ Hierarchy** in the field list opens a window where users pick the columns (those of the [report](../guide/report-columns.md) too), from the widest to the finest. They can change or
delete their hierarchies, not yours. One deleted, or without the level a visual opens on any more,
leaves the visual on that level alone. One with a column that your model no longer has shows crossed out in the list: no visual
can use it, but users can change or delete it.

They are saved in the report (`ReportDefinition.Hierarchies`) and copied with the visuals that use them. A `DashboardView` loads
and saves them with its document; without one, use `EasyBIContext.Hierarchies`, and pass each visual through `HierarchyContext.Clean` before saving it, so that it no
longer names a hierarchy that the user deleted. `HierarchyContext.Apply` gives the metadata of a
model with them, to explore them without WPF.

## What users do

The buttons at the top right of the visual, or its menu (a right click):

| Action | Result |
|---|---|
| **Click an element to see its detail** (the down arrow) then a click on an element, or **Go into** *2024* in its menu | The next level, for this element only: the quarters of 2024 |
| **Show the next level** | The next level for every element, in place of this one: the quarters of every year |
| **Add the next level** | The next level next to this one: each year with its quarters, as [several axis fields](axis-fields.md) |
| **Go back up** | Undoes the last move |

What the user went into shows next to the buttons. While the down arrow is off, a click selects an element as usual,
and [filters the other visuals](../guide/cross-filtering.md) on it and on what the user went into: *Lille* of the *North*.

- Levels are added up to what the type of visual takes: 3 fields for a bar chart, 1 for a pie.
- The sort follows the levels, on the hierarchy as on a measure.
- A report opens on the first level: where each user went is not saved.

In the designer, the **Hierarchy** setting of a field of the axis gives it a hierarchy it is a level of, or **This level only**; for a
date, **Granularity** is the level the visual opens on. An axis explores one hierarchy: a date added next to it is by month.

??? info "In code"
    `VisualView.DrillPath` is where the user is (null on the first level): bind it to keep it between two sessions, or set it to open a
    visual on a detail. It names its visual (`VisualId`) and the level it starts from (`From`): showing another visual in the view leaves
    it as it is, without effect. A visual written in code needs an `Id` of its own for its path to be found again in the next session. It is data only, and travels as JSON in the [context of a menu](../customization/visual-menu.md)
    (`InteractionContext.Drill`).

    Without WPF, `Drilling` does the same from the visual and the metadata of its model:

    ```csharp
    var metadata = HierarchyContext.Apply(model.Metadata, report.Hierarchies);
    var state = Drilling.StateOf(visual, metadata, path);            // null: no hierarchy
    var shown = Drilling.Apply(visual, state);                       // the visual to query and draw
    path = Drilling.Into(state, element);                            // or Next, Expand, Up
    ```
