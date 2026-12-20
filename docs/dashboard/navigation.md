# Tutorial: navigation between reports

A right click on a bar of the overview offers **Go to ›** and the reports it links to: the chosen report opens on the
data of that bar (its region, its month...) with the filters of the page, then a **Back** button and a breadcrumb lead
back to the overview, as the user left it.

EasyBI does not ship this navigation: it gives the building blocks, and the sample builds it in four small classes
(`samples/EasyBI.Sample/Navigation`, [source](https://github.com/TheoCvg/EasyBI/tree/develop/samples/EasyBI.Sample/Navigation)).
This page walks through them; copy them into your application and change them to fit it (open the target in a new
tab, offer links on a double click...). Their three texts come from the sample's resources (`App.Texts["NavigationGoTo"]`,
`["NavigationBack"]`, `["NavigationBackTooltip"]`): take them from your application's own.

| Building block | What it gives |
|---|---|
| `EasyBIContext.VisualMenuOpening` | The [menu of a visual](../customization/visual-menu.md), to add **Go to ›** |
| `InteractionContext` (`e.Interaction`) | The filters selecting the data the user points at, and the values of the parameters |
| `FilterContext.Impose`, `VariableContext.Impose` | Opening a report on those values without saving them into it |

## 1. Offer the links in the menu of a visual

A link (`ReportLink`) names the report to open and the visuals that offer it. When a menu opens on a visual of the
dashboard, the links that apply become entries of **Go to ›**:

```csharp
context.VisualMenuOpening += (_, e) =>
{
    if (!dashboard.IsAncestorOf(e.View)) return;            // a visual of this dashboard only
    var links = Links.Where(l => l.AppliesTo(e.Interaction)).ToArray();
    if (links.Length == 0) return;

    var goTo = new MenuItem { Header = "Go to" };           // the sample takes it from its Strings.resx
    foreach (var link in links)
    {
        var item = new MenuItem { Header = link.Caption };
        item.Click += (_, _) => Follow(link, e.Interaction);
        goTo.Items.Add(item);
    }
    e.Menu.Items.Add(goTo);
};
```

`AppliesTo` checks the model of the visual and, when the link requires one, that the user points at an element (a
bar, a row) rather than at the visual as a whole.

## 2. Turn what the user points at into filters

`InteractionContext.Filters` holds every filter restricting the visual (its own, the page's, the selections of the
other visuals), `ElementFilters` those selecting the element clicked. `ReportLink.ArgumentsFor` turns them into
filters of the target report:

- the element's values replace the other filters on the same fields;
- only filters on a column of the target's model are kept (a filter on the groups of a visual stays behind); fields named
  otherwise in the target are renamed (`ReportLink.Fields`);
- a filter bar holds one filter per field, so several filters on one field, and selections over several fields
  (`FilterOperator.AnyOf`), are combined into a single `AnyOf` requiring them all;
- the values of the parameters go along, renamed by `ReportLink.Parameters`.

## 3. Open the target with imposed values

The target is loaded by the application (from files, a database...), then shown with the values it receives
**imposed**: shown in the filter bar and applied, but not saved with it. A value the user changes becomes theirs.

```csharp
filters.Load(report.Filters);
dashboard.Load(report);
filters.Impose(arguments.Filters);
dashboard.Context?.Variables.Impose(arguments.Parameters);
```

## 4. Remember the path and go back

Before leaving a report, keep it as the user leaves it: what is saved (`FilterContext.SavedFilters` gives the
filters with what the imposed ones replaced, and values the user changed), and the values it received that are still
imposed (`FilterContext.IsImposed`, `VariableContext.IsImposed`). Going back loads it and imposes those again.

```csharp
var left = dashboard.Capture() with { Filters = filters.SavedFilters };
var leftPage = dashboard.PageId;                      // set back after loading the report
var stillImposed = received.Filters.Where(f => filters.IsImposed(f.Model, f.Filter.Field)).ToArray();
```

`NavigationHistory` holds the path (the reports followed, the current one last); `NavigationBar` draws it as a
**Back** button and a breadcrumb, collapsed until the user follows a link. The selections made by clicking in the
visuals of a report are not restored.

`DashboardNavigation` listens to the dashboard and to its context, which usually lives as long as the application:
dispose it when the dashboard goes away (a closed tab or window).

## Using the sample's classes

```csharp
var navigation = new DashboardNavigation(dashboard, filters, LoadReport);
navigation.Links.Add(new ReportLink("details", "Sales details") { Model = "sales" });
navigation.Links.Add(new ReportLink("products", "Products") { Model = "sales", RequiresElement = true });
navigation.Start("overview");                         // shows the first report

ReportDefinition? LoadReport(string id) => id switch
{
    "overview" => overview,
    "details" => details,
    "products" => products,
    _ => null,                                       // unknown: the link does nothing
};
```

```xml
<!-- xmlns:nav="clr-namespace:YourApp.Navigation", where you copied the classes -->
<nav:NavigationBar Navigation="{Binding Navigation}" />
<bi:FilterBar Context="{Binding Context}" />
<bi:DashboardView x:Name="Dashboard" Context="{Binding Context}" />
```

A report opened from a file starts a new path with `navigation.Start(fileName, report)`.

| `ReportLink` | |
|---|---|
| `Target` | The id of the report to open, given to the loader |
| `Caption` | What the menu shows |
| `Model` | The model whose visuals offer the link; null for every visual |
| `RequiresElement` | Offer it only on an element (a bar, a row), not on the visual as a whole |
| `TargetModel` | The model of the target's filters, when it is not the visual's |
| `Fields` | Fields named otherwise in the target: source name → target name |
| `Parameters` | Parameters named otherwise in the target: source name → target name |

`navigation.History` gives the path (`Changed` tells when it moves), `GoBack()` and `GoBack(index)` go back, and
`Navigated` is raised once a report is shown, for instance to update the title of the window.
