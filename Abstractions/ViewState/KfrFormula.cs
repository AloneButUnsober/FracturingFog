// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/ViewState/KfrFormula.cs
//
// #1649 — which formula a Kalles Fraktaler location (.kfr) uses, as an FF fractal type.
// Every KF formula is z -> F(z) + c from z = Seed (normally 0). Where F is one of FF's own
// types (Mandelbrot, Multibrot, Burning Ship, Tricorn, Nova) that type is used; every other F
// becomes a User Equation. The numbers (FractalType, Power), names and maps were read in
// Kalles Fraktaler 2+ (Karl Runmo, Claude Heiland-Allen; AGPL-3.0): formula/formula.xml and
// formula/formula_<type>_<power>.xml; the hybrid text form in fraktal_sft/hybrid.cpp; key
// defaults in Settings.tab. The maps are written here in FF's equation language; no KF code
// is used. Credits, KF's own contributors included: Docs/Resources-Bibliography.md
// (#kf-kfr-format).
//
// Three things that are easy to get wrong:
//   • Mandelbar power 3 is -conj(z^3) in KF's built-in formula, but conj(z)^3 as a hybrid
//     (the same picture turned by 45 degrees). Each is imported as what it is.
//   • "ImagPointsUp: 1" conjugates c. A map with F(conj z) = conj F(z) then draws the same set
//     from the conjugate centre. One without it (Burning Ship) needs the mirrored map
//     conj(F(conj z)) + c, so it becomes a User Equation. The rule is tested on F itself.
//   • UseHybridFormula: 1 means the HybridFormula text is the formula; FractalType is then
//     only the formula it was made from.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;

using FracturingFog.Models;

namespace FracturingFog.ViewState
{
    /// <summary>#1649 — a KF formula as FF renders it.</summary>
    public sealed record KfrFormula
    {
        /// <summary>KF's name and power, for messages ("Burning Ship, power 3").</summary>
        public string Name { get; init; } = "";
        public FractalType Type { get; init; }
        /// <summary>The Multibrot or Nova exponent.</summary>
        public int Exponent { get; init; } = 2;
        /// <summary>The User Equation text, z -> next z, or null for one of FF's own types.</summary>
        public string? Equation { get; init; }
        /// <summary>The User Equation's start value when it is not 0.</summary>
        public string? Seed { get; init; }
        /// <summary>The User Equation's Converge-if, for the maps that settle on a root.</summary>
        public string? ConvergeIf { get; init; }
        /// <summary>The User Equation's escape radius; 0 = FF's own.</summary>
        public double EscapeRadius { get; init; }
        public Complex NovaZ0 { get; init; } = Complex.One;
        /// <summary>False when FF has only double precision for it (zoom 1e13).</summary>
        public bool Deep { get; init; } = true;

        /// <summary>The deepest FF zoom this formula renders at.</summary>
        public double MaxZoom => Deep ? double.PositiveInfinity : Abstractions.Explore.AutoExplorer.DoubleMaxZoom;

        /// <summary>"Burning Ship, power 3, as the User Equation fold(z)^3 + c".</summary>
        public string Describe() => Name + (Equation != null ? ", as the User Equation " + Equation
            : Type == FractalType.Multibrot ? $", as Multibrot with exponent {Exponent}" : $", as {Type}");

        // ── KF's table ──────────────────────────────────────────────────────

        // F(z), with $ = z, # = the power, @ = FactorA, @r / @i its parts. Statements name
        // intermediate values, the last expression is F.
        private const string Celtic = "; abs(re(w)) + i*im(w)";
        private const string Xy = "x = re($); y = im($); ";
        private const string Re4 = "w = $^4; ";
        private const string Quintic = "5*x^4 - 10*x^2*y^2 + y^4", Quintic2 = "x^4 - 10*x^2*y^2 + 5*y^4";

        private sealed record Row(int Type, string Name, int[] Powers, string Step, string? ConvergeIf = null, bool Entire = false, bool Deep = true);

        private static readonly Row[] s_rows =
        [
            new(0, "Mandelbrot", [2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12], "$^#"),
            new(1, "Burning Ship", [2, 3, 4, 5], "fold($)^#"),
            new(2, "Buffalo", [2, 3, 4, 5], "fold($^#)"),
            new(3, "Celtic", [2, 3, 4, 5], "w = $^#" + Celtic),
            new(4, "Mandelbar", [2, 4, 5], "conj($)^#"),
            new(4, "Mandelbar", [3], "-conj($^3)"),
            new(5, "Mandelbar Celtic", [2], "w = conj($)^2" + Celtic),
            new(6, "Perpendicular Mandelbrot", [2], "(abs(re($)) - i*im($))^2"),
            new(7, "Perpendicular Burning Ship", [2], "(re($) - i*abs(im($)))^2"),
            new(8, "Perpendicular Celtic", [2], "w = (abs(re($)) - i*im($))^2" + Celtic),
            new(9, "Perpendicular Buffalo", [2], "w = (re($) - i*abs(im($)))^2" + Celtic),
            new(10, "Cubic Quasi Burning Ship", [3], "w = (abs(re($)) + i*im($))^3; re(w) - i*abs(im(w))"),
            new(11, "Cubic Partial BS Real", [3], "(abs(re($)) + i*im($))^3"),
            new(12, "Cubic Partial BS Imag", [3], "(re($) + i*abs(im($)))^3"),
            new(13, "Cubic Flying Squirrel (Buffalo Imag)", [3], "w = $^3; re(w) + i*abs(im(w))"),
            new(14, "Cubic Quasi Perpendicular", [3], Xy + "abs(x)*(x^2 - 3*y^2) - i*y*abs(3*x^2 - y^2)"),
            new(15, "4th Burning Ship Partial Imag", [4], "(re($) + i*abs(im($)))^4"),
            new(16, "4th Burning Ship Partial Real", [4], "(abs(re($)) + i*im($))^4"),
            new(17, "4th Burning Ship Partial Real Mbar", [4], "(abs(re($)) - i*im($))^4"),
            new(18, "4th Celtic Burning Ship Partial Imag", [4], "w = (re($) + i*abs(im($)))^4" + Celtic),
            new(19, "4th Celtic Burning Ship Partial Real", [4], "w = (abs(re($)) + i*im($))^4" + Celtic),
            new(20, "4th Celtic Burning Ship Partial Real Mbar", [4], "w = (abs(re($)) - i*im($))^4" + Celtic),
            new(21, "4th Buffalo Partial Imag", [4], "w = $^4; re(w) + i*abs(im(w))"),
            new(22, "4th Celtic Mbar", [4], "w = conj($)^4" + Celtic),
            new(23, "4th False Quasi Perpendicular", [4], Xy + Re4 + "re(w) - 4*i*x*y*abs(x^2 - y^2)"),
            new(24, "4th False Quasi Heart", [4], Xy + Re4 + "re(w) + 4*i*x*y*abs(x^2 - y^2)"),
            new(25, "4th Celtic False Quasi Perpendicular", [4], Xy + Re4 + "abs(re(w)) - 4*i*x*y*abs(x^2 - y^2)"),
            new(26, "4th Celtic False Quasi Heart", [4], Xy + Re4 + "abs(re(w)) + 4*i*x*y*abs(x^2 - y^2)"),
            new(27, "5th Burning Ship Partial", [5], "(abs(re($)) + i*im($))^5"),
            new(28, "5th Burning Ship Partial Mbar", [5], "(abs(re($)) - i*im($))^5"),
            new(29, "5th Celtic Mbar", [5], "w = conj($)^5" + Celtic),
            new(30, "5th Quasi Burning Ship (BS/Buffalo Hybrid)", [5], "w = (abs(re($)) + i*im($))^5; re(w) - i*abs(im(w))"),
            new(31, "5th Quasi Perpendicular", [5], Xy + $"abs(x)*({Quintic2}) - i*y*abs({Quintic})"),
            new(32, "5th Quasi Heart", [5], Xy + $"abs(x)*({Quintic2}) + i*y*abs({Quintic})"),
            new(33, "SimonBrot 4th", [4], "($*fold($))^2"),
            new(34, "4th Imag Quasi Perpendicular / Heart", [4], Xy + Re4 + "re(w) + 4*i*x*abs(y*(x^2 - y^2))"),
            new(35, "4th Real Quasi Perpendicular", [4], Xy + Re4 + "re(w) - 4*i*y*abs(x*(x^2 - y^2))"),
            new(36, "4th Real Quasi Heart", [4], Xy + Re4 + "re(w) + 4*i*y*abs(x*(x^2 - y^2))"),
            new(37, "4th Celtic Imag Quasi Perpendicular / Heart", [4], Xy + Re4 + "abs(re(w)) + 4*i*x*abs(y*(x^2 - y^2))"),
            new(38, "4th Celtic Real Quasi Perpendicular", [4], Xy + Re4 + "abs(re(w)) - 4*i*y*abs(x*(x^2 - y^2))"),
            new(39, "4th Celtic Real Quasi Heart", [4], Xy + Re4 + "abs(re(w)) + 4*i*y*abs(x*(x^2 - y^2))"),
            new(40, "SimonBrot 6th", [6], "($*fold($))^3"),
            new(41, "HPDZ Buffalo", [2], "w = fold($); w^2 - w"),
            new(42, "TheRedshiftRider 1: a * z^2 + z^3 + c", [3], "@*$^2 + $^3"),
            new(43, "TheRedshiftRider 2: a * z^2 - z^3 + c", [3], "@*$^2 - $^3"),
            new(44, "TheRedshiftRider 3: 2 * z^2 - z^3 + c", [3], "2*$^2 - $^3"),
            new(45, "TheRedshiftRider 4: a * z^2 + z^4 + c", [4], "@*$^2 + $^4"),
            new(46, "TheRedshiftRider 5: a * z^2 - z^4 + c", [4], "@*$^2 - $^4"),
            new(47, "TheRedshiftRider 6: a * z^2 + z^5 + c", [5], "@*$^2 + $^5"),
            new(48, "TheRedshiftRider 7: a * z^2 - z^5 + c", [5], "@*$^2 - $^5"),
            new(49, "TheRedshiftRider 8: a * z^2 + z^6 + c", [6], "@*$^2 + $^6"),
            new(50, "TheRedshiftRider 9: a * z^2 - z^6 + c", [6], "@*$^2 - $^6"),
            new(51, "SimonBrot2 4th", [4], "w = $^2; w*fold(w)"),
            new(52, "General Quadratic Minus", [2], Xy + "x^2 - y^2 + i*(2*@r*x*y + @i*x^2)"),
            new(53, "General Quadratic Plus", [2], Xy + "x^2 + y^2 + i*(2*@r*x*y + @i*x^2)"),
            new(54, "Mothbrot 2nd 1x1", [2], "$*fold($)"),
            new(55, "Mothbrot 3rd 1x2", [3], "$*fold($)^2"),
            new(56, "Mothbrot 3rd 2x1", [3], "$^2*fold($)"),
            new(57, "Mothbrot 4th 1x3", [4], "$*fold($)^3"),
            new(58, "Mothbrot 4th 2x2 (aka SimonBrot 4th)", [4], "$^2*fold($)^2"),
            new(59, "Mothbrot 4th 3x1", [4], "$^3*fold($)"),
            new(60, "Mothbrot 5th 1x4", [5], "$*fold($)^4"),
            new(61, "Mothbrot 5th 2x3", [5], "$^2*fold($)^3"),
            new(62, "Mothbrot 5th 3x2", [5], "$^3*fold($)^2"),
            new(63, "Mothbrot 5th 4x1", [5], "$^4*fold($)"),
            new(64, "Mothbrot 6th 1x5", [6], "$*fold($)^5"),
            new(65, "Mothbrot 6th 2x4 (Simon's Mothbrot)", [6], "$^2*fold($)^4"),
            new(66, "Mothbrot 6th 3x3 (aka SimonBrot 6th)", [6], "$^3*fold($)^3"),
            new(67, "Mothbrot 6th 4x2", [6], "$^4*fold($)^2"),
            new(68, "Mothbrot 6th 5x1", [6], "$^5*fold($)"),
            new(69, "Abs General Quadratic Minus", [2], Xy + "x^2 - y^2 + i*(2*@r*abs(x*y) + @i*x^2)"),
            new(70, "Abs General Quadratic Plus", [2], Xy + "x^2 + y^2 + i*(2*@r*abs(x*y) + @i*x^2)"),
            new(71, "Omnibrot", [2], "$^2*exp(2*@/$)", Entire: true, Deep: false),
            new(72, "Hidden Mandelbrot", [2], "w = $^2; re(w) + i*im(w)*(1 - sin(im(w)))", Entire: true),
            new(73, "Hidden Mandelbrot a la Cos", [2], "w = $^2; t = @r*im(w)/2; re(w) + i*t*(@i + cos(t))", Entire: true),
            new(74, "Polarbrot", [2, 3, 4], "$^#*abs($)^(@r)", Deep: false),
            new(75, "Mandelbrot Variation 1", [2], Xy + "x^2 - y*abs(y) + 2*i*x*y"),
            new(76, "Mandelbrot Variation 2", [3], Xy + "-x*(x^2 - 3*y^2) - i*y*abs(3*x^2 - y^2)"),
            new(77, "Mandelbrot Variation 3", [2], Xy + "x^2 - y^2*(3 + 4*y) + 2*i*x*y"),
            new(78, "Mandelbrot Variation 4", [2], Xy + "x^2 - y*abs(y) + 2*i*x*abs(y)"),
            new(79, "Mandelbrot Variation 5", [2], "($ + @/$)^2", Entire: true, Deep: false),
            new(80, "Simon 0139-C (plain)", [4], "($*fold($) - $)^2"),
            new(81, "Simon 0139-C (Burning Ship)", [4], "w = ($*fold($) - $)^2; re(w) + i*abs(im(w))"),
            new(82, "Simon 0139-C (Celtic)", [4], "w = ($*fold($) - $)^2" + Celtic),
            new(83, "Simon 0139-C (Buffalo)", [4], "fold(($*fold($) - $)^2)"),
            new(84, "Cubic Celtic Quasi Perpendicular", [3], Xy + "abs(x*(x^2 - 3*y^2)) - i*y*abs(3*x^2 - y^2)"),
            new(85, "Cubic Quasi Perpendicular Burning Ship", [3], Xy + "abs(y)*(3*x^2 - y^2) - i*x*abs(x^2 - 3*y^2)"),
            new(86, "Cubic Quasi Perpendicular Buffalo", [3], Xy + "abs(y*(3*x^2 - y^2)) - i*x*abs(x^2 - 3*y^2)"),
            new(87, "Quintic Quasi Perpendicular Burning Ship", [5], Xy + $"abs(y)*({Quintic}) - i*x*abs({Quintic2})"),
            new(88, "Quintic Quasi Perpendicular Buffalo", [5], Xy + $"abs(y*({Quintic})) - i*x*abs({Quintic2})"),
            new(89, "Quintic Quasi Perpendicular Celtic", [5], Xy + $"abs(x*({Quintic2})) - i*y*abs({Quintic})"),
            new(90, "Quintic Quasi Celtic Heart", [5], Xy + $"abs(x*({Quintic2})) + i*y*abs({Quintic})"),
            new(91, "Separated Perpendicular", [2], "y = im($); u = abs(re($) + 1.75) - 1.75; u^2 - y^2 - 4.8125 - 2*i*u*y"),
            new(92, "Exponential Mandelbrot", [2], "exp($)", Entire: true),
            new(93, "Cosbrot", [2], "cos($)", Entire: true),
            new(94, "Sinbrot", [2], "sin($)", Entire: true),
            new(95, "Talis", [2], "$^2/(1 + $)", Entire: true),
            new(95, "Talis", [3], "$^3/(1 + $^2)", Entire: true),
            new(95, "Talis", [4], "$^4/(1 + $^3)", Entire: true),
            new(96, "Newton Mandelbrot", [2], "$^4/(4*($ + 1)^2) + $^2/($ + 1)", Entire: true),
            // 97 and 98 are FF's Nova with z moved by 1: Build.
            new(97, "Nova", [3], ""),
            new(98, "Newton Nova Mandelbrot (z^p - 1)", [2, 3, 4, 5], ""),
            new(99, "Halley Nova Mandelbrot (z^p - 1)", [2], "$^3/(3*$^2 + 6*$ + 4)", Settles, Deep: false),
            new(99, "Halley Nova Mandelbrot", [3], "($^4 + 2*$^3)/(2*$^3 + 6*$^2 + 6*$ + 3)", Settles, Deep: false),
            new(99, "Halley Nova Mandelbrot (z^p - 1)", [4], "(3*$^5 + 10*$^4 + 10*$^3)/(5*$^4 + 20*$^3 + 30*$^2 + 20*$ + 8)", Settles, Deep: false),
            new(99, "Halley Nova Mandelbrot (z^p - 1)", [5], "(2*$^6 + 9*$^5 + 15*$^4 + 10*$^3)/(3*$^5 + 15*$^4 + 30*$^3 + 30*$^2 + 15*$ + 5)", Settles, Deep: false),
            new(100, "Schroder Nova Mandelbrot (z^p - 1)", [2], "-$^2/($^2 + 2*$ + 2)", Settles, Deep: false),
            new(100, "Schroder Nova Mandelbrot (z^p - 1)", [3], "-$^2*($ + 3)/($^3 + 3*$^2 + 3*$ + 3)", Settles, Deep: false),
            new(101, "Householder 3 Nova Mandelbrot (z^p - 1)", [2], "$^4/(4*($ + 1)*($^2 + 2*$ + 2))", Settles, Deep: false),
            new(101, "Householder 3 Nova Mandelbrot (z^p - 1)", [3], "(4*$^7 + 18*$^6 + 24*$^5 + 9*$^4)/(10*$^6 + 60*$^5 + 150*$^4 + 216*$^3 + 198*$^2 + 108*$ + 27)", Settles, Deep: false),
            new(102, "Householder Nova Mandelbrot (z^p - 1)", [3], "(5*$^6 + 21*$^5 + 30*$^4 + 15*$^3)/(9*($ + 1)^5)", Settles, Deep: false),
        ];

        // n > 0: before the first step z and prev are both the start value, and every pixel would stop there.
        private const string Settles = "n > 0 && abs(z - prev) < 0.000001";

        /// <summary>Every (FractalType, Power) KF 2+ has, for tests and messages.</summary>
        public static IEnumerable<(int Type, int Power, string Name)> All
            => s_rows.SelectMany(r => r.Powers.Select(p => (r.Type, p, r.Name)));

        /// <summary>What the .kfr's formula keys say. <paramref name="kv"/> is the file's keys and values; absent
        /// keys take KF's defaults. False with the reason, naming the formula, when FF cannot draw it.</summary>
        internal static bool TryRead(IReadOnlyDictionary<string, string> kv, bool imagUp, out KfrFormula? formula, out string? error)
        {
            formula = null;
            if (!Number(kv, "FractalType", 0, out double type, out error) || !Number(kv, "Power", 2, out double power, out error)
                || !Number(kv, "UseHybridFormula", 0, out double hybrid, out error)
                || !Number(kv, "SeedR", 0, out double sr, out error) || !Number(kv, "SeedI", 0, out double si, out error)
                || !Number(kv, "FactorAR", 1, out double ar, out error) || !Number(kv, "FactorAI", 0, out double ai, out error)
                || !Number(kv, "BailoutRadiusPreset", 0, out double preset, out error)
                || !Number(kv, "BailoutRadiusCustom", 0, out double custom, out error))
                return false;
            var seed = new Complex(sr, si);

            if (hybrid != 0)
            {
                string text = kv.TryGetValue("HybridFormula", out string? h) ? h : "";
                if (!TryHybrid(text, out string hybridStep, out string? why)) { error = $"its hybrid formula '{text}' {why}"; return false; }
                return Build("Hybrid formula", new Row(-1, "", [], hybridStep), 0, seed, default, 0, imagUp, out formula, out error);
            }

            var named = s_rows.FirstOrDefault(r => r.Type == type);
            if (named == null)
                { error = $"its formula, FractalType {type:R}, is not one Fracturing Fog knows."; return false; }
            var row = s_rows.FirstOrDefault(r => r.Type == type && r.Powers.Contains((int)power) && power == Math.Floor(power));
            if (row == null)
                { error = $"its formula, {named.Name} (FractalType {type:R}), has no power {power:R}."; return false; }
            double radius = preset switch
            {
                1 => 2,
                2 => Math.Pow(2, 1 / (power - 1)),
                3 when custom > 0 => custom,
                _ => 10000,   // KF's default, "High"
            };
            return Build($"{row.Name}, power {power:R}", row, (int)power, seed, new Complex(ar, ai), radius, imagUp, out formula, out error);
        }

        private static bool Build(string name, Row row, int power, Complex seed, Complex a, double radius, bool imagUp,
            out KfrFormula? formula, out string? error)
        {
            formula = null; error = null;
            if (imagUp) seed = Complex.Conjugate(seed);
            if (row.Type is 97 or 98)
            {
                // KF's z is FF's Nova z less the root 1 it starts from.
                formula = new KfrFormula { Name = name, Type = FractalType.Nova, Exponent = power, NovaZ0 = Complex.One + seed };
                return true;
            }

            string step = row.Step.Replace("#", power.ToString(CultureInfo.InvariantCulture))
                .Replace("@r", Num(a.Real)).Replace("@i", Num(a.Imaginary)).Replace("@", Cx(a));
            if (row.Type is 71 or 79 && seed == Complex.Zero)
                { error = $"its formula, {name}, divides by z and starts at z = 0 (SeedR and SeedI are 0), so it has no picture in Fracturing Fog."; return false; }

            bool mirror = imagUp && !CommutesWithConjugate(step);
            if (seed == Complex.Zero && !mirror)
            {
                (FractalType Type, int Exponent)? own = step switch
                {
                    "$^2" => (FractalType.Mandelbrot, 2),
                    "fold($)^2" => (FractalType.BurningShip, 2),
                    "conj($)^2" => (FractalType.Tricorn, 2),
                    _ when step.StartsWith("$^", StringComparison.Ordinal)
                           && int.TryParse(step.AsSpan(2), NumberStyles.None, CultureInfo.InvariantCulture, out int d) && d is >= 3 and <= MaxMultibrot
                        => (FractalType.Multibrot, d),
                    _ => null,
                };
                if (own is { } o) { formula = new KfrFormula { Name = name, Type = o.Type, Exponent = o.Exponent }; return true; }
            }

            formula = new KfrFormula
            {
                Name = name,
                Type = FractalType.UserEquation,
                Equation = Text(step, mirror),
                Seed = seed == Complex.Zero ? null : Cx(seed),
                ConvergeIf = row.ConvergeIf,
                EscapeRadius = row.Entire ? radius : 0,
                Deep = row.Deep && seed == Complex.Zero,
            };
            return true;
        }

        /// <summary>The highest exponent imported as Multibrot (its Params box and GPU kernel go to 12).</summary>
        public const int MaxMultibrot = 12;

        // "statements; F + c", or the mirrored conj(F(conj z)) + c.
        private static string Text(string step, bool mirror)
        {
            if (mirror) step = "q = conj(z); " + step.Replace("$", "q");
            else step = step.Replace("$", "z");
            int cut = step.LastIndexOf("; ", StringComparison.Ordinal) + 1;
            string head = cut > 0 ? step[..cut] + " " : "", f = step[cut..].Trim();
            return head + (mirror ? $"conj({f})" : f) + " + c";
        }

        // F(conj z) = conj F(z), at points in general position.
        private static bool CommutesWithConjugate(string step)
        {
            var f = EquationLanguage.Parse(Text(step, mirror: false));
            var env = f.NewEnv();
            foreach (var z in new[] { new Complex(0.713, 0.402), new Complex(-1.137, 0.291), new Complex(0.317, -0.933), new Complex(-0.529, -1.211) })
            {
                var p = f.EvalStep(Complex.Conjugate(z), Complex.Zero, 1, env);
                var q = Complex.Conjugate(f.EvalStep(z, Complex.Zero, 1, env));
                if (!((p - q).Magnitude <= 1e-9 * (1 + q.Magnitude))) return false;
            }
            return true;
        }

        // ── Hybrids: "loop/repeats|op;op;combine|…" ─────────────────────────

        // An operator is "absX,absY,negX,negY,power,mulRe,mulIm": fold, then signs, then the power,
        // then the factor. A line combines two of them (0 add, 1 subtract, 2 multiply, 3 divide) and
        // feeds the next line; c is added after the last.
        private static bool TryHybrid(string text, out string step, out string? why)
        {
            step = ""; why = null;
            string[] stanzas = text.Split('/');
            if (stanzas.Length < 2) { why = "cannot be read."; return false; }
            if (stanzas.Length > 2) { why = "alternates between several formulas, which Fracturing Fog cannot do."; return false; }
            string[] lines = stanzas[1].Split('|');
            if (lines.Length < 2) { why = "cannot be read."; return false; }
            string z = "$";
            var sb = new System.Text.StringBuilder();
            for (int k = 1; k < lines.Length; k++)
            {
                string[] part = lines[k].Split(';');
                if (part.Length != 3 || !TryOperator(part[0], z, out string? one) || !TryOperator(part[1], z, out string? two)
                    || !int.TryParse(part[2], NumberStyles.None, CultureInfo.InvariantCulture, out int mode) || mode > 3)
                    { why = "cannot be read."; return false; }
                string f = (one, two, mode) switch
                {
                    (_, null, 0 or 1) => one ?? "0",
                    (null, _, 0) => two!,
                    (_, _, 3) when two == null => "",
                    (null, _, 2 or 3) or (_, null, 2) => "0",
                    _ => $"({one ?? "0"}) {"+-*/"[mode]} ({two})",
                };
                if (f.Length == 0) { why = "divides by zero."; return false; }
                if (k == lines.Length - 1) sb.Append(f);
                else { z = "w" + k; sb.Append(z).Append(" = ").Append(f).Append("; "); }
            }
            step = sb.ToString();
            return true;
        }

        // Null for a zero factor (KF's "unused").
        private static bool TryOperator(string text, string z, out string? op)
        {
            op = null;
            string[] f = text.Split(',');
            var v = new double[7];
            if (f.Length != 7) return false;
            for (int i = 0; i < 7; i++)
                if (!double.TryParse(f[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i]) || !double.IsFinite(v[i])) return false;
            if (v[4] is < 0 or > 64 || v[4] != Math.Floor(v[4])) return false;
            var a = new Complex(v[5], v[6]);
            if (a == Complex.Zero) return true;
            bool ax = v[0] != 0, ay = v[1] != 0, nx = v[2] != 0, ny = v[3] != 0;
            string b = ax && ay ? $"fold({z})" : z;
            if (ax != ay)
            {
                b = $"({(nx ? "-" : "")}{(ax ? $"abs(re({z}))" : $"re({z})")} {(ny ? "-" : "+")} i*{(ay ? $"abs(im({z}))" : $"im({z})")})";
                nx = ny = false;
            }
            if (nx && ny) b = $"(-{b})";
            else if (ny) b = $"conj({b})";
            else if (nx) b = $"(-conj({b}))";
            int p = (int)v[4];
            op = p == 0 ? "1" : p == 1 ? b : $"{b}^{p}";
            if (a != Complex.One) op = $"{Cx(a)}*{op}";
            return true;
        }

        // ── Text ────────────────────────────────────────────────────────────

        private static bool Number(IReadOnlyDictionary<string, string> kv, string key, double absent, out double value, out string? error)
        {
            value = absent; error = null;
            if (!kv.TryGetValue(key, out string? s) || s.Length == 0) return true;
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value)) return true;
            error = $"{key} '{s}' is not a number.";
            return false;
        }

        private static string Num(double d)
        {
            string s = d.ToString("R", CultureInfo.InvariantCulture);
            return d < 0 ? $"({s})" : s;
        }

        private static string Cx(Complex a)
            => a.Imaginary == 0 ? Num(a.Real) : $"({a.Real.ToString("R", CultureInfo.InvariantCulture)} + {Num(a.Imaginary)}*i)";

        // ── Onto FF ─────────────────────────────────────────────────────────

        /// <summary>The settings as --param pairs (the region snapshot's names); the equation text is not among them.</summary>
        public IEnumerable<KeyValuePair<string, string>> Params()
        {
            static KeyValuePair<string, string> P(string k, double v) => new(k, v.ToString("R", CultureInfo.InvariantCulture));
            if (Type == FractalType.Multibrot) yield return P("MultibrotExponent", Exponent);
            if (Type == FractalType.Nova)
            {
                yield return P("NewtonExponent", Exponent);
                yield return P("NewtonRelaxation", 1);
                yield return P("NovaZ0Re", NovaZ0.Real);
                yield return P("NovaZ0Im", NovaZ0.Imaginary);
            }
            if (Seed != null) yield return new("UserEquationSeed", Seed);
            if (ConvergeIf != null) yield return new("UserEquationBailoutCondition", ConvergeIf);
            if (EscapeRadius > 0) yield return P("UserEquationEscapeRadius", EscapeRadius);
        }

        /// <summary>Write the formula onto live parameters. A User Equation's other settings go back to their
        /// defaults, so nothing of the equation before it changes the picture.</summary>
        public void ApplyTo(FractalParameters p)
        {
            ArgumentNullException.ThrowIfNull(p);
            switch (Type)
            {
                case FractalType.Multibrot: p.MultibrotExponent = Exponent; break;
                case FractalType.Nova:
                    p.NewtonExponent = Exponent; p.NewtonRelaxation = 1; p.NovaJuliaMode = false; p.NovaZ0 = NovaZ0; p.NewtonPolyCoeffs = null;
                    break;
                case FractalType.UserEquation:
                    new UserEquationEntry { Source = Equation!, EscapeRadius = EscapeRadius, Seed = Seed, BailoutCondition = ConvergeIf }.ApplyRenderSettingsTo(p);
                    p.UserEquationSource = Equation;
                    p.UserEquationName = null;
                    p.UserEquationUseCalcGen = false;
                    p.UserEquationRotationDegrees = 0;
                    p.UserEquationPotential = p.UserEquationNewtonRoots = null;
                    p.UserCodeOrigin = Security.UserCodeOrigin.Interactive;   // built here from the file's numbers
                    break;
            }
        }
    }
}
