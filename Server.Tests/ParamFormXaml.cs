// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace FracturingFog.Server.Tests;

/// <summary>Reads the gated row groups of a Params form's XAML (#2072 / #2073).</summary>
internal static class ParamFormXaml
{
    /// <summary>A top-level row group: its page (null for a one-page form), its
    /// gate, and the included shared panel's name (<c>pf:…Panel</c>), if it is one.</summary>
    public sealed record Row(string? Page, string Gate, string? Panel)
    {
        public bool Shared => Panel != null;
    }

    public static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "FracturingFogCLD.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("repo root not found");
    }

    public static string Text(string file)
        => File.ReadAllText(Path.Combine(RepoRoot(), "UI.Avalonia", "Views", "ParamForms", file + ".axaml"))
            .Replace("\r\n", "\n");

    private static readonly Regex s_page = new(@"^ {8}<StackPanel x:Name=""(\w+Page)""", RegexOptions.Compiled);

    /// <summary>Row groups: 8-space indent under the root StackPanel of a one-page
    /// form, or 12-space indent inside a page of a tabbed form.</summary>
    public static IReadOnlyList<Row> Rows(string file)
    {
        string[] lines = Text(file).Split('\n');
        bool paged = lines.Any(l => s_page.IsMatch(l));
        string indent = paged ? new string(' ', 12) : new string(' ', 8);
        var rows = new List<Row>();
        string? page = null;
        for (int i = 0; i < lines.Length; i++)
        {
            string l = lines[i];
            var pm = s_page.Match(l);
            if (pm.Success) { page = pm.Groups[1].Value; continue; }
            if (!l.StartsWith(indent + "<", StringComparison.Ordinal)) continue;
            string tag = l.Substring(indent.Length);
            if (tag.StartsWith("</", StringComparison.Ordinal) || tag.StartsWith("<!--", StringComparison.Ordinal)) continue;
            // The opening tag may span lines: read up to its first '>'.
            string head = string.Join("\n", lines.Skip(i).Take(8));
            int gt = head.IndexOf('>');
            if (gt >= 0) head = head[..(gt + 1)];
            var g = Regex.Match(head, @"IsVisible=""\{Binding (\w+)\}""");
            if (!g.Success) continue;
            var panel = Regex.Match(tag, @"^<pf:(\w+)");
            rows.Add(new Row(paged ? page : null, g.Groups[1].Value, panel.Success ? panel.Groups[1].Value : null));
        }
        return rows;
    }
}
