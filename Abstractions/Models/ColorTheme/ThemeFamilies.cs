// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Models/ColorTheme/ThemeFamilies.cs
//
// #2058 — the Color Theme gallery folds a palette saved as several kinds
// ("MS Standard Blue (Gradient)", "… (Pbr3D)", "Bird of Paradise Cycling",
// "New 3D PBR") into one family card with a variant chip per kind. The
// library has no explicit family field, so the fold is a naming rule:
// strip a trailing "(Kind)" group or trailing kind words. Names that carry no
// kind marker are their own family.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace FracturingFog.Models
{
    /// <summary>One theme as the gallery shows it (#2058).</summary>
    /// <param name="Name">Library name (what ApplyTheme takes).</param>
    /// <param name="Kind">Palette kind (ColorPaletteType name: GradientLinear,
    /// GradientCyclic, Algorithmic, Relief3D, Texture, Scientific).</param>
    /// <param name="Category">Library category ("Nature", "Eye Trick", …).</param>
    /// <param name="Description">One-line description, may be empty.</param>
    /// <param name="Compatible">Usable with the fractal type the list was built for.</param>
    /// <param name="Swatch">Sampled colours (0xAARRGGBB) left → right, or null.</param>
    public sealed record ThemeInfo(
        string Name, string Kind, string Category, string Description, bool Compatible, uint[]? Swatch);

    /// <summary>One kind variant of a family.</summary>
    /// <param name="Label">Chip text ("Gradient", "Cycling", "Phong 3D", "PBR", …).</param>
    /// <param name="Theme">The theme.</param>
    public sealed record ThemeVariant(string Label, ThemeInfo Theme);

    /// <summary>A palette family: one gallery card.</summary>
    public sealed record ThemeFamily(string Name, string Category, IReadOnlyList<ThemeVariant> Variants)
    {
        /// <summary>The variant whose theme is <paramref name="themeName"/>, or null.</summary>
        public ThemeVariant? Find(string? themeName)
            => themeName == null ? null : Variants.FirstOrDefault(v => string.Equals(v.Theme.Name, themeName, StringComparison.Ordinal));
    }

    /// <summary>Family folding for the theme gallery (#2058).</summary>
    public static class ThemeFamilies
    {
        // Kind words as they appear in library names, longest first, mapped to
        // the chip label. Case-insensitive, whole trailing words only.
        private static readonly (string Word, string Label)[] KindWords =
        {
            ("GradientLinear", "Gradient"),
            ("GradientCyclic", "Cycling"),
            ("Phong 3D", "Phong 3D"),
            ("Phong3D", "Phong 3D"),
            ("Pbr3D", "PBR"),
            ("PBR", "PBR"),
            ("Phong", "Phong 3D"),
            ("Gradient", "Gradient"),
            ("Cycling", "Cycling"),
            ("Cyclic", "Cycling"),
            ("GRAD", "Gradient"),
            ("CYC", "Cycling"),
            ("Relief", "Relief"),
        };

        private static readonly Regex TrailingParen = new(@"^(?<base>.*\S)\s*\((?<inner>[^()]+)\)\s*$", RegexOptions.Compiled);

        /// <summary>Chip label for a palette kind when the name carries no marker.</summary>
        public static string KindLabel(string kind) => kind switch
        {
            "GradientLinear" => "Gradient",
            "GradientCyclic" => "Cycling",
            "Relief3D" => "3D",
            "" => "Theme",
            _ => kind,
        };

        /// <summary>
        /// Splits a theme name into its family name and the kind marker it
        /// carried (the chip label), or null when it carried none.
        /// "MS Standard Blue (Pbr3D)" → ("MS Standard Blue", "PBR");
        /// "Bird of Paradise Phong 3D" → ("Bird of Paradise", "Phong 3D");
        /// "New 3D CYC MOD" → ("New 3D", "Cycling MOD");
        /// "Plasma 9 TST (2)" → ("Plasma 9 TST (2)", null).
        /// </summary>
        public static (string Family, string? Marker) Split(string name)
        {
            string n = name.Trim();
            var m = TrailingParen.Match(n);
            if (m.Success && LabelFor(m.Groups["inner"].Value.Trim()) is string pl)
                return (m.Groups["base"].Value.Trim(), pl);

            // Trailing kind word, optionally followed by one short upper-case
            // modifier token ("CYC MOD") that stays on the chip.
            var words = n.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            for (int take = 2; take >= 1; take--)
            {
                if (words.Length <= take) continue;
                string tail = string.Join(' ', words, words.Length - take, take);
                if (LabelFor(tail) is string label)
                    return (string.Join(' ', words, 0, words.Length - take), label);
            }
            if (words.Length >= 3 && IsModifier(words[^1]))
            {
                for (int take = 2; take >= 1; take--)
                {
                    if (words.Length - 1 <= take) continue;
                    string tail = string.Join(' ', words, words.Length - 1 - take, take);
                    if (LabelFor(tail) is string label)
                        return (string.Join(' ', words, 0, words.Length - 1 - take), label + " " + words[^1]);
                }
            }
            return (n, null);
        }

        private static bool IsModifier(string w) => w.Length is >= 2 and <= 4 && w.All(c => char.IsUpper(c) || char.IsDigit(c));

        private static string? LabelFor(string token)
        {
            foreach (var (word, label) in KindWords)
                if (string.Equals(token, word, StringComparison.OrdinalIgnoreCase)) return label;
            return null;
        }

        /// <summary>
        /// Chip label for one variant. The palette kind is the truth (the
        /// "MS Standard … (Gradient)" themes are really cycling palettes); the
        /// name marker only refines a 3D kind into "Phong 3D" / "PBR" and
        /// carries a trailing modifier token ("Cycling MOD").
        /// </summary>
        public static string VariantLabel(string kind, string? marker)
        {
            string? modifier = null;
            string? core = marker;
            if (marker != null)
            {
                int sp = marker.LastIndexOf(' ');
                if (sp > 0 && LabelFor(marker) == null && IsModifier(marker[(sp + 1)..]) && LabelFor(marker[..sp]) != null)
                {
                    core = LabelFor(marker[..sp]);
                    modifier = marker[(sp + 1)..];
                }
            }
            string label = core is "Phong 3D" or "PBR" ? core : KindLabel(kind);
            return modifier == null ? label : label + " " + modifier;
        }

        /// <summary>
        /// Folds themes into families, sorted by family name (ordinal,
        /// case-insensitive). A family's category is its first member's.
        /// Variants keep input order; a variant without a marker is labelled
        /// by its kind, and duplicate labels get " 2", " 3"… so every chip is
        /// distinct.
        /// </summary>
        public static List<ThemeFamily> Fold(IEnumerable<ThemeInfo> themes)
        {
            var byFamily = new Dictionary<string, List<(ThemeInfo T, string Label)>>(StringComparer.OrdinalIgnoreCase);
            var display = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in themes)
            {
                var (family, marker) = Split(t.Name);
                if (!byFamily.TryGetValue(family, out var list))
                {
                    byFamily[family] = list = new();
                    display[family] = family;
                }
                list.Add((t, VariantLabel(t.Kind, marker)));
            }
            var result = new List<ThemeFamily>();
            foreach (var key in byFamily.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
            {
                var members = byFamily[key];
                // Unmarked base first, then the order the library gave.
                var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                var variants = new List<ThemeVariant>();
                foreach (var (t, label) in members.OrderBy(x => Split(x.T.Name).Marker == null ? 0 : 1))
                {
                    seen[label] = seen.TryGetValue(label, out int c) ? c + 1 : 1;
                    variants.Add(new ThemeVariant(seen[label] == 1 ? label : $"{label} {seen[label]}", t));
                }
                result.Add(new ThemeFamily(display[key], members[0].T.Category, variants));
            }
            return result;
        }
    }
}
