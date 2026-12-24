# Semantic model

The semantic model says which columns of your data users can analyze, and under which names. EasyBI finds the columns in
the class of your rows; your code names them, formats them, hides some and adds measures.

<div class="grid" markdown>

```csharp
SemanticModel.For(sales, "sales", "Sales")
  // Date, Region, Channel, Quantity:
  // found in the class
  .Column(s => s.Product.Category)
  .Column(s => s.Product.Name,
          "Product")
  .Column(s => s.Amount, "Revenue",
          format: "#,##0 €")
  .Column(s => s.Margin,
          format: "#,##0 €")
  .Count("Number of sales")
  .Ratio(s => s.Margin, s => s.Amount,
         "Margin rate", "MarginRate",
         format: "P1");
```

![The fields of the sample's model in the designer: columns, then measures](../images/semantic-model/fields.png#only-light){ width="230" }
![The fields of the sample's model in the designer: columns, then measures](../images/semantic-model/fields-dark.png#only-dark){ width="230" }

</div>

## Columns

Every public property holding a value is a column: text, number, date, boolean, `enum`, `Guid`. Lists and objects
(`s.Product`) are not, and neither are, over a database, the properties without a setter or marked `[NotMapped]`. EasyBI
does not read the configuration of EF Core: hide the properties you ignore there (`Ignore(...)`), and those a projection to
your own class leaves empty.

Call `Column` for what the class does not say:

```csharp
.Column(s => s.Amount, "Revenue", format: "#,##0 €")                 // a caption, a format
.Column(s => s.UnitPrice, "Unit price", Aggregation.Average, "C2")   // (1)!
.Column(s => s.Year, aggregation: Aggregation.None)                  // (2)!
.Column(s => s.Product.Category)                                     // (3)!
.Column(s => s.Customer.Country, "Country", name: "Country")         // (4)!
.Column(s => s.Price * s.Quantity, "Total", name: "Total")           // (5)!
```

1. How its values are combined by default; users can pick another [aggregation](#aggregations) in the designer.
2. A number users group by instead of adding it up.
3. Navigation properties work: with EF Core, they become joins in SQL. A row without the object has no value.
4. The name is the member path by default (`Customer.Country`); give your own to keep reports stable when the class changes.
5. An expression is a column too; it needs a name.

The columns you declare come first in the list of fields, in the order of the code; the others follow.

What users can do with a column depends on its type:

| Type | Examples | Users can |
|---|---|---|
| Number | `int`, `decimal`, `double` | Add it up, average it... (Σ in the list of fields), group by it, filter on values or ranges (≥, <, between) |
| Number not added up | `Aggregation.None`; whole numbers named as identifiers (`Id`, `CustomerId`), by default | The same, but a double-click groups by it |
| Text | `string` | Group, filter on values, search among all of them |
| Other values | `enum`, `Guid`, `TimeSpan` | Group, filter on values (the first 10,000) |
| Date | `DateTime`, `DateOnly`, `DateTimeOffset` | Group by year, quarter, month or day; filter on periods (this year, last 12 months, between) |
| Boolean | `bool` | Group, filter on yes / no |

The aggregation only says what a column is **by default**. In any visual, users can group by a column of amounts, count the
customers of a region or the distinct products of a month: every column goes on the axis, in the legend, in the values
and in the filters.

| In a visual | A column is |
|---|---|
| Axis, legend | Grouped by: one group for each of its values. A measure has none. |
| Values, X, size, tooltip | Aggregated: as the model says, or counted when it says nothing; users pick another [aggregation](#aggregations) |
| Filters | Filtered row by row, or [group by group](filtering.md#groups) once aggregated |

Declare the columns before the formulas that read them: changing or hiding a column that a formula reads throws an
`InvalidOperationException`.

### Hiding columns

```csharp
.Hide(s => s.Id, s => s.InternalNote)   // these ones
.HideOtherColumns()                     // everything the code has not declared
```

A hidden column is out of the model: users do not see it, and no report nor request to a server can read it. The measures
you write in C# still can.

!!! warning "Columns are visible unless you hide them"
    A property added to the class becomes visible to users. When the class holds data they must not see, end the model with
    `HideOtherColumns()`: only what you declared is offered, whatever the class becomes.

### Hierarchies

```csharp
.Hierarchy("Geography", "Geography", s => s.Region, s => s.City, s => s.Shop)
```

Users go down a hierarchy level by level on the axis of a visual. Dates have one without declaring it: year, quarter, month, day. See
[Hierarchies](../visuals/hierarchies.md).

## Measures

A measure is a number computed for each group from its rows, for what an aggregated column does not say: a number of rows, a
rate. Users show it and filter on it; they cannot group by it.

```csharp
.Count("Number of sales")   // counts rows; its name is Count unless you give another
```

### Aggregations

Users choose how a column is combined: sum, average, min, max, count (of the rows that have a value) or distinct count. Add
your own to the catalog at startup, with a prefixed id that reports keep:

```csharp
AggregationCatalog.Default.Add(new("acme.range", new("Range", ("fr", "Étendue")),
    values => values.Max() - values.Min()));            // (1)!

AggregationCatalog.Default.Remove(Aggregation.Min);     // not offered any more
```

1. An expression over the numbers of a group, null for the missing ones. It runs inside the query: with EF Core, write what
   your database can translate.

The designer offers the entries of `EasyBIContext.Aggregations`, and a model computes with its own `Aggregations`: both are
`AggregationCatalog.Default` unless you give them another one. With a server, send the catalog of the model to the application with
`DataSerializer.Serialize(model.Aggregations)`, and read it there with `DeserializeAggregations`.

**Formats** are .NET format strings, applied in the user's culture: `N0` (`12,345`), `#,##0 €` (`12,345 €`), `C2`
(currency of the culture), `P1` (`12.3%`). Users can override them per visual, with [conditional
formatting](../visuals/conditional-formatting.md) too.

### Calculated measures

A ratio cannot be summed: the margin rate of a region is its total margin divided by its total revenue, not the
average of its sales' rates. Calculated measures are computed per group, inside the query:

| Method | For | Example |
|---|---|---|
| `Ratio` | A sum divided by a sum | Margin rate, average basket |
| `Measure`, with a lambda | Any aggregate expression | `g => g.Sum(s => s.Amount) - g.Sum(s => s.Cost)` |
| `Measure`, with a text | A formula users can read and rewrite | `SUM([Amount]; [Channel] = "Web") / [Amount]` |

Users create their own too. See [Calculated measures](calculated-measures.md).

## Names and captions

Every model and field has two labels:

| | Seen by | Example | Must |
|---|---|---|---|
| **Name** | Reports (JSON), your code | `sales`, `Amount`, `Product.Category` | Stay stable: saved reports refer to it |
| **Caption** | Users | `Sales`, `Revenue`, `Category` | Read well; can follow the language |

!!! warning "Renaming a property breaks saved reports"
    A field's name defaults to its member path. Before renaming a property of your class, give the field its old name
    explicitly (`name: "Amount"`), or saved reports will show the field as missing (`EasyBIContext.Validate` lists such
    problems).

Captions can follow the user's language: call `.Localize(MyStrings.ResourceManager)` and every caption becomes a
resource key. See [Localization](../customization/localization.md).

## Data sources

=== "In memory"

    ```csharp
    SemanticModel.For(sales, "sales", "Sales")   // any IEnumerable<T>
    ```

    Queries run in LINQ to objects, in parallel.

=== "EF Core (recommended)"

    ```csharp
    SemanticModel.For(() => dbFactory.CreateDbContext(), db => db.Sales, "sales", "Sales")
    ```

    Each query opens its own `DbContext` (from an `IDbContextFactory`) and disposes it: the visuals of a dashboard query
    in parallel.

=== "Shared IQueryable"

    ```csharp
    SemanticModel.For(dbContext.Sales, "sales", "Sales")
    ```

    One `DbContext` for every query: they run one after another, since a `DbContext` does not support concurrent
    operations.

Every visual becomes **one query**, with its filters, grouping, aggregates, sort and Top N inside the `IQueryable`. With
EF Core, that is one SQL statement: only the aggregated rows reach the application, whatever the size of the table.

??? example "The SQL of a visual"
    *Revenue by region, top 3*, on SQL Server, is roughly:

    ```sql
    SELECT TOP(3) [s].[Region], SUM([s].[Amount])
    FROM [Sales] AS [s]
    GROUP BY [s].[Region]
    ORDER BY SUM([s].[Amount]) DESC
    ```

    Keep the expressions of columns and measures translatable by your provider: a method call EF Core cannot translate fails
    when the visual queries.

## Several models

Add as many models as you need; the designer lets users pick one. Related on a column they have in common, they
[filter each other and share their visuals](relations.md): the sales by country of the customer, next to the budget.

```csharp
EasyBIContext.Create()
    .AddModel(salesModel)
    .AddModel(stockModel);
```

## When the data changes

Visuals cache their last result and query again only when their own query changes. When the rows change (an import,
another data source), tell them, from any thread:

```csharp
context.RefreshData("sales");   // the visuals of this model
context.RefreshData();          // every visual
```

## When a query fails

A visual whose query throws (a database out of reach, an expression EF Core cannot translate) or whose renderer throws
does not show the exception: it says it could not be displayed, with **Retry**, which runs the query again, and **See
what happened**. A `VisualQueryException` is the exception: its message, written for the end user, shows in the visual.

![A dashboard visual that could not be displayed: an error icon, the message, Retry and See what happened](../images/semantic-model/visual-failure.png#only-light)
![A dashboard visual that could not be displayed: an error icon, the message, Retry and See what happened](../images/semantic-model/visual-failure-dark.png#only-dark)

The details tell what failed (the query or the renderer) and give the visual, the version of EasyBI and the exception
with its stack trace, ready to copy into a bug report.

![The details of the failure: what failed, the exception's message and the technical details, with Copy and Close](../images/semantic-model/visual-failure-details.png#only-light)
![The details of the failure: what failed, the exception's message and the technical details, with Copy and Close](../images/semantic-model/visual-failure-details-dark.png#only-dark)

`EasyBIContext.VisualFailed` tells the application first: log the failure, say what happened in the user's words, or
keep the details from the user.

```csharp
context.VisualFailed += (_, e) =>
{
    logger.LogError(e.Exception, "Visual {Title} failed ({Stage})", e.Visual.Title, e.Stage);
    if (e.Exception is TimeoutException) e.Message = "The sales database is not answering. Try again in a moment.";
    e.ShowDetails = false;   // no technical details in production
};
```

`e.Stage` is `Query` or `Render` (with `e.Renderer`), and `e.Details` is the text the details show. The sample shows it
with its *Unavailable source* data source.

## Your own data source

A visual asks its model for **its data**, not for queries: `ISemanticModel.GetDataAsync` receives a
`VisualDataRequest` and answers with a `VisualData`. Where the data comes from, and how the request travels, is up to
the model: `SemanticModel.For` runs it in the application over an `IQueryable`; another model can send it to a server,
which answers with the visual's result.

| `VisualDataRequest` | |
|---|---|
| `Visual` | The visual, with the filters of its page and the selections of other visuals applied |
| `Measures` | The end user's calculated measures it uses, with those they use |
| `HasTooltips` | Whether its type shows tooltips, whose measures are queried with it |
| `Today` | The user's date: relative periods (this year, last 12 months) and comparisons with a year earlier |
| `UICulture`, `FormatCulture` | The cultures of the captions and of the texts of values in the result (null for the model's own) |

`VisualData` holds the visual's `ResultSet` and, for a matrix, its pivoted `MatrixData`. The request only holds data
that serializes; the drawing (chart data, theme, renderer) always stays in the application.

=== "A source that runs queries"

    ```csharp
    public sealed class SqlSalesModel : QuerySemanticModel
    {
        public override ModelMetadata Metadata { get; } = ...;

        public override Task<ResultSet> ExecuteAsync(AnalyticQuery query, CancellationToken cancellationToken = default)
            => ...; // filters, groups, aggregates, sort, Top and calculated measures

        public override Task<DistinctValues> GetDistinctValuesAsync(DistinctValuesRequest request, CancellationToken cancellationToken = default)
            => ...; // at most request.Limit values, those containing request.Search when it is given
    }
    ```

    `QuerySemanticModel` turns the request into `AnalyticQuery`s and composes their results: comparisons with a year
    earlier, year-to-date totals, the levels and totals of a matrix. Periods relative to today reach `ExecuteAsync` as
    date ranges, on the request's date. Throw a `VisualQueryException` to tell the end user why a visual has no right answer.

=== "A source that answers visuals"

    ```csharp
    public sealed class RemoteSalesModel(HttpClient http, ModelMetadata metadata) : ISemanticModel
    {
        public ModelMetadata Metadata { get; } = metadata; // (1)!

        public async Task<VisualData> GetDataAsync(VisualDataRequest request, CancellationToken cancellationToken = default)
        {
            using var content = new StringContent(DataSerializer.Serialize(request), Encoding.UTF8, "application/json");
            using var response = await http.PostAsync("sales/data", content, cancellationToken);
            response.EnsureSuccessStatusCode();
            return DataSerializer.DeserializeData(await response.Content.ReadAsStringAsync());
        }

        public async Task<DistinctValues> GetDistinctValuesAsync(DistinctValuesRequest request, CancellationToken cancellationToken = default)
        {
            using var content = new StringContent(DataSerializer.Serialize(request), Encoding.UTF8, "application/json");
            using var response = await http.PostAsync("sales/values", content, cancellationToken);
            response.EnsureSuccessStatusCode();
            return DataSerializer.DeserializeValues(await response.Content.ReadAsStringAsync(), ColumnContext.Apply(Metadata, request.Columns).GetField(request.Field).DataType);
        }
    }
    ```

    1. Read once from the server: `DataSerializer.DeserializeMetadata(await http.GetStringAsync("sales/metadata"))`.

    The server answers with any `ISemanticModel`, here ASP.NET Core over EF Core:

    ```csharp
    var sales = SemanticModel.For(() => new SalesDbContext(options), db => db.Sales, "sales", "Sales")...;

    app.MapGet("/sales/metadata", () => Results.Json(sales.Metadata, DataSerializer.Options));
    app.MapPost("/sales/data", async (HttpRequest http, CancellationToken cancellationToken) =>
    {
        var request = await JsonSerializer.DeserializeAsync<VisualDataRequest>(http.Body, DataSerializer.Options, cancellationToken);
        return Results.Json(await sales.GetDataAsync(request!, cancellationToken), DataSerializer.Options);
    });
    app.MapPost("/sales/values", async (HttpRequest http, CancellationToken cancellationToken) =>
    {
        var request = await JsonSerializer.DeserializeAsync<DistinctValuesRequest>(http.Body, DataSerializer.Options, cancellationToken);
        return Results.Json(await sales.GetDistinctValuesAsync(request!, cancellationToken), DataSerializer.Options);
    });
    ```

    `DataSerializer` writes the request, the data, the metadata and the distinct values as plain JSON (see
    [Data format](../reference/data-format.md)): the server can be written in another language. The routes, the
    transport (HTTP, gRPC, a message bus...) and its security are yours. The sample does exactly this in
    its *Client-server* mode: see `samples/EasyBI.Sample/Backend` (`BackendServer`, `RemoteBackend`, `RemoteModel`).

    A remote model whose visuals also show the fields of [related models](relations.md) derives from `QuerySemanticModel` rather than implementing
    `ISemanticModel`: EasyBI asks each model for its part (`ExecuteAsync`: an `AnalyticQuery` out, a `ResultSet` back, both written by
    `DataSerializer.Options`) and puts them together. `RemoteModel` does both.

`VisualPipeline.DescribeAsync` asks a model for a visual's data and describes it, ready to draw; `VisualPipeline.Describe`
does it with data obtained otherwise.
