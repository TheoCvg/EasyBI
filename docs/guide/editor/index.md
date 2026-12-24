# The report editor

The `ReportEditor` is where end users build a report, as in Power BI: a page of the report in the middle, the panes that change it beside
it, and the tabs of the pages under it. They select a visual on the page and change it in place; what they change shows at once.

| | Part | What the end user does there |
|---|---|---|
| **1** | Filters | Filters the selected visual, the page, or all the pages. A filter is a card that unfolds into its editor. |
| **2** | Visualizations | Picks the type of the visual, drops fields in its wells (**Build**), sets its look (**Format**). See [Building a visual](building-a-visual.md). |
| **3** | Data | Finds a field in the tree of the models and drags it onto a well, a filter or the page; checking it adds it to the visual, unchecking it removes it. |
| **4** | Pages | Shows a page, adds one (**+**), renames it (double-click), moves it (drag), duplicates or deletes it (right click). |

Nothing selected, the first type picked or field added makes a new visual on the page. **+ New visual** adds an empty place
and selects it. **Page** makes the page a grid or [free](../../dashboard/using.md#free-pages), where **Arrange** aligns the visuals.

## Show it

The editor needs an `EasyBIContext` (your models and renderers). `Report` is two-way: bind it to keep what the end user builds.

=== "XAML"

    ```xml
    <bi:ReportEditor Context="{Binding Context}"
                     Report="{Binding Report}" /> <!-- (1)! -->
    ```

    1. Two-way by default: every change of the end user comes back into `Report`, its filters and pages included.

=== "Code-behind"

    ```csharp
    editor.Context = context;
    editor.Report = report;              // (1)!
    // ...
    var edited = editor.Report;          // (2)!
    ```

    1. Opens the report, with a new history of changes. Its filters apply at once.
    2. The report as the end user sees it, after every change.

Every change is a step of one history, whatever the end user changed: a field in a well, a filter, the size of a visual, a page.
Ctrl+Z and Ctrl+Y undo and redo it from the page and from the panes; `Undo` and `Redo` are WPF commands of the control.

| Property | |
|---|---|
| `Context` | The models and renderers the editor offers. |
| `Report` | The report being edited (two-way). |
| `PageId` | The page shown (two-way). |
| `IsReading` | Whether the report is read rather than edited (two-way): see [Reading view](#reading-view). |
| `Rules` | What the end user may change in a visual: see [Rules](rules.md). |
| `Context.Editor` | What the editor shows and allows, described as data: see [Editor configuration](configuration.md). |
| `NewPageLayout` | What the pages the end user adds are: a grid (default), or [free](../../dashboard/layout.md#free-pages). |
| `IsFiltersPaneOpen`, `IsVisualizationsPaneOpen`, `IsDataPaneOpen` | Whether each pane is open (two-way). A folded pane keeps a strip with its title. |
| `Dashboard` | The page: a `DashboardView`, with its events, its selection and its [behaviors](../../dashboard/customizing.md). |
| `Pages` | The tabs of the pages (`PageTabs`): their commands, for buttons of your own. |
| `State` | The visual selected, as the panes change it (`DesignerContext`, read-only). |
| `FilterContext` | The filters around the visuals: inherited, as by every visual, or made by the editor. |

!!! note "The filters"
    The filters of the page are saved in the page (`ReportPage.Filters`), those of all the pages in the report
    (`ReportDefinition.Filters`): the editor puts them in its `FilterContext` when it opens a report, and saves what the end user
    changes. A visual's own filters are saved with it.

!!! tip "Pages from code"
    `DashboardView` changes the pages as the tabs do, one change each: `AddPage`, `DuplicatePage`, `RenamePage`, `MovePage`,
    `RemovePage` (the last page stays). `ReportPages` (EasyBI, without WPF) does the same on a `ReportDefinition`.

## Reading view

**Reading view**, at the top right, shows the report as its readers see it; **Edit** comes back. A reader goes from page to page, clicks in the charts,
and changes what the filters keep in the only pane there is. Nothing of it is saved: editing again brings back the filters of the report.

- A reader does not add, remove or drop a filter. **Reset** puts back those of the report, the values of its variables, and clears the selections.
- In the Filters pane of the editor, 🔒 **locks** a filter of a page or of all the pages: readers see it without changing it. 🚫 **hides** it: it applies
  without being shown. The filters of a visual are not shown to readers.
- ⛶, on a visual, **enlarges** it over the whole page, while editing too. ++escape++ or **Back to the page** comes back.

From code, `IsReading` (two-way, false by default) says the mode, `ToggleReadingCommand` changes it and `ResetFilters` resets. `IsReadOnly="True"` keeps
the editor in reading, without the button.

### Only let users read

```csharp
var context = EasyBIContext.Create()
    .AddModel(sales)
    .ForbidEditing(); // (1)!
```

1. For good, and before the controls get the context: `CanEditReports` has no setter.

The panes and buttons that edit do not exist in reading, so that there is nothing hidden to show again, and the page refuses every change of
the report, even when a tool such as Snoop calls it, shows a control again or changes `IsReading`, `IsReadOnly` or `Context`.

!!! warning "What protects a report, and its data"
    All of this runs on the user's computer, and who controls the process can get around it: give the editor another `Report`, for instance. Check who may change a report **where it is saved**. A
    locked or hidden filter protects no data either: it is written in the report. Filter what a user must not see **in the model or on the server**
    (see [Data sources](../semantic-model.md#data-sources)).

## Edit one visual

`VisualEditor` edits a single visual, outside of a page: the same panes around a preview of it. The ✎ of a visual of a dashboard
opens one in a dialog when the application does not handle `EditVisualRequested` itself.

=== "XAML"

    ```xml
    <bi:VisualEditor Context="{Binding Context}"
                     Visual="{Binding EditedVisual}" /> <!-- (1)! -->
    ```

    1. Two-way by default: every change of the end user comes back into `EditedVisual`. `null` starts a new visual.

=== "Code-behind"

    ```csharp
    editor.Context = context;
    editor.Visual = visual;              // (1)!
    // ...
    if (VisualValidator.Validate(editor.Visual!, context.VisualTypes) is { } problem)
        MessageBox.Show(problem);        // (2)!
    ```

    1. Loads the visual, with a history of its own.
    2. A visual can be incomplete while it is built: a pie without a category, a chart without a value...

It has the `Context`, `Rules`, `State` and `Is...PaneOpen` of the report editor; its filters pane shows the filters of the visual only.
The sample's **Editor of one visual** page shows one declared without any code, its visual bound to a `VisualView`.

## The panes on their own

The panes are controls of their own, which share the visual being changed: their `State`. Compose them as you need:

```xml
<DockPanel>
    <bi:DataPane DockPanel.Dock="Right" State="{Binding Designer}" />
    <bi:VisualizationsPane DockPanel.Dock="Right" State="{Binding Designer}" />
    <bi:VisualView Context="{Binding Context}" Definition="{Binding Designer.Visual}" /> <!-- (1)! -->
</DockPanel>
```

1. `Designer` is a `DesignerContext` of the application: `new DesignerContext(context)`, then `Load(visual)` to change one.

A pane of the application goes beside them in an `EditorPane`, which gives it a title and folds it like the others. See
[Customizing](customizing.md).

## Next

<div class="grid cards" markdown>

- **[Building a visual](building-a-visual.md)**

    What end users do: the gallery, the wells, the chips, the keyboard.

- **[Rules](rules.md)**

    Lock the type, the fields, or anything of the visual.

- **[Customizing](customizing.md)**

    Your own buttons, panes, properties, editors and icons.

</div>
