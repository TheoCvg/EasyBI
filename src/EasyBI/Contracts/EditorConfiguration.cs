using System.Text.Json.Serialization;

namespace EasyBI;

/// <summary>
/// What the editor of reports shows and lets its users do, as data: every client applies it the same way. It belongs to the application, not to
/// the report, and travels as a JSON file of its own (<see cref="ReportSerializer.SerializeEditor"/>); only the locks of the visuals are saved with
/// the report (<see cref="VisualDefinition.IsLocked"/>). Everything is optional: an empty configuration leaves the editor as it is.
/// </summary>
/// <remarks>
/// It guides the users of the editor, and is no protection: check who saves a report where it is saved, and filter confidential data in the model
/// or on the server.
/// </remarks>
public sealed record EditorConfiguration
{
    /// <summary>The panes beside the page: open, folded or absent.</summary>
    public EditorPanes Panes { get; init; } = new();

    /// <summary>The visual types the user can choose; every type by default.</summary>
    public OfferedVisualTypes VisualTypes { get; init; } = new();

    /// <summary>Whether reports are only read: the editor stays in reading mode, without the button leaving it.</summary>
    public bool IsReadOnly { get; init; }

    /// <summary>Whether the user locks and unlocks the visuals (<see cref="VisualDefinition.IsLocked"/>); true by default. False, they stay as the report has them.</summary>
    public bool CanChangeLocks { get; init; } = true;

    /// <summary>What every change of a visual must respect; the first rule that refuses one tells why.</summary>
    public IReadOnlyList<EditorRule> Rules { get; init; } = [];

    /// <summary>The commands of the application, in the menus and the bar of the editor, in their order.</summary>
    public IReadOnlyList<EditorCommand> Commands { get; init; } = [];
}

/// <summary>How a pane of the editor starts.</summary>
public enum PaneState
{
    /// <summary>Open; the user can fold it.</summary>
    Open,

    /// <summary>Folded; the user can open it.</summary>
    Collapsed,

    /// <summary>Not there.</summary>
    Absent,
}

/// <summary>The panes of the editor.</summary>
public sealed record EditorPanes
{
    /// <summary>The filters of the visual, of the page and of the report. The only pane of a reader.</summary>
    public PaneState Filters { get; init; }

    /// <summary>The type, the fields and the format of the visual.</summary>
    public PaneState Visualizations { get; init; }

    /// <summary>The fields of the models.</summary>
    public PaneState Data { get; init; }
}

/// <summary>
/// The visual types the user can choose, texts (<c>Text</c>), images (<c>Image</c>) and variables (<c>Variable</c>) included. A visual of another
/// type, already in the report, still shows and can still be changed.
/// </summary>
public sealed record OfferedVisualTypes
{
    /// <summary>The only types offered; null for all of them.</summary>
    public IReadOnlyList<VisualType>? Only { get; init; }

    /// <summary>The types not offered, even among <see cref="Only"/>.</summary>
    public IReadOnlyList<VisualType>? Except { get; init; }

    /// <summary>Whether the user can choose a type.</summary>
    public bool Includes(VisualType type) => Only?.Contains(type) != false && Except?.Contains(type) != true;
}

/// <summary>
/// What a change of a visual must respect: several restrictions can go together, with the same <see cref="Message"/>. What a rule describes is
/// refused whatever the action of the user (a type picked, a field dropped, on the page or in a pane...).
/// </summary>
public sealed record EditorRule
{
    /// <summary>The visuals concerned, as they are before the change; null for all of them.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public VisualCondition? AppliesTo { get; init; }

    /// <summary>The type of the visual cannot change, once it has fields.</summary>
    public bool LockType { get; init; }

    /// <summary>The fields of the visual cannot change (none added, removed or moved), once it has some; their settings can.</summary>
    public bool LockFields { get; init; }

    /// <summary>
    /// The most fields the wells can hold. A visual that already holds more can still be changed, but not take another one.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WellLimits? MaxFields { get; init; }

    /// <summary>What the user is told; null for a message of EasyBI.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LocalizedText? Message { get; init; }
}

/// <summary>The most fields each well of a visual can hold; null without another limit than the one of the visual type.</summary>
public sealed record WellLimits
{
    public int? Axis { get; init; }

    public int? Legend { get; init; }

    public int? Values { get; init; }

    public int? X { get; init; }

    public int? Size { get; init; }

    public int? Tooltip { get; init; }
}

/// <summary>Where a command shows.</summary>
public enum CommandPlace
{
    /// <summary>The menu of a visual, wherever it opens (a right click).</summary>
    Visual,

    /// <summary>The menu of a visual opened on one of its elements: a bar, a row...</summary>
    Element,

    /// <summary>The menu of a field in a well of the visual being edited.</summary>
    Field,

    /// <summary>The bar above the page.</summary>
    Toolbar,
}

/// <summary>
/// A command of the application in the editor. Picked, the application receives its id and what the user points at
/// (<see cref="PickedCommand"/>): what it does is up to it.
/// </summary>
/// <param name="Id">What tells the command from the others. A command that shows in two places is there twice, with the same id.</param>
/// <param name="Caption">What the user reads.</param>
public sealed record EditorCommand(string Id, LocalizedText Caption)
{
    /// <summary>Where the command shows; the menu of the visuals by default.</summary>
    public CommandPlace Place { get; init; }

    /// <summary>Longer explanation (tooltip); null for none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LocalizedText? Description { get; init; }

    /// <summary>
    /// The visuals the command is for (their types, their number of fields...); null for all of them. In the bar, it is the visual selected on the page.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public VisualCondition? AppliesTo { get; init; }

    /// <summary>The name of the model of the visuals the command is for; null for any.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Model { get; init; }

    /// <summary>Whether the command only shows while the report is edited: a reader does not have it.</summary>
    public bool EditingOnly { get; init; }

    /// <summary>Whether the command can be picked for a visual; null when there is none.</summary>
    public bool IsFor(VisualDefinition? visual) =>
        AppliesTo is null && Model is null || visual is not null && AppliesTo?.Matches(visual) != false && (Model is null || Model == visual.Model);
}

/// <summary>
/// A command the user picked (<see cref="EditorCommand"/>), with what it is about. It is data only, and travels as JSON (<see cref="DataSerializer"/>).
/// </summary>
/// <param name="Id">The id of the command.</param>
/// <param name="Place">Where it was picked.</param>
public sealed record PickedCommand(string Id, CommandPlace Place)
{
    /// <summary>
    /// The visual, the element under the pointer and everything that restricts its data. From the bar, the visual selected on the page; null without one.
    /// </summary>
    public InteractionContext? Interaction { get; init; }

    /// <summary>The name of the field, in the model of the visual, whose menu was open; null for the other places.</summary>
    public string? Field { get; init; }
}
