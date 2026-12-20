using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using EasyBI.Wpf.Designer;
using EasyBI.Wpf.DragAndDrop;

namespace EasyBI.Wpf.Editor;

/// <summary>
/// Base of the panes that change a visual: they share its <see cref="State"/>. A <see cref="ReportEditor"/> gives them the visual selected
/// on its page; an application composes them otherwise by giving them a <see cref="DesignerContext"/> of its own.
/// </summary>
/// <remarks>Lookless: the default templates (in <c>Themes/ReportEditor.xaml</c>) take the <see cref="State"/> as data context, and so do their slots.</remarks>
public abstract class DesignerPane : Control
{
    /// <summary>The visual being changed and how it can be.</summary>
    public static readonly DependencyProperty StateProperty = DependencyProperty.Register(
        nameof(State), typeof(DesignerContext), typeof(DesignerPane),
        new PropertyMetadata(null, (d, e) => ((DesignerPane)d).Follow((DesignerContext?)e.OldValue, (DesignerContext?)e.NewValue)));

    /// <inheritdoc cref="EditorPane.IsOpenProperty"/>
    public static readonly DependencyProperty IsOpenProperty = EditorPane.IsOpenProperty.AddOwner(
        typeof(DesignerPane), new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    /// <inheritdoc cref="EditorPane.OpenWidthProperty"/>
    public static readonly DependencyProperty OpenWidthProperty = EditorPane.OpenWidthProperty.AddOwner(typeof(DesignerPane));

    protected DesignerPane()
    {
        // The wells show whether they accept what is dragged, from the start of the drag (the events are static)
        Loaded += (_, _) =>
        {
            DragSource.DragStarted += OnDragStarted;
            DragSource.DragEnded += OnDragEnded;
        };
        Unloaded += (_, _) =>
        {
            DragSource.DragStarted -= OnDragStarted;
            DragSource.DragEnded -= OnDragEnded;
        };
    }

    public DesignerContext? State
    {
        get => (DesignerContext?)GetValue(StateProperty);
        set => SetValue(StateProperty, value);
    }

    public bool IsOpen
    {
        get => (bool)GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    public double OpenWidth
    {
        get => (double)GetValue(OpenWidthProperty);
        set => SetValue(OpenWidthProperty, value);
    }

    /// <summary>Called when the pane gets another <see cref="State"/>.</summary>
    protected virtual void OnStateChanged(DesignerContext? state)
    {
    }

    /// <summary>Called when a property of the <see cref="State"/> changed.</summary>
    protected virtual void OnStatePropertyChanged(DesignerContext state, string? property)
    {
    }

    private void Follow(DesignerContext? old, DesignerContext? state)
    {
        // Weak: a pane may be shorter-lived than the state it shows
        if (old is not null) PropertyChangedEventManager.RemoveHandler(old, OnPropertyChanged, string.Empty);
        if (state is not null) PropertyChangedEventManager.AddHandler(state, OnPropertyChanged, string.Empty);
        OnStateChanged(state);
    }

    private void OnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (State is { } state) OnStatePropertyChanged(state, e.PropertyName);
    }

    private void OnDragStarted(object? sender, DragStartedEventArgs e)
    {
        if (State is { } state) state.DraggedItem = e.Item;
    }

    private void OnDragEnded(object? sender, EventArgs e)
    {
        if (State is { } state) state.DraggedItem = null;
    }
}
