# Layout

The layout says where each visual of a page goes. It is saved in the report, with the page (`ReportPage.Layout`), and described without
WPF: another client can place the visuals the same way.

A page is a **grid** by default: its items share the room, without gaps. It can also be **[free](#free-pages)**: each visual has its place
and its size, to the pixel, and may cover another, as in Power BI.

## Bands

A dashboard is a stack of **bands**, each with a mode:

![Three bands: Fit with an item of 4 columns, one taking the rest and one of 3 columns; Wrap with items breaking lines; Scroll with items on one line](../images/dashboard/bands.png#only-light)
![Three bands: Fit with an item of 4 columns, one taking the rest and one of 3 columns; Wrap with items breaking lines; Scroll with items on one line](../images/dashboard/bands-dark.png#only-dark)

| Mode | Items | Size of an item |
|---|---|---|
| `BandMode.Fit` | A grid of 12 columns filling the width, in lines | `ColumnSpan` in columns, `RowSpan` in rows |
| `BandMode.Wrap` | Side by side, breaking lines when the next one does not fit, then sharing what is left on each line | At least `DashboardPanel.MinItemWidth`, or `Width` in pixels |
| `BandMode.Scroll` | On one line, scrolling sideways when they do not fit | The same as Wrap |

## Items are greedy

An item without a size **shares the room its neighbours leave**: a dashboard never has a gap. An item with a size
keeps it, the others take the rest. When every item of a line has a size, the room left is a **free space**, which the
dashboard offers to fill.

## Lines and containers

A Fit band is a stack of lines. A line is an item, or a container of items and containers:

- `LayoutNode.Row(...)`: side by side;
- `LayoutNode.Column(...)`: stacked.

Along a container, items with a size keep it and the others share the rest; across it, every child takes the whole
room. An item with a `RowSpan` sets the height of its line, and the items next to it stretch.

```csharp
new PageLayout
{
    Bands =
    [
        new BandLayout
        {
            Items =
            [
                new LayoutNode { VisualId = title.Id, RowSpan = 1 },                         // (1)!
                LayoutNode.Row(
                    new LayoutNode { VisualId = map.Id, ColumnSpan = 6, RowSpan = 6 },        // (2)!
                    LayoutNode.Column(LayoutNode.Item(sales.Id), LayoutNode.Item(margin.Id))), // (3)!
            ],
        },
        new BandLayout
        {
            Mode = BandMode.Scroll,
            Items = [LayoutNode.Item(a.Id), new LayoutNode { VisualId = b.Id, Width = 360 }],
        },
    ],
};
```

1. A whole line, one row high.
2. The left half, six rows high.
3. Two items stacked beside it, sharing its height.

| `PageLayout` | Default |
|---|---|
| `Columns` | 12 |
| `RowHeight` | 110 pixels |

## Narrow screens

On a narrow dashboard, Fit bands show fewer columns: one under 600 pixels, six under 960 (`ColumnTier.Defaults`, set
with `DashboardPanel.ColumnTiers`).

![The sample's dashboard on a narrow window: one item per line](../images/dashboard/narrow.png#only-light){ width="320" }
![The sample's dashboard on a narrow window: one item per line](../images/dashboard/narrow-dark.png#only-dark){ width="320" }

Spans are scaled to the tier, and a line whose items would get less than 3 columns each is broken into several lines.
Only the display adapts: the saved layout does not change, and a resize made on a narrow screen is saved in the
layout's columns.

## Free pages

A free page has no edges: it goes on in every direction, and visuals go anywhere on it, at negative positions too. It opens on its visuals:

| `PageDisplay` | |
|---|---|
| `Page` | They all show (default) |
| `Width` | They fit the width, and the page scrolls down |
| `ActualSize` | A pixel of the page is a pixel of the screen |

They are made smaller to fit, never larger: users [zoom](using.md#zoom-and-move-the-page) for that. In a read-only dashboard, the page ends with its visuals.

The items are listed from back to front:

```csharp
new PageLayout
{
    Free = new FreeLayout
    {
        Items =
        [
            new FreeItem { VisualId = sales.Id, X = 20, Y = 20, Width = 800, Height = 500 },
            new FreeItem { VisualId = total.Id, X = 600, Y = 40, Width = 200, Height = 120 }, // over the chart
        ],
    },
};
```

End users switch from one to the other in the menu of the page. Made free, the visuals of a grid stay where they are on the screen. Made a
grid, a free page becomes the closest grid: the gaps and what covers another disappear. It is one change, which undo takes back.

New pages are grids; set `NewPageLayout="Free"` on the `ReportEditor` or the `DashboardView` to make them free.

From code, `DashboardView` has `SetLayoutKind`, `SetPageDisplay`, `AddFree`, `MoveSelectedBy`, `AlignSelected`,
`DistributeSelected` and `StackSelected`. The rules are pure functions in `FreeLayoutEngine` (package `EasyBI`), conversions included
(`FromGrid`, `ToGrid`), usable without any UI.

## Change it from code

`DashboardView` has methods that keep the layout consistent and make one undo step each: `AddNextTo`, `AddIn` (a free
space), `InsertLine`, `SetAutoSize`, `SetVisual`, `InsertBand`, `RemoveBand`, `SetBandMode`. Group several into one
step with `BeginEdit`:

```csharp
using (var edit = dashboard.BeginEdit())
{
    var item = dashboard.AddNextTo(anchor, ItemSide.Right);
    dashboard.SetVisual(item, visual);
    edit.Commit();
}
```

??? info "Lower levels"
    - `DashboardLayout` (static) changes the layout of any `DashboardPanel`: `AddNextTo`, `MoveNextTo`, `InsertAt`,
      `MoveTo`, `Resize`, `ResizeWidth`, `SetAuto`, `Remove`, `InsertBand`, `RemoveBand`, `SetBandMode`, `Update`,
      `Capture`, `GetLayout`, `SetLayout`.
    - `PageLayoutEngine` (package `EasyBI`) holds the rules as pure functions on the records, usable without any UI.
    - `DashboardPanel` shows a layout on its own (`Layout`, children matched by `DashboardPanel.ItemId`), and exposes
      hit tests for interactions: `EdgeAt`, `FlowIndexAt`, `FreeSpaces`, `CaptureGeometry`. The geometry is a pure
      function, `BandArrangement.Arrange`.
