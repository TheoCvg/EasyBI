namespace EasyBI.Sample;

/// <summary>
/// Configurations of the editors to try (EasyBIContext.Editor). They are data: an application could read them from files
/// (<see cref="ReportSerializer.DeserializeEditor"/>), one for each role of its users.
/// </summary>
internal static class EditorConfigurations
{
    /// <summary>The configurations, by the key of their name in the resources; each one has <paramref name="commands"/>.</summary>
    public static IReadOnlyDictionary<string, EditorConfiguration> All(IReadOnlyList<EditorCommand> commands) => new Dictionary<string, EditorConfiguration>
    {
        ["EditorEverything"] = new() { Commands = commands },
        // Few types and few fields, the filters folded and the texts left to others
        ["EditorSimple"] = new()
        {
            Commands = commands,
            Panes = new() { Filters = PaneState.Collapsed },
            VisualTypes = new() { Only = [VisualType.Bar, VisualType.Line, VisualType.Kpi, VisualType.Table] },
            Rules =
            [
                new() { MaxFields = new() { Values = 2 }, Message = App.Localized("RuleTwoMeasures") },
            ],
        },
        // The look of the visuals changes, not what they say
        ["EditorLook"] = new()
        {
            Commands = commands,
            Panes = new() { Data = PaneState.Absent },
            CanChangeLocks = false,
            Rules = [new() { LockType = true, LockFields = true }],
        },
        ["EditorReadOnly"] = new() { Commands = commands, IsReadOnly = true },
    };

    /// <summary>The same command in each place, which shows what the application receives.</summary>
    public static IEnumerable<EditorCommand> Inspect =>
        new[] { CommandPlace.Visual, CommandPlace.Field, CommandPlace.Toolbar }
            .Select(place => new EditorCommand("sample.inspect", App.Localized("CommandInspect")) { Place = place, Description = App.Localized("CommandInspectHint") });
}
