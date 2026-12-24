# Report format (`easybi/v2`)

`ReportSerializer` writes and reads a report as JSON. The format has a [JSON schema](../schemas/easybi-v2.json), made from
the C# contracts: an editor completes and checks a report that names it, and other languages generate their types from it.

```json
{
  "$schema": "https://theocvg.github.io/EasyBI/dev/schemas/easybi-v2.json",
  "schema": "easybi/v2",
  "title": "Dashboard",
  "pages": [
    {
      "id": "overview",
      "title": "Overview",
      "visuals": [
        {
          "title": "Revenue by region and channel",
          "model": "sales",
          "type": "Bar",
          "axis": [ { "field": "Region", "labels": { "Île-de-France": "IDF" } } ],
          "legend": { "field": "Channel" },
          "legendPosition": "Bottom",
          "values": [ { "measure": "Amount" }, { "measure": "Count", "seriesType": "Line", "secondaryAxis": true } ],
          "tooltip": { "showPercent": true, "values": [ { "measure": "Quantity" } ], "template": "{category}: {value}" },
          "filters": [
            { "field": "Product.Category", "operator": "In", "values": [ "Services" ] },
            { "field": "Date", "operator": "Last", "values": [ "12" ], "grain": "Month" }
          ],
          "extensions": { "LiveCharts2": { "scrollable": true } }
        }
      ]
    }
  ],
  "filters": [
    { "model": "sales", "filter": { "field": "Region", "operator": "In", "values": [ "North", null ] } }
  ]
}
```

`schema` is the version of the format, required: another one is refused. `$schema` is optional, and EasyBI ignores it. A
report only writes what it uses: a missing property has its default value.

`pages` are the pages of the report, in the order of their tabs. Each has an `id`, a `title`, its `visuals`, its own `filters`, written like
those of the report and added to them, and its [`layout`](#layout). The `id` of a visual is unique in the report.

A visual's `type` is the id of its visual type: one of EasyBI's (`Bar`, `StackedBar`, `Line`, `Area`, `Scatter`, `Pie`,
`Donut`, `Waterfall`, `Kpi`, `Gauge`, `Table`, `Matrix`, `Text`, `Image`, `Variable`, read whatever their case) or one an application
declares. A measure's `seriesType` draws its series with another cartesian type than the visual's.

`"caption": "Zone"` on a field of the `axis` or the `legend`, or on a value, is the name this visual shows for it ("Rename for this
visual"); without it, the visual shows the field's own. Only the visual shows it: queries, filters and selections use the field.

`"hierarchy": "Date"` on a field of the `axis` names the [hierarchy](../visuals/hierarchies.md) that users go down from
this field: one of the model, or of the report, which lists its own:

```json
"hierarchies": [
  { "name": "hierarchy_3f2a", "caption": "Places", "model": "sales", "levels": [ { "field": "Region" }, { "field": "City" } ] }
]
```

A filter of the report or of a page has two optional settings for [readers](../guide/editor/index.md#reading-view), beside its `model` and its `filter`:
`"isLocked": true` when they cannot change it, `"isHidden": true` when they do not see it. One that is not filled in yet has the operator `NotIn` and no `values`: it keeps everything.

`columns` lists the [columns that users made](../guide/report-columns.md), which visuals, filters and formulas name like those of
their model: `groups` of values (`others`, when given, gathers the rest) or `bins` of the numbers of a `field`, or a `formula` over the
columns of each row, named as in the model, with an optional `format` for its numbers. `from` takes the column from a related `model`: the
`type` of its values, and the `aggregation` of those of a column when several rows are put together.

```json
"columns": [
  { "name": "column_5c1e", "caption": "Language", "model": "customers", "field": "Country",
    "groups": { "groups": [ { "name": "French-speaking", "values": [ "FR", "BE" ] } ], "others": "Others" } },
  { "name": "column_90ab", "caption": "Ages", "model": "customers", "field": "Age", "bins": { "width": 10 } },
  { "name": "column_77d2", "caption": "Full name", "model": "customers", "formula": "[FirstName] & \" \" & [LastName]" },
  { "name": "column_e410", "caption": "Revenue", "model": "customers", "from": { "model": "sales", "field": "Amount", "type": "Number", "aggregation": "Sum" } }
]
```

A scatter chart can have a measure on `x` and one for the `size` of its points, written like those of `values`:
`"x": { "measure": "Amount" }`. `"axisScale"` is `Categories` or `Continuous`, omitted when the chart
[decides](../visuals/axis-scale.md).

`format` is the [look of the visual](../visuals/format.md); each part and each property is optional:

```json
"format": {
  "title": { "subtitle": "In euros", "fontSize": 18, "alignment": "Center", "color": "accent" },
  "frame": { "background": "#FFF8E7", "borderColor": "series2", "borderWidth": 2, "cornerRadius": 8 },
  "xAxis": { "hideTitle": true, "showGridLines": true },
  "yAxis": { "title": "Euros", "minimum": 0, "maximum": 100, "numberFormat": "#,##0,K" },
  "secondaryAxis": { "isHidden": true },
  "dataLabels": { "isShown": true, "position": "InsideEnd", "numberFormat": "N0" },
  "colors": [ { "field": "Region", "value": "North", "color": "#D64550" }, { "field": "Amount", "color": "accent" } ]
}
```

`"isLocked": true` on a visual keeps it from being changed, moved or removed in the [editor](../guide/editor/configuration.md#locked-visuals) until it is
unlocked; omitted otherwise.

`theme`, at the root of the report, is its [theme](../customization/report-themes.md): the colors, the font and the default look of its visuals, written
like `format`. The report has the whole theme, so that it looks the same everywhere; `id` is that of the catalog it comes from, omitted
for a theme of its own. The same object is also a file, with `"schema": "easybi-theme/v1"`.

```json
"theme": {
  "id": "acme.brand",
  "name": "Acme",
  "colors": { "palette": [ "#0B5FA5", "#E07A1F" ], "pageBackground": "#F4F7FB" },
  "dark": { "pageBackground": "#0E1621" },
  "font": { "family": "Georgia", "size": 13 },
  "visuals": { "title": { "alignment": "Center" } },
  "types": { "Kpi": { "frame": { "borderWidth": 0 } } }
}
```

`extensions` holds settings the format does not know, by owner: the [options of a connector](../customization/connectors.md#renderer-options)
under its name, those of a visual type under its id, those of your application. Each one is an object, or a text.

`null` in `values` means a missing value. Besides `In` and `NotIn`, a date filter's `operator` can be `Between`
(values: from and to as `yyyy-MM-dd`, inclusive, `null` for an open end), `Current`, `Last` or `Previous` (value: the
number of periods; `grain` is their unit). A column of numbers or, in a visual, a measure can be compared:
`GreaterThan`, `GreaterThanOrEqual`, `LessThan`, `LessThanOrEqual` (value: the number, invariant) or `Range` (values:
minimum and maximum, inclusive, `null` for an open end). In a visual, a comparison with an `"aggregation"`
compares the aggregated values of the column, group by group:
`{ "field": "Amount", "operator": "GreaterThan", "values": ["1000"], "aggregation": "Sum" }`. In a visual, `Top` or
`Bottom` keeps the values of the column with the highest or the lowest measure (value: how many; `by`: the measure, written like those of `values`):
`{ "field": "Product", "operator": "Top", "values": ["10"], "by": { "measure": "Amount" } }`. An `AnyOf` filter keeps the rows matching every filter of one of its
`alternatives` (its `field` and `values` are empty): cross-filtering builds one when several selected elements differ
on more than one column, `{ "field": "", "operator": "AnyOf", "values": [], "alternatives": [[...], [...]] }`.
`EasyBIContext.Validate(report)` reports the unknown
models and fields of a loaded report, and the formulas that no longer match their model.

Calculated measures created by the end user are saved with the report (the property is omitted when there are none),
and visuals reference them by name like a field:

```json
"measures": [
  { "name": "calc_3f9a1c0d2b7e", "caption": "Margin rate", "model": "sales", "formula": "[Margin] / [Amount]", "format": "P1" },
  { "name": "Amount", "caption": "Average revenue", "model": "sales", "formula": "AVERAGE([Amount])", "format": "N0" }
]
```

A measure named like a measure of its model (the second one) redefines it in the report; an empty `caption` keeps the
model's.

The report's [variables](../guide/variables.md) are saved with their current values (the property is omitted when
there are none). Values are invariant, like filter values:

```json
"variables": [
  { "name": "N", "model": "sales", "formula": "10 BETWEEN 3 AND 25", "value": "12", "format": "N0" },
  { "name": "TopCustomers", "model": "sales", "formula": "SELECT TOP [@N] [Customer] ORDER BY [Amount] DESC" }
]
```

A variable is its `formula`, stored with field names (see [the formulas of variables](../guide/variables.md#what-a-formula-gives));
`value` is the value the end user gave a parameter, omitted while it is its formula's. Visuals reference
variables by name: a filter value `"[@N]"` (a set's values with `In` and `NotIn`), `"topVariable": "N"`, a field
`{ "field": "Customer", "set": "TopCustomers" }` grouped in true (the set's values) and false (the others), `[@N]` in a
formula, `{N}` in a title or a text, and `{ "type": "Variable", "variable": "N" }` shows one on the dashboard.

Text and image visuals carry their content and no model:

```json
{ "type": "Text", "text": { "text": "Sales dashboard", "fontSize": 24, "isBold": true, "alignment": "Left" } }
{ "type": "Image", "image": { "data": "iVBORw0KGgo...", "mediaType": "image/png", "fit": "Contain" } }
```

## Layout

The `layout` of a page says where its visuals go, by their `id`: [bands](../dashboard/layout.md) of items. Sizes that are not written
are greedy, and a page without a layout shows its visuals two per line.

```json
"layout": {
  "columns": 12,
  "rowHeight": 110,
  "bands": [
    {
      "mode": "Fit",
      "items": [
        { "visualId": "...", "rowSpan": 1 },
        { "split": "Row", "children": [ { "visualId": "...", "columnSpan": 6 }, { "visualId": "..." } ] }
      ]
    },
    { "mode": "Scroll", "items": [ { "visualId": "...", "width": 360 }, { "visualId": "..." } ] }
  ]
}
```

A [free page](../dashboard/layout.md#free-pages) has `free` instead: how it shows (`display`: `Page` by default, `Width` or `ActualSize`), and its items
from back to front. It has no size, and positions may be negative.

```json
"layout": {
  "free": {
    "items": [
      { "visualId": "...", "x": 20, "y": 20, "width": 800, "height": 500 },
      { "visualId": "...", "x": 600, "y": 40, "width": 200, "height": 120 }
    ]
  }
}
```

The same file renders identically with any connector.
