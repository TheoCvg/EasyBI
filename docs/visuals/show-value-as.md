# Show value as

A value can be shown against a total, as in Power BI: each region's share of the revenue, each channel's share within its region.
Every choice comes from a catalog your application extends with its own.

## In the editor

In the menu of a value (`▾` on its chip), **Show value as**; or under the wells once it is selected.

| Choice | The value of each element against |
|---|---|
| **No calculation** | Nothing: the value itself |
| **% of grand total** | The value of everything the filters keep |
| **% of row total** | The value of its row: its category of the axis, all the values of the legend together (100% stacked bars) |
| **% of column total** | The value of its column: its value of the legend, all the categories together |

Drop the same value twice to show it with and without a share: *Revenue* and *Revenue (% of grand total)*.

**A total is the measure over all its rows**, not a sum of the values shown: an average is compared with the average of all the
sales, a distinct count with the distinct count of all of them.

**The Top N and the filters on values choose what is shown, not what it is a share of**: the 5 best regions are each a share of
all the regions, and together make 62% of the revenue rather than 100%. The filters on rows (the filter bar, the filters of the page,
a value filter of the visual) apply to the total too.

**In a matrix**, the rows are the axis and the columns the legend. Showing the cells as a % of the row total, the totals of the rows are
100% and those of the columns their share of the grand total, as in Power BI.

A share can be of a value compared over time: *Revenue Y-1 (% of grand total)* is the share of each region in last year's revenue
(see the [limits](#limits)).

## In the report

```json
"values": [ { "measure": "Amount" }, { "measure": "Amount", "showAs": "PercentOfGrandTotal" } ]
```

`showAs` is the id of an entry of the catalog: `PercentOfGrandTotal`, `PercentOfRowTotal`, `PercentOfColumnTotal`, or one of your
application's. The column of the result has the key of the value followed by `%` and the id (`Amount%PercentOfGrandTotal`).

## Add your own

```csharp
ShowAsCatalog.Default.Add(new("acme.perThousand", new("Per thousand", ("fr", "Pour mille")),
    ShowAsTotal.Grand, (value, total) => value / total * 1000) { Format = "N1" });   // (1)!

ShowAsCatalog.Default.Remove(ShowAsIds.PercentOfColumnTotal);                     // not offered any more
```

1. The total it is against (`Grand`, `Row` or `Column`), and the number shown from the value and its total, both known. It runs on
   the results of the queries, not inside them: the totals are queried by the model.

The editor offers the entries of `EasyBIContext.ShowAs`, and a model computes with its own `ShowAs`: both are `ShowAsCatalog.Default`
unless you give them another one. A visual that uses an entry the catalog no longer offers still shows it, when it is one of EasyBI's.

## Limits

- **A share of a value compared over time needs a period**: the total of *Revenue Y-1* is the one of the year before the filtered
  period. Without a date filter (a slicer, a filter of the page or of the visual), a total with no date on the axis has no period to
  compare with, and the shares stay blank.
- **The total of a value added up over time** (since the start of the year, running total) is the total of the period, not added up.
- With a remote model, the entries an application adds travel with `DataSerializer.Serialize(ShowAsCatalog)`: the client offers
  them, the server computes them.
