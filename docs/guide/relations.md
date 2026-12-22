# Relations between models

A page often shows several models: sales, customers, stock. Tell EasyBI what they have in common, and a filter on one
filters the visuals of the others.

```csharp
EasyBIContext.Create()
    .AddModel(sales)
    .AddModel(customers)
    .Relate("sales", "CustomerId", "customers", "Id");   // each sale belongs to a customer
```

With *Country = France* on the customers, the visuals of the sales now show the sales to French customers. So does a click on
France in a chart of the customers.

## Which way filters go

| Filter on | Sales | Customers |
|---|---|---|
| Customers: *Country = France* | Their sales to French customers | French customers |
| Sales: *March* | The sales of March | All of them |
| Sales: *March*, with `bothWays: true` | The sales of March | Those who bought in March |

By default, as in Power BI, filters go from the side with one row for each value (the customers) to the side with many (the
sales). `bothWays: true` lets them go back too.

They also go through several relations: a filter on the countries reaches the customers, then their sales.

Two models with many rows for each value can be related as well, such as sales and budgets on their region:

```csharp
.Relate("sales", "Region", "budgets", "Region", bothWays: true)
```

## What goes through

- The filters of the page: those of the [filter bar](filtering.md) and the [elements picked](cross-filtering.md) in visuals, with
  their [variables](variables.md). The data of the variables follow the filter bar too, not the elements picked.
- Not the filters of one visual, nor those on a measure (*Revenue > 1000*), which compare the groups of each visual.

A sale without a customer, or of one that the customers do not have, has a blank country, as in Power BI: *Country = France* leaves it
out, *Country is not France* keeps it. The filter bar shows the countries of the customers: unchecking one leaves out those sales too
(`NotIn` with the missing value). A filter written in code or saved before keeps its meaning until the user changes it.

## Fields of several models in a visual

Once related, the models also meet inside a visual: the sales by the country of their customer, or the sales next to the budget of
each country.

```csharp
new VisualDefinition
{
    Model = "sales",
    Axis = [new("customers.Country")],                       // a column of another model: its name in front
    Values = [new("Amount"), new("budgets.Amount")],
}
```

In the report editor, the Data pane shows every model with its fields under it: those of a related model go in the visual like its own (a `FieldList` elsewhere lists them after the model's own with `ShowRelated`). A field of a
related model can also be dropped on a visual of a dashboard.

Each value follows the relations of its own model, as in Power BI:

| Axis | Value | Result |
|---|---|---|
| A column of the customers | Sales | The sales of these customers; a blank row for those without one, or of an unknown one |
| A column of the customers | None | Every customer, with or without sales |
| A column of the countries | Sales and budget | Both, side by side, even for a country with a single one of them |
| A column of the sales (*Product*) | Budget | Refused: the budget says nothing of the products |

Each model runs its own query, and EasyBI puts the results together. So it refuses, with a message, what it cannot compute that way rather
than show a wrong number: a distinct count or a measure in C# (`g => ...`) by a column of another model. A model that does not run
queries (a server answering for a whole visual) only shows its own fields.

Compared with another period, a value moves the dates of its own model: the page filter *Signed up in 2024* keeps the same customers a year
earlier, and a value that no date reaches (the budget, when only the sales are filtered by date) has no other period.

### Measures over several models

A [calculated measure](calculated-measures.md) reads the fields of the related models as well, which the formula editor offers with those of the
model: what was done over what was planned.

```
[Amount] / [Amount (Budget)]
SUM([Amount]; [Channel] = "Web") - SUM([Amount (Budget)])
```

In the report, the fields of another model have its name in front: `[Amount] / [budgets.Amount]`.

- Each value is computed by its own model, with the filters that reach it, then the formula puts them together: for each group, and again for each total. The
  rate of Europe is its sales over its budget, not a sum of rates.
- An aggregation reads the rows of one model: `SUM([Amount] * [Amount (Budget)])` is refused. To multiply row by row, first
  [take a column from the other model](report-columns.md#columns-from-another-model).
- The rules of the table above apply to each value: a measure that reads the budget cannot be shown by product.
- A country without a budget has no rate, nor a difference: write `IF(ISBLANK([Amount (Budget)]); 0; [Amount (Budget)])` to count it as 0.
- Compared with another period, the values that a date reaches move, and the others stay: relate both models to a calendar to move both.
- The formulas of columns and variables only read their own model. A variable can use a measure that reads several.

### Dates

A calendar has one row for each day. A period it keeps is compared on the days it has in the other one: the working days of April 2024, if it only has those.
Relate a calendar to the dates themselves (`Relate("sales", "Date", "calendar", "Date")`): through a number such as 20250131, a filter on its years says nothing of
the dates of the sales, which then have no other period.

A total to date (since the start of the year) starts before the dates kept by the filters, also when a calendar keeps a period such as *Quarter = 2*: all its
days from the first one to the last, in each year. It keeps the other conditions: with *Day worked = Yes*, it only adds up the days worked. On a date where its model has no row, it
stays at its last value.

When several paths of relations lead from a model to another (a sale has the country of its customer and the one of its store), a visual
cannot group the first by the columns of the second: it says so. A filter on these countries keeps the sales that match by every path.

An element picked in such a visual filters each model by its own fields: a bar *France* of the sales also filters the visuals of the customers.

## How it works

Each model keeps its own source: one may be a database, the other a list in memory or a server. EasyBI asks the filtered
model which values it keeps, then filters the other on them. It asks once for the same filters, until
[`RefreshData`](semantic-model.md#when-the-data-changes) (as long as the model is the same object), and not at all when the filter lists the values of the common
column itself.

!!! warning "Many values"
    A filter that keeps 100,000 customers sends their 100,000 identifiers to the model of the sales. When both are in the same
    database, a column of the sales (`s => s.Customer.Country`) is faster: the join stays in SQL.

Two models are related once, on columns holding the same type of values; `Relate` throws otherwise. The values must be written the same way on both
sides, case included: a customer of `fr` has no country when the countries have `FR`, even when their database ignores case.

??? info "In code"
    `context.Relations` holds the relations (`ModelRelation`, data only). Without WPF, `RelationContext` gives the filters to add to a visual:

    ```csharp
    var relations = new RelationContext();
    relations.Add(new ModelRelation("sales", "CustomerId", "customers", "Id"));

    var source = new SetSource(name => models.FirstOrDefault(m => m.Metadata.Name == name));
    var added = await relations.FiltersAsync("sales", model => filters.FiltersFor(visual, model), source, variables);
    visual = visual with { Filters = [.. visual.Filters, .. added] };
    ```

    `RelatedSemanticModel` is a model with the fields of the related ones, which a visual of several models queries; its `FilterAsync` adds the
    filters of the page:

    ```csharp
    ISemanticModel? Find(string name) => models.FirstOrDefault(m => m.Metadata.Name == name);
    var related = models.OfType<QuerySemanticModel>().ToDictionary(m => m.Metadata.Name, m => new RelatedSemanticModel(m, relations, Find));

    // A filter may have fields of several models: the source gives each with those of the others
    var source = new SetSource(name => related.TryGetValue(name, out var found) ? found : Find(name));
    var model = related["sales"];
    visual = await model.FilterAsync(filters.Apply(visual), m => filters.FiltersFor(visual, m), source, variables);
    var data = await model.GetDataAsync(visual.ToDataRequest(model.Metadata));
    ```

    Pass `model.Metadata` to `FilterContext.Select`, so that the elements picked filter the model of each field. `EasyBIContext.WithRelated`
    gives this model in WPF.

    In WPF, the filters of an [`InteractionContext`](../customization/visual-menu.md) include them; elsewhere, give this visual as its `queried` one.
