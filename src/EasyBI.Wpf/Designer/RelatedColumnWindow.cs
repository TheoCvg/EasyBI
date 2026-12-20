using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using EasyBI.Wpf.Resources;

namespace EasyBI.Wpf.Designer;

/// <summary>The dialog of a <see cref="RelatedColumnEditor"/>: the field of a related model, how its values are put together, and a name.</summary>
public sealed class RelatedColumnWindow : Window
{
    public RelatedColumnWindow(RelatedColumnEditor editor)
    {
        DataContext = editor;
        Title = editor.IsNew ? Strings.RelatedColumnTitle : Strings.EditColumn;
        Width = 460;
        MinWidth = 360;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, EasyBITheme.BackgroundBrushKey);
        SetResourceReference(ForegroundProperty, EasyBITheme.ForegroundBrushKey);

        var aggregation = new StackPanel();
        aggregation.Children.Add(ColumnWindow.Label(Strings.RelatedColumnAggregation));
        aggregation.Children.Add(Choice(nameof(RelatedColumnEditor.Aggregations), nameof(RelatedColumnEditor.Aggregation), Strings.RelatedColumnAggregation));
        ColumnWindow.ShownWhen(aggregation, nameof(RelatedColumnEditor.HasAggregation));
        var hint = new TextBlock { TextWrapping = TextWrapping.Wrap }.Themed(TextBlock.ForegroundProperty, EasyBITheme.MutedForegroundBrushKey);
        hint.SetBinding(TextBlock.TextProperty, nameof(RelatedColumnEditor.Hint));
        var problem = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) }.Themed(TextBlock.ForegroundProperty, EasyBITheme.ErrorBrushKey);
        problem.SetBinding(TextBlock.TextProperty, nameof(RelatedColumnEditor.Problem));

        var body = new StackPanel { Margin = new Thickness(16) };
        foreach (var element in new UIElement[]
                 {
                     ColumnWindow.Label(Strings.ColumnName),
                     // Left empty, the name is made from the field
                     ColumnWindow.WithHint(ColumnWindow.Input(nameof(RelatedColumnEditor.Caption), Strings.ColumnName), new Binding(nameof(RelatedColumnEditor.DefaultCaption))),
                     ColumnWindow.Label(Strings.RelatedColumnSource),
                     Choice(nameof(RelatedColumnEditor.Sources), nameof(RelatedColumnEditor.Source), Strings.RelatedColumnSource),
                     aggregation, hint, problem,
                 }) body.Children.Add(element);

        var footer = ColumnWindow.Footer(this, nameof(RelatedColumnEditor.CanSave), () => editor.Save() is not null);
        DockPanel.SetDock(footer, Dock.Bottom);
        var root = new DockPanel();
        root.Children.Add(footer);
        root.Children.Add(body);
        Content = root;
    }

    private static ComboBox Choice(string items, string selected, string name)
    {
        var box = new ComboBox { DisplayMemberPath = "Label", Margin = new Thickness(0, 4, 0, 12) };
        box.SetBinding(ItemsControl.ItemsSourceProperty, items);
        box.SetBinding(Selector.SelectedItemProperty, selected);
        AutomationProperties.SetName(box, name);
        return box;
    }

    /// <summary>Opens the dialog for a column of a model taken from a related one, a new one without <paramref name="column"/>, and saves it on OK.</summary>
    /// <returns>The column saved, or null when the user cancelled.</returns>
    public static ReportColumn? Edit(EasyBIContext context, ISemanticModel model, Window? owner, ReportColumn? column = null)
    {
        var editor = new RelatedColumnEditor(context, model, column);
        return new RelatedColumnWindow(editor) { Owner = owner }.ShowDialog() == true ? context.Columns.Find(editor.Model, editor.Name) : null;
    }
}
