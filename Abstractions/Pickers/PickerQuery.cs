// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Pickers/PickerQuery.cs
//
// #2056 — the UI-free half of the shared picker flyout: one entry shape, the
// filter (search + chip + category + favourites) → group pipeline, and
// stepping through the filtered list for the ‹ › buttons, the mouse wheel and
// the [ / ] keys. The Avalonia PickerFlyout renders what this produces; the
// Type, Theme, Region and Quick Switch pickers all feed it.

using System;
using System.Collections.Generic;
using System.Linq;

namespace FracturingFog.Pickers
{
    /// <summary>One row a picker can show.</summary>
    /// <param name="Key">Stable id (persisted for favourites / recents).</param>
    /// <param name="Title">Main text.</param>
    /// <param name="Subtitle">Second line / detail text, or null.</param>
    /// <param name="Group">Category the row is grouped under.</param>
    /// <param name="SearchText">Lower-case haystack the search terms match against.</param>
    /// <param name="Tags">Chip tags the row belongs to (e.g. "2d", "3d", "physics").</param>
    /// <param name="Payload">Caller object (the FractalType, theme name, …).</param>
    public sealed record PickerEntry(
        string Key, string Title, string? Subtitle, string Group, string SearchText,
        IReadOnlyCollection<string> Tags, object? Payload = null);

    /// <summary>A chip in the picker's chip row.</summary>
    /// <param name="Tag">Tag to match (<see cref="PickerQuery.AllChip"/> and
    /// <see cref="PickerQuery.FavouritesChip"/> are special).</param>
    /// <param name="Label">Text on the chip.</param>
    public sealed record PickerChip(string Tag, string Label);

    /// <summary>One group of filtered rows.</summary>
    public sealed record PickerGroup(string Group, IReadOnlyList<PickerEntry> Entries);

    /// <summary>Filter / group / step logic for pickers.</summary>
    public static class PickerQuery
    {
        /// <summary>Chip tag that matches every row.</summary>
        public const string AllChip = "";
        /// <summary>Chip tag that matches favourited rows.</summary>
        public const string FavouritesChip = "*fav";

        /// <summary>True when <paramref name="e"/> passes every filter. Search
        /// is whitespace-split; every term must appear in the entry's
        /// <see cref="PickerEntry.SearchText"/> or title (case-insensitive).</summary>
        public static bool Matches(PickerEntry e, string? search, string? chip, string? group,
            IReadOnlySet<string>? favourites)
        {
            if (!string.IsNullOrEmpty(group) && !string.Equals(e.Group, group, StringComparison.Ordinal)) return false;
            if (!string.IsNullOrEmpty(chip))
            {
                if (chip == FavouritesChip)
                {
                    if (favourites == null || !favourites.Contains(e.Key)) return false;
                }
                else if (!e.Tags.Contains(chip, StringComparer.OrdinalIgnoreCase)) return false;
            }
            if (!string.IsNullOrWhiteSpace(search))
            {
                foreach (var term in search.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (e.SearchText.IndexOf(term, StringComparison.OrdinalIgnoreCase) < 0 &&
                        e.Title.IndexOf(term, StringComparison.OrdinalIgnoreCase) < 0)
                        return false;
                }
            }
            return true;
        }

        /// <summary>Filtered rows grouped by <see cref="PickerEntry.Group"/>, in
        /// <paramref name="groupOrder"/> order (groups not listed follow in
        /// order of first appearance). Row order inside a group is the input order.</summary>
        public static List<PickerGroup> Apply(IEnumerable<PickerEntry> entries, string? search, string? chip,
            string? group, IReadOnlySet<string>? favourites, IReadOnlyList<string>? groupOrder = null)
        {
            var buckets = new Dictionary<string, List<PickerEntry>>(StringComparer.Ordinal);
            var seen = new List<string>();
            foreach (var e in entries)
            {
                if (!Matches(e, search, chip, group, favourites)) continue;
                if (!buckets.TryGetValue(e.Group, out var list))
                {
                    buckets[e.Group] = list = new List<PickerEntry>();
                    seen.Add(e.Group);
                }
                list.Add(e);
            }
            var order = new List<string>();
            if (groupOrder != null)
                foreach (var g in groupOrder)
                    if (buckets.ContainsKey(g) && !order.Contains(g)) order.Add(g);
            foreach (var g in seen)
                if (!order.Contains(g)) order.Add(g);
            return order.Select(g => new PickerGroup(g, buckets[g])).ToList();
        }

        /// <summary>Rows per group before any category filter — the counts
        /// the category rail shows for the current search + chip.</summary>
        public static Dictionary<string, int> GroupCounts(IEnumerable<PickerEntry> entries, string? search,
            string? chip, IReadOnlySet<string>? favourites)
        {
            var d = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var e in entries)
                if (Matches(e, search, chip, null, favourites))
                    d[e.Group] = d.TryGetValue(e.Group, out var n) ? n + 1 : 1;
            return d;
        }

        /// <summary>
        /// #2059 scope prefixes: when <paramref name="search"/> starts with one
        /// of <paramref name="prefixes"/>' keys (longest match first, case-
        /// insensitive) the rest is the search and the value is the chip tag
        /// to filter by. Otherwise the search is returned unchanged, tag null.
        /// </summary>
        public static (string Search, string? Tag) ParsePrefix(string? search, IReadOnlyDictionary<string, string>? prefixes)
        {
            string s = (search ?? "").TrimStart();
            if (prefixes != null)
                foreach (var kv in prefixes.OrderByDescending(k => k.Key.Length))
                    if (s.StartsWith(kv.Key, StringComparison.OrdinalIgnoreCase))
                        return (s.Substring(kv.Key.Length).Trim(), kv.Value);
            return (search ?? "", null);
        }

        /// <summary>Keeps the first <paramref name="max"/> rows of each group
        /// (Quick Switch shows the top hits per group under "All").</summary>
        public static List<PickerGroup> Limit(IEnumerable<PickerGroup> groups, int max)
            => groups.Select(g => g.Entries.Count <= max ? g : new PickerGroup(g.Group, g.Entries.Take(max).ToList())).ToList();

        /// <summary>Flattens groups back to the order the list shows.</summary>
        public static List<PickerEntry> Flatten(IEnumerable<PickerGroup> groups)
            => groups.SelectMany(g => g.Entries).ToList();

        /// <summary>
        /// The row <paramref name="delta"/> steps from <paramref name="currentKey"/>
        /// in <paramref name="ordered"/>, wrapping at the ends. When the current
        /// row isn't in the list (filtered out), +1 lands on the first row and
        /// −1 on the last. Null for an empty list.
        /// </summary>
        public static PickerEntry? Step(IReadOnlyList<PickerEntry> ordered, string? currentKey, int delta)
        {
            if (ordered.Count == 0) return null;
            int idx = -1;
            for (int i = 0; i < ordered.Count; i++)
                if (string.Equals(ordered[i].Key, currentKey, StringComparison.Ordinal)) { idx = i; break; }
            if (idx < 0) return delta >= 0 ? ordered[0] : ordered[^1];
            int n = ordered.Count;
            int next = ((idx + delta) % n + n) % n;
            return ordered[next];
        }
    }
}
