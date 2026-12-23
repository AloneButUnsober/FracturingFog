// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Models/BasinFields.cs (#2285, epic #2159)
//
// How fractal the basin boundaries of the frame are: the colouring fields (local basin entropy, local
// uncertainty exponent) and the figures for the whole view. UI-free: the engine measures
// (Engine/Models/BasinMeasures.cs, which names the sources), the Params form and --basin-stats show.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;

namespace FracturingFog.Models
{
    /// <summary>#2285 — a measure of the outcomes round each pixel, drawn instead of the outcome's colour.</summary>
    public enum BasinField
    {
        /// <summary>The family's own colours.</summary>
        None = 0,
        /// <summary>Basin entropy of the pixel's window: 0 where one outcome fills it.</summary>
        Entropy = 1,
        /// <summary>How far the uncertainty exponent of the pixel's window is below 1 (a smooth boundary).</summary>
        Uncertainty = 2,
    }

    /// <summary>#2285 — which types have an outcome per pixel to measure.</summary>
    public static class BasinFieldFamilies
    {
        public const int DefaultWindow = 9, MinWindow = 3, MaxWindow = 51;

        /// <summary>#2264 — the thickest boundary line, in pixels each side.</summary>
        public const int MaxEdgeWidth = 8;

        /// <summary>The type can draw <see cref="BasinField"/> and be measured. Billiard Rays is left out (a
        /// pixel there is a density of rays); a User Equation has outcomes with a Newton potential only.</summary>
        public static bool Has(FractalType t) => t is FractalType.UserSystemBasins or FractalType.UserEquation
            || (t != FractalType.BilliardRays && CategoryColourFamilies.Has(t));

        /// <summary><see cref="Has(FractalType)"/>, for the view <paramref name="p"/> sets.</summary>
        public static bool Has(FractalType t, FractalParameters p) => Has(t) && t switch
        {
            FractalType.UserEquation => !string.IsNullOrWhiteSpace(p.UserEquationPotential),
            FractalType.BlackHoleRingOrbits => p.BhRingView == BlackHoleRingView.Fates,
            FractalType.MirrorSpheres => p.MirrorSpheresMode == MirrorSpheresMode.Basins,
            _ => true,
        };

        /// <summary>A window's side as drawn: odd, within range.</summary>
        public static int Window(int w) => Math.Clamp(w, MinWindow, MaxWindow) | 1;
    }

    /// <summary>#2285 — one separation of the uncertainty measurement: the share of pixel pairs
    /// <paramref name="Pixels"/> apart whose outcomes differ.</summary>
    public readonly record struct UncertaintyLevel(int Pixels, double Fraction);

    /// <summary>#2285 — the basin measures of one finished frame. NaN = could not be measured.</summary>
    /// <param name="Width">The measured picture, in pixels.</param>
    /// <param name="Height">The measured picture, in pixels.</param>
    /// <param name="Categories">Outcomes present, undecided not counted.</param>
    /// <param name="UndecidedShare">Share of the launches without an outcome.</param>
    /// <param name="Box">Side of the entropy boxes, in pixels.</param>
    /// <param name="Boxes">Boxes measured (whole, every pixel a launch).</param>
    /// <param name="BoundaryBoxes">Boxes with more than one outcome.</param>
    /// <param name="Entropy">S_b in nats, over all boxes; undecided counts as an outcome.</param>
    /// <param name="BoundaryEntropy">S_bb in nats, over the boundary boxes.</param>
    /// <param name="DecidedBoundaryEntropy">S_bb without the undecided pixels; the ln 2 test uses it.</param>
    /// <param name="BoundaryFraction">Share of the launches next to another outcome.</param>
    /// <param name="Levels">The uncertain fraction at each separation.</param>
    /// <param name="Alpha">The uncertainty exponent: slope of ln f against ln separation.</param>
    /// <param name="AlphaError">Standard error of that slope.</param>
    /// <param name="BoxDimension">Box-counting dimension of the boundary pixels.</param>
    public sealed record BasinStats(int Width, int Height, int Categories, double UndecidedShare,
        int Box, long Boxes, long BoundaryBoxes, double Entropy, double BoundaryEntropy, double DecidedBoundaryEntropy,
        double BoundaryFraction, IReadOnlyList<UncertaintyLevel> Levels, double Alpha, double AlphaError, double BoxDimension)
    {
        /// <summary>D = 2 − α, the boundary dimension the uncertainty exponent gives in the plane.</summary>
        public double Dimension => 2.0 - Alpha;

        /// <summary>S_bb &gt; ln 2: enough to call the boundary fractal. False says nothing.</summary>
        public bool PassesLn2 => DecidedBoundaryEntropy > Math.Log(2.0);

        /// <summary>The figures in a few lines, for the form and the batch log.</summary>
        public IReadOnlyList<string> Lines()
        {
            static string N(double v, string f = "0.000") => double.IsFinite(v) ? v.ToString(f, CultureInfo.InvariantCulture) : "n/a";
            string range = Levels.Count > 0 ? $"{Levels[0].Pixels}-{Levels[^1].Pixels} px" : "no range";
            return new[]
            {
                $"S_b {N(Entropy)}  S_bb {N(BoundaryEntropy)}  ({Box}x{Box} px boxes, {BoundaryBoxes.ToString("N0", CultureInfo.InvariantCulture)} of {Boxes.ToString("N0", CultureInfo.InvariantCulture)} on a boundary)",
                PassesLn2 ? "S_bb > ln 2: a fractal boundary" : "S_bb <= ln 2: the entropy test does not decide",
                $"alpha {N(Alpha)} +/- {N(AlphaError)}  D = 2 - alpha = {N(Dimension)}  ({range})",
                $"box-count D {N(BoxDimension)}  boundary {N(BoundaryFraction * 100, "0.00")} %  undecided {N(UndecidedShare * 100, "0.00")} %",
                $"{Categories} outcomes, measured at {Width}x{Height}",
            };
        }

        private static BasinStats? s_last;
        private static event Action<FractalType, BasinStats?>? s_published;

        /// <summary>Raised after a frame finished while someone listens; null when the frame has no outcomes.</summary>
        public static event Action<FractalType, BasinStats?>? Published { add => s_published += value; remove => s_published -= value; }

        /// <summary>Someone shows the figures: the host measures a frame only then.</summary>
        public static bool Wanted => s_published != null;

        /// <summary>Set by the host: measure and publish the frame on screen now.</summary>
        public static Action? Refresh { get; set; }

        public static BasinStats? Last => Volatile.Read(ref s_last);

        public static void Publish(FractalType type, BasinStats? stats)
        {
            Volatile.Write(ref s_last, stats);
            s_published?.Invoke(type, stats);
        }
    }
}
