using System.Windows;
using System.Windows.Threading;
using EasyBI.Wpf.Designer;

namespace EasyBI.Wpf.Editor;

/// <summary>
/// The pane of the data: the fields of the models (a <see cref="FieldList"/>), dragged onto the wells, the filters or the page. Double-clicking
/// one puts it in the visual being changed, or starts a new one.
/// </summary>
/// <remarks>Its <see cref="DataPaneSlots"/> take the <see cref="DesignerPane.State"/> as data context.</remarks>
public class DataPane : DesignerPane
{
    /// <summary>
    /// The model whose fields are listed (two-way). It follows the visual being changed; the user lists those of another without changing the
    /// visual, unless it has no field yet: it then takes them from there.
    /// </summary>
    public static readonly DependencyProperty SelectedModelProperty = DependencyProperty.Register(
        nameof(SelectedModel), typeof(ISemanticModel), typeof(DataPane),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((DataPane)d).UseListedModel()));

    static DataPane() =>
        DefaultStyleKeyProperty.OverrideMetadata(typeof(DataPane), new FrameworkPropertyMetadata(typeof(DataPane)));

    public ISemanticModel? SelectedModel
    {
        get => (ISemanticModel?)GetValue(SelectedModelProperty);
        set => SetValue(SelectedModelProperty, value);
    }

    private string? _visualId;

    protected override void OnStateChanged(DesignerContext? state) => SetCurrentValue(SelectedModelProperty, state?.SelectedModel);

    protected override void OnStatePropertyChanged(DesignerContext state, string? property)
    {
        if (property == nameof(DesignerContext.SelectedModel)) SetCurrentValue(SelectedModelProperty, state.SelectedModel);
        if (property != nameof(DesignerContext.Visual)) return;
        var isOther = state.Visual?.Id != _visualId;
        _visualId = state.Visual?.Id;
        if (state.SelectedModel == SelectedModel) return;
        // Another visual: the list comes back to its model (selecting one does not change it)
        if (isOther && (state.HasFields || state.HasVisual)) SetCurrentValue(SelectedModelProperty, state.SelectedModel);
        // None yet, or one whose fields were all removed: it takes those of the model listed (once the change under way is complete)
        else if (!state.HasFields) Dispatcher.InvokeAsync(UseListedModel, DispatcherPriority.Send);
    }

    private void UseListedModel()
    {
        if (State is { HasFields: false } state && SelectedModel is { } model && state.SelectedModel != model) state.SelectedModel = model;
    }
}

/// <summary>Names of the <see cref="Slot"/>s of a <see cref="DataPane"/>. Their content takes the <see cref="DesignerContext"/> as data context.</summary>
public static class DataPaneSlots
{
    /// <summary>The field list (vertical: before is above it, after below it).</summary>
    public const string Fields = "DataPane.Fields";
}
