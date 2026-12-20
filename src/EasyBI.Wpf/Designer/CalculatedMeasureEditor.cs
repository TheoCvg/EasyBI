using EasyBI.Wpf.Resources;

namespace EasyBI.Wpf.Designer;

/// <summary>
/// Creates or changes one of the report's calculated measures, or redefines a measure of the model in the report: a
/// name, a formula typed with the fields' captions (<c>[Marge] / [Chiffre d'affaires]</c>,
/// <c>SUM([CA]; [Région] = "Nord")</c>) and a format. The formula is checked as it is typed, and a valid one shows
/// its total as a preview. One preview query runs at a time and is never cancelled: when it ends, the latest formula
/// is computed if it changed meanwhile, so typing skips intermediate formulas instead of cancelling a query per key.
/// <para>
/// It also helps typing: <see cref="Tabs"/> of functions, measures and dimensions to search and insert, the
/// <see cref="OperatorGroups"/>, <see cref="Suggestions"/> of what can be written where the caret is (the values of
/// a dimension after <c>[Région] =</c>...), the function at the caret (<see cref="CurrentCall"/>) and where the
/// formula's problem is written (<see cref="Problem"/>).
/// </para>
/// <para>
/// The same editor writes the report's variables (<see cref="ForVariable"/>): a name and a formula
/// (<c>10 BETWEEN 3 AND 25</c>, <c>SELECT TOP [@N] [Client] ORDER BY [CA] DESC</c>, see <see cref="VariableFormula"/>),
/// previewed as its value or the values of its set.
/// </para>
/// <para>
/// And the columns of the report computed by a formula (<see cref="ForColumn"/>), read row by row over the other columns
/// (<c>[Prix] * [Quantité]</c>, see <see cref="ColumnFormula"/>), previewed as their first values.
/// </para>
/// </summary>
public sealed class CalculatedMeasureEditor : ObservableObject
{
    private readonly EasyBIContext _context;
    private readonly string _name;
    // The model's measure being redefined, null for a calculated measure of the report
    private readonly FieldDescriptor? _declared;
    // The report's other measures of the model, which the formula may use
    private readonly IReadOnlyList<CalculatedMeasure> _others;
    private string _caption;
    private string _formula;
    private Option<string?> _format;
    private string? _error;
    private string? _preview;
    // The formula the preview is about, and the last one computed with its total (or the error of its query)
    private string? _wanted;
    private string? _computed;
    private object? _total;
    private string? _failure;
    private bool _previewing;
    private FormulaProblem? _problem;
    private readonly IReadOnlyList<FormulaItem> _items;
    private string _search = "";
    private IReadOnlyList<FormulaItem> _catalog;
    private FormulaItem? _selectedItem;
    private FormulaCatalogTab _selectedTab;
    // The values of the dimensions compared in the formula, loaded once
    private readonly Dictionary<string, IReadOnlyList<FormulaItem>> _values = [];
    private int _caretIndex;
    private FormulaCall? _currentCall;
    private FormulaCompletion? _completion;
    private IReadOnlyList<FormulaItem> _suggestions = [];
    // The variable edited, as it was
    private readonly ReportVariable? _variable;
    // The column edited, as it was or new
    private readonly ReportColumn? _column;

    /// <summary>
    /// Edits <c>measure</c>, or a new measure of <c>model</c> when it is null. A measure named like a measure of the
    /// model (see <see cref="MeasureContext.Definition"/>) redefines it.
    /// </summary>
    public CalculatedMeasureEditor(EasyBIContext context, ISemanticModel model, CalculatedMeasure? measure = null)
        : this(context, model, measure, null, null)
    {
    }

    /// <summary>Edits a variable of the report (see <see cref="VariableFormula"/>), or a new one over <paramref name="model"/> when it is null.</summary>
    public static CalculatedMeasureEditor ForVariable(EasyBIContext context, ISemanticModel model, ReportVariable? variable = null) =>
        new(context, model, null, variable, null, isVariable: true);

    /// <summary>Edits a column of the report computed by a formula (see <see cref="ColumnFormula"/>), or a new one over <paramref name="model"/> when it is null.</summary>
    public static CalculatedMeasureEditor ForColumn(EasyBIContext context, ISemanticModel model, ReportColumn? column = null) =>
        new(context, model, null, null, column ?? new() { Name = ColumnContext.NewName(), Model = model.Metadata.Name, Formula = "" }, isNew: column is null);

    private CalculatedMeasureEditor(EasyBIContext context, ISemanticModel model, CalculatedMeasure? measure, ReportVariable? variable, ReportColumn? column,
        bool isVariable = false, bool? isNew = null)
    {
        _context = context;
        // Formulas read the columns of the report too; the one of a column, neither itself nor those made from it
        var columns = context.Columns;
        if (column is not null)
        {
            columns = new();
            columns.Load(context.Columns.Columns.Where(c => (c.Model, c.Name) != (column.Model, column.Name)));
        }
        // A measure may read the fields of the related models too
        Model = model = isVariable || column is not null ? columns.Apply(model) : context.WithRelated(model);
        IsVariable = isVariable;
        _variable = variable;
        _column = column;
        _name = isVariable ? variable?.Name ?? "" : column?.Name ?? measure?.Name ?? MeasureContext.NewName();
        _declared = isVariable || IsColumn ? null : model.Metadata.Fields.FirstOrDefault(f => f.IsAggregated && f.Name == _name);
        IsNew = isNew ?? (isVariable ? variable is null : measure is null);
        FormatOptions =
        [
            new(null, () => Strings.FormatNumber),
            new("N0", () => Strings.FormatInteger),
            new("P1", () => Strings.FormatPercent),
            new("C2", () => Strings.FormatCurrency),
        ];
        // A format set by the developer ("#,##0 €") is kept as an option of its own
        var initialFormat = measure?.Format ?? variable?.Format ?? column?.Format;
        if (initialFormat is { } format && FormatOptions.All(o => o.Value != format))
            FormatOptions = [.. FormatOptions, new(format, () => Strings.Format(Strings.FormatCustom, format))];
        _format = FormatOptions.FirstOrDefault(o => o.Value == initialFormat) ?? FormatOptions[0];
        _caption = isVariable ? _name : column is not null ? column.Caption : measure is null ? "" : measure.Caption.Length > 0 ? measure.Caption : _declared?.Caption ?? "";
        // A variable may use every measure of the report
        _others = IsColumn ? [] : context.Measures.Measures.Where(m => isVariable || (m.Model, m.Name) != (model.Metadata.Name, _name)).ToArray();
        _formula = isVariable ? variable is null ? "" : MeasureFormula.ToDisplay(variable.Formula, model.Metadata, _others)
            : column?.Formula is { } computed ? MeasureFormula.ToDisplay(computed, model.Metadata)
            : measure is null ? "" : MeasureFormula.ToDisplay(measure.Formula, model.Metadata, _others, _name);
        // Formulas use the model's fields and the report's other measures; under its own name, a redefinition reads the
        // model's measure
        var fields = MeasureFormula.FieldsOf(model.Metadata, _others, isVariable ? null : _name);
        bool IsDeclared(FieldDescriptor field) => model.Metadata.Fields.Any(f => f.Name == field.Name);
        var measures = fields.Where(f => f.Kind == FieldKind.Measure && !IsColumn)
            .Select(f => IsDeclared(f) ? FormulaItem.For(f) : FormulaItem.For(f) with { IsReportMeasure = true, Description = Strings.FormulaReportMeasureHelp, Example = null })
            .ToArray();
        var read = fields.Where(f => f.Kind == FieldKind.Column).Select(FormulaItem.For)
            .Select(c => IsColumn ? c with { Description = Strings.FormulaRowColumnHelp, Example = null } : c).ToArray();
        Insertable = [.. read.Where(c => c.Field!.IsAggregated).Concat(measures).Select(m => m.Text)];
        InsertableColumns = [.. read.Select(c => c.Text)];
        // The report's values (a variable does not use itself)
        var values = context.Variables.Values.Where(v => !IsColumn && (!isVariable || v.Name != _name)).Select(FormulaItem.ForVariable).ToArray();
        var keywords = isVariable ? FormulaItem.VariableKeywords() : [];
        _items = [.. keywords, .. Functions.Select(FormulaItem.For), .. read, .. measures, .. values];
        _catalog = _items;
        Tabs =
        [
            .. keywords.Count > 0 ? [new FormulaCatalogTab(FormulaItemKind.Keyword, Strings.FormulaTabKeywords, "≡", keywords)] : Array.Empty<FormulaCatalogTab>(),
            new(FormulaItemKind.Function, Strings.FormulaTabFunctions, "ƒ", _items.Where(i => i.Kind == FormulaItemKind.Function).ToArray()),
            new(FormulaItemKind.Column, Strings.FormulaTabColumns, "Aa", read),
            .. IsColumn ? Array.Empty<FormulaCatalogTab>() : [new FormulaCatalogTab(FormulaItemKind.Measure, Strings.FormulaTabMeasures, "Σ", measures)],
            // The report's variables, when it has some
            .. values.Length > 0 ? [new FormulaCatalogTab(FormulaItemKind.Variable, Strings.FormulaTabVariables, "@", values)] : Array.Empty<FormulaCatalogTab>(),
        ];
        // The formula of a column is mostly made of columns
        _selectedTab = IsColumn ? Tabs.First(t => t.Kind == FormulaItemKind.Column) : Tabs[0];
        OperatorGroups = FormulaItem.OperatorGroups(joinsTexts: IsColumn);
        Check();
    }

    public ISemanticModel Model { get; }

    /// <summary>Whether the editor writes a variable of the report rather than a measure (see <see cref="ForVariable"/>).</summary>
    public bool IsVariable { get; }

    /// <summary>Whether the editor writes a column of the report rather than a measure (see <see cref="ForColumn"/>).</summary>
    public bool IsColumn => _column is not null;

    public bool IsNew { get; }

    /// <summary>Whether the measure is one of the model's, which the report redefines.</summary>
    public bool IsRedefinition => _declared is not null;

    /// <summary>Whether the report redefines the model's measure, which <see cref="Reset"/> restores.</summary>
    public bool CanReset => _declared is not null && _context.Measures.Find(Model.Metadata.Name, _name) is not null;

    /// <summary>The formula that keeps the model's computation, as the user reads it (<c>[Chiffre d'affaires]</c>).</summary>
    public string? DeclaredFormula => _declared is null ? null : MeasureFormula.ToDisplay(MeasureContext.Definition(_declared, Model.Metadata.Name).Formula, Model.Metadata, _others, _name);

    public IReadOnlyList<Option<string?>> FormatOptions { get; }

    /// <summary>
    /// What has a value on its own, as it is inserted into the formula: the model's aggregated columns and measures, then the
    /// report's other measures.
    /// </summary>
    public IReadOnlyList<string> Insertable { get; }

    /// <summary>The model's columns as they are inserted into the formula; inside a function, they are read row by row.</summary>
    public IReadOnlyList<string> InsertableColumns { get; }

    /// <summary>The functions of the formulas, with their usage and description.</summary>
    public IReadOnlyList<FormulaFunction> Functions => IsColumn ? ColumnFormula.Functions : MeasureFormula.Functions;

    /// <summary>The operators of the keypad, by group.</summary>
    public IReadOnlyList<FormulaOperatorGroup> OperatorGroups { get; }

    /// <summary>The functions, the measures and the dimensions, each in its tab, matching the <see cref="Search"/>.</summary>
    public IReadOnlyList<FormulaCatalogTab> Tabs { get; }

    /// <summary>The open tab; a search that leaves it empty opens the first tab with results.</summary>
    public FormulaCatalogTab SelectedTab
    {
        get => _selectedTab;
        set => SetProperty(ref _selectedTab, value);
    }

    /// <summary>Text searched in the <see cref="Tabs"/> (see <see cref="TextMatch"/>).</summary>
    public string Search
    {
        get => _search;
        set
        {
            if (!SetProperty(ref _search, value)) return;
            foreach (var tab in Tabs) tab.Filter(value);
            Catalog = _items.Where(i => TextMatch.Matches(i.Caption, value)).ToArray();
            if (SelectedTab.Items.Count == 0 && Tabs.FirstOrDefault(t => t.Items.Count > 0) is { } found) SelectedTab = found;
        }
    }

    /// <summary>Every function, measure and dimension matching the <see cref="Search"/>, in this order.</summary>
    public IReadOnlyList<FormulaItem> Catalog
    {
        get => _catalog;
        private set => SetProperty(ref _catalog, value);
    }

    /// <summary>The item selected in the open tab, which Enter inserts.</summary>
    public FormulaItem? SelectedItem
    {
        get => _selectedItem;
        set => SetProperty(ref _selectedItem, value);
    }

    /// <summary>Where the caret is in the <see cref="Formula"/>, which gives the <see cref="CurrentCall"/>.</summary>
    public int CaretIndex
    {
        get => _caretIndex;
        set
        {
            if (SetProperty(ref _caretIndex, value)) CurrentCall = FormulaEditing.CallAt(Formula, value);
        }
    }

    /// <summary>The function whose arguments the caret is in, to show how to write it; null outside a function.</summary>
    public FormulaCall? CurrentCall
    {
        get => _currentCall;
        private set => SetProperty(ref _currentCall, value);
    }

    /// <summary>Where the formula's problem is written, to point it out; null while the formula is valid or empty.</summary>
    public FormulaProblem? Problem
    {
        get => _problem;
        private set => SetProperty(ref _problem, value);
    }

    /// <summary>What <see cref="Suggest"/> found being typed, which an accepted suggestion replaces.</summary>
    public FormulaCompletion? Completion
    {
        get => _completion;
        private set => SetProperty(ref _completion, value);
    }

    /// <summary>The functions, words and fields that complete what is being typed; empty when there is nothing to suggest.</summary>
    public IReadOnlyList<FormulaItem> Suggestions
    {
        get => _suggestions;
        private set => SetProperty(ref _suggestions, value);
    }

    /// <summary>
    /// Inserts an item at <paramref name="start"/>, replacing <paramref name="length"/> characters; a function or
    /// parentheses go around them.
    /// </summary>
    /// <returns>Where the caret goes: after the item, or between its parentheses when nothing was selected.</returns>
    public int Insert(FormulaItem item, int start, int length)
    {
        start = Compat.Clamp(start, 0, Formula.Length);
        length = Compat.Clamp(length, 0, Formula.Length - start);
        var selected = Formula.Substring(start, length);
        var wraps = item.Text.EndsWith("()", StringComparison.Ordinal);
        var inserted = wraps ? item.Text[..^1] + selected + ")" : item.Text;
        Formula = Formula[..start] + inserted + Formula[(start + length)..];
        CloseSuggestions();
        CaretIndex = wraps && selected.Length == 0 ? start + inserted.Length - 1 : start + inserted.Length;
        return CaretIndex;
    }

    /// <summary>The values being loaded for a suggestion (tests wait for it).</summary>
    public Task SuggestionsTask { get; private set; } = Task.CompletedTask;

    /// <summary>
    /// Finds the <see cref="Suggestions"/> for <paramref name="caretIndex"/>: only what can be written there (see
    /// <see cref="FormulaEditing.ContextAt"/>), starting like what is typed. In a function's value, the measures and
    /// the number dimensions; in a condition, the dimensions; after <c>[Région] =</c>, the values of Région; after a
    /// value in a condition, AND and OR. They show as a name is typed, after <c>(</c> or <c>;</c> and after a
    /// comparison; with <paramref name="all"/> (Ctrl+Space), anywhere.
    /// </summary>
    public void Suggest(int caretIndex, bool all = false)
    {
        caretIndex = Compat.Clamp(caretIndex, 0, Formula.Length);
        var context = FormulaEditing.ContextAt(Formula, caretIndex, IsColumn);
        var opened = Formula[..context.Start].TrimEnd() is { Length: > 0 } before && before[^1] is '(' or ';' or ',';
        if (!all && !context.IsField && context.Prefix.Length == 0 && context.Slot != FormulaSlot.ComparedValue && !opened)
        {
            CloseSuggestions();
            return;
        }

        IReadOnlyList<FormulaItem> found;
        if (IsVariable && VariableAllowed(context) is { } allowed)
        {
            found = Matching(allowed, context.Prefix);
        }
        else if (context.Slot == FormulaSlot.ComparedValue && !context.IsField)
        {
            if (FieldNamed(context.ComparedField) is not { } field) found = [];
            else if (_values.TryGetValue(field.Name, out var values)) found = values;
            else
            {
                // Suggested again once loaded, if the formula has not changed meanwhile
                var formula = Formula;
                found = [];
                SuggestionsTask = LoadValuesAsync(field, () => { if (Formula == formula) Suggest(caretIndex, all); });
            }
            found = found.Where(v => v.Caption.StartsWith(context.Prefix, StringComparison.CurrentCultureIgnoreCase)).ToArray();
        }
        else
        {
            found = Matching(Allowed(context), context.Prefix);
        }
        // A word typed in full needs no suggestion
        if (found.Count == 1 && !context.IsField && string.Equals(found[0].Caption, context.Prefix, StringComparison.OrdinalIgnoreCase))
            found = [];
        Completion = found.Count > 0 ? new FormulaCompletion(context.Start, context.Length, context.Prefix, context.IsField) : null;
        Suggestions = found;
    }

    // What can be written at a place, in the order it is offered
    private IEnumerable<FormulaItem> Allowed(FormulaContext context)
    {
        bool Of(FormulaItem item, FormulaItemKind kind) => item.Kind == kind;
        // A value on its own, and what a function reads row by row
        bool IsValue(FormulaItem item) => Of(item, FormulaItemKind.Measure) || item.Field?.IsAggregated == true;
        bool RowValue(FormulaItem item) => IsValue(item) && item.Field?.IsCalculated != true;
        bool IsGroup(FormulaItem item) => Of(item, FormulaItemKind.Column) && !IsValue(item);
        var parameters = _items.Where(i => Of(i, FormulaItemKind.Variable));
        var isBlank = _items.Where(i => i.Caption == "ISBLANK");
        var items = context.Slot switch
        {
            // Any column, read on its row
            FormulaSlot.RowValue when IsColumn => _items.Where(i => i.Field is not null || Of(i, FormulaItemKind.Function)),
            FormulaSlot.Value => _items.Where(i => (Of(i, FormulaItemKind.Function) && i.Caption != "ISBLANK") || IsValue(i)).Concat(parameters),
            FormulaSlot.RowValue => [.. _items.Where(RowValue), .. _items.Where(i => IsGroup(i) && i.Field?.DataType == DataType.Number),
                .. _items.Where(i => i.Caption == "IF"), .. parameters],
            FormulaSlot.Condition => [.. _items.Where(IsGroup), .. _items.Where(RowValue), FormulaItem.ForKeyword("NOT"), .. isBlank, .. parameters],
            FormulaSlot.DistinctField => [.. _items.Where(IsGroup), .. _items.Where(RowValue)],
            FormulaSlot.AfterOperand when context.InCondition => [FormulaItem.ForKeyword("AND"), FormulaItem.ForKeyword("OR")],
            _ => [],
        };
        // After "[", only fields and parameters
        return context.IsField ? items.Where(i => i.Field is not null || Of(i, FormulaItemKind.Variable)) : items;
    }

    // In a variable's formula, what its words call for where the caret is; null where a measure's formula goes (a
    // condition after WHERE, an expression after ORDER BY, a computed value)
    private IEnumerable<FormulaItem>? VariableAllowed(FormulaContext context)
    {
        var tokens = FormulaEditing.Tokenize(Formula).Where(t => t.Start + t.Length <= context.Start).ToArray();
        string Text(FormulaToken token) => Formula.Substring(token.Start, token.Length).ToUpperInvariant();
        FormulaItem Word(string word) => _items.First(i => i.Kind == FormulaItemKind.Keyword && i.Caption == word);
        // Those users group by first: the others are rather compared
        var columns = _items.Where(i => i.Kind == FormulaItemKind.Column).OrderBy(i => i.Field!.IsAggregated).ToArray();
        if (tokens.Length == 0) return [Word("SELECT"), .. _items.Where(i => i.Kind is FormulaItemKind.Function or FormulaItemKind.Measure or FormulaItemKind.Variable || i.Field?.IsAggregated == true)];
        if (Text(tokens[0]) != "SELECT")
        {
            // After a value alone: its bounds or its choices
            if (tokens.Length == 1 && tokens[0].Kind is FormulaTokenKind.Number or FormulaTokenKind.Text) return [Word("BETWEEN"), Word("IN")];
            // A computed value: an aggregation's value read BY a column, MAX([Revenue] BY [Customer])
            if (Text(tokens[^1]) == "BY") return columns;
            return tokens.Length >= 3 && context.Slot == FormulaSlot.AfterOperand && tokens[^1].Kind == FormulaTokenKind.Field
                && Text(tokens[^2]) == "(" && Text(tokens[^3]) is "SUM" or "AVERAGE" or "AVG" or "MIN" or "MAX" ? [Word("BY")] : null;
        }
        // The last word of the set's formula tells the clause
        var clause = tokens.Last(t => t.Kind == FormulaTokenKind.Keyword && Text(t) is "SELECT" or "TOP" or "WHERE" or "BY" or "IN");
        var after = tokens.SkipWhile(t => t != clause).Skip(1).ToArray();
        var afterField = after.Length > 0 && after[^1].Kind == FormulaTokenKind.Field;
        return Text(clause) switch
        {
            "SELECT" when after.Length == 0 => [Word("TOP"), .. columns],
            "TOP" when after.Length == 0 => _items.Where(i => i.Kind == FormulaItemKind.Variable),
            "TOP" when after.Length == 1 => columns,
            "SELECT" or "TOP" when afterField => [Word("IN"), Word("WHERE"), Word("ORDER BY")],
            "IN" when after.Length > 0 && Formula.Substring(after[^1].Start, after[^1].Length) == ")" => [Word("WHERE"), Word("ORDER BY")],
            "WHERE" when context.Slot == FormulaSlot.AfterOperand => [FormulaItem.ForKeyword("AND"), FormulaItem.ForKeyword("OR"), Word("ORDER BY")],
            "WHERE" when context.Slot == FormulaSlot.Value =>
                [.. columns, .. _items.Where(i => i.Kind is FormulaItemKind.Measure or FormulaItemKind.Function or FormulaItemKind.Variable), FormulaItem.ForKeyword("NOT")],
            "BY" when context.Slot == FormulaSlot.AfterOperand => [Word("DESC"), Word("ASC")],
            _ => null,
        };
    }

    // Starting like what is typed; a field may also contain it, after those starting like it
    private static IReadOnlyList<FormulaItem> Matching(IEnumerable<FormulaItem> items, string prefix)
    {
        bool Starts(FormulaItem item) => item.Caption.StartsWith(prefix, StringComparison.CurrentCultureIgnoreCase);
        return items.Where(i => Starts(i) || (i.Field is not null && TextMatch.Matches(i.Caption, prefix)))
            .OrderBy(i => Starts(i) ? 0 : 1)
            .ToArray();
    }

    private FieldDescriptor? FieldNamed(string? caption) =>
        caption is null ? null
        : Model.Metadata.Fields.FirstOrDefault(f => string.Equals(f.Caption, caption, StringComparison.CurrentCultureIgnoreCase))
          ?? Model.Metadata.Fields.FirstOrDefault(f => f.Name == caption);

    /// <summary>Replaces what is being typed with a suggestion.</summary>
    /// <returns>Where the caret goes.</returns>
    public int Accept(FormulaItem suggestion)
    {
        if (Completion is not { } completion) return CaretIndex;
        // A word typed by itself is followed by a space, and preceded by one after a value
        var item = suggestion;
        if (suggestion.Kind == FormulaItemKind.Keyword)
        {
            var spaced = completion.Start > 0 && !char.IsWhiteSpace(Formula[completion.Start - 1]) && Formula[completion.Start - 1] != '(';
            item = suggestion with { Text = (spaced ? " " : "") + suggestion.Text.Trim() + " " };
        }
        return Insert(item, completion.Start, completion.Length);
    }

    public void CloseSuggestions()
    {
        Completion = null;
        Suggestions = [];
    }

    public string Caption
    {
        get => _caption;
        set { if (SetProperty(ref _caption, value)) Check(); }
    }

    public string Formula
    {
        get => _formula;
        set { if (SetProperty(ref _formula, value)) Check(); }
    }

    public Option<string?> Format
    {
        get => _format;
        set { if (SetProperty(ref _format, value)) Check(); }
    }

    /// <summary>Why the measure cannot be saved yet; null when it can.</summary>
    public string? Error
    {
        get => _error;
        private set { if (SetProperty(ref _error, value)) OnPropertyChanged(nameof(CanSave)); }
    }

    public bool CanSave => Error is null;

    /// <summary>The measure's total over the whole model, formatted; null while unknown.</summary>
    public string? Preview
    {
        get => _preview;
        private set => SetProperty(ref _preview, value);
    }

    /// <summary>The variable as edited, in its stored form; null while it cannot be saved (see <see cref="ForVariable"/>).</summary>
    public ReportVariable? VariableResult { get; private set; }

    /// <summary>The column as edited, in its stored form; null while it cannot be saved (see <see cref="ForColumn"/>).</summary>
    public ReportColumn? ColumnResult { get; private set; }

    /// <summary>The preview being computed (tests wait for it).</summary>
    public Task PreviewTask { get; private set; } = Task.CompletedTask;

    /// <summary>The measure as edited, in its stored form; null while it cannot be saved.</summary>
    public CalculatedMeasure? Result { get; private set; }

    /// <summary>
    /// Adds or replaces the measure in the context. A model's measure saved as the model defines it is restored rather
    /// than redefined.
    /// </summary>
    public bool Save()
    {
        if (IsVariable) return SaveVariable();
        if (IsColumn) return SaveColumn();
        if (Result is null) return false;
        if (_declared is not null && Result == MeasureContext.Definition(_declared, Model.Metadata.Name)) Reset();
        else _context.Measures.Set(Result);
        return true;
    }

    /// <summary>Restores the model's measure: the report no longer redefines it.</summary>
    public void Reset() => _context.Measures.Remove(Model.Metadata.Name, _name);

    private bool SaveColumn()
    {
        if (ColumnResult is not { } column) return false;
        // A name its model took since: another one, or it could not be computed
        if (Model.Metadata.Fields.Any(f => f.Name == column.Name))
        {
            _context.Columns.Remove(column.Model, column.Name);
            ColumnResult = column = column with { Name = ColumnContext.NewName() };
        }
        _context.Columns.Set(column);
        return true;
    }

    // Adds or replaces the variable; renamed, the formulas using it follow
    private bool SaveVariable()
    {
        if (VariableResult is not { } variable) return false;
        var renamed = !IsNew && variable.Name != _name;
        _context.Variables.Set(variable, IsNew ? null : _name);
        if (!renamed) return true;
        string Rename(string formula) => MeasureFormula.Rename(formula, r => r == "@" + _name ? "@" + variable.Name : r);
        foreach (var other in _context.Variables.Variables.Where(v => VariableFormula.Variables(v.Formula).Contains(_name)).ToArray())
            _context.Variables.Set(other with { Formula = Rename(other.Formula) });
        foreach (var measure in _context.Measures.Measures.Where(m => MeasureFormula.Variables(m.Formula).Contains(_name)).ToArray())
            _context.Measures.Set(measure with { Formula = Rename(measure.Formula) });
        return true;
    }

    private void CheckVariable()
    {
        VariableResult = null;
        var name = Caption.Trim();
        var others = _context.Variables.Variables.Where(v => v.Name != _name).ToArray();
        var problem = VariableFormula.Check(Formula, Model.Metadata, out var stored, _others, name.Length > 0 ? name : null, others);
        Problem = Formula.Trim().Length == 0 ? null : problem;
        Error = name.Length == 0 ? Strings.VariableNameRequired
            : !ReportVariable.IsValidName(name) ? Strings.VariableInvalidName
            : others.Any(v => v.Name == name) ? Strings.Format(Strings.VariableNameTaken, name)
            : problem?.Message;
        CurrentCall = FormulaEditing.CallAt(Formula, Math.Min(CaretIndex, Formula.Length));
        _wanted = stored;
        if (stored is not null && Error is null)
        {
            // The value the dashboard gave a parameter stays while its formula does
            VariableResult = new ReportVariable
            {
                Name = name,
                Model = Model.Metadata.Name,
                Formula = stored,
                Format = Format.Value,
                Value = _variable?.Formula == stored ? _variable.Value : null,
            };
        }
        ShowPreview();
        if (stored is not null && stored != _computed && !_previewing) PreviewTask = ComputePreviewsAsync();
    }

    private void CheckColumn()
    {
        ColumnResult = null;
        var caption = Caption.Trim();
        var problem = ColumnFormula.Check(Formula, Model.Metadata, out var stored, out var type);
        Problem = Formula.Trim().Length == 0 ? null : problem;
        Error = caption.Length == 0 ? Strings.ColumnCaptionRequired
            : IsTaken(caption) ? Strings.Format(Strings.ColumnCaptionTaken, caption)
            : problem?.Message;
        CurrentCall = FormulaEditing.CallAt(Formula, Math.Min(CaretIndex, Formula.Length));
        _wanted = stored;
        if (stored is not null && Error is null)
            ColumnResult = _column! with { Caption = caption, Field = "", Groups = null, Bins = null, Formula = stored, Format = type == DataType.Number ? Format.Value : null };
        ShowPreview();
        if (stored is not null && stored != _computed && !_previewing) PreviewTask = ComputePreviewsAsync();
    }

    private void Check()
    {
        if (IsColumn)
        {
            CheckColumn();
            return;
        }
        if (IsVariable)
        {
            CheckVariable();
            return;
        }
        Result = null;
        var caption = Caption.Trim();
        var problem = MeasureFormula.Check(Formula, Model.Metadata, out var stored, _others, _name, _context.Variables.Variables);
        // Nothing to point out in an empty formula
        Problem = Formula.Trim().Length == 0 ? null : problem;
        Error = caption.Length == 0 ? Strings.MeasureCaptionRequired
            : IsTaken(caption) ? Strings.Format(Strings.MeasureCaptionTaken, caption)
            : problem?.Message;
        CurrentCall = FormulaEditing.CallAt(Formula, Math.Min(CaretIndex, Formula.Length));
        _wanted = stored;
        if (stored is not null && Error is null)
            Result = new CalculatedMeasure { Name = _name, Caption = caption, Model = Model.Metadata.Name, Formula = stored, Format = Format.Value };
        // The caption does not change the total, and the format only changes how it reads
        ShowPreview();
        if (stored is not null && stored != _computed && !_previewing) PreviewTask = ComputePreviewsAsync();
    }

    private void ShowPreview() =>
        Preview = _wanted is null || _wanted != _computed ? null
            : _failure is not null ? Strings.Format(Strings.Error, _failure)
            : _total is null ? "—"
            : _total is IReadOnlyList<string> members ? members.Count == 0 ? Strings.SetEmpty
                : Strings.Format(Strings.SetPreview, string.Join(", ", members.Take(PreviewMembers)) + (members.Count > PreviewMembers ? ", …" : ""), members.Count)
            : _total is DistinctValues first ? string.Join(", ", first.Values.Select(v => v is null or "" ? "—"
                : ColumnResult?.Format is { } format ? ValueFormatter.Format(Convert.ToDouble(v, EasyBILocalization.FormatCulture), format) : ValueFormatter.Display(v)))
                + (first.IsTruncated ? ", …" : "")
            : _total is ValuePreview value ? VariableContext.Display(value.Value, value.Type, Format.Value) is { Length: > 0 } shown ? shown : "—"
            : ValueFormatter.Format(Convert.ToDouble(_total, EasyBILocalization.FormatCulture), Format.Value);

    private const int PreviewMembers = 5;

    // The value of a parameter or a computed variable, formatted as the format chosen
    private sealed record ValuePreview(string? Value, DataType Type);

    // What a variable's formula gives, with the report's other variables
    private async Task<object?> PreviewVariableAsync(string formula)
    {
        const string name = "\u0001preview";
        var variable = new ReportVariable { Name = name, Model = Model.Metadata.Name, Formula = formula };
        var variables = new VariableContext();
        variables.Load([.. _context.Variables.Variables.Where(v => v.Name != _name), variable]);
        var source = _context.SetSource(null);
        var definition = VariableFormula.Definition(variable);
        if (definition.Kind != VariableKind.Set) return new ValuePreview(await variables.ValueAsync(name, source), definition.DataType);
        var members = await variables.MembersAsync(name, source);
        return members.Select(m => VariableContext.DisplayMember(m, variable, Model.Metadata)).ToArray();
    }

    // The first values of the column, computed under a name that no other one has
    private Task<DistinctValues> PreviewColumnAsync(string formula)
    {
        var column = new ReportColumn { Name = ColumnContext.NewName(), Model = Model.Metadata.Name, Formula = formula };
        var columns = new ColumnContext();
        columns.Load([.. _context.Columns.Columns.Where(c => (c.Model, c.Name) != (_column!.Model, _column.Name)), column]);
        var source = _context.Models.FirstOrDefault(m => m.Metadata.Name == column.Model) ?? Model;
        return columns.Apply(source).GetDistinctValuesAsync(new DistinctValuesRequest(column.Name) { Limit = PreviewMembers });
    }

    private async Task LoadValuesAsync(FieldDescriptor field, Action loaded)
    {
        try
        {
            var values = await Model.GetDistinctValuesAsync(new DistinctValuesRequest(field.Name) { Limit = MaxValues });
            _values[field.Name] = values.Values.OfType<object>().Take(MaxValues).Select(FormulaItem.ForValue).ToArray();
            loaded();
        }
        catch (Exception)
        {
            // Values only help typing: without them, the user types the value
            _values[field.Name] = [];
        }
    }

    private const int MaxValues = 100;

    // Another measure of the model already shows this caption: the field list and the formulas could not tell them apart
    private bool IsTaken(string caption) =>
        _context.FieldsOf(Model).Any(f => f.Model is null && f.Name != _name && string.Equals(f.Caption, caption, StringComparison.CurrentCultureIgnoreCase));

    private async Task ComputePreviewsAsync()
    {
        _previewing = true;
        try
        {
            while (_wanted is { } formula && formula != _computed)
            {
                var measure = new CalculatedMeasure { Name = _name, Model = Model.Metadata.Name, Formula = formula };
                (object? total, string? failure) = (null, null);
                try
                {
                    if (IsVariable) total = await PreviewVariableAsync(formula);
                    else if (IsColumn) total = await PreviewColumnAsync(formula);
                    else
                    {
                        // Its total, as a KPI would show it, with the measures it uses
                        var kpi = new VisualDefinition { Model = Model.Metadata.Name, Type = VisualType.Kpi, Values = [new(measure.Name)] };
                        var all = new MeasureContext();
                        all.Load([.. _others, measure]);
                        var used = all.UsedBy(kpi, Model.Metadata);
                        var measures = await _context.Variables.ResolveAsync(used, _context.SetSource(null));
                        var data = await Model.GetDataAsync(kpi.ToDataRequest(Model.Metadata, measures));
                        total = data.Result.Rows.FirstOrDefault()?[0];
                    }
                }
                catch (Exception ex)
                {
                    failure = ex.Message;
                }
                (_computed, _total, _failure) = (formula, total, failure);
                ShowPreview();
            }
        }
        finally
        {
            _previewing = false;
        }
    }
}
