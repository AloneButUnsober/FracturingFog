// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// ViewModels/HelpCentreViewModel.cs
//
// #2092 (help uplift H3, epic #2089) — the Help Centre: one window for every
// help page, guide and note. It replaces the old tabbed FloatingHelp window
// and the per-form help viewer windows. The model (tree, search index, "In
// the app" actions, browser address) is UI-free in Abstractions/Help/
// HelpCentre.cs; this VM binds it to the view and uses HelpViewerViewModel
// as the content pane (rendering, history, anchors).

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reactive;
using FracturingFog.Help;
using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>One entry of the Help Centre tree.</summary>
public sealed class HelpNavItemViewModel : ViewModelBase
{
    public HelpNavItemViewModel(HelpNavNode node)
    {
        Node = node;
        _isExpanded = node.IsExpanded;
        Children = node.Children.Select(c => new HelpNavItemViewModel(c)).ToList();
    }

    public HelpNavNode Node { get; }
    public string Label => Node.Label;
    public bool IsGroup => Node.Children.Count > 0;
    public IReadOnlyList<HelpNavItemViewModel> Children { get; }

    private bool _isExpanded;
    public bool IsExpanded { get => _isExpanded; set => this.RaiseAndSetIfChanged(ref _isExpanded, value); }

    public IEnumerable<HelpNavItemViewModel> SelfAndDescendants()
        => new[] { this }.Concat(Children.SelectMany(c => c.SelfAndDescendants()));
}

/// <summary>One "On this page" entry.</summary>
public sealed class HelpTocItemViewModel : ViewModelBase
{
    public HelpTocItemViewModel(string slug, string title, int level)
    {
        Slug = slug;
        Title = title;
        Level = level;
    }

    public string Slug { get; }
    public string Title { get; }
    public int Level { get; }
    /// <summary>Sub-sections sit indented under their section.</summary>
    public global::Avalonia.Thickness Indent => new(Level > 2 ? 12 : 0, 0, 0, 0);

    private bool _isActive;
    public bool IsActive { get => _isActive; set => this.RaiseAndSetIfChanged(ref _isActive, value); }
}

/// <summary>A link in the right-hand column (Related).</summary>
public sealed record HelpRailLink(string Title, string DocId, string? Anchor);

public sealed class HelpCentreViewModel : ViewModelBase
{
    // The documents and index are the same for every Help Centre in the
    // process; build them once (≈200 small files, well under a second).
    private static readonly Lazy<(HelpCorpus Corpus, IReadOnlyList<HelpNavNode> Nav, HelpSearchIndex Index)> s_model = new(BuildModel);

    private static (HelpCorpus, IReadOnlyList<HelpNavNode>, HelpSearchIndex) BuildModel()
    {
        var raw = HelpViewerViewModel.EmbeddedDocIds
            .Select(id => new KeyValuePair<string, string>(id, HelpViewerViewModel.ReadEmbedded(id) ?? string.Empty))
            .ToList();
        // Batch flags are fixed for the build, so search sees each flag; the
        // system report is live and is added when the page opens instead.
        var corpus = HelpCorpus.Build(raw, page => page.Generated == HelpGenerated.BatchFlags ? HelpGenerated.BatchFlagsMarkdown() : null);
        var nav = HelpNav.Build(corpus);
        return (corpus, nav, HelpSearchIndex.Build(corpus, nav));
    }

    private static readonly Lazy<HelpContextMap> s_contextMap = new(() => HelpContextMap.Build(s_model.Value.Corpus));

    /// <summary>#2093: every doc the help can show (shared by the Help Centre and the drawer).</summary>
    public static HelpCorpus Corpus => s_model.Value.Corpus;

    /// <summary>#2093: Help.Topic key → page and section, from the docs' front matter.</summary>
    public static HelpContextMap ContextMap => s_contextMap.Value;

    /// <summary>#2093: a doc's text for a viewer (front matter stripped), or null.</summary>
    public static string? CorpusText(string docId) => s_model.Value.Corpus.Find(docId)?.Markdown;

    // Text sizes the A− / A+ buttons step through; kept for the session.
    private static readonly double[] Scales = { 0.8, 0.9, 1.0, 1.1, 1.25, 1.4, 1.6 };
    private static int s_scaleIndex = 2;

    private readonly IHelpContentProvider? _content;
    private readonly HelpCorpus _corpus;
    private readonly IReadOnlyDictionary<string, IReadOnlyList<string>> _paths;
    private readonly HelpSearchIndex _index;
    private bool _syncingSelection;

    public HelpCentreViewModel(IHelpContentProvider? content = null, string? docId = null, string? anchor = null)
    {
        _content = content;
        var model = s_model.Value;
        _corpus = model.Corpus;
        _index = model.Index;
        _paths = HelpNav.Paths(model.Nav);
        Nav = model.Nav.Select(n => new HelpNavItemViewModel(n)).ToList();
        Title = content != null ? $"{content.ProgramName} Help" : "Fracturing Fog Help";

        Content = new HelpViewerViewModel(HelpNav.HomeDocId, null, Title, DocSource);
        Content.Navigated += OnNavigated;
        Content.AppActionRequested += key => AppActionRequested?.Invoke(key);

        BackCommand = Content.BackCommand;
        ForwardCommand = Content.ForwardCommand;
        HomeCommand = Content.HomeCommand;
        OpenInBrowserCommand = ReactiveCommand.Create(OpenInBrowser);
        CopyLinkCommand = ReactiveCommand.Create(() => CopyRequested?.Invoke(CurrentLink));
        SmallerTextCommand = ReactiveCommand.Create(() => StepScale(-1));
        LargerTextCommand = ReactiveCommand.Create(() => StepScale(+1));
        ToggleDockCommand = ReactiveCommand.Create(() => { IsDocked = !IsDocked; });
        RefreshCommand = ReactiveCommand.Create(Content.Reload);
        CloseCommand = ReactiveCommand.Create(() => CloseRequested?.Invoke());
        RunActionCommand = ReactiveCommand.Create<HelpAppAction>(a => AppActionRequested?.Invoke(a.Key));
        OpenRailLinkCommand = ReactiveCommand.Create<HelpRailLink>(l => Navigate(l.DocId, l.Anchor));
        OpenTocCommand = ReactiveCommand.Create<HelpTocItemViewModel>(t => Content.ScrollToAnchor(t.Slug));
        ToggleFollowCommand = ReactiveCommand.Create(() => { FollowFocus = !FollowFocus; });

        OnNavigated();
        if (docId != null) Navigate(docId, anchor);
    }

    // ── Content ──────────────────────────────────────────────────────────

    public HelpViewerViewModel Content { get; }
    public string Title { get; }

    /// <summary>Opens a doc (optionally at a section) as a new history step.</summary>
    public void Navigate(string docId, string? anchor = null)
    {
        IsSearchOpen = false;
        Content.Navigate(docId, string.IsNullOrEmpty(anchor) ? null : anchor);
    }

    // The corpus text for a doc, with the live system report on the
    // Hardware page (built afresh on each open and each Refresh).
    private string? DocSource(string docId)
    {
        var doc = _corpus.Find(docId);
        if (doc == null) return null;
        if (doc.Page?.Generated == HelpGenerated.SystemInfo && _content != null)
        {
            string report;
            try { report = _content.GetSystemInfoText(); }
            catch (Exception ex) { report = "System information is not available: " + ex.Message; }
            return doc.Markdown.TrimEnd('\n') + "\n\n" + HelpGenerated.SystemInfoMarkdown(report);
        }
        return doc.Markdown;
    }

    private void OnNavigated()
    {
        string id = Content.CurrentDocId;
        var doc = _corpus.Find(id);
        Breadcrumb = _paths.TryGetValue(id, out var path) ? HelpNav.Breadcrumb(path) : (doc?.Title ?? id);

        Toc.Clear();
        foreach (var a in HelpLinks.ExtractAnchors(Content.Markdown))
            if (a.Level is 2 or 3) Toc.Add(new HelpTocItemViewModel(a.Slug, a.Title, a.Level));

        AppActions.Clear();
        foreach (var a in HelpAppActions.ForPage(doc?.Page)) AppActions.Add(a);

        Related.Clear();
        foreach (var r in doc?.Page?.Related ?? Array.Empty<string>())
        {
            string rid = r.Split('#')[0];
            string? anchor = r.Contains('#') ? r[(r.IndexOf('#') + 1)..] : null;
            if (_corpus.Find(rid) is { } rd) Related.Add(new HelpRailLink(rd.Title, rd.DocId, anchor));
        }

        CanRefresh = doc?.Page?.Generated == HelpGenerated.SystemInfo;
        this.RaisePropertyChanged(nameof(HasAppActions));
        this.RaisePropertyChanged(nameof(HasRelated));
        this.RaisePropertyChanged(nameof(HasToc));
        ActiveAnchor = Content.CurrentAnchor;
        SyncTreeSelection(id);
    }

    private string _breadcrumb = string.Empty;
    public string Breadcrumb { get => _breadcrumb; private set => this.RaiseAndSetIfChanged(ref _breadcrumb, value); }

    // ── Tree ─────────────────────────────────────────────────────────────

    public IReadOnlyList<HelpNavItemViewModel> Nav { get; }

    private HelpNavItemViewModel? _selectedNav;
    /// <summary>Selected tree entry; choosing a page entry opens it.</summary>
    public HelpNavItemViewModel? SelectedNav
    {
        get => _selectedNav;
        set
        {
            this.RaiseAndSetIfChanged(ref _selectedNav, value);
            if (_syncingSelection || value?.Node.DocId is not { } doc) return;
            Navigate(doc, value.Node.Anchor);
        }
    }

    // Keep the tree on the page being read (after a link, search or Back),
    // opening the groups above it.
    private void SyncTreeSelection(string docId)
    {
        if (_selectedNav?.Node.DocId is { } sel && string.Equals(sel, docId, StringComparison.OrdinalIgnoreCase)) return;
        foreach (var root in Nav)
        {
            var trail = FindTrail(root, docId);
            if (trail == null) continue;
            foreach (var g in trail.Take(trail.Count - 1)) g.IsExpanded = true;
            _syncingSelection = true;
            try { SelectedNav = trail[^1]; }
            finally { _syncingSelection = false; }
            return;
        }
    }

    private static List<HelpNavItemViewModel>? FindTrail(HelpNavItemViewModel item, string docId)
    {
        if (item.Node.Anchor == null && item.Node.DocId is { } d && string.Equals(d, docId, StringComparison.OrdinalIgnoreCase))
            return new List<HelpNavItemViewModel> { item };
        foreach (var c in item.Children)
            if (FindTrail(c, docId) is { } t) { t.Insert(0, item); return t; }
        return null;
    }

    // ── Search ───────────────────────────────────────────────────────────

    private string _searchText = string.Empty;
    public string SearchText
    {
        get => _searchText;
        set
        {
            this.RaiseAndSetIfChanged(ref _searchText, value);
            SearchResults.Clear();
            foreach (var h in _index.Search(value ?? string.Empty)) SearchResults.Add(h);
            SelectedResult = SearchResults.FirstOrDefault();
            IsSearchOpen = SearchResults.Count > 0;
            this.RaisePropertyChanged(nameof(NoResults));
        }
    }

    public ObservableCollection<HelpSearchHit> SearchResults { get; } = new();

    /// <summary>True when the box has text and nothing matches.</summary>
    public bool NoResults => !string.IsNullOrWhiteSpace(_searchText) && SearchResults.Count == 0;

    private HelpSearchHit? _selectedResult;
    public HelpSearchHit? SelectedResult { get => _selectedResult; set => this.RaiseAndSetIfChanged(ref _selectedResult, value); }

    private bool _isSearchOpen;
    public bool IsSearchOpen { get => _isSearchOpen; set => this.RaiseAndSetIfChanged(ref _isSearchOpen, value); }

    /// <summary>Moves the highlighted result (arrow keys).</summary>
    public void MoveResult(int delta)
    {
        if (SearchResults.Count == 0) return;
        int i = _selectedResult == null ? -1 : SearchResults.IndexOf(_selectedResult);
        SelectedResult = SearchResults[Math.Clamp(i + delta, 0, SearchResults.Count - 1)];
        IsSearchOpen = true;
    }

    /// <summary>Opens a result (Enter, or a click); the highlighted one when null.</summary>
    public void OpenResult(HelpSearchHit? hit = null)
    {
        hit ??= _selectedResult;
        if (hit == null) return;
        Navigate(hit.DocId, hit.Anchor);
    }

    // ── Right-hand column ────────────────────────────────────────────────

    public ObservableCollection<HelpTocItemViewModel> Toc { get; } = new();
    public ObservableCollection<HelpAppAction> AppActions { get; } = new();
    public ObservableCollection<HelpRailLink> Related { get; } = new();
    public bool HasToc => Toc.Count > 0;
    public bool HasAppActions => AppActions.Count > 0;
    public bool HasRelated => Related.Count > 0;

    private string? _activeAnchor;
    /// <summary>Section being read; the view sets it as the page scrolls.</summary>
    public string? ActiveAnchor
    {
        get => _activeAnchor;
        set
        {
            this.RaiseAndSetIfChanged(ref _activeAnchor, value);
            // The highlighted entry is the section itself, or the last
            // listed section above it (a level-4 heading is not listed).
            HelpTocItemViewModel? active = null;
            if (value != null)
            {
                var anchors = HelpLinks.ExtractAnchors(Content.Markdown);
                int at = anchors.FindIndex(a => a.Slug == value);
                for (int i = at; i >= 0 && active == null; i--)
                    active = Toc.FirstOrDefault(t => t.Slug == anchors[i].Slug);
            }
            foreach (var t in Toc) t.IsActive = ReferenceEquals(t, active);
        }
    }

    // ── Header ───────────────────────────────────────────────────────────

    public ReactiveCommand<Unit, Unit> BackCommand { get; }
    public ReactiveCommand<Unit, Unit> ForwardCommand { get; }
    public ReactiveCommand<Unit, Unit> HomeCommand { get; }
    public ReactiveCommand<Unit, Unit> OpenInBrowserCommand { get; }
    public ReactiveCommand<Unit, Unit> CopyLinkCommand { get; }
    public ReactiveCommand<Unit, Unit> SmallerTextCommand { get; }
    public ReactiveCommand<Unit, Unit> LargerTextCommand { get; }
    public ReactiveCommand<Unit, Unit> ToggleDockCommand { get; }
    public ReactiveCommand<Unit, Unit> RefreshCommand { get; }
    public ReactiveCommand<Unit, Unit> CloseCommand { get; }
    public ReactiveCommand<HelpAppAction, Unit> RunActionCommand { get; }
    public ReactiveCommand<HelpRailLink, Unit> OpenRailLinkCommand { get; }
    public ReactiveCommand<HelpTocItemViewModel, Unit> OpenTocCommand { get; }

    /// <summary>The page and the section being read, as a path under <c>Docs/</c>
    /// ("Help/about.md#links") — what Copy link copies.</summary>
    public string CurrentLink
    {
        get
        {
            string? anchor = ActiveAnchor ?? Content.CurrentAnchor;
            return string.IsNullOrEmpty(anchor) ? Content.CurrentDocId : Content.CurrentDocId + "#" + anchor;
        }
    }

    private void OpenInBrowser()
    {
        string root = HelpSite.FindSiteRoot(AppContext.BaseDirectory) ?? string.Empty;
        HelpViewerViewModel.OpenExternal(HelpSite.PageUrl(Content.CurrentDocId, ActiveAnchor ?? Content.CurrentAnchor,
                                                          root.Length == 0 ? null : root));
    }

    public double TextScale => Scales[s_scaleIndex];

    private void StepScale(int step)
    {
        s_scaleIndex = Math.Clamp(s_scaleIndex + step, 0, Scales.Length - 1);
        this.RaisePropertyChanged(nameof(TextScale));
    }

    private bool _canRefresh;
    /// <summary>The page is a live report (Hardware) that Refresh rebuilds.</summary>
    public bool CanRefresh { get => _canRefresh; private set => this.RaiseAndSetIfChanged(ref _canRefresh, value); }

    private bool _isDocked;
    /// <summary>Docked to the main window's right edge (the host moves the window).</summary>
    public bool IsDocked
    {
        get => _isDocked;
        set
        {
            this.RaiseAndSetIfChanged(ref _isDocked, value);
            this.RaisePropertyChanged(nameof(DockLabel));
            this.RaisePropertyChanged(nameof(ShowRail));
            this.RaisePropertyChanged(nameof(BrowserLabel));
        }
    }

    /// <summary>Shorter while docked, so the header fits a narrow panel.</summary>
    public string BrowserLabel => IsDocked ? "Browser" : "Open in browser (HTML)";

    public string DockLabel => IsDocked ? "Undock" : "Dock";
    /// <summary>The right-hand column is hidden while docked (narrow panel).</summary>
    public bool ShowRail => !IsDocked;

    // ── Follow focus (#2093) ─────────────────────────────────────────────

    public ReactiveCommand<Unit, Unit> ToggleFollowCommand { get; }

    private bool _followFocus;
    /// <summary>
    /// The Help Centre as a workspace panel: while on, it shows help for
    /// whatever control has focus in the other windows, plus "For the current
    /// fractal" and "On this form" lists.
    /// </summary>
    public bool FollowFocus
    {
        get => _followFocus;
        set
        {
            this.RaiseAndSetIfChanged(ref _followFocus, value);
            this.RaisePropertyChanged(nameof(FollowLabel));
            this.RaisePropertyChanged(nameof(ShowFollowing));
        }
    }

    public string FollowLabel => FollowFocus ? "Following" : "Follow focus";

    private string _following = string.Empty;
    /// <summary>"Relief 3D › Shadow softness": where focus is.</summary>
    public string Following { get => _following; private set => this.RaiseAndSetIfChanged(ref _following, value); }

    private HelpRailLink? _currentFractal;
    /// <summary>The active fractal type's library page.</summary>
    public HelpRailLink? CurrentFractal { get => _currentFractal; private set => this.RaiseAndSetIfChanged(ref _currentFractal, value); }

    /// <summary>Controls and sections with help on the focused form.</summary>
    public ObservableCollection<HelpRailLink> FormTopics { get; } = new();

    public bool ShowFollowing => FollowFocus && Following.Length > 0;

    /// <summary>
    /// Focus moved (ContextHelpService.FocusChanged): with Follow focus on,
    /// open that control's help and refresh the two lists.
    /// </summary>
    public void ApplyFocus(string formTitle, HelpTarget target, string label,
                           IReadOnlyList<HelpRailLink> formTopics, HelpTarget? fractal)
    {
        if (!FollowFocus) return;
        Following = string.IsNullOrEmpty(formTitle) ? label : formTitle + " › " + label;
        this.RaisePropertyChanged(nameof(ShowFollowing));
        CurrentFractal = fractal == null ? null : new HelpRailLink(fractal.Title, fractal.DocId, fractal.Anchor);
        FormTopics.Clear();
        foreach (var t in formTopics) FormTopics.Add(t);
        this.RaisePropertyChanged(nameof(HasFormTopics));
        bool same = string.Equals(Content.CurrentDocId, target.DocId, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(Content.CurrentAnchor, target.Anchor, StringComparison.OrdinalIgnoreCase);
        if (!same) Navigate(target.DocId, target.Anchor);
    }

    public bool HasFormTopics => FormTopics.Count > 0;

    /// <summary>Raised with the text Copy link puts on the clipboard.</summary>
    public event Action<string>? CopyRequested;

    /// <summary>Raised with an "In the app" action key for the shell to run.</summary>
    public event Action<string>? AppActionRequested;

    public event Action? CloseRequested;
}
