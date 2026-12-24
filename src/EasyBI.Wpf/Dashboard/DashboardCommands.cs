using System.Windows.Input;

namespace EasyBI.Wpf.Dashboard;

/// <summary>
/// Commands handled by <see cref="DashboardView"/>, so that custom item templates and behaviors can trigger its
/// actions. The parameter is the target <see cref="DashboardItem"/>; when omitted, the item containing the command
/// source is used. Band commands take the band index.
/// </summary>
public static class DashboardCommands
{
    public static RoutedCommand AddVisual { get; } = new(nameof(AddVisual), typeof(DashboardCommands));
    public static RoutedCommand AddText { get; } = new(nameof(AddText), typeof(DashboardCommands));
    public static RoutedCommand AddImage { get; } = new(nameof(AddImage), typeof(DashboardCommands));

    /// <summary>Shows a variable of the report in an item (parameter: the item).</summary>
    public static RoutedCommand AddVariable { get; } = new(nameof(AddVariable), typeof(DashboardCommands));

    /// <summary>Edits the content of an item: designer for a visual, in-place editing for a text, file picker for an image.</summary>
    public static RoutedCommand EditItem { get; } = new(nameof(EditItem), typeof(DashboardCommands));

    public static RoutedCommand RemoveItem { get; } = new(nameof(RemoveItem), typeof(DashboardCommands));

    /// <summary>Locks the visual of an item, or unlocks it (<see cref="DashboardView.SetLocked"/>), when the application lets the user do so.</summary>
    public static RoutedCommand ToggleLock { get; } = new(nameof(ToggleLock), typeof(DashboardCommands));

    /// <summary>Removes the size constraints of an item (see <see cref="DashboardView.SetAutoSize"/>).</summary>
    public static RoutedCommand ResetSize { get; } = new(nameof(ResetSize), typeof(DashboardCommands));

    public static RoutedCommand AddRight { get; } = new(nameof(AddRight), typeof(DashboardCommands));
    public static RoutedCommand AddBelow { get; } = new(nameof(AddBelow), typeof(DashboardCommands));

    /// <summary>Inserts a band holding an empty item; the parameter is the index of the new band.</summary>
    public static RoutedCommand InsertBand { get; } = new(nameof(InsertBand), typeof(DashboardCommands));

    /// <summary>Removes a band and its items; the parameter is the band index.</summary>
    public static RoutedCommand RemoveBand { get; } = new(nameof(RemoveBand), typeof(DashboardCommands));

    /// <summary>
    /// Duplicates the selected items (<see cref="DashboardView.SelectedItems"/>), each next to its original (Ctrl+D).
    /// Removing them and selecting them all use <see cref="ApplicationCommands.Delete"/> and <see cref="ApplicationCommands.SelectAll"/>.
    /// </summary>
    public static RoutedCommand Duplicate { get; } = new(nameof(Duplicate), typeof(DashboardCommands),
        [new KeyGesture(Key.D, ModifierKeys.Control)]);

    /// <summary>
    /// Moves the selected item one step (<see cref="DashboardView.MoveSelected"/>); the parameter is the direction, an
    /// <see cref="ItemSide"/> or its name ("Below"). Ctrl+arrows through <see cref="Behaviors.KeyboardLayoutBehavior"/>.
    /// </summary>
    public static RoutedCommand MoveItem { get; } = new(nameof(MoveItem), typeof(DashboardCommands));

    /// <summary>Moves the selected item to a new band below or above its band (Ctrl+Shift+Down/Up); the parameter is <see cref="ItemSide.Below"/> or <see cref="ItemSide.Above"/>.</summary>
    public static RoutedCommand MoveItemToNewBand { get; } = new(nameof(MoveItemToNewBand), typeof(DashboardCommands));

    /// <summary>
    /// Extends the selected items over the free room next to them (<see cref="DashboardView.ExtendSelected"/>): in width
    /// for <see cref="ItemSide.Left"/> or <see cref="ItemSide.Right"/>, in height for <see cref="ItemSide.Above"/> or
    /// <see cref="ItemSide.Below"/> (Alt+arrows).
    /// </summary>
    public static RoutedCommand ExtendItem { get; } = new(nameof(ExtendItem), typeof(DashboardCommands));

    /// <summary>Aligns the selected items of a free page (<see cref="DashboardView.AlignSelected"/>); the parameter is an <see cref="ItemAlignment"/> or its name.</summary>
    public static RoutedCommand AlignItems { get; } = new(nameof(AlignItems), typeof(DashboardCommands));

    /// <summary>Spreads the selected items of a free page (<see cref="DashboardView.DistributeSelected"/>); the parameter is a <see cref="SplitDirection"/> or its name.</summary>
    public static RoutedCommand DistributeItems { get; } = new(nameof(DistributeItems), typeof(DashboardCommands));

    /// <summary>Moves the selected items of a free page in front or behind (<see cref="DashboardView.StackSelected"/>); the parameter is a <see cref="StackingMove"/> or its name.</summary>
    public static RoutedCommand StackItems { get; } = new(nameof(StackItems), typeof(DashboardCommands));

    /// <summary>Opens the menu of the page (<see cref="DashboardView.PageMenu"/>) under the element given as parameter.</summary>
    public static RoutedCommand ShowPageMenu { get; } = new(nameof(ShowPageMenu), typeof(DashboardCommands));

    /// <summary>Opens the menu arranging the selected items of a free page (<see cref="DashboardView.ArrangeMenu"/>) under the element given as parameter.</summary>
    public static RoutedCommand ShowArrangeMenu { get; } = new(nameof(ShowArrangeMenu), typeof(DashboardCommands));

    /// <summary>Zooms to the next ten percent (<see cref="DashboardView.ZoomIn"/>).</summary>
    public static RoutedCommand ZoomIn { get; } = new(nameof(ZoomIn), typeof(DashboardCommands));

    /// <summary>Zooms out to the ten percent before (<see cref="DashboardView.ZoomOut"/>).</summary>
    public static RoutedCommand ZoomOut { get; } = new(nameof(ZoomOut), typeof(DashboardCommands));

    /// <summary>Shows the page at its actual size.</summary>
    public static RoutedCommand ZoomToActualSize { get; } = new(nameof(ZoomToActualSize), typeof(DashboardCommands));

    /// <summary>Shows the page as it says again: a free page around its visuals (<see cref="PageDisplay"/>), a grid at its size.</summary>
    public static RoutedCommand ResetZoom { get; } = new(nameof(ResetZoom), typeof(DashboardCommands));

    /// <summary>Shows a visual over the whole page (<see cref="DashboardView.Enlarge"/>); the parameter is its item.</summary>
    public static RoutedCommand Enlarge { get; } = new(nameof(Enlarge), typeof(DashboardCommands));

    /// <summary>Shows the page again, in place of the visual enlarged (<see cref="DashboardView.Shrink"/>).</summary>
    public static RoutedCommand Shrink { get; } = new(nameof(Shrink), typeof(DashboardCommands));

    internal static (double X, double Y) OffsetOf(ItemSide direction) => direction switch
    {
        ItemSide.Left => (-1, 0),
        ItemSide.Right => (1, 0),
        ItemSide.Above => (0, -1),
        _ => (0, 1),
    };

    /// <summary>The direction given to <see cref="MoveItem"/>, <see cref="MoveItemToNewBand"/> or <see cref="ExtendItem"/>.</summary>
    public static ItemSide? SideOf(object? parameter) => parameter switch
    {
        ItemSide side => side,
        string name when Enum.TryParse<ItemSide>(name, ignoreCase: true, out var side) => side,
        _ => null,
    };
}
