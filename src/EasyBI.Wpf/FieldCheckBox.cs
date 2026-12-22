using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using EasyBI.Wpf.Designer;

namespace EasyBI.Wpf;

/// <summary>
/// The box of a field (its data context) in a <see cref="FieldList"/>: checked when the visual of the <see cref="State"/> shows it. Clicked, it asks for the
/// change and shows what comes of it: a refused one leaves it as it is.
/// </summary>
internal sealed class FieldCheckBox : CheckBox
{
    public static readonly DependencyProperty StateProperty = DependencyProperty.Register(
        nameof(State), typeof(DesignerContext), typeof(FieldCheckBox),
        new PropertyMetadata(null, (d, e) => ((FieldCheckBox)d).Follow((DesignerContext?)e.OldValue, (DesignerContext?)e.NewValue)));

    public FieldCheckBox()
    {
        Visibility = Visibility.Collapsed;
        // A control library styles check boxes, not this one
        SetResourceReference(StyleProperty, typeof(CheckBox));
        DataContextChanged += (_, _) => Sync();
    }

    public DesignerContext? State
    {
        get => (DesignerContext?)GetValue(StateProperty);
        set => SetValue(StateProperty, value);
    }

    // Called by a click, the space bar and UI Automation alike
    protected override void OnToggle()
    {
        if (DataContext is { } field) State?.Toggle(field);
        Sync();
    }

    private void Follow(DesignerContext? old, DesignerContext? state)
    {
        // Weak: the list may be shorter-lived than the visual being changed
        if (old is not null) PropertyChangedEventManager.RemoveHandler(old, OnStateChanged, string.Empty);
        if (state is not null) PropertyChangedEventManager.AddHandler(state, OnStateChanged, string.Empty);
        Visibility = state is null ? Visibility.Collapsed : Visibility.Visible;
        Sync();
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DesignerContext.Visual) or nameof(DesignerContext.SelectedModel)) Sync();
    }

    private void Sync() => IsChecked = DataContext is { } field && State?.IsUsed(field) == true;
}
