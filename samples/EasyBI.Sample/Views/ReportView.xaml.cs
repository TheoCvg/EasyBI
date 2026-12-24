using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using EasyBI.Wpf;
using Microsoft.Win32;

namespace EasyBI.Sample.Views;

/// <summary>The reports of the demo in the report editor: opened from the backend, changed, saved to it or to a file.</summary>
public partial class ReportView : UserControl
{
    private readonly SampleSession _session;
    // What the user changed without saving it, while they look at other reports
    private readonly Dictionary<string, ReportDefinition> _unsaved = [];
    private string? _id;
    private ReportDefinition? _opened;

    public ReportView(SampleSession session)
    {
        _session = session;
        DataContext = session;
        InitializeComponent();
        session.PropertyChanged += OnSessionChanged;
        App.Texts.PropertyChanged += OnLanguageChanged;
    }

    /// <summary>Shows a report of the backend, as the user left it.</summary>
    public async Task ShowAsync(string id)
    {
        Keep();
        _id = id;
        // The page first: selecting a visual opens the pane that changes it. Two demos are about a pane
        Editor.IsFiltersPaneOpen = id == "filters";
        Editor.IsDataPaneOpen = id == "model";
        Editor.IsVisualizationsPaneOpen = false;
        if (_unsaved.TryGetValue(id, out var changed)) Open(changed, isSaved: false);
        else await RunAsync(LoadAsync);
    }

    private async Task LoadAsync()
    {
        if (_id is not { } id) return;
        var report = await _session.Backend.GetReportAsync(id, EasyBILocalization.UICulture);
        // Another one was asked for while the server answered
        if (id != _id || report is null) return;
        _unsaved.Remove(id);
        Open(report, isSaved: true);
    }

    private void Open(ReportDefinition report, bool isSaved)
    {
        Saved.Text = "";
        Editor.Report = report;
        // What opening it gives, to know later whether the user changed anything
        _opened = isSaved ? Editor.Report : null;
    }

    private bool IsChanged => Editor.Report is { } report && (_opened is null || ReportSerializer.Serialize(report) != ReportSerializer.Serialize(_opened));

    private void Keep()
    {
        if (_id is null || Editor.Report is not { } report) return;
        if (IsChanged) _unsaved[_id] = report;
        else _unsaved.Remove(_id);
    }

    // Another backend has its own reports
    private async void OnSessionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(SampleSession.Context)) return;
        _unsaved.Clear();
        await RunAsync(LoadAsync);
    }

    // The texts of a report are content: the backend has those of the demo in both languages, a changed report keeps its own
    private async void OnLanguageChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!IsChanged) await RunAsync(LoadAsync);
    }

    private async void OnSave(object sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        if (_id is not { } id || Editor.Report is not { } report) return;
        await _session.Backend.SaveReportAsync(id, report);
        if (id == _id) _opened = report;
        Saved.Text = App.Texts[_session.IsRemote ? "SavedOnServer" : "SavedInMemory"];
    });

    private async void OnReset(object sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        if (_id is not { } id) return;
        await _session.Backend.ResetReportAsync(id);
        await LoadAsync();
    });

    private void OnSaveFile(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Filter = App.Texts["ReportFileFilter"], FileName = App.Texts["DefaultFileName"] };
        if (Editor.Report is { } report && dialog.ShowDialog(Window.GetWindow(this)) == true)
            File.WriteAllText(dialog.FileName, ReportSerializer.Serialize(report));
    }

    private async void OnOpenFile(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = App.Texts["OpenFileFilter"] };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        await RunAsync(async () =>
        {
            var report = ReportSerializer.Deserialize(await File.ReadAllTextAsync(dialog.FileName));
            // Fields the models do not have...: it opens all the same, and its visuals say what is wrong
            if (_session.Context.Validate(report) is { Count: > 0 } problems)
                Warn("ReportIncomplete", App.Texts["ReportIncompleteMessage"] + "\n\n• " + string.Join("\n• ", problems));
            Open(report, isSaved: false);
        });
    }

    private async Task RunAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception e)
        {
            Warn("ReportUnreadable", e.Message);
        }
    }

    private void Warn(string title, string message) => MessageBox.Show(Window.GetWindow(this)!, message, App.Texts[title], MessageBoxButton.OK, MessageBoxImage.Warning);
}
