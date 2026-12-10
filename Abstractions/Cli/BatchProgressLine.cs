// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Cli/BatchProgressLine.cs
// #2086 — the Command panel's Run area reads the batch's own progress line
// (Batch/ConsoleProgress: "<Label> [####----]  42.0%  elapsed 00:12  eta 00:17
// frame 21/50  zoom …") into a progress bar, a frame count and an ETA.

using System.Globalization;
using System.Text.RegularExpressions;

namespace FracturingFog.Cli
{
    /// <summary>One parsed progress line.</summary>
    public sealed record BatchProgressLine(string Label, double Fraction, string Elapsed, string Eta, int? Frame, int? Frames)
    {
        private static readonly Regex s_line = new(
            @"^\s*(?<label>[^\[\r\n]+?)\s*\[[#\-]+\]\s+(?<pct>\d+(?:\.\d+)?)%\s+elapsed\s+(?<el>\S+)\s+eta\s+(?<eta>\S+)(?:.*?\bframes?\s+(?<f>\d+)/(?<n>\d+))?",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        /// <summary>Parse a ConsoleProgress line; false for any other output.</summary>
        public static bool TryParse(string? text, out BatchProgressLine? line)
        {
            line = null;
            if (string.IsNullOrEmpty(text)) return false;
            var m = s_line.Match(text);
            if (!m.Success) return false;
            double pct = double.Parse(m.Groups["pct"].Value, CultureInfo.InvariantCulture);
            int? f = m.Groups["f"].Success ? int.Parse(m.Groups["f"].Value, CultureInfo.InvariantCulture) : null;
            int? n = m.Groups["n"].Success ? int.Parse(m.Groups["n"].Value, CultureInfo.InvariantCulture) : null;
            line = new BatchProgressLine(m.Groups["label"].Value.Trim(), System.Math.Clamp(pct / 100.0, 0, 1),
                m.Groups["el"].Value, m.Groups["eta"].Value, f, n);
            return true;
        }

        /// <summary>"Frames · frame 21/50 · 42 % · ETA 00:17".</summary>
        public string Summary
        {
            get
            {
                string frames = Frame is int f && Frames is int n ? $" · frame {f}/{n}" : "";
                return $"{Label}{frames} · {Fraction * 100:0} % · ETA {Eta}";
            }
        }
    }
}
