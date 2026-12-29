// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System.Collections.Generic;

namespace FracturingFog.UI.Avalonia.ViewModels;

// Wave 2.8 — Equation cookbook + gallery, shown in the Examples picker (#2494) (D-6.23). Curated CalcGen DSL
// equations the user can drop into the editor as a starting point. Each entry
// pairs a short DSL source with a default centre + zoom that frames the
// interesting structure for that equation (chosen by inspection — the
// classical Mandelbrot's (-0.5, 0, 1.5) doesn't suit Newton or Burning Ship).
//
// Equations are in the equation language (lowercase, no `return`, no
// `Complex.` prefix) and drop straight into the User Equation editor (#1089).
// Entries without a bailout condition turn the CalcGen toggle on.
//
// Adding entries: keep the source short and parser-clean. The preview panel
// gates SA / perturbation / DE off as soon as ops like conj/sin/cos/fold/div
// appear; that's surfaced in the description so the user understands the
// performance trade-off before they Compile & Load.
public readonly record struct CookbookEntry(
    string Name,
    string Description,
    string DslSource,
    double CenterX,
    double CenterY,
    double Zoom,
    // #859 — optional non-modulus / convergence bailout metadata, applied to the
    // editor's 'Bail if' settings; Compile & Load honours it too (#860).
    string? BailoutCondition = null,
    bool BailoutReplacesModulus = false,
    double EscapeRadius = 0.0)
{
    /// <summary>#2494 — the heading of the Examples picker it is under.</summary>
    public string Group { get; init; } = "Polynomials";

    /// <summary>#2494 — z₀, for a map that never leaves 0. Only the interpreter has it, so CalcGen stays off.</summary>
    public string? Seed { get; init; }
}

public static class EquationCookbook
{
    public static readonly IReadOnlyList<CookbookEntry> Entries = new[]
    {
        new CookbookEntry(
            "Classical Mandelbrot",
            "z² + c. The original. Full SA + perturbation + DE.",
            "z*z + c",
            -0.5, 0.0, 1.5),

        new CookbookEntry(
            "Cubic Mandelbrot",
            "z³ + c. Three-fold symmetric bulb. Full SA + perturbation + DE.",
            "z*z*z + c",
            0.0, 0.0, 1.2),

        new CookbookEntry(
            "Quartic Mandelbrot",
            "z⁴ + c. Four-fold symmetric. SA degree 4.",
            "z^4 + c",
            0.0, 0.0, 1.1),

        new CookbookEntry(
            "Quintic Mandelbrot",
            "z⁵ + c. Five-fold symmetric bulb cluster.",
            "z^5 + c",
            0.0, 0.0, 1.05),

        new CookbookEntry(
            "Tricorn (Mandelbar)",
            "conj(z)² + c. Anti-holomorphic — SA disabled, DE only.",
            "conj(z)*conj(z) + c",
            -0.2, 0.0, 0.6) { Group = "Folds and conjugates" },

        new CookbookEntry(
            "Burning Ship",
            "(|Re(z)| + i·|Im(z)|)² + c. Folded — SA disabled.",
            "fold(z)*fold(z) + c",
            -0.45, -0.5, 0.7) { Group = "Folds and conjugates" },

        new CookbookEntry(
            "Phoenix",
            "z² + c + 0.5667·prev. Two-step recurrence — SA disabled, perturbation uses tier-2 path.",
            "z*z + c + 0.5667 * prev",
            0.0, 0.0, 0.7),

        new CookbookEntry(
            "Sin Mandelbrot",
            "sin(z) + c. Transcendental — SA + perturbation disabled; DE on.",
            "sin(z) + c",
            0.0, 0.0, 0.3) { Group = "Transcendental" },

        new CookbookEntry(
            "Cos Mandelbrot",
            "cos(z) + c. Like sin variant; symmetric about the real axis.",
            "cos(z) + c",
            0.0, 0.0, 0.3) { Group = "Transcendental" },

        new CookbookEntry(
            "Exp Mandelbrot",
            "exp(z) + c. Unbounded along Re(z); explore the strip near origin.",
            "exp(z) + c",
            -2.0, 0.0, 0.5) { Group = "Transcendental" },

        new CookbookEntry(
            "Lambda (Logistic)",
            "c · z · (1 − z) from its critical point z₀ = 1/2. Two Mandelbrot-like halves around c = 1.",
            "c * z * (1 - z)",
            1.0, 0.0, 0.4) { Seed = "0.5" },

        new CookbookEntry(
            "Newton z³ − 1",
            "Newton iteration for roots of z³ = 1. No c in it: z starts at the pixel (z₀ = c), and the picture shows how fast each point reaches a root.",
            "z - (z*z*z - 1) / (3*z*z)",
            0.0, 0.0, 0.7,
            BailoutCondition: "abs(z - prev) < 0.0001") { Group = "Rational maps", Seed = "c" },

        new CookbookEntry(
            "Magnet 1",
            "((z² + c − 1) / (2z + c − 2))². Rational map with division — SA off.",
            "((z*z + c - 1) / (2*z + c - 2))^2",
            0.5, 0.0, 0.6) { Group = "Rational maps" },

        new CookbookEntry(
            "Mixed quadratic",
            "z² + c². Mandelbrot with squared-c forcing — distorted bulb.",
            "z*z + c*c",
            0.0, 0.0, 1.0),

        // #859 — non-modulus bailout demonstrators. Entire transcendental maps
        // have no escape radius, so they set a per-axis bailout condition and
        // "replaces modulus".
        new CookbookEntry(
            "Transcendental — sin(z) + c",
            "λ·sin z family. No escape radius: bails on |Im z| > 50 (replaces modulus). Cantor-bouquet hairs.",
            "sin(z) + c",
            0.0, 0.0, 0.5,
            BailoutCondition: "abs(im(z)) > 50",
            BailoutReplacesModulus: true) { Group = "Transcendental" },

        new CookbookEntry(
            "Transcendental — cos(z) + c",
            "λ·cos z family. Bails on |Im z| > 50 (replaces modulus).",
            "cos(z) + c",
            0.0, 0.0, 0.5,
            BailoutCondition: "abs(im(z)) > 50",
            BailoutReplacesModulus: true) { Group = "Transcendental" },

        new CookbookEntry(
            "Transcendental — exp(z) + c",
            "λ·exp z family. |exp| = e^Re z: bails on re(z) > 50 (replaces modulus).",
            "exp(z) + c",
            -2.0, 0.0, 0.45,
            BailoutCondition: "re(z) > 50",
            BailoutReplacesModulus: true) { Group = "Transcendental" },
    };
}
