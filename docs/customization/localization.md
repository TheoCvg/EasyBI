# Localization

EasyBI's own texts (designer, filter bar, messages, granularity and aggregation names, blank and
boolean values) ship in **English** and **French**. The language can change at runtime: designer,
filter bar and visuals update immediately.

![The designer in French: Modèle, Axe, Légende, Valeurs, Propriétés, and the model's captions translated](../images/customization/designer-fr.png)

```csharp
EasyBILocalization.Culture = CultureInfo.GetCultureInfo("fr-FR"); // null = follow CurrentUICulture
```

The same culture formats numbers and dates. Your semantic model captions can follow the language too:
call `Localize` with your own resources, and every caption becomes a resource key (a missing key falls
back to the caption itself).

```csharp
var model = SemanticModel.For(db.Sales, "sales", "Sales")
    .Column(s => s.Region, "Region")
    .Column(s => s.Amount, "Revenue")
    .Localize(MyStrings.ResourceManager);
```

The columns found in the class are translated too, without declaring them: the key is the name of the property.

Your own XAML texts can follow it as well with `LocalizedStrings` and the `Localize` markup extension:

```csharp
public static LocalizedStrings Texts { get; } = new(MyStrings.ResourceManager);
```

```xml
<Button Content="{bi:Localize Save, Source={x:Static local:App.Texts}}" />
```

## Texts described as data

The names of visual types, of their wells, of renderer options and of [comparisons over
time](../visuals/time-comparisons.md) are `LocalizedText`s, which hold every language, so that they can be sent to a
client that is not written in .NET:

```csharp
LocalizedText same = "Treemap";                                          // the same in every language
var translated = new LocalizedText("Groups", ("fr", "Groupes"));
var fromResx = LocalizedText.FromResources(MyStrings.ResourceManager, "Groups", "fr", "de");   // your languages
```

In JSON, it is a string, or `{"default":"Groups","fr":"Groupes"}`.

Visual and report titles are user content: they are stored as typed and not translated.
