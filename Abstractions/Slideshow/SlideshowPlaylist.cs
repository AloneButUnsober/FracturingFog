// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Slideshow/SlideshowPlaylist.cs
//
// #2082 — one definition of "which regions does this preset play, in what
// order, with which themes". The interactive SlideshowEngine, the video
// slideshow loop, the --batch slideshow and the Slideshow form's "Up next"
// strip all call it, so the preview is the real playlist and a fixed seed
// plays the same order everywhere.

using System;
using System.Collections.Generic;
using FracturingFog.Models;

namespace FracturingFog.Slideshow;

/// <summary>A region the slideshow could play: name, fractal type (enum name)
/// and quality-preset name, as the filters see it.</summary>
public sealed record SlideshowRegionInfo(string Name, string FractalType, string Quality);

/// <summary>#2082 — shared region filter, region order and per-region theme pool.</summary>
public static class SlideshowPlaylist
{
    /// <summary>
    /// The region-name restriction a preset asks for: null = no restriction
    /// (every region the other filters allow); otherwise only these names, and an
    /// empty set means nothing plays. A hand-pick or favourites list is always
    /// authoritative, so an empty pick is never "everything". "All matching"
    /// ignores the list, except that presets saved before #2082 kept their
    /// hand-pick in the list with no mode, so a non-empty list still restricts.
    /// </summary>
    public static HashSet<string>? RegionRestriction(SlideshowConfig? cfg)
    {
        if (cfg == null) return null;
        var list = cfg.IncludedRegions;
        if (cfg.RegionPick == SlideshowRegionPick.AllMatching && (list == null || list.Count == 0))
            return null;
        return list == null
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(list, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Narrow <paramref name="names"/> (in order) by the preset's region list,
    /// fractal-type filter and quality filter. A filter that matches nothing
    /// returns an empty list: an unsatisfiable filter means "no regions", not
    /// "show everything". Fractal-type names in the preset are canonicalised
    /// (#1154 / #1155 renamed types).
    /// </summary>
    public static IReadOnlyList<string> FilterRegions(
        IReadOnlyList<string> names, SlideshowConfig? cfg,
        Func<string, string> typeOf, Func<string, string> qualityOf)
    {
        ArgumentNullException.ThrowIfNull(names);
        var inc = RegionRestriction(cfg);
        var ft = cfg?.FilterFractalTypes;
        var qp = cfg?.FilterQualityPresets;
        bool hasFt = ft != null && ft.Count > 0;
        bool hasQp = qp != null && qp.Count > 0;
        if (inc == null && !hasFt && !hasQp) return names;

        HashSet<string>? ftSet = null;
        if (hasFt)
        {
            ftSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in ft!) ftSet.Add(FractalTypeNames.Canonical(t));
        }
        var qpSet = hasQp ? new HashSet<string>(qp!, StringComparer.OrdinalIgnoreCase) : null;

        var filtered = new List<string>(names.Count);
        foreach (var n in names)
        {
            if (inc != null && !inc.Contains(n)) continue;
            if (ftSet != null && !ftSet.Contains(typeOf(n) ?? string.Empty)) continue;
            if (qpSet != null && !qpSet.Contains(qualityOf(n) ?? string.Empty)) continue;
            filtered.Add(n);
        }
        return filtered;
    }

    /// <summary><see cref="FilterRegions(IReadOnlyList{string}, SlideshowConfig?, Func{string, string}, Func{string, string})"/>
    /// over <see cref="SlideshowRegionInfo"/> rows.</summary>
    public static IReadOnlyList<string> FilterRegions(IReadOnlyList<SlideshowRegionInfo> regions, SlideshowConfig? cfg)
    {
        ArgumentNullException.ThrowIfNull(regions);
        var names = new List<string>(regions.Count);
        var byName = new Dictionary<string, SlideshowRegionInfo>(StringComparer.Ordinal);
        foreach (var r in regions)
        {
            names.Add(r.Name);
            byName[r.Name] = r;
        }
        return FilterRegions(names, cfg,
            n => byName.TryGetValue(n, out var r) ? r.FractalType : string.Empty,
            n => byName.TryGetValue(n, out var r) ? r.Quality : string.Empty);
    }

    /// <summary>True when the preset plays each region's own curated themes.</summary>
    public static bool UsesRegionThemes(SlideshowConfig? cfg) => cfg?.ThemePick == SlideshowThemePick.RegionOwn;

    /// <summary>
    /// "Region's own" theme pool: the entries of <paramref name="pool"/> that the
    /// region lists in its curated themes (case-insensitive, pool order). A region
    /// with no curated themes, or none that are in the pool, uses the whole pool,
    /// so a leg always has a theme.
    /// </summary>
    public static IReadOnlyList<string> ThemesForRegion(IReadOnlyList<string> pool, IEnumerable<string>? curated)
    {
        ArgumentNullException.ThrowIfNull(pool);
        if (curated == null) return pool;
        var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in curated)
        {
            if (string.IsNullOrWhiteSpace(c)) continue;
            wanted.Add(c);
            if (LegacyNameAliases.Resolve(c) is { } current) wanted.Add(current);   // renamed themes
        }
        if (wanted.Count == 0) return pool;
        var picked = new List<string>();
        foreach (var t in pool)
            if (wanted.Contains(t)) picked.Add(t);
        return picked.Count > 0 ? picked : pool;
    }

    /// <summary>The RNG the region order is drawn from: seeded when
    /// <paramref name="seed"/> is non-zero (same order every run), fresh otherwise.</summary>
    public static Random RegionRandom(int seed) => seed != 0 ? new Random(seed) : new Random();

    /// <summary>
    /// The first <paramref name="count"/> regions a run plays from
    /// <paramref name="pool"/>: the engines' shuffle bag (every region once per
    /// cycle, no back-to-back repeat) drawn from <see cref="RegionRandom"/>.
    /// With a non-zero seed this is exactly the order the slideshow plays.
    /// </summary>
    public static IReadOnlyList<string> Order(IReadOnlyList<string> pool, int seed, int count)
    {
        ArgumentNullException.ThrowIfNull(pool);
        var result = new List<string>(Math.Max(0, count));
        if (pool.Count == 0 || count <= 0) return result;
        var rng = RegionRandom(seed);
        var bag = new ShuffleBag<string>(n => rng.Next(n), StringComparer.Ordinal);
        for (int i = 0; i < count; i++) result.Add(bag.Draw(pool));
        return result;
    }
}

/// <summary>#2082 — the Slow / Medium / Fast leg lengths shared by the Video
/// Zoom form and video slideshow presets.</summary>
public static class VideoLegSpeed
{
    /// <summary>Preset names, in display order (Custom last).</summary>
    public static IReadOnlyList<string> Names { get; } = new[] { "Slow", "Medium", "Fast", "Custom" };

    /// <summary>Seconds per leg for Slow / Medium / Fast.</summary>
    public const double Slow = 15.0, Medium = 8.0, Fast = 4.0;

    /// <summary>Custom range, seconds.</summary>
    public const double MinSeconds = 0.5, MaxSeconds = 600.0;

    /// <summary>Seconds per leg for a preset name; Custom uses
    /// <paramref name="customSeconds"/> (clamped); unknown names are Medium.</summary>
    public static double SecondsFor(string? preset, double customSeconds) => preset?.ToLowerInvariant() switch
    {
        "slow" => Slow,
        "fast" => Fast,
        "custom" => Math.Clamp(customSeconds, MinSeconds, MaxSeconds),
        _ => Medium,
    };

    /// <summary>The preset whose length is <paramref name="seconds"/>, or "Custom".</summary>
    public static string PresetFor(double seconds)
        => Math.Abs(seconds - Slow) < 1e-6 ? "Slow"
         : Math.Abs(seconds - Medium) < 1e-6 ? "Medium"
         : Math.Abs(seconds - Fast) < 1e-6 ? "Fast"
         : "Custom";
}
