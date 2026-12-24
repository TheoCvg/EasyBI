# Report themes

A report can carry its own look: the colors of its charts, its backgrounds, its font, and the default look of its visuals, as the
themes of Power BI. It is saved **in the report**, which looks the same wherever it is opened. Without one, a report takes the
application's look (see [Theming](theming.md)).

A theme changes the page and its visuals only: the panes, the buttons and the menus keep the application's look.

## Choose a theme

**Theme**, in the toolbar of the report editor, shows the themes offered and applies the one picked to the page at once. **OK** keeps it, as one
change that ++ctrl+z++ undoes; **Cancel** puts the former one back. The theme of a saved report is changed the same way, as often as needed.

- **Customize** changes the name, the colors, the font, the titles and the frames. The theme is then the report's own: the one of the
  application does not change.
- **Open a file…** and **Save as a file…** take a theme from a report to another.
- **Update** shows when the application has changed the theme since the report was saved: the report keeps its version until then.

From code:

```csharp
editor.Dashboard.SetReportTheme(context.ReportThemes.Find(ReportThemeIds.Ocean)); // null for the application's look
```

It is one change of the report, undone like the others, and refused while the report is only read. Outside of a dashboard,
`report with { Theme = theme }` does it.

## Offer your themes

`EasyBIContext.ReportThemes` is the catalog of the themes offered. It starts with EasyBI's: *Ocean*, *Forest*, *Sunset* and *Color-blind safe*.

```csharp
context.ReportThemes = new ReportThemeCatalog().Add(new ReportTheme
{
    Id = "acme.brand",   // (1)!
    Name = "Acme",
    Colors = new()
    {
        Palette = ["#0B5FA5", "#E07A1F", "#2A9D74"],
        PageBackground = "#F4F7FB",
        VisualBackground = "#FFFFFF",
    },
    Dark = new() { PageBackground = "#0E1621", VisualBackground = "#172230" },
    Font = new() { Family = "Georgia, Segoe UI", Size = 13 },
    Visuals = new()
    {
        Title = new() { Alignment = TextAlign.Center },
        Frame = new() { CornerRadius = 4 },
    },
    Types = new Dictionary<string, VisualFormat>
    {
        ["Kpi"] = new() { Frame = new() { BorderWidth = 0 } },
        ["Bar"] = new() { DataLabels = new() { IsShown = true } },
    },
});
```

1. A prefix of yours, so that a later theme of EasyBI never takes its place.

`Remove` takes one of EasyBI's out, `Replace` changes one, and `ReportThemeCatalog.From` starts from yours only. A theme kept in a file is read with
`ReportSerializer.DeserializeTheme(json)`.

## What a theme sets

Everything is optional: what a theme leaves out is the application's.

| Property | What it gives |
|---|---|
| `Colors` | The `Palette` of the charts, `Success`, `Warning` and `Error`, `Text`, `MutedText`, `GridLine`, `PageBackground`, `VisualBackground` |
| `Dark` | The same, when the application is dark. The palette and the status colors it leaves out are those of `Colors`. Without `Dark`, `Colors` applies there too |
| `Font` | `Family` (the first one installed of a list) and `Size`, 12 by default: titles, figures and axes follow in proportion |
| `Visuals` | The [look](../visuals/format.md) of every visual: title, frame, axes, data labels, colors of values |
| `Types` | The look of a type of visual (`Kpi`, `Bar`, one of yours...), from code or a file |

Colors are written `#RRGGBB`; one that cannot be read is left out. When a theme gives a background and no color of text, texts are black or
white, whichever reads best on it.

For each setting, the first that says something wins:

1. the visual ([Format tab](../visuals/format.md));
2. the type of visual, in the theme (`Types`);
3. all the visuals, in the theme (`Visuals`, `Colors`, `Font`);
4. the application.

The Format tab shows what the theme gives (a color as *From the theme*, a number in the tooltip of its setting), and **↺** goes back to it. Texts, images and variables on the page only take the look of their
`Types`, so that a frame for the charts does not surround a title.

!!! note "Font size of a text"
    A text of the page has a size of its own, which the theme leaves as it is; it takes its font.

## The file

A theme file has its own [JSON schema](../schemas/easybi-theme.json), which gives completion in an editor:

```json
{
  "$schema": "https://theocvg.github.io/EasyBI/dev/schemas/easybi-theme.json",
  "schema": "easybi-theme/v1",
  "id": "acme.brand",
  "name": "Acme",
  "colors": { "palette": [ "#0B5FA5", "#E07A1F", "#2A9D74" ], "pageBackground": "#F4F7FB" },
  "dark": { "pageBackground": "#0E1621" },
  "font": { "family": "Georgia", "size": 13 },
  "visuals": { "title": { "alignment": "Center" } },
  "types": { "Kpi": { "frame": { "borderWidth": 0 } } }
}
```

## Visuals outside of a report

`EasyBITheme.ReportTheme` gives a theme to every visual under an element. It is also the look of the reports without a theme shown there:

```xml
<Grid bi:EasyBITheme.ReportTheme="{Binding Brand}">
    <bi:VisualView Context="{Binding Context}" Definition="{Binding Sales}" />
</Grid>
```

Set it on a parent of a `DashboardView` or a `ReportEditor`, not on the `DashboardView`, which sets its own from the report.

A renderer of yours finds the result in `IVisualHost.Theme`: the colors, `FontFamily`, and `Sized(14)` for a text of 14 at the usual size. The rules are in
`ReportTheme` (`Apply`, `Over`), without WPF.
