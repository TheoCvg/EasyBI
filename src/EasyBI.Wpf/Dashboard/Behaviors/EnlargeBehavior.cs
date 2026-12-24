using System.Windows;
using System.Windows.Controls;

namespace EasyBI.Wpf.Dashboard.Behaviors;

/// <summary>
/// Button at the top-right corner of the hovered visual of a read-only dashboard, showing it over the whole page
/// (<see cref="DashboardView.Enlarge"/>). While the page is edited, the button is in the toolbar of the item (<see cref="ItemToolbarBehavior"/>).
/// </summary>
public class EnlargeBehavior : DashboardBehavior
{
    internal const string Icon = "⛶";

    protected override void OnAttach()
    {
        var button = CreateButton(DashboardOverlay.IconButtonStyleKey, Icon, "Enlarge", () =>
        {
            if (Overlay.HoveredItem is { } item) View.Enlarge(item);
        });
        AddToOverlay(button, Place);
    }

    private Rect? Place(DashboardOverlay overlay, Size size)
    {
        if (!View.IsReadOnly || overlay.HoveredItem is not { Kind: DashboardItemKind.Visual }) return null;
        var bounds = overlay.HoveredBounds;
        return new Rect(bounds.Right - size.Width - 6, bounds.Top + 1, size.Width, size.Height);
    }
}
