# The report editor

The `ReportEditor` is where end users build a report, as in Power BI: a page of the report in the middle, and beside it the panes
that change it. They select a visual on the page and change it in place; what they change shows at once.

| | Pane | What the end user does there |
|---|---|---|
| **1** | Filters | Filters the selected visual, the page, or all the pages. A filter is a card that unfolds into its editor. |
| **2** | Visualizations | Picks the type of the visual, drops fields in its wells (**Build**), sets its look (**Format**). |
| **3** | Data | Finds a field and drags it onto a well, a filter or the page; a double-click adds it to the visual. |

Nothing selected, the first type picked or field added makes a new visual on the page. **+ New visual** adds an empty place
and selects it.

## Show it

The editor needs an `EasyBIContext` (your models and renderers). `Report` is two-way: bind it to keep what the end user builds.

=== "XAML"

    ```xml
    <bi:ReportEditor Context="{Binding Context}"
                     Report="{Binding Report}" /> <!-- (1)! -->
    ```

    1. Two-way by default: every change of the end user comes back into `Report`, its filters included.

=== "Code-behind"

    ```csharp
    editor.Context = context;
    editor.Report = report;              // (1)!
    // ...
    var edited = editor.Report;          // (2)!
    ```

    1. Opens the report, with a new history of changes. Its filters apply at once.
    2. The report as the end user sees it, after every change.

Every change is a step of one history, whatever the end user changed: a field in a well, a filter, the size of a visual.
Ctrl+Z and Ctrl+Y undo and redo it from the page and from the panes.

| Property | |
|---|---|
| `Context` | The models and renderers the editor offers. |
| `Report` | The report being edited (two-way). |
| `PageId` | The page shown (two-way). |
| `Rules` | What the end user may change in a visual: see [Rules](designer/rules.md). |
| `IsFiltersPaneOpen`, `IsVisualizationsPaneOpen`, `IsDataPaneOpen` | Whether each pane is open (two-way). A folded pane keeps a strip with its title. |
| `Dashboard` | The page: a `DashboardView`, with its events, its selection and its [behaviors](../dashboard/customizing.md). |
| `State` | The visual selected, as the panes change it (`DesignerContext`, read-only). |
| `FilterContext` | The filters around the visuals: inherited, as by every visual, or made by the editor. |

!!! note "The filters"
    The filters of the page are saved in the page (`ReportPage.Filters`), those of all the pages in the report
    (`ReportDefinition.Filters`): the editor puts them in its `FilterContext` when it opens a report, and saves what the end user
    changes. A visual's own filters are saved with it.

## The panes on their own

The panes are controls of their own, which share the visual being changed: their `State`. Compose them to edit a visual somewhere
else than on a page:

```xml
<DockPanel>
    <bi:DataPane DockPanel.Dock="Right" State="{Binding Designer}" />
    <bi:VisualizationsPane DockPanel.Dock="Right" State="{Binding Designer}" />
    <bi:FiltersPane DockPanel.Dock="Right" State="{Binding Designer}" /> <!-- (1)! -->
    <bi:VisualView Context="{Binding Context}" Definition="{Binding Designer.Visual}" />
</DockPanel>
```

1. `Designer` is a `DesignerContext` of the application: `new DesignerContext(context)`, then `Load(visual)` to change one.

A pane of the application goes beside them in an `EditorPane`, which gives it a title and folds it like the others:

```xml
<bi:ReportEditor Context="{Binding Context}" Report="{Binding Report}">
    <bi:Slots.Items>
        <bi:Slot Name="{x:Static bi:ReportEditorSlots.Panes}" Mode="After">
            <bi:EditorPane Header="Comments">
                <TextBox Text="{Binding Comments}" AcceptsReturn="True" />
            </bi:EditorPane>
        </bi:Slot>
    </bi:Slots.Items>
</bi:ReportEditor>
```

A section added to the properties with `DesignerContext.PropertiesBuilding` shows in the **Format** tab. One about the selected field
goes under the wells, with its own:

```csharp
designer.PropertiesBuilding += (_, e) =>
{
    if (e.Selection is ShelfItem chip)
        e.Sections.Add(new DesignerPropertySection("notes", () => "Notes", [/* ... */]) { Scope = DesignerPropertyScope.Field });
};
```

The slots of each pane are in `FiltersPaneSlots`, `VisualizationsPaneSlots` and `DataPaneSlots`; their content takes the
`DesignerContext` as data context. See [Slots](../customization/slots.md).
