// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Help/HelpQuote.cs
//
// #2095 smoke test: a Markdown block quote / GitHub callout spans several
// `>` lines. The in-app viewer drew each line as its own "Note" box; the
// HTML site (Markdig) shows one. This reads the whole run as one quote: an
// optional callout kind (`> [!NOTE]`), then paragraphs (lines joined, a bare
// `>` starts a new one; a quoted list item starts its own line).

using System;
using System.Collections.Generic;
using System.Text;

namespace FracturingFog.Help
{
    /// <summary>One block quote: its callout kind (NOTE, TIP, WARNING…; null for a plain quote) and its paragraphs.</summary>
    public sealed record HelpQuoteBlock(string? Kind, IReadOnlyList<string> Paragraphs);

    public static class HelpQuote
    {
        /// <summary>True when <paramref name="line"/> belongs to a block quote (<c>&gt; text</c> or a bare <c>&gt;</c>).</summary>
        public static bool IsQuoteLine(string line)
            => line == ">" || line.StartsWith("> ", StringComparison.Ordinal) || (line.StartsWith('>') && line.TrimEnd() == ">");

        /// <summary>
        /// Reads the quote starting at <paramref name="start"/> (which must be a
        /// quote line); <paramref name="end"/> is the index after its last line.
        /// </summary>
        public static HelpQuoteBlock Read(IReadOnlyList<string> lines, int start, out int end)
        {
            var paras = new List<string>();
            var cur = new StringBuilder();
            string? kind = null;
            void Flush()
            {
                if (cur.Length > 0) paras.Add(cur.ToString().Trim());
                cur.Clear();
            }

            int i = start;
            for (; i < lines.Count && IsQuoteLine(lines[i]); i++)
            {
                string text = lines[i].Length > 1 ? lines[i][1..].Trim() : "";
                if (i == start && text.StartsWith("[!", StringComparison.Ordinal))
                {
                    int close = text.IndexOf(']');
                    if (close > 2)
                    {
                        kind = text[2..close].ToUpperInvariant();
                        text = text[(close + 1)..].Trim();
                    }
                }
                if (text.Length == 0) { Flush(); continue; }
                bool listItem = text.StartsWith("- ", StringComparison.Ordinal) || text.StartsWith("* ", StringComparison.Ordinal);
                if (listItem) { Flush(); text = "• " + text[2..].TrimStart(); }
                if (cur.Length > 0) cur.Append(' ');
                cur.Append(text);
                if (listItem) Flush();
            }
            Flush();
            end = i;
            return new HelpQuoteBlock(kind, paras);
        }
    }
}
