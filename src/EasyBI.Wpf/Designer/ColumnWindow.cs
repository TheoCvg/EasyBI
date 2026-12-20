using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using EasyBI.Wpf.Resources;

namespace EasyBI.Wpf.Designer;

/// <summary>The dialog of a <see cref="ColumnEditor"/>: the column it is made from, then its groups of values or the width of its bins.</summary>
public sealed class ColumnWindow : Window
{
    public ColumnWindow(ColumnEditor editor)
    {
        DataContext = editor;
        Title = editor.IsNew ? Strings.NewColumn : Strings.EditColumn;
        Width = 560;
        Height = 540;
        MinWidth = 440;
        MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, EasyBITheme.BackgroundBrushKey);
        SetResourceReference(ForegroundProperty, EasyBITheme.ForegroundBrushKey);

        var name = Input(nameof(ColumnEditor.Caption), Strings.ColumnName);
        var source = new ComboBox { DisplayMemberPath = "Label", Margin = new Thickness(0, 4, 0, 12) };
        source.SetBinding(ItemsControl.ItemsSourceProperty, nameof(ColumnEditor.Sources));
        source.SetBinding(Selector.SelectedItemProperty, nameof(ColumnEditor.Source));
        AutomationProperties.SetName(source, Strings.ColumnSource);

        // Texts only make groups
        var kinds = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
        kinds.Children.Add(Choice(Strings.ColumnBins, nameof(ColumnEditor.IsBins)));
        kinds.Children.Add(Choice(Strings.ColumnGroups, nameof(ColumnEditor.IsGroups)));
        ShownWhen(kinds, nameof(ColumnEditor.CanBin));

        var top = new StackPanel();
        foreach (var element in new UIElement[] { Label(Strings.ColumnName),
                     // Left empty, the name is made from the column
                     WithHint(name, new Binding(nameof(ColumnEditor.DefaultCaption))), Label(Strings.ColumnSource), source, kinds }) top.Children.Add(element);
        DockPanel.SetDock(top, Dock.Top);

        var problem = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) }.Themed(TextBlock.ForegroundProperty, EasyBITheme.ErrorBrushKey);
        problem.SetBinding(TextBlock.TextProperty, nameof(ColumnEditor.Problem));
        DockPanel.SetDock(problem, Dock.Bottom);

        var choices = new Grid();
        choices.Children.Add(Bins());
        choices.Children.Add(GroupsOf(editor));
        var body = new DockPanel { Margin = new Thickness(16) };
        body.Children.Add(top);
        body.Children.Add(problem);
        body.Children.Add(choices);

        var footer = Footer(this, nameof(ColumnEditor.CanSave), () => editor.Save() is not null);
        DockPanel.SetDock(footer, Dock.Bottom);

        var root = new DockPanel();
        root.Children.Add(footer);
        root.Children.Add(body);
        Content = root;
    }

    /// <summary>The buttons of a dialog: OK closes it once saved.</summary>
    internal static Border Footer(Window window, string canSave, Func<bool> save)
    {
        var ok = new Button { Content = Strings.Ok, IsDefault = true, MinWidth = 90, Padding = new Thickness(12, 4, 12, 4) };
        ok.SetBinding(IsEnabledProperty, canSave);
        ok.Click += (_, _) =>
        {
            if (save()) window.DialogResult = true;
        };
        var cancel = new Button { Content = Strings.Cancel, IsCancel = true, MinWidth = 90, Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(8, 0, 0, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        return new Border { Child = buttons, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(12, 8, 12, 8) }
            .Themed(Border.BorderBrushProperty, EasyBITheme.BorderBrushKey);
    }

    private static StackPanel Bins()
    {
        var width = Input(nameof(ColumnEditor.Width), Strings.ColumnWidth);
        width.Width = 140;
        width.HorizontalAlignment = HorizontalAlignment.Left;
        var panel = new StackPanel();
        panel.Children.Add(Label(Strings.ColumnWidth));
        panel.Children.Add(width);
        panel.Children.Add(new TextBlock { Text = Strings.ColumnWidthHint, TextWrapping = TextWrapping.Wrap }.Themed(TextBlock.ForegroundProperty, EasyBITheme.MutedForegroundBrushKey));
        ShownWhen(panel, nameof(ColumnEditor.IsBins));
        return panel;
    }

    private static Grid GroupsOf(ColumnEditor editor)
    {
        // The groups, the selected one being renamed under the list
        var groups = List(nameof(ColumnEditor.Groups), Strings.ColumnGroups);
        groups.DisplayMemberPath = nameof(ColumnGroup.Name);
        groups.SetBinding(Selector.SelectedItemProperty, nameof(ColumnEditor.SelectedGroup));
        var rename = Input(nameof(ColumnEditor.SelectedGroup) + "." + nameof(ColumnGroup.Name), Strings.ColumnGroupCaption);
        rename.ToolTip = Strings.ColumnGroupCaption;
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        actions.Children.Add(Action("+", Strings.ColumnAddGroup, editor.AddGroupCommand));
        var remove = Action("✕", Strings.ColumnRemoveGroup, editor.RemoveGroupCommand);
        remove.SetBinding(ButtonBase.CommandParameterProperty, nameof(ColumnEditor.SelectedGroup));
        actions.Children.Add(remove);

        // The values, checked when the selected group has them
        var values = List(nameof(ColumnEditor.VisibleValues), Strings.ColumnValues);
        values.ItemTemplate = new DataTemplate { VisualTree = ValueRow() };
        var search = Input(nameof(ColumnEditor.Search), Strings.ColumnSearchValues);

        var gather = new CheckBox { Content = Strings.ColumnOthersHint, VerticalAlignment = VerticalAlignment.Center };
        gather.SetBinding(ToggleButton.IsCheckedProperty, nameof(ColumnEditor.HasOthers));
        var othersName = Input(nameof(ColumnEditor.Others), Strings.ColumnOthersHint);
        othersName.Margin = new Thickness(8, 0, 0, 0);
        othersName.SetBinding(IsEnabledProperty, nameof(ColumnEditor.HasOthers));
        var others = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        others.Children.Add(gather);
        others.Children.Add(othersName);

        var grid = new Grid();
        foreach (var height in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto, GridLength.Auto })
            grid.RowDefinitions.Add(new RowDefinition { Height = height });
        foreach (var width in new[] { new GridLength(1, GridUnitType.Star), new GridLength(12), new GridLength(1.4, GridUnitType.Star) })
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        Place(Label(Strings.ColumnGroups), 0, 0);
        Place(groups, 1, 0);
        Place(rename, 2, 0);
        Place(actions, 3, 0);
        Place(Label(Strings.ColumnValues), 0, 2);
        Place(values, 1, 2);
        Place(WithHint(search, new Binding { Source = Strings.ColumnSearchValues }), 2, 2);
        Place(others, 4, 0);
        Grid.SetColumnSpan(others, 3);
        ShownWhen(grid, nameof(ColumnEditor.IsGroups));
        return grid;

        void Place(UIElement element, int row, int column)
        {
            Grid.SetRow(element, row);
            Grid.SetColumn(element, column);
            grid.Children.Add(element);
        }
    }

    // A check box with the value, and on the right the other group that has it
    private static FrameworkElementFactory ValueRow()
    {
        var other = new FrameworkElementFactory(typeof(TextBlock));
        other.SetValue(DockPanel.DockProperty, Dock.Right);
        other.SetValue(TextBlock.FontSizeProperty, 11d);
        other.SetValue(MarginProperty, new Thickness(8, 0, 4, 0));
        other.SetResourceReference(TextBlock.ForegroundProperty, EasyBITheme.MutedForegroundBrushKey);
        other.SetBinding(TextBlock.TextProperty, new Binding(nameof(GroupedValue.Other)));
        var check = new FrameworkElementFactory(typeof(CheckBox));
        check.SetResourceReference(ForegroundProperty, EasyBITheme.ForegroundBrushKey);
        check.SetBinding(ContentProperty, new Binding(nameof(GroupedValue.Label)));
        check.SetBinding(ToggleButton.IsCheckedProperty, new Binding(nameof(GroupedValue.IsChecked)));
        var row = new FrameworkElementFactory(typeof(DockPanel));
        row.AppendChild(other);
        row.AppendChild(check);
        return row;
    }

    private static ListBox List(string items, string name)
    {
        var list = new ListBox { Margin = new Thickness(0, 4, 0, 8), HorizontalContentAlignment = HorizontalAlignment.Stretch };
        list.SetResourceReference(BackgroundProperty, EasyBITheme.SurfaceBrushKey);
        list.SetResourceReference(ForegroundProperty, EasyBITheme.ForegroundBrushKey);
        list.SetBinding(ItemsControl.ItemsSourceProperty, items);
        AutomationProperties.SetName(list, name);
        return list;
    }

    internal static TextBox Input(string property, string name)
    {
        var box = new TextBox { Padding = new Thickness(6, 3, 6, 3), Margin = new Thickness(0, 4, 0, 12) };
        box.SetBinding(TextBox.TextProperty, new Binding(property) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
        AutomationProperties.SetName(box, name);
        return box;
    }

    // What an empty box stands for
    internal static Grid WithHint(TextBox box, Binding hint)
    {
        var text = new TextBlock { FontStyle = FontStyles.Italic, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(9, 4, 9, 12) }
            .Themed(TextBlock.ForegroundProperty, EasyBITheme.MutedForegroundBrushKey);
        text.SetBinding(TextBlock.TextProperty, hint);
        var shown = new Style(typeof(TextBlock));
        shown.Setters.Add(new Setter(VisibilityProperty, Visibility.Collapsed));
        var whenEmpty = new DataTrigger { Binding = new Binding(nameof(TextBox.Text)) { Source = box }, Value = "" };
        whenEmpty.Setters.Add(new Setter(VisibilityProperty, Visibility.Visible));
        shown.Triggers.Add(whenEmpty);
        text.Style = shown;
        var grid = new Grid();
        grid.Children.Add(box);
        grid.Children.Add(text);
        return grid;
    }

    private static RadioButton Choice(string text, string property)
    {
        var choice = new RadioButton { Content = text, Margin = new Thickness(0, 0, 16, 0) };
        choice.SetResourceReference(ForegroundProperty, EasyBITheme.ForegroundBrushKey);
        choice.SetBinding(ToggleButton.IsCheckedProperty, property);
        return choice;
    }

    private static Button Action(string symbol, string text, System.Windows.Input.ICommand command)
    {
        var button = new Button { Content = symbol, ToolTip = text, Command = command, MinWidth = 30, Padding = new Thickness(6, 3, 6, 3), Margin = new Thickness(0, 0, 4, 0) };
        AutomationProperties.SetName(button, text);
        return button;
    }

    internal static TextBlock Label(string text) => new() { Text = text };

    internal static void ShownWhen(FrameworkElement element, string property) =>
        element.SetBinding(VisibilityProperty, new Binding(property) { Converter = new BooleanToVisibilityConverter() });

    /// <summary>Opens the dialog for a new column made from <paramref name="source"/> and saves it in the report on OK.</summary>
    /// <returns>The column saved, or null when the user cancelled.</returns>
    public static ReportColumn? Create(EasyBIContext context, ISemanticModel model, FieldDescriptor source, Window? owner) =>
        Show(context, new ColumnEditor(context, model, source), owner);

    /// <summary>Opens the dialog for a column of the report and saves it on OK.</summary>
    /// <returns>The column saved, or null when the user cancelled.</returns>
    public static ReportColumn? Edit(EasyBIContext context, ISemanticModel model, ReportColumn column, Window? owner) =>
        Show(context, new ColumnEditor(context, model, column), owner);

    private static ReportColumn? Show(EasyBIContext context, ColumnEditor editor, Window? owner) =>
        new ColumnWindow(editor) { Owner = owner }.ShowDialog() == true ? context.Columns.Find(editor.Model, editor.Name) : null;
}
