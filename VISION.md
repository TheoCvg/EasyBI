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
| Report | The report definition, schema `easybi/v2` (no migration from `easybi/v1`), published with the one of the data exchange. |
| Visual request / response | The response carries the **described chart, ready to draw**. |
| Chart description | See below. |
| Context | Filters (report, page, visual), selection, parameters, drill path. |

**No delegate in a contract.** A developer's C# extension (a comparison period, a calculation, a rule) runs in the
engine; clients only see its id and caption. The texts of the catalogs hold every language (`LocalizedText`), so that a
client reads a catalog once; the captions of a model are sent translated into the culture of the request.
Visual types, options, comparisons over time and the description of a visual (`VisualDescription`) are data already,
their code staying behind: what a connector calls when the user acts belongs to its platform (`IVisualHost` in WPF).

## Data model

Modelled on Power BI:

- **Tables.** A table is an `IQueryable`. Its columns are discovered from the entity type; configuration only adds
  captions, formats and hidden columns.
- **Relations between models on common fields** (`Sales.Customer ↔ Customers.Id`, `Sales.Region ↔ Budget.Region`).
  A filter goes from the "one" side to the "many" side, like Power BI (*Customers* filters *Sales*, not the other way
  round), and both ways when the relation says so. A visual may mix fields of related models: the engine
  queries each model grouped by the common fields (each query stays inside its `IQueryable`, so it is translated to
  SQL), then combines the aggregated results. What cannot be combined without being wrong (some distinct counts, some
  measures written in C#) is refused with a clear message.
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
- Default library: **LiveCharts2**. A chart of categories × series is one case of the `VisualDescription`: scatter charts and
  continuous axes are others.

## Interactions: one context, passed along

- **Cross-filtering**, as today.
- **Drill-down and drill-up** on hierarchies, with Power BI's drill mode.
- **Navigation** from report to report, built by the application on public building blocks (the menu of a visual and
  the context) and shown in a tutorial and the sample.
- The context is serializable, so it can travel in a URL or an HTTP call.

## API

- Controls (`ReportEditor`/`ReportView`, `VisualView`, filters pane...) with dependency properties, routed events and
  commands.
- Classes are named after what they are, like WPF's `ListBoxItem`: `ShelfItem`, `FilterItem`, `DesignerContext` (the
  state of a designer, `ReportDesigner.State`; `EasyBIContext` is what the application configures). Only what
  developers need stays public.
- The editing state (fields, wells, declarative rules) lives in `EasyBI`, without WPF, so that every client uses it.
- Everything stays customizable: catalogs developers and users extend, no closed lists.

## User interface

Validated on a clickable mockup on 2026-12-17 (https://claude.ai/artifact/XbrVSCXjwmwX8dpDm38LUg).

- **One report editor, like Power BI**: the report page with its panes: **Filters** (this visual, this page, all
  pages), **Visualizations** (type gallery; *Build* with the field wells; *Format* with searchable cards) and
  **Data** (the fields). Every pane can be **collapsed**. Reading mode is today's dashboard.
- **Layout: both.** A page is either a **grid without gaps** that adapts to its width (today's dashboard) or a
  **free canvas** where visuals are placed to the pixel, like Power BI.
- **Calculations without code:**
  1. the field's menu: aggregation, "show value as % of total", comparison with a previous period;
  2. **quick measures**: pick a calculation (filtered value, difference, ratio, year-over-year, year-to-date, running
     total, average per category, ...) and drop fields into it; the measure is generated;
  3. a **Top N filter** type in the filters pane, and a dialog for parameters (Power BI's what-if parameters).
- **Formulas for experts** keep EasyBI's own syntax (not DAX), shown and editable from the generated measures.

## Developer customization

A developer customizes EasyBI at three levels, depending on where the customization runs. What the user sees is
**described**, so it reaches every client; code only adds **behavior**, in the engine or in one platform.

### In the engine (.NET, for every client)

- **Data**: any source (`IQueryable`, a remote API, a cache), its tables and their relations.
- **Extensible catalogs**: aggregations, quick-measure calculations, comparison periods, formula functions, and
  **visual types** (their definition: field wells, options, rules). Declared in C#, sent to clients as descriptors.
- **Hooks**: before a query, after a result, when a visual fails, validation.
- **Report storage**: the application loads and saves reports by id.

### Described (JSON, sent to every client)

- **Report theme**: palette, fonts, default look of each visual type, like Power BI's report themes. It applies the
  same in WPF and on the web.
- **Editor configuration**: visible and collapsed panes, visual types offered, read-only mode, locked visuals.
  Today's designer rules (C# code) become described rules.
- **Menu commands** (visual, data point, toolbar): an id, a caption and where they appear. When the user picks one,
  the application receives an event with the context: this is how navigation is built.
- **Translations** of the model's captions, per culture.

### In a platform (WPF today)

- **Events and commands** of the controls (loaded, drawn, selection, command picked, page changed, saved, error);
  today's events are kept.
- **Look of the UI**: the `EasyBITheme` keys and the WPF UI / Material presets, lookless controls restyled with
  styles and templates, **slots** to insert one's own content into panes and toolbars.
- **Drawing**: chart library connectors, and the WPF rendering of a custom visual type.
- **Drag and drop** into the application's own controls.

Nothing customizable today is lost: each item finds its place in one of these levels.

## Out of scope

- **Security and permissions** (row-level security, who may edit): EasyBI is a BI library, not an application.
  The application gives EasyBI the data a user may see (through its own sources) and chooses read-only or editing.

## Roadmap

One pull request per item, on `develop`, in this order (each phase depends on the previous ones).

| Phase | Content |
|---|---|
| 0. Clean up | `EasyBI.Wpf.Navigation` moves to the sample and a tutorial; theme presets into `EasyBI.Wpf`; `Abstractions` + `Core` merged into `EasyBI`; LiveCharts2 connector into `EasyBI.Wpf`, OxyPlot as `EasyBI.Wpf.OxyPlot`; `...ViewModel` classes renamed. |
| 1. Serializable contracts | Descriptors split from behavior; the chart description (scatter, continuous axes), read alone by connectors; the serializable context replacing callbacks; JSON schema `easybi/v2`. |
| 2. Data model | Discovered columns usable anywhere with implicit aggregation, explicit measures; hierarchies with drill-down and drill-up; relations between models (combined results, filters propagated); groups, bins and calculated columns. |
| 3. Report editor | The single editor (collapsible panes, field menu, Format pane); the Filters pane (three levels, Top N, relative dates); grid and free layouts; reading mode; report theme JSON; described editor configuration and menu commands. |
| 4. Calculations without code | Quick measures (extensible catalog), parameter dialog, expert formula syntax completed. |
| 5. Web (later) | `EasyBI.AspNetCore`, TypeScript types generated from the schema, a first web connector. |

**Releases:** no beta before the end of phase 3; a beta after phase 3, another after phase 4.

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
| Separate designer, rules, slots | Single report editor, declarative rules, slots kept (WPF) |
| Dashboard (grid without gaps, drag and drop, selection, copy/paste, keyboard, lazy loading, text and image) | Report page, grid layout, alongside the free canvas |
| Client/server sample (#78) | Generalized: everything goes through the contracts |
| `Themes.*` and `Wpf.Navigation` packages | Theme presets in `EasyBI.Wpf`; navigation in the sample and a tutorial |

## Decisions log

| Date | Decision |
|---|---|
| 2026-12-17 | Power BI is the reference; one default chart library (LiveCharts2) reached through a chart description; no SQL-like syntax required from end users; navigation is not a package; no `...ViewModel` classes, API centered on controls. |
| 2026-12-17 | Several models combined on common fields; drill-down and navigation both, on one context; `Abstractions` and `Core` merged into `EasyBI`; no DAX; schema `easybi/v2` without migration; grid and free layout both; every contract serializable for a web port. |
| 2026-12-17 | Report editor validated on the mockup, panes collapsible; roadmap in six phases, betas after phases 3 and 4 only; developer customization at three levels (engine, described, platform), Power BI Embedded is not a model for it; report theme in JSON; security and permissions out of scope. |
| 2026-12-18 | `UseRenderer` replaces the default LiveCharts2 connector, without falling back to it, so that an application never mixes two chart libraries by surprise; the `...ViewModel` classes renamed, `DesignerViewModel` to `DesignerContext`. |
| 2026-12-19 | Data model: `Column` replaces `Dimension` and `Measure` of a column, `Measure` is kept for explicit measures; simple columns are visible unless hidden; relations filter from one to many by default; a result that cannot be combined is refused rather than approximated. |
| 2026-12-20 | Report editor: a report has pages, each with its visuals, filters and layout; the layout, its description and its calculations, belongs to `EasyBI` (it was WPF's) and to the `easybi/v2` file; `ReportEditor` and its panes (`FiltersPane`, `VisualizationsPane`, `DataPane`), usable on their own, replace `ReportDesigner`. |
