// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// CategoryLegend.cs (#2267, epic #2159)
//
// Counts the categories of a finished frame for the legend, straight from the calculator's own buffers:
// a theme with categories (prime bands: the escape counts; Cycle Period: the interior periods) comes
// first, else the family's fate buffer. Each row carries the colour the frame drew the category with,
// before shading, so the swatch follows the theme and the overrides alike.

using System;
using System.Collections.Generic;
using System.Linq;

using FracturingFog.Calculators;
using FracturingFog.Interefaces;

namespace FracturingFog.Models;

public static class CategoryLegend
{
    /// <summary>Most rows a legend lists; the least common categories past it share one "others" row.</summary>
    public const int MaxRows = 12;

    /// <summary>The legend of the frame <paramref name="calc"/> (a calculator) last drew, or null when it
    /// has no categories. <paramref name="themes"/> false skips the theme legends, whose buffers may have
    /// to come back from the GPU: only the thread that renders may read those.</summary>
    public static CategoryFrame? Of(object? calc, FractalType type, FractalParameters p, bool themes = true)
    {
        ArgumentNullException.ThrowIfNull(p);
        IColorMap? drawn = calc switch { MandelbrotCalculator m => m.ColorMap, IFractalCalculator f => f.ColorMap, _ => null };
        if (themes && drawn is ICategoryTheme theme && ThemeFrame(calc!, type, theme) is { } t) return t;
        var cat = CategoryColours.From(type, p);
        switch (calc)
        {
            case NewtonCalculator c: return Roots(c.BasinBuffer, c.ColorMap, Math.Clamp(p.NewtonExponent, 2, 8));
            case HalleyCalculator c: return Roots(c.BasinBuffer, c.ColorMap, Math.Clamp(p.NewtonExponent, 2, 8));
            case SecantCalculator c: return Roots(c.BasinBuffer, c.ColorMap, Math.Clamp(p.NewtonExponent, 2, 8));
            case ChaoticBilliardCalculator c: return Fates(c.GateBuffer, c.ColorMap, BilliardScene.Build(p).GateCount, "trapped");
            case BlackHoleShadowCalculator c: return Fates(c.FateBuffer, c.ColorMap, BlackHoleShadowCalculator.Scene.Build(p, 1.0, 1.0).EscapedGate + 1, "undecided");
            case HenonHeilesCalculator c: return Fates(c.ExitBuffer, c.ColorMap, 3, "still inside");
            case ThreeBodyCalculator c: return Fates(c.GateBuffer, c.ColorMap, ThreeBodyCalculator.GateCount(p.ThreeBodyView), "no fate in time");
            case SpinningBinaryCalculator c: return Fates(c.GateBuffer, c.ColorMap, 3, "unfinished");
            case MixmasterCalculator c: return Fates(c.GateBuffer, c.ColorMap, 3, "no exit in time");
            case MagnetisedBlackHoleCalculator c: return Fates(c.GateBuffer, c.ColorMap, 3, "still bound");
            case BlackHoleRingCalculator c: return p.BhRingView == BlackHoleRingView.Fates ? Fates(c.GateBuffer, c.ColorMap, 3, "still bound") : null;
            case UserPotentialCalculator c: return Fates(c.GateBuffer, c.ColorMap, 1, "still inside");
            case UserHamiltonianCalculator c: return Fates(c.GateBuffer, c.ColorMap, 1, "still inside");
            case MirrorSpheresCalculator c:
                return p.MirrorSpheresMode == MirrorSpheresMode.Basins ? Fates(c.GateBuffer, c.ColorMap, 4, "trapped") : null;
            case BilliardRaysCalculator c:
            {
                var rays = c.LastGateRays;
                if (rays.Length == 0) return null;
                return Frame("rays", rays.Skip(1).ToArray(), rays[0], "trapped", k => FateColour(c.ColorMap, k, rays.Length - 1), c.ColorMap);
            }
            default: return null;
        }

        CategoryFrame? Roots(int[] basins, IColorMap map, int d)
        {
            var counts = new long[Math.Max(d, 1)];
            long none = 0;
            foreach (int b in basins)
                if (b >= 0 && b < counts.Length) counts[b]++;
                else none++;
            // Nova without a Newton theme draws its sectors through the palette; the swatch then is the
            // built-in hue, a label only.
            return Frame("pixels", counts, none, "no root", k => NewtonBasinColoring.BaseColor(map as INewtonColorMap, k, d, map.MaxIterations, cat), map);
        }

        CategoryFrame? Fates(sbyte[] gates, IColorMap map, int declared, string none)
        {
            var all = new long[sbyte.MaxValue + 1];
            long no = 0;
            foreach (sbyte g in gates)
                if (g >= 0) all[g]++;
                else if (g == -1) no++;   // lower: not a launch, not counted
            int n = declared;
            for (int k = all.Length - 1; k >= n; k--) if (all[k] != 0) { n = k + 1; break; }
            return Frame("pixels", all.AsSpan(0, n).ToArray(), no, none, k => FateColour(map, k, n), map);
        }

        uint FateColour(IColorMap map, int k, int n)
        {
            if (cat.Has(k)) return unchecked((uint)cat.Base(k, 0)) | 0xFF000000u;
            if (map is IOutcomeColorMap o) return OutcomePainter.Outcome(o, OutcomePainter.Sample(k, n, 0, 0, 0, ReadOnlySpan<double>.Empty));
            if (type == FractalType.ThreeBodyBasins && p.ThreeBodyView == ThreeBodyView.LagrangeBasins && map is INewtonColorMap l)
                return unchecked((uint)l.MapNewton(k, n, 0, Math.Max(1, map.MaxIterations), 0, 0)) | 0xFF000000u;
            if (map is IBilliardColorMap b) return unchecked((uint)b.MapBilliard(k, n, 0, 1, 0f)) | 0xFF000000u;
            return unchecked((uint)BilliardColorHelper.GateColor(k)) | 0xFF000000u;
        }

        CategoryFrame Frame(string unit, long[] counts, long none, string noneName, Func<int, uint> colour, IColorMap map)
        {
            var rows = counts.Select((c, k) => new CategoryRow(k, type == FractalType.BlackHoleShadow && k == counts.Length - 1 ? "escaped" : CategoryColourFamilies.NameOf(type, p, k), colour(k), cat.Has(k), c)).ToList();
            return new CategoryFrame(type, nameof(FractalParameters.CategoryColors), unit, Listed(rows, none, noneName, map.InSetColor | 0xFF000000u));
        }
    }

    // Prime bands: over the escaped pixels. Cycle Period: over the interior.
    private static CategoryFrame? ThemeFrame(object calc, FractalType type, ICategoryTheme theme)
    {
        bool period = theme.CategoryKey == nameof(FractalParameters.PeriodColors);
        var counts = new Dictionary<int, long>();
        long none = 0;
        int[] iters;
        int max;
        switch (calc)
        {
            case MandelbrotCalculator m: iters = m.IterationBuffer; max = m.MaxIterations; break;
            case EscapeTimeCalculator e when !period: iters = e.IterationBuffer; max = e.MaxIterations; break;
            default: return null;
        }
        var periods = period ? ((MandelbrotCalculator)calc).InteriorPeriodBuffer : null;
        for (int i = 0; i < iters.Length; i++)
        {
            bool inside = iters[i] >= max;
            if (inside != period) continue;
            int k = theme.CategoryOf(periods != null ? periods[i] : iters[i]);
            if (k < 0) none++;
            else counts[k] = counts.GetValueOrDefault(k) + 1;
        }
        if (!period) for (int k = 0; k < 3; k++) if (theme.CategoryName(k) != "(unused)") counts.TryAdd(k, 0);
        var rows = counts.OrderBy(e => e.Key)
            .Select(e => new CategoryRow(e.Key, theme.CategoryName(e.Key), theme.CategoryColour(e.Key) | 0xFF000000u, theme.IsCustom(e.Key), e.Value)).ToList();
        return new CategoryFrame(type, theme.CategoryKey, "pixels",
            Listed(rows, none, period ? "no period found" : "other counts", theme.InSetColor | 0xFF000000u));
    }

    private static List<CategoryRow> Listed(List<CategoryRow> rows, long none, string noneName, uint noneColour)
    {
        if (rows.Count > MaxRows)
        {
            // Keep the most common (and every recoloured one), in category order.
            var keep = rows.OrderByDescending(r => r.Custom).ThenByDescending(r => r.Count).ThenBy(r => r.Index).Take(MaxRows).ToHashSet();
            long rest = rows.Where(r => !keep.Contains(r)).Sum(r => r.Count);
            int left = rows.Count - MaxRows;
            rows = rows.Where(keep.Contains).ToList();
            rows.Add(new CategoryRow(-2, $"{left} others", 0xFF808080u, false, rest));
        }
        rows.Add(new CategoryRow(-1, noneName, noneColour, false, none));
        return rows;
    }
}
