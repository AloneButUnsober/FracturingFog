// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// FlameMapText.cs
//
// #2130 — the maps of a flame as text, one equation per line:
//
//   sqrt(z - c)
//   0.7: z^-2 + c          a weight in front
//   0.3, 0.9: z^6 + c      a weight and a colour, 0 to 1
//
// Each line is a map of the chaos game: the next point is the equation's value at the last one. It is written in
// the equation language (Docs/Help/reference/equation-grammar.md), with z the point and c the flame's constant.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace FracturingFog.Models
{
    public static class FlameMapText
    {
        /// <summary>The most maps a text may have.</summary>
        public const int MaxMaps = 64;

        /// <summary>The maps of <paramref name="text"/>; none for an empty one. Without a colour, the maps are
        /// spread evenly over the theme.</summary>
        public static bool TryParse(string? text, out List<FlameMap> maps, out string? error)
        {
            maps = new List<FlameMap>();
            error = null;
            var lines = (text ?? string.Empty).Split('\n');
            var read = new List<(double Weight, double? Colour, string Equation)>();
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();   // a \r as well
                if (line.Length == 0) continue;
                double weight = 1;
                double? colour = null;
                int colon = line.IndexOf(':');
                if (colon > 0 && TryNumbers(line[..colon], out double[] head))   // else the ':' of a choice, a ? b : c
                {
                    if (head.Length > 2) return Fail(i, "at most a weight and a colour go before ':'", out error);
                    weight = head[0];
                    if (!(weight > 0) || !double.IsFinite(weight)) return Fail(i, "the weight must be above 0", out error);
                    if (head.Length == 2)
                    {
                        if (!(head[1] >= 0 && head[1] <= 1)) return Fail(i, "the colour must be from 0 to 1", out error);
                        colour = head[1];
                    }
                    line = line[(colon + 1)..].Trim();
                }
                if (!TryEquation(line, out _, out string? why)) return Fail(i, why!, out error);
                if (read.Count == MaxMaps) return Fail(i, $"at most {MaxMaps} maps", out error);
                read.Add((weight, colour, line));
            }
            for (int i = 0; i < read.Count; i++)
                maps.Add(new FlameMap(1, 0, 0, 1, 0, 0, read[i].Weight, FlameVariation.UserEquation, 1.0,
                    read[i].Colour ?? (read.Count == 1 ? 0.5 : 0.05 + 0.9 * i / (read.Count - 1)), Equation: read[i].Equation));
            return true;

            static bool Fail(int line, string why, out string? error)
            {
                error = $"Line {line + 1}: {why}.";
                return false;
            }
        }

        /// <summary>The equation of a map. A flame has no iteration number and no orbit of its own for a pixel,
        /// so <c>n</c>, <c>iter</c>, <c>rand</c> and <c>prev</c> are refused.</summary>
        public static bool TryEquation(string? source, out SandboxExpression? equation, out string? error)
        {
            equation = null;
            error = null;
            if (string.IsNullOrWhiteSpace(source)) { error = "the equation is missing"; return false; }
            try { equation = SandboxExpression.Parse(source); }
            catch (Exception ex) 
            {
                // The parser counts lines within the equation; here the map's own line is named already.
                error = Regex.Replace(ex.Message.TrimEnd('.'), @"\bat line 1, col (\d+)", "at character $1 of the equation");
                return false;
            }
            if (!equation.ReadsIteration && !equation.ReadsPrev) return true;
            equation = null;
            error = "n, iter, rand and prev mean nothing in a flame map; for a random choice, give each formula its own line";
            return false;
        }

        private static bool TryNumbers(string text, out double[] values)
        {
            string[] parts = text.Split(',');
            values = new double[parts.Length];
            for (int i = 0; i < parts.Length; i++)
                if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out values[i])) return false;
            return true;
        }
    }
}
