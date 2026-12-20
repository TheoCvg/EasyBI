using System.Globalization;
using System.Linq.Expressions;
using System.Text;
using EasyBI.Resources;

namespace EasyBI;

/// <summary>
/// Formulas of <see cref="CalculatedMeasure"/>. A measure in brackets is aggregated as the model declares it
/// (<c>[Margin] / [Amount]</c>); an aggregation function computes a value from the rows of each group, where
/// dimensions and measures are read row by row (<c>SUM([Quantity] * [Price])</c>, <c>DISTINCTCOUNT([Customer])</c>),
/// optionally on the rows matching a condition (<c>SUM([Amount]; [Region] = "North")</c>). The operators are
/// + - * /, &amp; which joins texts, the comparisons = &lt;&gt; &lt; &lt;= &gt; &gt;=, AND, OR and NOT; numbers take a decimal point, texts and
/// dates go in double quotes (<c>"2024-12-31"</c>), arguments are separated by <c>;</c> or <c>,</c>. A formula is
/// stored with field names and shown with captions; a <c>]</c> inside brackets is written <c>]]</c>, a <c>"</c>
/// inside quotes <c>""</c>. A parameter of the report is written <c>[@Name]</c> (<see cref="ReportVariable"/>): its
/// value replaces it before the query (<see cref="WithValues"/>).
/// </summary>
public static partial class MeasureFormula
{
    /// <summary>The functions of the formulas, in the order the designer offers them.</summary>
    public static IReadOnlyList<FormulaFunction> Functions { get; } =
    [
        new("SUM", 1, 2), new("AVERAGE", 1, 2), new("MIN", 1, 2), new("MAX", 1, 2),
        new("COUNT", 0, 1), new("DISTINCTCOUNT", 1, 2), new("IF", 2, 3), new("ISBLANK", 1, 1),
    ];

    // AVG is accepted for AVERAGE
    internal static FormulaFunction? FindFunction(string name) =>
        Functions.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase))
        ?? (string.Equals(name, "AVG", StringComparison.OrdinalIgnoreCase) ? Functions[1] : null);

    /// <summary>Checks a stored formula against a model and the report's calculated measures of it, which it may use.</summary>
    /// <param name="formula">The formula, with field names.</param>
    /// <param name="metadata">The model.</param>
    /// <param name="measures">The report's calculated measures (those of other models are left aside).</param>
    /// <param name="name">
    /// The name of the measure the formula defines: a measure cannot use itself, even through others, but the
    /// redefinition of a model's measure reads the model's one under its own name.
    /// </param>
    /// <param name="variables">The report's variables, whose parameters it may use.</param>
    /// <returns>Null when the formula is valid, otherwise the problem worded for the end user.</returns>
    public static string? Validate(string formula, ModelMetadata metadata, IEnumerable<CalculatedMeasure>? measures = null, string? name = null,
        IEnumerable<ReportVariable>? variables = null)
    {
        var scope = new Scope(metadata, measures, name, variables);
        return Analyze(formula, metadata, scope, byCaption: false, out _)?.Message;
    }

    /// <summary>Whether the formula is only the field <paramref name="name"/>, such as <c>[Amount]</c> (spaces and parentheses aside).</summary>
    public static bool IsOnly(string formula, string name) =>
        Parse(formula, out var tree) is null && tree is FieldNode reference && reference.Text == name;

    /// <summary>
    /// The names a stored formula refers to, once each: fields of the model and calculated measures of the report.
    /// It accepts a formula that is not valid.
    /// </summary>
    public static IReadOnlyList<string> References(string formula) =>
        Names(formula).Where(n => !IsVariable(n)).ToArray();

    /// <summary>The names of the variables a stored formula uses (<c>[@Rate]</c>: Rate), once each.</summary>
    public static IReadOnlyList<string> Variables(string formula) =>
        Names(formula).Where(IsVariable).Select(n => n.Substring(1)).ToArray();

    /// <summary>
    /// The formula with each variable (<c>[@Rate]</c>) replaced by the text <paramref name="literal"/> gives for its name:
    /// a number, a text in quotes...
    /// </summary>
    public static string WithValues(string formula, Func<string, string> literal)
    {
        var text = new StringBuilder();
        var position = 0;
        foreach (var token in FormulaEditing.Tokenize(formula).Where(t => t.Kind == FormulaTokenKind.Field))
        {
            var name = FieldText(formula.Substring(token.Start, token.Length));
            if (!IsVariable(name)) continue;
            text.Append(formula, position, token.Start - position).Append(literal(name.Substring(1)));
            position = token.Start + token.Length;
        }
        return text.Append(formula, position, formula.Length - position).ToString();
    }

    // A reference to a variable of the report rather than to a field: [@Rate]
    private static bool IsVariable(string reference) => reference.StartsWith("@", StringComparison.Ordinal);

    private static IEnumerable<string> Names(string formula) =>
        FormulaEditing.Tokenize(formula)
            .Where(t => t.Kind == FormulaTokenKind.Field)
            .Select(t => FieldText(formula.Substring(t.Start, t.Length)))
            .Distinct();

    /// <summary>
    /// The formula as the user reads it: names replaced by captions, those of the report's <paramref name="measures"/>
    /// included (see <see cref="Validate"/> for <paramref name="name"/>).
    /// </summary>
    public static string ToDisplay(string formula, ModelMetadata metadata, IEnumerable<CalculatedMeasure>? measures = null, string? name = null)
    {
        var scope = new Scope(metadata, measures, name);
        return Rewrite(formula, reference => scope.Fields.FirstOrDefault(f => f.Name == reference)?.Caption ?? reference);
    }

    /// <summary>The formula with the names it refers to replaced (a measure renamed when pasted...).</summary>
    public static string Rename(string formula, Func<string, string> rename) => Rewrite(formula, rename);

    /// <summary>
    /// The formula with the measures it reads replaced: a name read row by row, as in <c>MAX([Amount])</c>, is the one of a
    /// column, and stays. A formula that is not valid stays as it is.
    /// </summary>
    internal static string RenameMeasures(string formula, Func<string, string> rename)
    {
        if (Parse(formula, out var tree) is not null || tree is null) return formula;
        var values = new HashSet<int>(Values(tree).Select(v => v.Start));
        return Rewrite(formula, (name, start) => values.Contains(start) ? rename(name) : name);
    }

    /// <summary>The names a formula reads for the group, where a measure may stand; every name when it is not valid.</summary>
    internal static IReadOnlyList<string> MeasuresOf(string formula) =>
        Parse(formula, out var tree) is null && tree is not null
            ? Values(tree).Select(v => v.Text).Where(n => !IsVariable(n)).Distinct().ToArray()
            : References(formula);

    /// <summary>
    /// The formula with each value it reads for the group replaced: a measure, given by its name, or an aggregation of the rows, given by its text
    /// alone. The formula is valid.
    /// </summary>
    internal static string ReplaceValues(string formula, Func<string?, string, string> replace)
    {
        if (Parse(formula, out var tree) is { } fault) throw new VisualQueryException(fault.Message);
        var text = new StringBuilder();
        var position = 0;
        foreach (var value in Read(tree!).OrderBy(v => v.Start))
        {
            text.Append(formula, position, value.Start - position)
                .Append(replace((value as FieldNode)?.Text, formula.Substring(value.Start, value.End - value.Start)));
            position = value.End;
        }
        return text.Append(formula, position, formula.Length - position).ToString();

        static IEnumerable<Node> Read(Node node) => node switch
        {
            FieldNode reference => IsVariable(reference.Text) ? [] : [reference],
            NegateNode negate => Read(negate.Operand),
            NotNode not => Read(not.Operand),
            BinaryNode binary => Read(binary.Left).Concat(Read(binary.Right)),
            CallNode { Function.IsAggregation: true } call => [call],
            CallNode call => call.Arguments.SelectMany(Read),
            _ => [],
        };
    }

    /// <summary>A formula over values given by their place (<c>[0] / [1]</c>), computed as the one of a group is.</summary>
    internal static Func<double?[], double?> OverValues(string formula)
    {
        if (Parse(formula, out var tree) is { } fault) throw new VisualQueryException(fault.Message);
        var values = Expression.Parameter(typeof(double?[]), "values");
        // The variables have their value by now, but those that no longer exist
        var body = new Builder(values, typeof(double?), name => IsVariable(name) ? throw new VisualQueryException(Strings.Format(Strings.VariableUnknown, name.Substring(1)))
            : Expression.ArrayIndex(values, Expression.Constant(int.Parse(name, CultureInfo.InvariantCulture))),
            name => throw new InvalidOperationException($"'{name}' is read row by row."), inMemory: true).Group(tree!);
        return Expression.Lambda<Func<double?[], double?>>(Expression.Convert(body, typeof(double?)), values).Compile();
    }

    /// <summary>
    /// What a formula of a measure can refer to: the fields of its model, as the <paramref name="measures"/> of the report redefine them, and these
    /// measures, then those of the related models when <paramref name="metadata"/> has their fields (<see cref="RelatedSemanticModel.Metadata"/>).
    /// </summary>
    /// <param name="metadata">The model.</param>
    /// <param name="measures">The calculated measures of the report.</param>
    /// <param name="name">The name of the measure the formula defines, left aside.</param>
    public static IReadOnlyList<FieldDescriptor> FieldsOf(ModelMetadata metadata, IEnumerable<CalculatedMeasure>? measures = null, string? name = null) =>
        new Scope(metadata, measures, name).Fields;

    // The references read for the group, not those read for its rows
    private static IEnumerable<FieldNode> Values(Node node) => node switch
    {
        FieldNode reference => [reference],
        NegateNode negate => Values(negate.Operand),
        NotNode not => Values(not.Operand),
        BinaryNode binary => Values(binary.Left).Concat(Values(binary.Right)),
        CallNode call when !call.Function.IsAggregation || call.By is not null => call.Arguments.SelectMany(Values),
        _ => [],
    };

    /// <summary>
    /// The formula typed by the user (fields named by caption, or by name) in its stored form, with field names.
    /// </summary>
    /// <returns>The stored formula, or null with <paramref name="error"/> worded for the end user.</returns>
    public static string? FromDisplay(
        string text,
        ModelMetadata metadata,
        out string? error,
        IEnumerable<CalculatedMeasure>? measures = null,
        string? name = null,
        IEnumerable<ReportVariable>? variables = null)
    {
        error = Check(text, metadata, out var stored, measures, name, variables)?.Message;
        return stored;
    }

    /// <summary>
    /// Checks the formula typed by the user (see <see cref="FromDisplay(string, ModelMetadata, out string?, IEnumerable{CalculatedMeasure}?, string?, IEnumerable{ReportVariable}?)"/>
    /// and <see cref="Validate"/>).
    /// </summary>
    /// <returns>
    /// Null with the <paramref name="stored"/> formula when it is valid, otherwise the problem and where it is written in
    /// <paramref name="text"/>, to point it out.
    /// </returns>
    public static FormulaProblem? Check(
        string text,
        ModelMetadata metadata,
        out string? stored,
        IEnumerable<CalculatedMeasure>? measures = null,
        string? name = null,
        IEnumerable<ReportVariable>? variables = null)
    {
        var scope = new Scope(metadata, measures, name, variables);
        // Checked as typed, so that the problems name the fields by their captions
        if (Analyze(text, metadata, scope, byCaption: true, out var tree) is { } fault)
        {
            stored = null;
            // Without a place, the whole formula is concerned
            return fault.Start < 0
                ? new FormulaProblem(fault.Message, 0, text.Length)
                : new FormulaProblem(fault.Message, fault.Start, Math.Max(fault.End - fault.Start, 0));
        }
        var references = References(tree!).Select(r => r.Text).Where(r => !IsVariable(r)).Distinct()
            .ToDictionary(reference => reference, reference => scope.Resolve(reference, byCaption: true, out _)!.Name);
        stored = Rewrite(text, reference => references.TryGetValue(reference, out var named) ? named : reference);
        return null;
    }

    // The first problem of the formula: how it is written, then the kinds of its values, then loops between measures
    private static Fault? Analyze(string formula, ModelMetadata metadata, Scope scope, bool byCaption, out Node? tree)
    {
        if (Parse(formula, out tree) is { } fault) return fault;
        fault = new Checker(formula, metadata, (string reference, out string? problem) => scope.Resolve(reference, byCaption, out problem), scope.Variable).Check(tree!)
            ?? scope.CheckCycles(tree!, byCaption);
        if (fault is not null) tree = null;
        return fault;
    }

    /// <summary>
    /// The formula as an expression of nullable doubles over a group. <paramref name="measure"/> gives the value of a
    /// measure for the group, aggregated as the model declares it; <paramref name="selector"/> the row value of a field,
    /// read inside the aggregation functions over <paramref name="rows"/> (whose elements are <paramref name="rowType"/>).
    /// A division by zero gives null.
    /// </summary>
    internal static Expression Build(
        string formula,
        Expression rows,
        Type rowType,
        Func<string, Expression> measure,
        Func<string, LambdaExpression> selector,
        bool inMemory) =>
        Parse(formula, out var tree) is { } fault
            ? throw new InvalidOperationException(fault.Message)
            : new Builder(rows, rowType, measure, selector, inMemory).Group(tree!);

    // "[Région]" → "Région" ("]]" stands for "]")
    internal static string FieldText(string token)
    {
        var text = token.StartsWith("[", StringComparison.Ordinal) ? token.Substring(1) : token;
        // Those of the name are doubled: one is left when the field is closed
        if ((text.Length - text.TrimEnd(']').Length) % 2 == 1) text = text.Substring(0, text.Length - 1);
        return text.Replace("]]", "]").Trim();
    }

    /// <summary>
    /// What a formula can refer to: the model's fields, as the report redefines its measures, and the report's own
    /// calculated measures, except the one the formula defines (<c>name</c>).
    /// </summary>
    private sealed class Scope
    {
        private readonly ModelMetadata _metadata;
        private readonly string? _name;
        private readonly CalculatedMeasure[] _measures;

        private readonly ReportVariable[] _variables;

        public Scope(ModelMetadata metadata, IEnumerable<CalculatedMeasure>? measures, string? name, IEnumerable<ReportVariable>? variables = null)
        {
            _metadata = metadata;
            _name = name;
            _variables = variables?.ToArray() ?? [];
            // Those of the related models are named as their fields are, in their formulas too
            var others = RelatedSemanticModel.OthersIn(metadata);
            string[] models = [metadata.Name, .. others];
            _measures = (measures ?? []).Where(m => m.Model == metadata.Name ? m.Name != name : others.Contains(m.Model))
                .Select(m => m.Model == metadata.Name || m.Name.StartsWith(RelatedSemanticModel.NameOf(m.Model, ""), StringComparison.Ordinal) ? m
                    : m with { Name = RelatedSemanticModel.NameOf(m.Model, m.Name) }).ToArray();
            _seen = Seen;
            FieldDescriptor[] fields =
            [
                .. metadata.Fields.Select(f => f.IsAggregated && _measures.FirstOrDefault(m => m.Name == f.Name) is { } redefined
                    ? MeasureContext.ToField(redefined, f)
                    : f),
                .. _measures.Where(m => !metadata.Fields.Any(f => f.Name == m.Name)).Select(m => MeasureContext.ToField(m) with { Model = m.Model == metadata.Name ? null : m.Model }),
            ];
            // "Margin (Budget)", or its name when that one is taken too: a caption that another field has would not tell which one is meant
            var shared = fields.GroupBy(f => f.Caption, StringComparer.CurrentCultureIgnoreCase).Where(g => g.Count() > 1).SelectMany(g => g).Where(f => f.Model is not null).ToHashSet();
            var taken = new HashSet<string>(fields.Where(f => !shared.Contains(f)).Select(f => f.Caption), StringComparer.CurrentCultureIgnoreCase);
            Fields = [.. fields.Select(f => shared.Contains(f) ? f with { Caption = Distinct(f) } : f)];

            string Distinct(FieldDescriptor field)
            {
                var caption = $"{field.Caption} ({(metadata.OtherCaptions.TryGetValue(field.Model!, out var model) ? model : field.Model)})";
                return taken.Add(caption) ? caption : field.Name;
            }

            string Seen(string model, string formula) => model == metadata.Name ? formula : Rename(formula, reference =>
            {
                var (owner, read) = RelatedSemanticModel.Locate(model, reference, models, n => metadata.Fields.Any(f => f.Name == RelatedSemanticModel.NameOf(model, n)));
                return RelatedSemanticModel.NameIn(metadata.Name, owner, read);
            });
        }

        // A formula of one of the models, with the names that this one gives
        private readonly Func<string, string, string> _seen;

        public IReadOnlyList<FieldDescriptor> Fields { get; }

        /// <returns>What the variable named by a reference (<c>@Rate</c>) holds, or null when there is none.</returns>
        public VariableDefinition? Variable(string reference) =>
            _variables.FirstOrDefault(v => v.Name == reference.Substring(1)) is { } variable ? VariableFormula.Definition(variable) : null;

        /// <returns>The field, or null with the <paramref name="problem"/> of an unknown or ambiguous reference.</returns>
        public FieldDescriptor? Resolve(string reference, bool byCaption, out string? problem)
        {
            problem = null;
            var byName = Fields.FirstOrDefault(f => f.Name == reference);
            if (byCaption)
            {
                var captioned = Fields.Where(f => string.Equals(f.Caption, reference, StringComparison.CurrentCultureIgnoreCase)).ToArray();
                if (captioned.Length > 1)
                {
                    problem = Strings.Format(Strings.FormulaAmbiguous, reference);
                    return null;
                }
                byName = captioned.SingleOrDefault() ?? byName;
            }
            if (byName is null) problem = Strings.Format(Strings.FormulaUnknownField, reference);
            return byName;
        }

        /// <summary>
        /// Refuses a measure that uses itself through others. Under its own name, the redefinition of a model's measure
        /// reads the model's one, as the query does: only the report's own measures can loop.
        /// </summary>
        public Fault? CheckCycles(Node tree, bool byCaption)
        {
            foreach (var reference in References(tree).Where(r => !IsVariable(r.Text)))
            {
                List<string> path = _name is null ? [] : [_name];
                // Checked once every reference resolves
                if (Cycle(Resolve(reference.Text, byCaption, out _)!.Name, path) is { } cycle)
                    return new Fault(Strings.Format(Strings.FormulaCycle, string.Join(" → ", cycle.Select(Caption))), reference.Start, reference.End);
            }
            return null;
        }

        private List<string>? Cycle(string current, List<string> path)
        {
            if (path.Contains(current))
                return IsModelField(current) ? null : [.. path.SkipWhile(p => p != current), current];
            var formula = _measures.FirstOrDefault(m => m.Name == current) is { } measure ? _seen(measure.Model, measure.Formula)
                : _metadata.Fields.FirstOrDefault(f => f.Name == current) is { Formula: { } declared } field ? _seen(field.Model ?? _metadata.Name, declared) : null;
            if (formula is null) return null;
            path.Add(current);
            foreach (var next in MeasureFormula.References(formula))
            {
                if (Cycle(next, path) is { } found) return found;
            }
            path.RemoveAt(path.Count - 1);
            return null;
        }

        private bool IsModelField(string name) => _metadata.Fields.Any(f => f.Name == name);

        private string Caption(string name) =>
            name == _name ? Strings.FormulaThisMeasure : "[" + (Fields.FirstOrDefault(f => f.Name == name)?.Caption ?? name) + "]";
    }

    // Replaces each field reference, keeping the rest of the text (spaces, parentheses) as the user typed it
    private static string Rewrite(string formula, Func<string, string> replace) => Rewrite(formula, (name, _) => replace(name));

    private static string Rewrite(string formula, Func<string, int, string> replace)
    {
        var text = new StringBuilder();
        var position = 0;
        // The fields after a problem stay as written
        Tokenize(formula, out var tokens);
        foreach (var token in tokens.Where(t => t.Kind == TokenKind.Field))
        {
            text.Append(formula, position, token.Start - position).Append('[').Append(replace(token.Text, token.Start).Replace("]", "]]")).Append(']');
            position = token.End;
        }
        return text.Append(formula, position, formula.Length - position).ToString();
    }

    private static IEnumerable<FieldNode> References(Node node) => node switch
    {
        FieldNode reference => [reference],
        NegateNode negate => References(negate.Operand),
        NotNode not => References(not.Operand),
        BinaryNode binary => References(binary.Left).Concat(References(binary.Right)),
        CallNode call => call.Arguments.SelectMany(References).Concat(call.By is { } by ? [by] : []),
        _ => [],
    };

    // --- Checking: what each part of the formula is, from the model's metadata only

    private enum ValueKind { Number, Text, Date, Boolean }

    /// <summary>
    /// Checks the kinds of values: a formula gives a number, a condition is a comparison, a dimension is only read row
    /// by row inside an aggregation function. With <c>groupsBy</c>, as in a variable's value computed once, an aggregation
    /// may read its value for each value of a dimension: <c>MAX([Revenue] BY [Customer])</c>. With <c>ofColumn</c>, it is the formula of a
    /// column, read row by row: it only has columns, and gives any kind of value.
    /// </summary>
    private sealed class Checker(string formula, ModelMetadata metadata, Resolver resolve, Func<string, VariableDefinition?> variable, bool groupsBy = false, bool ofColumn = false)
    {
        // The first problem found: once it is, the checking only unwinds
        private Fault? _fault;

        public Fault? Check(Node node)
        {
            Require(node, Kind(node, null), ValueKind.Number);
            return _fault;
        }

        /// <summary>Checks a condition on the groups, or read row by row with an <paramref name="aggregation"/>.</summary>
        public Fault? CheckCondition(Node node, string? aggregation)
        {
            Require(node, Kind(node, aggregation), ValueKind.Boolean);
            return _fault;
        }

        /// <summary>Checks the formula of a column, and tells the <paramref name="kind"/> of its values.</summary>
        public Fault? CheckColumn(Node node, out ValueKind kind)
        {
            kind = Kind(node, "");
            return _fault;
        }

        // aggregation: the function whose rows are being read, null at the level of the group
        private ValueKind Kind(Node node, string? aggregation)
        {
            if (_fault is not null) return ValueKind.Number;
            switch (node)
            {
                case NumberNode:
                    return ValueKind.Number;
                case TextNode:
                    return ValueKind.Text;
                case BooleanNode:
                    return ValueKind.Boolean;
                case FieldNode reference when ofColumn && IsVariable(reference.Text):
                    return Fail(Strings.FormulaVariableInColumn, reference);
                case FieldNode reference when IsVariable(reference.Text):
                    // A variable's value, the same for every row and every group
                    return variable(reference.Text) switch
                    {
                        null => Fail(Strings.Format(Strings.VariableUnknown, reference.Text.Substring(1)), reference),
                        { Kind: VariableKind.Set } => Fail(Strings.Format(Strings.FormulaSetVariable, reference.Text.Substring(1)), reference),
                        { DataType: DataType.Text } => ValueKind.Text,
                        { DataType: DataType.Date } => ValueKind.Date,
                        { DataType: DataType.Boolean } => ValueKind.Boolean,
                        _ => ValueKind.Number,
                    };
                case FieldNode reference:
                    // An unknown or ambiguous field is shown where it is written
                    if (resolve(reference.Text, out var unknown) is not { } field) return Fail(unknown!, reference);
                    if (aggregation is null)
                    {
                        if (!field.IsAggregated)
                            return Fail(Strings.Format(Strings.FormulaColumnOutsideFunction, Text(node)), node);
                        return ValueKind.Number;
                    }
                    // Read row by row, a column is the model's: what the report redefines is the measure of the group
                    field = metadata.Fields.FirstOrDefault(f => f.Name == field.Name) ?? field;
                    if (field.Kind == FieldKind.Measure)
                    {
                        if (ofColumn) return Fail(Strings.Format(Strings.FormulaMeasureInColumn, Text(node)), node);
                        if (field.IsCalculated) return Fail(Strings.Format(Strings.FormulaNotAggregatable, Text(node), aggregation), node);
                        return ValueKind.Number;
                    }
                    return field.DataType switch
                    {
                        DataType.Number => ValueKind.Number,
                        DataType.Date => ValueKind.Date,
                        DataType.Boolean => ValueKind.Boolean,
                        _ => ValueKind.Text,
                    };
                case NegateNode negate:
                    Require(negate.Operand, Kind(negate.Operand, aggregation), ValueKind.Number);
                    return ValueKind.Number;
                case NotNode not:
                    Require(not.Operand, Kind(not.Operand, aggregation), ValueKind.Boolean);
                    return ValueKind.Boolean;
                case BinaryNode { Operator: "AND" or "OR" } logical:
                    Require(logical.Left, Kind(logical.Left, aggregation), ValueKind.Boolean);
                    Require(logical.Right, Kind(logical.Right, aggregation), ValueKind.Boolean);
                    return ValueKind.Boolean;
                case BinaryNode { Operator: "+" or "-" or "*" or "/" } arithmetic:
                    Require(arithmetic.Left, Kind(arithmetic.Left, aggregation), ValueKind.Number);
                    Require(arithmetic.Right, Kind(arithmetic.Right, aggregation), ValueKind.Number);
                    return ValueKind.Number;
                case BinaryNode { Operator: "&" } joined:
                    Require(joined.Left, Kind(joined.Left, aggregation), ValueKind.Text);
                    Require(joined.Right, Kind(joined.Right, aggregation), ValueKind.Text);
                    return ValueKind.Text;
                case BinaryNode comparison:
                    Compare(comparison, Kind(comparison.Left, aggregation), Kind(comparison.Right, aggregation));
                    return ValueKind.Boolean;
                case CallNode call:
                    return Call(call, aggregation);
                default:
                    throw new ArgumentOutOfRangeException(nameof(node));
            }
        }

        private ValueKind Call(CallNode call, string? aggregation)
        {
            var function = call.Function;
            if (call.Arguments.Count < function.MinArguments || call.Arguments.Count > function.MaxArguments)
                return Fail(Strings.Format(Strings.FormulaUsage, function.Usage), call);
            if (call.By is { } by) return GroupedBy(call, by, aggregation);
            if (function.Name == "IF")
            {
                Require(call.Arguments[0], Kind(call.Arguments[0], aggregation), ValueKind.Boolean);
                // Any kind of value, the same for both
                var then = Kind(call.Arguments[1], aggregation);
                if (call.Arguments.Count < 3) return then;
                var otherwise = Kind(call.Arguments[2], aggregation);
                if (then == ValueKind.Date || otherwise == ValueKind.Date) (then, otherwise) = (DateOf(call.Arguments[1], then), DateOf(call.Arguments[2], otherwise));
                return then == otherwise || _fault is not null ? then
                    : Fail(Strings.Format(Strings.FormulaResults, Text(call.Arguments[1]), Text(call.Arguments[2])), call.Arguments[2]);
            }
            if (function.Name == "ISBLANK")
            {
                Kind(call.Arguments[0], aggregation);
                return ValueKind.Boolean;
            }
            if (ofColumn) return Fail(Strings.Format(Strings.FormulaAggregationInColumn, function.Name), call);
            if (aggregation is not null) return Fail(Strings.Format(Strings.FormulaNestedAggregation, function.Name, aggregation), call);

            // The condition (COUNT's only argument, the others' second) selects the rows
            var hasValue = function.Name != "COUNT";
            if (hasValue && call.Arguments.Count > 0)
            {
                var value = Kind(call.Arguments[0], function.Name);
                if (function.Name != "DISTINCTCOUNT") Require(call.Arguments[0], value, ValueKind.Number);
                else if (value == ValueKind.Boolean) return Fail(Strings.Format(Strings.FormulaUsage, function.Usage), call.Arguments[0]);
            }
            if (call.Arguments.Skip(hasValue ? 1 : 0).FirstOrDefault() is { } condition)
                Require(condition, Kind(condition, function.Name), ValueKind.Boolean);
            // The rows are those of one model
            if (_fault is null && References(call).Where(r => !IsVariable(r.Text)).Select(r => resolve(r.Text, out _)?.Model).Distinct().Count() > 1)
                return Fail(Strings.Format(Strings.FormulaSeveralModels, Text(call)), call);
            return ValueKind.Number;
        }

        // AGGREGATION(value BY [column]): the value of each of the column's values, aggregated
        private ValueKind GroupedBy(CallNode call, FieldNode by, string? aggregation)
        {
            var function = call.Function;
            if (!groupsBy) return Fail(Strings.FormulaByInVariables, by);
            if (function.Name is not ("SUM" or "AVERAGE" or "MIN" or "MAX")) return Fail(Strings.FormulaByFunction, by);
            if (call.Arguments.Count != 1) return Fail(Strings.Format(Strings.FormulaByUsage, function.Name), call);
            if (aggregation is not null) return Fail(Strings.Format(Strings.FormulaNestedAggregation, function.Name, aggregation), call);
            if (resolve(by.Text, out var unknown) is not { } field) return Fail(unknown!, by);
            if (metadata.Fields.FirstOrDefault(f => f.Name == field.Name)?.Kind != FieldKind.Column) return Fail(Strings.Format(Strings.FormulaByNotColumn, Text(by)), by);
            // The value is read for each of the column's values, as a measure is for each group
            Require(call.Arguments[0], Kind(call.Arguments[0], null), ValueKind.Number);
            return ValueKind.Number;
        }

        private void Compare(BinaryNode comparison, ValueKind left, ValueKind right)
        {
            if (left == ValueKind.Date || right == ValueKind.Date) (left, right) = (DateOf(comparison.Left, left), DateOf(comparison.Right, right));
            if (_fault is not null) return;
            if (left != right)
                Fail(Strings.Format(Strings.FormulaMismatch, Text(comparison.Left), Text(comparison.Right)), comparison);
            else if (left is ValueKind.Text or ValueKind.Boolean && comparison.Operator is not ("=" or "<>"))
                Fail(Strings.Format(Strings.FormulaEqualityOnly, Text(comparison)), comparison);
        }

        // Next to a date, one is written as a text: "2024-12-31"
        private ValueKind DateOf(Node node, ValueKind kind)
        {
            if (node is not TextNode text) return kind;
            if (!DateTime.TryParse(text.Value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _))
                Fail(Strings.Format(Strings.FormulaNotADate, Text(text)), text);
            return ValueKind.Date;
        }

        private void Require(Node node, ValueKind actual, ValueKind expected)
        {
            if (_fault is not null || actual == expected) return;
            // Its results are what does not fit
            while (node is CallNode { Function.Name: "IF" } call) node = call.Arguments[1];
            Fail(Strings.Format(expected switch
            {
                ValueKind.Boolean => Strings.FormulaNotACondition,
                ValueKind.Text => Strings.FormulaNotAText,
                _ => Strings.FormulaNotANumber,
            }, Text(node)), node);
        }

        private string Text(Node node) => formula[node.Start..node.End].Trim();

        // Only the first problem is kept, as when checking stopped there
        private ValueKind Fail(string message, Node node)
        {
            _fault ??= new Fault(message, node.Start, node.End);
            return ValueKind.Number;
        }
    }

    private delegate FieldDescriptor? Resolver(string reference, out string? problem);

    // --- Building: the checked formula as an expression of the query

    // exact: numbers of decimals stay so, as the values of a column that visuals group by (99.99 * 3 is 299.97); the measures are doubles
    private sealed class Builder(Expression rows, Type rowType, Func<string, Expression> measure, Func<string, LambdaExpression> selector, bool inMemory, bool exact = false)
    {
        private static readonly ConstantExpression Empty = Expression.Constant(null, typeof(double?));

        // The value for the group: measures are aggregated as declared, functions read the rows
        public Expression Group(Node node) => node switch
        {
            NumberNode number => Expression.Constant(number.Value, typeof(double?)),
            TextNode text => Expression.Constant(text.Value),
            FieldNode reference => Number(measure(reference.Text)),
            CallNode { Function.IsAggregation: true } call => Aggregate(call),
            _ => Combine(node, Group),
        };

        // The value for one row of the group
        public Expression Row(Node node, ParameterExpression row) => node switch
        {
            NumberNode number => Expression.Constant(number.Value, typeof(double?)),
            TextNode text => Expression.Constant(text.Value),
            FieldNode reference => new ParameterReplacer(selector(reference.Text), row).Body,
            _ => Combine(node, n => Row(n, row)),
        };

        // Operators, comparisons and IF, built the same way for the group and for its rows
        private Expression Combine(Node node, Func<Node, Expression> build)
        {
            switch (node)
            {
                case BooleanNode boolean:
                    return Expression.Constant(boolean.Value);
                case NegateNode negate:
                    return Expression.Negate(Exact(build(negate.Operand)));
                case NotNode not:
                    return Expression.Not(Condition(build(not.Operand)));
                case CallNode { Function.Name: "IF" } call:
                    var (then, otherwise) = Results(build(call.Arguments[1]), call.Arguments.Count > 2 ? build(call.Arguments[2]) : null);
                    return Expression.Condition(Condition(build(call.Arguments[0])), then, otherwise);
                case CallNode { Function.Name: "ISBLANK" } call:
                    var value = build(call.Arguments[0]);
                    return value.Type.IsValueType && Nullable.GetUnderlyingType(value.Type) is null
                        ? Expression.Constant(false)
                        : Expression.Equal(value, Expression.Constant(null, value.Type));
                case BinaryNode { Operator: "&" } joined:
                    return Expression.Add(TextOf(build(joined.Left)), TextOf(build(joined.Right)), JoinTexts);
                case BinaryNode { Operator: "AND" or "OR" } logical:
                    var (first, second) = (Condition(build(logical.Left)), Condition(build(logical.Right)));
                    return logical.Operator == "AND" ? Expression.AndAlso(first, second) : Expression.OrElse(first, second);
                case BinaryNode { Operator: "+" or "-" or "*" or "/" } arithmetic:
                    var (left, right) = Numbers(build(arithmetic.Left), build(arithmetic.Right));
                    return arithmetic.Operator switch
                    {
                        "+" => Expression.Add(left, right),
                        "-" => Expression.Subtract(left, right),
                        "*" => Expression.Multiply(left, right),
                        _ => Divide(left, right),
                    };
                case BinaryNode comparison:
                    return Compare(comparison.Operator, build(comparison.Left), build(comparison.Right));
                default:
                    throw new ArgumentOutOfRangeException(nameof(node));
            }
        }

        private Expression Aggregate(CallNode call)
        {
            var row = Expression.Parameter(rowType, "r");
            var function = call.Function.Name;
            var arguments = call.Arguments;
            var condition = (function == "COUNT" ? arguments.FirstOrDefault() : arguments.Skip(1).FirstOrDefault()) is { } filter
                ? Condition(Row(filter, row))
                : null;
            Expression Where(Expression? test) =>
                test is null ? rows : Expression.Call(typeof(Enumerable), nameof(Enumerable.Where), [rowType], rows, Expression.Lambda(test, row));

            if (function == "COUNT")
                return Number(Expression.Call(typeof(Enumerable), nameof(Enumerable.Count), [rowType], Where(condition)));
            if (function == "DISTINCTCOUNT")
            {
                // Missing values are not counted, as in SQL's COUNT(DISTINCT ...)
                var value = Row(arguments[0], row);
                var present = value.Type.IsValueType && Nullable.GetUnderlyingType(value.Type) is null
                    ? null
                    : Expression.NotEqual(value, Expression.Constant(null, value.Type));
                var kept = present is null ? condition : condition is null ? present : Expression.AndAlso(present, condition);
                var values = Expression.Call(typeof(Enumerable), nameof(Enumerable.Select), [rowType, value.Type], Where(kept), Expression.Lambda(value, row));
                var distinct = Expression.Call(typeof(Enumerable), nameof(Enumerable.Distinct), [value.Type], values);
                return Number(Expression.Call(typeof(Enumerable), nameof(Enumerable.Count), [value.Type], distinct));
            }

            // The rows outside the condition give no value: ignored by the sum, the average, the minimum and the maximum
            var number = Number(Row(arguments[0], row));
            if (condition is not null) number = Expression.Condition(condition, number, Empty);
            var method = function switch
            {
                "SUM" => nameof(Enumerable.Sum),
                "AVERAGE" => nameof(Enumerable.Average),
                "MIN" => nameof(Enumerable.Min),
                _ => nameof(Enumerable.Max),
            };
            return Expression.Call(typeof(Enumerable), method, [rowType], rows, Expression.Lambda(number, row));
        }

        private static readonly System.Reflection.MethodInfo JoinTexts = typeof(string).GetMethod(nameof(string.Concat), [typeof(string), typeof(string)])!;

        private static Expression Number(Expression value) =>
            value.Type == typeof(double?) ? value : Expression.Convert(value, typeof(double?));

        // Missing when divided by zero. SQLite holds decimals as texts, where 0 is not 0.0: equal ones are compared as doubles
        private static ConditionalExpression Divide(Expression left, Expression right) => Expression.Condition(
            Expression.Equal(Number(right), Expression.Constant(0d, typeof(double?))), Expression.Constant(null, right.Type), Expression.Divide(left, right));

        private Expression Exact(Expression value) =>
            exact && Nullable.GetUnderlyingType(value.Type) is var type && (type ?? value.Type) == typeof(decimal)
                ? type is null ? Expression.Convert(value, typeof(decimal?)) : value
                : Number(value);

        // Two numbers of the same type: decimals with decimals, whole numbers and the numbers written in the formula, doubles otherwise
        private (Expression Left, Expression Right) Numbers(Expression left, Expression right)
        {
            var (first, second) = (Exact(left), Exact(right));
            if (first.Type == second.Type) return (first, second);
            return first.Type == typeof(decimal?)
                ? AsDecimal(right) is { } other ? (first, other) : (Number(first), second)
                : AsDecimal(left) is { } one ? (one, second) : (first, Number(second));
        }

        private static Expression? AsDecimal(Expression value)
        {
            switch (value)
            {
                case ConstantExpression { Value: null }:
                    return Expression.Constant(null, typeof(decimal?));
                // As it is written: 0.1, not the double next to it
                case ConstantExpression { Value: double number }:
                    return Math.Abs(number) < 1e28 ? Expression.Constant((decimal)number, typeof(decimal?)) : null;
                // What was computed from these: 1 + 0.2
                case UnaryExpression { NodeType: ExpressionType.Negate } negate:
                    return AsDecimal(negate.Operand) is { } operand ? Expression.Negate(operand) : null;
                case UnaryExpression { NodeType: ExpressionType.Convert } convert when TypeMapping.IsInteger(convert.Operand.Type):
                    return Expression.Convert(convert.Operand, typeof(decimal?));
                case BinaryExpression { NodeType: ExpressionType.Add or ExpressionType.Subtract or ExpressionType.Multiply } computed:
                    return AsDecimal(computed.Left) is { } left && AsDecimal(computed.Right) is { } right ? Expression.MakeBinary(computed.NodeType, left, right) : null;
                // Those of the formula (see Divide), not the ones that a column of the model is computed with
                case ConditionalExpression
                {
                    Test: BinaryExpression { NodeType: ExpressionType.Equal, Right: ConstantExpression { Value: 0d } } test,
                    IfTrue: ConstantExpression { Value: null },
                    IfFalse: BinaryExpression { NodeType: ExpressionType.Divide } division,
                } when test.Left == division.Right:
                    return AsDecimal(division.Left) is { } divided && AsDecimal(division.Right) is { } divisor ? Divide(divided, divisor) : null;
                case ConditionalExpression choice:
                    return AsDecimal(choice.IfTrue) is { } then && AsDecimal(choice.IfFalse) is { } otherwise ? Expression.Condition(choice.Test, then, otherwise) : null;
                default:
                    return TypeMapping.IsInteger(value.Type) ? Expression.Convert(value, typeof(decimal?)) : null;
            }
        }

        // What IF gives either way, of the same type; missing without the second one
        private (Expression Then, Expression Otherwise) Results(Expression then, Expression? otherwise)
        {
            if (otherwise is null)
            {
                then = IsNumber(then.Type) ? Exact(then) : AsNullable(then);
                return (then, Expression.Constant(null, then.Type));
            }
            if (IsNumber(then.Type) && IsNumber(otherwise.Type)) return Numbers(then, otherwise);
            // A text that IF gives is not one of those of an enum
            return IsText(then.Type) && IsText(otherwise.Type) && then.Type != otherwise.Type
                ? (TextOf(then), TextOf(otherwise))
                : Align(then, otherwise);
        }

        private Expression TextOf(Expression value) => ColumnExpressions.TextOf(value, inMemory);

        private static bool IsText(Type type) => TypeMapping.ToDataType(type) == DataType.Text;

        private static Expression AsNullable(Expression value) =>
            value.Type.IsValueType && Nullable.GetUnderlyingType(value.Type) is null ? Expression.Convert(value, typeof(Nullable<>).MakeGenericType(value.Type)) : value;

        private static Expression Condition(Expression value) =>
            value.Type == typeof(bool) ? value : Expression.Equal(value, Expression.Constant(true, value.Type));

        private Expression Compare(string comparison, Expression left, Expression right)
        {
            if (IsNumber(left.Type) || IsNumber(right.Type)) (left, right) = Numbers(left, right);
            else (left, right) = Align(left, right);
            if (!inMemory && comparison is ("=" or "<>") && left.Type == typeof(decimal?)) (left, right) = (Number(left), Number(right));
            var compared = comparison switch
            {
                "=" => Expression.Equal(left, right),
                "<>" => Expression.NotEqual(left, right),
                "<" => Expression.LessThan(left, right),
                "<=" => Expression.LessThanOrEqual(left, right),
                ">" => Expression.GreaterThan(left, right),
                _ => Expression.GreaterThanOrEqual(left, right),
            };
            // The value of a column: no for a missing one, where a database would answer neither yes nor no
            return !exact || comparison is "=" or "<>" ? compared
                : new[] { right, left }.Where(MayBeMissing).Aggregate(compared, (test, value) =>
                    Expression.AndAlso(Expression.NotEqual(value, Expression.Constant(null, value.Type)), test));
        }

        private static bool MayBeMissing(Expression value) => value switch
        {
            ConstantExpression constant => constant.Value is null,
            UnaryExpression { NodeType: ExpressionType.Convert } convert => MayBeMissing(convert.Operand),
            _ => Nullable.GetUnderlyingType(value.Type) is not null,
        };

        // A text written in the formula takes the type of the value it is compared with (a date, an enum...), and a
        // value compared with a nullable one becomes nullable
        private (Expression, Expression) Align(Expression left, Expression right)
        {
            if (left.Type == typeof(string) && right.Type != typeof(string)) left = Read(left, right.Type) ?? left;
            else if (right.Type == typeof(string) && left.Type != typeof(string)) right = Read(right, left.Type) ?? right;
            if (left.Type != right.Type)
            {
                if (Nullable.GetUnderlyingType(right.Type) == left.Type) left = Expression.Convert(left, right.Type);
                else if (Nullable.GetUnderlyingType(left.Type) == right.Type) right = Expression.Convert(right, left.Type);
            }
            if (left.Type == right.Type) return (left, right);
            // An enum next to a column of texts, or to a text that is none of its values
            if (IsText(left.Type) && IsText(right.Type)) return (TextOf(left), TextOf(right));
            throw new VisualQueryException(Strings.FormulaDatesDiffer);
        }

        // The texts written in the formula as values of a type, those that IF chooses from too; null when one is not
        private static Expression? Read(Expression text, Type type)
        {
            switch (text)
            {
                case ConstantExpression { Value: string written }:
                    return InvariantValue.TryParse(written, type, out var value) ? Expression.Constant(value, type) : null;
                case ConstantExpression { Value: null }:
                    return Expression.Constant(null, type);
                case ConditionalExpression choice:
                    // Either may be missing
                    var optional = type.IsValueType && Nullable.GetUnderlyingType(type) is null ? typeof(Nullable<>).MakeGenericType(type) : type;
                    return Read(choice.IfTrue, optional) is { } then && Read(choice.IfFalse, optional) is { } otherwise ? Expression.Condition(choice.Test, then, otherwise) : null;
                default:
                    return null;
            }
        }

        private static bool IsNumber(Type type)
        {
            type = Nullable.GetUnderlyingType(type) ?? type;
            return (type.IsPrimitive && type != typeof(bool) && type != typeof(char)) || type == typeof(decimal);
        }
    }

    private sealed class ParameterReplacer(LambdaExpression lambda, ParameterExpression to) : ExpressionVisitor
    {
        // What is shared stays so: AsDecimal recognizes a division by the divisor that its test shares
        private readonly Dictionary<Expression, Expression> _visited = [];

        public Expression Body => Visit(lambda.Body);

        [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(node))]
        public override Expression? Visit(Expression? node)
        {
            if (node is null) return null;
            if (!_visited.TryGetValue(node, out var visited)) _visited[node] = visited = base.Visit(node)!;
            return visited;
        }

        protected override Expression VisitParameter(ParameterExpression node) => node == lambda.Parameters[0] ? to : node;
    }

    // --- Parsing:
    //     condition  := conjunction (OR conjunction)*      conjunction := negation (AND negation)*
    //     negation   := NOT negation | comparison           comparison  := text (('=' | '<>' | '<' | '<=' | '>' | '>=') text)?
    //     text       := expression ('&' expression)*
    //     expression := term (('+' | '-') term)*           term        := factor (('*' | '/') factor)*
    //     factor     := number | "text" | TRUE | FALSE | [field] | FUNCTION '(' (condition (';' condition)*)? ')'
    //                 | '(' condition ')' | '-' factor

    // Problems are returned rather than thrown: a formula is checked at every key typed, and a debugger slows down, or
    // stops, at every exception thrown
    private static Fault? Parse(string formula, out Node? tree)
    {
        tree = null;
        if (Tokenize(formula, out var tokens) is { } fault) return fault;
        if (tokens.Count == 1) return new Fault(Strings.FormulaEmpty, 0, formula.Length);
        var parser = new Parser(tokens);
        var node = parser.Condition();
        if (parser.Current.Kind != TokenKind.End) parser.Unexpected();
        if (parser.Fault is null) tree = node;
        return parser.Fault;
    }

    private sealed class Parser(List<Token> tokens)
    {
        private int _index;

        /// <summary>The first problem found: from then on, the parser only sees the end of the formula, and unwinds.</summary>
        public Fault? Fault { get; private set; }

        public Token Current => Fault is null ? tokens[_index] : tokens[^1];

        private int End => _index == 0 ? 0 : tokens[_index - 1].End;

        public Node Condition()
        {
            var node = Conjunction();
            while (IsWord("OR"))
            {
                Next();
                node = new BinaryNode("OR", node, Conjunction(), node.Start, End);
            }
            return node;
        }

        private Node Conjunction()
        {
            var node = Negation();
            while (IsWord("AND"))
            {
                Next();
                node = new BinaryNode("AND", node, Negation(), node.Start, End);
            }
            return node;
        }

        private Node Negation()
        {
            if (!IsWord("NOT")) return Comparison();
            var start = Next().Start;
            var operand = Negation();
            return new NotNode(operand, start, End);
        }

        private Node Comparison()
        {
            var node = Joined();
            if (Current.Kind != TokenKind.Comparison) return node;
            var op = Next().Text;
            return new BinaryNode(op, node, Joined(), node.Start, End);
        }

        private Node Joined()
        {
            var node = Expression();
            while (Current is { Kind: TokenKind.Operator, Text: "&" })
            {
                Next();
                node = new BinaryNode("&", node, Expression(), node.Start, End);
            }
            return node;
        }

        private Node Expression()
        {
            var node = Term();
            while (Current.Kind == TokenKind.Operator && Current.Text is "+" or "-")
            {
                var op = Next().Text;
                node = new BinaryNode(op, node, Term(), node.Start, End);
            }
            return node;
        }

        private Node Term()
        {
            var node = Factor();
            while (Current.Kind == TokenKind.Operator && Current.Text is "*" or "/")
            {
                var op = Next().Text;
                node = new BinaryNode(op, node, Factor(), node.Start, End);
            }
            return node;
        }

        private Node Factor()
        {
            var token = Current;
            switch (token.Kind)
            {
                case TokenKind.Number:
                    Next();
                    return new NumberNode(double.Parse(token.Text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture), token.Start, token.End);
                case TokenKind.Text:
                    Next();
                    return new TextNode(token.Text, token.Start, token.End);
                case TokenKind.Field:
                    Next();
                    return new FieldNode(token.Text, token.Start, token.End);
                case TokenKind.Word when IsWord("TRUE") || IsWord("FALSE"):
                    Next();
                    return new BooleanNode(IsWord("TRUE", token), token.Start, token.End);
                case TokenKind.Word:
                    return Call();
                case TokenKind.Operator when token.Text == "-":
                    Next();
                    var operand = Factor();
                    return new NegateNode(operand, token.Start, End);
                case TokenKind.Open:
                    Next();
                    var inner = Condition();
                    if (Current.Kind != TokenKind.Close) return MissingParenthesis();
                    Next();
                    return inner;
                case TokenKind.End:
                    return Fail(Strings.Format(Strings.FormulaExpectedOperand, token.Start + 1), token);
                default:
                    return Unexpected();
            }
        }

        private Node Call()
        {
            var name = Next();
            if (FindFunction(name.Text) is not { } function) return Fail(Strings.Format(Strings.FormulaUnknownFunction, name.Text), name);
            if (Current.Kind != TokenKind.Open) return Fail(Strings.Format(Strings.FormulaUsage, function.Usage), name);
            Next();
            var arguments = new List<Node>();
            FieldNode? by = null;
            if (Current.Kind != TokenKind.Close)
            {
                arguments.Add(Condition());
                if (IsWord("BY"))
                {
                    Next();
                    if (Current.Kind != TokenKind.Field) return Fail(Strings.Format(Strings.FormulaByUsage, function.Name), Current);
                    var dimension = Next();
                    by = new FieldNode(dimension.Text, dimension.Start, dimension.End);
                }
                while (Current.Kind == TokenKind.Separator)
                {
                    Next();
                    arguments.Add(Condition());
                }
            }
            if (Current.Kind != TokenKind.Close) return MissingParenthesis();
            Next();
            return new CallNode(function, arguments, name.Start, End) { By = by };
        }

        private Node MissingParenthesis() =>
            Current.Kind == TokenKind.End ? Fail(Strings.FormulaMissingParenthesis, Current) : Unexpected();

        public Node Unexpected() => Fail(Strings.Format(Strings.FormulaUnexpected, Current.Text, Current.Start + 1), Current);

        // Only the first problem is kept; the node returned stands for what could not be read
        private Node Fail(string message, Token token)
        {
            Fault ??= new Fault(message, token.Start, token.End);
            return new NumberNode(0, token.Start, token.End);
        }

        private bool IsWord(string word, Token? token = null) =>
            (token ?? Current) is { Kind: TokenKind.Word } t && string.Equals(t.Text, word, StringComparison.OrdinalIgnoreCase);

        private Token Next()
        {
            var token = Current;
            if (Fault is null) _index++;
            return token;
        }
    }

    // The tokens, ending with End; with a problem, those read before it
    private static Fault? Tokenize(string formula, out List<Token> tokens)
    {
        tokens = [];
        Fault? fault = null;
        var i = 0;
        while (fault is null && i < formula.Length)
        {
            var c = formula[i];
            var start = i;
            if (char.IsWhiteSpace(c))
            {
                i++;
                continue;
            }
            if (Compat.IsAsciiDigit(c) || (c == '.' && i + 1 < formula.Length && Compat.IsAsciiDigit(formula[i + 1])))
            {
                while (i < formula.Length && (Compat.IsAsciiDigit(formula[i]) || formula[i] == '.')) i++;
                var number = formula[start..i];
                // "0,5" is a decimal comma rather than two arguments
                if (i + 1 < formula.Length && formula[i] == ',' && Compat.IsAsciiDigit(formula[i + 1]))
                    fault = new Fault(Strings.FormulaDecimalComma, start, i + 2);
                else if (number.Count(ch => ch == '.') > 1)
                    fault = new Fault(Strings.Format(Strings.FormulaUnexpected, number, start + 1), start, i);
                else
                    tokens.Add(new Token(TokenKind.Number, number, start, i));
            }
            else if (c is '[' or '"')
            {
                // [field] or "text", the closing character doubled inside
                var close = c == '[' ? ']' : '"';
                var text = new StringBuilder();
                i++;
                while (true)
                {
                    if (i >= formula.Length)
                    {
                        fault = new Fault(c == '[' ? Strings.FormulaMissingBracket : Strings.FormulaMissingQuote, start, formula.Length);
                        break;
                    }
                    if (formula[i] == close)
                    {
                        if (i + 1 < formula.Length && formula[i + 1] == close)
                        {
                            text.Append(close);
                            i += 2;
                            continue;
                        }
                        i++;
                        break;
                    }
                    text.Append(formula[i++]);
                }
                if (fault is null)
                    tokens.Add(c == '[' ? new Token(TokenKind.Field, text.ToString().Trim(), start, i) : new Token(TokenKind.Text, text.ToString(), start, i));
            }
            else if (Compat.IsAsciiLetter(c))
            {
                while (i < formula.Length && (Compat.IsAsciiLetterOrDigit(formula[i]) || formula[i] == '_')) i++;
                tokens.Add(new Token(TokenKind.Word, formula[start..i], start, i));
            }
            else if (c is '<' or '>' or '=')
            {
                i++;
                if (c != '=' && i < formula.Length && (formula[i] == '=' || (c == '<' && formula[i] == '>'))) i++;
                tokens.Add(new Token(TokenKind.Comparison, formula[start..i], start, i));
            }
            else
            {
                TokenKind? kind = c switch
                {
                    '+' or '-' or '*' or '/' or '&' => TokenKind.Operator,
                    '(' => TokenKind.Open,
                    ')' => TokenKind.Close,
                    ';' or ',' => TokenKind.Separator,
                    _ => null,
                };
                if (kind is null) fault = new Fault(Strings.Format(Strings.FormulaUnexpected, c, i + 1), i, i + 1);
                else tokens.Add(new Token(kind.Value, c.ToString(), start, ++i));
            }
        }
        tokens.Add(new Token(TokenKind.End, "", formula.Length, formula.Length));
        return fault;
    }

    private enum TokenKind { Number, Text, Field, Word, Operator, Comparison, Open, Close, Separator, End }

    private sealed record Token(TokenKind Kind, string Text, int Start, int End);

    // Each node knows where it is written, to quote it in the problems
    private abstract record Node(int Start, int End);

    private sealed record NumberNode(double Value, int Start, int End) : Node(Start, End);

    private sealed record TextNode(string Value, int Start, int End) : Node(Start, End);

    private sealed record BooleanNode(bool Value, int Start, int End) : Node(Start, End);

    private sealed record FieldNode(string Text, int Start, int End) : Node(Start, End);

    private sealed record NegateNode(Node Operand, int Start, int End) : Node(Start, End);

    private sealed record NotNode(Node Operand, int Start, int End) : Node(Start, End);

    /// <summary>An arithmetic operator, &amp;, a comparison, AND or OR.</summary>
    private sealed record BinaryNode(string Operator, Node Left, Node Right, int Start, int End) : Node(Start, End);

    private sealed record CallNode(FormulaFunction Function, IReadOnlyList<Node> Arguments, int Start, int End) : Node(Start, End)
    {
        /// <summary>The dimension for each value of which the argument is read: <c>MAX([Revenue] BY [Customer])</c>.</summary>
        public FieldNode? By { get; init; }
    }

    /// <summary>A problem of the formula, worded for the end user, with where it is written (-1 when unknown).</summary>
    private sealed record Fault(string Message, int Start = -1, int End = -1);
}

/// <summary>A function of the <see cref="MeasureFormula"/> formulas, with its usage and description for the end user.</summary>
public sealed record FormulaFunction(string Name, int MinArguments, int MaxArguments)
{
    /// <summary>Whether it computes one value from the rows of a group (SUM); the others go anywhere, on each row too (IF, ISBLANK).</summary>
    public bool IsAggregation => Name is not ("IF" or "ISBLANK");

    /// <summary>How to write it, such as <c>SUM(value; condition)</c>, in the EasyBI language.</summary>
    public string Usage => Strings.Named("FormulaUsage" + Name);

    /// <summary>What it computes in a few words ("Sum"), in the EasyBI language.</summary>
    public string Summary => Strings.Named("FormulaSummary" + Name);

    /// <summary>What it computes, in the EasyBI language.</summary>
    public string Description => Strings.Named("FormulaDescription" + Name);
}

/// <summary>A problem of a formula, worded for the end user, and where it is written in the formula.</summary>
public sealed record FormulaProblem(string Message, int Start, int Length);
