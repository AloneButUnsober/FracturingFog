// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Tools/DocSiteGen/SiteCheck.cs
//
// #2095 (help uplift H6): `--check` walks the built site and reports every
// local link whose page is missing, or whose #anchor names no id on that page.
// External addresses (http, mailto) are not fetched.

using System.Net;
using System.Text.RegularExpressions;

namespace FracturingFog.Tools.DocSiteGen;

internal static class SiteCheck
{
    private static readonly Regex HrefRegex = new(@"\bhref\s*=\s*(?:""(?<v>[^""]*)""|'(?<v>[^']*)')",
                                                  RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex IdRegex = new(@"\b(?:id|name)\s*=\s*(?:""(?<v>[^""]*)""|'(?<v>[^']*)')",
                                                RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex CodeRegex = new(@"<(pre|code)\b.*?</\1>", RegexOptions.Compiled | RegexOptions.Singleline | RegexOptions.IgnoreCase);

    public static List<string> BrokenLinks(string siteDir)
    {
        var broken = new List<string>();
        var ids = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        HashSet<string> IdsOf(string file)
        {
            if (!ids.TryGetValue(file, out var set))
            {
                set = new HashSet<string>(StringComparer.Ordinal);
                foreach (Match m in IdRegex.Matches(File.ReadAllText(file)))
                    set.Add(WebUtility.HtmlDecode(m.Groups["v"].Value));
                ids[file] = set;
            }
            return set;
        }

        // Exact-case paths of everything built: a web host (GitHub Pages) is
        // case-sensitive even when this machine's disk is not.
        string full = Path.GetFullPath(siteDir);
        var exact = new HashSet<string>(
            Directory.EnumerateFileSystemEntries(full, "*", SearchOption.AllDirectories)
                     .Select(p => Path.GetRelativePath(full, p).Replace('\\', '/')),
            StringComparer.Ordinal);

        foreach (var file in Directory.EnumerateFiles(siteDir, "*.html", SearchOption.AllDirectories))
        {
            string html = CodeRegex.Replace(File.ReadAllText(file), "");
            string dir = Path.GetDirectoryName(file)!;
            string rel = Path.GetRelativePath(siteDir, file).Replace('\\', '/');
            foreach (Match m in HrefRegex.Matches(html))
            {
                string href = WebUtility.HtmlDecode(m.Groups["v"].Value).Trim();
                if (href.Length == 0 || Regex.IsMatch(href, @"^[a-z][a-z0-9+.-]*:", RegexOptions.IgnoreCase)) continue;
                int hash = href.IndexOf('#');
                string path = hash < 0 ? href : href[..hash];
                string frag = hash < 0 ? "" : Uri.UnescapeDataString(href[(hash + 1)..]);
                int q = path.IndexOf('?');
                if (q >= 0) path = path[..q];
                string target = path.Length == 0 ? file
                    : Path.GetFullPath(Path.Combine(dir, Uri.UnescapeDataString(path).Replace('/', Path.DirectorySeparatorChar)));
                if (!File.Exists(target) && !Directory.Exists(target))
                {
                    broken.Add($"{rel}: {href} (no such page)");
                    continue;
                }
                string targetRel = Path.GetRelativePath(full, target).Replace('\\', '/');
                if (!targetRel.StartsWith("..", StringComparison.Ordinal) && targetRel != "." && !exact.Contains(targetRel))
                {
                    broken.Add($"{rel}: {href} (letter case differs from the file)");
                    continue;
                }
                if (frag.Length > 0 && target.EndsWith(".html", StringComparison.OrdinalIgnoreCase) && !IdsOf(target).Contains(frag))
                    broken.Add($"{rel}: {href} (no #{frag} on that page)");
            }
        }
        return broken;
    }
}
