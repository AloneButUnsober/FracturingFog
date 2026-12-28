// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace FracturingFog.Tools.FormRegression;

/// <summary>One control of a form: what it is (<paramref name="Key"/>, unique within the form),
/// where it is in the window, and its size.</summary>
internal sealed record ControlBox(string Key, double X, double Y, double W, double H)
{
    private static string N(double v) => Math.Round(v, 1).ToString("0.#", CultureInfo.InvariantCulture);
    public string Place => $"{N(X)},{N(Y)}";
    public string Size => $"{N(W)}x{N(H)}";
    public override string ToString() => $"{Key} | {Place} {Size}";

    public static ControlBox Parse(string line)
    {
        int bar = line.LastIndexOf(" | ", StringComparison.Ordinal);
        var n = line[(bar + 3)..].Split(',', ' ', 'x').Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToArray();
        return new ControlBox(line[..bar], n[0], n[1], n[2], n[3]);
    }
}

/// <summary>The layout baseline: a text file with one section per form and one line per control,
/// so a wanted change can be read in the diff of a pull request.</summary>
internal static class FormLayout
{
    public static string Write(IReadOnlyDictionary<string, List<ControlBox>> forms)
    {
        var s = new StringBuilder("# Tools/FormRegression baseline (#2459). Written by `record`, not by hand.\n# control | x,y width x height\n");
        foreach (var (form, boxes) in forms)
        {
            s.Append("\n== ").Append(form).Append('\n');
            foreach (var b in boxes) s.Append(b).Append('\n');
        }
        return s.ToString();
    }

    public static Dictionary<string, List<ControlBox>> Read(string text)
    {
        var forms = new Dictionary<string, List<ControlBox>>();
        List<ControlBox>? now = null;
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            if (line.Length == 0 || line[0] == '#') continue;
            if (line.StartsWith("== ", StringComparison.Ordinal)) forms[line[3..]] = now = [];
            else (now ?? throw new FormatException("a control before the first form")).Add(ControlBox.Parse(line));
        }
        return forms;
    }

    /// <summary>What changed from <paramref name="old"/> to <paramref name="now"/>, most telling first:
    /// controls gone, new, with another size, and only then controls that merely moved, because one
    /// wider control moves all its neighbours. Empty when nothing changed.</summary>
    public static List<string> Compare(IReadOnlyList<ControlBox> old, IReadOnlyList<ControlBox> now, int show = 8)
    {
        const double tolerance = 0.11;   // the file holds one decimal
        var before = old.ToDictionary(b => b.Key);
        var after = now.ToDictionary(b => b.Key);
        var lines = new List<string>();

        void Add(string what, IEnumerable<string> items)
        {
            var all = items.ToList();
            foreach (string i in all.Take(show)) lines.Add($"{what}: {i}");
            if (all.Count > show) lines.Add($"{what}: {all.Count - show} more");
        }

        Add("gone", old.Where(b => !after.ContainsKey(b.Key)).Select(b => b.ToString()));
        Add("new", now.Where(b => !before.ContainsKey(b.Key)).Select(b => b.ToString()));
        var both = now.Where(b => before.ContainsKey(b.Key)).Select(b => (o: before[b.Key], n: b)).ToList();
        bool Sized((ControlBox o, ControlBox n) p) => Math.Abs(p.o.W - p.n.W) > tolerance || Math.Abs(p.o.H - p.n.H) > tolerance;
        bool Moved((ControlBox o, ControlBox n) p) => Math.Abs(p.o.X - p.n.X) > tolerance || Math.Abs(p.o.Y - p.n.Y) > tolerance;
        Add("size", both.Where(Sized).Select(p => $"{p.n.Key}: {p.o.Size} -> {p.n.Size}"));
        Add("moved", both.Where(p => !Sized(p) && Moved(p)).Select(p => $"{p.n.Key}: {p.o.Place} -> {p.n.Place}"));
        return lines;
    }
}
