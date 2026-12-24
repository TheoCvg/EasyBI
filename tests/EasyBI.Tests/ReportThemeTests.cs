using System.Text.Json;

namespace EasyBI.Tests;

/// <summary>The look of a whole report (<see cref="ReportTheme"/>): what it gives to visuals, to an application, and its file.</summary>
public class ReportThemeTests
{
    private static readonly BiTheme Light = BiTheme.Default with { Foreground = "#1F2937", MutedForeground = "#6B7280", GridLine = "#E5E7EB", Background = "#FFFFFF" };

    private static VisualDefinition Bars(VisualFormat? format = null) => new() { Type = VisualType.Bar, Format = format };

    [Fact]
    public void A_visual_comes_before_its_type_which_comes_before_all_the_visuals()
    {
        var theme = new ReportTheme
        {
            Visuals = new() { Title = new() { FontSize = 20, Color = "accent", Alignment = TextAlign.Center }, Frame = new() { CornerRadius = 4 } },
            Types = new Dictionary<string, VisualFormat> { ["bar"] = new() { Title = new() { FontSize = 18, Color = "muted" } } },
        };

        var shown = theme.Apply(Bars(new() { Title = new() { FontSize = 12 } })).Format!;

        Assert.Equal(new TitleFormat { FontSize = 12, Color = "muted", Alignment = TextAlign.Center }, shown.Title);
        Assert.Equal(4, shown.Frame!.CornerRadius);
        Assert.Equal(20, theme.Apply(new() { Type = VisualType.Line }).Format!.Title!.FontSize);
    }

    [Fact]
    public void A_text_only_takes_the_look_of_its_type()
    {
        var theme = new ReportTheme { Visuals = new() { Frame = new() { BorderWidth = 2 } } };

        Assert.Null(theme.Apply(new() { Type = VisualType.Text }).Format);

        theme = theme with { Types = new Dictionary<string, VisualFormat> { ["Text"] = new() { Frame = new() { Background = "#FFF8E7" } } } };
        Assert.Equal(new FrameFormat { Background = "#FFF8E7" }, theme.Apply(new() { Type = VisualType.Text }).Format!.Frame);
    }

    [Fact]
    public void A_visual_can_turn_off_what_the_theme_turns_on()
    {
        var theme = new ReportTheme { Visuals = new() { DataLabels = new() { IsShown = true, Position = DataLabelPosition.Center }, YAxis = new() { IsHidden = true } } };

        var shown = theme.Apply(Bars(new() { DataLabels = new() { IsShown = false }, YAxis = new() { IsHidden = false } })).Format!;

        Assert.Equal((false, DataLabelPosition.Center, false), (shown.DataLabels!.IsShown, shown.DataLabels.Position, shown.YAxis!.IsHidden));
    }

    [Fact]
    public void A_color_chosen_in_the_visual_covers_the_one_of_the_theme()
    {
        var theme = new ReportTheme { Visuals = new() { Colors = [new("Region", "#111111") { Value = "North", Measure = "Amount" }, new("Region", "#222222") { Value = "South" }] } };

        var colors = theme.Apply(Bars(new() { Colors = [new("Region", "#333333") { Value = "North" }] })).Format!.Colors!;

        Assert.Equal(["#333333", "#222222"], colors.Select(c => c.Color));
    }

    [Fact]
    public void What_the_theme_leaves_out_is_the_application_s()
    {
        var shown = new ReportTheme { Colors = new() { Palette = ["#123456"] } }.Over(Light, isDark: false);

        Assert.Equal(["#123456"], shown.Palette);
        Assert.Equal((Light.Foreground, Light.GridLine, Light.Background, 1d), (shown.Foreground, shown.GridLine, shown.Background, shown.FontScale));
    }

    [Fact]
    public void Texts_read_on_the_background_of_the_theme()
    {
        var shown = new ReportTheme { Colors = new() { VisualBackground = "#101820" } }.Over(Light, isDark: false);

        Assert.Equal("#FFFFFF", shown.Foreground);
        Assert.NotEqual(Light.MutedForeground, shown.MutedForeground);
        Assert.NotEqual(Light.GridLine, shown.GridLine);
    }

    [Fact]
    public void A_dark_application_takes_the_dark_colors_and_the_palette_they_leave_out()
    {
        var theme = new ReportTheme
        {
            Colors = new() { Palette = ["#123456"], Success = "#00AA00", PageBackground = "#FFF8E7", Text = "#000000" },
            Dark = new() { PageBackground = "#101010" },
        };

        var shown = theme.Over(Light with { Foreground = "#EEEEEE" }, isDark: true);

        Assert.Equal(("#123456", "#00AA00", "#EEEEEE"), (shown.Palette[0], shown.Success, shown.Foreground));
        Assert.Equal(("#FFF8E7", "#101010"), (theme.PageBackground(false), theme.PageBackground(true)));
        Assert.Equal("#FFF8E7", (theme with { Dark = null }).PageBackground(true));
    }

    [Fact]
    public void A_color_that_cannot_be_read_is_left_out()
    {
        var theme = new ReportTheme { Colors = new() { Palette = ["blue", "#12345", "#ABCDEF"], Text = "#GGGGGG", PageBackground = "white" } };

        Assert.Equal(["#ABCDEF"], theme.Over(Light, false).Palette);
        Assert.Equal(Light.Foreground, theme.Over(Light, false).Foreground);
        Assert.Null(theme.PageBackground(false));
        Assert.Equal(Light.Palette, new ReportTheme { Colors = new() { Palette = ["red"] } }.Over(Light, false).Palette);
    }

    [Fact]
    public void Nulls_in_a_file_are_left_out()
    {
        var theme = ReportSerializer.DeserializeTheme("""{"schema":"easybi-theme/v1","id":null,"colors":{"visualBackground":"white"},"visuals":{"colors":[null]}}""");

        Assert.Equal("", theme.Id);
        Assert.False(theme.HasSurface(false));
        Assert.Single(theme.Apply(Bars(new() { Colors = [new("Region", "#333333")] })).Format!.Colors!);
    }

    [Fact]
    public void Texts_keep_their_proportion_to_the_size_of_the_font()
    {
        var shown = new ReportTheme { Font = new() { Family = "Georgia", Size = 18 } }.Over(Light, false);

        Assert.Equal(("Georgia", 60d), (shown.FontFamily, shown.Sized(40)));
    }

    [Fact]
    public void A_report_keeps_its_theme()
    {
        var report = new ReportDefinition { Theme = ReportThemeCatalog.Default.Find(ReportThemeIds.Ocean) };

        var read = ReportSerializer.Deserialize(ReportSerializer.Serialize(report));

        Assert.True(ReportTheme.AreSame(report.Theme, read.Theme));
        Assert.DoesNotContain("theme", ReportSerializer.Serialize(new ReportDefinition()));
    }

    [Fact]
    public void A_theme_is_a_file_of_its_own()
    {
        var theme = new ReportTheme
        {
            Id = "acme.brand", Name = "Acme", Font = new() { Family = "Georgia" },
            Types = new Dictionary<string, VisualFormat> { ["Kpi"] = new() { Frame = new() { BorderWidth = 0 } } },
        };

        var json = ReportSerializer.SerializeTheme(theme);

        Assert.StartsWith("""{"schema":"easybi-theme/v1","id":"acme.brand","name":"Acme",""", JsonSerializer.Serialize(JsonDocument.Parse(json)));
        Assert.True(ReportTheme.AreSame(theme, ReportSerializer.DeserializeTheme(json)));
        Assert.Throws<NotSupportedException>(() => ReportSerializer.DeserializeTheme(ReportSerializer.Serialize(new ReportDefinition())));
        Assert.ThrowsAny<JsonException>(() => ReportSerializer.DeserializeTheme("no json"));
    }

    [Fact]
    public void The_catalog_offers_the_themes_of_the_application()
    {
        var catalog = new ReportThemeCatalog().Add(new() { Id = "acme.brand" });

        Assert.Equal("acme.brand", catalog.Themes[catalog.Themes.Count - 1].Id);
        Assert.Throws<ArgumentException>(() => catalog.Add(new() { Id = "brand" }));
        Assert.Throws<InvalidOperationException>(() => catalog.Add(new() { Id = "acme.brand" }));
        Assert.Throws<InvalidOperationException>(() => catalog.Replace(new() { Id = "acme.other" }));
        Assert.Throws<ArgumentException>(() => ReportThemeCatalog.From([new()]));
        Assert.True(catalog.Remove(ReportThemeIds.Ocean));
        Assert.Null(catalog.Find(ReportThemeIds.Ocean));
    }

    [Fact]
    public void A_report_with_a_former_version_of_a_theme_can_be_updated()
    {
        var saved = new ReportTheme { Id = "acme.brand", Colors = new() { Palette = ["#111111"] } };
        var catalog = ReportThemeCatalog.From([saved]);
        // Read from a file: the same theme, in other instances
        Assert.Null(catalog.UpdateOf(ReportSerializer.DeserializeTheme(ReportSerializer.SerializeTheme(saved))));

        var current = saved with { Colors = new() { Palette = ["#222222"] } };
        catalog.Replace(current);

        Assert.Same(current, catalog.UpdateOf(saved));
        Assert.Null(catalog.UpdateOf(saved with { Id = "" }));
        Assert.Null(catalog.UpdateOf(null));
    }

    [Fact]
    public void The_colors_of_EasyBI_s_themes_can_all_be_read()
    {
        foreach (var colors in new ReportThemeCatalog().Themes.SelectMany(t => new[] { t.Colors!, t.Dark! }))
        {
            string?[] all = [.. colors.Palette!, colors.Text, colors.PageBackground, colors.VisualBackground, colors.Success, colors.Warning, colors.Error];
            Assert.All(all.OfType<string>(), c => Assert.True(ValueStyler.IsHex(c), c));
        }
    }
}
