using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace EasyBI.Wpf.Designer;

/// <summary>
/// Shows the menu of a chip (<see cref="ShelfItem.Menu"/>, built as it opens) as its context menu: on a right click, or from a button of the
/// chip marked <c>Opens</c>. The box of its name (<c>IsNameBox</c>) takes the keyboard while it is renamed, and gives the chip the name
/// typed when the keyboard leaves it.
/// </summary>
internal static class ChipMenu
{
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(ChipMenu), new PropertyMetadata(false, OnIsEnabledChanged));

    public static readonly DependencyProperty OpensProperty = DependencyProperty.RegisterAttached(
        "Opens", typeof(bool), typeof(ChipMenu), new PropertyMetadata(false, OnOpensChanged));

    public static readonly DependencyProperty IsNameBoxProperty = DependencyProperty.RegisterAttached(
        "IsNameBox", typeof(bool), typeof(ChipMenu), new PropertyMetadata(false, OnIsNameBoxChanged));

    public static bool GetIsEnabled(DependencyObject element) => (bool)element.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(DependencyObject element, bool value) => element.SetValue(IsEnabledProperty, value);

    public static bool GetOpens(DependencyObject element) => (bool)element.GetValue(OpensProperty);

    public static void SetOpens(DependencyObject element, bool value) => element.SetValue(OpensProperty, value);

    public static bool GetIsNameBox(DependencyObject element) => (bool)element.GetValue(IsNameBoxProperty);

    public static void SetIsNameBox(DependencyObject element, bool value) => element.SetValue(IsNameBoxProperty, value);

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement chip || e.NewValue is not true) return;
        // No style of its own: the application's control library draws it
        chip.ContextMenu = new ContextMenu();
        chip.ContextMenuOpening += (_, args) => args.Handled = !Fill(chip);
    }

    private static void OnOpensChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ButtonBase button || e.NewValue is not true) return;
        button.Click += (_, args) =>
        {
            if (ChipOf(button) is not { ContextMenu: { } menu } chip || !Fill(chip)) return;
            menu.PlacementTarget = button;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
            args.Handled = true;
        };
    }

    // The menu as the field is now; false when it has none
    internal static bool Fill(FrameworkElement chip)
    {
        if (chip is not { DataContext: ShelfItem item, ContextMenu: { } menu } || item.Menu is not { Count: > 0 } entries) return false;
        menu.Items.Clear();
        foreach (var entry in entries) menu.Items.Add(ToElement(entry));
        return true;
    }

    private static Control ToElement(FieldMenuItem entry)
    {
        if (entry.IsSeparator) return new Separator();
        // An underscore is shown, not taken for an access key
        var item = new MenuItem { Header = entry.Header.Replace("_", "__"), IsChecked = entry.IsChecked, Tag = entry.Id };
        if (entry.Command is { } command) item.Command = command;
        else item.IsEnabled = entry.IsEnabled && entry.Items.Count > 0;
        foreach (var child in entry.Items) item.Items.Add(ToElement(child));
        return item;
    }

    private static FrameworkElement? ChipOf(DependencyObject element)
    {
        for (var parent = VisualTreeHelper.GetParent(element); parent is not null; parent = VisualTreeHelper.GetParent(parent))
            if (parent is FrameworkElement chip && GetIsEnabled(chip)) return chip;
        return null;
    }

    private static void OnIsNameBoxChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox box || e.NewValue is not true) return;
        box.IsVisibleChanged += (_, args) =>
        {
            if (args.NewValue is not true) return;
            // Once the menu that started it has closed and given the keyboard back to where it was
            box.Dispatcher.InvokeAsync(() =>
            {
                if (!box.IsVisible) return;
                box.Focus();
                box.SelectAll();
            }, DispatcherPriority.ContextIdle);
        };
        box.LostKeyboardFocus += (_, e) =>
        {
            // The box's own menu (cut, copy, paste) keeps it open
            if (box.DataContext is ShelfItem { IsRenaming: true } item && !IsMenuOf(box, e.NewFocus as DependencyObject)) item.EndRename(true);
        };
    }

    private static bool IsMenuOf(TextBox box, DependencyObject? focused)
    {
        for (var element = focused; element is not null;
             element = (element is Visual ? VisualTreeHelper.GetParent(element) : null) ?? LogicalTreeHelper.GetParent(element))
            if (element is ContextMenu menu) return menu.PlacementTarget == box;
        return false;
    }
}
