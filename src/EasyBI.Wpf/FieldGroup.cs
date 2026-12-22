using EasyBI.Wpf.Designer;

namespace EasyBI.Wpf;

/// <summary>A model in the tree of a <see cref="FieldList"/> (<see cref="FieldList.IsTree"/>), with its fields under it.</summary>
public sealed class FieldGroup : ObservableObject
{
    private IReadOnlyList<object> _items = [];
    private bool _isExpanded;
    private bool _isSearching;

    internal FieldGroup(ISemanticModel model) => Model = model;

    public ISemanticModel Model { get; }

    public string Caption => Model.Metadata.Caption;

    /// <summary>Its columns, its hierarchies then its measures (<see cref="ModelField"/>, <see cref="ModelHierarchy"/>), matching the search.</summary>
    public IReadOnlyList<object> Items
    {
        get => _items;
        private set => SetProperty(ref _items, value);
    }

    /// <summary>Whether the user unfolded it.</summary>
    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (SetProperty(ref _isExpanded, value)) OnPropertyChanged(nameof(IsOpen));
        }
    }

    /// <summary>Whether its fields show: unfolded, or while they are searched. Setting it folds or unfolds it, but not during a search.</summary>
    public bool IsOpen
    {
        get => _isSearching || _isExpanded;
        set
        {
            if (!_isSearching) IsExpanded = value;
        }
    }

    // The metadata of a hierarchy is made again each time: only what it shows of it counts
    private static bool IsSame(object shown, object item) =>
        shown is ModelHierarchy a && item is ModelHierarchy b
            ? a with { Metadata = null } == b with { Metadata = null } && a.Hint == b.Hint
            : Equals(shown, item);

    internal void Update(IReadOnlyList<object> items, bool isSearching)
    {
        // The same fields keep their place on screen, the selected one included
        if (Items.Count != items.Count || !Items.Zip(items, IsSame).All(same => same)) Items = items;
        _isSearching = isSearching;
        OnPropertyChanged(nameof(IsOpen));
        OnPropertyChanged(nameof(Caption));
    }
}
