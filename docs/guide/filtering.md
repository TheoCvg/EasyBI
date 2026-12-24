# Filters

Filters keep the rows that matter: the last 12 months, three regions, the sales over 1,000 €. They run inside the
query, in the database.

| Filter | Set by | Applies to |
|---|---|---|
| **Global filter** | The filter bar | Every visual of its model |
| **Visual filter** | The designer's *Filters* well | Its visual |
| **Selection** | A click on a chart | The other visuals: see [Cross-filtering](cross-filtering.md) |

## The filter bar

![The filter bar: Date in the last 12 months, Region in three values, and the button to add a filter](../images/filtering/filter-bar.png#only-light)
![The filter bar: Date in the last 12 months, Region in three values, and the button to add a filter](../images/filtering/filter-bar-dark.png#only-dark)

A `FilterContext` holds the filters of a dashboard. Set it once on a container (it is inherited): the filter bar edits
it, and every `VisualView` inside applies it.

```xml
<DockPanel bi:VisualView.FilterContext="{Binding Filters}"> <!-- (1)! -->
    <bi:FilterBar DockPanel.Dock="Top" Context="{Binding Context}" />
    <bi:DashboardView Context="{Binding Context}" />
</DockPanel>
```

1. `public FilterContext Filters { get; } = new();` in your view-model.

Global filters are saved with the report, in `ReportDefinition.Filters`:

```csharp
var report = dashboard.Capture() with { Filters = Filters.SavedFilters };   // save
Filters.Load(report.Filters);                                               // open
```

A page can have filters of its own, `ReportPage.Filters`: a `DashboardView` applies them with those of the report while it shows that page.

## What can be filtered

### Values

Any column can be filtered on a list of values, checked as in Excel: every value is checked at first (no filter),
unchecking one leaves it out, and **(Select all)** is checked, unchecked or partly checked. The list shows thousands of
values without slowing down and offers a search from 8 values on; while searching, **(Select all search results)**
and checking a value found filter on the values found, unless **Add current selection to filter** keeps the others.
A selection is saved as the shorter list: the values kept (`In`) or those left out (`NotIn`). Every value unchecked
keeps no row (`In` without values).

A filter of the report or of a page stays in the report before it is filled in, for a reader to do it (`NotIn` without values, `ReportFilter.Empty`).

A filter lists the first 10,000 values (`DistinctValuesRequest.DefaultLimit`). Beyond, it says so, and its search asks
the model for the values containing the longest word typed (`DistinctValuesRequest.Search`): a column of a million
customers stays searchable. The values not listed keep the state of the filter: kept when it filters "all except",
left out when it filters "one of". `QueryableSemanticModel` searches in the `IQueryable` (`value.ToLower().Contains(...)`,
translated to SQL by EF Core), so the model's search follows the database's rules for accents.

```csharp
new FilterSpec("Region", FilterOperator.In, ["Nord", "Sud"])
new FilterSpec("Channel", FilterOperator.NotIn, ["Web"])
new FilterSpec("Channel", FilterOperator.In, [])          // no row
```

### Periods

A date is filtered on a **period** rather than a list of values:

| Period | `FilterSpec` |
|---|---|
| Between two dates (an end may stay open) | `PeriodFilters.Between("Date", new DateOnly(2024, 1, 1), null)` |
| The current day, month, quarter or year | `PeriodFilters.Relative("Date", FilterOperator.Current, DateGrain.Year)` |
| The last *n*, the current one included (*last 12 months*) | `PeriodFilters.Relative("Date", FilterOperator.Last, DateGrain.Month, 12)` |
| The *n* previous complete ones (*last month*) | `PeriodFilters.Relative("Date", FilterOperator.Previous, DateGrain.Month)` |

Relative periods are resolved when the query runs: a saved report keeps showing the last 12 months. The date is
compared with the period's bounds (`date >= start AND date < end`), so the database can use an index on it.

### Numbers

A column of numbers is filtered on its values, or compared with numbers, row by row:

```csharp
NumericFilters.Range("Quantity", 10, null);                                   // Quantity >= 10
NumericFilters.Compare("Quantity", FilterOperator.LessThan, 5);               // Quantity < 5
```

Operators: `GreaterThan`, `GreaterThanOrEqual`, `LessThan`, `LessThanOrEqual`, `Range` (inclusive, an end may stay
open).

### Groups

A visual also filters its groups by a value: *regions whose revenue ≥ 10,000*, *customers with more than 3 products*. A
filter on a column does it when it has an **aggregation**, a filter on a measure always does. The comparison runs after the
grouping (a SQL `HAVING`), before the sort and Top N.

```csharp
NumericFilters.Compare("Amount", FilterOperator.GreaterThanOrEqual, 10_000)                   // the sales of 10,000 or more
NumericFilters.Compare("Amount", FilterOperator.GreaterThanOrEqual, 10_000, Aggregation.Sum)  // the groups of 10,000 or more
NumericFilters.Compare("Product", FilterOperator.GreaterThan, 3, Aggregation.DistinctCount)
NumericFilters.Compare("MarginRate", FilterOperator.LessThan, 0.1)                            // a measure
```

In the designer, a column dropped on *Filters* takes its default aggregation; the first list of its editor picks another
one, or **Each row**.

!!! note "Only in a visual"
    The groups are those of a visual, so the filter bar offers the columns, filtered row by row, and no measure.

### First or last values

A visual can keep the first or the last values of a column by a measure (Power BI's Top N filter): *the 10 products that sell most*,
*the 3 regions with the lowest margin*. The column does not have to be shown.

```csharp
TopFilters.Top("Product", 10, new("Amount"))                        // the 10 products with the highest revenue
TopFilters.Bottom("Region", 3, new("MarginRate"))                   // the 3 regions with the lowest margin
TopFilters.Top("Customer", 5, new("Amount", Aggregation.Average))   // by the average of a column
```

The values are found by a query of their own, then the visual is filtered on them: a matrix, its totals and its comparisons over time only
have these. They are ranked among the rows that the other filters keep, those of the page and the elements picked in other visuals included;
a condition on groups applies after. With a tie, the first values in their order are kept.

It is not the **Top N** of the visual (`VisualDefinition.Top`), which keeps its first rows once sorted.

!!! note "Only in a visual"
    The filters of a page or of the report cannot rank. A source of your own gets such filters from
    `QuerySemanticModel.GetDataAsync` already replaced by the values; an `ISemanticModel` written from scratch has to find them
    (`FilterOperator.Top`, `FilterOperator.Bottom`, `FilterSpec.By`).

## Describe a filter

`PeriodFilters.Describe(filter)` and `NumericFilters.Describe(filter)` give the text the filter bar shows, in the
user's language: *Last 12 months*, *≥ 10,000*.
