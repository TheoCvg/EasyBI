using System.ComponentModel;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using EasyBI.Wpf;
using EasyBI.Wpf.Designer;
using EasyBI.Wpf.Editor;

namespace EasyBI.Sample.Views;

/// <summary>The report editor changed by the application: a button, a pane, a setting and an entry of a menu of its own, a part left out and a rule in code.</summary>
public partial class CustomEditorScreen : UserControl
{
    private const string Notebook = "sample.notes";

    private readonly SampleSession _session;
    private DesignerContext? _state;
    private ReportDefinition? _opened;
    private int _requests;

    public CustomEditorScreen(SampleScreen screen)
    {
        _session = screen.Session;
        DataContext = screen;
        InitializeComponent();
        Notes.Text = App.Texts["Custom_NotesText"];
        // What the editor changes a visual with is made again for each context
        DependencyPropertyDescriptor.FromProperty(ReportEditor.StateProperty, typeof(ReportEditor)).AddValueChanged(Editor, (_, _) => Follow());
        Follow();
        // A rule which a description could not say: the message tells the user why
        Editor.Rules.Add(change => change.After.Type == VisualType.Pie && change.After.Axis.Any(a => a.Field == "Customer") ? App.Texts["Custom_Rule"] : null);
        screen.PropertyChanged += (_, _) => Load();
        _session.LanguageChanged += (_, _) =>
        {
            // The texts of a report are content: they stay once the user changed it
            if (Editor.Report == _opened) Load();
        };
        Load();
    }

    private async void Load()
    {
        var request = ++_requests;
        try
        {
            var report = await _session.Backend.GetReportAsync("products", EasyBILocalization.UICulture);
            if (request != _requests || report is null) return;
            Editor.Report = report with { };
            _opened = Editor.Report;
        }
        catch (Exception e)
        {
            if (request == _requests) _session.Status = e.Message;
        }
    }

    private void Follow()
    {
        if (_state is not null)
        {
            _state.PropertiesBuilding -= OnPropertiesBuilding;
            _state.FieldMenuBuilding -= OnFieldMenuBuilding;
        }
        _state = Editor.State;
        if (_state is null) return;
        _state.PropertiesBuilding += OnPropertiesBuilding;
        _state.FieldMenuBuilding += OnFieldMenuBuilding;
    }

    // A setting of the application in the Format tab: saved with the visual (Extensions), undone like the others
    private static void OnPropertiesBuilding(object? sender, DesignerPropertiesEventArgs e)
    {
        if (e.Selection is not null) return;
        var designer = e.Designer;
        e.Sections.Insert(0, new DesignerPropertySection(Notebook, () => App.Texts["Custom_Section"],
        [
            DesignerProperty.Text("Owner", () => App.Texts["Custom_Owner"],
                get: () => designer.GetSetting(Notebook, "owner", "") ?? "",
                set: text => designer.SetSetting(Notebook, "owner", string.IsNullOrEmpty(text) ? null : text)),
        ]));
    }

    // An entry in the menu of a field
    private static void OnFieldMenuBuilding(object? sender, FieldMenuEventArgs e)
    {
        e.Items.Add(FieldMenuItem.Separator);
        e.Items.Add(new FieldMenuItem("sample.explain", () => App.Texts["Custom_Explain"],
            () => MessageBox.Show(JsonSerializer.Serialize(e.Item.Field, DataSerializer.Options), e.Item.Caption)));
    }

    private void OnShowJson(object sender, RoutedEventArgs e)
    {
        if (Editor.Report is { } report) TextWindow.Show(this, App.Texts["Custom_ShowJson"], ReportSerializer.Serialize(report));
    }
}
