using System.Text.Json;

namespace EasyBI.Tests;

/// <summary>What the configuration of an editor lets the user do, whatever draws the editor.</summary>
public class EditorConfigurationTests
{
    internal static EditorConfiguration Full => new()
    {
        Panes = new() { Filters = PaneState.Collapsed, Data = PaneState.Absent },
        VisualTypes = new() { Only = [VisualType.Bar, VisualType.Line], Except = [new("acme.treemap")] },
        IsReadOnly = true,
        CanChangeLocks = false,
        Rules =
        [
            new() { LockType = true, LockFields = true, AppliesTo = VisualCondition.OfType(VisualType.Table), Message = new("No", ("fr", "Non")) },
            new() { MaxFields = new() { Axis = 1, Legend = 1, Values = 3, X = 1, Size = 0, Tooltip = 2 } },
        ],
        Commands =
        [
            new("details", new LocalizedText("Details", ("fr", "Détails"))) { Place = CommandPlace.Element, AppliesTo = VisualCondition.Cartesian, Model = "sales" },
            new("export", "Export") { Place = CommandPlace.Toolbar, Description = "To a file", EditingOnly = true },
        ],
    };

    private static readonly VisualDefinition Bars = new() { Model = "sales", Type = VisualType.Bar, Axis = [new("Region")], Values = [new("Amount")] };

    private static string? Refusal(EditorConfiguration? editor, VisualDefinition before, VisualDefinition after) => editor.Refusal(new(before, after));

    [Fact]
    public void A_configuration_reads_as_it_was_written()
    {
        var json = ReportSerializer.SerializeEditor(Full);

        Assert.StartsWith("""{"schema":"easybi-editor/v1",""", string.Concat(json.Where(c => !char.IsWhiteSpace(c))));
        Assert.Equal(json, ReportSerializer.SerializeEditor(ReportSerializer.DeserializeEditor(json)));
        Assert.Equal("Détails", ReportSerializer.DeserializeEditor(json).Commands[0].Caption.Translations["fr"]);
    }

    [Fact]
    public void What_a_configuration_does_not_say_is_as_without_one()
    {
        var editor = ReportSerializer.DeserializeEditor("""{"schema":"easybi-editor/v1","panes":null,"visualTypes":null,"rules":null,"commands":[{"id":"export"}]}""");

        Assert.Equal(new EditorPanes(), editor.Panes);
        Assert.True(editor.VisualTypes.Includes(VisualType.Bar));
        Assert.True(editor.CanChangeLocks);
        Assert.False(editor.IsReadOnly);
        Assert.Empty(editor.Rules);
        Assert.Equal("export", editor.Commands.Single().Caption.Default);
        Assert.Equal(CommandPlace.Visual, editor.Commands.Single().Place);
    }

    [Fact]
    public void Another_schema_or_a_command_without_id_is_refused()
    {
        Assert.Throws<NotSupportedException>(() => ReportSerializer.DeserializeEditor("""{"schema":"easybi/v2"}"""));
        Assert.Throws<JsonException>(() => ReportSerializer.DeserializeEditor("""{"schema":"easybi-editor/v1","commands":[{"caption":"Export"}]}"""));
    }

    [Fact]
    public void Types_are_offered_by_a_list_of_them_or_by_what_it_leaves_out()
    {
        Assert.True(new OfferedVisualTypes().Includes(VisualType.Pie));
        Assert.False(new OfferedVisualTypes { Only = [VisualType.Bar] }.Includes(VisualType.Pie));
        Assert.False(new OfferedVisualTypes { Except = [VisualType.Pie] }.Includes(VisualType.Pie));
        Assert.False(new OfferedVisualTypes { Only = [VisualType.Pie], Except = [VisualType.Pie] }.Includes(VisualType.Pie));
        Assert.Equal([VisualType.Bar, VisualType.Line], Full.Offered().Select(d => d.Type));
        Assert.DoesNotContain(((EditorConfiguration?)null).Offered(), d => d.Type == VisualType.Text);
    }

    [Fact]
    public void A_visual_of_a_type_not_offered_changes_but_none_becomes_of_it()
    {
        var editor = new EditorConfiguration { VisualTypes = new() { Except = [VisualType.Pie] } };
        var pie = Bars with { Type = VisualType.Pie };

        Assert.Null(Refusal(editor, pie, pie with { Title = "Sales" }));
        Assert.Null(Refusal(editor, pie, Bars with { Id = pie.Id }));
        Assert.NotNull(Refusal(editor, Bars, pie));
        Assert.Null(Refusal(null, Bars, pie));
    }

    [Fact]
    public void A_new_visual_takes_a_type_offered_that_shows_its_fields()
    {
        var editor = new EditorConfiguration { VisualTypes = new() { Only = [VisualType.Kpi, VisualType.Table] } };

        Assert.Equal(VisualType.Table, editor.WithOfferedType(Bars)?.Type);
        Assert.Equal(VisualType.Kpi, editor.WithOfferedType(Bars with { Axis = [] })?.Type);
        Assert.Null(new EditorConfiguration { VisualTypes = new() { Only = [VisualType.Kpi] } }.WithOfferedType(Bars));
        Assert.Null(editor.WithOfferedType(new() { Type = VisualType.Text }));
        Assert.Same(Bars, ((EditorConfiguration?)null).WithOfferedType(Bars));
    }

    [Fact]
    public void The_type_or_the_fields_can_be_locked_the_settings_staying_free()
    {
        var type = new EditorConfiguration { Rules = [new() { LockType = true }] };
        var fields = new EditorConfiguration { Rules = [new() { LockFields = true, Message = "Ask the finance team" }] };

        Assert.NotNull(Refusal(type, Bars, Bars with { Type = VisualType.Line }));
        Assert.Null(Refusal(type, Bars, Bars with { Values = [] }));
        Assert.Equal("Ask the finance team", Refusal(fields, Bars, Bars with { Values = [] }));
        Assert.Null(Refusal(fields, Bars, Bars with { Type = VisualType.Line, Title = "Sales", Values = [new("Amount", Aggregation.Average)] }));
    }

    [Fact]
    public void A_visual_without_fields_yet_takes_its_type_and_its_fields_whatever_is_locked()
    {
        var editor = new EditorConfiguration { Rules = [new() { LockType = true, LockFields = true }] };
        var empty = Bars with { Axis = [], Values = [] };

        Assert.Null(Refusal(editor, empty, empty with { Type = VisualType.Line }));
        Assert.Null(Refusal(editor, empty, Bars));
        Assert.NotNull(Refusal(editor, Bars, empty));
    }

    [Fact]
    public void Why_a_visual_stays_as_it_is_is_said_before_any_change()
    {
        Assert.NotNull(EditorRules.LockRefusal(Bars with { IsLocked = true }));
        Assert.Null(EditorRules.LockRefusal(Bars));
        Assert.Null(EditorRules.LockRefusal(null));
    }

    [Fact]
    public void A_rule_can_be_for_some_visuals_only()
    {
        var editor = new EditorConfiguration { Rules = [new() { LockType = true, AppliesTo = VisualCondition.OfType(VisualType.Line) }] };

        Assert.Null(Refusal(editor, Bars, Bars with { Type = VisualType.Line }));
        Assert.NotNull(Refusal(editor, Bars with { Type = VisualType.Line }, Bars));
    }

    [Fact]
    public void A_well_over_its_limit_takes_no_more_but_the_visual_still_changes()
    {
        var editor = new EditorConfiguration { Rules = [new() { MaxFields = new() { Values = 2 } }] };
        VisualDefinition With(int count) => Bars with { Values = [.. Enumerable.Range(0, count).Select(i => new MeasureRef("M" + i))] };

        Assert.Null(Refusal(editor, With(1), With(2)));
        Assert.Contains("2", Refusal(editor, With(2), With(3)));
        Assert.Null(Refusal(editor, With(4), With(4) with { Title = "Sales" }));
        Assert.Null(Refusal(editor, With(4), With(3)));
        Assert.NotNull(Refusal(editor, With(4), With(5)));
    }

    [Fact]
    public void A_visual_becoming_one_a_limit_is_for_has_to_respect_it()
    {
        var editor = new EditorConfiguration { Rules = [new() { MaxFields = new() { Axis = 0 }, AppliesTo = VisualCondition.OfType(VisualType.Line) }] };

        Assert.NotNull(Refusal(editor, Bars, Bars with { Type = VisualType.Line }));
        Assert.Null(Refusal(editor, Bars, Bars with { Type = VisualType.Area }));
    }

    [Fact]
    public void A_locked_visual_refuses_everything_but_being_unlocked_even_without_a_configuration()
    {
        var locked = Bars with { IsLocked = true };

        Assert.NotNull(Refusal(null, locked, locked with { Title = "Sales" }));
        Assert.NotNull(Refusal(new(), locked, locked with { Title = "Sales" }));
        Assert.Null(Refusal(null, locked, locked with { }));
        Assert.Null(Refusal(null, locked, Bars));
        Assert.Null(Refusal(null, Bars, locked));
    }

    [Fact]
    public void The_lock_is_saved_with_the_visual_and_only_when_there_is_one()
    {
        ReportDefinition Report(bool isLocked) => new() { Pages = [new() { Visuals = [Bars with { IsLocked = isLocked }] }] };

        Assert.DoesNotContain("isLocked", ReportSerializer.Serialize(Report(false)));
        Assert.True(ReportSerializer.Deserialize(ReportSerializer.Serialize(Report(true))).Visuals[0].IsLocked);
    }

    [Fact]
    public void A_page_with_a_locked_visual_is_not_removed_and_its_copy_is_free()
    {
        var page = new ReportPage { Visuals = [Bars with { IsLocked = true }] };
        var other = new ReportPage();
        var report = new ReportDefinition { Pages = [page, other] };

        Assert.False(ReportPages.CanRemove(report, page.Id));
        Assert.True(ReportPages.CanRemove(report, other.Id));
        Assert.False(ReportPages.CanRemove(new() { Pages = [other] }, other.Id));
        Assert.False(ReportPages.Copy(page, "Copy").Visuals[0].IsLocked);
    }

    [Fact]
    public void A_visual_pasted_is_not_locked()
    {
        var copied = VisualTransfer.Copy([Bars with { IsLocked = true }], new MeasureContext());

        Assert.False(VisualTransfer.Paste(copied, new MeasureContext(), _ => true).Single().Visual.IsLocked);
    }

    [Fact]
    public void Commands_show_where_they_are_for()
    {
        var editor = new EditorConfiguration
        {
            Commands =
            [
                new("element", "Element") { Place = CommandPlace.Element },
                new("visual", "Visual"),
                new("lines", "Lines") { AppliesTo = VisualCondition.OfType(VisualType.Line) },
                new("stock", "Stock") { Model = "stock" },
                new("edit", "Edit") { EditingOnly = true },
                new("field", "Field") { Place = CommandPlace.Field },
                new("bar", "Bar") { Place = CommandPlace.Toolbar, AppliesTo = VisualCondition.OfType(VisualType.Line) },
            ],
        };
        string[] Ids(CommandPlace place, bool isReading = false) => [.. editor.CommandsFor(place, Bars, isReading).Select(c => c.Id)];

        Assert.Equal(["visual", "edit"], Ids(CommandPlace.Visual));
        Assert.Equal(["element", "visual"], Ids(CommandPlace.Element, isReading: true));
        Assert.Equal(["field"], Ids(CommandPlace.Field));
        Assert.Equal(["bar"], Ids(CommandPlace.Toolbar));
        // A reader selects no visual
        Assert.Empty(editor.CommandsFor(CommandPlace.Toolbar, null, isReading: true));
        Assert.False(editor.Commands[6].IsFor(Bars));
        Assert.False(editor.Commands[6].IsFor(null));
        Assert.True(editor.Commands[1].IsFor(null));
        Assert.Empty(((EditorConfiguration?)null).CommandsFor(CommandPlace.Visual, Bars, false));
    }

    [Fact]
    public void A_picked_command_travels_with_what_it_is_about()
    {
        var picked = DataSerializer.DeserializeCommand(DataSerializer.Serialize(
            new PickedCommand("details", CommandPlace.Element) { Interaction = new(Bars) { Element = new([new("Region")], ["North"]) } }));

        Assert.Equal(("details", CommandPlace.Element), (picked.Id, picked.Place));
        Assert.Equal("North", picked.Interaction!.ElementFilters.Single().Values.Single());
        Assert.Null(picked.Field);
    }
}
