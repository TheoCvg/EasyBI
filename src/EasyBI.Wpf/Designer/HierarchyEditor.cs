using System.Collections.ObjectModel;
using System.Windows.Input;

namespace EasyBI.Wpf.Designer;

/// <summary>
/// Builds a hierarchy of the report from the columns of a model, the widest first. Nothing changes in the report until
/// <see cref="Save"/>. Shown by a <see cref="HierarchyWindow"/>.
/// </summary>
public sealed class HierarchyEditor : ObservableObject
{
    private readonly EasyBIContext _context;
    private readonly ReportHierarchy _edited;
    private readonly ISemanticModel _model;
    private readonly IReadOnlyList<Option<FieldRef>> _columns;
    private string _caption;

    /// <param name="context">The context of the open report.</param>
    /// <param name="model">The model the hierarchy explores.</param>
    /// <param name="hierarchy">The hierarchy to change; null for a new one.</param>
    public HierarchyEditor(EasyBIContext context, ISemanticModel model, ReportHierarchy? hierarchy = null)
    {
        _context = context;
        // A column of the report may be a level
        _model = model = context.Columns.Apply(model);
        _edited = hierarchy ?? new() { Name = HierarchyContext.NewName(), Model = model.Metadata.Name };
        // The columns of the model, under the names the report gives them
        var columns = model.Metadata.Columns.Select(c => c with { Caption = context.GetField(model, c.Name).Caption }).ToArray();
        // A date gives one level for each of its periods
        _columns =
        [
            .. columns.SelectMany(c => c.DataType == DataType.Date
                ? new[] { DateGrain.Year, DateGrain.Quarter, DateGrain.Month, DateGrain.Day }.Select(g => new FieldRef(c.Name, g))
                : [new FieldRef(c.Name)]).Select(OptionOf),
        ];
        // A level the model no longer has stays, for the user to remove it
        foreach (var level in _edited.Levels) Levels.Add(_columns.FirstOrDefault(c => c.Value == level) ?? OptionOf(level));
        // A name made from the levels follows them
        _caption = _edited.Caption == DefaultCaption ? "" : _edited.Caption;
        Levels.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(AvailableColumns));
            OnPropertyChanged(nameof(DefaultCaption));
            OnPropertyChanged(nameof(CanSave));
        };
        AddCommand = new RelayCommand<Option<FieldRef>?>(column => Levels.Add(column!), column => column is not null && !Levels.Contains(column));
        RemoveCommand = new RelayCommand<Option<FieldRef>?>(level => Levels.Remove(level!), level => level is not null);
        MoveUpCommand = new RelayCommand<Option<FieldRef>?>(level => Move(level!, -1), level => level is not null && Levels.IndexOf(level) > 0);
        MoveDownCommand = new RelayCommand<Option<FieldRef>?>(level => Move(level!, 1),
            level => level is not null && Levels.IndexOf(level) is var index && index >= 0 && index < Levels.Count - 1);

        Option<FieldRef> OptionOf(FieldRef level) =>
            new(level, () => DateGrains.Caption(columns.FirstOrDefault(c => c.Name == level.Field)?.Caption ?? level.Field, level.Grain));
    }

    /// <summary>The name that the visuals of the report reference.</summary>
    public string Name => _edited.Name;

    public bool IsNew => _edited.Levels.Count == 0;

    /// <summary>What users read; left empty, <see cref="DefaultCaption"/>.</summary>
    public string Caption
    {
        get => _caption;
        set => SetProperty(ref _caption, value);
    }

    /// <summary>The name a hierarchy takes from its levels: "Region › City".</summary>
    public string DefaultCaption => string.Join(" › ", Levels.Select(l => l.Label));

    /// <summary>The levels, from the widest to the finest.</summary>
    public ObservableCollection<Option<FieldRef>> Levels { get; } = [];

    /// <summary>What can still be a level: the columns, and the periods of the dates.</summary>
    public IReadOnlyList<Option<FieldRef>> AvailableColumns => [.. _columns.Where(c => !Levels.Contains(c))];

    /// <summary>Adds a column after the last level.</summary>
    public ICommand AddCommand { get; }

    public ICommand RemoveCommand { get; }

    public ICommand MoveUpCommand { get; }

    public ICommand MoveDownCommand { get; }

    /// <summary>There is something to go down to: at least two levels.</summary>
    public bool CanSave => Levels.Count > 1;

    /// <summary>Saves the hierarchy in the report; null when it <see cref="CanSave">cannot</see> be.</summary>
    public ReportHierarchy? Save()
    {
        if (!CanSave) return null;
        // A name its model took since: another one, or no visual could use it
        var isTaken = Drilling.Find(_model.Metadata, _edited.Name) is not null;
        var hierarchy = _edited with { Name = isTaken ? HierarchyContext.NewName() : _edited.Name, Caption = string.IsNullOrWhiteSpace(Caption) ? DefaultCaption : Caption.Trim(), Levels = [.. Levels.Select(l => l.Value)] };
        if (isTaken) _context.Hierarchies.Remove(_edited.Model, _edited.Name);
        _context.Hierarchies.Set(hierarchy);
        return hierarchy;
    }

    private void Move(Option<FieldRef> level, int by)
    {
        var index = Levels.IndexOf(level);
        Levels.Move(index, index + by);
    }
}
