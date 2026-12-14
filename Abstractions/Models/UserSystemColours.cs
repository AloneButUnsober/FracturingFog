// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Models/UserSystemColours.cs (#2257, Physics Lab P5c — epic #2159)
//
// The User System fate palette and the fate shares of the last render. Both live here, UI-free,
// because the engine colours with them and the Physics Lab / Params form show them (UI.Avalonia
// does not reference the Engine).
//
// The default palette is design board 43 (Docs/Design/Physics-Lab): seven colours with no yellow
// (#FFCC00 stays the warning / error colour) and nothing that tells fates apart only by red vs
// green. The board's design-time check put the minimum ΔE76 between entries near 30 under
// protan, deutan and tritan simulation with the severity-1.0 matrices of Machado, Oliveira &
// Fernandes (IEEE TVCG 2009, already credited in Docs/Resources-Bibliography.md); the tests
// recompute it (S2257). Fates past the seventh reuse the palette in order, as the Okabe-Ito gate
// colours of the other physics families do.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;

namespace FracturingFog.Models
{
    /// <summary>#2257 — the User System fate colours (0xAARRGGBB).</summary>
    public static class UserSystemFatePalette
    {
        /// <summary>The default fate colours (design board 43), fate 0 first.</summary>
        public static IReadOnlyList<uint> Default { get; } = new uint[]
        {
            0xFF4881F2, 0xFFF28518, 0xFF8C4D81, 0xFFE0F285, 0xFF85F2BB, 0xFF1313BF, 0xFF818C4D,
        };

        /// <summary>The default colour of launches with no fate yet (#2A2A2A).</summary>
        public const uint NoFate = 0xFF2A2A2A;

        /// <summary>The default colour of fate <paramref name="fate"/> (the palette in order, repeating).</summary>
        public static uint DefaultFor(int fate) => Default[((fate % Default.Count) + Default.Count) % Default.Count];

        /// <summary>One <c>#RRGGBB</c> (or <c>RRGGBB</c>, or <c>#AARRGGBB</c>) colour, opaque; null when empty or invalid.</summary>
        public static uint? ParseColour(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            string t = text.Trim();
            if (t.StartsWith("#", StringComparison.Ordinal)) t = t.Substring(1);
            if (t.Length is not (6 or 8)) return null;
            if (!uint.TryParse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint v)) return null;
            return (t.Length == 6 ? v : v & 0x00FFFFFFu) | 0xFF000000u;
        }

        /// <summary>The per-fate overrides of <c>UserSysFateColors</c>: entry k is fate k's colour, or null
        /// (empty / invalid: the default).</summary>
        public static uint?[] ParseList(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return Array.Empty<uint?>();
            return text.Split(',').Select(ParseColour).ToArray();
        }

        /// <summary>The colour of fate <paramref name="fate"/> given the parsed overrides.</summary>
        public static uint ColourFor(int fate, uint?[] overrides)
            => fate >= 0 && fate < overrides.Length && overrides[fate] is { } c ? c : DefaultFor(fate);

        /// <summary>The no-fate colour given <c>UserSysNoFateColor</c>.</summary>
        public static uint NoFateFor(string? text) => ParseColour(text) ?? NoFate;

        /// <summary><c>#RRGGBB</c> of a colour.</summary>
        public static string Hex(uint argb) => "#" + (argb & 0x00FFFFFFu).ToString("X6", CultureInfo.InvariantCulture);

        /// <summary><c>UserSysFateColors</c> with fate <paramref name="fate"/> set to <paramref name="hex"/> (null or
        /// empty: back to the default). Trailing empty entries are dropped, so an all-default list is "".</summary>
        public static string WithColour(string? text, int fate, string? hex)
        {
            if (fate < 0) return text ?? "";
            var entries = string.IsNullOrWhiteSpace(text) ? new List<string>() : text.Split(',').Select(e => e.Trim()).ToList();
            while (entries.Count <= fate) entries.Add("");
            entries[fate] = ParseColour(hex) is { } c ? Hex(c) : "";
            while (entries.Count > 0 && ParseColour(entries[^1]) == null) entries.RemoveAt(entries.Count - 1);
            return string.Join(",", entries);
        }
    }

    /// <summary>#2257 — the fate shares of the last User System frame, for the Outcomes legend.</summary>
    /// <param name="Counts">Pixels per fate (index = fate).</param>
    /// <param name="NoFate">Launch pixels with no fate yet.</param>
    /// <param name="NotLaunch">Pixels that are not a launch (forbidden or an init that is not a number).</param>
    public sealed record UserSystemFateShares(IReadOnlyList<long> Counts, long NoFate, long NotLaunch)
    {
        /// <summary>Launch pixels (every fate plus no fate).</summary>
        public long Launches => Counts.Sum() + NoFate;

        /// <summary>Fate <paramref name="fate"/>'s share of the launches (-1: no fate), or NaN with no launches.</summary>
        public double ShareOf(int fate)
        {
            long n = Launches;
            if (n <= 0) return double.NaN;
            long c = fate < 0 ? NoFate : fate < Counts.Count ? Counts[fate] : 0;
            return (double)c / n;
        }

        private static UserSystemFateShares? s_last;

        /// <summary>The last frame's shares (null before the first User System frame).</summary>
        public static UserSystemFateShares? Last => Volatile.Read(ref s_last);

        /// <summary>Raised on the render thread after a frame published its shares.</summary>
        public static event Action<UserSystemFateShares>? Published;

        /// <summary>Count a frame's gate buffer (fate ≥ 0, -1 no fate, anything lower not a launch) and publish it.</summary>
        public static UserSystemFateShares Publish(ReadOnlySpan<sbyte> gates, int fateCount)
        {
            var all = new long[sbyte.MaxValue + 1];
            long none = 0, notLaunch = 0;
            foreach (sbyte g in gates)
            {
                if (g >= 0) all[g]++;
                else if (g == -1) none++;
                else notLaunch++;
            }
            // Every declared fate, plus any higher fate a classify rule produced.
            int n = Math.Clamp(fateCount, 0, all.Length);
            for (int k = all.Length - 1; k >= n; k--) if (all[k] != 0) { n = k + 1; break; }
            var counts = new long[n];
            Array.Copy(all, counts, n);
            var shares = new UserSystemFateShares(counts, none, notLaunch);
            Volatile.Write(ref s_last, shares);
            Published?.Invoke(shares);
            return shares;
        }
    }
}
