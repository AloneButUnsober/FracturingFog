// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Inspector/InspectorModel.cs
//
// #2060 / #2061 — the shared inspector shell's data model. A row describes one
// setting once (label, view-model property, range, tooltip, section,
// Basic / Advanced, show / enable conditions); the UI builds the control,
// the settings search, reset-to-default and the "modified" markers from it.
// UI-free so the tables can be checked by tests.

using System;
using System.Collections.Generic;
using System.Linq;

namespace FracturingFog.Inspector
{
    /// <summary>What control a row shows.</summary>
    public enum RowKind
    {
        /// <summary>Slider + typeable number (bounded range).</summary>
        Slider,
        /// <summary>Typeable number with spinner.</summary>
        Number,
        /// <summary>On / off.</summary>
        Toggle,
        /// <summary>Pick from <see cref="InspectorRow.Items"/>.</summary>
        Choice,
        /// <summary>Free text.</summary>
        Text,
        /// <summary>Colour as an AARRGGBB hex string (swatch + picker flyout + text).</summary>
        Color,
        /// <summary>A view-model <c>ICommand</c> property.</summary>
        Command,
        /// <summary>A view action (file browse, open another window…) by key.</summary>
        Action,
        /// <summary>Direction dial over two properties (azimuth = Prop, elevation = Prop2).</summary>
        Dial,
        /// <summary>Quality ladder chips (Relief 3D).</summary>
        Ladder,
        /// <summary>Read-only explanatory text (<see cref="InspectorRow.Label"/>).</summary>
        Note,
        /// <summary>Read-only text bound to <see cref="InspectorRow.Prop"/> (status / estimate).</summary>
        Status,
    }

    /// <summary>One setting row.</summary>
    /// <param name="Kind">Control kind.</param>
    /// <param name="Label">Row label.</param>
    /// <param name="Prop">View-model property (or command / action key).</param>
    /// <param name="Items">Property holding the choice list.</param>
    /// <param name="Min">Lower bound (azimuth lower bound for a dial).</param>
    /// <param name="Max">Upper bound (azimuth upper bound for a dial).</param>
    /// <param name="Step">Spinner increment.</param>
    /// <param name="Format">Number format.</param>
    /// <param name="Tip">Tooltip.</param>
    /// <param name="Advanced">Expert setting. Metadata only: since #2115 the inspector shows every row (no Basic / Advanced filter).</param>
    /// <param name="VisibleWhen">Bool property ("!Prop" negates) that shows the row.</param>
    /// <param name="EnabledWhen">Bool property ("!Prop" negates) that enables the row.</param>
    /// <param name="Card">Card / tab inside the section (per-light cards).</param>
    /// <param name="Prop2">Second property (dial elevation).</param>
    /// <param name="Min2">Dial elevation lower bound.</param>
    /// <param name="Max2">Dial elevation upper bound.</param>
    /// <param name="DialDegrees">Dial properties are in degrees (else radians).</param>
    /// <param name="Highlight">Note / status shown as a yellow advisory.</param>
    /// <param name="Scale">Display = value × Scale (e.g. 180/π shows radians as degrees);
    /// <see cref="Min"/> / <see cref="Max"/> are in display units when set.</param>
    /// <param name="Unit">Suffix shown in the value box ("°").</param>
    /// <param name="Strip">Rows sharing a strip name render together in one
    /// horizontal card (e.g. "Animate": orbit + caustics with their speeds).</param>
    /// <param name="LabelProp">Property supplying a live button label (commands).</param>
    public sealed record InspectorRow(
        RowKind Kind, string Label, string? Prop,
        string? Items = null, double? Min = null, double? Max = null, double? Step = null,
        string? Format = null, string? Tip = null, bool Advanced = false,
        string? VisibleWhen = null, string? EnabledWhen = null, string? Card = null,
        string? Prop2 = null, double? Min2 = null, double? Max2 = null, bool DialDegrees = false,
        bool Highlight = false, double? Scale = null, string? Unit = null, string? Strip = null,
        string? LabelProp = null)
    {
        /// <summary>True for rows that hold a value (so they can be reset / marked modified).</summary>
        public bool HasValue => Kind is RowKind.Slider or RowKind.Number or RowKind.Toggle or RowKind.Choice
                                     or RowKind.Text or RowKind.Color;

        /// <summary>Settings-search match on label, tooltip, property and section.</summary>
        public bool Matches(string query, InspectorSection section)
        {
            if (string.IsNullOrWhiteSpace(query)) return true;
            string hay = (Label + " " + Tip + " " + Prop + " " + Prop2 + " " + section.Title + " " + Card).ToLowerInvariant();
            foreach (var term in query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                if (!hay.Contains(term, StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }
    }

    /// <summary>One rail entry.</summary>
    /// <param name="Key">Stable id (remembered across opens).</param>
    /// <param name="Title">Rail text.</param>
    /// <param name="Group">Rail group header.</param>
    /// <param name="Rows">Rows in order.</param>
    /// <param name="SwitchProp">Bool property shown as the section's on/off switch;
    /// when off, the section's rows are disabled.</param>
    /// <param name="Note">Text shown at the top of the section.</param>
    /// <param name="VisibleWhen">Bool property that shows the section.</param>
    /// <param name="SwitchEnabledWhen">Bool property that enables the switch.</param>
    /// <param name="CardSubtitles">Card → property shown under the card's tab name
    /// (e.g. "Light 1" → Light1Type).</param>
    /// <param name="CardColors">Card → dot colour (#RRGGBB) on the card's tab.</param>
    public sealed record InspectorSection(
        string Key, string Title, string Group, IReadOnlyList<InspectorRow> Rows,
        string? SwitchProp = null, string? Note = null, string? VisibleWhen = null, string? SwitchEnabledWhen = null,
        IReadOnlyDictionary<string, string>? CardSubtitles = null, IReadOnlyDictionary<string, string>? CardColors = null)
    {
        /// <summary>Card names in first-appearance order (empty when none).</summary>
        public IReadOnlyList<string> Cards => Rows.Where(r => r.Card != null).Select(r => r.Card!).Distinct().ToList();
    }

    /// <summary>Condition helpers ("Prop" / "!Prop").</summary>
    public static class InspectorCondition
    {
        /// <summary>Property name and negation of a condition string.</summary>
        public static (string Prop, bool Negate) Parse(string condition)
            => condition.StartsWith("!", StringComparison.Ordinal) ? (condition.Substring(1), true) : (condition, false);
    }

    /// <summary>
    /// #2061 Relief 3D quality ladder: one click sets anti-alias, far detail,
    /// hi-res field, bicubic sampling and settle together. Only existing
    /// FractalParameters-backed settings are touched, so the region snapshot /
    /// <c>--param</c> already carry the result (no new batch flag).
    /// </summary>
    public static class ReliefQualityLadder
    {
        /// <summary>One rung: view-model property → value.</summary>
        public sealed record Rung(string Name, string Tip, IReadOnlyDictionary<string, object> Values);

        /// <summary>Draft / Preview / Final, cheapest first.</summary>
        public static readonly Rung[] Rungs =
        {
            new("Draft", "Fastest: 1×1 anti-alias, reduced far detail, window-sized field.",
                new Dictionary<string, object>
                {
                    ["Relief2DSupersample"] = 1, ["Relief2DFarDetail"] = 0.35,
                    ["Relief2DHiResField"] = false, ["Relief2DBicubicHeight"] = false, ["Relief2DSettleDetail"] = false,
                }),
            new("Preview", "Balanced: 1×1 anti-alias, bicubic sampling, settles to full detail when the view stops.",
                new Dictionary<string, object>
                {
                    ["Relief2DSupersample"] = 1, ["Relief2DFarDetail"] = 0.6,
                    ["Relief2DHiResField"] = false, ["Relief2DBicubicHeight"] = true, ["Relief2DSettleDetail"] = true,
                }),
            new("Final", "Best: 3×3 anti-alias, full far detail, hi-res field, bicubic sampling.",
                new Dictionary<string, object>
                {
                    ["Relief2DSupersample"] = 3, ["Relief2DFarDetail"] = 1.0,
                    ["Relief2DHiResField"] = true, ["Relief2DBicubicHeight"] = true, ["Relief2DSettleDetail"] = true,
                }),
        };

        /// <summary>The rung the current values match, or "Custom".</summary>
        public static string Classify(Func<string, object?> read)
        {
            foreach (var r in Rungs)
            {
                bool all = true;
                foreach (var kv in r.Values)
                {
                    var v = read(kv.Key);
                    if (!SameValue(v, kv.Value)) { all = false; break; }
                }
                if (all) return r.Name;
            }
            return "Custom";
        }

        /// <summary>Loose equality (numbers by value within 1e-9).</summary>
        public static bool SameValue(object? a, object? b)
        {
            if (a == null || b == null) return a == b;
            if (a is bool ba && b is bool bb) return ba == bb;
            if (IsNumber(a) && IsNumber(b)) return Math.Abs(Convert.ToDouble(a) - Convert.ToDouble(b)) < 1e-9;
            return Equals(a, b) || string.Equals(a.ToString(), b.ToString(), StringComparison.Ordinal);
        }

        private static bool IsNumber(object o) => o is int or long or float or double or decimal or short or byte;
    }
}
