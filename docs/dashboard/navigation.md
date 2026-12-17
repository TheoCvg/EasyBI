# Navigation between dashboards

A right click on a bar of the overview offers **Go to ›** and the reports it links to: the chosen report opens on the
data of that bar (its region, its month...) with the filters of the page, then a **Back** button and a breadcrumb lead
back to the overview, as the user left it.

This navigation ships as a package of its own, `EasyBI.Wpf.Navigation`, built only with EasyBI's public API: the
[menu of a visual](../customization/visual-menu.md), what the user points at (`InteractionContext`) and imposed
values. Use it as it is, or read it as an example to write your own.

```
dotnet add package EasyBI.Wpf.Navigation
```

## Setting it up

`DashboardNavigation` takes the dashboard, the filters of its page and a loader giving a report from its id (your
application's storage: files, a database...). Links say which report opens from the visuals of which model.

```csharp
var navigation = new DashboardNavigation(dashboard, filters, LoadReport);
navigation.Links.Add(new ReportLink("details", "Sales details") { Model = "sales" });
navigation.Links.Add(new ReportLink("products", "Products") { Model = "sales", RequiresElement = true });
navigation.Start("overview");                         // shows the first report

DashboardDocument? LoadReport(string id) => id switch
{
    "overview" => overview,
    "details" => details,
    "products" => products,
    _ => null,                                       // unknown: the link does nothing
};
```

A report opened from a file starts a new path with `navigation.Start(fileName, document)`.

`DashboardNavigation` listens to the dashboard and to its context, which usually lives as long as the application:
call `navigation.Dispose()` when the dashboard goes away (a closed tab or window).

Add the bar showing **Back** and the path above the dashboard; it stays collapsed until the user follows a link:

```xml
<bi:NavigationBar Navigation="{Binding Navigation}" />
<bi:FilterBar Context="{Binding Context}" />
<bi:DashboardView x:Name="Dashboard" Context="{Binding Context}" />
```

## What the target report receives

| | |
|---|---|
| Filters | Those restricting the visual (its own, the page's, the selections of the other visuals) and those of the element clicked, whose values replace the others on the same fields. Only those on a dimension of the target's model are kept (a filter on a measure stays behind). The target gets one filter per field: several filters on one field, and selections over several fields, come as a single filter requiring them all. |
| Parameters | The values of the parameters of the source report, by name. |

They are **imposed**: shown in the filter bar and applied, but not saved with the target report, and the user can
change them (a value they change becomes theirs). Going back restores the source report with its filters, values
and layout as the user left it, what they changed in the values it had received included. The selections made by
clicking in its visuals are not restored.

## Links

| `ReportLink` | |
|---|---|
| `Target` | The id of the report to open, given to the loader |
| `Caption` | What the menu shows |
| `Model` | The model whose visuals offer the link; null for every visual |
| `RequiresElement` | Offer it only on an element (a bar, a row), not on the visual as a whole |
| `TargetModel` | The model of the target's filters, when it is not the visual's |
| `Fields` | Fields named otherwise in the target: source name → target name |
| `Parameters` | Parameters named otherwise in the target: source name → target name |

```csharp
navigation.Links.Add(new ReportLink("stock", "Stock of the product")
{
    Model = "sales",
    TargetModel = "stock",
    RequiresElement = true,
    Fields = new Dictionary<string, string> { ["Product.Name"] = "Item" },
});
```

`ReportLink.ArgumentsFor(interaction, targetMetadata)` gives what a link would bring, to test or reuse it elsewhere.

## The path

`navigation.History` (`NavigationHistory`) holds the reports followed, the current one last, each with what it
received; `Changed` tells when it moves. `GoBack()` and `GoBack(index)` go back, and `Navigated` is raised once a
report is shown, for instance to update the title of the window.

## Writing your own

`DashboardNavigation` is about a hundred lines over three public building blocks:

1. `EasyBIContext.VisualMenuOpening`, to add entries to the menu of a visual;
2. `e.Interaction` (`InteractionContext`), giving the filters selecting the data pointed at and the values of the
   parameters;
3. `FilterContext.Impose` and `VariableContext.Impose`, to open a report on them without saving them.

Read [its source](https://github.com/TheoCvg/EasyBI/tree/develop/src/EasyBI.Wpf.Navigation) to start from it, for
instance to open the target in a new tab or window, or to offer links on a double click.
