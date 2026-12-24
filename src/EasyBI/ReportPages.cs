namespace EasyBI;

/// <summary>
/// The changes of the pages of a report: added, renamed, moved, copied, removed. Each returns the report changed, the others pages as they
/// were; a page that is not there leaves it as it is.
/// </summary>
public static class ReportPages
{
    /// <summary>The report with <paramref name="page"/> at <paramref name="index"/> (at the end when null or out of range).</summary>
    public static ReportDefinition Insert(ReportDefinition report, ReportPage page, int? index = null)
    {
        var pages = report.Pages.ToList();
        pages.Insert(index is >= 0 and var i && i <= pages.Count ? i : pages.Count, page);
        return report with { Pages = pages };
    }

    /// <summary>The report with the page <paramref name="pageId"/> titled <paramref name="title"/>.</summary>
    public static ReportDefinition Rename(ReportDefinition report, string pageId, string title) =>
        report with { Pages = [.. report.Pages.Select(p => p.Id == pageId ? p with { Title = title } : p)] };

    /// <summary>The report with the page <paramref name="pageId"/> at <paramref name="index"/>, counted among the other pages (bounded).</summary>
    public static ReportDefinition Move(ReportDefinition report, string pageId, int index)
    {
        if (report.Pages.FirstOrDefault(p => p.Id == pageId) is not { } page) return report;
        var pages = report.Pages.Where(p => p != page).ToList();
        pages.Insert(Math.Max(0, Math.Min(index, pages.Count)), page);
        return report with { Pages = pages };
    }

    /// <summary>Whether the user can remove a page: it is not the last one, and none of its visuals is locked (<see cref="VisualDefinition.IsLocked"/>).</summary>
    public static bool CanRemove(ReportDefinition report, string pageId) =>
        report.Pages.Count > 1 && report.Pages.FirstOrDefault(p => p.Id == pageId)?.Visuals.Any(v => v.IsLocked) == false;

    /// <summary>The report without the page <paramref name="pageId"/>.</summary>
    public static ReportDefinition Remove(ReportDefinition report, string pageId) =>
        report with { Pages = [.. report.Pages.Where(p => p.Id != pageId)] };

    /// <summary>
    /// A copy of <paramref name="page"/> titled <paramref name="title"/>: its own id, and its visuals theirs, the layout following them, so that what
    /// the user does in a visual (a selection, a drill) stays in it. The copies are not locked.
    /// </summary>
    public static ReportPage Copy(ReportPage page, string title)
    {
        var ids = page.Visuals.Select(v => v.Id).Distinct().ToDictionary(id => id, _ => Guid.NewGuid().ToString("N"));
        LayoutNode Renamed(LayoutNode node) => node with
        {
            Id = Guid.NewGuid().ToString("N"),
            VisualId = node.VisualId is { } id ? ids.GetValueOrDefault(id, id) : null,
            Children = [.. node.Children.Select(Renamed)],
        };
        return page with
        {
            Id = Guid.NewGuid().ToString("N"),
            Title = title,
            Visuals = [.. page.Visuals.Select(v => v with { Id = ids[v.Id], IsLocked = false })],
            Layout = page.Layout is { } layout
                ? layout with
                {
                    Free = layout.Free is { } free
                        ? free with { Items = [.. free.Items.Select(i => i with { Id = Guid.NewGuid().ToString("N"), VisualId = i.VisualId is { } id ? ids.GetValueOrDefault(id, id) : null })] }
                        : null,
                    Bands = [.. layout.Bands.Select(b => b with { Id = Guid.NewGuid().ToString("N"), Items = [.. b.Items.Select(Renamed)] })],
                }
                : null,
        };
    }

    /// <summary>
    /// The first of <c>string.Format(<paramref name="format"/>, n)</c>, n from <paramref name="first"/> up, that no page of the report is
    /// titled: "Page 3" for a third page, "Sales (2)" for a second copy.
    /// </summary>
    public static string FreeTitle(ReportDefinition report, string format, int first = 1) =>
        FreeTitle(report.Pages.Select(p => p.Title), format, first);

    /// <summary>
    /// The first of <c>string.Format(<paramref name="format"/>, n)</c>, n from <paramref name="first"/> up, that is not among
    /// <paramref name="taken"/> (case ignored): such as the titles the pages show, "Page n" for those without one.
    /// </summary>
    public static string FreeTitle(IEnumerable<string> taken, string format, int first = 1)
    {
        var titles = new HashSet<string>(taken, StringComparer.Create(EasyBILocalization.FormatCulture, ignoreCase: true));
        for (var n = first; ; n++)
        {
            var title = string.Format(EasyBILocalization.FormatCulture, format, n);
            if (!titles.Contains(title)) return title;
        }
    }
}
