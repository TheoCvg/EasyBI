using System.Windows;
using System.Windows.Controls;

namespace EasyBI.Wpf;

/// <summary>Shows the items of a model in the tree of a <see cref="FieldList"/>: its fields and its hierarchies.</summary>
internal sealed class FieldTemplateSelector : DataTemplateSelector
{
    public DataTemplate? FieldTemplate { get; set; }

    public DataTemplate? HierarchyTemplate { get; set; }

    public override DataTemplate? SelectTemplate(object item, DependencyObject container) =>
        item is ModelHierarchy ? HierarchyTemplate : FieldTemplate;
}
