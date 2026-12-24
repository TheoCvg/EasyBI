using System.ComponentModel;
using System.Windows;
using EasyBI.Wpf.Resources;

namespace EasyBI.Wpf.Designer;

// The menu of a field in a well, as Power BI's: what is changed most often, without going through the properties panel
public sealed partial class DesignerContext
{
    /// <summary>
    /// Raised while the menu of a field is built, before it opens: the application adds its own entries, or removes EasyBI's
    /// (<see cref="FieldMenuIds"/>).
    /// </summary>
    public event EventHandler<FieldMenuEventArgs>? FieldMenuBuilding;

    /// <summary>
    /// The menu of a field of the wells, as it is now: remove, rename for this visual, move within its well, then its aggregation, its
    /// calculation over time, its granularity, its hierarchy and its sort when it has them, its other settings, and the commands of the application (<see cref="EditorConfiguration.Commands"/>).
    /// </summary>
    public IReadOnlyList<FieldMenuItem> FieldMenu(ShelfItem chip)
    {
        var items = new List<FieldMenuItem>
        {
            new(FieldMenuIds.Remove, () => Strings.FieldMenuRemove, () => Remove(chip), isEnabled: RemoveRefusal(chip) is null),
            // A hierarchy shows the names of its levels: a name would only be the one of the level it opens on
            new(FieldMenuIds.Rename, () => Strings.FieldMenuRename, () => chip.IsRenaming = true, isEnabled: !chip.IsExplored),
        };
        if (MoveMenu(chip) is { } move) items.Add(move);

        var settings = new List<FieldMenuItem>();
        if (chip.HasAggregation)
        {
            settings.AddRange(chip.AggregationOptions.Select(o => new FieldMenuItem(FieldMenuIds.AggregationPrefix + o.Value.Id, () => o.Label,
                () => chip.Aggregation = o.Value, isChecked: o.Value == chip.Aggregation)));
        }
        if (chip.IsValue)
        {
            chip.ShowAsCatalog = Context.ShowAs;
            settings.Add(new(FieldMenuIds.ShowAs, () => Strings.PropertyShowAs, items:
                [.. chip.ShowAsOptions.Select(o => new FieldMenuItem(o.Value ?? "none", () => o.Label, () => chip.ShowAs = o.Value, o.Value == chip.ShowAs))]));
            settings.Add(TimeMenu(chip));
        }
        if (chip.HasGrain)
        {
            settings.Add(new(FieldMenuIds.Grain, () => Strings.PropertyGrain, items:
                [.. ShelfItem.GrainOptions.Select(o => new FieldMenuItem(o.Value.ToString(), () => o.Label, () => chip.Grain = o.Value, o.Value == chip.Grain))]));
        }
        if (chip.HasHierarchies)
        {
            settings.Add(new(FieldMenuIds.Hierarchy, () => Strings.PropertyHierarchy, items:
                [.. chip.HierarchyOptions.Select(o => new FieldMenuItem(o.Value ?? "", () => o.Label, () => chip.Hierarchy = o.Value, o.Value == chip.Hierarchy))]));
        }
        if (chip.CanSort)
        {
            settings.Add(new(FieldMenuIds.Sort, () => Strings.Sort, items:
                [.. ShelfItem.SortOptions.Select(o => new FieldMenuItem(o.Value?.ToString() ?? "", () => o.Label, () => chip.SortDirection = o.Value, o.Value == chip.SortDirection))]));
        }
        if (settings.Count > 0) items.AddRange([FieldMenuItem.Separator, .. settings]);

        items.AddRange([FieldMenuItem.Separator, new(FieldMenuIds.Settings, () => Strings.FieldMenuSettings, () => SelectedItem = chip)]);
        var commands = Context.Editor.CommandsFor(CommandPlace.Field, Visual, isReading: false).ToArray();
        if (commands.Length > 0)
            items.AddRange([FieldMenuItem.Separator, .. commands.Select(c => new FieldMenuItem(c.Id, c.Caption.ToString, () => Pick(c, chip)))]);
        FieldMenuBuilding?.Invoke(this, new FieldMenuEventArgs(this, chip, items));
        return items;
    }

    /// <summary>The editor showing the wells, and what its user points at in the visual, for the commands of the application; null without an editor.</summary>
    internal (FrameworkElement Editor, Func<InteractionContext?> Interaction)? Host { get; set; }

    private void Pick(EditorCommand command, ShelfItem chip) => Context.Pick(new PickedCommand(command.Id, CommandPlace.Field)
    {
        Interaction = Host?.Interaction() ?? (Visual is { } visual ? InteractionContext.Create(visual, null, null, variables: Context.Variables) : null),
        Field = chip.Field.Name,
    }, Host?.Editor);

    // Up, down, to the top, to the bottom of its well; none when it is alone there
    private FieldMenuItem? MoveMenu(ShelfItem chip)
    {
        var items = Items(chip.Shelf);
        var index = items.IndexOf(chip);
        if (index < 0 || items.Count < 2) return null;
        var last = items.Count - 1;
        FieldMenuItem To(string id, Func<string> header, int place) =>
            // Drop indexes count the chip at its place before the move
            new(id, header, () => Drop(chip, chip.Shelf, place > index ? place + 1 : place), isEnabled: place != index);
        return new(FieldMenuIds.Move, () => Strings.FieldMenuMove, items:
        [
            To("up", () => Strings.FieldMenuMoveUp, Math.Max(0, index - 1)),
            To("down", () => Strings.FieldMenuMoveDown, Math.Min(last, index + 1)),
            To("top", () => Strings.FieldMenuMoveTop, 0),
            To("bottom", () => Strings.FieldMenuMoveBottom, last),
        ]);
    }

    // No calculation, an accumulation, or a comparison with a period shown as one of the presentations; the details (how far back,
    // the periods and presentations of the report) stay in the properties panel
    private FieldMenuItem TimeMenu(ShelfItem chip)
    {
        var time = Context.ReportTime;
        var comparisons = Context.Comparisons;
        var current = chip.Time;
        string PeriodCaption(ComparisonPeriod p) => comparisons.Periods.FirstOrDefault(r => r.Id == p.Id)?.Caption ?? p.Caption.ToString();
        string OutputCaption(ComparisonOutput o) => comparisons.Outputs.FirstOrDefault(r => r.Id == o.Id)?.Caption ?? o.Caption.ToString();
        return new(FieldMenuIds.Time, () => Strings.PropertyTime, items:
        [
            new("none", () => Strings.FieldMenuNoTime, () => chip.Time = null, current is null),
            .. time.Accumulations.Select(a => new FieldMenuItem("accumulation:" + a.Id, a.Caption.ToString,
                () => chip.Time = new MeasureTime { Accumulation = a.Id }, current is { Accumulation: var id, Period: null } && id == a.Id)),
            .. time.Periods.Select(p => new FieldMenuItem("period:" + p.Id, () => PeriodCaption(p), items:
            [
                // What the menu does not show (how far back, an accumulation added up before comparing) is kept
                .. time.Outputs.Select(o => new FieldMenuItem(o.Id, () => OutputCaption(o),
                    () => chip.Time = current?.Period == p.Id
                        ? current with { Show = o.Id }
                        : new MeasureTime { Accumulation = current?.Accumulation, Period = p.Id, Show = o.Id },
                    current is not null && current.Period == p.Id && current.Show == o.Id)),
            ])),
        ]);
    }
}
