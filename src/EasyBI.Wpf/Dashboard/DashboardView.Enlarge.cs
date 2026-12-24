using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace EasyBI.Wpf.Dashboard;

// One visual over the whole page, to look at it closely
public partial class DashboardView
{
    private static readonly DependencyPropertyKey EnlargedItemPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(EnlargedItem), typeof(DashboardItem), typeof(DashboardView), new PropertyMetadata(null));

    public static readonly DependencyProperty EnlargedItemProperty = EnlargedItemPropertyKey.DependencyProperty;

    private static readonly DependencyPropertyKey EnlargedVisualPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(EnlargedVisual), typeof(FrameworkElement), typeof(DashboardView), new PropertyMetadata(null));

    public static readonly DependencyProperty EnlargedVisualProperty = EnlargedVisualPropertyKey.DependencyProperty;

    internal event EventHandler? EnlargedItemChanged;

    /// <summary>The item whose visual shows over the whole page (<see cref="Enlarge"/>); null for none.</summary>
    public DashboardItem? EnlargedItem => (DashboardItem?)GetValue(EnlargedItemProperty);

    /// <summary>What the template shows over the page while an item is enlarged: another view of its visual, which follows it. Null for nothing.</summary>
    public FrameworkElement? EnlargedVisual => (FrameworkElement?)GetValue(EnlargedVisualProperty);

    /// <summary>
    /// Shows the visual of an item over the whole page, until <see cref="Shrink"/>, the Escape key, or another page or report. The page stays as it is
    /// underneath, and the report too.
    /// </summary>
    /// <returns>False when the item is not one of the page, or shows no chart, table or figure.</returns>
    public bool Enlarge(DashboardItem item)
    {
        if (item.Parent != Panel || item.Kind != DashboardItemKind.Visual) return false;
        if (EnlargedItem == item) return true;
        // The panes of an editor change what the user looks at
        if (!IsReadOnly) Select(item);
        var visual = new VisualView { ShowFrame = false };
        visual.SetBinding(VisualView.ContextProperty, new Binding(nameof(DashboardItem.Context)) { Source = item });
        visual.SetBinding(VisualView.DefinitionProperty, new Binding(nameof(DashboardItem.Visual)) { Source = item });
        // Where the user is in a hierarchy, there and back
        if (VisualViewIn(item) is { } view)
            visual.SetBinding(VisualView.DrillPathProperty, new Binding(nameof(VisualView.DrillPath)) { Source = view, Mode = BindingMode.TwoWay });
        SetValue(EnlargedVisualPropertyKey, visual);
        SetValue(EnlargedItemPropertyKey, item);
        CommandManager.InvalidateRequerySuggested();
        // Escape comes back from there
        Dispatcher.InvokeAsync(() => { if (EnlargedItem is not null && !IsKeyboardFocusWithin) Focus(); }, DispatcherPriority.Loaded);
        return true;
    }

    /// <summary>Shows the page again, after <see cref="Enlarge"/>.</summary>
    public void Shrink()
    {
        if (EnlargedItem is null) return;
        SetValue(EnlargedItemPropertyKey, null);
        SetValue(EnlargedVisualPropertyKey, null);
        // Its room may have changed meanwhile
        QueueViewportUpdate();
        CommandManager.InvalidateRequerySuggested();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Handled || e.Key != Key.Escape || EnlargedItem is null) return;
        Shrink();
        e.Handled = true;
    }

    private void BindEnlarging()
    {
        CommandBindings.Add(new CommandBinding(DashboardCommands.Enlarge,
            (_, e) => { if (Target(e) is { } item) Enlarge(item); },
            (_, e) => e.CanExecute = Target(e) is { Kind: DashboardItemKind.Visual }));
        CommandBindings.Add(new CommandBinding(DashboardCommands.Shrink, (_, _) => Shrink(), (_, e) => e.CanExecute = EnlargedItem is not null));
    }

    private static VisualView? VisualViewIn(DependencyObject element)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
        {
            var child = VisualTreeHelper.GetChild(element, i);
            if ((child as VisualView ?? VisualViewIn(child)) is { } found) return found;
        }
        return null;
    }
}
