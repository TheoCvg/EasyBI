using System.Windows.Input;

namespace EasyBI.Wpf.Designer;

/// <summary>
/// An entry of the menu of a field in a well (▾ on its chip, or a right click): a command, a choice (<see cref="IsChecked"/> when it is the
/// current one), or a submenu (<see cref="Items"/>). <see cref="Separator"/> separates groups of entries. Built each time the menu opens,
/// by <see cref="DesignerContext.FieldMenu"/>; <see cref="DesignerContext.FieldMenuBuilding"/> changes it.
/// </summary>
public sealed class FieldMenuItem
{
    private readonly Func<string> _header;

    /// <param name="id">What the entry is, to find it among the others (<see cref="FieldMenuIds"/> for EasyBI's).</param>
    /// <param name="header">Its text, read when the menu opens (in the language of the moment).</param>
    /// <param name="execute">What it does when picked; null for a submenu or an entry that does nothing.</param>
    /// <param name="isChecked">Whether it is the current choice.</param>
    /// <param name="isEnabled">Whether it can be picked.</param>
    /// <param name="items">The entries of its submenu.</param>
    public FieldMenuItem(string id, Func<string> header, Action? execute = null, bool isChecked = false, bool isEnabled = true,
        IReadOnlyList<FieldMenuItem>? items = null)
    {
        Id = id;
        _header = header;
        Command = execute is null ? null : new RelayCommand(execute, () => isEnabled);
        IsChecked = isChecked;
        IsEnabled = isEnabled;
        Items = items ?? [];
    }

    /// <summary>A line between two groups of entries.</summary>
    public static FieldMenuItem Separator { get; } = new(FieldMenuIds.Separator, () => "");

    public string Id { get; }

    public string Header => _header();

    /// <summary>What the entry does; null for a submenu or a separator.</summary>
    public ICommand? Command { get; }

    public bool IsChecked { get; }

    public bool IsEnabled { get; }

    public IReadOnlyList<FieldMenuItem> Items { get; }

    public bool IsSeparator => Id == FieldMenuIds.Separator;

    /// <summary>Picks the entry, as a click does.</summary>
    public void Execute()
    {
        if (Command?.CanExecute(null) == true) Command.Execute(null);
    }
}

/// <summary>The ids of the entries EasyBI puts in the menu of a field (<see cref="FieldMenuItem.Id"/>).</summary>
public static class FieldMenuIds
{
    public const string Separator = "separator";
    public const string Remove = "remove";
    public const string Rename = "rename";
    /// <summary>The submenu moving the field within its well (up, down, to the top, to the bottom).</summary>
    public const string Move = "move";
    /// <summary>An aggregation of a column used as a value: <c>aggregation:</c> and the id of the aggregation.</summary>
    public const string AggregationPrefix = "aggregation:";
    /// <summary>The submenu showing a value against a total ("Show value as": a percentage of the grand total...).</summary>
    public const string ShowAs = "showAs";
    /// <summary>The submenu of the calculations over time (accumulations, comparisons with a period).</summary>
    public const string Time = "time";
    /// <summary>The submenu of the granularity of a date the visual groups by.</summary>
    public const string Grain = "grain";
    public const string Hierarchy = "hierarchy";
    public const string Sort = "sort";
    /// <summary>Selects the field: the properties panel shows all its settings.</summary>
    public const string Settings = "settings";
}

/// <summary>The menu of a field being built (<see cref="DesignerContext.FieldMenuBuilding"/>): add, remove or reorder its entries.</summary>
public sealed class FieldMenuEventArgs(DesignerContext designer, ShelfItem item, IList<FieldMenuItem> items) : EventArgs
{
    public DesignerContext Designer { get; } = designer;

    /// <summary>The field whose menu opens.</summary>
    public ShelfItem Item { get; } = item;

    /// <summary>The entries of the menu, EasyBI's first.</summary>
    public IList<FieldMenuItem> Items { get; } = items;
}
