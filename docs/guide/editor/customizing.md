# Customizing the editor

Every part of the editor can be changed without rewriting it: add your buttons or a pane of your own, hide a part, add your own settings,
restyle an editor of a setting, draw your own icons.

| To... | Use |
|---|---|
| [Add your own buttons](#add-your-own-buttons) | A slot |
| [Add a pane](#add-a-pane) | An `EditorPane` in the `Panes` slot |
| [Hide a part](#hide-a-part) | A slot in `Hide` mode |
| [Add settings](#add-settings) | `PropertiesBuilding` |
| [Add entries to the menu of a field](#add-entries-to-the-menu-of-a-field) | `FieldMenuBuilding` |
| [Restyle an editor of a setting](#restyle-an-editor-of-a-setting) | A `DataTemplate` with a `DesignerPropertyTemplates` key |
| [Change the icon of a type](#change-the-icon-of-a-type) | A `Geometry` with a `VisualTypeIconKey` |
| Choose the panes and the types, lock, add commands, without code | The [configuration](configuration.md) |
| [Fold the panes](#fold-the-panes) | `IsFiltersPaneOpen`, `IsVisualizationsPaneOpen`, `IsDataPaneOpen` |

## Add your own buttons

The editor is made of named **slots**: put your content before, after or instead of each one. Here, an *Export* button in the toolbar:

```xml
<bi:ReportEditor Context="{Binding Context}" Report="{Binding Report}">
    <bi:Slots.Items>
        <bi:Slot Name="{x:Static bi:ReportEditorSlots.Toolbar}" Mode="After"> <!-- (1)! -->
            <Button Content="Export" Click="OnExport" />
        </bi:Slot>
    </bi:Slots.Items>
</bi:ReportEditor>
```

1. After the toolbar's own buttons (new visual, undo, redo). `Before`, `Replace` and `Hide` are the other modes.

The slots of the editor, and of its panes:

```
ReportEditor   Toolbar ─ Commands, ReadingMode, Panes ─ FiltersPane, VisualizationsPane, DataPane; PageTabs ─ Zoom
VisualEditor   Toolbar, Preview, Panes ─ FiltersPane, VisualizationsPane, DataPane
FiltersPane         VisualFilters, PageFilters, ReportFilters
VisualizationsPane  VisualTypes, Wells ─ AxisWell, LegendWell, XWell, ValuesWell, SizeWell, TooltipWell; Field; Format
DataPane            Fields
```

`Slots.Items` is inherited: the slots of the panes are declared on the editor too, `<bi:Slot Name="{x:Static bi:VisualizationsPaneSlots.TooltipWell}" Mode="Hide" />`.

!!! info "Data context of a slot"
    The content of a slot takes the `DesignerContext` of the visual being changed as data context (`PageTabs` takes the
    `PageTabs`): `{Binding Visual.Title}` works in it. To bind to your window's view-model, go through the window:
    `{Binding DataContext.ExportCommand, RelativeSource={RelativeSource AncestorType=Window}}`.

See [Slots](../../customization/slots.md) for the modes, inheritance and templates.

## Add a pane

A pane of the application goes beside the others in an `EditorPane`, which gives it a title and folds it like them:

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

`IsOpen` (two-way) and `OpenWidth` set whether it is open and its width.

## Hide a part

```xml
<bi:Slot Name="{x:Static bi:ReportEditorSlots.FiltersPane}" Mode="Hide" />
<bi:Slot Name="{x:Static bi:ReportEditorSlots.PageTabs}" Mode="Hide" />
```

```csharp
Slots.Hide(editor, ReportEditorSlots.Toolbar);
```

Hiding a part does not forbid what it does: to forbid a change, add a [rule](rules.md).

## Add settings

The settings of the Visualizations pane are **sections** of **properties**, rebuilt each time the selection changes.
`DesignerContext.PropertiesBuilding` lets you add, remove or reorder them. Here, a *Notes* section for the measures:

```csharp
editor.State!.PropertiesBuilding += (_, e) =>
{
    if (e.Selection is ShelfItem { IsValue: true } chip)
        e.Sections.Insert(0, new DesignerPropertySection(
            "Notes", () => "Notes",
            [
                DesignerProperty.Text(
                    "Comment", () => "Comment",
                    get: () => comments.Get(chip.Field.Name),
                    set: text => comments.Set(chip.Field.Name, text)),
            ]) { Scope = DesignerPropertyScope.Field });   // (1)!
};
```

To save a value **with the visual** rather than in your own store, use `GetSetting` and `SetSetting`: the value goes in
`VisualDefinition.Extensions`, under a name of yours (here `notes`), as renderer options do. Setting it is a change of the
visual like the others: it can be undone, and a [rule](rules.md) can refuse it.

```csharp
var designer = e.Designer;
DesignerProperty.Text("Comment", () => "Comment",
    get: () => designer.GetSetting("notes", "comment", ""),
    set: text => designer.SetSetting("notes", "comment", text.Length == 0 ? null : text));   // null removes it
```

In the application, `visual.GetRendererOption<string>("notes", "comment")` (EasyBI) reads it back.


1. Under the wells, with the settings of the chip. A section of the default `Visual` scope shows in the Format tab.

| `e.Selection` | Selected |
|---|---|
| `ShelfItem` | A chip of the axis, legend, values or tooltip (`IsValue`: a measure in the values) |
| `FilterItem` | A chip of the filters |
| `null` | Nothing: the visual's settings |

Properties come in six kinds, each with its editor:

| Factory | Editor |
|---|---|
| `DesignerProperty.Toggle` | Check box |
| `DesignerProperty.Choice` | Drop-down list of `Option<T>` |
| `DesignerProperty.Number` | Number box (empty = `null`) |
| `DesignerProperty.Text` | Text box |
| `DesignerProperty.Info` | Read-only text |
| `DesignerProperty.Custom` | Any object, shown with its `DataTemplate` |

Labels are functions (`() => "Notes"`) so that they follow a change of language: return a localized string.
Each factory also takes `isAvailable` (to grey the property) and `description` (its tooltip).

EasyBI's sections have constant keys (`DesignerPropertySections`: `Field`, `Time`, `Formatting`, `ValueLabels`, `Filter`,
`Visual`, `Tooltips`, `Options`), to find or remove them:

```csharp
var tooltips = e.Sections.FirstOrDefault(s => s.Key == DesignerPropertySections.Tooltips);
if (tooltips is not null) e.Sections.Remove(tooltips);
```

`Field`, `Formatting`, `Filter`, `ValueLabels`, `Title`, `Visual`, `XAxis`, `YAxis`, `SecondaryAxis`, `Legend`, `DataLabels`, `Colors`, `Tooltips`, `Frame`, `Options` (the renderer's options).

A section with a `Reset` action shows a button giving its settings their default values back, while `IsChanged` says there is
something to restore. `DesignerProperty.Color` edits a color, and `DisabledReason` greys a setting and says why.

## Add entries to the menu of a field

The menu of a chip (`▾`, or a right click) is built each time it opens. `DesignerContext.FieldMenuBuilding` lets you add entries,
remove EasyBI's (their ids are in `FieldMenuIds`) or reorder them:

```csharp
editor.State!.FieldMenuBuilding += (_, e) =>
{
    e.Items.Remove(e.Items.First(i => i.Id == FieldMenuIds.Rename));                  // no renaming
    e.Items.Add(FieldMenuItem.Separator);
    e.Items.Add(new FieldMenuItem("explain", () => $"Explain {e.Item.Caption}",
        () => ShowExplanation(e.Item.Field)));                                         // (1)!
};
```

1. A `FieldMenuItem` has an id, a header (a function, to follow the language), what it does, whether it `isChecked` (the current choice) or
   `isEnabled`, and the `items` of its submenu.

`ShelfItem.Menu` gives the menu of a chip as it is now, for a menu of your own.

## Restyle an editor of a setting

Each kind of property is drawn by a `DataTemplate` whose data context is the `DesignerProperty`. Define one with the
same key in your resources to replace EasyBI's:

```xml
<DataTemplate x:Key="{x:Static bi:DesignerPropertyTemplates.ToggleTemplateKey}">
    <ToggleButton Content="{Binding Label}" IsChecked="{Binding IsOn}" Style="{StaticResource MySwitch}" />
</DataTemplate>
```

| Key | Binds to |
|---|---|
| `ToggleTemplateKey` | `Label`, `IsOn` |
| `ChoiceTemplateKey` | `Choices` (with `Label`), `SelectedChoice` |
| `NumberTemplateKey` | `NumberText` |
| `TextTemplateKey` | `TextValue` |
| `InfoTemplateKey` | `TextValue` |
| `CustomTemplateKey` | `Value` |

## Change the icon of a type

The icons of the gallery are geometries drawn with the foreground in a 16×16 box. Define one with the type's key, for
your own types or to replace one of EasyBI's:

```xml
<Application.Resources>
    <Geometry x:Key="{bi:VisualTypeIconKey sample.ranking}">
        M1.5,3 L3,3 M1.5,8 L3,8 M1.5,13 L3,13 M5,3 L14.5,3 M5,8 L11,8 M5,13 L8,13
    </Geometry>
    <Geometry x:Key="{bi:VisualTypeIconKey Bar}">M2,14 L2,6 L6,6 L6,14 Z M10,14 L10,2 L14,2 L14,14 Z</Geometry>
</Application.Resources>
```

A type without an icon shows the one under `VisualTypeIcons.DefaultKey`.

## Fold the panes

Each pane folds into a strip with its title, from the strip or from your code. The properties are two-way:

```xml
<bi:ReportEditor Context="{Binding Context}" Report="{Binding Report}"
                 IsDataPaneOpen="{Binding ShowFields}"
                 IsFiltersPaneOpen="False" />
```

Editing a visual, or selecting a chip, opens the Visualizations pane, so that its settings show.
