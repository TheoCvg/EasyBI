using System.Windows;
using System.Windows.Input;
using EasyBI.Wpf.Designer;

namespace EasyBI.Wpf.Editor;

/// <summary>The tabs of a <see cref="VisualizationsPane"/>.</summary>
public enum VisualizationsTab
{
    /// <summary>The wells with the fields of the visual, and the settings of the selected one.</summary>
    Build,

    /// <summary>The look of the visual: its title, its legend, its tooltips, the options of its renderer.</summary>
    Format,
}

/// <summary>
/// The pane that makes a visual: its type, then its fields in wells (<see cref="VisualizationsTab.Build"/>) and its look
/// (<see cref="VisualizationsTab.Format"/>). Fields are dropped on the wells, where their chips move.
/// </summary>
/// <remarks>Its <see cref="VisualizationsPaneSlots"/> take the <see cref="DesignerPane.State"/> as data context.</remarks>
public class VisualizationsPane : DesignerPane
{
    /// <summary>The tab shown (two-way). Selecting a field shows the one with its settings.</summary>
    public static readonly DependencyProperty SelectedTabProperty = DependencyProperty.Register(
        nameof(SelectedTab), typeof(VisualizationsTab), typeof(VisualizationsPane),
        new FrameworkPropertyMetadata(VisualizationsTab.Build, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    static VisualizationsPane() =>
        DefaultStyleKeyProperty.OverrideMetadata(typeof(VisualizationsPane), new FrameworkPropertyMetadata(typeof(VisualizationsPane)));

    public VisualizationsPane()
    {
        // The history of the visual, when it has one: otherwise the commands go on to the page's (a text box being edited keeps its own)
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Undo, (_, _) => State?.Undo(), (_, e) => e.CanExecute = State?.CanUndo == true));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Redo, (_, _) => State?.Redo(), (_, e) => e.CanExecute = State?.CanRedo == true));
        InputBindings.Add(new KeyBinding(ApplicationCommands.Redo, Key.Z, ModifierKeys.Control | ModifierKeys.Shift));
        ChipKeyboard.Attach(this, () => State);
    }

    public VisualizationsTab SelectedTab
    {
        get => (VisualizationsTab)GetValue(SelectedTabProperty);
        set => SetValue(SelectedTabProperty, value);
    }

    protected override void OnStatePropertyChanged(DesignerContext state, string? property)
    {
        if (property == nameof(DesignerContext.SelectedItem) && state.SelectedItem is ShelfItem) SetCurrentValue(SelectedTabProperty, VisualizationsTab.Build);
    }
}

/// <summary>Names of the <see cref="Slot"/>s of a <see cref="VisualizationsPane"/>. Their content takes the <see cref="DesignerContext"/> as data context.</summary>
public static class VisualizationsPaneSlots
{
    /// <summary>The visual types (bar, line, table...).</summary>
    public const string VisualTypes = "VisualizationsPane.VisualTypes";

    /// <summary>All the wells (vertical), in the Build tab.</summary>
    public const string Wells = "VisualizationsPane.Wells";

    /// <summary>The Axis well.</summary>
    public const string AxisWell = "VisualizationsPane.AxisWell";

    /// <summary>The Legend well.</summary>
    public const string LegendWell = "VisualizationsPane.LegendWell";

    /// <summary>The X well (the measure placing the points of a scatter chart).</summary>
    public const string XWell = "VisualizationsPane.XWell";

    /// <summary>The Values well.</summary>
    public const string ValuesWell = "VisualizationsPane.ValuesWell";

    /// <summary>The Size well (the measure giving the size of the points).</summary>
    public const string SizeWell = "VisualizationsPane.SizeWell";

    /// <summary>The Tooltip well (measures shown in a chart's tooltips).</summary>
    public const string TooltipWell = "VisualizationsPane.TooltipWell";

    /// <summary>The settings of the selected field, under the wells (vertical).</summary>
    public const string Field = "VisualizationsPane.Field";

    /// <summary>The Format tab (vertical): the settings of the visual and the options of its renderer.</summary>
    public const string Format = "VisualizationsPane.Format";
}
