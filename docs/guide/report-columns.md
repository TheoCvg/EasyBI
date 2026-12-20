# Columns of the report

Users make columns from those of a model, without asking the developer: France, Belgium and Switzerland gathered as
*French-speaking*, amounts cut in bins of 100, a price multiplied by a quantity, the revenue of each customer.

## Groups and bins

In the field list, the **⊞** button of a column opens the editor:

- **Groups**: pick a group on the left, check its values on the right. A value is in one group. The others stay as they are, or are
  gathered under a name (*Others*). Numbers that stay as they are become texts: they sort as texts. A database needs the others gathered for
  the numbers that a model holds as `double` or `float` and for bins of a decimal width: the visual says so.
- **Bins**, for numbers: the width. They start from 0, and each one is named by its lower bound: 0, 100, 200... The editor suggests a
  width from the values.

The new column shows under the one it is made from. It goes anywhere a column of the model goes: on an axis, in a legend, in the
filters of a visual or of the page, in a formula, as a level of a [hierarchy](../visuals/hierarchies.md), even in another
column. Its **✎** and **✕** buttons change and delete it; the visuals follow. A filter on a group
that was renamed keeps the old name: pick the new one in it.

Dates are not grouped: they already have their years, quarters and months.

## Calculated columns

**+ Calculated column**, under the columns of the field list, opens the [formula editor](calculated-measures.md#created-by-your-users): a name, a
format and a formula computed **on each row**, from its columns, those of the report included.

| Formula | Gives |
|---|---|
| `[Quantity] * [Unit price]` | A number, summed like those of the model, or grouped by |
| `IF([Revenue] > 1000; "Large"; "Small")` | A text |
| `[First name] & " " & [Last name]` | Texts joined by `&`; a missing one adds nothing |
| `IF(ISBLANK([Region]); "Unknown"; [Region])` | Something else for a missing value |
| `IF(ISBLANK([Shipped]); [Ordered]; [Shipped])` | A date, with its years, quarters and months |
| `[Shipped] > "2024-12-31"` | Yes or no |

The language is the one of the [calculated measures](calculated-measures.md#the-formula-language), read row by row. What differs:

- It has no `SUM`, `COUNT`... nor measures, which compute one value for several rows: write a calculated measure for these. The
  [variables](variables.md) of the report are not read either.
- It reads the columns of its own model, at least one. Those of a related model are first [taken from it](#columns-from-another-model).
- Numbers of a `decimal` column stay exact: 99.99 × 3 is 299.97.
- `&` only joins texts, and both results of `IF` are of the same kind.

Like the others, it is computed inside the query, in SQL with EF Core, whatever the filters of the page.

## Columns from another model

When the model is [related](relations.md) to others, **+ From another model** takes a column from them:

| Relation | Column | Example |
|---|---|---|
| Several rows there for each one here | A measure, or a column put together by a sum, an average, a count... | The revenue of each customer, from the sales |
| One row there for each one here | The column as it is | The country of the customer, on the sales |

It is then a column like the others: cut the revenue in bins for the *number of customers by revenue*, write
`IF([Revenue] > 1000; "Large"; "Small")`, filter on it, or use it in a visual of the sales.

- It **ignores the filters of the page**, as in Power BI: a customer keeps its revenue, whatever the year shown. So it cannot use a measure
  that reads variables, which follow them.
- A row without any related one has no value: `IF(ISBLANK([Revenue]); 0; [Revenue])` counts it as 0.
- It goes through several relations (the revenue of a country, through its customers), but not when several paths lead to the model.
- Its numbers are floating-point ones, even from a `decimal` column: the exact arithmetic of [calculated columns](#calculated-columns) stops there.
- A model that does not run queries here (one of a server) can receive the totals of one that does, such as the revenue of its customers. It cannot
  be asked for its own.
- The related model is asked once, with one value for each row, until [`RefreshData`](semantic-model.md#when-the-data-changes).

!!! warning "In a database"
    The values come from another model, maybe another database: they are sent with the query. Bins, groups, filters, and formulas that only read
    such columns send the identifiers of each result: fine for thousands of rows, more than some databases accept for tens of thousands. To group by or add up the values themselves, or to mix them with columns of the database in
    a formula, the query takes 200 different values at most, and says so beyond. With thousands of customers, a column of the model
    (`c => c.Sales.Sum(s => s.Amount)`) leaves it all to SQL.

    Models related by a date with a time zone (`DateTimeOffset`) give no such column in a database: relate them by a date without one.

## In code

A report holds its columns (`ReportDefinition.Columns`), so one can be prepared for the users:

```csharp
var report = new ReportDefinition
{
    Columns =
    [
        new()
        {
            Name = "language", Caption = "Language", Model = "customers", Field = "Country",
            Groups = new() { Groups = [new("French-speaking", ["FR", "BE", "CH"])], Others = "Others" },
        },
        new() { Name = "ages", Caption = "Ages", Model = "customers", Field = "Age", Bins = new(10) },
        new() { Name = "fullName", Caption = "Full name", Model = "customers", Formula = "[FirstName] & \" \" & [LastName]" },
        new() { Name = "revenue", Caption = "Revenue", Model = "customers", From = new("sales", "Amount", DataType.Number, Aggregation.Sum) },
    ],
    Pages = [new() { Visuals = [new() { Model = "customers", Axis = [new("ages")], Legend = new("language"), Values = [new("Count")] }] }],
};
```

`Name` is what visuals and filters use. The model must not have a column of that name. The values of a group are written as in the
[filters](filtering.md), in invariant form: `"2024"`, `"true"`, `null` for the missing value.

A `DashboardView` loads and saves them with its document; without one, use `EasyBIContext.Columns`. They are copied with the visuals
that use them.

??? info "Without WPF"
    `ColumnContext` holds the columns of a report and gives the models that have them:

    ```csharp
    var columns = new ColumnContext();
    columns.Load(report.Columns);
    ISemanticModel model = columns.Apply(sales);       // its metadata and its data, with the columns of the report
    ```

    Those from another model need to know where the models are: `columns.Source = () => new SetSource(name => ...) { Relations = relations, Measures = measures };`.
    The request then carries their values (`ReportColumn.Values`), so the server of a model needs to know nothing of the others.

    They are computed inside the query, so a database does the work. A visual carries the definitions it needs
    (`VisualDataRequest.Columns`, `DistinctValuesRequest.Columns`): a server that hands its requests to its own models computes them without
    anything else to do.

## When the model changes

A column made from one that left the model is crossed out in the field list, and the visuals that use it show an error. Editing it
lets the user pick another column. The designer opens such a visual without the column. `EasyBIContext.Validate` and `ReportValidator.Validate` report it.
