using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using EasyBI.Wpf.Resources;

namespace EasyBI.Wpf.Designer;

/// <summary>The dialog of a <see cref="HierarchyEditor"/>: the name of the hierarchy and its levels, in order.</summary>
public sealed class HierarchyWindow : Window
{
    public HierarchyWindow(HierarchyEditor editor)
    {
        DataContext = editor;
        Title = editor.IsNew ? Strings.NewHierarchy : Strings.EditHierarchy;
        Width = 420;
        Height = 440;
        MinWidth = 340;
        MinHeight = 320;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, EasyBITheme.BackgroundBrushKey);
        SetResourceReference(ForegroundProperty, EasyBITheme.ForegroundBrushKey);

        var name = new TextBox { Padding = new Thickness(6, 3, 6, 3), Margin = new Thickness(0, 4, 0, 12) };
        name.SetBinding(TextBox.TextProperty, new Binding(nameof(HierarchyEditor.Caption)) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
        // Left empty, the name is made from the levels
        name.SetBinding(ToolTipProperty, nameof(HierarchyEditor.DefaultCaption));
        AutomationProperties.SetName(name, Strings.HierarchyName);

        var levels = new ListBox { DisplayMemberPath = "Label", Margin = new Thickness(0, 4, 8, 8) };
        levels.SetResourceReference(BackgroundProperty, EasyBITheme.SurfaceBrushKey);
        levels.SetResourceReference(ForegroundProperty, EasyBITheme.ForegroundBrushKey);
        levels.SetBinding(ItemsControl.ItemsSourceProperty, nameof(HierarchyEditor.Levels));
        AutomationProperties.SetName(levels, Strings.HierarchyLevels);

        var moves = new StackPanel { Margin = new Thickness(0, 4, 0, 8) };
        moves.Children.Add(ForLevel("↑", Strings.HierarchyMoveUp, editor.MoveUpCommand));
        moves.Children.Add(ForLevel("↓", Strings.HierarchyMoveDown, editor.MoveDownCommand));
        moves.Children.Add(ForLevel("✕", Strings.HierarchyRemoveLevel, editor.RemoveCommand));

        var columns = new ComboBox { DisplayMemberPath = "Label", Margin = new Thickness(0, 0, 8, 0) };
        columns.SetBinding(ItemsControl.ItemsSourceProperty, nameof(HierarchyEditor.AvailableColumns));
        AutomationProperties.SetName(columns, Strings.HierarchyAddLevel);
        var add = new Button { Content = Strings.HierarchyAddLevel, Command = editor.AddCommand, Padding = new Thickness(12, 3, 12, 3) };
        add.SetBinding(System.Windows.Controls.Primitives.ButtonBase.CommandParameterProperty, new Binding(nameof(ComboBox.SelectedItem)) { Source = columns });

        var body = new Grid { Margin = new Thickness(16) };
        foreach (var height in new[] { GridLength.Auto, GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto })
            body.RowDefinitions.Add(new RowDefinition { Height = height });
        body.ColumnDefinitions.Add(new ColumnDefinition());
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Place(new TextBlock { Text = Strings.HierarchyName }, 0, 0, 2);
        Place(name, 1, 0, 2);
        Place(new TextBlock { Text = Strings.HierarchyLevels }, 2, 0, 2);
        Place(levels, 3, 0);
        Place(moves, 3, 1);
        Place(columns, 4, 0);
        Place(add, 4, 1);

        var ok = new Button { Content = Strings.Ok, IsDefault = true, MinWidth = 90, Padding = new Thickness(12, 4, 12, 4) };
        ok.SetBinding(IsEnabledProperty, nameof(HierarchyEditor.CanSave));
        ok.Click += (_, _) =>
        {
            if (editor.Save() is not null) DialogResult = true;
        };
        var cancel = new Button { Content = Strings.Cancel, IsCancel = true, MinWidth = 90, Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(8, 0, 0, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        var footer = new Border { Child = buttons, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(12, 8, 12, 8) }
            .Themed(Border.BorderBrushProperty, EasyBITheme.BorderBrushKey);
        DockPanel.SetDock(footer, Dock.Bottom);

        var root = new DockPanel();
        root.Children.Add(footer);
        root.Children.Add(body);
        Content = root;

        void Place(UIElement element, int row, int column, int span = 1)
        {
            Grid.SetRow(element, row);
            Grid.SetColumn(element, column);
            Grid.SetColumnSpan(element, span);
            body.Children.Add(element);
        }

        // Acts on the level selected in the list
        Button ForLevel(string symbol, string text, ICommand command)
        {
            var button = new Button { Content = symbol, ToolTip = text, Command = command, MinWidth = 30, Padding = new Thickness(6, 3, 6, 3), Margin = new Thickness(0, 0, 0, 4) };
            button.SetBinding(System.Windows.Controls.Primitives.ButtonBase.CommandParameterProperty, new Binding(nameof(ListBox.SelectedItem)) { Source = levels });
            AutomationProperties.SetName(button, text);
            return button;
        }
    }

    /// <summary>Opens the dialog for a hierarchy of the report (a new one when <paramref name="hierarchy"/> is null) and saves it on OK.</summary>
    /// <returns>The hierarchy saved, or null when the user cancelled.</returns>
    public static ReportHierarchy? Edit(EasyBIContext context, ISemanticModel model, Window? owner, ReportHierarchy? hierarchy = null)
    {
        var editor = new HierarchyEditor(context, model, hierarchy);
        return new HierarchyWindow(editor) { Owner = owner }.ShowDialog() == true ? context.Hierarchies.Hierarchies.FirstOrDefault(h => h.Name == editor.Name) : null;
    }
}
