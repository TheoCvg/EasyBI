# Building a visual

What the end user does in the **Visualizations** pane, step by step, in the report editor as in the `VisualEditor`. Everything here works
out of the box: this page is also a base for your application's user help.

## Add fields

The **Data** pane shows every model with its fields under it. Drag a field onto a well, **check** it, or **double-click** it: what the
model adds up (Σ) and measures go to the values, the other columns to the axis.

The fields that the selected visual shows are **checked**. Unchecking one removes it from all its wells; its filters stay. A hierarchy
has its own box: its columns are not checked with it. A
[set](../variables.md) checks the column whose values it gathers. When a field cannot be added or removed, the box stays as it was and the
**Visualizations** pane says why.

The first field of a visual gives it its model, unless the model it has is [related](../relations.md) to that of the field; the
filters count, so a visual keeps its model until they are removed too. The **+** of a
model adds a calculated measure or column, a column from a related model, a hierarchy or a variable to it. A search unfolds the models that have a match.

While a field is dragged, the wells tell whether they take it. A column goes
everywhere: grouped by on the axis and in the legend, aggregated in the values. A measure is only a value or a filter.

A well that refuses a field says why, in the end user's language:

| Refusal | When |
|---|---|
| *Margin rate is a measure: only columns go in Axis* | A measure dropped on the axis or the legend. |
| *Top customers is a set of values...* | A [set](../variables.md) dropped on the values, on X or on the size. |
| *Region is already in Axis* | The field is already there. |
| *Category holds a single field* | The type allows one field there (a pie's category). |
| *Axis is not used by this type of visual* | A KPI has no axis, for instance. |
| *Region belongs to the model "Sales", not related to the one of this visual* | The visual has fields of a model without a [relation](../relations.md) to it. |

## Pick a visual type

The icons at the top of the pane are the types; hovering one shows its name. A type that the active renderer cannot draw is greyed.

The **wells follow the type**: their names and limits change, and the wells a type does not use disappear.

| Type | Wells |
|---|---|
| Bars, stacked bars, lines, areas | Axis (up to 3 fields), Legend, Values, Tooltip, Filters |
| [Points](../../visuals/scatter.md) | Detail (up to 3 fields), Legend, X axis (1), Y axis, Size (1), Tooltip, Filters |
| Pie, donut | Category (1), Value (1), Tooltip, Filters |
| Waterfall | Axis (1 to 3), Value (1), Tooltip, Filters |
| KPI | Values, Filters |
| Gauge | Value (1), Filters |
| Table | Rows (up to 8), Values, Filters |
| Matrix | Rows (up to 7), Columns (1), Values, Filters |

!!! note "Nothing is lost when the type changes"
    A well the new type does not use keeps its fields and stays shown, marked *Not used by this type of visual*, until
    the end user removes them or picks a type that uses them again.

## Arrange the chips

A field in a well is a **chip**. Its badges sum its settings up: `Σ` or `avg` (aggregation), `Quarter` (grain), `Δ% Y-1`
(time comparison), `Y2` (secondary axis), `↓` (sort).

- **Move** a chip by dragging it, within its well (the order of the axis or of the series) or to another well: a column
  moved from the axis to the values is aggregated instead of grouped by.
- **Remove** it with its `×`, or with ++delete++ once selected.
- **Select** it with a click: its settings show under the wells.

## The menu of a field

`▾` on a chip, or a right click, opens its menu, as in Power BI:

| Entry | What it does |
|---|---|
| Remove field | Takes it out of the visual. |
| Rename for this visual | Types another name in place (++enter++ keeps it, ++escape++ cancels). The axis, legend, series, headers and tooltips of this visual show it instead of the whole name, a time calculation's included (*Revenue* for *Amount Δ% Y-1*); the model and the other visuals keep the field's own. A blank name gives it back. Not for a field that opens a hierarchy, which shows the names of its levels. |
| Move | Up, down, to the top or to the bottom of its well. |
| Sum, Average, Count... | The aggregation of a column used as a value. |
| Show value as | The value against a total: [% of grand total, of the row's, of the column's](../../visuals/show-value-as.md). |
| Over time | No calculation, an accumulation (year to date...), or a comparison with a period (last year...) shown as its value, its difference or its difference in %. How far back, and the periods of the report, are set under the wells. |
| Granularity, Hierarchy | For a date on the axis: its level; for a field of the axis, the hierarchy users go down from it. |
| Sort | Sorts the visual on the field. |
| More settings… | Selects the chip: all its settings show under the wells. |

Each choice is a change of the visual like the others: it can be undone, and a [rule](rules.md) can refuse it. The application adds its own
entries with [`FieldMenuBuilding`](customizing.md#add-entries-to-the-menu-of-a-field).

## Set the details

The **Build** tab shows the settings of the selected chip under the wells; the **Format** tab those of the visual. A filter is set in the
**Filters** pane, on its card.

| Selection | Sections |
|---|---|
| A value | Aggregation (of a column), [chart type and secondary axis](../../visuals/combined-charts.md), sort; [over time](../../visuals/time-comparisons.md) (added up, compared, favorable direction); [formatting](../../visuals/conditional-formatting.md) |
| A field of the axis or the legend | Grain (dates), sort, [value labels](../../visuals/value-labels.md) |
| A filter (Filters pane) | Its values, a period for a date, a comparison for a number, or the [first or last values](../filtering.md#first-or-last-values) by a measure |
| The visual (Format tab) | [Title, axes, data labels, colors, background and border](../../visuals/format.md), sort, Top N, [legend](../../visuals/legends.md), [tooltips](../../visuals/tooltips.md), the renderer's options |

The Format tab has a search box, and each of its cards a button giving its default settings back.

### Filters

The **Filters** pane has the filters of the visual, those of its page and those of all the pages. **+ Add a filter** lists the fields that
can filter at each level; a field can also be dropped there. A folded card says what its filter keeps (*First 10 by Revenue*, *Last 3
months*). **↺** clears the filter, which stays in the list, and **✕** removes it. The search box shows only the filters whose field or values
match, at every level.

## Undo, redo, keyboard

Every change can be undone: **Ctrl+Z**, **Ctrl+Y** (or Ctrl+Shift+Z), or the arrows of the toolbar. In the report editor, the history is
the page's: a change of a visual is a step of it, as a move on the page. In the `VisualEditor`, it keeps 100 steps and starts over when
another visual is loaded.

Once a chip is selected, the keyboard drives the wells (in the report editor, while the keyboard is in the Visualizations pane):

| Keys | Action |
|---|---|
| ++left++ / ++right++ | Previous / next chip |
| ++up++ / ++down++ | Chip of the well above / below |
| ++ctrl+left++ / ++ctrl+right++ | Move the selected chip within its well |
| ++delete++ | Remove the selected chip |
| ++escape++ | Select the visual (its settings show) |

Text boxes and lists keep their own keys: typing a title never moves a chip.
