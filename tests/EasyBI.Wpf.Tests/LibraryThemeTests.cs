using System.Reflection;
using System.Windows;
using System.Windows.Media;
using MaterialDesignColors;
using MaterialDesignThemes.Wpf;
using Wpf.Ui.Appearance;
using Wpf.Ui.Markup;

namespace EasyBI.Wpf.Tests;

/// <summary>
/// A misspelled library key would silently fall back to EasyBI's light theme: every mapped key must exist in the
/// library's real dictionaries, in light and dark.
/// </summary>
public class LibraryThemeTests
{
    static LibraryThemeTests() => _ = Application.Current; // Application's static constructor registers pack://

    private static readonly PropertyInfo[] BrushKeys = typeof(EasyBITheme).GetProperties(BindingFlags.Public | BindingFlags.Static)
        .Where(p => p.Name.EndsWith("BrushKey"))
        .ToArray();

    // kept: the keys a library has no color for, declared as such
    private static void AssertMapsEveryBrush(IReadOnlyDictionary<ComponentResourceKey, object> map, ResourceDictionary library, string name,
        IReadOnlyCollection<ComponentResourceKey>? kept = null)
    {
        var unmapped = BrushKeys
            .Select(p => (p.Name, Key: (ComponentResourceKey)p.GetValue(null)!))
            .Where(k => !map.ContainsKey(k.Key) && kept?.Contains(k.Key) != true)
            .Select(k => k.Name)
            .ToArray();
        Assert.True(unmapped.Length == 0, $"{name} maps no value for: {string.Join(", ", unmapped)}");
        var missing = map.Values.Where(source => library[source] is not Brush).ToArray();
        Assert.True(missing.Length == 0, $"{name} has no brush named: {string.Join(", ", missing)}");
    }

    [Theory]
    [InlineData(BaseTheme.Light)]
    [InlineData(BaseTheme.Dark)]
    public void Material_design_defines_every_mapped_resource(BaseTheme baseTheme) => Sta.Run(() =>
    {
        var library = new ResourceDictionary();
        library.MergedDictionaries.Add(new BundledTheme { BaseTheme = baseTheme, PrimaryColor = PrimaryColor.DeepPurple, SecondaryColor = SecondaryColor.Lime });
        library.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/MaterialDesignThemes.Wpf;component/Themes/MaterialDesign3.Defaults.xaml") });

        AssertMapsEveryBrush(MaterialDesignTheme.Map, library, $"Material Design {baseTheme}", MaterialDesignTheme.KeptKeys);
    });

    [Fact]
    public void Material_design_theme_switches_are_followed() => Sta.Run(() =>
    {
        var library = new ResourceDictionary();
        library.MergedDictionaries.Add(new BundledTheme { BaseTheme = BaseTheme.Light, PrimaryColor = PrimaryColor.DeepPurple, SecondaryColor = SecondaryColor.Lime });
        var element = new System.Windows.Controls.Border();
        var mapping = new MaterialDesignTheme(library);
        element.Resources.MergedDictionaries.Add(mapping);
        element.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, EasyBITheme.BackgroundBrushKey);
        var light = ((SolidColorBrush)element.Background).Color;

        // What PaletteHelper.SetTheme does: new (frozen) brushes under the same keys
        var theme = library.GetTheme();
        theme.SetBaseTheme(BaseTheme.Dark);
        library.SetTheme(theme);

        Assert.True(mapping.FollowsThemeChanges);
        Assert.Equal(((SolidColorBrush)library["MaterialDesign.Brush.Background"]).Color, ((SolidColorBrush)element.Background).Color);
        Assert.NotEqual(light, ((SolidColorBrush)element.Background).Color);
    });

    [Fact]
    public void Wpf_ui_theme_switches_are_followed_without_referencing_wpf_ui() => Sta.Run(() =>
    {
        var library = new ResourceDictionary();
        library.MergedDictionaries.Add(new ThemesDictionary { Theme = ApplicationTheme.Light });
        var mapping = new WpfUiTheme(library);
        var element = new System.Windows.Controls.Border();
        element.Resources.MergedDictionaries.Add(mapping);
        element.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, EasyBITheme.BackgroundBrushKey);
        var light = ((SolidColorBrush)element.Background).Color;

        // What ApplicationThemeManager.Apply does: swap the theme dictionary, then raise Changed
        library.MergedDictionaries[0] = new ThemesDictionary { Theme = ApplicationTheme.Dark };
        var changed = (Delegate?)typeof(ApplicationThemeManager).GetField(nameof(ApplicationThemeManager.Changed), BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null);
        changed?.DynamicInvoke(ApplicationTheme.Dark, Colors.Blue);

        Assert.True(mapping.FollowsThemeChanges);
        Assert.Equal(((SolidColorBrush)library["ApplicationBackgroundBrush"]).Color, ((SolidColorBrush)element.Background).Color);
        Assert.NotEqual(light, ((SolidColorBrush)element.Background).Color);
    });

    private static class FakeLibrary
    {
        public delegate void ThemeChangedEvent(ApplicationTheme theme, Color accent);

        public static event ThemeChangedEvent? Changed;

        public static void Switch() => Changed?.Invoke(ApplicationTheme.Dark, Colors.Red);
    }

    private interface IThemeSource
    {
        event EventHandler? ThemeChanged;
    }

    private sealed class ExplicitSource : IThemeSource
    {
        private EventHandler? _changed;

        event EventHandler? IThemeSource.ThemeChanged { add => _changed += value; remove => _changed -= value; }

        public void Switch() => _changed?.Invoke(this, EventArgs.Empty);
    }

    private static class OtherVersion
    {
        public static event Func<int>? Changed;

        public static int? Raise() => Changed?.Invoke();
    }

    [Fact]
    public void An_event_implemented_explicitly_is_found_on_its_interface()
    {
        var source = new ExplicitSource();
        var calls = 0;

        Assert.True(LibraryEvent.TryAdd(source.GetType(), source, "ThemeChanged", () => calls++));
        source.Switch();

        Assert.Equal(1, calls);
    }

    [Fact]
    public void An_event_easybi_cannot_listen_to_is_refused_rather_than_thrown() =>
        Assert.False(LibraryEvent.TryAdd(typeof(OtherVersion), null, nameof(OtherVersion.Changed), () => { }));

    [Fact]
    public void A_library_event_of_any_delegate_type_calls_the_handler()
    {
        var calls = 0;

        Assert.True(LibraryEvent.TryAdd(typeof(FakeLibrary), null, nameof(FakeLibrary.Changed), () => calls++));
        Assert.False(LibraryEvent.TryAdd(typeof(FakeLibrary), null, "Missing", () => calls++));
        FakeLibrary.Switch();

        Assert.Equal(1, calls);
    }

    [Theory]
    [InlineData(ApplicationTheme.Light)]
    [InlineData(ApplicationTheme.Dark)]
    public void Wpf_ui_defines_every_mapped_resource(ApplicationTheme theme) => Sta.Run(() =>
    {
        var library = new ResourceDictionary();
        library.MergedDictionaries.Add(new ThemesDictionary { Theme = theme });
        library.MergedDictionaries.Add(new ControlsDictionary());

        AssertMapsEveryBrush(WpfUiTheme.Map, library, $"WPF UI {theme}", WpfUiTheme.KeptKeys);
    });
}
