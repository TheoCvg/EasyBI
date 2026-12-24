# Changelog

Every version, with its breaking changes. EasyBI follows [Semantic Versioning](https://semver.org/): while in `0.x`,
breaking changes bump the minor version. The report format (`easybi/v2`) stays backward compatible: a newer version
opens older reports, and a report using a newer feature cannot be opened by an older version. Reports of 0.6 and earlier
(`easybi/v1`) do not open with the next version.

## Unreleased

### Added

- **The report editor**: `ReportEditor` shows a page of the report with the panes of Power BI beside it. A visual selected on the page is
  changed in place: its type, its fields and its look in **Visualizations**, its filters, those of the page and those of all the pages in
  **Filters**, the fields to drag in **Data**. Each change is a step of the history of the page. The panes (`FiltersPane`,
  `VisualizationsPane`, `DataPane`, around a `DesignerContext`) are controls of their own, and `EditorPane` folds a pane of the application
  like them. The properties of the selected field show under the wells, those of the visual in the Format tab: a section added
  through `DesignerContext.PropertiesBuilding` about the selected field sets `Scope = DesignerPropertyScope.Field`. See [The report editor](guide/editor/index.md).
- **Free pages**: a page is a grid, or free as in Power BI: each visual has its place and its size to the pixel, and may cover another. The page
  has no edges: it goes on in every direction, and opens on its visuals. Visuals are moved together, resized with eight handles, stick to the edges and
  centers of the others, and are aligned, spread and stacked from a menu; the arrows move them by a pixel. The menu of a page changes it from one to the
  other (`DashboardView.SetLayoutKind`), `NewPageLayout` says what new pages are. Saved in `PageLayout.Free` (optional in `easybi/v2`), with its rules in
  `FreeLayoutEngine` (EasyBI, without WPF). See [Free pages](dashboard/layout.md#free-pages).
- **Zoom**: the page is zoomed and moved with a mouse (Ctrl+wheel, middle button), a touchpad (pinch, two fingers), a touch screen or the keyboard, around
  what is under the pointer; the report editor has it at the bottom right. `DashboardView.Zoom`, `ZoomTo` and `ZoomPanBehavior`. See
  [Zoom and move the page](dashboard/using.md#zoom-and-move-the-page).
- **Reading view**: the report editor shows a report as its readers see it, and back (`ReportEditor.IsReading`). Readers change what the filters keep in the
  Filters pane, reset them, and nothing of it is saved. Filters are locked or hidden for them (`ReportFilter.IsLocked`, `IsHidden`, optional in
  `easybi/v2`). `EasyBIContext.ForbidEditing` only lets reports be read: every change of the report is refused, not just hidden. The rules are in
  `FilterContext` (`StartReading`, `StopReading`, `Reset`), without WPF. See [Reading view](guide/editor/index.md#reading-view).
- **Editor configuration**: what the editor shows and allows is described as data (`EditorConfiguration`, given through `EasyBIContext.Editor`), in C# or in a
  file (`easybi-editor/v1`, with its JSON schema): the panes open, folded or absent, the visual types offered, read only, rules (type or fields locked, most
  fields of each well) and the commands of the application, in the menus and the bar. `EasyBIContext.CommandPicked` gives the application the id of the
  command and what it is about, which travels as JSON (`PickedCommand`). `EditorRules` (EasyBI, without WPF) computes it for every client. See
  [Editor configuration](guide/editor/configuration.md).
- **Locked visuals**: 🔒 keeps a visual of the report from being changed, moved or removed (`VisualDefinition.IsLocked`, optional in `easybi/v2`;
  `DashboardView.SetLocked`). See [Locked visuals](guide/editor/configuration.md#locked-visuals).
- **Report themes**: a report has its own colors, font and default look of its visuals, for all of them or by type (`ReportDefinition.Theme`,
  optional in `easybi/v2`), with other colors for a dark application. The **Theme** button of the report editor shows the themes offered, applies them to the page at
  once, customizes them, and reads and writes them as files (`easybi-theme/v1`, with its JSON schema). `EasyBIContext.ReportThemes` is the catalog, which the
  application extends; `DashboardView.SetReportTheme` changes the theme from code, and `EasyBITheme.ReportTheme` gives one to visuals outside of a report. The Format
  tab shows what the theme gives, and resetting a card goes back to it. `BiTheme` has a `FontFamily` and a `FontSize`, which the connectors
  follow. See [Report themes](customization/report-themes.md).
- **Enlarge a visual** over the whole page, read or edited: `DashboardView.Enlarge`, `Shrink`, and the ⛶ button of `EnlargeBehavior`. See
  [The item toolbar](dashboard/using.md#the-item-toolbar).
- **The tree of the Data pane**: every model with its fields under it, those that the selected visual shows checked. Checking a field adds it to the
  visual, unchecking it removes it (`DesignerContext.Toggle`, `IsUsed`), and the **+** of a model adds a measure, a column or a hierarchy to it. The first field of a
  visual gives it its model. `FieldList` does it anywhere with `IsTree` and `State`. See [Add fields](guide/editor/building-a-visual.md#add-fields).
- **Filters pane**: a menu adds a filter to the visual (`DesignerContext.FilterMenu`), a button clears a filter without removing it
  (`FilterItem.Clear`), and a search box finds the filters of every level (`FiltersPane.Search`).
- **First or last values as a filter** (Power BI's Top N filter): a visual keeps the 10 products that sell most, whether it shows them or not.
  `TopFilters.Top` and `Bottom` build them (`FilterOperator.Top`, `Bottom` and `FilterSpec.By` in `easybi/v2`), next to the Top N of the
  visual, which stays. See [First or last values](guide/filtering.md#first-or-last-values).
- **The look of a visual**: the Format tab has cards for the title and its subtitle, the axes (show, title, bounds, number format, grid
  lines), the data labels, the colors, the background and the border, with a search box and a button giving a card its default settings
  back. A color goes with its value: "North" keeps it whatever the sort and the filters. All of it is `VisualDefinition.Format`
  (optional in `easybi/v2`), which `VisualDescription` hands to the connectors; one says what it draws in
  `RendererCapabilities.Features`, and the editor greys the rest. `ThemeColors.Series(n)` names the colors of the charts, also in
  conditional formats. See [Look of a visual](visuals/format.md).
- **Show value as**: a value of a visual is shown as a % of the grand total, of its row's or of its column's (`MeasureRef.ShowAs`,
  optional in `easybi/v2`), from the menu of its field or its settings. A total is the measure over everything the filters on rows keep,
  whatever the Top N and the filters on values leave out; in a matrix, the totals are shown against theirs as in Power BI. The entries
  come from `ShowAsCatalog` (`EasyBIContext.ShowAs`, `QuerySemanticModel.ShowAs`), which an application extends and a server sends to
  its clients (`DataSerializer.Serialize(ShowAsCatalog)`, `DeserializeShowAs`). See
  [Show value as](visuals/show-value-as.md).
- **The menu of a field**: `▾` on a chip of the wells, or a right click, opens its menu as in Power BI: remove, rename for this visual,
  move, aggregation, over time (accumulation, comparison with a period), granularity, hierarchy, sort, more settings. `DesignerContext.FieldMenu`
  builds it and `FieldMenuBuilding` lets the application change it. See [The menu of a field](guide/editor/building-a-visual.md#the-menu-of-a-field).
- **A field renamed for one visual**: `FieldRef.Caption` and `MeasureRef.Caption` (optional in `easybi/v2`) name a field in its visual only
  (axis, legend, series, headers, tooltips), without changing its query (`ShelfItem.VisualCaption` in the editor).
- **Pages in the editor**: tabs under the page show, add, rename (double-click), move (drag), duplicate and delete pages
  (`ReportEditor.Pages`, a `PageTabs`). `DashboardView.AddPage`, `DuplicatePage`, `RenamePage`, `MovePage` and `RemovePage` do it from code,
  one change each, and `ReportPages` (EasyBI) on a `ReportDefinition`.
- **Filters of a page** changed by the user: `FilterContext.SetPageFilter` and `RemovePageFilter`, saved in the page by the dashboard that shows it
  (`PageFiltersEdited`). `FilterList` lists the filters of the report or of the page, as the filter bar and the Filters pane show them.
- **Pages**: a report has pages (`ReportDefinition.Pages`), each with its title, its visuals, its filters and its layout; measures, columns,
  hierarchies and variables are shared. `DashboardView.PageId` says which one shows. See [Pages](dashboard/index.md#pages).
- **Relations between models**: `context.Relate("sales", "CustomerId", "customers", "Id")` says that each sale belongs to a customer. What
  filters the customers (the filter bar, a click in one of their visuals, through a variable or another relation) then filters
  the sales, and the other way round with `bothWays`. The models may come from different sources: `RelationContext`, also without WPF, asks one for
  the keys it keeps and filters the other on them. See [Relations between models](guide/relations.md).
- **Visuals over several models**: a visual of the sales shows them by a column of the customers (`customers.Country`), next to the budget of each
  country. Each related model runs its own query and the results are put together; what cannot be is refused with a message. The designer
  lists the fields of the related models (`FieldList.ShowRelated`), a dashboard takes them on its visuals, and an element picked filters the model of each of
  its fields. `RelatedSemanticModel` does it without WPF, `EasyBIContext.WithRelated` gives it. See
  [Fields of several models in a visual](guide/relations.md#fields-of-several-models-in-a-visual).
- **Columns of the report**: users gather the values of a column in groups (France and Belgium as *French-speaking*) or cut numbers in bins, from the
  field list (**⊞**). The new column goes anywhere a column of the model goes: axis, legend, filters, formulas, hierarchies, visuals of a
  related model. It is computed inside the query, saved in the report (`ReportDefinition.Columns`, optional; `EasyBIContext.Columns`) and
  copied with the visuals using it. Requests carry what they need (`VisualDataRequest.Columns`, `DistinctValuesRequest.Columns`, optional): a
  model of the application that answers requests itself must compute them, or pass them on, and read the distinct values of one with
  `ColumnContext.Apply(Metadata, request.Columns)`. See
  [Columns of the report](guide/report-columns.md).
- **Calculated columns**: users write the formula of a column, computed on each row, with **+ Calculated column** in the field list:
  `[Quantity] * [Unit price]`, `IF([Revenue] > 1000; "Large"; "Small")`, `[First name] & " " & [Last name]`. It gives a number, a text, a date or a yes/no
  value, and goes anywhere a column of the model goes. Saved in the report (`ReportColumn.Formula` and `Format`, optional), checked by `ColumnFormula`,
  edited by `CalculatedMeasureEditor.ForColumn`. `FilterSpec.Fits` tells whether a filter still suits a column whose formula changed. See [Calculated columns](guide/report-columns.md#calculated-columns).
- **Measures over several models**: the formula of a calculated measure reads the fields of the related models, for the sales over their budget
  (`[Amount] / [budgets.Amount]` in the report). Each model computes its values, and the formula is computed again for each total, period and
  accumulation. `MeasureFormula.FieldsOf` gives what a formula can read. See [Measures over several models](guide/relations.md#measures-over-several-models).
- **Columns from a related model**: the revenue of each customer, the country of the customer of each sale, with **+ From another model** in the
  field list. They ignore the filters of the page, and go anywhere a column goes: bins of revenue, formulas, filters, visuals of the sales.
  Saved in the report (`ReportColumn.From`, optional); requests carry the values (`ReportColumn.Values`), so a server
  that hands its requests to its own models needs no change. `RelationContext.SideOf` tells which way two models are related,
  `ColumnContext.Source` where the models are, `ColumnContext.ProblemOf` why a column cannot be computed and `ColumnContext.Behind` what it comes from;
  in WPF, `FieldList.AddRelatedColumnCommand` opens the `RelatedColumnWindow`. See [Columns from another model](guide/report-columns.md#columns-from-another-model).
- **Formulas** of measures have `ISBLANK(value)` and join texts with `&`; `IF` gives texts and dates too, where a formula reads them
  (`DISTINCTCOUNT(IF([Channel] = "Web"; [Customer]))`). A value of a list that the column does not have (`[Status] = "Unknown"`) matches no row instead of failing.
- **Filters on thousands of values** are looked up instead of read one by one in memory, and sent as one parameter to a database. A value that the column
  cannot hold (a text for a column of numbers) matches no row instead of failing.
- **Hierarchies**: users go down a visual level by level, from the years to the quarters of 2024 and their months, with the buttons of the
  visual or its menu: into an element, to the next level, one level more, back up. Every date has a hierarchy; a model declares others
  (`Hierarchy("Geography", "Geography", s => s.Region, s => s.City)`), which the field list shows. A field of an axis names its hierarchy
  (`FieldRef.Hierarchy`, optional in reports); `Drilling` applies the moves (`DrillPath`), also without WPF, `VisualView.DrillPath`
  holds them and `InteractionContext.Drill` gives them to the application. See [Hierarchies](visuals/hierarchies.md).
- **Hierarchies of the report**: users build their own from the field list (**+ Hierarchy**). They are saved in the report
  (`ReportDefinition.Hierarchies`, optional; `EasyBIContext.Hierarchies`) and copied with the visuals using them.
- **Any column anywhere**: a visual groups by a column of amounts, counts a column of texts or takes the last of a column of years;
  in the designer, every column goes on the axis, in the legend, in the values and in the filters, and a chip moves from one to
  the other. Until now, a property had to be declared twice to be both added up and grouped by. The list of fields shows the columns, then
  the measures.
- **Filters on any aggregated value**: `FilterSpec.Aggregation` (also a parameter of `NumericFilters.Compare` and `Range`)
  compares an aggregation of a column for each group of a visual, whether the visual shows it or not: the customers with more than 3
  products. In the designer, the filter's editor picks it, or filters each row. The filter bar offers the columns that are
  added up too, filtered row by row.
- A visual groups by 8 columns instead of 4: a table takes 8 rows, a matrix 7.
- **Distinct count, and aggregations of the application**: a column can be aggregated by its number of distinct values, and
  an application adds its own aggregations to an `AggregationCatalog`, computed inside the query
  (`AggregationDefinition.Compute`). A count shows as a number (`N0`), not in the format of the column. See
  [Aggregations](guide/semantic-model.md#aggregations).
- **Paths through a missing object**: for a row in memory whose `Product` is null, `s => s.Product.Category` is a missing value
  instead of an exception; over a database, a number read that way is no longer counted.
- **Columns discovered from the class**: every property holding a value is a column of the model without declaring it.
  `Column` gives it a caption, a format and an aggregation, or adds one that the class does not have (`s => s.Product.Category`,
  an expression); `Hide` removes columns and `HideOtherColumns` those the code has not declared. Identifiers (`Id`,
  `CustomerId`) are grouped by, not summed, and `Aggregation.None` says it of another number. Filters read `Guid` and
  `TimeSpan` values. See [Semantic model](guide/semantic-model.md).
- **Text renderer options**: `RendererOption.Text` offers a text, edited in a text box of the properties panel and saved
  with the visual like the other options.
- **Settings of the application saved with the visual**: `DesignerContext.GetSetting` and `SetSetting` read and write
  values of the application's own properties in `VisualDefinition.Extensions`, under a name of its own; setting one can be
  undone and refused by a rule. `RendererSettings.GetRendererOption` also reads a dictionary of extensions.
- **Comparisons over time made of catalogs**: a measure is compared with the previous period (the month before each
  month of the axis, or a period as long as the filtered one), the same period last year, or *n* days, weeks, months,
  quarters or years earlier; it shows the compared value, the change or the change in %; it is added up since the start
  of the year, the quarter or the month, or as a running total, and added up totals can be compared. The designer edits
  them in an **Over time** section of the chip (`DesignerPropertySections.Time`). Every choice comes from a
  `TimeCatalog` (`TimeCatalog.Default`, `EasyBIContext.Time`, `QuerySemanticModel.Time`) to which an application adds
  its own periods (`ComparisonPeriod`), presentations (`ComparisonOutput`) and accumulations (`Accumulation`), or from
  which it removes EasyBI's. See [Comparisons over time](visuals/time-comparisons.md).
- **Periods and presentations of the report**: in the designer, the end user names a period of comparison
  (« Two years earlier »: *n* units back) and writes what a comparison shows as a formula over `[Value]` and
  `[Compared]` (`[Value] / [Compared] * 100` for an index), with its format and whether it is a change. They are saved
  in the report (`ReportDefinition.ComparisonPeriods`, `ComparisonOutputs`, optional), shared by its visuals
  (`EasyBIContext.Comparisons`), copied with the visuals using them, and sent to the model with the data request of a
  visual (`VisualDataRequest.ComparisonPeriods`, `ComparisonOutputs`). `ComparisonFormula` checks and computes the
  formulas, `TimeCatalog.With` adds the entries of a report to a catalog. See
  [Comparisons over time](visuals/time-comparisons.md#periods-and-presentations-of-the-report).
- **Favorable direction of a measure**: a model declares that a rise of a measure is bad news
  (`favorable: Favorable.Lower`, on costs), a visual can say otherwise (`MeasureRef.Favorable`); a KPI shows the trend
  of a change in the measure's color when it goes the good way, in the error color otherwise. Result columns and chart
  series of changes tell it (`ResultColumn.Change`, `SeriesDescription.Change`).
- The sample's model has a **Cost** measure, whose rise is bad news.
- **Menu of a visual**: a right click on a visual or one of its elements (or the menu key) raises
  `EasyBIContext.VisualMenuOpening`, whose `Menu` the application fills; no menu opens without entries. Renderers
  report the element under the pointer through `IVisualHost.OpenMenu` (LiveCharts2, OxyPlot, tables and matrices
  do). See [Visual menu](customization/visual-menu.md).
- **What the user points at**: `InteractionContext` gives the visual, the element (its dimensions and values), its
  measure, every filter restricting the visual (its own, the report's, the selections of the other visuals) and the
  values of the parameters; `VisualView.InteractionFor` gives it without a menu.
- **Imposed values**: `FilterContext.Impose` and `VariableContext.Impose` apply filters and values of parameters for a
  while (those of the report the user came from) without saving them: `SavedFilters` and `SavedVariables` give what
  to save, `ClearImposed` puts back what they replaced, and a value the user changes becomes theirs.
  `DashboardView` saves `SavedVariables`.
- **Navigation between reports, as a tutorial**: the sample builds **Go to ›** in the menu of a visual, which opens
  another report on the data the user points at (imposed filters and parameters), with a Back button and a breadcrumb
  that restore a report as the user left it, in four classes over the public API
  (`samples/EasyBI.Sample/Navigation`). EasyBI ships the building blocks, not the navigation. See
  [Tutorial: navigation between reports](dashboard/navigation.md).
- **Visual types and options as data**: a `VisualTypeDefinition` and its `RendererOption`s hold no more code than an
  optional `Validate`, and travel as JSON (`DataSerializer.Serialize(context.VisualTypes.Definitions)`,
  `DeserializeVisualTypes`, `VisualTypeCatalog.From`). `LocalizedText` is a text in several languages, `VisualCondition` what a visual must be,
  and `VisualTypeDefinition.Rules` the rules of a type with their messages.
- **Comparisons over time as data**: the entries of a `TimeCatalog` travel as JSON without their code
  (`DataSerializer.Serialize(TimeCatalog)`, `DeserializeTimeCatalog`, `TimeCatalog.From`): an application offers those its
  server computes.
- **A visual ready to draw, as data**: `VisualDescription` holds everything a connector reads (axes, series, points,
  colors, legend, zones, tooltips; the values of a KPI, a gauge, a table, a matrix), and travels as JSON, as do the
  element the user points at (`DataSelection`) and its `InteractionContext`. A theme color stays a name (`ColorRef`)
  until the visual is drawn. `VisualPipeline.DescribeAsync` and `Describe` make it, `VisualHost` draws it without a
  view. See [Data format](reference/data-format.md#description).
- **Scatter charts of two or three measures**: a measure on X (`VisualDefinition.X`), one on Y, one for the size of the
  points (`Size`), a point per value of the detail and of the legend, with their wells in the designer
  (`ReportDesignerSlots.XShelf`, `SizeShelf`). Without a measure on X, points stand on the categories as before. A type of
  the application takes them by declaring `VisualTypeDefinition.X` and `Size`. See [Scatter charts](visuals/scatter.md).
- **Axes of dates and numbers**: a horizontal axis can follow a scale, where the place of a month without data stays
  empty, with round dates as labels (`VisualDefinition.AxisScale`, **Horizontal axis** in the designer). See
  [Dates and numbers on the axis](visuals/axis-scale.md).
- For connectors, `AxisDescription.Kind` can be `Date` or `Number` on X, with the place and the size of each point
  (`PointDescription.X`, `Size`); `ChartFitting.ScaleTicks`, `LabelAt`, `PointSize` and `CategoryWidth`, `DatePosition` and
  `ChartFit.PlotWidth` help drawing them.
- **Published JSON schemas** of the [report format](reference/report-format.md) and of the
  [data exchange](reference/data-format.md#schema), made from the C# contracts: an editor completes and checks a report,
  and another language generates its types from them.
- **One sample**: `samples/EasyBI.Sample` shows every feature, and replaces `EasyBI.Sample.Sales` and `EasyBI.Sample.Server`. It runs all in memory, or as
  a client and its server: the same program, started a second time, serves the models, the results, the reports and the catalogs over HTTP. See
  [Get started](getting-started.md).

### Fixed

- The total of a LiveCharts2 waterfall was drawn hollow.
- A filter of the report or of a page on the current period ("This month") was removed as soon as it was chosen.
- A filter of the report or of a page that was added and not filled in yet went away with another page, or when the report was opened again. It is now
  in the report (`ReportFilter.Empty`, `IsEmpty`), and queries go without it: `FilterContext.Filters` and `PageFilters` may have some.
- "This month" on the 28th, 29th or 30th of March, compared with the month before, left out the last day of February.
- A filter on dates up to 9999-12-31 failed with a comparison or a total over time.
- A total over time compared with another period was empty on the dates where that period has no row: the total of February 2024 is the one of
  January when nothing was sold in February.
- A calculated measure using a computed variable (`[Amount] - [@Average]`) closed the application. A variable that needs itself,
  through a measure or a filter of the report, now shows a message instead, and a measure that fails no longer breaks the variables that do not use it.
- A calculated measure that a visual only uses in a filter or in its tooltips is copied, and renamed if needed, with the visual; a
  variable used by its formula refreshes the visual.
- The calculated measures used by the formula of a copied variable (the five best customers by a calculated rate) are copied with it, and
  the variable follows them when they are renamed.
- A renamed column that a visual aggregates its own way (an average) was summed once the visual was pasted into another report: the
  visual now reads the column of that report with its aggregation, and takes the name it has there.
- A pasted calculated measure whose formula reads a column row by row (`MAX([Amount])`) no longer fails when the copied report
  redefines that column.
- The share of the total in the tooltips of a waterfall counted the total itself: each share showed half of its value.
- A chart turned into a matrix without another change to its fields failed with « The request has no matrix data ».

### Changed

- **Percentages shown with other values** in a chart are drawn against the right axis, unless a value sets `SecondaryAxis`: on one axis, a revenue
  read as millions of percents and the percentages did not show. See [Combined charts](visuals/combined-charts.md).
  OxyPlot draws the bars of both axes side by side, those of one no longer cover those of the other.
- Choosing another model for a visual without fields (`DesignerContext.SelectedModel`) keeps its title
  and settings, as one change.
- A filter editor is 250 pixels wide at least through its style (`MinWidth`), no longer through its parts: a narrower one fits in a pane.
- **Category labels** stand upright when that shows more of them than at 45°, and are shortened with an ellipsis
  (« Very long categ… ») rather than skipped when a chart is too low for their whole text; tooltips keep the whole
  category. `ChartFit.LabelLength` and `ChartFitting.Shorten` give connectors the shortened text; LiveCharts2 and OxyPlot
  use them.
- Columns of time calculations have shorter captions, which a KPI card shows whole: « Revenue Y-1 »,
  « Revenue Δ% vs Y-1 », « Revenue YTD » (« CA N-1 », « CA écart % vs N-1 », « CA cumul annuel » in French).
- **Lines and areas over dates follow a scale of time**: a month without data keeps its place, and labels are round dates.
  Set `AxisScale` to `Categories` (**Horizontal axis** in the designer) for the points side by side, as before.
- The wells of the type Points are named *Detail* and *Y axis* instead of *Axis* and *Values*.
- With OxyPlot, the right button opens the menu of the visual instead of panning the chart.

### Breaking changes

- The properties of the visual are split into cards: those of `DesignerPropertySections.Visual` about the title, the horizontal axis and
  the legend are in `Title`, `XAxis` and `Legend`. Code of `PropertiesBuilding` looking for them there has to look in these sections.
- **`ReportDesigner` is replaced by the report editor**: `ReportEditor` for reports, `VisualEditor` for one visual (the same panes around
  a preview). The ✎ of a visual opens a `VisualEditor` in its dialog. See [The report editor](guide/editor/index.md).

    | Before | Now |
    |---|---|
    | `ReportDesigner` (`Context`, `Visual`, `Rules`, `State`) | `VisualEditor`, the same properties |
    | `IsFieldPanelOpen`, `IsPropertiesPanelOpen` | `IsDataPaneOpen`, `IsVisualizationsPaneOpen` (and `IsFiltersPaneOpen`) |
    | `ReportDesignerSlots` | `VisualEditorSlots` (`Toolbar`, `Preview`, `Panes`...), and the slots of the panes: `VisualizationsPaneSlots.AxisWell`... |
    | The properties panel | The Visualizations pane: the settings of a field under the wells, those of the visual in its Format tab |
    | `ReportDesigner.OnPreviewKeyDown` | `PreviewKeyDown` of the editor |
    | `Themes/ReportDesigner.xaml` | `Themes/Designer.xaml` (editors of the properties, icons) and `Themes/ReportEditor.xaml` |

- `DesignerRuleBehavior` attaches to a `ReportEditor` or a `VisualEditor`: its `AssociatedObject` is a `Control`, which implements
  `IDesignerRules`.
- **A date put on an axis by the user opens on its years**, with its hierarchy, instead of showing its months (in the designer, and for a date dropped
  on a dashboard). Existing reports do not change. The menu of a visual with a hierarchy has entries before
  `EasyBIContext.VisualMenuOpening` is raised, which the application can remove.
- **Values since the start of a period count the dates that a filter hides**: with a filter on the second quarter, the year to date of June
  has the sales since January 1st, no longer since April 1st. A running total still starts with the first date kept.
- **Values added up over time are those of all their rows**: the year to date of an average or of a ratio was the sum of the
  monthly ones. It also counts the periods that a Top N or a filter on the groups hides. A distinct count and a measure whose months do not
  combine are refused with a message (`VisualQueryException`, whose text a visual shows) instead of a wrong number; with several
  granularities of a date on the axis, the finest one is followed. See [Comparisons over time](visuals/time-comparisons.md).
- **A field is a column or a measure** (`FieldKind.Column`, `Measure`), no longer a dimension or a measure: a number added up by default
  is a `Column`, with a `DefaultAggregation`. `FieldDescriptor.IsAggregated` tells what is a value unless a visual groups by it.

    | Before | Now |
    |---|---|
    | `FieldKind.Dimension` | `FieldKind.Column`; `ResultRole.Dimension` for a `ResultColumn.Role`, whose JSON does not change |
    | `ModelMetadata.Dimensions`, `Measures` | `Columns`, and `Measures` without the columns added up |
    | `MeasureContext.MeasuresOf`, `EasyBIContext.MeasuresOf` | `FieldsOf`, every field as the report redefines it |
    | `DesignerContext.Dimensions`, `FieldList.Dimensions`, `FieldListSlots.Dimensions` | `Columns`; `DesignerContext.Fields` gives all of them |
    | `FilterItem.IsMeasure` | `IsOnGroups` |
    | `NumericFilters.IsOnMeasure` | `IsOnGroups` |
    | `FormulaItemKind.Dimension`, `CalculatedMeasureEditor.InsertableDimensions` | `Column`, `InsertableColumns` |

- **A comparison on a column filters the rows** unless it has an aggregation: for the regions whose revenue is above 1,000,
  write `NumericFilters.Compare("Amount", FilterOperator.GreaterThan, 1000, Aggregation.Sum)`, and add
  `"aggregation": "Sum"` to the filters of a saved visual on a number that was a measure.
- The caption of a value only names its aggregation when it is not the default one, and a value that the visual also groups by
  needs its aggregation (`new MeasureRef("Amount", Aggregation.Sum)`).
- `Aggregation` is an id instead of an enum, so that applications add theirs: `Aggregation.Sum` reads the same, a `switch`
  on it does not compile any more. `Aggregations.Caption` becomes `AggregationCatalog.Caption`, and
  `ShelfItem.AggregationOptions` belongs to the chip. `Aggregation.Count` of a column ignores its missing values.
- **A model offers every column of its class**, not only those declared: hide the others with `Hide`, or end the model with
  `HideOtherColumns()` to keep exactly the fields of before. How a model is declared changes:

    | Before | Now |
    |---|---|
    | `.Dimension(s => s.Region, "Region")` | `.Column(s => s.Region, "Region")`, needed only for the caption |
    | `.Dimension(s => s.Customer.Name, "Customer", "Customer")` | `.Column(s => s.Customer.Name, "Customer", name: "Customer")` |
    | `.Dimension(s => s.Year, "Year")`, a number | `.Column(s => s.Year, "Year", Aggregation.None)` |
    | `.Measure(s => s.Amount, "Revenue", format: "C0")` | `.Column(s => s.Amount, "Revenue", format: "C0")` |
    | `.Calculated(g => ..., "Caption", "Name")` | `.Measure(g => ..., "Caption", "Name")` |
    | `.Formula("...", "Caption", "Name")` | `.Measure("...", "Caption", "Name")` |
- **The report format is `easybi/v2`, and reports in `easybi/v1` do not open any more** (`NotSupportedException`, which names
  the version), nor do dashboards in `easybi-dashboard/v1`: a dashboard is now a report. What changes in the JSON:

    | `easybi/v1` | `easybi/v2` |
    |---|---|
    | `"visuals": [ ... ]` | `"pages": [ { "title": "...", "visuals": [ ... ] } ]` |
    | A dashboard file: `"report"` next to `"layout"` | The report, with the `"layout"` in its page |
    | `"extensions": { "LiveCharts2": "{\"scrollable\":true}" }` | `"extensions": { "LiveCharts2": { "scrollable": true } }` (the C# property still holds texts) |
    | `"time": "PreviousYear"` | `"time": { "period": "lastYear" }` |
    | A sort on `Amount.PreviousYear` | `Amount.lastYear.value` |
    | A filter comparing a measure that is a column: `"operator": "GreaterThan"` | The same with `"aggregation": "Sum"`; without it, it filters the rows |
    | `"key"` of fields and measures, `"grain": "None"`, `"descending": false`, empty lists and texts | Not written |

    The data exchange (`DataSerializer`) writes visuals the same way, with the `key` of their fields and measures: a server
    names the columns of its result after them. `ReportDefinition.Title` is empty by default.
- **A dashboard shows a report, and the layout is part of it.** `DashboardDocument` and `DashboardSerializer` are removed, for
  `ReportDefinition` and `ReportSerializer`. The layout moves from `EasyBI.Wpf` to `EasyBI`, without WPF types, for other clients to use it:

    | Before | Now |
    |---|---|
    | `new ReportDefinition { Visuals = [...] }` | `new ReportDefinition { Pages = [new() { Visuals = [...] }] }`; `Visuals` gives those of every page |
    | `DashboardDocument.Layout` | `ReportPage.Layout` |
    | `DashboardLayoutDefinition`, `DashboardLayoutEngine` | `PageLayout`, `PageLayoutEngine` |
    | `BandLayout`, `LayoutNode`, `BandMode`, `ItemSide`, `BandArrangement`, `ColumnTier` in `EasyBI.Wpf.Dashboard` | In `EasyBI`; rectangles are `LayoutRect` |
    | `DashboardView.Document`, `DocumentLoaded`, `Capture().Report` | `DashboardView.Report`, `ReportLoaded`, `Capture()` |
    | `new DashboardChangedEventArgs(before, after)` | With the `PageId` the change was made on |
- `MeasureRef.Time` is a `MeasureTime` (null for none) instead of the `TimeCalculation` enum, which is removed:
  `TimeCalculation.PreviousYear` becomes `MeasureTime.PreviousYear`, and so on. The keys of time columns change
  (`Amount.lastYear.value` instead of `Amount.PreviousYear`).
- **Connectors draw a `VisualDescription`** instead of a `RenderRequest`:
  `IVisualRenderer.Render(VisualDescription visual, IVisualHost host)`.

    | Before | Now |
    |---|---|
    | `request.Chart.Categories`, `CategoryCaption`, `CategoryValues` | `visual.X.Categories`, `Caption`, `CategoryValues` |
    | `request.Chart.Series[i].Values[c]` | `visual.Series[i].Points[c].Value` |
    | `ChartSeries.SeriesType` | `SeriesDescription.Type` |
    | `request.Result` | `visual.Table.Data`, for a table and the types of the application; EasyBI's own charts get their points only |
    | `request.Matrix` | `visual.Matrix.Data` |
    | `request.Visual.GetRendererOption(...)`, `GetTypeOption(...)` | `visual.GetRendererOption(...)`, `GetTypeOption(...)` |
    | `request.Theme`, `Highlight`, `LegendPager` | `host.Theme`, `Highlight`, `LegendPager` |
    | `request.Select?.Invoke(...)`, `OpenMenu?.Invoke(...)` | `host.Select(...)`, `OpenMenu(...)` (`CanSelect`, `HasMenu`) |
    | `request.TooltipFor(...)`, `IsEmphasized(...)` | `host.TooltipFor(...)`, `host.Highlight.IsEmphasized(...)` |
    | `ChartFitting.Cartesian(chart, width, height, preferred, metrics)` | `ChartFitting.Cartesian(visual, width, height, metrics)`, and `Pie` the same way |
    | `ChartFitting.ZeroBounds(...)` | `visual.Y[i].Minimum`, `Maximum` |
    | `CategoryLevels.Of(chart)` | `visual.X.Levels` |
    | `ChartFormatting.For(request)` | `visual.Series[i].Points[c].Color`, `visual.Bands`, `visual.Outlines` |
    | `Waterfall.Of(chart)` | `visual.Series[0].Points` (`Start`, `End`, `IsTotal`), the total being the last category |

- `VisualPipeline.PrepareAsync` becomes `DescribeAsync`, without a theme; `Prepare`, `PrepareContent` and `Redraw` become
  `Describe(visual, data)`, and `ChartDataBuilder` is gone. `FilterContext.Select` and `HighlightFor`,
  `InteractionContext.Create` and `Tooltips.Build` take a `VisualDescription`.
- The colors of a `ValueStyle`, a `ChartBand` and a `StackOutline` are `ColorRef`s, which `BiTheme.ColorOf` turns into
  `#RRGGBB`; `ValueStyler` takes no theme any more (`style.In(theme)`).
- `TooltipOpeningEventArgs.Request` becomes `Description`.
- The `Shelf` enum has `X` and `Size`, in the order of the wells: code compiled against the previous version must be
  compiled again.
- `ShelfItem.TimeOptions` (`ShelfItemViewModel` until now) is replaced by the entries of the context's catalog, and the chip's time settings
  move from the *Field* section to the *Time* section of the properties panel.
- **`EasyBI.Abstractions` and `EasyBI.Core` are merged into one package, `EasyBI`**, whose public types are all in
  the `EasyBI` namespace: replace `using EasyBI.Abstractions;` and `using EasyBI.Core;` with `using EasyBI;` (code in
  a namespace under `EasyBI` needs none), and the two package references with `EasyBI` (`EasyBI.Wpf` brings it). In
  XAML, `clr-namespace:EasyBI.Abstractions;assembly=EasyBI.Abstractions` becomes `clr-namespace:EasyBI;assembly=EasyBI`.
  In code under a namespace `EasyBI.*`, EasyBI's types now come before same-named types of other `using`s.
- **The theme packages are gone**: `WpfUiTheme` and `MaterialDesignTheme` are part of `EasyBI.Wpf` (namespace
  `EasyBI.Wpf`, same `bi:` XAML names), which does not depend on WPF UI or Material Design: remove the
  `EasyBI.Themes.WpfUi` and `EasyBI.Themes.MaterialDesign` packages and their `using`s (kept, they would define a
  second `WpfUiTheme` or `MaterialDesignTheme` under the same `bi:` XAML namespace, an ambiguous type in XAML). They
  still follow the library's theme switches, found at run time.
- **LiveCharts2 is part of `EasyBI.Wpf`**, which draws the charts with it by default: remove the
  `EasyBI.Renderers.LiveCharts2` package; `.UseRenderer(new LiveCharts2Renderer())` is no longer needed, unless you plug
  in other renderers too. The `EasyBI.Renderers.OxyPlot` package becomes `EasyBI.Wpf.OxyPlot`. Both renderers are in the
  namespace `EasyBI.Wpf.Renderers`, which replaces `EasyBI.Renderers.LiveCharts2` and `EasyBI.Renderers.OxyPlot`.
  `EasyBIContext.Renderers` and `ActiveRenderer` give the default renderer when none is plugged in, instead of nothing.
  See [Choosing the connector](customization/connectors.md#choosing-the-connector).
- **No class is called `...ViewModel` any more**; only the names change:

    | Before | Now |
    |---|---|
    | `ReportDesigner.ViewModel`, `ViewModelProperty` | `ReportDesigner.State`, `StateProperty` |
    | `DesignerViewModel` | `DesignerContext` |
    | `ShelfViewModel` | `ShelfWell` |
    | `ShelfItemViewModel` | `ShelfItem` |
    | `FilterItemViewModel` | `FilterItem` |
    | `FilterValueViewModel` | `FilterValue` |
    | `SlicerViewModel` | `Slicer` |
    | `VisualTypeOptionViewModel` | `VisualTypeOption` |
    | `VisualTypeGroupViewModel` | `VisualTypeOptionGroup` |
    | `RendererOptionViewModel` | `RendererOptionSetting` |
    | `ValueFormatViewModel` | `ValueFormatSettings` |
    | `FormatRuleViewModel` | `FormatRuleSettings` |
    | `ColorChoiceViewModel` | `ColorChoice` |
    | `ValueLabelsViewModel` | `ValueLabelsSettings` |
    | `ValueLabelViewModel` | `ValueLabelItem` |

  The compiler does not report the bindings of your XAML (`{Binding ViewModel.UndoCommand, ElementName=...}`, your own
  template of `ReportDesigner`): search them for `ViewModel`.
- **Texts and conditions are data instead of functions**: the captions of `VisualTypeDefinition` and `VisualWell`, and the
  labels and descriptions of `RendererOption` and `RendererChoice`, are `LocalizedText`s: `() => "Size"` becomes
  `"Size"`, `() => Texts.Size` becomes `LocalizedText.FromResources(Texts.ResourceManager, "Size", "fr")`, and reading
  one is `Caption.ToString()` instead of `Caption()`. `RendererOption.AppliesTo` is a `VisualCondition`:
  `v => v.Type.IsCartesian()` becomes `VisualCondition.Cartesian`. EasyBI's types use `Rules`: their `Validate` is null.
- The captions of `ComparisonPeriod`, `ComparisonOutput` and `Accumulation` are `LocalizedText`s too. Their code can be
  null (`Shift`, `Compute`, `Start`), on an entry received from a server. `ComparisonPeriod.ShortCaption` is a text: the code of
  one that depends on the visual goes to `ShortCaptionFor`, which comes first (set it to null to give another short
  caption to EasyBI's previous period), and a period with an offset and no short caption shows its
  offset (« M-3 »).

## 0.6.0-beta.1 — 2026-10-28

### Added

- **.NET Framework and .NET Standard**: the WPF packages (`EasyBI.Wpf`, renderers, themes) also target .NET Framework
  4.6.2, and `EasyBI.Abstractions` and `EasyBI.Core` target .NET Standard 2.0, besides .NET 8. On these older targets,
  they depend on Microsoft's packages that bring the newer APIs (`System.Text.Json`, `Microsoft.Bcl.AsyncInterfaces`,
  `Microsoft.Bcl.HashCode`, `System.ValueTuple`) and on `Portable.System.DateTimeOnly` for `DateOnly`; on .NET 8 they
  have no new dependency. EF Core 8 needs .NET 8: on .NET Framework, a model runs over another `IQueryable` (in memory,
  EF Core 3.1...) (#76).
- **Data sources at the level of the visual**: a visual asks its model for its data (`ISemanticModel.GetDataAsync`, a
  `VisualDataRequest` in, a `VisualData` out) rather than running queries, so that a model can answer it from anywhere
  (a server, a cache...). `QuerySemanticModel` is the base of models that run `AnalyticQuery`s, from which EasyBI
  composes comparisons with a year earlier, year-to-date totals and matrices; `QueryableSemanticModel<T>` derives from
  it. `VisualPipeline.Prepare` draws data obtained otherwise (#77).
- **Data format for remote sources**: `DataSerializer` writes and reads, as transport-neutral JSON, what travels
  between an application and a data source it reaches remotely: the `VisualDataRequest` of a visual, its `VisualData`,
  a model's `ModelMetadata` and the distinct values of a dimension, with dates, date periods and numbers keeping their
  type. The sample gets the results of its visuals from an ASP.NET Core server (`samples/EasyBI.Sample.Server`).
  `ModelMetadata.Dimensions` and `Measures` are not serialized (#78).
- **Value filters like Excel**: every value checked at first, a **(Select all)** box checked, unchecked or partly
  checked, **(Select all search results)** and **Add current selection to filter** while searching. Lists of thousands
  of values (suppliers...) open and search without delay, and checking them all changes the filter once (#80).
- **Long lists of values**: a filter lists up to 10,000 values of a dimension instead of 1,000, says when there are
  more, and then searches them in the model (`DistinctValuesRequest.Search`), translated to SQL by EF Core. The sample
  has 2,500 customers to filter on (#80).
- **Variables**, written as formulas in the formula editor (`VariableFormula`): parameters (`10 BETWEEN 3 AND 25`, a
  slider; `"Web" IN ("Web"; "Store")`, a list; a text, a date, yes/no), sets of a dimension's values
  (`SELECT TOP [@N] [Customer] WHERE [Region] = "North" ORDER BY [Revenue] DESC`, conditions on dimensions keeping rows
  and on measures keeping values; `SELECT [Customer] IN (...)`) and values computed once (`AVERAGE([Revenue])`, or by a dimension:
  `MAX([Revenue] BY [Customer])`), saved
  with the report (`ReportDefinition.Variables`) with the values the end user gave. Visuals use them in their Top
  (`VisualDefinition.TopVariable`), their formulas (`[@Rate]`), their titles and texts (`{N}`), and sets dragged onto
  Filters (their values) or onto Axis and Legend (the set's values and the others, `FieldRef.Set`); dragged onto a
  dashboard, a variable shows its control or its values, and a set filters or groups the visual it is dropped on. The new `Variable`
  visual type (`VariableView`) shows a parameter's control, a computed value or a set's values. Models never see
  variables: `VariableContext` (`EasyBIContext.Variables`) replaces them before asking for data, inside the
  `IQueryable`. See [Variables](guide/variables.md) (#81).

### Fixed

- Designer: typing the name or the formula of a calculated measure no longer freezes an application being debugged;
  checking a formula throws no exception anymore, where it threw one per key typed (#79).

### Breaking changes

- `FilterContext.SetFilter` keeps a filter `In` without values, which keeps no row (every value unchecked), instead of
  removing it; a filter `NotIn` without values is still removed. A value filter is saved as the shorter list of values,
  `In` or `NotIn`, whatever operator it was created with (#80).
- `ISemanticModel.GetDistinctValuesAsync(string field)` becomes `GetDistinctValuesAsync(DistinctValuesRequest request)`
  and returns `DistinctValues` (the values and whether there are more): a model gives at most `request.Limit` values,
  those containing `request.Search` for a dimension of texts when it is given. `DataSerializer.SerializeValues` becomes
  `Serialize(DistinctValues)`, `DeserializeValues` returns `DistinctValues`, and `Serialize(DistinctValuesRequest)` /
  `DeserializeValuesRequest` carry the request (#80).
- `ISemanticModel.ExecuteAsync(AnalyticQuery)` is replaced by `GetDataAsync(VisualDataRequest)`. A model that runs
  queries derives from `QuerySemanticModel` and overrides `ExecuteAsync` as before (with `override`); code that queried
  a model directly calls `ExecuteAsync` on a `QuerySemanticModel` (`QueryableSemanticModel<T>` is one), or
  `GetDataAsync`. `TimeCalculations.ExecuteWithTimeAsync` and `MatrixBuilder.ExecuteAsync` take a
  `QuerySemanticModel` (#77).
- Sets of the public API are `IReadOnlyCollection<T>` instead of `IReadOnlySet<T>`, which .NET Standard 2.0 and .NET
  Framework lack: `RendererCapabilities.Types`, `VisualPipeline.TypesOf`, `DashboardLayoutEngine.Extract`,
  `MaterialDesignTheme.KeptKeys` and `WpfUiTheme.KeptKeys`. Code passing a `HashSet<T>` compiles as before; code
  calling set methods (`IsSubsetOf`...) on them uses LINQ instead (#76).
- `IDropHandler.RefusalReason` has no default implementation anymore (.NET Framework does not support them): a handler
  that does not explain its refusals returns `null` (#76).

## 0.5.0-beta.1 — 2026-10-26

### Added

- **Cross-filtering**: several selections with Ctrl+click, highlighted in their visual (#41).
- **Numeric filters**: number dimensions and the measures of a visual compared with numbers (≥, <, between...) (#42).
- **Matrix** crossing rows with columns, with totals at every level (#43).
- **Conditional formatting**: rules, color scales, data bars and icons on the values of a measure (#44); chart points
  colored by them, and the zones of rules shaded (#45).
- **Donut, gauge and waterfall** visual types (#46).
- **Tooltips** customized by the end user (extra measures, template) and the developer (`EasyBIContext.TooltipOpening`) (#47).
- **Legends**: position chosen per visual, long legends paged (#48).
- **Several axis fields** shown as groups, and dimension values relabeled per visual (#50).
- **Formulas with dimensions**: `SUM`, `AVERAGE`, `MIN`, `MAX`, `COUNT`, `DISTINCTCOUNT` and `IF`, with conditions
  (`SUM([Revenue]; [Region] = "North")`) (#53).
- **Measures declared in code editable in the application**: `QueryableSemanticModel.Formula(...)`, and any model measure
  redefined in a report, with Restore (#54).
- **Redesigned calculated measure editor**: colored formula, located problems, smart suggestions, catalog in tabs,
  operator keypad (#55).
- **Measures used in other formulas**: a calculated measure can use the report's other measures; loops are refused (#56).
- This documentation site, with a version per release.
- **Designer rules**: every change of the visual being designed passes the designer's `Rules`, which look at the
  change (`VisualChange`: `Changes(v => ...)`, `FieldsChanged`) and refuse it with a message; what they would refuse
  is shown unavailable beforehand. Also declared as behaviors: `LockVisualTypeBehavior`, `LockFieldsBehavior`,
  `ReadOnlyDesignerBehavior`, or one of the application's derived from `DesignerRuleBehavior` (#65).
- **Visual types described by their definition**: `VisualTypeDefinition` gives a type's name, gallery section, wells
  (used, number of fields, name), tooltips, format and rules, and `VisualTypeCatalog` holds EasyBI's; the designer, the
  validation and the fields added to a visual follow it. The designer refuses a second category on a pie or a donut
  (#59).
- **Custom visual types**: an application declares its own types (`EasyBIContext.AddVisualType`, or a renderer's
  `RendererCapabilities.VisualTypes`), with their wells, settings (`VisualTypeDefinition.Options`, read with
  `GetTypeOption`) and rules, and an icon by key (`{bi:VisualTypeIconKey company.type}`, a default one otherwise); it
  hides or changes EasyBI's types in `EasyBIContext.VisualTypes`. The designer refuses a measure beyond what a type takes
  (a second value on a pie), a visual tells which well misses or has too many fields, and a matrix takes four row
  fields as documented (#60).
- **Failed visuals explained**: a visual whose query or renderer throws says it could not be displayed, with Retry and
  the details of what happened (to copy into a bug report) instead of the exception's message;
  `EasyBIContext.VisualFailed` lets the application log the failure, change the message or hide the details (#73).

### Fixed

- LiveCharts2: the labels under groups turn like other category labels instead of being skipped (#51).
- Designer: the measure preview no longer cancels a query on every keystroke (#52).
- Comparisons with the previous year: a period under way (this year, the last months, a range ending later, the
  current year or month clicked) is compared with the same days a year earlier, not with the whole period; a range
  without an end no longer takes in this year's data (#62).
- Charts: an axis drawing bars starts at zero also when a line shares it (a year in bars and the year before as a line),
  and ends at zero for negative bars; OxyPlot no longer cuts negative bars (#63).
- Theming: an `EasyBIThemeMapping` that maps `ChartPaletteKey` gives charts the design system's palette instead of
  EasyBI's (#64).
- Nullable dates (`DateTime?`, `DateOnly?`, `DateTimeOffset?`) by year, quarter, month or day: EF Core can translate
  the query again (it failed with SQL Server, SQLite...), and missing dates form an empty period instead of the year 1;
  a missing date has no previous year.

### Breaking changes

- `ReportDesigner.Visual` is two-way, like `DashboardView.Document`: setting it loads a visual (null starts a new one)
  and it receives every change of the end user; `Edit` and `Clear` are gone (#65).
- `FilterContext.Selection` became `Selections` (one per visual), with `SelectionOf`, `ClearSelection(visualId)` and
  `DescribeSelections`; `CrossFilter` holds `Elements` (`SelectedElement`), its `Values` and filter-based constructor are
  gone and `Filters` is computed (#41).
- The `MarkType` enum became `VisualType`, a type identified by its `Id`, so that applications can add their own;
  EasyBI's are static properties (`VisualType.Bar`...) listed in `VisualType.BuiltIn`, and code that switched on them
  compares them instead (`type == VisualType.Bar`). Renamed with it: `VisualDefinition.Mark` → `Type`,
  `MeasureRef.Mark` and `ChartSeries.Mark` → `SeriesType`, `RendererCapabilities.Marks` → `Types`,
  `VisualPipeline.SeriesMark` and `MarksOf` → `SeriesType` and `TypesOf`, and in the designer `SelectedMark`,
  `MarkOptions`, `MarkGroups`, `SelectedMarkOption` → `SelectedType`, `TypeOptions`, `TypeGroups`, `SelectedTypeOption`,
  `MarkOptionViewModel` → `VisualTypeOptionViewModel`, `VisualTypeIcon.Mark` → `Type`, the `SeriesMark` chip property →
  `SeriesType`. `MarkGroup` became `VisualTypeGroup` and moved with `FormatTarget` to `EasyBI.Abstractions` (#59).
- **Report JSON**: a visual's `mark` became `type` and a measure's `mark` became `seriesType`. The schema stays
  `easybi/v1` while EasyBI is in beta: in a report saved by an earlier version, rename these properties, otherwise its
  visuals open as bars (#59).
- `ChartLegend` moved from `EasyBI.Core` to `EasyBI.Abstractions` and gained `Auto`, `Top` and `Left`;
  `ChartFitting.BottomLegendHeight` was removed (#48).
- `ModelField.IsEditable` is true for every measure (the model's ones can be redefined); use `IsReportMeasure` for the
  report's own measures. `MeasureContext.Set` matches a measure by model **and** name (#54).
- A formula using a measure that the report redefines now reads the report's version, the model's `Formula` measures
  included (#56).
- `FieldDescriptor` gained an optional `Formula` positional parameter: source compatible, recompile (#54).

### Report format

`easybi/v1`, backward compatible: `AnyOf` filters with `alternatives`; comparison operators (`GreaterThan`, `Range`...);
the `Matrix`, `Donut`, `Gauge` and `Waterfall` marks with an optional `gauge`; `format` on a measure; `showOnChart` on a
rule; `tooltip`, `legendPosition` and `labels` on a visual. A redefinition is a `measures` entry named like the
model's measure. Formulas may use functions and other measures.

## 0.4.0-beta.1 — 2026-10-21

### Added

- **Modernized designer**: a properties panel on the right for the selected field, filter or visual (extensible through
  `DesignerViewModel.PropertiesBuilding`), chips summed up by badges, a visual type gallery, wells that follow the visual
  type, undo / redo and keyboard shortcuts for the chips.
- **Customizable components**: slots to add, replace or hide parts of the designer, filter bar, field list, filter
  editor and dashboard; the five components are lookless controls with replaceable templates.
- **Renderer options**: renderers declare their own options, edited in the designer and saved with the visual;
  LiveCharts2 charts can scroll.
- **Designer**: sort and Top N, search in the field list and in a filter's values, a message explaining why a field
  is refused.
- **Dashboard**: item selection with the mouse and the keyboard, copy and paste with the layout (also between
  dashboards), moving and extending items with the keyboard, fewer columns on a narrow dashboard, only the visuals in
  or near view are queried.

### Breaking changes

- `ReportDesigner`, `FieldList`, `FilterBar`, `FilterEditor` and `DashboardView` derive from `Control` instead of
  `UserControl`: code relying on their former named elements uses the new properties (`ReportDesigner.ViewModel`,
  `FieldList.Dimensions`...) and routed commands (`FilterBar.AddFilterCommand`...).
- `ReportDesigner` has a new default template: the `ReportDesignerSlots.Sort` and `RendererOptions` slots are replaced
  by `Properties`; chip settings moved to the properties panel.
- `DesignerViewModel.CanDrop` refuses fields on a well the visual type does not use.

### Report format

`easybi/v1` is unchanged: renderer settings live in the existing `extensions` of a visual. v0.3 files load as they are.

## 0.3.0-beta.1 — 2026-10-19

### Added

- **Calculated measures**: `Ratio(...)` / `Calculated(g => ...)` for developers, and formulas end users write from the
  field list (`[Margin] / [Revenue]`), saved with the report.
- **Period filters**: between two dates, or relative to today (this month, last 12 months, last year), in the designer
  and the filter bar.
- **Comparisons over time**: previous year, change, % change, year to date per measure; KPI trends (▲ / ▼).
- **Data refresh and performance**: `EasyBIContext.RefreshData(model)`; leaner SQL `GROUP BY` (1.3× to 1.7× faster on
  SQLite with 5 million rows).

### Breaking changes

- `VisualPipeline.PrepareAsync` has a new optional `measures` parameter **before** the cancellation token: pass the
  token by name (`cancellationToken: token`).
- `FieldDescriptor`, `AnalyticQuery` and `ModelField` gained optional positional parameters: source compatible,
  recompile code built against v0.2.

### Report format

`easybi/v1` stays backward compatible: new optional `measures` (report) and `time` (measure) properties, new filter
operators `Between`, `Current`, `Last`, `Previous`. Files using them cannot be opened by v0.2.

## 0.2.0-beta.1 — 2026-10-19

### Added

- **Dashboard** built from a panel, a layout API and behaviors (#10), laid out with greedy items and no gaps (#14);
  visuals built by dragging fields onto it (#15).
- **Combined charts**: a chart type per measure, with a secondary value axis (#11).
- **Drag and drop** infrastructure, reusable by applications (#13).
- **Themes**: EasyBI light and dark, following WPF UI and Material Design (#17).

### Fixed

- Small LiveCharts2 and OxyPlot charts stay readable (#12).

### Breaking changes

- Dashboards are laid out with greedy items in rows and columns instead of a grid with gaps (#14).

## 0.1.0-beta.1 — 2026-10-16

First published version.

- Semantic models over `IQueryable`, query engine pushing filters, grouping, aggregates, sort and top to the provider.
- Designer, visuals, LiveCharts2 and OxyPlot connectors.
- Global filters and cross-filtering (#2).
- English and French, with runtime language switching (#4).
- NuGet packages published with Trusted Publishing (#3, #5).
