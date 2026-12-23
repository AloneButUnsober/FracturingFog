// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Models/CategoryColours.cs (#2267, epic #2159)
//
// The per-category colour override and the legend of the categorical families other than the user
// systems (those have UserSysFateColors, #2257, whose palette and list syntax this reuses). UI-free:
// the engine colours with it, the Params form shows it.
//
//   • CategoryColors is one list per region, of the region's own family: roots, gates, holes, exits,
//     fates or openings. In the live parameters it is tagged with the family it was set for
//     (CategoryColorsFamily), so root colours never reach the gates of the next fractal type.
//   • PrimeBandColors and PeriodColors override two themes (prime bands, Cycle Period) wherever those
//     themes are used.
//   • An overridden category keeps the family's shading; CategoryShade 0 draws every category flat.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace FracturingFog.Models
{
    /// <summary>#2267 — the families whose categories <c>CategoryColors</c> recolours.</summary>
    public static class CategoryColourFamilies
    {
        /// <summary>The family key of a type, "" when it has no categories of its own. Types that share
        /// categories (Newton, Halley and Secant roots; the two billiards' gates) share the key.</summary>
        public static string Of(FractalType t) => t switch
        {
            FractalType.Newton or FractalType.Halley or FractalType.Secant => "roots",
            FractalType.Nova => "sectors",
            FractalType.ChaoticBilliard or FractalType.BilliardRays => "gates",
            FractalType.BlackHoleShadow => "holes",
            FractalType.HenonHeilesBasins => "exits",
            FractalType.ThreeBodyBasins => "three-body",
            FractalType.SpinningBinaryBasins => "binary",
            FractalType.MixmasterBasins => "mixmaster",
            FractalType.MagnetisedBlackHole => "magnetised",
            FractalType.BlackHoleRingOrbits => "ring",
            FractalType.UserPotentialBasins => "potential",
            FractalType.UserHamiltonianBasins => "hamiltonian",
            FractalType.MirrorSpheres => "openings",
            _ => "",
        };

        /// <summary>The type honours <c>CategoryColors</c> and <c>CategoryShade</c>.</summary>
        public static bool Has(FractalType t) => Of(t).Length > 0;

        /// <summary>What category <paramref name="k"/> of <paramref name="t"/> is called.</summary>
        public static string NameOf(FractalType t, FractalParameters p, int k)
        {
            string[] names = t switch
            {
                FractalType.HenonHeilesBasins => new[] { "exit up", "exit lower left", "exit lower right" },
                FractalType.ThreeBodyBasins => p.ThreeBodyView == ThreeBodyView.LagrangeBasins
                    ? new[] { "L1", "L2", "L3", "L4", "L5" }
                    : new[] { "hits mass 1", "hits mass 2", "escapes" },
                FractalType.SpinningBinaryBasins => p.SpinBinOutcome == SpinningBinaryOutcomeMode.MergerSide
                    ? new[] { "merged above", "merged below", "separated" }
                    : new[] { "merged", "separated", "still orbiting" },
                FractalType.MixmasterBasins => new[] { "a collapsing", "b collapsing", "c collapsing" },
                FractalType.MagnetisedBlackHole => new[] { "captured", "escapes upstream", "escapes downstream" },
                FractalType.BlackHoleRingOrbits => new[] { "falls into the hole", "hits the ring", "escapes" },
                _ => Array.Empty<string>(),
            };
            if (k >= 0 && k < names.Length) return names[k];
            return t switch
            {
                FractalType.Newton or FractalType.Halley or FractalType.Secant => $"root {k}",
                FractalType.Nova => $"sector {k}",
                FractalType.ChaoticBilliard or FractalType.BilliardRays => $"gate {k}",
                FractalType.BlackHoleShadow => $"hole {k + 1}",
                FractalType.MirrorSpheres => $"opening {k}",
                FractalType.UserPotentialBasins or FractalType.UserHamiltonianBasins => $"exit {k}",
                _ => $"category {k}",
            };
        }
    }

    /// <summary>#2267 — one frame's category colours. The default value changes nothing.</summary>
    public readonly struct CategoryColours
    {
        private readonly uint?[]? _over;
        private readonly float _flat;   // 1 - CategoryShade, so that default(CategoryColours) shades fully

        public CategoryColours(string? colours, double shade)
        {
            _over = UserSystemFatePalette.ParseList(colours);
            _flat = double.IsFinite(shade) ? 1f - (float)Math.Clamp(shade, 0.0, 1.0) : 0f;
        }

        /// <summary>The colours <paramref name="p"/> gives the categories of <paramref name="t"/>.</summary>
        public static CategoryColours From(FractalType t, FractalParameters p)
        {
            ArgumentNullException.ThrowIfNull(p);
            return new(p.CategoryColorsFor(t), p.CategoryShade);
        }

        /// <summary>Category <paramref name="k"/> has a colour of its own.</summary>
        public bool Has(int k) => _over is { } o && k >= 0 && k < o.Length && o[k] != null;

        /// <summary>Category <paramref name="k"/>'s colour, <paramref name="fallback"/> when it has none of its own.</summary>
        public int Base(int k, int fallback) => Has(k) ? unchecked((int)_over![k]!.Value) : fallback;

        /// <summary>A family's 0..1 brightness, pulled towards 1 (flat) as <c>CategoryShade</c> goes to 0.</summary>
        public float Shade(float s) => _flat <= 0f ? s : _flat >= 1f ? 1f : 1f - (1f - _flat) * (1f - s);
    }

    /// <summary>#2267 — the overrides of the two themes that have categories of their own: prime bands
    /// (<c>PrimeBandColors</c>: class A, class B, special) and Cycle Period (<c>PeriodColors</c>: period 1, 2, …).</summary>
    public readonly record struct ThemeCategoryColours(string Prime, string Period, double Shade)
    {
        public static ThemeCategoryColours From(FractalParameters? p)
            => p == null ? new("", "", 1.0) : new(p.PrimeBandColors ?? "", p.PeriodColors ?? "", p.CategoryShade);
    }

    /// <summary>#2267 — one row of a frame's legend. <paramref name="Index"/> is the category (−1: none,
    /// −2: the categories left out of a long list).</summary>
    public sealed record CategoryRow(int Index, string Name, uint Colour, bool Custom, long Count);

    /// <summary>#2267 — the categories of the last finished frame, for the legend: which key recolours them,
    /// the rows (they add up to <see cref="Total"/>) and what is counted.</summary>
    /// <param name="Type">The fractal type the frame drew.</param>
    /// <param name="Key">The parameter that recolours these categories.</param>
    /// <param name="Unit">What the counts are: "pixels" or "rays".</param>
    /// <param name="Rows">The rows, in list order; the "none" row last.</param>
    public sealed record CategoryFrame(FractalType Type, string Key, string Unit, IReadOnlyList<CategoryRow> Rows)
    {
        /// <summary>Everything counted.</summary>
        public long Total => Rows.Sum(r => r.Count);

        /// <summary>A row's share of <see cref="Total"/>, NaN when nothing was counted.</summary>
        public double ShareOf(CategoryRow r) => Total is > 0 and var n ? (double)r.Count / n : double.NaN;

        private static CategoryFrame? s_last;
        private static event Action<CategoryFrame?>? s_published;

        /// <summary>Raised after a frame finished while someone listens; null when the frame has no categories.</summary>
        public static event Action<CategoryFrame?>? Published { add => s_published += value; remove => s_published -= value; }

        /// <summary>Someone shows a legend: the host counts a frame only then.</summary>
        public static bool Wanted => s_published != null;

        /// <summary>Set by the host: count and publish the frame on screen now (a legend just opened).</summary>
        public static Action? Refresh { get; set; }

        public static CategoryFrame? Last => Volatile.Read(ref s_last);

        public static void Publish(CategoryFrame? frame)
        {
            Volatile.Write(ref s_last, frame);
            s_published?.Invoke(frame);
        }
    }
}
