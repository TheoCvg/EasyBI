using EasyBI.Resources;

namespace EasyBI;

/// <summary>
/// Checks that a loaded report matches the available models: a JSON file may
/// reference a model or a field that has since been renamed.
/// </summary>
public static class ReportValidator
{
    /// <returns>The problems found, worded for the end user (empty when the report is consistent).</returns>
    public static IReadOnlyList<string> Validate(ReportDefinition report, IEnumerable<ModelMetadata> models)
    {
        var declared = models.ToDictionary(m => m.Name);
        var seen = declared.ToDictionary(m => m.Key, m => ColumnContext.Apply(m.Value, report.Columns));
        // The formula of a column, a hierarchy or a filter of the page only has fields of its own model
        var byName = seen.ToDictionary(m => m.Key, m => RelatedSemanticModel.PartOf(m.Value, m.Key));
        var problems = new List<string>();

        foreach (var visual in report.Visuals)
        {
            var where = string.IsNullOrWhiteSpace(visual.Title)
                ? Strings.Format(Strings.ReportUntitledVisual, visual.Type)
                : Strings.Format(Strings.ReportTitledVisual, visual.Title);
            // A text may write braces: only the other references must name a variable
            var used = VariableReferences.UsedBy(visual with { Title = "", Text = null, Format = null });
            foreach (var name in used.Where(n => !report.Variables.Any(v => v.Name == n)))
                problems.Add(Strings.Format(Strings.ReportUnknownVariable, where, name));
            // Text, image and variable visuals carry their content and reference no model
            if (visual.Type.IsContent()) continue;
            if (!seen.TryGetValue(visual.Model, out var model))
            {
                problems.Add(Strings.Format(Strings.ReportUnknownModel, where, visual.Model));
                continue;
            }
            foreach (var axis in visual.Axis.Append(visual.Legend).OfType<FieldRef>())
            {
                CheckColumn(model, axis.Field, axis.Grain, where, problems);
                if (axis.Hierarchy is not { } name) continue;
                if (Drilling.Find(HierarchyContext.Apply(model, report.Hierarchies), name) is not { } hierarchy) problems.Add(Strings.Format(Strings.ReportUnknownHierarchy, where, name));
                else if (hierarchy.Levels.All(l => l.Key != axis.Key)) problems.Add(Strings.Format(Strings.ReportNotALevel, where, axis.Field, hierarchy.Caption));
            }
            // The report's calculated measures are checked once, below
            string[] calculated =
            [
                .. report.Measures.Where(m => m.Model == visual.Model || model.Fields.Any(f => f.Model == m.Model)).Select(m => RelatedSemanticModel.NameIn(visual.Model, m.Model, m.Name)),
            ];
            foreach (var value in visual.Measures.Where(v => !calculated.Contains(v.Measure)))
                FindField(model, value.Measure, where, problems);
            // Grouped by and aggregated, a column gives two columns of the result: only the aggregation tells them apart
            var groups = visual.Axis.Append(visual.Legend).Select(g => g?.Key).ToArray();
            var tooltip = Tooltips.Has(visual.Type) ? visual.Tooltip?.Values ?? [] : [];
            foreach (var name in visual.Measures.Concat(tooltip).Where(v => v.Aggregation is null && groups.Contains(v.Measure)).Select(v => v.Measure).Distinct())
                problems.Add(Strings.Format(Strings.ReportGroupedAndAggregated, where, name));
            foreach (var filter in visual.Filters)
                CheckFilter(model, filter, where, problems, calculated);

            if (visual.Sort is { } sort)
            {
                var keys = visual.Axis.Append(visual.Legend).OfType<FieldRef>().Select(f => f.Key)
                    .Concat(visual.Measures.Select(v => v.Key));
                if (!keys.Contains(sort.Key))
                    problems.Add(Strings.Format(Strings.ReportSortNotDisplayed, where, sort.Key));
            }
        }

        foreach (var filter in report.Filters)
        {
            if (!byName.TryGetValue(filter.Model, out var model))
                problems.Add(Strings.Format(Strings.ReportUnknownModel, Strings.ReportFilter, filter.Model));
            else
                CheckFilter(model, filter.Filter, Strings.ReportFilter, problems);
        }
        foreach (var (page, index) in report.Pages.Select((p, i) => (p, i)))
        {
            var name = string.IsNullOrWhiteSpace(page.Title) ? Strings.Format(Strings.ReportUntitledPage, index + 1) : page.Title;
            if (report.Pages.Take(index).Any(p => p.Id == page.Id)) problems.Add(Strings.Format(Strings.ReportPageId, name));
            var where = Strings.Format(Strings.ReportPageFilter, name);
            foreach (var filter in page.Filters)
            {
                if (!byName.TryGetValue(filter.Model, out var model)) problems.Add(Strings.Format(Strings.ReportUnknownModel, where, filter.Model));
                else CheckFilter(model, filter.Filter, where, problems);
            }
        }

        foreach (var measure in report.Measures)
        {
            var where = Strings.Format(Strings.ReportCalculatedMeasure, measure.Caption.Length > 0 ? measure.Caption : measure.Name);
            if (!seen.TryGetValue(measure.Model, out var model))
                problems.Add(Strings.Format(Strings.ReportUnknownModel, where, measure.Model));
            else if (MeasureFormula.Validate(measure.Formula, model, report.Measures, measure.Name, report.Variables) is { } problem)
                problems.Add(Strings.Format(Strings.ReportInvalidFormula, where, problem));
        }

        foreach (var column in report.Columns)
        {
            var where = Strings.Format(Strings.ReportColumn, column.Caption.Length > 0 ? column.Caption : column.Name);
            if (!byName.TryGetValue(column.Model, out var model))
                problems.Add(Strings.Format(Strings.ReportUnknownModel, where, column.Model));
            else if (declared[column.Model].Fields.Any(f => f.Name == column.Name) || report.Columns.First(c => (c.Model, c.Name) == (column.Model, column.Name)) != column)
                problems.Add(Strings.Format(Strings.ReportColumnName, where, column.Name));
            else if (column is { From: { } from, Field: "", Formula: null, Groups: null, Bins: null })
            {
                // The models related to this one are those whose fields it has
                if (!RelatedSemanticModel.OthersIn(seen[column.Model]).Contains(from.Model) || !byName.TryGetValue(from.Model, out var related))
                    problems.Add(Strings.Format(Strings.ReportUnknownModel, where, from.Model));
                else if (report.Measures.All(m => (m.Model, m.Name) != (from.Model, from.Field))) FindField(related, from.Field, where, problems);
            }
            else if (column is { Formula: { } formula, Field: "", Groups: null, Bins: null })
            {
                if (ColumnFormula.Validate(formula, model) is { } invalid) problems.Add(Strings.Format(Strings.ReportInvalidFormula, where, invalid));
            }
            else if (model.Fields.All(f => f.Name != column.Name) && RequireColumn(model, column.Field, where, problems) is not null)
                problems.Add(Strings.Format(Strings.ReportColumnInvalid, where, column.Field));
        }

        foreach (var hierarchy in report.Hierarchies)
        {
            var where = Strings.Format(Strings.ReportHierarchy, hierarchy.Caption.Length > 0 ? hierarchy.Caption : hierarchy.Name);
            if (!byName.TryGetValue(hierarchy.Model, out var model))
            {
                problems.Add(Strings.Format(Strings.ReportUnknownModel, where, hierarchy.Model));
                continue;
            }
            if (hierarchy.Levels.Select(l => l.Key).Distinct().Count() < Math.Max(2, hierarchy.Levels.Count)) problems.Add(Strings.Format(Strings.ReportHierarchyLevels, where));
            if (Drilling.Find(model, hierarchy.Name) is not null || report.Hierarchies.First(h => (h.Model, h.Name) == (hierarchy.Model, hierarchy.Name)) != hierarchy)
                problems.Add(Strings.Format(Strings.ReportHierarchyName, where, hierarchy.Name));
            foreach (var level in hierarchy.Levels) CheckColumn(model, level.Field, level.Grain, where, problems);
        }

        foreach (var variable in report.Variables)
        {
            var where = Strings.Format(Strings.ReportVariable, variable.Name);
            if (!ReportVariable.IsValidName(variable.Name))
                problems.Add(Strings.Format(Strings.ReportInvalidVariableName, where));
            // A parameter reads no field: its model does not matter
            if (!byName.TryGetValue(variable.Model, out var model))
            {
                if (VariableFormula.Read(variable.Formula)?.Kind != VariableKind.Parameter)
                {
                    problems.Add(Strings.Format(Strings.ReportUnknownModel, where, variable.Model));
                    continue;
                }
                model = new ModelMetadata(variable.Model, "", []);
            }
            if (VariableFormula.Validate(variable.Formula, model, report.Measures, variable.Name, report.Variables) is { } problem)
                problems.Add(Strings.Format(Strings.ReportInvalidFormula, where, problem));
        }
        return problems;
    }

    // measures: the calculated measures a filter may compare, or null where aggregated values cannot filter (the report's
    // filters, and the alternatives of an AnyOf filter, which keep rows)
    private static void CheckFilter(ModelMetadata model, FilterSpec filter, string where, List<string> problems, IReadOnlyCollection<string>? measures = null)
    {
        if (filter.Operator == FilterOperator.AnyOf)
        {
            foreach (var alternative in (filter.Alternatives ?? []).SelectMany(group => group))
                CheckFilter(model, alternative, where, problems);
        }
        else if (filter.Operator.IsRanking())
        {
            CheckColumn(model, filter.Field, filter.Grain, where, problems);
            if (measures is null) problems.Add(Strings.Format(Strings.ReportTopFilterOnReport, where, filter.Field));
            else if (filter.By is not { } by || TopFilters.Count(filter) is null && !filter.Values.Any(v => VariableReferences.NameOf(v) is not null))
                problems.Add(where + ": " + Strings.Format(Strings.TopFilterIncomplete, filter.Field));
            else if (!measures.Contains(by.Measure)) FindField(model, by.Measure, where, problems);
        }
        else if (filter.Aggregation is not null && !filter.Operator.IsComparison())
            problems.Add(Strings.Format(Strings.ReportAggregationNotCompared, where, filter.Field));
        else if (filter.Operator.IsComparison())
        {
            var field = model.Fields.FirstOrDefault(f => f.Name == filter.Field);
            if (field?.Kind == FieldKind.Measure || field is not null && filter.Aggregation is not null || field is null && measures?.Contains(filter.Field) == true)
            {
                if (measures is null) problems.Add(Strings.Format(Strings.ReportMeasureFilterOnReport, where, filter.Field));
            }
            else if (RequireColumn(model, filter.Field, where, problems) is { DataType: not DataType.Number })
                problems.Add(Strings.Format(Strings.ReportComparisonOnNonNumber, where, filter.Field));
        }
        else if (!filter.Operator.IsPeriod())
            CheckColumn(model, filter.Field, filter.Grain, where, problems);
        else if (RequireColumn(model, filter.Field, where, problems) is { DataType: not DataType.Date })
            problems.Add(Strings.Format(Strings.ReportPeriodOnNonDate, where, filter.Field));
    }

    private static void CheckColumn(ModelMetadata model, string name, DateGrain grain, string where, List<string> problems)
    {
        if (RequireColumn(model, name, where, problems) is { } field
            && grain != DateGrain.None && field.DataType != DataType.Date)
            problems.Add(Strings.Format(Strings.ReportGrainOnNonDate, where, grain, name));
    }

    // What is grouped by or filtered row by row
    private static FieldDescriptor? RequireColumn(ModelMetadata model, string name, string where, List<string> problems)
    {
        var field = FindField(model, name, where, problems);
        if (field is null or { Kind: FieldKind.Column }) return field;
        problems.Add(Strings.Format(Strings.ReportNotAColumn, where, name));
        return null;
    }

    private static FieldDescriptor? FindField(ModelMetadata model, string name, string where, List<string> problems)
    {
        var field = model.Fields.FirstOrDefault(f => f.Name == name);
        if (field is null) problems.Add(Strings.Format(Strings.ReportMissingField, where, name, model.Name));
        return field;
    }
}
