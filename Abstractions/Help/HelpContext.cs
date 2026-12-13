// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Help/HelpContext.cs
//
// #2093 (help uplift H4, epic #2089) — contextual help. A control, section or
// form in the UI carries a Help.Topic key (UI.Avalonia/Controls/Help.cs); the
// docs say which keys open them in their front matter (contexts:, on any doc
// under Docs/). This file is the UI-free part:
//
//   HelpContextMap    key → doc (+ section), built from the corpus
//   ResolveChain      F1's order: control → section → form → the active
//                     fractal type's library page (type-specific forms) →
//                     Help home. It never ends on a dead page.
//   HelpFacts         the drawer's facts block (control, range / default,
//                     batch flag from BatchFlagCatalog, shortcut)
//
// A key is a dotted name (form.relief-3d, cc.look, type.Mandelbrot). Either
// side may name a section with "#anchor": the front matter
// (contexts: [form.animation-editor#the-animation-editor-2080]) or the
// control (Help.Topic="form.relief-3d#shadows"). The control's anchor wins;
// an anchor that isn't on the page makes that key miss, so F1 falls back to
// the next one up the chain rather than opening the wrong place.

using System;
using System.Collections.Generic;
using System.Linq;
using FracturingFog.Batch;

namespace FracturingFog.Help
{
    /// <summary>Where a topic opens: a doc and, when known, a section in it.</summary>
    /// <param name="DocId">Path under <c>Docs/</c>.</param>
    /// <param name="Anchor">Section slug, or null for the top of the doc.</param>
    /// <param name="DocTitle">The doc's title.</param>
    /// <param name="SectionTitle">The section's heading text, or null.</param>
    public sealed record HelpTarget(string DocId, string? Anchor, string DocTitle, string? SectionTitle)
    {
        /// <summary>The section's heading, else the doc title.</summary>
        public string Title => SectionTitle ?? DocTitle;
    }

    /// <summary>Which step of F1's order found the help.</summary>
    public enum HelpResolveStep
    {
        /// <summary>A Help.Topic on the control or one of its sections / forms.</summary>
        Topic,
        /// <summary>The active fractal type's library page (type-specific form).</summary>
        FractalType,
        /// <summary>Nothing matched: Help home.</summary>
        Home,
    }

    /// <summary>The result of <see cref="HelpContextMap.ResolveChain"/>.</summary>
    /// <param name="Index">Position in the topic chain that matched; -1 for the type or home steps.</param>
    public sealed record HelpResolution(HelpTarget Target, HelpResolveStep Step, int Index);

    /// <summary>Help.Topic key → doc (+ section), from the docs' front matter (#2093).</summary>
    public sealed class HelpContextMap
    {
        private readonly HelpCorpus _corpus;
        private readonly Dictionary<string, (string DocId, string? Anchor)> _map;
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, List<HelpLinks.Anchor>> _anchors = new(StringComparer.OrdinalIgnoreCase);

        private HelpContextMap(HelpCorpus corpus, Dictionary<string, (string, string?)> map, List<string> conflicts)
        {
            _corpus = corpus;
            _map = map;
            Conflicts = conflicts;
        }

        /// <summary>Doc F1 falls back to when nothing else matches.</summary>
        public const string HomeDocId = HelpNav.HomeDocId;

        /// <summary>Every key, as the docs spell them.</summary>
        public IReadOnlyCollection<string> Keys => _map.Keys;

        /// <summary>Keys two docs both claim ("key: a.md, b.md"); the first doc (by id) keeps it.</summary>
        public IReadOnlyList<string> Conflicts { get; }

        /// <summary>The doc and front-matter anchor a key names, or null.</summary>
        public (string DocId, string? Anchor)? Entry(string key)
            => _map.TryGetValue(key, out var e) ? e : null;

        public static HelpContextMap Build(HelpCorpus corpus)
        {
            var map = new Dictionary<string, (string, string?)>(StringComparer.OrdinalIgnoreCase);
            var conflicts = new List<string>();
            foreach (var doc in corpus.Docs.OrderBy(d => d.DocId, StringComparer.OrdinalIgnoreCase))
                foreach (var ctx in doc.Contexts)
                {
                    var (key, anchor) = Split(ctx);
                    if (key.Length == 0) continue;
                    if (map.TryGetValue(key, out var had))
                    {
                        if (!string.Equals(had.Item1, doc.DocId, StringComparison.OrdinalIgnoreCase))
                            conflicts.Add(key + ": " + had.Item1 + ", " + doc.DocId);
                        continue;
                    }
                    map[key] = (doc.DocId, anchor);
                }
            return new HelpContextMap(corpus, map, conflicts);
        }

        /// <summary><c>key#anchor</c> → (key, anchor); no <c>#</c> → (key, null).</summary>
        public static (string Key, string? Anchor) Split(string topic)
        {
            string t = (topic ?? "").Trim();
            int hash = t.IndexOf('#');
            if (hash < 0) return (t, null);
            string a = t[(hash + 1)..].Trim();
            return (t[..hash].Trim(), a.Length > 0 ? a : null);
        }

        /// <summary>
        /// Where <paramref name="topic"/> opens, or null when its key is
        /// unknown or the anchor it names isn't on the page.
        /// </summary>
        public HelpTarget? Resolve(string? topic)
        {
            if (string.IsNullOrWhiteSpace(topic)) return null;
            var (key, ownAnchor) = Split(topic);
            if (!_map.TryGetValue(key, out var e)) return null;
            var doc = _corpus.Find(e.DocId);
            if (doc == null) return null;
            string? want = ownAnchor ?? e.Anchor;
            if (want == null) return new HelpTarget(doc.DocId, null, doc.Title, null);
            var a = HelpLinks.FindAnchor(AnchorsOf(doc), want);
            if (a == null) return null;
            return new HelpTarget(doc.DocId, a.Slug, doc.Title, a.Level > 0 ? a.Title : null);
        }

        /// <summary>Help home (the About page).</summary>
        public HelpTarget Home
        {
            get
            {
                var doc = _corpus.Find(HomeDocId);
                return new HelpTarget(HomeDocId, null, doc?.Title ?? "Help", null);
            }
        }

        /// <summary>
        /// F1's order (#2093): the first key of <paramref name="topics"/>
        /// (nearest first: the control, its sections, the form) that resolves;
        /// else, when the form is type-specific, the active fractal type's
        /// library page; else Help home. Never null, never a dead page.
        /// </summary>
        public HelpResolution ResolveChain(IReadOnlyList<string> topics, string? fractalType, bool typeSpecific)
        {
            for (int i = 0; i < topics.Count; i++)
                if (Resolve(topics[i]) is { } t) return new HelpResolution(t, HelpResolveStep.Topic, i);
            if (typeSpecific && TypePage(fractalType) is { } tp)
                return new HelpResolution(tp, HelpResolveStep.FractalType, -1);
            return new HelpResolution(Home, HelpResolveStep.Home, -1);
        }

        /// <summary>The library page for a fractal type (key <c>type.&lt;name&gt;</c>), or null.</summary>
        public HelpTarget? TypePage(string? fractalType)
            => string.IsNullOrWhiteSpace(fractalType) ? null : Resolve("type." + fractalType);

        /// <summary>Headings and explicit anchors of a doc (cached).</summary>
        public IReadOnlyList<HelpLinks.Anchor> AnchorsOf(HelpDoc doc)
            => _anchors.GetOrAdd(doc.DocId, _ => HelpLinks.ExtractAnchors(doc.Markdown));
    }

    /// <summary>One row of the drawer's facts block.</summary>
    public sealed record HelpFact(string Label, string Value);

    /// <summary>The drawer's facts block (#2093): what the control is and how to reach it.</summary>
    public static class HelpFacts
    {
        /// <summary>
        /// Rows for a control: its name, range and default (from the control
        /// or its view model where known), its batch flag (checked against
        /// <see cref="BatchFlagCatalog"/>, whose range / default fill gaps)
        /// and its shortcut. Unknown values are left out.
        /// </summary>
        public static IReadOnlyList<HelpFact> Build(string? control, string? range, string? dflt,
                                                    string? batchFlag, string? shortcut)
        {
            var rows = new List<HelpFact>();
            var spec = string.IsNullOrWhiteSpace(batchFlag) ? null : BatchFlagCatalog.Find(FlagName(batchFlag));
            if (!string.IsNullOrWhiteSpace(control)) rows.Add(new HelpFact("Control", control.Trim()));
            if (string.IsNullOrWhiteSpace(range) && spec != null && (spec.Min.HasValue || spec.Max.HasValue))
                range = BatchFlagCatalog.RangeText(spec);
            if (string.IsNullOrWhiteSpace(range) && spec is { Choices.Length: > 0 })
                range = string.Join(" | ", spec.Choices);
            if (string.IsNullOrWhiteSpace(dflt)) dflt = spec?.Default;
            if (!string.IsNullOrWhiteSpace(range) || !string.IsNullOrWhiteSpace(dflt))
                rows.Add(new HelpFact("Range", string.Join(" · ", new[] { range, dflt is { Length: > 0 } ? "default " + dflt : null }
                                                                    .Where(x => !string.IsNullOrWhiteSpace(x)))));
            if (!string.IsNullOrWhiteSpace(batchFlag))
                rows.Add(new HelpFact("Batch", batchFlag.Trim()));
            if (!string.IsNullOrWhiteSpace(shortcut)) rows.Add(new HelpFact("Shortcut", shortcut.Trim()));
            return rows;
        }

        /// <summary><c>--flag VALUE</c> / <c>--param Key=V</c> → the flag name alone.</summary>
        public static string FlagName(string batchFlag)
        {
            string f = batchFlag.Trim();
            int sp = f.IndexOfAny(new[] { ' ', '=' });
            return sp < 0 ? f : f[..sp];
        }
    }
}
