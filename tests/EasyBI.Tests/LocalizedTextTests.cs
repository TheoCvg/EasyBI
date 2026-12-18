using System.Globalization;
using System.Resources;
using System.Text.Json;

namespace EasyBI.Tests;

[Collection(CultureCollection.Name)]
public class LocalizedTextTests
{
    private static readonly LocalizedText Bars = new("Bars", ("fr", "Barres"), ("pt-BR", "Barras"));

    [Theory]
    [InlineData("fr-CA", "Barres")] // the translation of its language
    [InlineData("pt-BR", "Barras")]
    [InlineData("pt-PT", "Bars")]
    [InlineData("", "Bars")]
    public void A_text_reads_in_a_culture_its_language_or_by_default(string culture, string expected) =>
        Assert.Equal(expected, Bars.In(CultureInfo.GetCultureInfo(culture)));

    [Fact]
    public void A_text_follows_the_language_of_easybi()
    {
        Assert.Equal("Bars", Bars.ToString());
        using (TestCulture.Use("fr-FR")) Assert.Equal("Barres", Bars.ToString());
    }

    [Fact]
    public void A_text_is_read_from_resources_in_each_language()
    {
        var resources = new ResourceManager("EasyBI.Resources.Strings", typeof(SemanticModel).Assembly);

        var total = LocalizedText.FromResources(resources, "VisualTypeBar", "fr");

        Assert.Equal(resources.GetString("VisualTypeBar", CultureInfo.InvariantCulture), total.Default);
        Assert.Equal(resources.GetString("VisualTypeBar", CultureInfo.GetCultureInfo("fr")), total.Translations["fr"]);
        Assert.Equal("Missing key", LocalizedText.FromResources(resources, "Missing key", "fr"));
    }

    [Fact]
    public void A_text_is_written_as_a_string_or_with_its_translations()
    {
        Assert.Equal("\"Size\"", JsonSerializer.Serialize<LocalizedText>("Size"));
        var json = JsonSerializer.Serialize(Bars);
        Assert.Equal("""{"default":"Bars","fr":"Barres","pt-BR":"Barras"}""", json);

        Assert.Equal(Bars, JsonSerializer.Deserialize<LocalizedText>(json));
        Assert.Equal("Size", JsonSerializer.Deserialize<LocalizedText>("\"Size\""));
    }

    [Theory]
    [InlineData("3")]
    [InlineData("""{"fr":"Barres"}""")]
    [InlineData("""{"default":3}""")]
    public void A_text_without_a_default_is_refused(string json) =>
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<LocalizedText>(json));
}
