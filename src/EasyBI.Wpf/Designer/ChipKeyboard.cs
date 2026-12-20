using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace EasyBI.Wpf.Designer;

/// <summary>
/// The shortcuts of the chips of a control showing the wells: arrows go from one to another (Up and Down from one well to another),
/// Ctrl+Left/Right move the selected one within its well, Delete removes it, Escape selects the visual again. Controls taking typing (text
/// boxes, lists) keep their keys.
/// </summary>
internal static class ChipKeyboard
{
    /// <summary>Gives the shortcuts to a control, and the keyboard when it is clicked.</summary>
    public static void Attach(Control control, Func<DesignerContext?> designer)
    {
        control.PreviewKeyDown += (_, e) =>
        {
            if (designer() is { } state && !TakesTyping(e.OriginalSource as DependencyObject, control)) OnKeyDown(state, e);
        };
        control.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (!TakesTyping(e.OriginalSource as DependencyObject, control) && !control.IsKeyboardFocused) control.Focus();
        };
    }

    private static void OnKeyDown(DesignerContext designer, KeyEventArgs e)
    {
        var control = ModifierKeysState.Ctrl;
        switch (e.Key)
        {
            case Key.Left or Key.Right when control:
                designer.MoveSelected(forward: e.Key == Key.Right);
                break;
            case Key.Left or Key.Right:
                designer.SelectNext(forward: e.Key == Key.Right);
                break;
            case Key.Up or Key.Down:
                designer.SelectAcross(down: e.Key == Key.Down);
                break;
            case Key.Delete or Key.Back when designer.SelectedItem is not null:
                designer.RemoveSelected();
                break;
            case Key.Escape when designer.SelectedItem is not null:
                designer.SelectedItem = null;
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    // Text boxes, lists, date pickers... and their popups; the headers of tabs, but not what the tabs show
    private static bool TakesTyping(DependencyObject? element, Control root)
    {
        for (; element is not null && element != root; element = ParentOf(element))
            if (element is TextBoxBase or DatePicker or TabItem or (Selector and not TabControl)) return true;
        return false;
    }

    // A popup's content (the items of an open list) has its own visual root: its logical parent, the popup, leads
    // back to the control that opened it
    private static DependencyObject? ParentOf(DependencyObject element) =>
        (element is Visual ? VisualTreeHelper.GetParent(element) : null) ?? LogicalTreeHelper.GetParent(element);
}
