# What users do

Everything on this page works out of the box, and each interaction is a [behavior](customizing.md#behaviors) you can
configure, replace or remove. Every action is one undo step.

## Make visuals from fields

Drag a field from the field list onto the dashboard: next to an item, between two lines, or onto a free space. It
makes a visual; the other items make room live around a placeholder.

![Channel dragged to the right of the key indicators: a bar chart of revenue by channel appears](../images/dashboard/field-drop-animated.png)

| Dropped | Gives |
|---|---|
| A value (Σ: a measure, or a column the model adds up), where an item can go | Its KPI |
| Another column, where an item can go | The model's first value by that column: a line for a date, opening on its [years](../visuals/hierarchies.md), bars otherwise |
| A hierarchy, where an item can go | The model's first value by its first level |
| Onto an empty item | Fills it |
| Onto a visual | Adds the field to it: a value to its values, another column to its axis, then its legend; that column breaks a KPI down into bars |

??? info "Change what a field makes"
    The rules are pure functions in `FieldVisuals` (`Create`, `AddField`, `AddHierarchy`). Set `FieldDropBehavior.CreateVisual`,
    `AddField`, `CreateHierarchyVisual` and `AddHierarchy` to replace them.

## Add an item

- **"+"** on the right and bottom edges of an item adds an item next to it; "+" between lines and between bands adds a
  line or a band.
- A **free space** (room left by items of fixed size) shows a placeholder that adds an item there.
- An **empty item** offers a visual (opens the designer), a text, an image or a [variable](../guide/variables.md) to change.

## Move

Drag an item by its grip (⠿, top left on hover). Near an item's edge it goes next to it, between two lines it becomes a
line of its own, over a free space it fills it. The other items make room live; Escape cancels.

![Revenue by quarter dragged by its grip to the right of Revenue by region and channel](../images/dashboard/move-animated.png)

## Resize

Drag the handle in an item's bottom right corner. In a grid band, the item snaps to columns and rows; elsewhere, it
takes a width in pixels. Its neighbours share the rest; when they all have a fixed size, the room left becomes a free
space.

![The key indicators resized from 12 to 6 columns, leaving a free space](../images/dashboard/resize-animated.png)

The toolbar's ↔ button gives a resized item its **automatic size** back.

## Zoom and move the page

| | Zoom | Move the page |
|---|---|---|
| **Mouse** | ++ctrl++ + wheel | Wheel, with ++shift++ to go sideways on a free page; drag with the middle button, or with ++space++ and the left one |
| **Touchpad** | Pinch | Two fingers, in any direction |
| **Touch screen** | Pinch | One finger; a tap selects, a long press adds to the selection or, from the background, draws a selection box, and the grips and handles are dragged as with a mouse |
| **Keyboard** | ++ctrl+plus++, ++ctrl+minus++, ++ctrl+0++ to see all the visuals again | |

The zoom goes to what is under the pointer. The report editor also has it at the bottom right. A chart with a scroll bar keeps the fingers and the wheel for
itself. A grid makes its items narrower rather than going out of the
window. The zoom is not saved in the report, ends when another report is loaded, and works in a read-only dashboard too.

From code: `DashboardView.Zoom` (null fits the page), `ZoomTo`, `ZoomIn`, `ZoomOut`, `ScrollPage`, and `PageScale` for the result.

## Free pages

The **Page** menu of the report editor, or the ⋮ menu at the top left of the page, makes a page a grid or [free](layout.md#free-pages). It also
sets how a free page opens: on all its visuals, on their width, or at actual size. A free page has no edges: visuals go as far as wanted, and
++ctrl+0++ (or ⤢) shows them all again. On a free page:

- the page menu **adds an item**, where there is room;
- the **grip** moves an item, with the others selected with it;
- the item selected alone has **eight handles** to resize it;
- edges and centers **stick** to those of the other items, and a line shows it; hold ++alt++ to place the item freely;
- a **field dropped** on the page makes a visual there; dropped on a visual, it is added to it;
- the **Arrange** menu, in the editor's toolbar and in the item's (⧉), aligns the selected items, spreads them, and brings them to the front or
  sends them to the back.

## The item toolbar

On hover or selection, an item shows its toolbar:

| Item | Buttons |
|---|---|
| Visual | ⛶ enlarge it over the whole page (`DashboardView.Enlarge`, `Shrink`); ++escape++ comes back. The only button of a read-only dashboard |
| Any | ↔ automatic size (once resized, in a grid), ⧉ arrange (on a free page), ✎ edit, ✕ remove |
| Any, while editing | 🔒 lock it: it is not changed, moved or removed until 🔓 (see [Locked visuals](../guide/editor/configuration.md#locked-visuals)) |
| Text | Size, bold, alignment; double-click edits the text in place |
| Image | Fit: contain, cover, stretch |

✎ on a visual opens a [visual editor](../guide/editor/index.md#edit-one-visual) in a dialog; in the report editor, it selects the visual and opens its pane.

## Select

| Action | Result |
|---|---|
| Click an item | Selects it |
| ++ctrl++ + click | Adds or removes it (on a chart's bar, slice or row, extends the [cross-filtering](../guide/cross-filtering.md) instead) |
| Drag from the background | Draws a selection box |
| Click the background, ++escape++ | Unselects |
| ++ctrl+a++ | Selects everything |

## Keyboard

| Keys | Action |
|---|---|
| Arrows | Select the nearest item in that direction (++shift++ adds it) |
| ++ctrl++ + arrows | Move the selected item: Left/Right swap it with its neighbour, Down/Up move it to the next line or band |
| ++ctrl+shift+down++ / ++ctrl+shift+up++ | Move it to a new band below / above |
| ++alt++ + arrows | Extend the selected items over the free room next to them |
| ++delete++ | Remove the selection |
| ++ctrl+d++ | Duplicate the selection |
| ++ctrl+c++, ++ctrl+x++, ++ctrl+v++ | Copy, cut, paste |
| ++ctrl+z++, ++ctrl+y++ | Undo, redo |

On a [free page](#free-pages), the arrows move the selected items instead: by a pixel, or 10 with ++shift++. ++ctrl++ + arrows select the
nearest item.

## Copy and paste

Copied items keep their arrangement and sizes, and paste after the line of the last selected item, also into another
dashboard. They take along the calculated measures they use; a measure whose name is taken by another definition is
renamed. Visuals of a model the target does not know are left out.

??? info "The clipboard"
    The clipboard holds an `easybi/v2` report with the visuals and their calculated measures
    (`VisualTransfer.ClipboardFormat`), their titles as text, and their layout (`DashboardView.LayoutClipboardFormat`).
    `CreateCopy` and `Paste(data)` work without the clipboard.

## Bands

The ⋮ menu on the left of a band changes its mode (Fit, Scroll, Wrap: see [Layout](layout.md#bands)), inserts a band
or removes it. ++shift++ + wheel, or the scroll bar, scrolls a Scroll band.
