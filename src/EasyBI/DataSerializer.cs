using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace EasyBI;

/// <summary>
/// Transport-neutral JSON of what travels between an application and a data source it reaches remotely: the
/// <see cref="VisualDataRequest"/> of a visual, its <see cref="VisualData"/>, a model's <see cref="ModelMetadata"/>, the
/// distinct values of a dimension, a visual ready to draw (<see cref="VisualDescription"/>) and what the user points at in
/// it (<see cref="InteractionContext"/>, <see cref="PickedCommand"/>), the visual types (<see cref="VisualTypeDefinition"/>), the comparisons over time
/// (<see cref="TimeCatalog"/>), the aggregations (<see cref="AggregationCatalog"/>) and the ways of showing a value (<see cref="ShowAsCatalog"/>). How the JSON travels (HTTP, gRPC, a queue...) is the application's business.
/// Values keep their type through the trip: dates, date periods, numbers, texts and booleans. In a description and in
/// what the user points at, which have no column to tell it, a date reads as its text, which filters the same.
/// </summary>
public static class DataSerializer
{
    /// <summary>
    /// The options of this format, to read and write it with <see cref="JsonSerializer"/> directly (a stream, an
    /// <c>HttpContent</c>...): <see cref="VisualDataRequest"/>, <see cref="VisualData"/>, <see cref="ModelMetadata"/>,
    /// <see cref="TimeCatalog"/>...
    /// </summary>
    public static JsonSerializerOptions Options { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        // An empty ratio can be NaN: it travels as "NaN" instead of failing
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        Converters = { new JsonStringEnumConverter(), new ResultSetConverter(), new TimeCatalogConverter(), new AggregationCatalogConverter(), new ShowAsCatalogConverter(), new ValueConverter() },
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { WriteTodayAsDate, OmitUnused, ReportSerializer.OmitEmpty } },
    };

    // The user's today is a day, not an instant: written with its offset, it could become yesterday in another time zone
    private static void WriteTodayAsDate(JsonTypeInfo type)
    {
        if (type.Type != typeof(VisualDataRequest)) return;
        foreach (var property in type.Properties.Where(p => p.Name == "today"))
            property.CustomConverter = new DayConverter();
    }

    // A description only has the parts of its type, and the settings that are on
    private static void OmitUnused(JsonTypeInfo type)
    {
        // A request only mentions the columns of the report when it uses some
        if (type.Type == typeof(VisualDataRequest) || type.Type == typeof(DistinctValuesRequest))
            foreach (var property in type.Properties.Where(p => p.Name == "columns"))
                property.ShouldSerialize = (_, value) => value is not (null or System.Collections.ICollection { Count: 0 });
        if (type.Type != typeof(VisualDescription) && type.Type != typeof(AxisDescription) && type.Type != typeof(TooltipDescription)) return;
        foreach (var property in type.Properties)
            property.ShouldSerialize = (_, value) => value is not (null or false or System.Collections.ICollection { Count: 0 });
    }

    public static string Serialize(VisualDataRequest request) => JsonSerializer.Serialize(request, Options);

    public static VisualDataRequest DeserializeRequest(string json) =>
        JsonSerializer.Deserialize<VisualDataRequest>(json, Options) ?? throw new JsonException("Empty request.");

    public static string Serialize(VisualData data) => JsonSerializer.Serialize(data, Options);

    public static VisualData DeserializeData(string json) =>
        JsonSerializer.Deserialize<VisualData>(json, Options) ?? throw new JsonException("Empty data.");

    /// <summary>
    /// A visual ready to draw. The numbers come with their .NET format, the dimensions with their texts; a theme color is
    /// named (<see cref="ThemeColors"/>), so that a client draws it with its own theme.
    /// </summary>
    public static string Serialize(VisualDescription description) => JsonSerializer.Serialize(description, Options);

    public static VisualDescription DeserializeDescription(string json) =>
        JsonSerializer.Deserialize<VisualDescription>(json, Options) is { } description
            ? description.Type is null ? throw new JsonException("A description has a \"type\".") : description
            : throw new JsonException("Empty description.");

    /// <summary>What the user points at in a visual, with everything that restricts its data.</summary>
    public static string Serialize(InteractionContext context) => JsonSerializer.Serialize(context, Options);

    public static InteractionContext DeserializeInteraction(string json) =>
        JsonSerializer.Deserialize<InteractionContext>(json, Options) ?? throw new JsonException("Empty interaction context.");

    /// <summary>A command the user picked, with what it is about.</summary>
    public static string Serialize(PickedCommand command) => JsonSerializer.Serialize(command, Options);

    public static PickedCommand DeserializeCommand(string json) =>
        JsonSerializer.Deserialize<PickedCommand>(json, Options) ?? throw new JsonException("Empty command.");

    public static string Serialize(ModelMetadata metadata) => JsonSerializer.Serialize(metadata, Options);

    public static ModelMetadata DeserializeMetadata(string json) =>
        JsonSerializer.Deserialize<ModelMetadata>(json, Options) ?? throw new JsonException("Empty metadata.");

    /// <summary>
    /// The visual types of an application (<see cref="VisualTypeCatalog.Definitions"/>), for a client that offers and
    /// checks them: what describes them travels, in every language, their <see cref="VisualTypeDefinition.Validate"/> does not.
    /// </summary>
    public static string Serialize(IReadOnlyList<VisualTypeDefinition> types) => JsonSerializer.Serialize(types, Options);

    /// <summary>
    /// Reads visual types written by <see cref="Serialize(IReadOnlyList{VisualTypeDefinition})"/>, or by a server in another
    /// language: <see cref="VisualTypeCatalog.From"/> makes a catalog of them. A missing text reads as the id it names.
    /// </summary>
    /// <exception cref="JsonException">A type has no id, an option no key, a choice no value, or a rule no condition or message.</exception>
    public static IReadOnlyList<VisualTypeDefinition> DeserializeVisualTypes(string json)
    {
        var types = JsonSerializer.Deserialize<IReadOnlyList<VisualTypeDefinition?>>(json, Options) ?? throw new JsonException("Empty visual types.");
        return [.. types.Select(Complete)];

        // The constructor of a record takes null for what the JSON does not have
        static VisualTypeDefinition Complete(VisualTypeDefinition? definition)
        {
            if (definition?.Type is not { } type) throw new JsonException("A visual type has a \"type\": its id.");
            if (definition.Rules.Any(r => r?.Requires is null || r.Message is null))
                throw new JsonException($"A rule of the visual type '{type}' has no \"requires\" or no \"message\".");
            return definition with { Caption = definition.Caption ?? type.Id, Options = [.. definition.Options.Select(o => CompleteOption(type, o))] };
        }

        static RendererOption CompleteOption(VisualType type, RendererOption? option)
        {
            if (option?.Key is not { } key || option.Choices.Any(c => c?.Value is null))
                throw new JsonException($"An option of the visual type '{type}' has no \"key\", or a choice without \"value\".");
            return option with { Label = option.Label ?? key, Choices = [.. option.Choices.Select(c => c with { Label = c.Label ?? c.Value })] };
        }
    }

    /// <summary>
    /// The comparisons over time an application offers, for a client: what describes them travels, in every language, their
    /// code does not.
    /// </summary>
    public static string Serialize(TimeCatalog catalog) => JsonSerializer.Serialize(catalog, Options);

    /// <summary>
    /// Reads a catalog written by <see cref="Serialize(TimeCatalog)"/>. Its entries are offered (<c>EasyBIContext.Time</c>)
    /// and computed by the server that sent them. A missing caption reads as the id.
    /// </summary>
    /// <exception cref="JsonException">An entry has no id, or the id of another one.</exception>
    public static TimeCatalog DeserializeTimeCatalog(string json) =>
        JsonSerializer.Deserialize<TimeCatalog>(json, Options) ?? throw new JsonException("Empty time catalog.");

    /// <summary>
    /// The aggregations an application offers, for a client: what describes them travels, in every language, their code does not.
    /// </summary>
    public static string Serialize(AggregationCatalog catalog) => JsonSerializer.Serialize(catalog, Options);

    /// <summary>
    /// Reads a catalog written by <see cref="Serialize(AggregationCatalog)"/>. Its entries are offered
    /// (<c>EasyBIContext.Aggregations</c>) and computed by the server that sent them. A missing caption reads as the id.
    /// </summary>
    /// <exception cref="JsonException">An entry has no id, or the id of another one.</exception>
    public static AggregationCatalog DeserializeAggregations(string json) =>
        JsonSerializer.Deserialize<AggregationCatalog>(json, Options) ?? throw new JsonException("Empty aggregations.");

    /// <summary>
    /// The ways of showing a value against a total an application offers, for a client: what describes them travels, in every language,
    /// their code does not.
    /// </summary>
    public static string Serialize(ShowAsCatalog catalog) => JsonSerializer.Serialize(catalog, Options);

    /// <summary>
    /// Reads a catalog written by <see cref="Serialize(ShowAsCatalog)"/>. Its entries are offered (<c>EasyBIContext.ShowAs</c>) and
    /// computed by the server that sent them. A missing caption reads as the id.
    /// </summary>
    /// <exception cref="JsonException">An entry has no id, or the id of another one.</exception>
    public static ShowAsCatalog DeserializeShowAs(string json) =>
        JsonSerializer.Deserialize<ShowAsCatalog>(json, Options) ?? throw new JsonException("Empty ways of showing values.");

    /// <summary>What a filter asks of a dimension (<see cref="ISemanticModel.GetDistinctValuesAsync"/>).</summary>
    public static string Serialize(DistinctValuesRequest request) => JsonSerializer.Serialize(request, Options);

    public static DistinctValuesRequest DeserializeValuesRequest(string json) =>
        JsonSerializer.Deserialize<DistinctValuesRequest>(json, Options) ?? throw new JsonException("Empty request.");

    /// <summary>Distinct values of a dimension, as <c>{"values":[...],"isTruncated":false}</c>.</summary>
    public static string Serialize(DistinctValues values) => JsonSerializer.Serialize(values, Options);

    /// <summary>Reads distinct values written by <see cref="Serialize(DistinctValues)"/>, of a dimension of type <paramref name="dataType"/>.</summary>
    public static DistinctValues DeserializeValues(string json, DataType dataType)
    {
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object || !document.RootElement.TryGetProperty("values", out var values)
            || values.ValueKind != JsonValueKind.Array)
            throw new JsonException("Distinct values are written as {\"values\":[...]}.");
        var truncated = document.RootElement.TryGetProperty("isTruncated", out var flag) && flag.ValueKind == JsonValueKind.True;
        return new DistinctValues([.. values.EnumerateArray().Select(v => ReadValue(v, dataType))], truncated);
    }

    /// <summary>
    /// Writes a value of a result: a date as yyyy-MM-dd (with its time in ISO 8601 when it has one), a
    /// <see cref="DatePeriod"/> as <c>{"grain":"Month","key":202403}</c>, an enum as its name.
    /// </summary>
    private static void WriteValue(Utf8JsonWriter writer, object? value, JsonSerializerOptions options)
    {
        switch (value)
        {
            case null: writer.WriteNullValue(); break;
            case string text: writer.WriteStringValue(text); break;
            case bool flag: writer.WriteBooleanValue(flag); break;
            case DateOnly or DateTime or DateTimeOffset: writer.WriteStringValue(InvariantValue.Format(value)); break;
            case DatePeriod period:
                writer.WriteStartObject();
                writer.WriteString("grain", period.Grain.ToString());
                writer.WriteNumber("key", period.Key);
                writer.WriteEndObject();
                break;
            case Enum: writer.WriteStringValue(value.ToString()); break;
            case int or short or byte or sbyte or ushort: writer.WriteNumberValue(Convert.ToInt32(value, CultureInfo.InvariantCulture)); break;
            case long or uint: writer.WriteNumberValue(Convert.ToInt64(value, CultureInfo.InvariantCulture)); break;
            case ulong number: writer.WriteNumberValue(number); break;
            case decimal number: writer.WriteNumberValue(number); break;
            case double or float:
                var real = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                if (double.IsNaN(real) || double.IsInfinity(real)) writer.WriteStringValue(real.ToString(CultureInfo.InvariantCulture));
                else writer.WriteNumberValue(real);
                break;
            // Anything else serialized as an object (a list of values, a result): as its own type
            default:
                if (value.GetType() == typeof(object)) writer.WriteStringValue(InvariantValue.Format(value));
                else JsonSerializer.Serialize(writer, value, value.GetType(), options);
                break;
        }
    }

    /// <summary>
    /// Reads a value written by <see cref="WriteValue"/>. The column's type tells a date from a text; without it (the
    /// members of a matrix, which come with their labels) a date stays its invariant text, which filters the same way.
    /// </summary>
    private static object? ReadValue(JsonElement element, DataType? dataType) => element.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Number => element.TryGetInt32(out var integer) ? (object)integer
            : element.TryGetInt64(out var large) ? (object)large
            : element.GetDouble(),
        JsonValueKind.String => ReadText(element.GetString()!, dataType),
        JsonValueKind.Object => new DatePeriod(
            (DateGrain)Enum.Parse(typeof(DateGrain), element.GetProperty("grain").GetString()!, ignoreCase: true),
            element.GetProperty("key").GetInt32()),
        _ => throw new JsonException($"Unexpected value: {element.GetRawText()}."),
    };

    private static object ReadText(string text, DataType? dataType) => dataType switch
    {
        DataType.Date when text.Length == 10 => DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture),
        DataType.Date => DateTime.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
        DataType.Number => double.Parse(text, CultureInfo.InvariantCulture), // NaN, Infinity
        _ => text,
    };

    /// <summary>A result as its columns and its rows of values: <c>{"columns":[...],"rows":[["North",1250.5],...]}</c>.</summary>
    private sealed class ResultSetConverter : JsonConverter<ResultSet>
    {
        public override ResultSet Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            using var document = JsonDocument.ParseValue(ref reader);
            var root = document.RootElement;
            var columns = root.TryGetProperty("columns", out var c)
                ? c.Deserialize<ResultColumn[]>(options) ?? []
                : [];
            var rows = new List<object?[]>();
            if (root.TryGetProperty("rows", out var r))
            {
                foreach (var row in r.EnumerateArray())
                {
                    var values = new object?[columns.Length];
                    var i = 0;
                    foreach (var value in row.EnumerateArray())
                    {
                        if (i == columns.Length) throw new JsonException("A row has more values than the result has columns.");
                        values[i] = ReadValue(value, columns[i].DataType);
                        i++;
                    }
                    rows.Add(values);
                }
            }
            return new ResultSet(columns, rows);
        }

        public override void Write(Utf8JsonWriter writer, ResultSet value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            writer.WritePropertyName("columns");
            JsonSerializer.Serialize(writer, value.Columns, options);
            writer.WriteStartArray("rows");
            foreach (var row in value.Rows)
            {
                writer.WriteStartArray();
                foreach (var cell in row) WriteValue(writer, cell, options);
                writer.WriteEndArray();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
    }

    /// <summary>
    /// The values typed <see cref="object"/> outside a result: the members of a matrix, distinct values. A web framework
    /// may also hand it a whole response typed object, written as its own type.
    /// </summary>
    private sealed class ValueConverter : JsonConverter<object>
    {
        public override object? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            using var document = JsonDocument.ParseValue(ref reader);
            return ReadValue(document.RootElement, null);
        }

        public override void Write(Utf8JsonWriter writer, object? value, JsonSerializerOptions options) => WriteValue(writer, value, options);
    }

    /// <summary>The lists of a catalog, which is not made of EasyBI's entries when it is read.</summary>
    private sealed class TimeCatalogConverter : JsonConverter<TimeCatalog>
    {
        public override TimeCatalog Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var entries = JsonSerializer.Deserialize<Entries>(ref reader, options) ?? throw new JsonException("Empty time catalog.");
            try
            {
                return TimeCatalog.From(
                    (entries.Periods ?? []).Select(p => p?.Id is { } id ? p with { Caption = p.Caption ?? id } : throw NoId()),
                    (entries.Outputs ?? []).Select(o => o?.Id is { } id ? o with { Caption = o.Caption ?? id } : throw NoId()),
                    (entries.Accumulations ?? []).Select(a => a?.Id is { } id ? a with { Caption = a.Caption ?? id } : throw NoId()));
            }
            catch (ArgumentException ex)
            {
                throw new JsonException(ex.Message, ex);
            }

            static JsonException NoId() => new("An entry of the time catalog has no \"id\".");
        }

        public override void Write(Utf8JsonWriter writer, TimeCatalog value, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, new Entries(value.Periods, value.Outputs, value.Accumulations), options);

        private sealed record Entries(IReadOnlyList<ComparisonPeriod>? Periods, IReadOnlyList<ComparisonOutput>? Outputs, IReadOnlyList<Accumulation>? Accumulations);
    }

    /// <summary>The list of a catalog, which is not made of EasyBI's entries when it is read.</summary>
    private sealed class AggregationCatalogConverter : JsonConverter<AggregationCatalog>
    {
        public override AggregationCatalog Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var definitions = JsonSerializer.Deserialize<IReadOnlyList<AggregationDefinition?>>(ref reader, options) ?? throw new JsonException("Empty aggregations.");
            try
            {
                return AggregationCatalog.From(definitions.Select(d => string.IsNullOrWhiteSpace(d?.Id)
                    ? throw new JsonException("An aggregation has no \"id\".")
                    : d! with { Caption = d.Caption ?? d.Id, DataTypes = d.DataTypes ?? [DataType.Number] }).ToArray());
            }
            catch (ArgumentException ex)
            {
                throw new JsonException(ex.Message, ex);
            }
        }

        public override void Write(Utf8JsonWriter writer, AggregationCatalog value, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, value.Definitions, options);
    }

    /// <summary>The list of a catalog of ways of showing values, which is not made of EasyBI's entries when it is read.</summary>
    private sealed class ShowAsCatalogConverter : JsonConverter<ShowAsCatalog>
    {
        public override ShowAsCatalog Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var definitions = JsonSerializer.Deserialize<IReadOnlyList<ShowAsDefinition?>>(ref reader, options) ?? throw new JsonException("Empty ways of showing values.");
            try
            {
                return ShowAsCatalog.From(definitions.Select(d => string.IsNullOrWhiteSpace(d?.Id)
                    ? throw new JsonException("A way of showing a value has no \"id\".")
                    : d! with { Caption = d.Caption ?? d.Id }).ToArray());
            }
            catch (ArgumentException ex)
            {
                throw new JsonException(ex.Message, ex);
            }
        }

        public override void Write(Utf8JsonWriter writer, ShowAsCatalog value, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, value.Definitions, options);
    }

    private sealed class DayConverter : JsonConverter<DateTime>
    {
        public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var text = reader.GetString() ?? throw new JsonException("A day is written as yyyy-MM-dd.");
            // Only the date counts: a full date and time from another writer keeps its own day
            return DateTime.ParseExact(text.Length > 10 ? text.Substring(0, 10) : text, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
    }
}
