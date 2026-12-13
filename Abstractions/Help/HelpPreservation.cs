// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Help/HelpPreservation.cs
//
// #2091 — the preservation check behind Docs/Help/_ledger.json. The help
// uplift (epic #2089) may reorganise and reformat help, but never remove its
// historical or informational content. The ledger records, for every section
// of the old HelpTextBundle constants, the page#anchor it moved to and a hash
// of each of its paragraphs after Normalise. A paragraph passes while some run
// of words in its target section hashes the same, so reformatting (headings,
// lists, fences, line wraps) and additions pass and a deletion fails.
//
// Normalise is the twin of normalise() in Tools/HelpMigration/migrate_help.py,
// which wrote the ledger. Change both together, or not at all.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace FracturingFog.Help
{
    /// <summary>Normalised-paragraph hashing for the help preservation ledger (#2091).</summary>
    public static class HelpPreservation
    {
        private static readonly Regex HeadingMarker = new(@"^#{1,6} ", RegexOptions.Compiled);
        private static readonly Regex ListMarker = new(@"^[•\-*] +", RegexOptions.Compiled);

        /// <summary>
        /// The words of a text without Markdown scaffolding: fence lines are
        /// dropped, and each line loses its ATX heading hashes and one leading
        /// list marker (<c>•</c>, <c>-</c>, <c>*</c>) before splitting on whitespace.
        /// </summary>
        public static List<string> Normalise(string text)
        {
            var words = new List<string>();
            foreach (var line in text.Replace("\r\n", "\n").Split('\n'))
            {
                string s = line.Trim();
                if (s.StartsWith("```", StringComparison.Ordinal)) continue;
                s = HeadingMarker.Replace(s, "", 1);
                s = ListMarker.Replace(s, "", 1);
                words.AddRange(s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            }
            return words;
        }

        /// <summary>First 16 hex digits of the SHA-256 of the words joined by single spaces.</summary>
        public static string BlockHash(IEnumerable<string> words)
        {
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join(' ', words)));
            return Convert.ToHexString(hash, 0, 8).ToLowerInvariant();
        }

        /// <summary>
        /// The text of the section a heading anchor opens: from the heading to
        /// the next heading of the same or a higher level (the whole rest of
        /// the page for the <c># Title</c>). Null when no heading has that slug.
        /// </summary>
        public static string? SectionText(string markdown, string anchor)
        {
            var anchors = HelpLinks.ExtractAnchors(markdown);
            var lines = markdown.Replace("\r\n", "\n").Split('\n');
            for (int k = 0; k < anchors.Count; k++)
            {
                var a = anchors[k];
                if (a.Level == 0 || !string.Equals(a.Slug, anchor, StringComparison.Ordinal)) continue;
                int end = lines.Length;
                for (int j = k + 1; j < anchors.Count; j++)
                    if (anchors[j].Level > 0 && anchors[j].Level <= a.Level) { end = anchors[j].LineIndex; break; }
                return string.Join('\n', lines, a.LineIndex + 1, end - a.LineIndex - 1);
            }
            return null;
        }

        /// <summary>
        /// Window hashes of a section's words, grouped by window length, so
        /// many <see cref="Contains"/> checks against one section stay cheap.
        /// </summary>
        public sealed class SectionIndex
        {
            private readonly List<string> _words;
            private readonly Dictionary<int, HashSet<string>> _byLength = new();

            public SectionIndex(string sectionText) => _words = Normalise(sectionText);

            /// <summary>True when some run of <paramref name="n"/> consecutive words hashes to <paramref name="hash"/>.</summary>
            public bool Contains(int n, string hash)
            {
                if (n <= 0 || n > _words.Count) return false;
                if (!_byLength.TryGetValue(n, out var set))
                {
                    set = new HashSet<string>(StringComparer.Ordinal);
                    for (int i = 0; i + n <= _words.Count; i++)
                        set.Add(BlockHash(_words.Skip(i).Take(n)));
                    _byLength[n] = set;
                }
                return set.Contains(hash);
            }
        }
    }
}
