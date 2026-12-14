// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Help/HelpCentre.cs
//
// #2092 (help uplift H3, epic #2089) — the UI-free model behind the Help
// Centre window: the documents it can show (HelpCorpus), its navigation tree
// (HelpNav), the search index (HelpSearchIndex), the "In the app" actions a
// page offers (HelpAppActions) and the "Open in browser" address (HelpSite).
// The Avalonia view only draws these, so the tests can check the tree covers
// every document and that search finds what the reader types.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using FracturingFog.Batch;

namespace FracturingFog.Help
{
    /// <summary>One document the Help Centre can show.</summary>
    /// <param name="DocId">Path under <c>Docs/</c> (e.g. <c>Help/about.md</c>, <c>User/Capture-Guide.md</c>).</param>
    /// <param name="Title">Front-matter title, else the first <c># heading</c>, else the file name.</param>
    /// <param name="Markdown">The text without its front matter.</param>
    /// <param name="Page">The parsed Help page for a <c>Help/</c> document; null for other docs.</param>
    public sealed record HelpDoc(string DocId, string Title, string Markdown, HelpPage? Page)
    {
        /// <summary>#2093: Help.Topic keys that open this doc (front matter
        /// <c>contexts:</c>, on any doc; <c>key#anchor</c> opens a section).
        /// Library pages list <c>type.&lt;FractalType&gt;</c> for their types.</summary>
        public IReadOnlyList<string> Contexts { get; init; } = Array.Empty<string>();
    }

    /// <summary>Every document the Help Centre can show, by doc id (#2092).</summary>
    public sealed class HelpCorpus
    {
        private readonly Dictionary<string, HelpDoc> _docs;

        private HelpCorpus(Dictionary<string, HelpDoc> docs) => _docs = docs;

        public IReadOnlyCollection<HelpDoc> Docs => _docs.Values;

        public HelpDoc? Find(string docId)
            => _docs.TryGetValue(Normalise(docId), out var d) ? d : null;

        public bool Contains(string docId) => _docs.ContainsKey(Normalise(docId));

        /// <summary>
        /// Builds the corpus from raw documents (doc id, file text). Help pages
        /// are parsed for their front matter; other docs take their title from
        /// the first <c># heading</c>. <paramref name="generate"/> may return
        /// live Markdown appended to a page whose front matter says
        /// <c>generated:</c> (system info, batch flags) so search sees it too.
        /// </summary>
        public static HelpCorpus Build(IEnumerable<KeyValuePair<string, string>> raw,
                                       Func<HelpPage, string?>? generate = null)
        {
            var docs = new Dictionary<string, HelpDoc>(StringComparer.OrdinalIgnoreCase);
            foreach (var (id0, text) in raw)
            {
                string id = Normalise(id0);
                if (!id.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) continue;
                HelpPage? page = null;
                string body;
                string title;
                IReadOnlyList<string> contexts;
                if (id.StartsWith("Help/", StringComparison.OrdinalIgnoreCase))
                {
                    string pageId = id["Help/".Length..^3];
                    page = HelpPages.Parse(pageId, text);
                    body = page.Markdown;
                    if (generate != null && page.Generated != null && generate(page) is { Length: > 0 } extra)
                        body = body.TrimEnd('\n', '\r') + "\n\n" + extra;
                    title = page.Title == pageId ? FirstHeading(body) ?? FileTitle(id) : page.Title;
                    contexts = page.Contexts;
                }
                else
                {
                    // #2093: other docs may carry a small front-matter block
                    // too, for their Help.Topic keys (contexts:).
                    var fields = HelpPages.ReadFrontMatter(text, out body);
                    title = FirstHeading(body) ?? FileTitle(id);
                    contexts = fields.TryGetValue("contexts", out var c) ? HelpPages.ParseList(c) : Array.Empty<string>();
                }
                docs[id] = new HelpDoc(id, title, body, page) { Contexts = contexts };
            }
            return new HelpCorpus(docs);
        }

        public static string Normalise(string docId) => docId.Replace('\\', '/').TrimStart('/');

        internal static string? FirstHeading(string markdown)
        {
            bool fence = false;
            foreach (var line in markdown.Split('\n'))
            {
                if (line.TrimStart().StartsWith("```", StringComparison.Ordinal)) { fence = !fence; continue; }
                if (!fence && HelpLinks.HeadingLevel(line) == 1) return line[1..].Trim();
            }
            return null;
        }

        private static string FileTitle(string docId)
            => Path.GetFileNameWithoutExtension(docId).Replace('-', ' ').Replace('_', ' ').Trim();
    }

    /// <summary>One entry of the Help Centre tree: a group (children) or a page link.</summary>
    public sealed class HelpNavNode
    {
        public HelpNavNode(string title, string? docId = null, string? anchor = null,
                           IReadOnlyList<HelpNavNode>? children = null, bool showCount = false, bool expanded = false)
        {
            Title = title;
            DocId = docId;
            Anchor = anchor;
            Children = children ?? Array.Empty<HelpNavNode>();
            ShowCount = showCount;
            IsExpanded = expanded;
        }

        public string Title { get; }
        /// <summary>Doc the entry opens; null for a group with no page of its own.</summary>
        public string? DocId { get; }
        public string? Anchor { get; }
        public IReadOnlyList<HelpNavNode> Children { get; }
        /// <summary>Show the number of pages beside the title ("3D + 4D (8)").</summary>
        public bool ShowCount { get; }
        /// <summary>Whether the group starts open.</summary>
        public bool IsExpanded { get; }

        public string Label => ShowCount ? $"{Title} ({Children.Count})" : Title;

        /// <summary>This node and every node below it, depth first.</summary>
        public IEnumerable<HelpNavNode> SelfAndDescendants()
        {
            yield return this;
            foreach (var c in Children)
                foreach (var d in c.SelfAndDescendants())
                    yield return d;
        }

        public override string ToString() => Label;
    }

    /// <summary>
    /// Builds the Help Centre tree (#2092): Start here, Guides by task, Fractal
    /// library, History &amp; people, Reference, Technical, Release notes, About
    /// &amp; hardware. Help pages are placed by their front-matter
    /// <c>category</c>; the other docs by the tables below. Every document in
    /// the corpus lands somewhere — a guide nobody placed goes under
    /// "More guides" so it is never unreachable.
    /// </summary>
    public static class HelpNav
    {
        public const string StartHere = "Start here";
        public const string GuidesByTask = "Guides by task";
        public const string FractalLibrary = "Fractal library";
        public const string HistoryAndPeople = "History & people";
        public const string Reference = "Reference";
        public const string Technical = "Technical";
        public const string ReleaseNotes = "Release notes";
        public const string AboutAndHardware = "About & hardware";
        public const string MoreGuides = "More guides";

        /// <summary>Doc the Help Centre opens on (Home).</summary>
        public const string HomeDocId = "Help/about.md";

        /// <summary>Guides by task: title, Help-page categories, other docs.</summary>
        private static readonly (string Title, string[] Categories, string[] Docs)[] TaskGuides =
        {
            ("Explore & navigate", new[] { "guide/using" },
                new[] { "User/Avalonia-UserGuide.md", "User/Regions-Guide.md", "User/CrossPlatform-UserGuide.md", "User/GPU-Shader-Cache.md" }),
            ("Colour & themes", new[] { "guide/colour" },
                new[] { "User/ColorThemeEditor-Guide.md" }),
            ("3D, relief & lighting", Array.Empty<string>(),
                new[] { "User/Relief3D-Guide.md", "User/Relief3D-Cookbook.md", "User/Lights-Guide.md",
                        "User/Volumetric-Lighting-Guide.md", "User/Volumetric-Lighting-Cookbook.md" }),
            ("Capture: image, poster, video", new[] { "guide/capture", "guide/audio" },
                new[] { "User/Capture-Guide.md", "User/Slideshow-AudioReactive-Guide.md", "User/Fractured-Audio-Cookbook.md" }),
            ("Scenes & animation", Array.Empty<string>(),
                new[] { "User/SceneEngine-UserGuide.md" }),
            ("Write your own fractal", new[] { "authoring" },
                new[] { "User/CalcGen-UserGuide.md", "User/ColorGen-UserGuide.md", "User/UserBulb-Guide.md" }),
            ("Batch & command line", new[] { "guide/batch" },
                new[] { "User/Benchmarks-Guide.md" }),
            ("Server & cluster", new[] { "guide/client-server" },
                new[] { "User/ClientServer-UserGuide.md", "User/ServerAdmin-Guide.md", "User/Distributed-UserGuide.md" }),
        };

        /// <summary>Fractal library groups: title, Help-page category, other docs.</summary>
        private static readonly (string Title, string Category, string[] Docs)[] LibraryGroups =
        {
            ("Overview", "library", Array.Empty<string>()),
            ("2D escape-time", "library/2d-escape-time", Array.Empty<string>()),
            ("Histogram", "library/histogram", Array.Empty<string>()),
            ("Procedural", "library/procedural", Array.Empty<string>()),
            ("3D + 4D", "library/3d-4d", Array.Empty<string>()),
            ("Scattering", "library/scattering", Array.Empty<string>()),
            ("Math Plane", "library/math-plane", new[] { "User/MathPlane-Guide.md", "User/MathPlane3D-Guide.md" }),
            ("Double slit", "library/double-slit", new[] { "User/DoubleSlit-Guide.md" }),
            ("Billiards", "library/billiards", new[] { "User/Billiard-Guide.md" }),
            ("Authoring", "library/authoring", new[] { "Help/reference/equation-grammar.md" }),
            ("Generated", "library/generated", Array.Empty<string>()),
        };

        /// <summary>Builds the tree for <paramref name="corpus"/>.</summary>
        public static IReadOnlyList<HelpNavNode> Build(HelpCorpus corpus)
        {
            var placed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HelpNavNode Leaf(string docId, string? title = null, string? anchor = null)
            {
                var d = corpus.Find(docId);
                if (anchor == null && d != null) placed.Add(d.DocId);
                return new HelpNavNode(title ?? d?.Title ?? docId, d?.DocId ?? docId, anchor);
            }
            IEnumerable<HelpNavNode> Existing(IEnumerable<string> ids)
                => ids.Where(corpus.Contains).Select(id => Leaf(id));
            IEnumerable<HelpDoc> PagesIn(string category)
                => corpus.Docs.Where(d => d.Page != null && string.Equals(d.Page.Category, category, StringComparison.OrdinalIgnoreCase))
                              .OrderBy(d => d.Page!.Order).ThenBy(d => d.Title, StringComparer.OrdinalIgnoreCase);
            IEnumerable<HelpDoc> Under(string folder)
                => corpus.Docs.Where(d => d.DocId.StartsWith(folder, StringComparison.OrdinalIgnoreCase))
                              .OrderBy(d => d.Title, StringComparer.OrdinalIgnoreCase);

            var roots = new List<HelpNavNode>();

            // Start here — the user guide's friendly tour, and the newest release notes.
            var start = new List<HelpNavNode>();
            if (corpus.Contains("User/Avalonia-UserGuide.md"))
                start.Add(new HelpNavNode("Welcome & first five minutes", "User/Avalonia-UserGuide.md", "a-friendly-tour"));
            if (NewestReleaseNotes(corpus) is { } newest)
                start.Add(new HelpNavNode("What's new", newest.DocId));
            roots.Add(new HelpNavNode(StartHere, children: start, expanded: true));

            // Guides by task.
            var tasks = new List<HelpNavNode>(Existing(new[] { "User/_Index.md" }));
            foreach (var (title, cats, docs) in TaskGuides)
            {
                var kids = cats.SelectMany(PagesIn).Select(d => Leaf(d.DocId)).Concat(Existing(docs)).ToList();
                if (kids.Count > 0) tasks.Add(new HelpNavNode(title, children: kids));
            }
            roots.Add(new HelpNavNode(GuidesByTask, children: tasks, expanded: true));
            int moreGuidesAt = roots.Count - 1;

            // Fractal library.
            var lib = new List<HelpNavNode>();
            foreach (var (title, cat, docs) in LibraryGroups)
            {
                var kids = PagesIn(cat).Select(d => Leaf(d.DocId)).Concat(Existing(docs)).ToList();
                if (kids.Count == 0) continue;
                lib.Add(kids.Count == 1 && title == "Overview"
                    ? kids[0]
                    : new HelpNavNode(title, children: kids, showCount: true));
            }
            roots.Add(new HelpNavNode(FractalLibrary, children: lib, expanded: true));

            // History & people — kept prominent: the preserved bio, timeline and links.
            var history = new List<HelpNavNode>();
            foreach (var d in PagesIn("history")) history.Add(Leaf(d.DocId));
            if (corpus.Contains("Help/library/2d-escape-time/mandelbrot.md"))
                history.Add(new HelpNavNode("Historical timeline", "Help/library/2d-escape-time/mandelbrot.md", "historical-timeline"));
            if (corpus.Contains("Help/library/2d-escape-time/newton.md"))
                history.Add(new HelpNavNode("Newton's method: historical notes", "Help/library/2d-escape-time/newton.md", "historical-notes"));
            if (corpus.Contains(HomeDocId))
                history.Add(new HelpNavNode("Links & further reading", HomeDocId, "links"));
            roots.Add(new HelpNavNode(HistoryAndPeople, children: history, expanded: true));

            // Reference.
            var reference = new List<HelpNavNode>();
            reference.AddRange(Existing(new[] { "User/Keyboard-Shortcuts.md" }));
            reference.AddRange(PagesIn("reference").Select(d => Leaf(d.DocId)));
            reference.AddRange(Existing(new[] { "Resources-Bibliography.md" }));
            roots.Add(new HelpNavNode(Reference, children: reference, expanded: true));

            // Technical — contributor pages, the Technical/ tree, plans, design notes.
            var tech = new List<HelpNavNode>();
            tech.AddRange(PagesIn("reference/contributors").Select(d => Leaf(d.DocId)));
            tech.AddRange(Existing(new[] { "_Index.md", "Technical/_Index.md", "Help/_Index.md", "Images/README.md" }));
            var techDocs = Under("Technical/").Where(d => !placed.Contains(d.DocId)).Select(d => Leaf(d.DocId)).ToList();
            if (techDocs.Count > 0) tech.Add(new HelpNavNode("Technical notes", children: techDocs, showCount: true));
            var plans = corpus.Docs.Where(d => !d.DocId.Contains('/') && !placed.Contains(d.DocId))
                                   .OrderBy(d => d.Title, StringComparer.OrdinalIgnoreCase).Select(d => Leaf(d.DocId)).ToList();
            if (plans.Count > 0) tech.Add(new HelpNavNode("Plans & roadmaps", children: plans, showCount: true));
            var design = Under("Design/").Select(d => Leaf(d.DocId)).ToList();
            if (design.Count > 0) tech.Add(new HelpNavNode("Design notes", children: design, showCount: true));
            var examples = Under("Examples/").Select(d => Leaf(d.DocId)).ToList();
            if (examples.Count > 0) tech.Add(new HelpNavNode("Examples", children: examples));
            roots.Add(new HelpNavNode(Technical, children: tech));

            // Release notes, newest first.
            var notes = corpus.Docs.Where(d => d.DocId.StartsWith("Release-Notes/", StringComparison.OrdinalIgnoreCase))
                                   .OrderByDescending(d => VersionOf(d.DocId)).Select(d => Leaf(d.DocId)).ToList();
            roots.Add(new HelpNavNode(ReleaseNotes, children: notes));

            // About & hardware, licences.
            var about = new List<HelpNavNode>();
            about.AddRange(PagesIn("about").Select(d => Leaf(d.DocId)));
            about.AddRange(Under("Licenses/").Select(d => Leaf(d.DocId)));
            roots.Add(new HelpNavNode(AboutAndHardware, children: about));

            // Anything not yet placed (a new guide, a page with a new category)
            // is still reachable, under Guides by task → More guides.
            var rest = corpus.Docs.Where(d => !placed.Contains(d.DocId))
                                  .OrderBy(d => d.DocId, StringComparer.OrdinalIgnoreCase)
                                  .Select(d => Leaf(d.DocId)).ToList();
            if (rest.Count > 0)
            {
                var g = roots[moreGuidesAt];
                roots[moreGuidesAt] = new HelpNavNode(g.Title, g.DocId, g.Anchor,
                    g.Children.Append(new HelpNavNode(MoreGuides, children: rest, showCount: true)).ToList(),
                    g.ShowCount, g.IsExpanded);
            }
            return roots;
        }

        /// <summary>
        /// The tree path to every doc's first page entry (an entry without an
        /// anchor, so "Historical timeline" doesn't become Mandelbrot's path):
        /// doc id → group titles, top first, ending with the page title.
        /// </summary>
        public static IReadOnlyDictionary<string, IReadOnlyList<string>> Paths(IReadOnlyList<HelpNavNode> roots)
        {
            var map = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
            void Walk(HelpNavNode n, List<string> trail)
            {
                trail.Add(n.Title);
                if (n.DocId != null && n.Anchor == null && !map.ContainsKey(n.DocId)) map[n.DocId] = trail.ToArray();
                foreach (var c in n.Children) Walk(c, trail);
                trail.RemoveAt(trail.Count - 1);
            }
            foreach (var r in roots) Walk(r, new List<string>());
            return map;
        }

        /// <summary>Breadcrumb text for a path ("Fractal library › 3D + 4D › Mandelbox").</summary>
        public static string Breadcrumb(IEnumerable<string> path) => string.Join(" › ", path);

        /// <summary>The release-notes doc with the highest version number, or null.</summary>
        public static HelpDoc? NewestReleaseNotes(HelpCorpus corpus)
            => corpus.Docs.Where(d => d.DocId.StartsWith("Release-Notes/", StringComparison.OrdinalIgnoreCase))
                          .OrderByDescending(d => VersionOf(d.DocId)).FirstOrDefault();

        private static Version VersionOf(string docId)
        {
            string name = Path.GetFileNameWithoutExtension(docId).TrimStart('v', 'V');
            return Version.TryParse(name, out var v) ? v : new Version(0, 0);
        }
    }

    /// <summary>One search hit.</summary>
    /// <param name="Title">What matched: the page title, or the heading.</param>
    /// <param name="Breadcrumb">Where it is ("Fractal library › 3D + 4D", or the page's path for a heading).</param>
    public sealed record HelpSearchHit(string Title, string Breadcrumb, string DocId, string? Anchor, HelpSearchKind Kind, int Score);

    public enum HelpSearchKind { Title, Alias, Heading, Context }

    /// <summary>
    /// The Help Centre's in-memory search (#2092): an inverted index over every
    /// document's title, aliases, headings and context labels (the Help.Topic
    /// keys of H4 #2093). Every query word must prefix-match a word of the
    /// entry; titles outrank aliases, aliases outrank headings.
    /// </summary>
    public sealed class HelpSearchIndex
    {
        private sealed record Entry(string Text, string Breadcrumb, string DocId, string? Anchor, HelpSearchKind Kind, string Lower);

        private readonly List<Entry> _entries = new();
        private readonly string[] _terms;
        private readonly List<int>[] _postings;

        private HelpSearchIndex(List<Entry> entries)
        {
            _entries = entries;
            var byTerm = new SortedDictionary<string, List<int>>(StringComparer.Ordinal);
            for (int i = 0; i < entries.Count; i++)
                foreach (var t in Tokens(entries[i].Text).Distinct())
                {
                    if (!byTerm.TryGetValue(t, out var list)) byTerm[t] = list = new List<int>();
                    list.Add(i);
                }
            _terms = byTerm.Keys.ToArray();
            _postings = byTerm.Values.ToArray();
        }

        public int EntryCount => _entries.Count;

        public static HelpSearchIndex Build(HelpCorpus corpus, IReadOnlyList<HelpNavNode> nav)
        {
            var paths = HelpNav.Paths(nav);
            var entries = new List<Entry>();
            foreach (var doc in corpus.Docs)
            {
                var path = paths.TryGetValue(doc.DocId, out var p) ? p : new[] { doc.Title };
                // The page's own place: its groups, without the page title.
                string where = HelpNav.Breadcrumb(path.Take(Math.Max(1, path.Count - 1)));
                string pagePath = HelpNav.Breadcrumb(path);
                void Add(string text, string crumb, string? anchor, HelpSearchKind kind)
                {
                    if (string.IsNullOrWhiteSpace(text)) return;
                    entries.Add(new Entry(text.Trim(), crumb, doc.DocId, anchor, kind, text.Trim().ToLowerInvariant()));
                }
                Add(doc.Title, where, null, HelpSearchKind.Title);
                if (doc.Page != null)
                {
                    foreach (var a in doc.Page.Aliases)
                        if (!string.Equals(a, doc.Title, StringComparison.OrdinalIgnoreCase)) Add(a, pagePath, null, HelpSearchKind.Alias);
                    foreach (var c in doc.Page.Contexts) Add(c, pagePath, null, HelpSearchKind.Context);
                }
                foreach (var h in HelpLinks.ExtractAnchors(doc.Markdown))
                    if (h.Level >= 2) Add(h.Title, pagePath, h.Slug, HelpSearchKind.Heading);
            }
            return new HelpSearchIndex(entries);
        }

        /// <summary>The best <paramref name="max"/> hits for <paramref name="query"/>, best first.</summary>
        public IReadOnlyList<HelpSearchHit> Search(string query, int max = 30)
        {
            var words = Tokens(query).Distinct().ToList();
            if (words.Count == 0) return Array.Empty<HelpSearchHit>();
            HashSet<int>? hits = null;
            foreach (var w in words)
            {
                var match = new HashSet<int>();
                int i = LowerBound(w);
                for (; i < _terms.Length && _terms[i].StartsWith(w, StringComparison.Ordinal); i++)
                    match.UnionWith(_postings[i]);
                if (hits == null) hits = match; else hits.IntersectWith(match);
                if (hits.Count == 0) return Array.Empty<HelpSearchHit>();
            }
            string q = query.Trim().ToLowerInvariant();
            var seen = new HashSet<(string, string?)>();
            return hits!.Select(i => (e: _entries[i], score: Score(_entries[i], q)))
                        .OrderByDescending(x => x.score)
                        .ThenBy(x => x.e.Text.Length)
                        .ThenBy(x => x.e.Text, StringComparer.OrdinalIgnoreCase)
                        .Where(x => seen.Add((x.e.DocId.ToLowerInvariant(), x.e.Anchor)))
                        .Take(max)
                        .Select(x => new HelpSearchHit(x.e.Text, x.e.Breadcrumb, x.e.DocId, x.e.Anchor, x.e.Kind, x.score))
                        .ToList();
        }

        private static int Score(Entry e, string q)
        {
            int s = e.Kind switch
            {
                HelpSearchKind.Title => 100,
                HelpSearchKind.Alias => 70,
                HelpSearchKind.Heading => 50,
                _ => 30,
            };
            if (e.Lower == q) s += 60;
            else if (e.Lower.StartsWith(q, StringComparison.Ordinal)) s += 30;
            else if (e.Lower.Contains(q, StringComparison.Ordinal)) s += 10;
            return s;
        }

        private int LowerBound(string w)
        {
            int lo = 0, hi = _terms.Length;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (string.CompareOrdinal(_terms[mid], w) < 0) lo = mid + 1; else hi = mid;
            }
            return lo;
        }

        /// <summary>Lower-case words: runs of letters and digits.</summary>
        public static IEnumerable<string> Tokens(string text)
        {
            var sb = new StringBuilder();
            foreach (char ch in text)
            {
                if (char.IsLetterOrDigit(ch)) { sb.Append(char.ToLowerInvariant(ch)); continue; }
                if (sb.Length > 0) { yield return sb.ToString(); sb.Clear(); }
            }
            if (sb.Length > 0) yield return sb.ToString();
        }
    }

    /// <summary>One "In the app" action a help page offers.</summary>
    /// <param name="Key">Action key: <c>type/&lt;FractalType&gt;</c> or one of <see cref="HelpAppActions.Forms"/>.</param>
    public sealed record HelpAppAction(string Key, string Label);

    /// <summary>
    /// "In the app" actions (#2092). A library page whose front matter names
    /// <c>types:</c> offers "Switch to &lt;type&gt;" and "Open its Params"; a
    /// page's <c>actions:</c> adds forms from <see cref="Forms"/>. The same keys
    /// work as Markdown links with the <c>app:</c> scheme
    /// (<c>[Open Relief 3D](app:relief-3d)</c>). The shell runs them.
    /// </summary>
    public static class HelpAppActions
    {
        public const string Scheme = "app:";
        public const string TypePrefix = "type/";
        public const string Params = "params";

        /// <summary>Forms a page may open, key → button label.</summary>
        public static readonly IReadOnlyDictionary<string, string> Forms = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [Params] = "Open its Params",
            ["relief-3d"] = "Open Relief 3D",
            ["lighting-fx"] = "Open Lighting & FX",
            ["theme-editor"] = "Open the Color Theme Editor",
            ["colorgen-editor"] = "Open the ColorGen editor",
            ["scene-editor"] = "Open the Scene Editor",
            ["regions"] = "Open the Region editor",
            ["assets"] = "Open the Asset Manager",
            ["control-center"] = "Open the Control Center",
            ["ascii-fx"] = "Open the ASCII FX panel",
            ["physics-lab"] = "Open the Physics Lab",   // #2256
        };

        /// <summary>The actions a page offers, in order: switch, Params, then its own.</summary>
        public static IReadOnlyList<HelpAppAction> ForPage(HelpPage? page)
        {
            var list = new List<HelpAppAction>();
            if (page == null) return list;
            foreach (var t in page.Types)
                list.Add(new HelpAppAction(TypePrefix + t, "Switch to " + page.Title));
            if (page.Types.Count > 0) list.Add(new HelpAppAction(Params, Forms[Params]));
            foreach (var a in page.Actions)
                if (Forms.TryGetValue(a, out var label) && list.All(x => !string.Equals(x.Key, a, StringComparison.OrdinalIgnoreCase)))
                    list.Add(new HelpAppAction(a, label));
            // One "Switch to" per page: a page covering several types switches to the first.
            return list.Where((x, i) => !x.Key.StartsWith(TypePrefix, StringComparison.Ordinal) || i == 0).ToList();
        }

        /// <summary>True for a known key (<c>type/X</c> with a non-empty X, or a form key).</summary>
        public static bool IsKnown(string key)
            => key.StartsWith(TypePrefix, StringComparison.Ordinal) ? key.Length > TypePrefix.Length : Forms.ContainsKey(key);

        /// <summary>The action key of an <c>app:</c> link, or null for any other href.</summary>
        public static string? FromHref(string href)
            => href.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase) ? href[Scheme.Length..].Trim() : null;
    }

    /// <summary>
    /// "Open in browser" (#2092): maps a doc and anchor to its page on the
    /// static site DocSiteGen builds (<c>Docs/site/&lt;path&gt;.html#anchor</c>).
    /// The site root is the <c>FF_HELP_SITE</c> setting (a URL or a folder), else
    /// a <c>Docs/site</c> folder found above the program, else the doc's page
    /// on GitHub.
    /// </summary>
    public static class HelpSite
    {
        public const string SiteEnvVar = "FF_HELP_SITE";

        /// <summary>The page's address under <paramref name="siteRoot"/>, or on GitHub when the root is null.</summary>
        public static string PageUrl(string docId, string? anchor, string? siteRoot)
        {
            string id = HelpCorpus.Normalise(docId);
            string frag = string.IsNullOrEmpty(anchor) ? "" : "#" + anchor;
            if (string.IsNullOrWhiteSpace(siteRoot))
                return HelpLinks.RepoUrl("Docs/" + id, fragment: anchor);
            string html = HelpSiteMap.PagePath(id);   // #2095: the path DocSiteGen writes
            if (siteRoot.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || siteRoot.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                return siteRoot.TrimEnd('/') + "/" + string.Join('/', html.Split('/').Select(Uri.EscapeDataString)) + frag;
            string file = Path.GetFullPath(Path.Combine(siteRoot, html.Replace('/', Path.DirectorySeparatorChar)));
            return new Uri(file).AbsoluteUri + frag;
        }

        /// <summary>
        /// The site root to use: <c>FF_HELP_SITE</c> when set, else the first
        /// <c>Docs/site</c> with an <c>index.html</c> in <paramref name="startDir"/>
        /// or a folder above it; null when there is none.
        /// </summary>
        public static string? FindSiteRoot(string startDir, Func<string, string?>? env = null)
        {
            string? configured = (env ?? Environment.GetEnvironmentVariable)(SiteEnvVar);
            if (!string.IsNullOrWhiteSpace(configured)) return configured.Trim();
            for (var dir = new DirectoryInfo(startDir); dir != null; dir = dir.Parent)
            {
                string site = Path.Combine(dir.FullName, "Docs", "site");
                if (File.Exists(Path.Combine(site, "index.html"))) return site;
            }
            return null;
        }
    }

    /// <summary>Live Markdown for pages whose front matter says <c>generated:</c> (#2092).</summary>
    public static class HelpGenerated
    {
        public const string SystemInfo = "system-info";
        public const string BatchFlags = "batch-flags";

        /// <summary>
        /// The batch flag reference from <see cref="BatchFlagCatalog"/> — the
        /// same specs <c>--batch --help</c> prints — one heading per flag so
        /// the Help Centre's search and "On this page" list find each one.
        /// The per-light flags show once as <c>--lightN-*</c>.
        /// </summary>
        public static string BatchFlagsMarkdown()
        {
            var sb = new StringBuilder();
            foreach (BatchFlagGroup g in Enum.GetValues<BatchFlagGroup>())
            {
                var specs = BatchFlagCatalog.InGroup(g).Where(s => s.LightNumber <= 1).ToList();
                if (specs.Count == 0) continue;
                sb.Append("## ").Append(BatchFlagCatalog.GroupTitle(g)).Append("\n\n");
                foreach (var s in specs)
                {
                    string Shown(string n) => s.LightNumber > 0 ? n.Replace("--light1-", "--lightN-", StringComparison.Ordinal) : n;
                    sb.Append("### ").Append(Shown(s.Name)).Append("\n\n");
                    sb.Append("```text\n");
                    var head = new StringBuilder(Shown(s.Name));
                    if (s.ValueHint != null) head.Append(' ').Append(s.ValueHint);
                    foreach (var a in s.Aliases) head.Append(", ").Append(a);
                    sb.Append(head).Append('\n');
                    foreach (var line in Wrap(Shown(BatchFlagCatalog.Describe(s)), 78)) sb.Append(line).Append('\n');
                    sb.Append("```\n\n");
                }
            }
            return sb.ToString();
        }

        /// <summary>The host's system information as a text block.</summary>
        public static string SystemInfoMarkdown(string systemInfoText)
            => "## This computer\n\n```text\n" + systemInfoText.Replace("\r\n", "\n").TrimEnd('\n') + "\n```\n";

        private static IEnumerable<string> Wrap(string text, int width)
        {
            var line = new StringBuilder();
            foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (line.Length > 0 && line.Length + 1 + word.Length > width)
                {
                    yield return line.ToString();
                    line.Clear();
                }
                if (line.Length > 0) line.Append(' ');
                line.Append(word);
            }
            if (line.Length > 0) yield return line.ToString();
        }
    }
}
