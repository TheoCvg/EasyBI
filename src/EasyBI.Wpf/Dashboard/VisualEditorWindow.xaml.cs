using System.Windows;

namespace EasyBI.Wpf.Dashboard;

/// <summary>Built-in editor of a dashboard visual: the report designer in a dialog.</summary>
public partial class VisualEditorWindow : Window
{
    private readonly EasyBIContext _context;

    public VisualEditorWindow(EasyBIContext context, VisualDefinition? visual)
    {
        InitializeComponent();
        _context = context;
        Designer.Context = context;
        Designer.Visual = visual;
    }

    /// <summary>The visual confirmed with OK.</summary>
    public VisualDefinition? Visual { get; private set; }

    // The designer keeps the visual it was given until the user changes it: one that lost fields is confirmed as it is shown, without them
    internal VisualDefinition? Edited => Designer.State is { HasLostFields: true } state ? state.Visual : Designer.Visual;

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
