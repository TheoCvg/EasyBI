# Dashboard

A dashboard shows several visuals that users arrange themselves: they drag fields onto it to make visuals, move and
resize them, filter them all at once, and click a chart to filter the others.

![The sample's dashboard tab: the filter bar, the field list and the dashboard, numbered 1 to 3](../images/dashboard/overview.png#only-light)
![The sample's dashboard tab: the filter bar, the field list and the dashboard, numbered 1 to 3](../images/dashboard/overview-dark.png#only-dark)

| | Control | Role |
|---|---|---|
| **1** | `FilterBar` | Global filters and the summary of the selections: see [Filters](../guide/filtering.md). |
| **2** | `FieldList` | The fields to drag onto the dashboard to make visuals. |
| **3** | `DashboardView` | The visuals, texts and images, arranged in bands. |

## Show it

```xml
<DockPanel bi:VisualView.FilterContext="{Binding Filters}"> <!-- (1)! -->
    <bi:FilterBar DockPanel.Dock="Top" Context="{Binding Context}" />
    <bi:FieldList DockPanel.Dock="Left" Width="210" Context="{Binding Context}" />
    <bi:DashboardView Context="{Binding Context}" Report="{Binding Report}" /> <!-- (2)! -->
</DockPanel>
```

1. Shared by the filter bar and every visual: global filters and [cross-filtering](../guide/cross-filtering.md).
2. Two-way: every change users make comes back into `Report`, a `ReportDefinition`.

Each part is optional: a dashboard without a field list is arranged with its "+" buttons, one without a filter context
does not cross-filter.

## Save and open

A dashboard shows a `ReportDefinition`: its [pages](#pages), each with its visuals, its filters and its [layout](layout.md), and the
measures, columns and variables they share. It is saved as JSON, in the [`easybi/v2` format](../reference/report-format.md):

=== "Bound"

    ```csharp
    public ReportDefinition Report { get; set; } = new();   // raises PropertyChanged

    File.WriteAllText(path, ReportSerializer.Serialize(Report));
    Report = ReportSerializer.Deserialize(File.ReadAllText(path));
    ```

=== "Code-behind"

    ```csharp
    File.WriteAllText(path, ReportSerializer.Serialize(dashboard.Capture()));
    dashboard.Load(ReportSerializer.Deserialize(File.ReadAllText(path)));   // (1)!
    ```

    1. A new undo history starts. `ReportLoaded` is raised.

!!! tip "The layout is optional"
    A page without a layout, such as one written by hand, shows its visuals two per line.

## Pages

A dashboard shows one page of its report: the first one, or the one named by `PageId` (two-way).

```csharp
var report = new ReportDefinition
{
    Title = "Sales",
    Pages =
    [
        new() { Id = "overview", Title = "Overview", Visuals = [revenueByMonth, topCustomers] },
        new() { Id = "north", Title = "North", Visuals = [revenueByCity], Filters = [northOnly] }, // (1)!
    ],
};
dashboard.Load(report);
dashboard.PageId = "north"; // (2)!
```

1. The filters of a page are added to those of the report, while the page shows. The dashboard gives them to the `FilterContext`
   around it (`FilterContext.PageFilters`), and saves in the page those changed by `FilterContext.SetPageFilter` and
   `RemovePageFilter`, as one change that can be undone.
2. Showing another page is not a change of the report, and clears the selections made in the charts. Undoing a change shows the page it
   was made on.

!!! note "One dashboard per filter context"
    A `FilterContext` holds the filters of one page: give each dashboard its own when several show pages with filters.

`Capture()` gives the whole report, the pages that are not shown included.

## Read-only

```xml
<bi:DashboardView Context="{Binding Context}" Report="{Binding Report}" IsReadOnly="True" />
```

No editing chrome, no editing command, no selection. Clicks keep cross-filtering, and ⛶ enlarges a visual over the page. `IsReadOnly` is inherited, so item
templates can use it.

## Performance

Only the visuals in or near the visible part of the dashboard query their data; the others query when they scroll into
view. A change of filters or data costs them one query then.

| Property | |
|---|---|
| `ViewportMargin` | How far ahead items load, in viewport sizes (1 by default: a screen above and below). |
| `LoadsVisibleItemsOnly` | `false` loads every visual, to print or export the whole dashboard. |

## Next

<div class="grid cards" markdown>

- **[What users do](using.md)**

    Build visuals from fields, move, resize, select, copy and paste, undo.

- **[Layout](layout.md)**

    Bands, columns and lines; what the layout looks like in code.

- **[Customizing](customizing.md)**

    Behaviors, events, commands, styles and slots.

</div>
