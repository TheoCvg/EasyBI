# Custom visual types

![The sample's own visual type: the top products ranked by revenue, each with a bar relative to the leader](../images/customization/ranking.png){ width="460" }

A visual type is a `VisualType` (an id) and its `VisualTypeDefinition`: its name, its section of the designer's gallery,
the fields each well takes, its tooltips, its settings and its rules. EasyBI's own types (`VisualType.Bar`,
`VisualType.Pie`...) are defined the same way, in the context's catalog (`EasyBIContext.VisualTypes`), so a type of the
application goes through the same paths: the gallery, the wells, the properties panel, the validation, the fields
dropped on a dashboard, cross-filtering and tooltips.

## Declaring a type

```csharp
public static class BusinessTypes
{
    public static readonly VisualType Treemap = new("barista.treemap");

    public static VisualTypeDefinition TreemapDefinition { get; } = new(Treemap, new("Treemap", ("fr", "Carte proportionnelle")))
    {
        Group = VisualTypeGroup.Composition,                          // section of the gallery; null: not offered
        Axis = new() { MinFields = 1, MaxFields = 2, Caption = "Groups" },
        Legend = VisualWell.Unused,
        Values = new() { MinFields = 1, MaxFields = 1, Caption = "Size" },
        HasTooltips = true,                                           // the tooltip well, and its measures queried
        Format = FormatTarget.Chart,                                  // the format settings of its values
        Options = [RendererOption.Toggle("labels", "Show labels", @default: true)],
        Rules = [new(new() { MaxTop = 50 }, "A treemap shows at most 50 rectangles.")],
    };
}

var context = EasyBIContext.Create()
    .AddModel(sales)
    .AddVisualType(BusinessTypes.TreemapDefinition)
    .UseRenderer(new LiveCharts2Renderer())                           // EasyBI's charts: see below
    .UseRenderer(new TreemapRenderer());
```

- **Plugging in a renderer replaces the default one**: plug in `LiveCharts2Renderer` (or another connector) as well, and
  first, to keep EasyBI's own charts.
- **The id has a prefix** (`barista.treemap`), so that it never takes the name of a type EasyBI adds later:
  `AddVisualType` refuses an id without one. The id is what the report saves (`"type": "barista.treemap"`): keep it
  stable.
- **Captions** are `LocalizedText`s: a string, or a default text and its translations, which follow the language of
  EasyBI. `LocalizedText.FromResources` reads them from a .resx (see [Localization](localization.md#texts-described-as-data)).
- **Wells**: `IsUsed` (a well the type does not use refuses fields), `MinFields`, `MaxFields` (null: no limit) and the
  name the designer gives the well (null: Axis, Legend or Values). The designer refuses a field beyond `MaxFields`, and
  the visual tells what is missing or too much. By default a type takes up to three axis fields, one legend and at least
  one measure.
- **`Rules`** say what a visual of the type must be (`VisualCondition`: the number of fields of each well or of all of
  them, the largest Top N, the types, a content) and the message shown otherwise. They are checked before the wells, so
  that their messages, more precise, come first. For a rule they cannot describe, `Validate` takes code:
  `Validate = v => v.Title is null ? "Name the treemap" : null`.
- **A definition is data**: `DataSerializer.Serialize(context.VisualTypes.Definitions)` sends the types to a remote
  client, in every language. A .NET client makes its catalog of them:
  `context.VisualTypes = VisualTypeCatalog.From(DataSerializer.DeserializeVisualTypes(json))`. Only `Validate` stays in the
  application that declares the type.
- **`Options`** are settings of the type, shown in the *Options* section of the properties panel whatever the renderer
  drawing it, and saved in the visual's `Extensions` under the type's id. The renderer reads them with
  `visual.GetTypeOption<bool>("labels", true)`.

## Drawing it

A renderer draws the type when its capabilities list it, like any type (see [Writing a connector](connectors.md#writing-a-connector)). It
receives a `VisualDescription`, where a type EasyBI does not know is described both as a chart (`X.Categories`: one per
axis value, `Series`: one per measure and legend value) and as the rows of its query (`Table.Data`). It reports clicks
with `host.Select(new CategorySelection(...))`, which cross-filters the other visuals, and shows tooltips with
`host.TooltipFor(category, series)`.

```csharp
public sealed class TreemapRenderer : IVisualRenderer
{
    public string Name => "Treemap";

    public RendererCapabilities Capabilities { get; } = new(new HashSet<VisualType> { BusinessTypes.Treemap })
    {
        // Optional: declared with the renderer, so that plugging it in is enough
        VisualTypes = [BusinessTypes.TreemapDefinition],
    };

    public FrameworkElement Render(VisualDescription visual, IVisualHost host) => new TreemapView(visual, host);
}
```

When the renderer lists the definition in `VisualTypes`, `UseRenderer` declares the type, unless the catalog already
has it: a library of visuals is plugged in with one call. The sample application's `RankingRenderer` is a complete
example: a ranking of a dimension's items by a measure, with a setting, its icon, cross-filtering and tooltips. Without a renderer for it, the type is greyed in the gallery,
and its visuals say that no renderer draws them.

## Its icon

The gallery shows the icon of a type from the resources: a `Geometry` drawn with the foreground in a 16×16 box, under
the key of the type. Without one, the type shows a default icon. The same key replaces the icon of one of EasyBI's
types.

```xml
<Application.Resources>
    <Geometry x:Key="{bi:VisualTypeIconKey barista.treemap}">M1.5,1.5 H9 V14.5 H1.5 Z M10,1.5 H14.5 V8 H10 Z M10,9 H14.5 V14.5 H10 Z</Geometry>
    <Geometry x:Key="{bi:VisualTypeIconKey Bar}">M2,14 V6 M6,14 V2 M10,14 V8 M14,14 V4</Geometry>
</Application.Resources>
```

In code, the key is `VisualTypeIcons.KeyOf(type)`.

## Changing EasyBI's types

The catalog of the context changes EasyBI's types too, before the designer shows:

```csharp
var types = context.VisualTypes;
types.Hide(VisualType.Waterfall);                                     // out of the gallery; its visuals still show
types.Replace(types.Get(VisualType.Bar) with { Caption = "Columns" });
```

??? example "Keep only a few types"
    Hide every other type of the gallery, after the renderers are plugged in (a renderer may bring types of its own):

    ```csharp
    VisualType[] kept = [VisualType.Bar, VisualType.Line, VisualType.Pie];
    foreach (var type in context.VisualTypes.Definitions
                 .Where(d => d.Group is not null && !kept.Contains(d.Type))
                 .Select(d => d.Type).ToList())   // Hide changes the catalog being read
        context.VisualTypes.Hide(type);
    ```

    For a single designer, a [rule](../guide/designer/rules.md) greys the other types instead.

A report written by another application can hold a type this one does not declare: it opens, and the visual says
that no renderer draws it.

## What a type cannot do yet

- Have other wells than Axis, Legend, Values, X and Size (`VisualTypeDefinition.X` and `Size` take one measure each; they are
  unused unless the type declares them).
- Show its own content without querying a model, like the text and image visuals.
- Get its data in another shape than the chart and the rows of its query: a renderer needing another shape builds it
  from `visual.Table`.
