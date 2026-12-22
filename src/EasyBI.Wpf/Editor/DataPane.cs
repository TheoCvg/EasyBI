using System.Windows;
using EasyBI.Wpf.Designer;

namespace EasyBI.Wpf.Editor;

/// <summary>
/// The pane of the data: the models and their fields in a tree (a <see cref="FieldList"/>), dragged onto the wells, the filters or the page.
/// The fields that the visual being changed shows are checked; checking one, or double-clicking it, puts it in the visual or starts a new one.
/// </summary>
/// <remarks>Its <see cref="DataPaneSlots"/> take the <see cref="DesignerPane.State"/> as data context.</remarks>
public class DataPane : DesignerPane
{
    static DataPane() =>
        DefaultStyleKeyProperty.OverrideMetadata(typeof(DataPane), new FrameworkPropertyMetadata(typeof(DataPane)));
}

/// <summary>Names of the <see cref="Slot"/>s of a <see cref="DataPane"/>. Their content takes the <see cref="DesignerContext"/> as data context.</summary>
public static class DataPaneSlots
{
    /// <summary>The field list (vertical: before is above it, after below it).</summary>
    public const string Fields = "DataPane.Fields";
}
