using EasyBI.Sample.Navigation;

namespace EasyBI.Sample;

/// <summary>
/// What the editors show and allow (<c>EasyBIContext.Editor</c>), one configuration for each kind of user. They are data: in client-server mode, they
/// come from the server.
/// </summary>
public static class EditorConfigurations
{
    /// <summary>The command that shows what the application receives.</summary>
    public const string Inspect = "sample.inspect";

    /// <summary>The links of the visuals' menus to other reports (Navigation folder).</summary>
    public static IReadOnlyList<ReportLink> Links { get; } =
    [
        new("details", App.Localized("LinkSalesDetails")) { Model = "sales" },
        new("products", App.Localized("LinkProducts")) { Model = "sales" },
    ];

    private static IReadOnlyList<EditorCommand> Commands { get; } =
    [
        .. Links.Select(l => l.Command),
        .. new[] { CommandPlace.Visual, CommandPlace.Field, CommandPlace.Toolbar }
            .Select(place => new EditorCommand(Inspect, App.Localized("CommandInspect")) { Place = place, Description = App.Localized("CommandInspectHint") }),
    ];

    /// <summary>The configurations, by the key of their name in the resources.</summary>
    public static IReadOnlyDictionary<string, EditorConfiguration> All { get; } = new Dictionary<string, EditorConfiguration>
    {
        ["EditorEverything"] = new() { Commands = Commands },
        // Few types and few fields, the filters folded and the texts left to others
        ["EditorSimple"] = new()
        {
            Commands = Commands,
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
            Commands = Commands,
            Panes = new() { Data = PaneState.Absent },
            CanChangeLocks = false,
            Rules = [new() { LockType = true, LockFields = true }],
        },
        ["EditorReadOnly"] = new() { Commands = Commands, IsReadOnly = true },
    };
}
