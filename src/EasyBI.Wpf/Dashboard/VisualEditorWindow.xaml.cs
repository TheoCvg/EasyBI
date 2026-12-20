using System.Windows;

namespace EasyBI.Wpf.Dashboard;

/// <summary>Built-in editor of a dashboard visual: a <see cref="Editor.VisualEditor"/> in a dialog.</summary>
public partial class VisualEditorWindow : Window
{
    private readonly EasyBIContext _context;

    public VisualEditorWindow(EasyBIContext context, VisualDefinition? visual)
    {
        InitializeComponent();
        _context = context;
        Editor.Context = context;
        Editor.Visual = visual;
    }

    /// <summary>The visual confirmed with OK.</summary>
    public VisualDefinition? Visual { get; private set; }

    // The editor keeps the visual it was given until the user changes it: one that lost fields is confirmed as it is shown, without them
    internal VisualDefinition? Edited => Editor.State is { HasLostFields: true } state ? state.Visual : Editor.Visual;

    private void OnOk(object sender, RoutedEventArgs e)
    {
        if (Edited is not { } visual) return;
        if (VisualValidator.Validate(visual, _context.VisualTypes) is { } problem)
        {
            Problem.Text = problem;
            return;
        }
        Visual = visual;
        DialogResult = true;
    }
}
