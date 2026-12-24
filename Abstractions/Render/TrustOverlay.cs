// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Render/TrustOverlay.cs
//
// #2265 (foundation F-C) — the trust overlay: marks the pixels a frame cannot vouch for, on the picture. The
// settings and the result live here; Engine/Models/TrustMask.cs finds the pixels and draws the marks. FF's own
// bookkeeping; no outside source.

using System;
using System.Collections.Generic;
using System.Globalization;

namespace FracturingFog.Render
{
    /// <summary>#2265 — how a doubtful pixel is drawn.</summary>
    public enum TrustOverlayStyle
    {
        Off,
        /// <summary>Grey, at the brightness it had.</summary>
        Desaturate,
        /// <summary>Diagonal lines in the marker colour.</summary>
        Hatch,
        /// <summary>The marker colour, flat.</summary>
        Marker,
    }

    /// <summary>#2265 — which doubts are marked.</summary>
    [Flags]
    public enum TrustDoubt
    {
        None = 0,
        /// <summary>A launch followed to its time limit without an outcome.</summary>
        Undecided = 1,
        /// <summary>A launch that stopped early: step budget, collapsed step, or a state that is not a number.</summary>
        Stopped = 2,
        /// <summary>The conserved quantity moved by more than the limit.</summary>
        Drift = 4,
        /// <summary>An escape-time pixel that used every iteration.</summary>
        AtCap = 8,
        /// <summary>The whole frame: past the centre's detail limit, or a live frame in cheaper arithmetic.</summary>
        Frame = 16,
        All = Undecided | Stopped | Drift | AtCap | Frame,
    }

    /// <summary>#2265 — the overlay's settings.</summary>
    /// <param name="DriftLimit">Relative drift above which a pixel is marked; 0 = automatic (<see cref="TrustLimits.Drift"/>).</param>
    /// <param name="Rgb">Marker colour, 0xRRGGBB.</param>
    /// <param name="InExports">Draw it on saved pictures too (never without being asked).</param>
    public sealed record TrustOverlaySettings(TrustOverlayStyle Style = TrustOverlayStyle.Off, TrustDoubt Doubts = TrustDoubt.All,
        double DriftLimit = 0, uint Rgb = TrustOverlaySettings.DefaultRgb, bool InExports = false)
    {
        public const uint DefaultRgb = 0xFFCC00;

        public bool On => Style != TrustOverlayStyle.Off && Doubts != TrustDoubt.None;

        /// <summary>The doubts by their flag names, in <c>--trust-doubts</c> order.</summary>
        public static readonly (string Name, TrustDoubt Doubt)[] DoubtNames =
        {
            ("undecided", TrustDoubt.Undecided), ("stopped", TrustDoubt.Stopped), ("drift", TrustDoubt.Drift),
            ("cap", TrustDoubt.AtCap), ("frame", TrustDoubt.Frame),
        };

        /// <summary>"all", or a comma list of names.</summary>
        public static bool TryParseDoubts(string text, out TrustDoubt doubts)
        {
            doubts = TrustDoubt.None;
            foreach (string part in (text ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                if (part.Equals("all", StringComparison.OrdinalIgnoreCase)) { doubts = TrustDoubt.All; continue; }
                int k = Array.FindIndex(DoubtNames, d => d.Name.Equals(part, StringComparison.OrdinalIgnoreCase));
                if (k < 0) return false;
                doubts |= DoubtNames[k].Doubt;
            }
            return doubts != TrustDoubt.None;
        }

        public static string FormatDoubts(TrustDoubt doubts)
        {
            if ((doubts & TrustDoubt.All) == TrustDoubt.All) return "all";
            var names = new List<string>();
            foreach (var (name, d) in DoubtNames) if ((doubts & d) != 0) names.Add(name);
            return string.Join(",", names);
        }

        /// <summary>"RRGGBB" with or without a leading #.</summary>
        public static bool TryParseColour(string? text, out uint rgb)
        {
            string s = (text ?? "").Trim().TrimStart('#');
            rgb = 0;
            return s.Length == 6 && uint.TryParse(s, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out rgb);
        }

        public static string FormatColour(uint rgb) => (rgb & 0xFFFFFF).ToString("X6", CultureInfo.InvariantCulture);
    }

    /// <summary>#2265 — where a frame's numbers start to be in doubt. The status bar's badges and the overlay use the same limits.</summary>
    public static class TrustLimits
    {
        /// <summary>A drift is suspect past this many times the tolerance (#2258: a per-step tolerance adds up).</summary>
        public const double DriftFactor = 1000;

        /// <summary>fp32 cannot meet a tolerance below its rounding, 2^-23.</summary>
        public const double SingleRounding = 1.1920929e-7;

        /// <summary>#2235 — the drift that is suspect with a fixed step, which has no tolerance to hold it against: 1 in 100.
        /// The normal energy error of such a method swings with the orbit and is of the order of the step squared.</summary>
        public const double FixedStepDrift = 0.01;

        /// <summary>The relative drift that is suspect at an integrator tolerance (NaN: a fixed-step method).</summary>
        public static double Drift(double tolerance, bool fp32)
            => double.IsNaN(tolerance) ? FixedStepDrift : DriftFactor * Math.Max(tolerance, fp32 ? SingleRounding : 1e-15);

        /// <summary>The frame was calculated in fp32.</summary>
        public static bool IsFp32(GpuRoute route) => route.Mode?.StartsWith("fp32", StringComparison.Ordinal) == true;

        /// <summary>The zoom is past the centre's detail limit. The detail goes just before the estimate.</summary>
        public static bool DetailSpent(double zoomLog10, double maxUsefulZoomLog10)
            => maxUsefulZoomLog10 < double.PositiveInfinity && zoomLog10 > maxUsefulZoomLog10 - 1;

        /// <summary>A frame in plain double precision whose pixels are closer together than two steps of double at its
        /// centre: they are drawn up to a quarter of a pixel or more off, then share their points.</summary>
        public static bool DoubleSpent(double centreX, double centreY, double zoom, int width, int height)
        {
            double at = Math.Max(Math.Abs(centreX), Math.Abs(centreY));
            return at > 0 && zoom > 0 && width > 0 && height > 0
                && FracturingFog.ViewState.ViewCamera.PixelPitch(width, height, zoom) < 2 * (Math.BitIncrement(at) - at);
        }

        /// <summary>Why a <see cref="DoubleSpent"/> frame is in doubt.</summary>
        public const string DoubleSpentReason = "past the reach of double precision, whose steps are as large as the pixels here";
    }

    /// <summary>#2265 — what the overlay marked on one frame. A pixel can have several doubts, so the parts can add
    /// up to more than <paramref name="Marked"/>.</summary>
    /// <param name="Pixels">Pixels that have something to doubt (launches; every pixel of an escape-time frame).</param>
    /// <param name="DriftLimit">The limit used, or NaN when no drift was measured.</param>
    /// <param name="WholeFrame">Why the whole frame is marked, or null.</param>
    /// <param name="NotDrawn">Why nothing was marked at all, or null.</param>
    public sealed record TrustOverlayReport(long Pixels, long Marked, long Undecided, long Stopped, long Drift, long AtCap,
        double DriftLimit = double.NaN, string? DriftOf = null, string? WholeFrame = null, string? NotDrawn = null)
    {
        public static TrustOverlayReport None(string why) => new(0, 0, 0, 0, 0, 0, NotDrawn: why);

        /// <summary>One line for the panel and the console.</summary>
        public string Summary()
        {
            if (NotDrawn != null) return "Nothing marked: " + NotDrawn + ".";
            var inv = CultureInfo.InvariantCulture;
            var parts = new List<string>();
            void Add(long n, string what) { if (n > 0) parts.Add(n.ToString("N0", inv) + " " + what); }
            Add(Undecided, "undecided");
            Add(Stopped, "stopped early");
            Add(Drift, $"with {DriftOf ?? "invariant"} drift over {DriftLimit.ToString("0.##e+0", inv)}");
            Add(AtCap, "at the iteration cap");
            string share = Pixels > 0 ? (100.0 * Marked / Pixels).ToString("0.##", inv) + " %" : "0 %";
            string line = $"{Marked.ToString("N0", inv)} of {Pixels.ToString("N0", inv)} pixels marked ({share})"
                        + (parts.Count > 0 ? ": " + string.Join(", ", parts) : "") + ".";
            return WholeFrame == null ? line : $"The whole frame is marked: {WholeFrame}. " + line;
        }
    }
}
