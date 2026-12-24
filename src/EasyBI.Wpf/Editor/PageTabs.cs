using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using EasyBI.Wpf.Dashboard;
using EasyBI.Wpf.Designer;
using EasyBI.Wpf.DragAndDrop;
using EasyBI.Wpf.Resources;

namespace EasyBI.Wpf.Editor;

/// <summary>
/// The tabs of the pages of a dashboard: the one shown, and what the user does with the others (show, add, rename, copy, move by dragging, remove).
/// Each change is one change of the dashboard, undone like the others. Read-only, the tabs only show the pages.
/// </summary>
public sealed class PageTabs : ObservableObject, IDropHandler
{
    private readonly DashboardView _dashboard;

    public PageTabs(DashboardView dashboard)
    {
        _dashboard = dashboard;
        AddCommand = new RelayCommand(() => _dashboard.AddPage(), () => CanEdit);
        ShowCommand = new RelayCommand<PageTab>(tab => _dashboard.PageId = tab.Id);
        RenameCommand = new RelayCommand<PageTab>(tab => tab.IsRenaming = true, _ => CanEdit);
        DuplicateCommand = new RelayCommand<PageTab>(tab => _dashboard.DuplicatePage(tab.Id), _ => CanEdit);
        RemoveCommand = new RelayCommand<PageTab>(tab => _dashboard.RemovePage(tab.Id), tab => CanEdit && _dashboard.Report is { } report && ReportPages.CanRemove(report, tab.Id));
        _dashboard.Updated += (_, _) => Sync();
        Sync();
    }

    /// <summary>One tab per page, in their order.</summary>
    public ObservableCollection<PageTab> Tabs { get; } = [];

    /// <summary>Adds a page after the one shown and shows it.</summary>
    public ICommand AddCommand { get; }

    /// <summary>Shows the page of a tab (the <see cref="PageTab"/> as parameter).</summary>
    public ICommand ShowCommand { get; }

    /// <summary>Starts renaming a tab in place.</summary>
    public ICommand RenameCommand { get; }

    /// <summary>Copies the page of a tab, after it.</summary>
    public ICommand DuplicateCommand { get; }

    /// <summary>Removes the page of a tab; the last page stays, and so does one with a locked visual.</summary>
    public ICommand RemoveCommand { get; }

    internal bool CanEdit => !_dashboard.IsReadOnly;

    // For whoever shows the tabs: the box of the title takes the keyboard
    internal event EventHandler<PageTab>? RenameStarted;

    internal void OnRenameStarted(PageTab tab) => RenameStarted?.Invoke(this, tab);

    /// <summary>The tabs as the pages of the dashboard are, keeping those of the same pages (one being renamed stays so).</summary>
    private void Sync()
    {
        var pages = (_dashboard.Report ?? new ReportDefinition()).Pages;
        var shown = _dashboard.PageId ?? pages.FirstOrDefault()?.Id;
        var known = Tabs.ToDictionary(t => t.Id);
        for (var i = 0; i < pages.Count; i++)
        {
            var tab = known.TryGetValue(pages[i].Id, out var kept) ? kept : new PageTab(this, pages[i].Id);
            tab.Update(pages[i].Title, i + 1, pages[i].Id == shown);
            var at = Tabs.IndexOf(tab);
            if (at == i) continue;
            if (at >= 0) Tabs.Move(at, i);
            else Tabs.Insert(i, tab);
        }
        while (Tabs.Count > pages.Count) Tabs.RemoveAt(Tabs.Count - 1);
    }

    internal void Rename(PageTab tab, string title)
    {
        title = title.Trim();
        // An empty title would show "Page n" again: the title stays as it was. Left as shown, an untitled page keeps
        // no title (its "Page n" follows its position and the language). Made read-only meanwhile, the report stays.
        if (CanEdit && title.Length > 0 && title != tab.Caption) _dashboard.RenamePage(tab.Id, title);
    }

    DragDropEffects IDropHandler.DragOver(DropInfo drop) =>
        CanEdit && drop.Item is PageTab tab && Tabs.Contains(tab) ? DragDropEffects.Move : DragDropEffects.None;

    void IDropHandler.Drop(DropInfo drop)
    {
        if (!CanEdit || drop.Item is not PageTab tab || Tabs.IndexOf(tab) is not (>= 0 and var from)) return;
        // The index counts the tab dragged when it comes after it
        _dashboard.MovePage(tab.Id, drop.Index > from ? drop.Index - 1 : drop.Index);
    }

    string? IDropHandler.RefusalReason(DropInfo drop) => null;
}

/// <summary>The tab of a page: its title (<c>Page n</c> without one), whether it shows, and its title being changed.</summary>
public sealed class PageTab : ObservableObject
{
    private readonly PageTabs _owner;
    private string _title = "";
    private int _number;
    private bool _isSelected;
    private bool _isRenaming;
    private string _draft = "";

    internal PageTab(PageTabs owner, string id)
    {
        _owner = owner;
        Id = id;
        CommitRenameCommand = new RelayCommand(() => EndRename(true), () => IsRenaming);
        CancelRenameCommand = new RelayCommand(() => EndRename(false), () => IsRenaming);
        // Weak: "Page n" follows the language
        PropertyChangedEventManager.AddHandler(LocalizedStrings.EasyBI, OnLanguageChanged, string.Empty);
    }

    private void OnLanguageChanged(object? sender, PropertyChangedEventArgs e) => OnPropertyChanged(nameof(Caption));

    /// <summary>The id of the page.</summary>
    public string Id { get; }

    /// <summary>The title of the page, empty for none.</summary>
    public string Title => _title;

    /// <summary>What the tab shows: the title, or <c>Page n</c>.</summary>
    public string Caption => _title.Length > 0 ? _title : Strings.Format(Strings.PageDefaultTitle, _number);

    /// <summary>Whether its page is the one shown.</summary>
    public bool IsSelected
    {
        get => _isSelected;
        private set => SetProperty(ref _isSelected, value);
    }

    /// <summary>Whether its title is being changed, in <see cref="Draft"/>.</summary>
    public bool IsRenaming
    {
        get => _isRenaming;
        set
        {
            var starts = value && !_isRenaming;
            if (starts && !_owner.CanEdit) return;
            if (starts) Draft = Caption;
            SetProperty(ref _isRenaming, value);
            if (starts) _owner.OnRenameStarted(this);
        }
    }

    /// <summary>The title being typed.</summary>
    public string Draft
    {
        get => _draft;
        set => SetProperty(ref _draft, value);
    }

    /// <summary>Gives the page the title typed (Enter, or the keyboard leaving the tab).</summary>
    public ICommand CommitRenameCommand { get; }

    /// <summary>Leaves the title as it was (Escape).</summary>
    public ICommand CancelRenameCommand { get; }

    /// <summary>Ends renaming: with <paramref name="commit"/>, the page takes the title typed.</summary>
    public void EndRename(bool commit)
    {
        if (!_isRenaming) return;
        IsRenaming = false;
        if (commit) _owner.Rename(this, Draft);
    }

    internal void Update(string title, int number, bool isSelected)
    {
        var caption = Caption;
        _title = title;
        _number = number;
        IsSelected = isSelected;
        OnPropertyChanged(nameof(Title));
        if (Caption != caption) OnPropertyChanged(nameof(Caption));
    }
}
