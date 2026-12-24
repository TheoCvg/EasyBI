using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace EasyBI.Tests;

/// <summary>
/// The JSON schemas of the contracts, from the types themselves: what their serializer writes, with their XML docs as
/// descriptions. The types with a converter of their own are described by hand: an unknown one fails.
/// </summary>
internal sealed class JsonSchemaGenerator
{
    // The dev version of the site always has the schemas, latest only from the first release after them; as the formats
    // only grow, a schema of dev also describes what the released versions write
    private const string Site = "https://theocvg.github.io/EasyBI/dev/schemas/";

    private readonly JsonSerializerOptions _options;
    private readonly bool _isData;
    private readonly SortedDictionary<string, JsonObject?> _definitions = new(StringComparer.Ordinal);
    private readonly NullabilityInfoContext _nullability = new();

    private static readonly Dictionary<string, XElement> Docs =
        XDocument.Load(Path.Combine(AppContext.BaseDirectory, "EasyBI.xml")).Descendants("member").ToDictionary(m => m.Attribute("name")!.Value);

    private JsonSchemaGenerator(JsonSerializerOptions options, bool isData) => (_options, _isData) = (options, isData);

    /// <summary>The report (<see cref="ReportSerializer"/>).</summary>
    public static JsonObject Report()
    {
        var generator = new JsonSchemaGenerator(ReportSerializer.Options, isData: false);
        generator.Reference(typeof(ReportDefinition));
        var report = generator._definitions[nameof(ReportDefinition)]!;
        generator._definitions.Remove(nameof(ReportDefinition));
        // The version is always written, and checked first
        report["properties"]!["schema"] = new JsonObject { ["const"] = ReportDefinition.CurrentSchema, ["description"] = "The version of the format." };
        report["properties"]!["$schema"] = new JsonObject { ["type"] = "string", ["description"] = "The address of this schema, for an editor: EasyBI ignores it." };
        report["required"] = new JsonArray("schema");
        return generator.Document("easybi-v2.json", "EasyBI report", report);
    }

    /// <summary>A theme in a file of its own (<see cref="ReportSerializer.SerializeTheme"/>).</summary>
    public static JsonObject Theme() => File(typeof(ReportTheme), ReportSerializer.ThemeSchema, "easybi-theme.json", "EasyBI report theme");

    /// <summary>The configuration of an editor in a file of its own (<see cref="ReportSerializer.SerializeEditor"/>).</summary>
    public static JsonObject Editor() => File(typeof(EditorConfiguration), ReportSerializer.EditorSchema, "easybi-editor.json", "EasyBI editor configuration");

    private static JsonObject File(Type type, string version, string file, string title)
    {
        var generator = new JsonSchemaGenerator(ReportSerializer.Options, isData: false);
        generator.Reference(type);
        var root = generator._definitions[type.Name]!;
        generator._definitions.Remove(type.Name);
        root["properties"]!["schema"] = new JsonObject { ["const"] = version, ["description"] = "The version of the format." };
        root["properties"]!["$schema"] = new JsonObject { ["type"] = "string", ["description"] = "The address of this schema, for an editor: EasyBI ignores it." };
        root["required"] = new JsonArray("schema");
        return generator.Document(file, title, root);
    }

    /// <summary>What a client and a server exchange (<see cref="DataSerializer"/>): one definition for each contract.</summary>
    public static JsonObject Data()
    {
        var generator = new JsonSchemaGenerator(DataSerializer.Options, isData: true);
        foreach (var type in new[]
                 {
                     typeof(VisualDataRequest), typeof(VisualData), typeof(ModelMetadata), typeof(DistinctValuesRequest), typeof(DistinctValues),
                     typeof(VisualDescription), typeof(DataSelection), typeof(InteractionContext), typeof(PickedCommand), typeof(VisualTypeDefinition), typeof(TimeCatalog), typeof(AggregationDefinition), typeof(ShowAsDefinition),
                 })
            generator.Reference(type);
        return generator.Document("easybi-data.json", "EasyBI data exchange", new JsonObject
        {
            ["description"] = "What an application and its server exchange: each contract is a definition, such as #/$defs/VisualDataRequest.",
        });
    }

    private JsonObject Document(string file, string title, JsonObject root)
    {
        var document = new JsonObject { ["$schema"] = "https://json-schema.org/draft/2020-12/schema", ["$id"] = Site + file, ["title"] = title };
        foreach (var (key, value) in root.ToArray())
        {
            root.Remove(key);
            document[key] = value;
        }
        document["$defs"] = new JsonObject(_definitions.Select(d => KeyValuePair.Create(d.Key, (JsonNode?)d.Value)));
        return document;
    }

    private JsonObject Schema(Type type, NullabilityInfo? nullability = null)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type == typeof(string)) return new() { ["type"] = "string" };
        if (type == typeof(bool)) return new() { ["type"] = "boolean" };
        if (type == typeof(int)) return new() { ["type"] = "integer" };
        if (type == typeof(double)) return _isData ? Reference("Number", Number) : new() { ["type"] = "number" };
        if (type == typeof(decimal)) return new() { ["type"] = "number" };
        if (type == typeof(DateTime)) return new() { ["type"] = "string", ["format"] = "date" };
        if (type == typeof(object)) return Reference("Value", Value);

        if (type.GetInterfaces().Append(type).FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IReadOnlyDictionary<,>)) is { } dictionary)
            return new() { ["type"] = "object", ["additionalProperties"] = Item(dictionary.GetGenericArguments()[1], nullability?.GenericTypeArguments.ElementAtOrDefault(1)) };
        if (type.GetInterfaces().Append(type).FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>)) is { } list)
            return new() { ["type"] = "array", ["items"] = Item(list.GetGenericArguments()[0], nullability?.ElementType ?? nullability?.GenericTypeArguments.FirstOrDefault()) };
        return Reference(type);
    }

    // What a list holds can be null; a property without a value is not written
    private JsonObject Item(Type type, NullabilityInfo? nullability)
    {
        var schema = Schema(type, nullability);
        var isNullable = type != typeof(object) && (Nullable.GetUnderlyingType(type) is not null || !type.IsValueType && nullability?.ReadState == NullabilityState.Nullable);
        return isNullable ? AnyOf(schema, new() { ["type"] = "null" }) : schema;
    }

    private JsonObject Reference(Type type) => Reference(type.Name, () => Describe(type));

    private JsonObject Reference(string name, Func<JsonObject> describe)
    {
        // Before describing it: a type can hold itself
        if (_definitions.TryAdd(name, null)) _definitions[name] = describe();
        return new() { ["$ref"] = "#/$defs/" + name };
    }

    private JsonObject Describe(Type type)
    {
        var schema = new JsonObject();
        if (Summary("T:" + type.FullName) is { } summary) schema["description"] = summary;
        foreach (var (key, value) in Definition(type).ToArray())
            schema[key] = value?.DeepClone();
        return schema;
    }

    private JsonObject Definition(Type type)
    {
        if (type.IsEnum) return Enumeration(Enum.GetNames(type));
        if (type == typeof(VisualType))
            return AnyOf(Enumeration(typeof(VisualType).GetProperties(BindingFlags.Public | BindingFlags.Static)
                .Where(p => p.PropertyType == typeof(VisualType)).Select(p => ((VisualType)p.GetValue(null)!).Id)), new() { ["type"] = "string", ["minLength"] = 1 });
        if (type == typeof(Aggregation))
            return AnyOf(Enumeration(Aggregation.BuiltIn.Select(a => a.Id)), new() { ["type"] = "string", ["minLength"] = 1 });
        if (type == typeof(LocalizedText))
            return AnyOf(new() { ["type"] = "string" }, Object(new() { ["default"] = new JsonObject { ["type"] = "string" } }, ["default"], new() { ["type"] = "string" }));
        if (type == typeof(ColorRef))
            return AnyOf(new() { ["type"] = "string" }, Object(new()
            {
                ["color"] = new JsonObject { ["type"] = "string" },
                ["toward"] = new JsonObject { ["type"] = "string" },
                ["ratio"] = new JsonObject { ["type"] = "number", ["minimum"] = 0, ["maximum"] = 1 },
            }, ["color", "toward", "ratio"]));
        if (type == typeof(MeasureTime))
            return Object(new()
            {
                ["accumulation"] = Property(type, nameof(MeasureTime.Accumulation)),
                ["period"] = Property(type, nameof(MeasureTime.Period)),
                ["count"] = Property(type, nameof(MeasureTime.Count)),
                ["unit"] = Property(type, nameof(MeasureTime.Unit)),
                ["show"] = Property(type, nameof(MeasureTime.Show)),
            }, []);
        if (type == typeof(ResultSet))
            return Object(new()
            {
                ["columns"] = new JsonObject { ["type"] = "array", ["items"] = Reference(typeof(ResultColumn)) },
                ["rows"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "array", ["items"] = Reference("Value", Value) } },
            }, ["columns", "rows"]);
        if (type == typeof(TimeCatalog))
            return Object(new()
            {
                ["periods"] = new JsonObject { ["type"] = "array", ["items"] = Reference(typeof(ComparisonPeriod)) },
                ["outputs"] = new JsonObject { ["type"] = "array", ["items"] = Reference(typeof(ComparisonOutput)) },
                ["accumulations"] = new JsonObject { ["type"] = "array", ["items"] = Reference(typeof(Accumulation)) },
            }, []);

        var info = _options.GetTypeInfo(type);
        if (info.Kind != JsonTypeInfoKind.Object) throw new NotSupportedException($"Describe the JSON of {type} here: it has a converter of its own.");
        if (info.PolymorphismOptions is { } polymorphism)
            return AnyOf([.. polymorphism.DerivedTypes.Select(d =>
            {
                var derived = (JsonObject)Describe(d.DerivedType).DeepClone();
                var properties = new JsonObject { [polymorphism.TypeDiscriminatorPropertyName] = new JsonObject { ["const"] = d.TypeDiscriminator!.ToString() } };
                foreach (var (key, value) in (JsonObject)derived["properties"]!) properties[key] = value!.DeepClone();
                derived["properties"] = properties;
                derived["required"] = new JsonArray([polymorphism.TypeDiscriminatorPropertyName, .. (derived["required"] as JsonArray ?? []).Select(r => r!.DeepClone())]);
                return derived;
            })]);

        // What a constructor takes without a default value has to be there, unless it can be null (it is then not written) or
        // is the caption of something that has an id, which a missing one reads as
        var constructors = type.GetConstructors();
        var constructor = constructors.FirstOrDefault(c => c.IsDefined(typeof(JsonConstructorAttribute)))
            ?? constructors.FirstOrDefault(c => c.GetParameters().Length == 0)
            ?? constructors.MaxBy(c => c.GetParameters().Length)!;
        var required = constructor.GetParameters()
            .Where(p => !p.HasDefaultValue && Nullable.GetUnderlyingType(p.ParameterType) is null && _nullability.Create(p).WriteState != NullabilityState.Nullable)
            .Select(p => JsonNamingPolicy.CamelCase.ConvertName(p.Name!))
            .Concat(info.Properties.Where(p => p.IsRequired).Select(p => p.Name))
            .Where(name => name is not ("caption" or "label") || info.Properties.First(p => p.Name == name).PropertyType != typeof(LocalizedText))
            .Distinct().ToArray();

        var members = new JsonObject();
        foreach (var property in info.Properties.Where(p => p.Get is not null))
        {
            var member = (PropertyInfo)property.AttributeProvider!;
            var schema = Property(type, member.Name);
            // Computed: written for who reads it, ignored when it is read
            if (!member.CanWrite) schema["readOnly"] = true;
            members[property.Name] = schema;
        }
        return Object(members, required);
    }

    private JsonObject Property(Type type, string name)
    {
        var property = type.GetProperty(name)!;
        var schema = property.IsDefined(typeof(JsonConverterAttribute)) && property.GetCustomAttribute<JsonConverterAttribute>()!.ConverterType is { } converter
            ? converter == typeof(ExtensionsJsonConverter)
                ? new JsonObject { ["type"] = "object", ["additionalProperties"] = AnyOf(new() { ["type"] = "object" }, new() { ["type"] = "string" }) }
                : throw new NotSupportedException($"Describe the JSON of {type}.{name} here: it has a converter of its own.")
            : Schema(property.PropertyType, _nullability.Create(property));
        if ((Summary($"P:{type.FullName}.{name}") ?? Parameter(type, name)) is { } summary) schema["description"] = summary;
        return schema;
    }

    private static JsonObject Object(JsonObject properties, IEnumerable<string> required, JsonObject? others = null)
    {
        var schema = new JsonObject { ["type"] = "object", ["properties"] = properties };
        if (required.Any()) schema["required"] = new JsonArray([.. required.Select(r => JsonValue.Create(r))]);
        if (others is not null) schema["additionalProperties"] = others;
        return schema;
    }

    private static JsonObject AnyOf(params JsonObject[] schemas) => new() { ["anyOf"] = new JsonArray([.. schemas]) };

    private static JsonObject Enumeration(IEnumerable<string> values) => new() { ["type"] = "string", ["enum"] = new JsonArray([.. values.Select(v => JsonValue.Create(v))]) };

    private static JsonObject Number() => new()
    {
        ["description"] = "A number, or a text for what JSON has no number for.",
        ["anyOf"] = new JsonArray(new JsonObject { ["type"] = "number" }, Enumeration(["NaN", "Infinity", "-Infinity"])),
    };

    private JsonObject Value() => new()
    {
        ["description"] = "A value of a dimension or a measure: a date is yyyy-MM-dd, with its time in ISO 8601 when it has one; a period is its grain and its key (2024, 20241, 202403).",
        ["anyOf"] = new JsonArray(
            new JsonObject { ["type"] = "null" }, new JsonObject { ["type"] = "string" }, new JsonObject { ["type"] = "number" }, new JsonObject { ["type"] = "boolean" },
            Object(new() { ["grain"] = Reference(typeof(DateGrain)), ["key"] = new JsonObject { ["type"] = "integer" } }, ["grain", "key"])),
    };

    private static string? Summary(string member) => Docs.TryGetValue(member.Replace('+', '.'), out var doc) ? Text(doc.Element("summary")) : null;

    // A positional property is documented as a parameter of its record
    private static string? Parameter(Type type, string name) =>
        Docs.TryGetValue("T:" + type.FullName, out var doc) ? Text(doc.Elements("param").FirstOrDefault(p => p.Attribute("name")?.Value == name)) : null;

    private static string? Text(XElement? doc)
    {
        if (doc is null) return null;
        var text = string.Concat(doc.DescendantNodes().Select(node => node switch
        {
            XText t => t.Value,
            XElement { IsEmpty: true } e when e.Attribute("cref")?.Value is { } cref => Name(cref),
            XElement { IsEmpty: true } e => e.Attribute("name")?.Value ?? e.Attribute("langword")?.Value ?? "",
            _ => "",
        }));
        return Regex.Replace(text, @"\s+", " ").Trim() is { Length: > 0 } summary ? summary : null;

        // A property is named as in the JSON
        static string Name(string cref)
        {
            var name = cref[(cref.IndexOf(':') + 1)..].Split('(')[0].Split('.')[^1].Split('`')[0];
            return cref.StartsWith("P:EasyBI", StringComparison.Ordinal) ? JsonNamingPolicy.CamelCase.ConvertName(name) : name;
        }
    }
}
