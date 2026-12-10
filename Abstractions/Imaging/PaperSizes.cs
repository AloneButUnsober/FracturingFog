// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Imaging/PaperSizes.cs
//
// #2085 — the Poster form's one-click sizes: paper (portrait, short side first)
// and screen definitions (landscape, pixels). Paper sizes as listed in Wikipedia,
// "Paper size" (US Letter 8.5 × 11 in, Tabloid 11 × 17 in; ISO 216 A-series
// A4–A1 in mm) — see Docs/Resources-Bibliography.md#paper-sizes. 18 × 24 in and
// 24 × 36 in are common poster sizes. The screen definitions are the Poster
// Print dialog's "Definitions" list from #189.

using System.Collections.Generic;

namespace FracturingFog.Imaging
{
    public enum PaperUnit { Inch, Cm, Px }

    /// <summary>A size preset. Physical sizes are portrait (W ≤ H); screen
    /// definitions are landscape pixel sizes.</summary>
    public sealed record PaperPreset(string Name, double W, double H, PaperUnit Unit)
    {
        public bool IsScreen => Unit == PaperUnit.Px;

        /// <summary>Width × height in inches (physical presets only).</summary>
        public (double W, double H) Inches => Unit switch
        {
            PaperUnit.Cm => (W / PaperSizes.CmPerInch, H / PaperSizes.CmPerInch),
            _ => (W, H),
        };
    }

    public static class PaperSizes
    {
        /// <summary>The inch is defined as exactly 2.54 cm.</summary>
        public const double CmPerInch = 2.54;

        public static readonly IReadOnlyList<PaperPreset> All = new[]
        {
            new PaperPreset("Letter", 8.5, 11, PaperUnit.Inch),
            new PaperPreset("Tabloid", 11, 17, PaperUnit.Inch),
            new PaperPreset("A4", 21.0, 29.7, PaperUnit.Cm),
            new PaperPreset("A3", 29.7, 42.0, PaperUnit.Cm),
            new PaperPreset("A2", 42.0, 59.4, PaperUnit.Cm),
            new PaperPreset("A1", 59.4, 84.1, PaperUnit.Cm),
            new PaperPreset("18 × 24 in", 18, 24, PaperUnit.Inch),
            new PaperPreset("24 × 36 in", 24, 36, PaperUnit.Inch),
            new PaperPreset("SD", 640, 480, PaperUnit.Px),
            new PaperPreset("HD", 1280, 720, PaperUnit.Px),
            new PaperPreset("Full HD", 1920, 1080, PaperUnit.Px),
            new PaperPreset("QHD", 2560, 1440, PaperUnit.Px),
            new PaperPreset("4K UHD", 3840, 2160, PaperUnit.Px),
            new PaperPreset("5K", 5120, 2880, PaperUnit.Px),
            new PaperPreset("8K UHD", 7680, 4320, PaperUnit.Px),
        };
    }
}
