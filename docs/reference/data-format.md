# Data format

When a model is reached remotely, these travel between the application and the server: a model's metadata, the request
of a visual, its data, the distinct values of a dimension, the visual types, and the comparisons
over time. `DataSerializer` (EasyBI) writes and reads
them as plain JSON, so that the server can be written in .NET or in any other language. The transport is yours (see
[Your own data source](../guide/semantic-model.md#your-own-data-source)).

| What | Write | Read |
|---|---|---|
| Metadata | `Serialize(ModelMetadata)` | `DeserializeMetadata(json)` |
| Request of a visual | `Serialize(VisualDataRequest)` | `DeserializeRequest(json)` |
| Data of a visual | `Serialize(VisualData)` | `DeserializeData(json)` |
| Distinct values asked by a filter | `Serialize(DistinctValuesRequest)` | `DeserializeValuesRequest(json)` |
| Distinct values | `Serialize(DistinctValues)` | `DeserializeValues(json, dataType)` |
| Visual types | `Serialize(context.VisualTypes.Definitions)` | `DeserializeVisualTypes(json)` |
| Comparisons over time | `Serialize(TimeCatalog)` | `DeserializeTimeCatalog(json)` |

`DataSerializer.Options` reads and writes the same JSON with `JsonSerializer` directly: on a stream, with ASP.NET Core's
`Results.Json`, `HttpClient`'s `ReadFromJsonAsync`...

## Metadata

```json
{
  "name": "sales",
  "caption": "Sales",
  "fields": [
    { "name": "Date", "caption": "Date", "kind": "Dimension", "dataType": "Date", "isCalculated": false },
    { "name": "Region", "caption": "Region", "kind": "Dimension", "dataType": "Text", "isCalculated": false },
    { "name": "Amount", "caption": "Revenue", "kind": "Measure", "dataType": "Number", "defaultAggregation": "Sum", "format": "#,##0 €", "isCalculated": false },
    { "name": "MarginRate", "caption": "Margin rate", "kind": "Measure", "dataType": "Number", "format": "P1", "isCalculated": true }
  ]
}
```

Captions are in one language: a server that translates them returns them in the language the application asks for (the
sample's server follows the request's `Accept-Language`).

## Request

```json
{
  "visual": {
    "model": "sales",
    "type": "Bar",
    "axis": [ { "field": "Date", "grain": "Quarter" } ],
    "legend": { "field": "Channel", "grain": "None" },
    "values": [ { "measure": "Amount" }, { "measure": "WebRevenue" } ],
    "filters": [ { "field": "Region", "operator": "In", "values": [ "North" ], "grain": "None" } ]
  },
  "measures": [ { "name": "WebRevenue", "caption": "Web revenue", "model": "sales", "formula": "SUM([Amount]; [Channel] = \"Web\")" } ],
  "hasTooltips": true,
  "today": "2026-10-27",
  "uiCulture": "en-US",
  "formatCulture": "en-US"
}
```

`visual` is a visual as in the [report format](report-format.md), with the filters of its page and the selections of
other visuals already applied. `measures` are the end user's calculated measures it uses. `today` is the user's day
(`yyyy-MM-dd`, no time zone), on which relative periods and comparisons with a year earlier are computed. The cultures
are omitted for the server's own.

## Data

```json
{
  "result": {
    "columns": [
      { "key": "Region", "caption": "Region", "role": "Dimension", "dataType": "Text" },
      { "key": "Date.Year", "caption": "Date (Year)", "role": "Dimension", "dataType": "Text" },
      { "key": "Amount", "caption": "Revenue", "role": "Measure", "dataType": "Number", "format": "#,##0 €" }
    ],
    "rows": [
      [ "North", { "grain": "Year", "key": 2023 }, 1258638.78 ],
      [ "North", { "grain": "Year", "key": 2024 }, 1385525.22 ]
    ]
  },
  "matrix": {
    "rowCaptions": [ "Region" ],
    "columnCaption": "Date (Year)",
    "rows": [ { "values": [ "North" ], "labels": [ "North" ] }, { "values": [ "South" ], "labels": [ "South" ] } ],
    "columns": [ { "values": [ { "grain": "Year", "key": 2023 } ], "labels": [ "2023" ] }, ... ],
    "measures": [ { "key": "Amount", "caption": "Revenue", "format": "#,##0 €" } ],
    "cells": [ [ [ 1258638.78 ], [ 1385525.22 ] ], [ [ 1064750.5 ], [ 1059973.01 ] ] ],
    "rowTotals": [ [ 2644164.0 ], [ 2124723.51 ] ],
    "columnTotals": [ [ 2323389.28 ], [ 2445498.23 ] ],
    "grandTotals": [ 4768887.51 ]
  }
}
```

`result` has one row per group, with one value per column. `matrix` is only there for a matrix: its cells are indexed
`cells[row][column][measure]` (see `MatrixData`).

## Values

| Value | JSON |
|---|---|
| Missing | `null` |
| Text, enum | `"North"` |
| Number | `1258.5` (`"NaN"` for a value that is not a number) |
| Boolean | `true` |
| Date | `"2024-03-10"`, or `"2024-03-10T14:30:00.0000000"` with its time |
| Period of a date grain (year, quarter, month) | `{ "grain": "Month", "key": 202403 }`: the key is `2024`, `20241` (Q1) or `202403` |

The column's `dataType` tells a date from a text: in a `Date` column, `"2024-03-10"` is read as a date.

## Distinct values

A filter asks for the values of a dimension, at most `limit` (10,000 by default); when the list was truncated, a search
asks for the values containing a text, ignoring case:

```json
{ "field": "Customer", "search": "dupont", "limit": 10000 }
```

The answer lists the values in order, read with the type of their dimension (`Metadata.GetField(field).DataType`), and
tells whether there were more than the limit:

```json
{ "values": [ "Alice Dupont", "Hugo Dupont", null ], "isTruncated": false }
```

## Compatibility

Like the report format, this format only grows with optional properties: a reader ignores properties it does not know
and uses defaults for the missing ones, so that an application and its server can be updated one after the other.

## Visual types

A client offers and checks the [visual types](../customization/visual-types.md) from their definitions:

```json
[
  {
    "type": "barista.treemap",
    "caption": { "default": "Treemap", "fr": "Carte proportionnelle" },
    "group": "Composition",
    "axis": { "isUsed": true, "minFields": 1, "maxFields": 2, "caption": "Groups" },
    "legend": { "isUsed": false, "minFields": 0 },
    "values": { "isUsed": true, "minFields": 1, "maxFields": 1, "caption": "Size" },
    "hasTooltips": true,
    "format": "Chart",
    "options": [ { "key": "labels", "kind": "Toggle", "label": "Show labels", "default": true, "choices": [] } ],
    "rules": [ { "requires": { "maxTop": 50 }, "message": "A treemap shows at most 50 rectangles." } ]
  }
]
```

A text is a string, or an object with its `default` and its translations. A condition (`requires` of a rule, `appliesTo`
of an option) can hold `types`, `axis`, `legend`, `values` and `fields` (each `{"min":1,"max":3}`, without `max` for no
limit), `maxTop` and `content` (`Text`, `Image`, `Variable`); a visual matches when it meets all of them. A rule written
in C# (`Validate`) does not travel. `type`, the `key` of an option, the `value` of a choice, and both parts of a rule are
required; a missing caption or label reads as the id it names.

## Comparisons over time

A client offers the [periods, presentations and accumulations](../visuals/time-comparisons.md) of a catalog, and the
server computes them:

```json
{
  "periods": [
    { "id": "lastYear", "caption": { "default": "Same period last year", "fr": "Même période l'an dernier" }, "shortCaption": { "default": "Y-1", "fr": "N-1" }, "hasOffset": false }
  ],
  "outputs": [
    { "id": "acme.index", "caption": "Index", "columnCaption": "{0} index vs {1}", "format": "N0", "isChange": false }
  ],
  "accumulations": [
    { "id": "acme.fiscal", "caption": "Fiscal year to date" }
  ]
}
```

`id` is required. A period with `hasOffset` takes the `count` and the `unit` of the measure's `time`. `symbol` stands for
a presentation on a chip. The C# code of an entry does not travel.
