using System.IO;
using System.Windows;
using EasyBI.Wpf.Dashboard;
using EasyBI.Wpf.Resources;
using Microsoft.Win32;

namespace EasyBI.Wpf.Editor;

/// <summary>The dialog of a <see cref="ReportThemeEditor"/>: the gallery of the themes, and the settings of the one picked.</summary>
public partial class ReportThemeWindow : Window
{
    // More than any theme needs: another file was picked
    private const long MaxFileBytes = 1024 * 1024;

    private readonly ReportThemeEditor _editor;

    public ReportThemeWindow(ReportThemeEditor editor, BiTheme? applicationTheme = null)
    {
        _editor = editor;
        ApplicationTheme = applicationTheme;
        InitializeComponent();
        DataContext = editor;
        // The colors named after the theme show as it says
        ShowTheme();
        editor.Changed += (_, _) => ShowTheme();
    }

    /// <summary>The application's own colors, for the previews.</summary>
    public BiTheme? ApplicationTheme { get; }

    /// <summary>Opens the dialog for the theme of the report of a dashboard, which shows each choice at once: one change on OK, none on Cancel.</summary>
    /// <returns>Whether the user confirmed.</returns>
    public static bool Edit(DashboardView dashboard, EasyBIContext context)
    {
        if (dashboard.IsFrozen) return false;
        var editor = new ReportThemeEditor(context.ReportThemes, dashboard.Capture().Theme, EasyBITheme.IsDark(dashboard));
        using var edit = dashboard.BeginEdit();
        editor.Changed += (_, _) => dashboard.SetReportTheme(editor.Theme);
        // Not the last choice of the editor's: the report may have been closed meanwhile
        if (new ReportThemeWindow(editor, context.Theme) { Owner = GetWindow(dashboard) }.ShowDialog() != true) return false;
        edit.Commit();
        return true;
    }

    private void ShowTheme() => EasyBITheme.SetReportTheme(this, _editor.Theme);

    private void OnOk(object sender, RoutedEventArgs e)
    {
        // The Enter key confirms without leaving the box that is typed in
        OkButton.Focus();
        DialogResult = true;
    }

    private void OnImport(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = Strings.ThemeFilter };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            _editor.Import(new FileInfo(dialog.FileName).Length > MaxFileBytes ? "" : File.ReadAllText(dialog.FileName));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Warn(ex.Message);
        }
    }

    private void OnExport(object sender, RoutedEventArgs e)
    {
        if (_editor.Export() is not { } json) return;
        var name = string.Join("_", (_editor.Name.Length > 0 ? _editor.Name : "theme").Split(Path.GetInvalidFileNameChars()));
        var dialog = new SaveFileDialog { Filter = Strings.ThemeFilter, DefaultExt = ".json", FileName = name + ".json" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            File.WriteAllText(dialog.FileName, json);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Warn(ex.Message);
        }
    }

    private void Warn(string message) => MessageBox.Show(this, message, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
}
