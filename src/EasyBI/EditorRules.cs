using EasyBI.Resources;

namespace EasyBI;

/// <summary>What an <see cref="EditorConfiguration"/> lets the user do, computed the same way for every client.</summary>
public static class EditorRules
{
    /// <summary>
    /// Why a configuration refuses a change of a visual, for the user: the visual is locked, a rule says so, or its new type is not offered.
    /// Null when it accepts it. A change of the lock itself is not refused here (<see cref="EditorConfiguration.CanChangeLocks"/>).
    /// </summary>
    /// <param name="editor">The configuration; null for none, a locked visual staying locked.</param>
    /// <param name="change">The visual before and after.</param>
    /// <param name="types">The visual types of the application, for the names of the wells; EasyBI's when null.</param>
    public static string? Refusal(this EditorConfiguration? editor, VisualChange change, VisualTypeCatalog? types = null)
    {
        if (change.After.IsLocked && LockRefusal(change.Before) is { } locked && change.Changes(v => v)) return locked;
        if (editor is null) return null;
        foreach (var rule in editor.Rules)
            if (Refusal(rule, change, types) is { } refusal) return rule.Message?.ToString() ?? refusal;
        return change.Before.Type != change.After.Type && !editor.VisualTypes.Includes(change.After.Type) ? Strings.VisualTypeNotOffered : null;
    }

    /// <summary>Why a visual cannot be changed, moved or removed: it is locked (<see cref="VisualDefinition.IsLocked"/>). Null when it is not.</summary>
    public static string? LockRefusal(VisualDefinition? visual) => visual?.IsLocked == true ? Strings.VisualIsLocked : null;

    private static string? Refusal(EditorRule rule, VisualChange change, VisualTypeCatalog? types)
    {
        var applied = rule.AppliesTo?.Matches(change.Before) != false;
        // A visual without fields is being made: there is nothing to lock yet
        var isMade = change.HadFields;
        if (applied && isMade && rule.LockType && change.Before.Type != change.After.Type) return Strings.VisualTypeIsLocked;
        if (applied && isMade && rule.LockFields && change.FieldsChanged) return Strings.VisualFieldsAreLocked;
        // Becoming one of the visuals concerned, it has to respect the limits too
        if (rule.MaxFields is not { } limits || !applied && rule.AppliesTo?.Matches(change.After) != true) return null;
        var definition = (types ?? VisualTypeCatalog.Default).Get(change.After.Type);
        return Check(limits.Axis, v => v.Axis.Count, definition.Axis, Strings.WellAxis)
            ?? Check(limits.Legend, v => v.Legend is null ? 0 : 1, definition.Legend, Strings.WellLegend)
            ?? Check(limits.Values, v => v.Values.Count, definition.Values, Strings.WellValues)
            ?? Check(limits.X, v => v.X is null ? 0 : 1, definition.X, Strings.WellX)
            ?? Check(limits.Size, v => v.Size is null ? 0 : 1, definition.Size, Strings.WellSize)
            ?? Check(limits.Tooltip, v => v.Tooltip?.Values.Count ?? 0, null, Strings.WellTooltips);

        string? Check(int? max, Func<VisualDefinition, int> count, VisualWell? well, string name)
        {
            // Over the limit before the change, the visual can still be changed: only not take more
            if (max is not { } most || count(change.After) <= most || applied && count(change.After) <= count(change.Before)) return null;
            var caption = well?.Caption?.ToString() ?? name;
            return most switch
            {
                <= 0 => Strings.Format(Strings.WellTakesNoField, caption),
                1 => Strings.Format(Strings.ValidationWellSingle, caption),
                _ => Strings.Format(Strings.ValidationWellMaximum, caption, most),
            };
        }
    }

    /// <summary>
    /// A new visual with a type the configuration offers: the visual itself, or the first type of the gallery that can show its fields. Null when none can.
    /// </summary>
    public static VisualDefinition? WithOfferedType(this EditorConfiguration? editor, VisualDefinition visual, VisualTypeCatalog? types = null)
    {
        if (editor?.VisualTypes.Includes(visual.Type) != false) return visual;
        if (visual.Type.IsContent()) return null;
        return Offered(editor, types).Select(d => visual with { Type = d.Type }).FirstOrDefault(v => VisualValidator.Validate(v, types) is null);
    }

    /// <summary>The types of the gallery (<see cref="VisualTypeDefinition.Group"/>) the configuration offers, in their order.</summary>
    public static IEnumerable<VisualTypeDefinition> Offered(this EditorConfiguration? editor, VisualTypeCatalog? types = null) =>
        (types ?? VisualTypeCatalog.Default).Definitions.Where(d => d.Group is not null && editor?.VisualTypes.Includes(d.Type) != false);

    /// <summary>
    /// The commands of a menu or of the bar, in their order. The menu of a visual has those of the visuals and, on an element, those of the
    /// elements too; the bar has all of its own, picked or not according to the visual selected (<see cref="EditorCommand.IsFor"/>).
    /// A reader selects none: the bar then only has the commands that need no visual.
    /// </summary>
    /// <param name="editor">The configuration; null for none.</param>
    /// <param name="place">Where the menu opens: <see cref="CommandPlace.Element"/> on an element of a visual.</param>
    /// <param name="visual">The visual of the menu.</param>
    /// <param name="isReading">Whether the report is only read.</param>
    public static IEnumerable<EditorCommand> CommandsFor(this EditorConfiguration? editor, CommandPlace place, VisualDefinition? visual, bool isReading) =>
        editor is null ? [] : editor.Commands.Where(c =>
            (c.Place == place || place == CommandPlace.Element && c.Place == CommandPlace.Visual)
            && !(isReading && c.EditingOnly)
            && (place == CommandPlace.Toolbar && !isReading || c.IsFor(visual)));
}
