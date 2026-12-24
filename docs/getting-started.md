# Getting started

In ten minutes: a WPF window that shows a chart of your data, then a designer where your users build their own.

![The chart this page ends with: revenue by region](images/getting-started/first-visual.png#only-light){ width="560" }
![The chart this page ends with: revenue by region](images/getting-started/first-visual-dark.png#only-dark){ width="560" }

## 1. Install

=== ".NET CLI"

    ```
    dotnet add package EasyBI.Wpf
    ```

=== "PackageReference"

    ```xml
    <PackageReference Include="EasyBI.Wpf" Version="*" />
    ```

EasyBI runs on .NET 8 and on .NET Framework 4.6.2 or later. `EasyBI.Wpf` brings `EasyBI` (the model,
the query engine and the JSON of reports) and draws the charts with LiveCharts2. To draw them with OxyPlot instead, see
[Choosing the connector](customization/connectors.md#choosing-the-connector).

!!! tip "Your application uses WPF UI or Material Design?"
    Merge `<bi:WpfUiTheme />` or `<bi:MaterialDesignTheme />` after its dictionaries: EasyBI then follows its colors,
    light or dark, with no other package. See
    [Theming](customization/theming.md).

## 2. Describe your data

A **semantic model** tells EasyBI what can be analyzed in a collection: its **columns** (a region, a date, an amount...),
which visuals group by, add up or filter on, and its **measures**, computed from several rows (a number of sales, a rate).

```csharp
public sealed record Sale(DateTime Date, string Region, string Channel,
                          decimal Amount, int Quantity);

var model = SemanticModel.For(sales, "sales", "Sales") // (1)!
    .Column(s => s.Amount, "Revenue", format: "#,##0 €") // (2)!
    .Count("Number of sales");
```

1. `sales` is any `IEnumerable<Sale>` or `IQueryable<Sale>`: a list in memory, or a table of EF Core. `"sales"` is the
   name reports use, `"Sales"` the caption users see.
2. The date, the region, the channel and the quantity are columns already: EasyBI finds them in the class. This line only
   gives the amount a caption and a format. Numbers are summed by default; users can switch to an average, a minimum...

The [semantic model](guide/semantic-model.md) page covers everything a model can declare, and how to plug a database.

## 3. Create the context

The **context** gathers your models and what the controls share, such as the library that draws the charts. Create one
for the application, and keep it: every EasyBI control of the application uses it.

```csharp
public partial class MainWindow : Window
{
    public EasyBIContext Context { get; } = EasyBIContext.Create().AddModel(model);

    public MainWindow()
    {
        InitializeComponent();
        DataContext = this;
    }
}
```

## 4. Show a chart

A **visual** says what to show: the model, the type of chart, the fields on each axis. A `VisualView` draws it.

=== "XAML"

    ```xml
    <Window xmlns:bi="https://github.com/TheoCvg/EasyBI" ...>
        <bi:VisualView Context="{Binding Context}" Definition="{Binding RevenueByRegion}" />
    </Window>
    ```

=== "C#"

    ```csharp
    public VisualDefinition RevenueByRegion { get; } = new()
    {
        Title = "Revenue by region",
        Model = "sales",
        Type = VisualType.Bar,
        Axis = [new("Region")],                     // (1)!
        Values = [new("Amount")],                   // (2)!
        Sort = new("Amount", Descending: true),
    };
    ```

    1. Fields are referred to by name: the member name by default (`Region`, `Product.Category`).
    2. `Amount` is the measure captioned "Revenue".

Run the application: the chart of the top of this page shows. The query runs in the background, grouped and summed by
the model (in SQL with EF Core), so only the five totals reach the chart.

## 5. Let your users design

Replace the hard-coded visual with an editor: users drag fields, pick a type, and the visual follows.

```xml
<bi:VisualEditor Context="{Binding Context}" Visual="{Binding RevenueByRegion}" />
```

`Visual` is two-way: what users build comes back into your property. For whole reports, with pages, the `ReportEditor` does the same
with a `Report`. See [The report editor](guide/editor/index.md).

## 6. Save and open reports

Visuals and reports are plain records, saved as JSON (the `easybi/v2` format):

```csharp
var report = new ReportDefinition { Title = "Sales", Pages = [new() { Title = "Overview", Visuals = [RevenueByRegion] }] };
File.WriteAllText("sales.json", ReportSerializer.Serialize(report));

var opened = ReportSerializer.Deserialize(File.ReadAllText("sales.json"));
```

```json
{
  "schema": "easybi/v2",
  "title": "Sales",
  "pages": [
    {
      "title": "Overview",
      "visuals": [ { "title": "Revenue by region", "model": "sales", "type": "Bar", "axis": [ { "field": "Region" } ], ... } ]
    }
  ]
}
```

See the [report format](reference/report-format.md).

## Next steps

<div class="grid cards" markdown>

- **[Dashboard](dashboard/index.md)**

    Several visuals, arranged by your users, with cross-filtering.

- **[Filtering](guide/filtering.md)**

    A filter bar for the whole dashboard, and clicks on a chart that filter the others.

- **[Calculated measures](guide/calculated-measures.md)**

    Ratios and formulas, written by you or by your users.

- **[The sample](https://github.com/TheoCvg/EasyBI/tree/develop/samples/EasyBI.Sample)**

    Everything together: `dotnet run --project samples/EasyBI.Sample`.

</div>

??? info "About the sample"
    One application shows every feature: reports on a subject each (types, charts, calculations, data model, filters, look, layout), whose pages
    say what they show, then the controls in screens of an application. It starts in your system language (English or French). Its bar applies
    to all of them:

    - **Mode**: *Local* keeps everything in the process, in memory, without HTTP. *Client-server* starts the program a second time as a
      server and gets the models, the results of the visuals, the reports and the catalogs from it as JSON; *What travels* shows the requests.
    - **Data**: 20,000 sales in memory, a SQLite database of 1 or 5 million rows (created once in `%LOCALAPPDATA%\EasyBI.Sample`), or a source
      that fails. The bar shows how long the last refresh took.
    - The charting library, the control library, light or dark, and the language.

    The server and the application also run apart:

    ```
    dotnet run --project samples/EasyBI.Sample -- server http://localhost:5180
    dotnet run --project samples/EasyBI.Sample -- client http://localhost:5180
    ```

    On two computers, the server listens to `http://*:5180` and the client is given its address (`http://computer:5180`). The server of the sample
    has no authentication: keep it on a network you trust.
