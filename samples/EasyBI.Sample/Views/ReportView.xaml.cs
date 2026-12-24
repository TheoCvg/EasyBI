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
    private readonly SampleScreen _screen;
    // What the user changed without saving it, while they look at other reports; each backend has its own
    private readonly Dictionary<(bool IsRemote, string Id), ReportDefinition> _unsaved = [];
    private string? _asked;
    // The report in the editor: not the one asked for while it comes
    private (bool IsRemote, string Id)? _shown;
    private ReportDefinition? _opened;
    private int _requests;

    public ReportView(SampleScreen screen)
    {
        _screen = screen;
        _session = screen.Session;
        DataContext = screen;
        InitializeComponent();
        _session.BackendChanging += (_, _) => Keep();
        screen.PropertyChanged += async (_, _) => await ReopenAsync();
        _session.LanguageChanged += OnLanguageChanged;
    }

    /// <summary>Shows a report of the backend, as the user left it.</summary>
    public async Task ShowAsync(string id)
    {
        Keep();
        _asked = id;
        // The page first: selecting a visual opens the pane that changes it. Two demos are about a pane
        Editor.IsFiltersPaneOpen = id == "filters";
        Editor.IsDataPaneOpen = id == "model";
        Editor.IsVisualizationsPaneOpen = false;
        await ReopenAsync();
    }

    private Task ReopenAsync()
    {
        if (_asked is not { } id) return Task.CompletedTask;
        if (!_unsaved.TryGetValue((_session.IsRemote, id), out var changed)) return LoadAsync(id);
        _requests++;
        Open(id, changed, isSaved: false);
        return Task.CompletedTask;
    }

    // The answer counts if nothing else was asked meanwhile
    private async Task LoadAsync(string id)
    {
        var request = ++_requests;
        SaveButton.IsEnabled = false;
        try
        {
            var report = await _session.Backend.GetReportAsync(id, EasyBILocalization.UICulture);
            if (request == _requests && report is not null) Open(id, report, isSaved: true);
        }
        catch (Exception e)
        {
            if (request == _requests) Warn("ReportUnreadable", e.Message);
        }
    }

    private void Open(string id, ReportDefinition report, bool isSaved)
    {
        Saved.Text = "";
        SaveButton.IsEnabled = true;
        _shown = (_session.IsRemote, id);
        // Another instance: the editor opens it again even when it is the one it has
        Editor.Report = report with { };
        // What opening it gives, to know later whether the user changed anything
        _opened = isSaved ? Editor.Report : null;
    }

    private bool IsChanged => Editor.Report is { } report && (_opened is null || ReportSerializer.Serialize(report) != ReportSerializer.Serialize(_opened));

    private void Keep()
    {
        if (_shown is not { } shown || Editor.Report is not { } report) return;
        if (IsChanged) _unsaved[shown] = report;
        else _unsaved.Remove(shown);
    }

    // The texts of a report are content: the backend has those of the demo in both languages, a changed report keeps its own
    private async void OnLanguageChanged(object? sender, EventArgs e)
    {
        if (_shown is { } shown && shown.Id == _asked && !IsChanged) await LoadAsync(shown.Id);
    }

    private async void OnSave(object sender, RoutedEventArgs e)
    {
        if (_shown is not { } shown || Editor.Report is not { } report) return;
        try
        {
            await _session.Backend.SaveReportAsync(shown.Id, report);
            if (_shown != shown) return;
            _opened = report;
            Saved.Text = App.Texts[shown.IsRemote ? "SavedOnServer" : "SavedInMemory"];
        }
        catch (Exception problem)
        {
            Warn("ReportNotSaved", problem.Message);
        }
    }

    private async void OnReset(object sender, RoutedEventArgs e)
    {
        if (_shown is not { } shown) return;
        try
        {
            await _session.Backend.ResetReportAsync(shown.Id);
            _unsaved.Remove(shown);
            if (_shown == shown && _asked == shown.Id) await LoadAsync(shown.Id);
        }
        catch (Exception problem)
        {
            Warn("ReportNotSaved", problem.Message);
        }
    }

    private void OnSaveFile(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Filter = App.Texts["ReportFileFilter"], FileName = App.Texts["DefaultFileName"] };
        if (Editor.Report is not { } report || dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            File.WriteAllText(dialog.FileName, ReportSerializer.Serialize(report));
        }
        catch (Exception problem)
        {
            Warn("ReportNotSaved", problem.Message);
        }
    }

    private void OnOpenFile(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = App.Texts["OpenFileFilter"] };
        if (_shown is not { } shown || dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            var report = ReportSerializer.Deserialize(File.ReadAllText(dialog.FileName));
            // Fields the models do not have...: it opens all the same, and its visuals say what is wrong
            if (_screen.Context.Validate(report) is { Count: > 0 } problems)
                Warn("ReportIncomplete", App.Texts["ReportIncompleteMessage"] + "\n\n• " + string.Join("\n• ", problems));
            Open(shown.Id, report, isSaved: false);
        }
        catch (Exception problem)
        {
            Warn("ReportUnreadable", problem.Message);
        }
    }

    // Another page may show by now: no message box over it
    private void Warn(string title, string message)
    {
        if (IsLoaded && Window.GetWindow(this) is { } window) MessageBox.Show(window, message, App.Texts[title], MessageBoxButton.OK, MessageBoxImage.Warning);
        else _session.Status = message;
    }
}
