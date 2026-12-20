using System.Collections.ObjectModel;

namespace EasyBI.Wpf.Designer;

/// <summary>A control whose end user changes visuals, with rules: what a <see cref="DesignerRuleBehavior"/> attaches to.</summary>
public interface IDesignerRules
{
    /// <summary>The rules every change of a visual must pass (see <see cref="DesignerContext.Rules"/>).</summary>
    ObservableCollection<Func<VisualChange, string?>> Rules { get; }
}
