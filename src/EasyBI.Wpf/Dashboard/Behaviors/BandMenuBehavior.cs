using System.Windows;
using System.Windows.Controls;
using EasyBI.Wpf.Resources;

namespace EasyBI.Wpf.Dashboard.Behaviors;

/// <summary>Raised before the menu of a band opens; add, remove or change its items.</summary>
public sealed class BandMenuOpeningEventArgs(int band, ContextMenu menu) : EventArgs
{
    public int Band { get; } = band;

    public ContextMenu Menu { get; } = menu;
}

/// <summary>
/// "⋮" button in the left margin of the hovered band, opening its menu: mode (fit, scroll, wrap), insert a band below,
/// remove the band, make the page free. On a free page, the menu is that of the page (<see cref="DashboardView.PageMenu"/>). <see cref="MenuOpening"/> lets an application customize the menu.
/// </summary>
public sealed class BandMenuBehavior : DashboardBehavior
{
    private int _band = -1;

    public event EventHandler<BandMenuOpeningEventArgs>? MenuOpening;

    protected override void OnAttach()
    {
        var button = CreateButton(DashboardOverlay.IconButtonStyleKey, "⋮", "BandOptions", () => { });
        button.FontSize = 14;
        button.Click += (_, _) => Open(button);
        AddToOverlay(button, Place);
    }

    private Rect? Place(DashboardOverlay overlay, Size size)
    {
        if (!CanEdit || overlay.IsLocked || overlay.HoveredBand < 0) return null;
        _band = overlay.HoveredBand;
        var bounds = Panel.GetBandBounds(_band);
        if (Panel.IsFree)
        {
            // In the corner of what shows: the page has none
            if (View.PageViewer is not { } viewer) return null;
            var visible = DragAndDrop.AutoScroller.ViewportOf(viewer, Panel);
            return new Rect(visible.X + 2 / View.PageScale, visible.Y + 2 / View.PageScale, size.Width, size.Height);
        }
        // In the panel's left margin
        return new Rect(-size.Width - 4, bounds.Top + 4, size.Width, size.Height);
    }

    private void Open(Button button)
    {
        var band = _band;
        if (band < 0) return;
        var menu = new ContextMenu { PlacementTarget = button };
        if (Panel.IsFree)
        {
            View.AddPageItems(menu.Items);
            MenuOpening?.Invoke(this, new BandMenuOpeningEventArgs(band, menu));
            menu.IsOpen = true;
            return;
        }
        foreach (var (mode, label) in new[] { (BandMode.Fit, Strings.BandFit), (BandMode.Scroll, Strings.BandScroll), (BandMode.Wrap, Strings.BandWrap) })
        {
            var item = new MenuItem { Header = label, IsCheckable = true, IsChecked = Panel.ModeOf(band) == mode };
            item.Click += (_, _) => View.SetBandMode(band, mode);
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        var insert = new MenuItem { Header = Strings.InsertBand };
        insert.Click += (_, _) => View.InsertBand(band + 1);
        menu.Items.Add(insert);
        var remove = new MenuItem { Header = Strings.RemoveBand, IsEnabled = View.CanRemoveBand(band) };
        remove.Click += (_, _) => View.RemoveBand(band);
        menu.Items.Add(remove);
        menu.Items.Add(new Separator());
        var page = new MenuItem { Header = Strings.PageOptions };
        View.AddPageItems(page.Items);
        menu.Items.Add(page);

        MenuOpening?.Invoke(this, new BandMenuOpeningEventArgs(band, menu));
        menu.IsOpen = true;
    }
}
