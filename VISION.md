# EasyBI v2: where we are going

This is the target of the next major version, agreed on 2026-12-17. Every change made from now on should move the project
towards it. The steps that get us there are planned separately; this document says *what* EasyBI should become and
*why*, not in which order.

## Why a v2

EasyBI 0.6 works, but it grew feature by feature without a shared picture, and it shows:

- too many packages for a developer to pick from (core, WPF, two renderers, two themes, navigation);
- the split between dimensions and measures blocks common charts: "number of customers by revenue bracket" is
  impossible because revenue is a measure and cannot go on an axis;
- the designer looks cheap and is not intuitive, for developers and end users alike;
- end users must write SQL-like formulas to define calculations or sets;
- the WPF API is built around classes named `...ViewModel`;
- the contracts mix data with C# delegates, so they cannot cross an HTTP boundary, which a web version needs.

EasyBI is in beta and has no users to keep compatible: v2 is free to break the API and the report format.

## Principles

1. **Power BI is the reference.** Same vocabulary, same data model, same gestures, wherever it makes sense: someone who
   knows Power BI should feel at home.
2. **Every contract is serializable and platform-neutral.** JSON with a published schema. The web (any framework, any
   chart library, data over HTTP) is a first-class target, not a later port.
3. **The server computes, the client displays.** The BI logic (queries, combining models, pivoting, formatting,
   comparisons) runs in `EasyBI` (.NET). A client (WPF today, the web tomorrow) only provides the UI and the drawing.
4. **EasyBI describes, chart libraries draw.** EasyBI turns data into a description of the chart; connectors translate
   it for a charting library.
5. **The API is centered on controls.** Properties, events and commands on controls, usable with or without MVVM.
   No class is called `...ViewModel`.
6. **One package per platform, no code for end users.** Formulas stay available to experts, never required.

## Architecture

```
            Server (.NET)                                            Client (WPF, then web)
Sources ─▶ Related models ─▶ EasyBI engine ─▶ Described visual (JSON) ─▶ Connector ─▶ LiveCharts2, ECharts...
(IQueryable)  (common fields)  (queries, combining,         ▲                               │
                                pivot, format)              └── Context (filters, selection, ◀──┘
                                                                parameters, drill path)
```

In WPF, server and client run in the same process and exchange the same objects without HTTP. On the web, the same
contracts travel as JSON.

## Packages

| Package | Content |
|---|---|
| `EasyBI` (`netstandard2.0`, `net8.0`) | Model, query engine, contracts, JSON, chart description. Merges today's `EasyBI.Abstractions` and `EasyBI.Core`. |
| `EasyBI.Wpf` (`net462`, `net8.0-windows`) | Controls, built-in visuals (KPI, table, matrix, gauge, text, image), theme presets following WPF UI and Material Design **without depending on them** (they only map resource keys), and the **LiveCharts2** connector as the default. |
| `EasyBI.Wpf.OxyPlot` | Optional connector. |
| Later: `EasyBI.AspNetCore` | Ready-made HTTP endpoints over the contracts. |
| Later: JS/TS packages | Types generated from the JSON schema, web connectors and controls. |

Removed: `EasyBI.Themes.*` (folded into `EasyBI.Wpf`), `EasyBI.Wpf.Navigation` (becomes sample code and a tutorial),
the separate package of the default renderer.

## Contracts

Everything a client and a server exchange is a serializable record with a JSON schema:

| Contract | Content |
|---|---|
| Metadata | Tables, columns, measures, relations, hierarchies. Catalogs (visual types, aggregations, comparisons over time) appear as **descriptors**: an id, a caption, declarative rules. |
| Report | The report definition, schema `easybi/v2` (no migration from `easybi/v1`). |
| Visual request / response | The response carries the **described chart, ready to draw**. |
| Chart description | See below. |
| Context | Filters (report, page, visual), selection, parameters, drill path. |

**No delegate in a contract.** A developer's C# extension (a comparison period, a calculation, a rule) runs in the
engine; clients only see its id and caption. Captions are sent already translated into the culture of the request.
Today's delegates (`Func<string>` captions, `RendererOption.AppliesTo`, `ComparisonPeriod.Shift`,
`ComparisonOutput.Compute`, `Accumulation.Start`, `RenderRequest.Select`/`OpenMenu`/`Tooltip`) are split into a
serializable descriptor and engine-side behavior.

## Data model

Modelled on Power BI:

- **Tables.** A table is an `IQueryable`. Its columns are discovered from the entity type; configuration only adds
  captions, formats and hidden columns.
- **Relations between models on common fields** (`Sales.Customer ↔ Customers.Id`, `Sales.Region ↔ Budget.Region`).
  A filter on a common field applies to every related model. A visual may mix fields of related models: the engine
  queries each model grouped by the common fields (each query stays inside its `IQueryable`, so it is translated to
  SQL), then combines the aggregated results.
- **Columns go anywhere.** On an axis a column groups, numbers included. In the values it is aggregated, chosen from
  the field's menu: sum, average, min, max, count, distinct count, don't summarize.
- **Explicit measures** (declared by the developer or built by the user) go in the values only.
- **Groups, bins and calculated columns**, row-level or computed from a related model: "revenue of the customer" on
  *Customers* computed from *Sales* gives "number of customers by revenue bracket".
- **Hierarchies.** Dates get one automatically (year > quarter > month > day); the developer declares others
  (category > product); users can build their own.

## Chart description and connectors

- A described visual holds its type, its **encodings** (X, Y, legend, size, detail, tooltips; small multiples later),
  the aggregated data, the formatting (axes, legend, labels, colors, conditional formatting) and the interactions
  available. It is generic enough for any chart library, in the spirit of Vega-Lite.
- A connector reads **only** the description (never the report definition) and declares what it supports; the editor
  greys out the rest.
- Built-in visuals (KPI, table, matrix, gauge, text, image) use the same description; on the web they become
  components of the web client.
- Default library: **LiveCharts2**. Today's `ChartData` (categories × series) becomes a special case: scatter charts
  and continuous axes must be expressible.

## Interactions: one context, passed along

- **Cross-filtering**, as today.
- **Drill-down and drill-up** on hierarchies, with Power BI's drill mode.
- **Navigation** from report to report, built by the application on public building blocks (the menu of a visual and
  the context) and shown in a tutorial and the sample.
- The context is serializable, so it can travel in a URL or an HTTP call.

## API

- Controls (`ReportEditor`/`ReportView`, `VisualView`, filters pane...) with dependency properties, routed events and
  commands.
- Classes are named after what they are, like WPF's `ListBoxItem`: `ShelfItemViewModel` → `ShelfItem` (or `FieldWellItem`,
  Power BI's term), `FilterItemViewModel` → `FilterItem`, `DesignerViewModel` → a name to choose (`DesignerContext`
  clashes with `EasyBIContext`). Only what developers need stays public.
- The editing state (fields, wells, declarative rules) lives in `EasyBI`, without WPF, so that every client uses it.
- Everything stays customizable: catalogs developers and users extend, no closed lists.

## User interface

To be validated on clickable mockups before any code.

- **One report editor, like Power BI**: the report page with its panes: **Filters** (this visual, this page, all
  pages), **Visualizations** (type gallery; *Build* with the field wells; *Format* with searchable cards) and
  **Data** (the fields). Reading mode is today's dashboard.
- **Layout: both.** A page is either a **grid without gaps** that adapts to its width (today's dashboard) or a
  **free canvas** where visuals are placed to the pixel, like Power BI.
- **Calculations without code:**
  1. the field's menu: aggregation, "show value as % of total", comparison with a previous period;
  2. **quick measures**: pick a calculation (filtered value, difference, ratio, year-over-year, year-to-date, running
     total, average per category, ...) and drop fields into it; the measure is generated;
  3. a **Top N filter** type in the filters pane, and a dialog for parameters (Power BI's what-if parameters).
- **Formulas for experts** keep EasyBI's own syntax (not DAX), shown and editable from the generated measures.

## What today's features become

Nothing is dropped without a replacement:

| Today | v2 |
|---|---|
| Dimensions and measures declared fluently | Columns discovered from the entity, plus explicit measures |
| Calculated measures (formulas) | Quick measures, formula kept for experts (same syntax) |
| Editable code measures | Kept |
| Variables: parameters | Parameter dialog |
| Variables: computed values | Measures |
| Variables: sets (`SELECT TOP ...`) | Top N filter, groups |
| Comparisons over time (catalogs) | Field menu and quick measures; catalogs stay in the engine |
| Conditional formatting, tooltips, legends, value labels | Format pane |
| Excel-like value filters, numeric and relative filters | Filters pane, three levels |
| Cross-filtering, matrix, gauge, donut, waterfall, combined charts | Kept, through the chart description |
| Custom visual types | Kept, with declarative rules |
| Separate designer, rules, slots | Single report editor (to validate), declarative rules |
| Dashboard (grid without gaps, drag and drop, selection, copy/paste, keyboard, lazy loading, text and image) | Report page, grid layout, alongside the free canvas |
| Client/server sample (#78) | Generalized: everything goes through the contracts |
| `Themes.*` and `Wpf.Navigation` packages | Theme presets in `EasyBI.Wpf`; navigation in the sample and a tutorial |

## Decisions log

| Date | Decision |
|---|---|
| 2026-12-17 | Power BI is the reference; one default chart library (LiveCharts2) reached through a chart description; no SQL-like syntax required from end users; navigation is not a package; no `...ViewModel` classes, API centered on controls. |
| 2026-12-17 | Several models combined on common fields; drill-down and navigation both, on one context; `Abstractions` and `Core` merged into `EasyBI`; no DAX; schema `easybi/v2` without migration; grid and free layout both; every contract serializable for a web port. |
