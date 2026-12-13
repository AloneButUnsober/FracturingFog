// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reactive;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using FracturingFog.Help;
using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>
/// Tiny markdown viewer VM — the content pane of the Help Centre (#2092).
/// Loads a documentation file from Avalonia resources (embedded
/// `Docs/**/*.md`), or from the Help Centre's corpus when it supplies one,
/// renders the WHOLE doc with the lightweight inline renderer, and scrolls to
/// the requested anchor (#2090 — it used to slice the doc to one section,
/// which broke the doc's own TOC links). Keeps Back / Forward / Home history.
///
/// Link meaning (anchors, cross-doc, out-of-tree / source-file links, the
/// User/ ↔ Technical/ fallback) and heading slugs come from
/// <see cref="HelpLinks"/>, shared with DocSiteGen and the docs link-check test.
///
/// We do NOT bring in a markdown library — the docs use a small subset
/// (headings, fenced code blocks, lists, tables, paragraphs, inline spans).
/// HelpMarkdownRenderer below handles exactly that subset; richer
/// constructs degrade to plain paragraphs.
/// </summary>
public sealed class HelpViewerViewModel : ViewModelBase
{
    private const string ResourceRoot = "avares://FracturingFog.UI.Avalonia/Docs/";

    private readonly record struct Location(string DocId, string? Anchor);

    private readonly List<Location> _back = new();
    private readonly List<Location> _forward = new();
    private Location _current;
    private readonly Location _home;

    public HelpViewerViewModel(string docId, string? anchor, string title, Func<string, string?>? docSource = null)
    {
        _title = title;
        _docSource = docSource;
        CloseCommand = ReactiveCommand.Create(() => CloseRequested?.Invoke());
        BackCommand = ReactiveCommand.Create(GoBack, this.WhenAnyValue(x => x.CanGoBack));
        ForwardCommand = ReactiveCommand.Create(GoForward, this.WhenAnyValue(x => x.CanGoForward));
        HomeCommand = ReactiveCommand.Create(GoHome);
        Blocks = new();
        _home = new Location(docId, anchor);
        _current = _home;
        Load(docId, anchor);
    }

    /// <summary>
    /// Opens a doc (optionally at an anchor) as a new history entry. Used by
    /// in-viewer link clicks and by <c>HelpViewerLauncher</c> when a second
    /// help request reuses an open viewer.
    /// </summary>
    public void Navigate(string docId, string? anchor, string? title = null)
    {
        if (title != null) Title = title;
        var next = new Location(docId, anchor);
        if (next == _current)
        {
            // Same place: just re-scroll (the reader may have moved away).
            ScrollToCurrentAnchor();
            return;
        }
        _back.Add(_current);
        _forward.Clear();
        _current = next;
        Load(docId, anchor);
        RaiseHistory();
    }

    private void GoBack()
    {
        if (_back.Count == 0) return;
        _forward.Add(_current);
        _current = _back[^1];
        _back.RemoveAt(_back.Count - 1);
        Load(_current.DocId, _current.Anchor);
        RaiseHistory();
    }

    private void GoForward()
    {
        if (_forward.Count == 0) return;
        _back.Add(_current);
        _current = _forward[^1];
        _forward.RemoveAt(_forward.Count - 1);
        Load(_current.DocId, _current.Anchor);
        RaiseHistory();
    }

    private void GoHome() => Navigate(_home.DocId, _home.Anchor);

    /// <summary>Re-renders the current doc in place (no history step) — the
    /// Help Centre's Refresh on a live page such as Hardware.</summary>
    public void Reload() => Load(_current.DocId, _current.Anchor);

    // #2092: the Help Centre's documents (front matter stripped, live text
    // appended); null → this viewer reads the embedded resource itself.
    private readonly Func<string, string?>? _docSource;

    /// <summary>Doc on show (path under <c>Docs/</c>), after the User/ ↔ Technical/ fallback.</summary>
    public string CurrentDocId => _docId;

    /// <summary>Anchor the current doc was opened at (null = top).</summary>
    public string? CurrentAnchor => _current.Anchor;

    /// <summary>Raised after every load (navigation, history step, refresh).</summary>
    public event Action? Navigated;

    /// <summary>Raised for an <c>app:</c> link (#2092): the action key.</summary>
    public event Action<string>? AppActionRequested;

    /// <summary>Heading / <c>&lt;a id&gt;</c> controls in document order, for the
    /// view's "On this page" scroll tracking.</summary>
    public IReadOnlyList<(string Slug, Control Control)> AnchorControls => _anchorOrder;
    private readonly List<(string Slug, Control Control)> _anchorOrder = new();

    /// <summary>Scrolls to a section of the current doc (an "On this page" click).</summary>
    public void ScrollToAnchor(string slug)
    {
        if (_anchors.TryGetValue(slug, out var ctl))
            ScrollToRequested?.Invoke(new ScrollRequest(ctl, Highlight: true));
    }

    private bool _canGoBack;
    public bool CanGoBack { get => _canGoBack; private set => this.RaiseAndSetIfChanged(ref _canGoBack, value); }

    private bool _canGoForward;
    public bool CanGoForward { get => _canGoForward; private set => this.RaiseAndSetIfChanged(ref _canGoForward, value); }

    private void RaiseHistory()
    {
        CanGoBack = _back.Count > 0;
        CanGoForward = _forward.Count > 0;
    }

    /// <summary>
    /// (Re)loads a doc into the viewer: renders the whole document, rebuilds
    /// the anchor map, and queues a scroll to <paramref name="anchor"/> (a slug,
    /// an explicit id, or a fragment of the heading text). Does not touch history.
    /// </summary>
    public void Load(string docId, string? anchor)
    {
        // #2091: Docs/Help pages start with front matter (id, title, aliases…)
        // that is data for the help system, not text to show.
        string resolvedId = ResolveDocId(docId);
        string raw = _docSource?.Invoke(resolvedId)
                     ?? HelpLinks.StripFrontMatter(LoadDocResource(resolvedId, out resolvedId));
        _docId = resolvedId;

        // Image refs in markdown resolve against the doc's folder so a User/
        // guide can `![](../Images/foo.png)` the shared image bin.
        Bitmap? Resolver(string href)
        {
            var uri = TryResolveImage(resolvedId, href);
            if (uri == null) return null;
            try
            {
                using var s = AssetLoader.Open(uri);
                return new Bitmap(s);
            }
            catch { return null; }
        }

        Blocks.Clear();
        _anchors.Clear();
        _anchorOrder.Clear();
        foreach (var ctl in HelpMarkdownRenderer.Render(raw, Resolver, OnLinkActivated))
        {
            Blocks.Add(ctl);
            // Heading / `<a id>` controls carry their slug in Tag so `#anchor`
            // (TOC) links can scroll to them. The renderer de-duplicates slugs
            // the same way HelpLinks.ExtractAnchors does.
            if (ctl.Tag is string slug && slug.Length > 0 && _anchors.TryAdd(slug, ctl))
                _anchorOrder.Add((slug, ctl));
        }

        var target = HelpLinks.FindAnchor(HelpLinks.ExtractAnchors(raw), anchor);
        _currentAnchorSlug = target?.Slug;
        HeadingPath = target == null || target.Level == 0
            ? resolvedId
            : $"{resolvedId}  →  {target.Title}";
        Markdown = raw;
        ScrollToCurrentAnchor();
        Navigated?.Invoke();
    }

    /// <summary>The Markdown on show (front matter stripped).</summary>
    public string Markdown { get; private set; } = string.Empty;

    private string? _currentAnchorSlug;

    private void ScrollToCurrentAnchor()
    {
        Control? ctl = null;
        if (_currentAnchorSlug != null) _anchors.TryGetValue(_currentAnchorSlug, out ctl);
        if (ctl == null && Blocks.Count > 0) ctl = Blocks[0];
        if (ctl == null) return;
        PendingScroll = new ScrollRequest(ctl, Highlight: _currentAnchorSlug != null);
        ScrollToRequested?.Invoke(PendingScroll);
    }

    /// <summary>A scroll the view should perform: bring <paramref name="Target"/>
    /// to the top, and flash it when it is the requested section.</summary>
    public sealed record ScrollRequest(Control Target, bool Highlight);

    /// <summary>Last scroll request — the view consumes it once attached, so
    /// the anchor requested in the ctor (before the view exists) still lands.</summary>
    public ScrollRequest? PendingScroll { get; set; }

    // Slug → heading control, for in-doc `#anchor` (TOC) link scrolling.
    private readonly Dictionary<string, Control> _anchors = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Raised when the view should scroll to (and maybe flash) a heading.</summary>
    public event Action<ScrollRequest>? ScrollToRequested;

    /// <summary>
    /// Routes a clicked markdown link (see <see cref="HelpLinks.Resolve"/>):
    ///   • `#slug`             → in-doc anchor: scroll to the heading (#30).
    ///   • http/https/mailto   → external: OS default browser (#32).
    ///   • `Other.md[#frag]`   → cross-doc: navigate (with history) to that guide,
    ///                           via the User/ ↔ Technical/ fallback if needed.
    ///   • anything else in the repo (`.cs`, root `FEATURES.md`, …) → its
    ///                           GitHub page in the browser (#2090).
    /// </summary>
    private void OnLinkActivated(string href)
    {
        if (HelpAppActions.FromHref(href) is { } action)
        {
            AppActionRequested?.Invoke(action);
            return;
        }
        var link = HelpLinks.Resolve(_docId, href, DocExists, AllDocIds);
        switch (link.Kind)
        {
            case HelpLinkKind.Anchor:
                if (_anchors.TryGetValue(link.Fragment ?? "", out var ctl))
                    ScrollToRequested?.Invoke(new ScrollRequest(ctl, Highlight: true));
                break;
            case HelpLinkKind.External:
                OpenExternal(link.Target);
                break;
            case HelpLinkKind.Doc:
                Navigate(link.Target, string.IsNullOrEmpty(link.Fragment) ? null : link.Fragment);
                break;
            case HelpLinkKind.RepoFile:
                OpenExternal(HelpLinks.RepoUrl(link.Target, link.Line, link.Fragment));
                break;
        }
    }

    internal static void OpenExternal(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[HelpViewer] Failed to open URL '{url}': {ex.Message}");
        }
    }

    private string _title;
    public string Title { get => _title; private set => this.RaiseAndSetIfChanged(ref _title, value); }

    private string _headingPath = string.Empty;
    public string HeadingPath { get => _headingPath; private set => this.RaiseAndSetIfChanged(ref _headingPath, value); }

    public System.Collections.ObjectModel.ObservableCollection<Control> Blocks { get; }

    public ReactiveCommand<Unit, Unit> CloseCommand { get; }
    public ReactiveCommand<Unit, Unit> BackCommand { get; }
    public ReactiveCommand<Unit, Unit> ForwardCommand { get; }
    public ReactiveCommand<Unit, Unit> HomeCommand { get; }
    public event Action? CloseRequested;

    // ── Embedded doc index ────────────────────────────────────────────────
    private static HashSet<string>? s_docIds;

    /// <summary>Every embedded doc id (path inside `Docs/`), built once.</summary>
    private static HashSet<string> AllDocIds
    {
        get
        {
            if (s_docIds != null) return s_docIds;
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var uri in AssetLoader.GetAssets(new Uri(ResourceRoot), null))
                {
                    var path = Uri.UnescapeDataString(uri.AbsolutePath).TrimStart('/');
                    const string prefix = "Docs/";
                    if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) path = path[prefix.Length..];
                    if (path.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) set.Add(path);
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[HelpViewer] Doc index unavailable: {ex.Message}");
            }
            return s_docIds = set;
        }
    }

    /// <summary>Every embedded doc id (path inside `Docs/`).</summary>
    internal static IReadOnlyCollection<string> EmbeddedDocIds => AllDocIds;

    /// <summary>Reads an embedded doc's raw text (front matter included); null if missing.</summary>
    internal static string? ReadEmbedded(string docId)
    {
        try
        {
            using var stream = AssetLoader.Open(new Uri(ResourceRoot + docId));
            using var sr = new StreamReader(stream);
            return sr.ReadToEnd();
        }
        catch { return null; }
    }

    // The User/ ↔ Technical/ (bare file name) fallback of LoadDocResource, as an id.
    private static string ResolveDocId(string docId)
    {
        string id = docId.Replace('\\', '/');
        if (!DocExists(id) && HelpLinks.FindByFileName(id, AllDocIds) is string fb) return fb;
        return id;
    }

    private static bool DocExists(string docId)
    {
        var ids = AllDocIds;
        if (ids.Count > 0) return ids.Contains(docId);
        try { return AssetLoader.Exists(new Uri(ResourceRoot + docId)); }
        catch { return false; }
    }

    private static string LoadDocResource(string docId, out string resolvedId)
    {
        // docId is the relative path inside `Docs/` — e.g. "User/Capture-Guide.md".
        // A path that names no embedded doc (a bare legacy filename, or a guide
        // that moved between User/ and Technical/) falls back to a file-name
        // lookup across the whole tree before erroring out (#2090).
        resolvedId = docId.Replace('\\', '/');
        var attempts = new List<string> { resolvedId };
        if (!DocExists(resolvedId) && HelpLinks.FindByFileName(resolvedId, AllDocIds) is string fb)
            attempts.Add(fb);
        Exception? lastError = null;
        foreach (var rel in attempts)
        {
            var uri = new Uri(ResourceRoot + rel);
            try
            {
                using var stream = AssetLoader.Open(uri);
                using var sr = new StreamReader(stream);
                resolvedId = rel;
                return sr.ReadToEnd();
            }
            catch (Exception ex) { lastError = ex; }
        }
        return $"# Help unavailable\n\nCould not load `{docId}`.\n\n```\n{lastError?.Message}\n```";
    }

    /// <summary>
    /// Resolves an `![](path)` image reference against `docId`'s folder. Paths
    /// beginning with `/Images/`, `Images/`, or `../Images/` are normalised to
    /// the embedded resource path `Docs/Images/...`.
    /// </summary>
    internal static Uri? TryResolveImage(string docId, string imageRef)
    {
        string norm = imageRef.Replace('\\', '/');
        if (norm.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            norm.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            norm.StartsWith("avares://", StringComparison.OrdinalIgnoreCase))
            return new Uri(norm);

        // Walk relative segments against the docId folder.
        var docDir = docId.Replace('\\', '/');
        int slash = docDir.LastIndexOf('/');
        docDir = slash >= 0 ? docDir[..slash] : "";
        var parts = new List<string>(docDir.Length > 0 ? docDir.Split('/') : Array.Empty<string>());
        foreach (var seg in norm.Split('/'))
        {
            if (seg.Length == 0 || seg == ".") continue;
            if (seg == "..") { if (parts.Count > 0) parts.RemoveAt(parts.Count - 1); continue; }
            parts.Add(seg);
        }
        var rel = string.Join('/', parts);
        return new Uri($"avares://FracturingFog.UI.Avalonia/Docs/{rel}");
    }

    private string _docId = string.Empty;
}

/// <summary>
/// Minimal markdown-to-Avalonia-controls renderer. Recognises:
///   • '# ', '## ', '### ', '#### '  → headings
///   • '```'                          → fenced code block
///   • lines starting with `-`, `*`   → bullet list
///   • lines starting with `1. `      → ordered list (kept as bullet)
///   • '![alt](path)' line             → embedded image
///   • '> '                           → blockquote / callout
///   • '---'                          → horizontal rule
///   • pipe tables                    → Grid (header row + body rows)
///   • blank line                     → paragraph break
///   • inline `code`                  → monospace foreground swap
///   • inline **bold** / *italic*     → run styling
///   • inline `$math$` and `$$math$$` → LaTeX rendered as code-styled spans
///   • inline `[label](url)`          → clickable link
///   • inline `![alt](path)`          → inline image
/// Selectable text is preferred everywhere so users can copy any region —
/// this was the #1 papercut on the previous TextBlock-only renderer.
/// LaTeX source is preserved verbatim so users can paste into KaTeX or
/// Mathematica; the static HTML site export uses KaTeX to render it live.
/// </summary>
internal static class HelpMarkdownRenderer
{
    public delegate Bitmap? ImageResolver(string href);

    public static IEnumerable<Control> Render(string md, ImageResolver? imageResolver = null, Action<string>? onLink = null)
    {
        var rawLines = md.Replace("\r\n", "\n").Split('\n');
        // Materialise to a list so the table-detection lookahead can peek.
        var lines = new List<string>(rawLines);
        var paragraph = new System.Text.StringBuilder();
        bool inCode = false;
        string codeLang = "";
        var codeBuf = new System.Text.StringBuilder();
        bool inMathBlock = false;
        var mathBuf = new System.Text.StringBuilder();
        var seenSlugs = new HashSet<string>(StringComparer.Ordinal);

        Control? FlushParagraph()
        {
            if (paragraph.Length == 0) return null;
            string text = paragraph.ToString().Trim();
            paragraph.Clear();
            return BuildInlineText(text, FontWeight.Normal, 14, "#E0E0E0", imageResolver, onLink);
        }

        for (int idx = 0; idx < lines.Count; idx++)
        {
            string line = lines[idx];
            if (inCode)
            {
                if (line.TrimStart().StartsWith("```"))
                {
                    var p = FlushParagraph(); if (p != null) yield return p;
                    yield return BuildCodeBlock(codeBuf.ToString(), codeLang);
                    codeBuf.Clear();
                    codeLang = "";
                    inCode = false;
                }
                else
                {
                    codeBuf.AppendLine(line);
                }
                continue;
            }
            if (inMathBlock)
            {
                if (line.TrimEnd().EndsWith("$$"))
                {
                    var rest = line.TrimEnd();
                    rest = rest[..^2];
                    if (rest.Length > 0) mathBuf.AppendLine(rest);
                    var p = FlushParagraph(); if (p != null) yield return p;
                    yield return BuildMathBlock(mathBuf.ToString());
                    mathBuf.Clear();
                    inMathBlock = false;
                }
                else
                {
                    mathBuf.AppendLine(line);
                }
                continue;
            }

            if (line.TrimStart().StartsWith("```"))
            {
                var p = FlushParagraph(); if (p != null) yield return p;
                codeLang = line.TrimStart().TrimStart('`').Trim();
                inCode = true;
                continue;
            }

            // Fenced math block: '$$' alone, or `$$ … $$` on one line.
            var t = line.TrimStart();
            if (t.StartsWith("$$"))
            {
                var p = FlushParagraph(); if (p != null) yield return p;
                string after = t.Substring(2);
                if (after.TrimEnd().EndsWith("$$") && after.TrimEnd().Length >= 2)
                {
                    // Single-line $$ … $$
                    var inner = after.TrimEnd();
                    inner = inner[..^2];
                    yield return BuildMathBlock(inner);
                    continue;
                }
                if (after.Length > 0) mathBuf.AppendLine(after);
                inMathBlock = true;
                continue;
            }

            // Anchors (#2090): headings and explicit `<a id="…"></a>` tags, in
            // the same order and with the same de-duplication as
            // HelpLinks.ExtractAnchors, so every `#slug` the link-check test
            // accepts has a control to scroll to. The tags themselves are
            // stripped so they don't show as raw HTML text.
            var htmlIds = HelpLinks.HtmlAnchorIds(line);
            if (htmlIds.Count > 0) line = HelpLinks.StripHtmlAnchors(line);
            int headingLevel = HelpLinks.HeadingLevel(line);
            string? headingSlug = null;
            if (headingLevel > 0)
            {
                string baseSlug = HelpLinks.Slugify(line[headingLevel..].Trim());
                headingSlug = baseSlug;
                for (int n = 1; seenSlugs.Contains(headingSlug); n++) headingSlug = baseSlug + "-" + n;
                seenSlugs.Add(headingSlug);
            }
            foreach (var id in htmlIds)
            {
                if (!seenSlugs.Add(id)) continue;
                var p = FlushParagraph(); if (p != null) yield return p;
                yield return new Border { Height = 0, Tag = id };
            }
            if (headingLevel > 0)
            {
                var p = FlushParagraph(); if (p != null) yield return p;
                string text = line[headingLevel..];
                yield return headingLevel switch
                {
                    1 => BuildHeading(text, headingSlug!, 22, FontWeight.Bold, "#FFFFFF", topPad: 10),
                    2 => BuildHeading(text, headingSlug!, 18, FontWeight.SemiBold, "#FFFFFF", topPad: 8),
                    3 => BuildHeading(text, headingSlug!, 16, FontWeight.SemiBold, "#D4D4D4", topPad: 6),
                    _ => BuildHeading(text, headingSlug!, 14, FontWeight.SemiBold, "#B4B4B4", topPad: 4),
                };
                continue;
            }
            if (htmlIds.Count > 0 && string.IsNullOrWhiteSpace(line)) continue;

            // Horizontal rule (`---` or `***` alone on the line).
            if (line.Trim() == "---" || line.Trim() == "***" || line.Trim() == "___")
            {
                var p = FlushParagraph(); if (p != null) yield return p;
                yield return new Border
                {
                    Height = 1,
                    Background = new SolidColorBrush(Color.Parse("#404040")),
                    Margin = new Thickness(0, 10, 0, 10),
                };
                continue;
            }

            // Standalone image line: ![alt](path)
            if (TryParseImage(line.Trim(), out var imgAlt, out var imgRef))
            {
                var p = FlushParagraph(); if (p != null) yield return p;
                yield return BuildImage(imgAlt, imgRef, imageResolver);
                continue;
            }

            // Block-quote / callout
            if (line.StartsWith("> "))
            {
                var p = FlushParagraph(); if (p != null) yield return p;
                yield return BuildQuote(line[2..], imageResolver, onLink);
                continue;
            }

            if (line.StartsWith("- ") || line.StartsWith("* "))
            {
                var p = FlushParagraph(); if (p != null) yield return p;
                yield return BuildBullet(line[2..], imageResolver, onLink);
                continue;
            }
            // Ordered list (limited: numeric prefix `N. `). Rendered as bullet
            // with the digit kept so the reader can still see ordering.
            if (line.Length > 2 && char.IsDigit(line[0]))
            {
                int i = 1;
                while (i < line.Length && char.IsDigit(line[i])) i++;
                if (i < line.Length - 1 && line[i] == '.' && line[i + 1] == ' ')
                {
                    var p = FlushParagraph(); if (p != null) yield return p;
                    yield return BuildOrdered(line[..i], line[(i + 2)..], imageResolver, onLink);
                    continue;
                }
            }
            // Pipe-table detection. Header row + divider + body rows. The
            // divider must contain only `|`, `-`, `:`, and whitespace. If
            // any of those checks fail the lines fall through to the
            // paragraph buffer as before — markdown inside running prose
            // that happens to contain `|` is not misread as a table.
            if (LooksLikeTable(lines, idx, out int tableEnd, out var tableRows))
            {
                var p = FlushParagraph(); if (p != null) yield return p;
                yield return BuildTable(tableRows, onLink);
                idx = tableEnd;
                continue;
            }
            if (string.IsNullOrWhiteSpace(line))
            {
                var p = FlushParagraph(); if (p != null) yield return p;
                continue;
            }
            if (paragraph.Length > 0) paragraph.Append(' ');
            paragraph.Append(line);
        }
        var tail = FlushParagraph(); if (tail != null) yield return tail;
        if (inCode && codeBuf.Length > 0) yield return BuildCodeBlock(codeBuf.ToString(), codeLang);
        if (inMathBlock && mathBuf.Length > 0) yield return BuildMathBlock(mathBuf.ToString());
    }

    private static bool TryParseImage(string line, out string alt, out string href)
    {
        alt = ""; href = "";
        if (!line.StartsWith("![")) return false;
        int closeAlt = line.IndexOf(']', 2);
        if (closeAlt < 0 || closeAlt + 1 >= line.Length || line[closeAlt + 1] != '(') return false;
        int closeHref = line.IndexOf(')', closeAlt + 2);
        if (closeHref < 0) return false;
        alt = line.Substring(2, closeAlt - 2);
        href = line.Substring(closeAlt + 2, closeHref - closeAlt - 2);
        return true;
    }

    private static Control BuildImage(string alt, string href, ImageResolver? resolver)
    {
        Bitmap? bmp = resolver?.Invoke(href);
        if (bmp != null)
        {
            var image = new global::Avalonia.Controls.Image
            {
                Source = bmp,
                Stretch = global::Avalonia.Media.Stretch.Uniform,
                StretchDirection = global::Avalonia.Media.StretchDirection.DownOnly,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Margin = new Thickness(0, 8, 0, 2),
            };
            var caption = new SelectableTextBlock
            {
                Text = alt,
                FontSize = 11,
                FontStyle = FontStyle.Italic,
                Foreground = new SolidColorBrush(Color.Parse("#9C9C9C")),
                Margin = new Thickness(0, 0, 0, 8),
                TextWrapping = TextWrapping.Wrap,
            };
            return new StackPanel
            {
                Spacing = 0,
                Children = { image, caption },
            };
        }
        // Resolver failed — show the alt text wrapped in a dashed-border box so
        // the writer can spot a broken reference at a glance.
        return new Border
        {
            BorderBrush = new SolidColorBrush(Color.Parse("#FFCC00")),
            BorderThickness = new Thickness(1),
            Background = new SolidColorBrush(Color.Parse("#221F08")),
            Padding = new Thickness(10, 6),
            Margin = new Thickness(0, 6, 0, 6),
            Child = new SelectableTextBlock
            {
                Text = $"[image not found] {href}\n{alt}",
                FontFamily = new FontFamily("Consolas, monospace"),
                FontSize = 12,
                Foreground = new SolidColorBrush(Color.Parse("#FFCC00")),
                TextWrapping = TextWrapping.Wrap,
            },
        };
    }

    private static Control BuildQuote(string text, ImageResolver? imgs, Action<string>? onLink)
    {
        // Detect callout tag: `> [!NOTE]` / `[!TIP]` / `[!WARNING]` / `[!IMPORTANT]`.
        string tag = "Note";
        string accent = "#9CBDFE";   // blue
        string bg     = "#0F1A26";
        if (text.StartsWith("[!"))
        {
            int close = text.IndexOf(']');
            if (close > 2)
            {
                var t = text.Substring(2, close - 2).ToUpperInvariant();
                tag = t.ToLower();
                tag = char.ToUpperInvariant(tag[0]) + tag[1..];
                text = text[(close + 1)..].TrimStart();
                if (t == "WARNING" || t == "CAUTION")
                {
                    // User is red/green colour-blind — yellow, not red, is the
                    // canonical alert hue across this app's UI.
                    accent = "#FFCC00"; bg = "#221F08";
                }
                else if (t == "TIP")        { accent = "#A0E0A0"; bg = "#0E1A0E"; }
                else if (t == "IMPORTANT")  { accent = "#E6C0FF"; bg = "#1A0E20"; }
            }
        }
        var stack = new StackPanel { Spacing = 2 };
        stack.Children.Add(new SelectableTextBlock
        {
            Text = tag,
            FontSize = 11,
            FontWeight = FontWeight.Bold,
            Foreground = new SolidColorBrush(Color.Parse(accent)),
            Margin = new Thickness(0, 0, 0, 2),
        });
        var body = BuildInlineText(text, FontWeight.Normal, 13, "#DCDCDC", imgs, onLink);
        stack.Children.Add(body);
        return new Border
        {
            BorderBrush = new SolidColorBrush(Color.Parse(accent)),
            BorderThickness = new Thickness(3, 0, 0, 0),
            Background = new SolidColorBrush(Color.Parse(bg)),
            Padding = new Thickness(10, 6),
            Margin = new Thickness(0, 4, 0, 6),
            Child = stack,
        };
    }

    private static Control BuildOrdered(string number, string text, ImageResolver? imgs, Action<string>? onLink)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        var num = new SelectableTextBlock
        {
            Text = number + ".",
            FontWeight = FontWeight.SemiBold,
            Foreground = new SolidColorBrush(Color.Parse("#B4B4B4")),
            Margin = new Thickness(2, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Top,
        };
        Grid.SetColumn(num, 0);
        grid.Children.Add(num);
        var inline = BuildInlineText(text.Trim(), FontWeight.Normal, 14, "#E0E0E0", imgs, onLink);
        Grid.SetColumn(inline, 1);
        grid.Children.Add(inline);
        return grid;
    }

    /// <summary>
    /// `$$ … $$` math block — rendered as a centred, dim-bordered code
    /// block. The embedded viewer keeps LaTeX source verbatim so the
    /// reader can copy it; the web export pipes the same source through
    /// KaTeX for full typeset rendering.
    /// </summary>
    private static Control BuildMathBlock(string latex)
    {
        return new Border
        {
            Background = new SolidColorBrush(Color.Parse("#101820")),
            BorderBrush = new SolidColorBrush(Color.Parse("#3A5A8A")),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(14, 8),
            Margin = new Thickness(0, 8, 0, 8),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Child = new SelectableTextBlock
            {
                Text = latex.TrimEnd(),
                FontFamily = new FontFamily("Cambria Math, Cambria, Consolas, serif"),
                FontSize = 14,
                FontStyle = FontStyle.Italic,
                Foreground = new SolidColorBrush(Color.Parse("#CDE6FF")),
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
            },
        };
    }

    private static bool LooksLikeTable(List<string> lines, int start,
        out int endIndex, out List<string[]> rows)
    {
        endIndex = start;
        rows = new List<string[]>();
        string header = lines[start].Trim();
        if (!header.StartsWith("|") || start + 1 >= lines.Count) return false;
        string divider = lines[start + 1].Trim();
        if (!divider.StartsWith("|")) return false;
        // Divider cells must be empty or a dash-run with optional colons.
        foreach (var cell in SplitRow(divider))
        {
            string t = cell.Trim();
            if (t.Length == 0) continue;
            bool ok = true;
            foreach (char ch in t)
                if (ch != '-' && ch != ':') { ok = false; break; }
            if (!ok) return false;
        }
        rows.Add(SplitRow(header));
        int i = start + 2;
        while (i < lines.Count)
        {
            string t = lines[i].Trim();
            if (!t.StartsWith("|")) break;
            rows.Add(SplitRow(t));
            i++;
        }
        endIndex = i - 1;
        return rows.Count >= 1;
    }

    private static string[] SplitRow(string row)
    {
        // Strip leading/trailing pipe so split doesn't yield empty edges.
        string inner = row.Trim();
        if (inner.StartsWith("|")) inner = inner.Substring(1);
        if (inner.EndsWith("|") && (inner.Length < 2 || inner[inner.Length - 2] != '\\'))
            inner = inner.Substring(0, inner.Length - 1);
        // Walk character by character so we can:
        //   • respect `\|` escapes (literal pipe inside a cell — used in
        //     the grammar table's "(|zr|, |zi|)" and "\|z\|" notes),
        //   • respect backtick code spans (literal pipe inside `code`
        //     should never be treated as a column separator).
        // After collection we strip the escape backslash so the rendered
        // cell shows a plain `|`.
        var parts = new List<string>();
        var buf = new System.Text.StringBuilder();
        bool inCodeSpan = false;
        for (int i = 0; i < inner.Length; i++)
        {
            char ch = inner[i];
            if (ch == '`') { inCodeSpan = !inCodeSpan; buf.Append(ch); continue; }
            if (ch == '\\' && i + 1 < inner.Length && inner[i + 1] == '|')
            {
                buf.Append('|');
                i++;
                continue;
            }
            if (ch == '|' && !inCodeSpan)
            {
                parts.Add(buf.ToString().Trim());
                buf.Clear();
                continue;
            }
            buf.Append(ch);
        }
        parts.Add(buf.ToString().Trim());
        return parts.ToArray();
    }

    private static Control BuildTable(List<string[]> rows, Action<string>? onLink)
    {
        int cols = 0;
        foreach (var r in rows) if (r.Length > cols) cols = r.Length;
        var grid = new Grid
        {
            Margin = new Thickness(0, 6, 0, 8),
        };
        for (int c = 0; c < cols; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        // Final column stretches so wide cells (notes column) wrap.
        if (cols > 0)
            grid.ColumnDefinitions[cols - 1] = new ColumnDefinition(GridLength.Star);
        for (int r = 0; r < rows.Count; r++)
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));

        for (int r = 0; r < rows.Count; r++)
        {
            bool isHeader = r == 0;
            string bg = isHeader ? "#2A2A2A" : (r % 2 == 0 ? "#222222" : "#1C1C1C");
            for (int c = 0; c < cols; c++)
            {
                string text = c < rows[r].Length ? rows[r][c] : "";
                var border = new Border
                {
                    Background = new SolidColorBrush(Color.Parse(bg)),
                    BorderBrush = new SolidColorBrush(Color.Parse("#404040")),
                    BorderThickness = new Thickness(0, 0, 1, 1),
                    Padding = new Thickness(8, 4),
                    Child = BuildInlineText(
                        text,
                        isHeader ? FontWeight.SemiBold : FontWeight.Normal,
                        13,
                        isHeader ? "#FFFFFF" : "#E0E0E0",
                        null,
                        onLink),
                };
                Grid.SetRow(border, r);
                Grid.SetColumn(border, c);
                grid.Children.Add(border);
            }
        }
        // Outer frame so the table reads as a single block.
        return new Border
        {
            BorderBrush = new SolidColorBrush(Color.Parse("#404040")),
            BorderThickness = new Thickness(1, 1, 0, 0),
            Margin = new Thickness(0, 6, 0, 8),
            Child = grid,
        };
    }

    private static Control BuildHeading(string text, string slug, double size, FontWeight weight, string colorHex, int topPad)
    {
        return new SelectableTextBlock
        {
            Text = text.Trim(),
            FontSize = size,
            FontWeight = weight,
            Foreground = new SolidColorBrush(Color.Parse(colorHex)),
            Margin = new Thickness(0, topPad, 0, 2),
            TextWrapping = TextWrapping.Wrap,
            // Anchor slug (HelpLinks.Slugify, shared with DocSiteGen, made
            // unique per doc) so `[…](#slug)` TOC links can scroll here.
            Tag = slug,
        };
    }

    /// <summary>Heading slug — see <see cref="HelpLinks.Slugify"/> (#2090:
    /// one slug function for the viewer and the static HTML site).</summary>
    internal static string Slugify(string headingText) => HelpLinks.Slugify(headingText);

    private static Control BuildCodeBlock(string code, string language)
    {
        var stack = new StackPanel { Spacing = 0 };
        if (!string.IsNullOrWhiteSpace(language))
        {
            stack.Children.Add(new SelectableTextBlock
            {
                Text = language,
                FontFamily = new FontFamily("Consolas, monospace"),
                FontSize = 10,
                Foreground = new SolidColorBrush(Color.Parse("#8888AA")),
                Margin = new Thickness(0, 0, 0, 4),
            });
        }
        stack.Children.Add(new SelectableTextBlock
        {
            Text = code.TrimEnd(),
            FontFamily = new FontFamily("Consolas, monospace"),
            FontSize = 13,
            Foreground = new SolidColorBrush(Color.Parse("#9CDCFE")),
            TextWrapping = TextWrapping.NoWrap,
        });
        return new Border
        {
            Background = new SolidColorBrush(Color.Parse("#101010")),
            BorderBrush = new SolidColorBrush(Color.Parse("#404040")),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 6),
            Margin = new Thickness(0, 4, 0, 4),
            // The page itself does not scroll sideways (prose wraps at the
            // window width), so a long code line scrolls inside its block.
            Child = new ScrollViewer
            {
                HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
                Content = stack,
            },
        };
    }

    private static Control BuildBullet(string text, ImageResolver? imgs, Action<string>? onLink)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        var dot = new SelectableTextBlock
        {
            Text = "•",
            Foreground = new SolidColorBrush(Color.Parse("#B4B4B4")),
            Margin = new Thickness(2, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Top,
        };
        Grid.SetColumn(dot, 0);
        grid.Children.Add(dot);
        var inline = BuildInlineText(text.Trim(), FontWeight.Normal, 14, "#E0E0E0", imgs, onLink);
        Grid.SetColumn(inline, 1);
        grid.Children.Add(inline);
        return grid;
    }

    // Inline-code spans (`literal`) render as monospace inside the wrapping
    // paragraph. Bold (**foo**), italic (*foo* / _foo_), inline LaTeX ($..$),
    // and links ([label](url)) are all parsed inline. Block-level constructs
    // are picked up earlier in Render().
    private static Control BuildInlineText(string text, FontWeight weight, double size, string colorHex, ImageResolver? imgs, Action<string>? onLink = null)
    {
        var tb = new SelectableTextBlock
        {
            FontSize = size,
            FontWeight = weight,
            Foreground = new SolidColorBrush(Color.Parse(colorHex)),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 1, 0, 1),
        };
        AppendInlines(tb.Inlines!, text, weight, colorHex, onLink);
        return tb;
    }

    /// <summary>
    /// Builds a clickable inline link. Hosts a bare <see cref="TextBlock"/> (not
    /// selectable — so a click activates rather than starts a text selection)
    /// inside an <see cref="InlineUIContainer"/> so it flows with the paragraph.
    /// </summary>
    private static Inline BuildLinkInline(string label, string href, Action<string> onLink)
    {
        var link = new TextBlock
        {
            Text = label,
            Foreground = new SolidColorBrush(Color.Parse("#9CBDFF")),
            TextDecorations = TextDecorations.Underline,
            Cursor = new Cursor(StandardCursorType.Hand),
            VerticalAlignment = VerticalAlignment.Center,
        };
        ToolTip.SetTip(link, href);
        link.PointerPressed += (_, e) =>
        {
            onLink(href);
            e.Handled = true;
        };
        return new InlineUIContainer(link);
    }

    private static void AppendInlines(InlineCollection inlines, string text, FontWeight baseWeight, string colorHex, Action<string>? onLink = null)
    {
        int i = 0;
        var buf = new System.Text.StringBuilder();

        void FlushBuf()
        {
            if (buf.Length == 0) return;
            inlines.Add(new Run(buf.ToString())
            {
                FontWeight = baseWeight,
                Foreground = new SolidColorBrush(Color.Parse(colorHex)),
            });
            buf.Clear();
        }

        while (i < text.Length)
        {
            char ch = text[i];

            // Inline code: `…`
            if (ch == '`')
            {
                FlushBuf();
                int end = text.IndexOf('`', i + 1);
                if (end < 0) { buf.Append(text[i..]); break; }
                string code = text.Substring(i + 1, end - i - 1);
                inlines.Add(new Run(code)
                {
                    FontFamily = new FontFamily("Consolas, monospace"),
                    Foreground = new SolidColorBrush(Color.Parse("#9CDCFE")),
                });
                i = end + 1;
                continue;
            }

            // Inline LaTeX: $…$ (single $ pair; '$$' is a block, handled above)
            if (ch == '$' && (i + 1 >= text.Length || text[i + 1] != '$'))
            {
                int end = text.IndexOf('$', i + 1);
                if (end > i)
                {
                    FlushBuf();
                    string latex = text.Substring(i + 1, end - i - 1);
                    inlines.Add(new Run(latex)
                    {
                        FontFamily = new FontFamily("Cambria Math, Cambria, Consolas, serif"),
                        FontStyle = FontStyle.Italic,
                        Foreground = new SolidColorBrush(Color.Parse("#CDE6FF")),
                    });
                    i = end + 1;
                    continue;
                }
            }

            // Bold: **text**
            if (ch == '*' && i + 1 < text.Length && text[i + 1] == '*')
            {
                int end = text.IndexOf("**", i + 2, StringComparison.Ordinal);
                if (end > i)
                {
                    FlushBuf();
                    string inner = text.Substring(i + 2, end - i - 2);
                    inlines.Add(new Run(inner)
                    {
                        FontWeight = FontWeight.Bold,
                        Foreground = new SolidColorBrush(Color.Parse(colorHex)),
                    });
                    i = end + 2;
                    continue;
                }
            }

            // Italic: *text* or _text_  (avoid greedy matches on '_' inside identifiers).
            if (ch == '*' || (ch == '_' && (i == 0 || !char.IsLetterOrDigit(text[i - 1]))))
            {
                char mark = ch;
                int end = text.IndexOf(mark, i + 1);
                if (end > i && end < text.Length &&
                    (mark != '_' || end + 1 >= text.Length || !char.IsLetterOrDigit(text[end + 1])))
                {
                    string inner = text.Substring(i + 1, end - i - 1);
                    // Guard against empty match (``**`` already handled, but ``*`` ``*`` could slip in)
                    if (inner.Length > 0)
                    {
                        FlushBuf();
                        inlines.Add(new Run(inner)
                        {
                            FontStyle = FontStyle.Italic,
                            Foreground = new SolidColorBrush(Color.Parse(colorHex)),
                        });
                        i = end + 1;
                        continue;
                    }
                }
            }

            // Link: [label](url)
            if (ch == '[' && !(i > 0 && text[i - 1] == '!'))
            {
                int closeLabel = text.IndexOf(']', i + 1);
                if (closeLabel > 0 && closeLabel + 1 < text.Length && text[closeLabel + 1] == '(')
                {
                    int closeHref = text.IndexOf(')', closeLabel + 2);
                    if (closeHref > 0)
                    {
                        FlushBuf();
                        string label = text.Substring(i + 1, closeLabel - i - 1);
                        string href = text.Substring(closeLabel + 2, closeHref - closeLabel - 2);
                        if (onLink != null)
                        {
                            // Clickable link: TOC anchors scroll, `.md` links
                            // navigate, external URLs open in the browser.
                            inlines.Add(BuildLinkInline(label, href, onLink));
                        }
                        else
                        {
                            inlines.Add(new Run(label)
                            {
                                Foreground = new SolidColorBrush(Color.Parse("#9CBDFF")),
                                TextDecorations = TextDecorations.Underline,
                            });
                            // Trailing href hint in dim grey so the destination is
                            // visible without HTML-style hover affordance.
                            inlines.Add(new Run($" ({href})")
                            {
                                FontSize = 11,
                                Foreground = new SolidColorBrush(Color.Parse("#6A6A6A")),
                            });
                        }
                        i = closeHref + 1;
                        continue;
                    }
                }
            }

            buf.Append(text[i++]);
        }
        FlushBuf();
    }
}
