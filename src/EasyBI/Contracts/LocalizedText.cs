using System.Globalization;
using System.Resources;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EasyBI;

/// <summary>
/// A text shown to the end user, in one or several languages: a default one, and its translations by culture
/// (<c>fr</c>, <c>pt-BR</c>). It is plain data, so that a client in any platform shows it in its user's language; a
/// <see cref="string"/> converts to a text that is the same in every language.
/// </summary>
[JsonConverter(typeof(LocalizedTextJsonConverter))]
public sealed class LocalizedText : IEquatable<LocalizedText>
{
    private readonly Dictionary<string, string> _translations = new(StringComparer.OrdinalIgnoreCase);

    public LocalizedText(string @default, params (string Culture, string Text)[] translations)
    {
        Default = @default ?? throw new ArgumentNullException(nameof(@default));
        foreach (var (culture, text) in translations)
        {
            if (string.IsNullOrWhiteSpace(culture)) throw new ArgumentException("A translation needs its culture, such as 'fr'.", nameof(translations));
            _translations[culture] = text ?? throw new ArgumentNullException(nameof(translations), $"The translation in '{culture}' is null.");
        }
    }

    /// <summary>The text in the languages without a translation.</summary>
    public string Default { get; }

    /// <summary>The translations, by culture name.</summary>
    public IReadOnlyDictionary<string, string> Translations => _translations;

    /// <summary>
    /// The text under <paramref name="key"/> in the resources of an application (its .resx): the neutral one, and its
    /// translation in each of <paramref name="cultures"/>. A missing key reads as the key itself, and a culture .NET does not
    /// know (none but the invariant one in globalization-invariant mode, as in Alpine containers) has no translation.
    /// </summary>
    public static LocalizedText FromResources(ResourceManager resources, string key, params string[] cultures)
    {
        var text = resources.GetString(key, CultureInfo.InvariantCulture) ?? key;
        return new(text, [.. cultures
            .Select(c => (Culture: c, Text: Translation(c) ?? text))
            // The default text says the same, unless the translation of its language (fr for fr-CA) would come first
            .Where(t => t.Text != text || cultures.Any(c => t.Culture.StartsWith(c + "-", StringComparison.OrdinalIgnoreCase)))]);

        string? Translation(string culture)
        {
            try
            {
                return resources.GetString(key, CultureInfo.GetCultureInfo(culture));
            }
            catch (CultureNotFoundException)
            {
                return null;
            }
        }
    }

    /// <summary>The text in a culture: its translation, or the one of its language (<c>fr</c> for <c>fr-CA</c>), or the default text.</summary>
    public string In(CultureInfo culture)
    {
        for (var c = culture; c.Name.Length > 0; c = c.Parent)
            if (_translations.TryGetValue(c.Name, out var text)) return text;
        return Default;
    }

    /// <summary>The text in the language of EasyBI (<see cref="EasyBILocalization.UICulture"/>).</summary>
    public override string ToString() => In(EasyBILocalization.UICulture);

    /// <summary>The text made from this one in each of its languages.</summary>
    internal LocalizedText Map(Func<string, string> make) => Combine("", (text, _) => make(text));

    /// <summary>The text made from this one and another, in each language either is translated in.</summary>
    internal LocalizedText Combine(LocalizedText other, Func<string, string, string> make) =>
        new(make(Default, other.Default), [.. _translations.Keys.Union(other._translations.Keys, StringComparer.OrdinalIgnoreCase).Select(c => (c, make(Of(c), other.Of(c))))]);

    private string Of(string culture) => _translations.TryGetValue(culture, out var text) ? text : Default;

    public static implicit operator LocalizedText(string text) => new(text);

    public bool Equals(LocalizedText? other) =>
        other is not null && Default == other.Default && _translations.Count == other._translations.Count
        && _translations.All(t => other._translations.TryGetValue(t.Key, out var text) && text == t.Value);

    public override bool Equals(object? obj) => Equals(obj as LocalizedText);

    public override int GetHashCode() => Default.GetHashCode();
}

/// <summary>
/// Writes a <see cref="LocalizedText"/> as a string when it is the same in every language, otherwise as an object:
/// <c>{"default":"Bars","fr":"Barres"}</c>.
/// </summary>
public sealed class LocalizedTextJsonConverter : JsonConverter<LocalizedText>
{
    private const string DefaultKey = "default";

    public override LocalizedText Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        var json = document.RootElement;
        if (json.ValueKind == JsonValueKind.String) return new(json.GetString()!);
        if (json.ValueKind != JsonValueKind.Object || json.EnumerateObject().Any(t => t.Value.ValueKind != JsonValueKind.String)
            || !json.TryGetProperty(DefaultKey, out var text))
            throw new JsonException("A text is written as a string, or as {\"default\":\"...\",\"fr\":\"...\"}.");
        return new(text.GetString()!, [.. json.EnumerateObject().Where(t => t.Name != DefaultKey).Select(t => (t.Name, t.Value.GetString()!))]);
    }

    public override void Write(Utf8JsonWriter writer, LocalizedText value, JsonSerializerOptions options)
    {
        if (value.Translations.Count == 0)
        {
            writer.WriteStringValue(value.Default);
            return;
        }
        writer.WriteStartObject();
        writer.WriteString(DefaultKey, value.Default);
        foreach (var translation in value.Translations) writer.WriteString(translation.Key, translation.Value);
        writer.WriteEndObject();
    }
}
