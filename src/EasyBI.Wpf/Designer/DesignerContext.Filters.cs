using System.Windows;
using System.Windows.Controls;
using EasyBI.Wpf.Resources;

namespace EasyBI.Wpf.Designer;

/// <summary>The menu adding a filter to the visual.</summary>
public sealed partial class DesignerContext
{
    /// <summary>
    /// The menu of the fields that the visual can be filtered on, its columns and its measures, by model when it has related ones. A
    /// <see cref="Rules">rule</see> refusing one greys it and says why.
    /// </summary>
    public ContextMenu FilterMenu()
    {
        var menu = new ContextMenu();
        var fields = Fields.Where(f => Filters.All(shown => shown.IsSet || shown.Field.Name != f.Name)).ToList();
        var own = Model?.Metadata;
        foreach (var group in fields.GroupBy(f => f.Model ?? own?.Name))
        {
            // The fields of the visual's own model come first, without a menu of their own
            var items = group.Key == own?.Name ? menu.Items
                : ((MenuItem)menu.Items[menu.Items.Add(new MenuItem { Header = Context.FindModel(group.Key!)?.Metadata.Caption ?? group.Key })]!).Items;
            foreach (var field in group)
            {
                var refusal = CanDrop(field, Shelf.Filters) ? null : RefusalReason(field, Shelf.Filters) ?? "";
                var item = new MenuItem { Header = field.Caption, IsEnabled = refusal is null, ToolTip = refusal };
                ToolTipService.SetShowOnDisabled(item, true);
                item.Click += (_, _) => Drop(field, Shelf.Filters);
                items.Add(item);
            }
        }
        if (menu.Items.Count == 0) menu.Items.Add(new MenuItem { Header = Strings.NoColumnAvailable, IsEnabled = false });
        return menu;
    }

    private void OpenFilterMenu(UIElement target)
    {
        var menu = FilterMenu();
        menu.PlacementTarget = target;
        menu.IsOpen = true;
    }
}
