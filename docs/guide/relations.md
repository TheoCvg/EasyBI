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

## How it works

Each model keeps its own source: one may be a database, the other a list in memory or a server. EasyBI asks the filtered
model which values it keeps, then filters the other on them. It asks once for the same filters, until
[`RefreshData`](semantic-model.md#when-the-data-changes) (as long as the model is the same object), and not at all when the filter lists the values of the common
column itself.

!!! warning "Many values"
    A filter that keeps 100,000 customers sends their 100,000 identifiers to the model of the sales. When both are in the same
    database, a column of the sales (`s => s.Customer.Country`) is faster: the join stays in SQL.

Two models are related once, on columns holding the same type of values; `Relate` throws otherwise.

??? info "In code"
    `context.Relations` holds the relations (`ModelRelation`, data only). Without WPF, `RelationContext` gives the filters to add to a visual:

    ```csharp
    var relations = new RelationContext();
    relations.Add(new ModelRelation("sales", "CustomerId", "customers", "Id"));

    var source = new SetSource(name => models.FirstOrDefault(m => m.Metadata.Name == name));
    var added = await relations.FiltersAsync("sales", model => filters.FiltersFor(visual, model), source, variables);
    visual = visual with { Filters = [.. visual.Filters, .. added] };
    ```

    In WPF, the filters of an [`InteractionContext`](../customization/visual-menu.md) include them; elsewhere, give this visual as its `queried` one.
