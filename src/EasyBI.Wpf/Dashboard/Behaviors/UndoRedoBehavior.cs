using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using Microsoft.Xaml.Behaviors;

namespace EasyBI.Wpf.Dashboard.Behaviors;

/// <summary>
/// Undo and redo of every change made through the dashboard (Ctrl+Z, Ctrl+Y, or <see cref="ApplicationCommands.Undo"/>
/// and <see cref="ApplicationCommands.Redo"/>). The history starts over when another report is loaded.
/// </summary>
public sealed class UndoRedoBehavior : DashboardBehavior, INotifyPropertyChanged
{
    // Reports to go back to, with the page the change was made on (shown on undo) and the page shown after it (shown on redo)
    private readonly LinkedList<Step> _undo = new();
    private readonly Stack<Step> _redo = new();
    private readonly List<CommandBinding> _bindings = [];
    private bool _restoring;

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Number of changes that can be undone.</summary>
    public int MaxHistory { get; set; } = 50;

    public bool CanUndo => !View.IsReadOnly && _undo.Count > 0;

    public bool CanRedo => !View.IsReadOnly && _redo.Count > 0;

    protected override void OnAttach()
    {
        View.Changed += OnChanged;
        View.ReportLoaded += OnReportLoaded;
        View.PreviewMouseDown += OnMouseDown;
        _bindings.Add(new CommandBinding(ApplicationCommands.Undo, (_, _) => Undo(), (_, e) => e.CanExecute = CanUndo));
        _bindings.Add(new CommandBinding(ApplicationCommands.Redo, (_, _) => Redo(), (_, e) => e.CanExecute = CanRedo));
        View.CommandBindings.AddRange(_bindings);
    }

    protected override void OnDetach()
    {
        View.Changed -= OnChanged;
        View.ReportLoaded -= OnReportLoaded;
        View.PreviewMouseDown -= OnMouseDown;
        foreach (var binding in _bindings) View.CommandBindings.Remove(binding);
        _bindings.Clear();
    }

    /// <summary>Undoes the last change.</summary>
    public void Undo()
    {
        KeepTyping();
        if (!CanUndo) return;
        var step = _undo.Last!.Value;
        _undo.RemoveLast();
        _redo.Push(step with { Report = View.Capture() });
        Restore(step.Report, step.PageId);
    }

    /// <summary>Redoes the last undone change.</summary>
    public void Redo()
    {
        KeepTyping();
        if (!CanRedo) return;
        var step = _redo.Pop();
        _undo.AddLast(step with { Report = View.Capture() });
        // A removed page that showed is not there any more: the page shown after the change is
        Restore(step.Report, step.PageIdAfter);
    }

    // A text being typed becomes a change before the history moves: undoing then undoes it
    private void KeepTyping()
    {
        foreach (var typing in Interaction.GetBehaviors(View).OfType<TextEditBehavior>()) typing.End(commit: true);
    }

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
        OnHistoryChanged();
    }

    private void Restore(ReportDefinition report, string? pageId)
    {
        _restoring = true;
        try
        {
            View.Restore(report, pageId);
        }
        finally
        {
            _restoring = false;
        }
        OnHistoryChanged();
    }

    private void OnChanged(object? sender, DashboardChangedEventArgs e)
    {
        if (_restoring) return;
        // Reports are immutable: the history is simply the previous ones
        if (!e.ContinuesPrevious || _undo.Count == 0) _undo.AddLast(new Step(e.Before, e.PageId, e.PageIdAfter ?? e.PageId));
        while (_undo.Count > Math.Max(1, MaxHistory)) _undo.RemoveFirst();
        _redo.Clear();
        OnHistoryChanged();
    }

    private void OnReportLoaded(object? sender, EventArgs e) => Clear();

    // Clicking a chart does not move the keyboard focus: bring it into the view, so that Ctrl+Z works.
    // Done on the press, before the click: later, it would close a menu the click just opened.
    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!View.IsKeyboardFocusWithin) View.Focus();
    }

    private void OnHistoryChanged()
    {
        Notify(nameof(CanUndo));
        Notify(nameof(CanRedo));
        CommandManager.InvalidateRequerySuggested();
    }

    private void Notify([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    private readonly record struct Step(ReportDefinition Report, string PageId, string PageIdAfter);
}
