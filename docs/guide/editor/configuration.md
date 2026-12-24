# Editor configuration

What the editor shows and lets its users do is **described as data**: the panes, the visual types offered, what cannot change, the commands
of your application. One object for the application, that you can write in C# or keep in a JSON file, one for each role of your users.

=== "C#"

    ```csharp
    context.Editor = new EditorConfiguration
    {
        Panes = new() { Filters = PaneState.Collapsed },
        VisualTypes = new() { Only = [VisualType.Bar, VisualType.Line, VisualType.Table] },
        Rules = [new() { MaxFields = new() { Values = 3 }, Message = "Three measures at most" }],
        Commands = [new("sales.details", "Show the sales") { Place = CommandPlace.Element }],
    };
    ```

=== "JSON"

    ```json
    {
      "$schema": "https://theocvg.github.io/EasyBI/dev/schemas/easybi-editor.json",
      "schema": "easybi-editor/v1",
      "panes": { "filters": "Collapsed" },
      "visualTypes": { "only": [ "Bar", "Line", "Table" ] },
      "rules": [ { "maxFields": { "values": 3 }, "message": { "default": "Three measures at most", "fr": "Trois mesures au maximum" } } ],
      "commands": [ { "id": "sales.details", "caption": "Show the sales", "place": "Element" } ]
    }
    ```

    ```csharp
    context.Editor = ReportSerializer.DeserializeEditor(File.ReadAllText("editor.json"));
    ```

`EasyBIContext.Editor` applies to every `ReportEditor`, `VisualEditor` and `DashboardView` of the context, at once when it changes. Everything is
optional: without a configuration, the editor has everything. The configuration belongs to your application and is not saved in the reports.

!!! warning "A guide, not a protection"
    The configuration makes the editor simpler and avoids mistakes. It runs on the user's computer, as [reading view](index.md#reading-view) does: check
    who may change a report where it is saved, and filter confidential data in the model or on the server.

## Panes

`Panes` says how `Filters`, `Visualizations` and `Data` start:

| `PaneState` | |
|---|---|
| `Open` | Open (default) |
| `Collapsed` | Folded; the user can open it, and fold those that are open |
| `Absent` | Not there. Readers do not have the Filters pane either when it is absent |

To add a pane of yours or hide another part, use [slots](customizing.md).

## Visual types

`VisualTypes` lists the types offered (`Only`), or those that are not (`Except`). The others are **not in the gallery**. A visual of another type that is
already in the report still shows, and can still be changed.

Texts, images and variables are types too (`VisualType.Text`, `Image`, `Variable`): an `Only` list without them offers none of them on the page.

## Read only

`IsReadOnly = true` opens the reports in [reading view](index.md#reading-view), without the button that leaves it. Another configuration gives
editing back. A `VisualEditor` on its own has no reading view: do not show it to who only reads. `EasyBIContext.ForbidEditing()` does not come undone, whatever the configuration says.

## Rules

A rule describes what a change must respect, in the panes as on the page:

| `EditorRule` | |
|---|---|
| `LockType` | The type of a visual cannot change |
| `LockFields` | No field is added, removed or moved, in the wells or among the filters of the visual. Their settings still change |
| `MaxFields` | The most fields of each well: `Axis`, `Legend`, `Values`, `X`, `Size`, `Tooltip` (0: none). A visual that already has more can still be changed, but takes no other |
| `AppliesTo` | The visuals concerned (`VisualCondition`): `VisualCondition.OfType(VisualType.Table)`. All of them by default |
| `Message` | What the user reads, in several languages; EasyBI has its own by default |

`LockType` and `LockFields` leave a visual without fields free, so that new visuals can be made. Undo and redo go back whatever the rules, and visuals copied and
pasted keep their type and their fields.

They come with your [rules in code](rules.md), for what a description cannot say: a change has to be accepted by all of them.

## Locked visuals

The 🔒 button of a visual, on the page, locks it: it is not changed, moved, resized or removed until 🔓 unlocks it. Clicking in it, going down
its hierarchy and enlarging it still work.

- The lock is saved in the report (`VisualDefinition.IsLocked`), and locking is undone with ++ctrl+z++.
- A band or a page is not removed while it holds a locked visual. A copy is not locked.
- In a grid, a locked visual may still move when those around it change: it keeps its place on a [free page](../../dashboard/layout.md#free-pages).
- What concerns the whole page or report still applies to it: changing the page into a grid, the theme, deleting a hierarchy or a measure it uses.
- `CanChangeLocks = false` removes the button: visuals stay locked, or not, as the report has them.

From code, `DashboardView.SetLocked(items, isLocked)` does the same.

## Commands

A command of your application has an id, a text and a place:

| `EditorCommand` | |
|---|---|
| `Id` | What your application receives |
| `Caption`, `Description` | The text and the tooltip, in several languages |
| `Place` | `Visual`: the menu of a visual (right click). `Element`: that menu, on a bar, a row... `Field`: the menu of a field in a well. `Toolbar`: the bar of the editor |
| `AppliesTo`, `Model` | The visuals it is for; in the bar, the visual selected on the page. All of them by default |
| `EditingOnly` | Not shown to readers. They select no visual either: their bar leaves out the commands with `AppliesTo` or `Model` |

`CommandPicked` tells your application that the user picked one:

```csharp
context.CommandPicked += (_, e) =>
{
    if (e.Command.Id == "sales.details")
        ShowSales(e.Command.Interaction!.DataFilters);    // (1)!
};
```

1. `Interaction` is [what the user points at](../../customization/visual-menu.md#what-the-user-points-at): the visual, the element and the filters.
   From the bar, it is about the visual selected, and null without one. `Field` is the name of the field, from its menu.

`e.Command` is data only: `DataSerializer.Serialize(e.Command)` sends it to a server or to a web page. `e.Source` is the control it was picked in.

The [navigation between reports](../../dashboard/navigation.md) of the sample is made of such commands. For a menu that depends on more than the visual, or with
submenus, fill it in code: [`VisualMenuOpening`](../../customization/visual-menu.md) and [`FieldMenuBuilding`](customizing.md#add-entries-to-the-menu-of-a-field).
