// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Cli/CommandLineSplitter.cs
// #2086 — "Parse pasted" in the Command panel: turn a command line copied from
// PowerShell, cmd or bash (or a script the panel saved) back into the argument
// list after --batch, so CommandComposer.Load can put it into the rows. It is the
// inverse of ShellQuoting.Quote for each shell (round-trip tested); the rules are
// the shells' own quoting rules, kept to the forms ShellQuoting writes plus the
// common hand-typed ones:
//   • bash: '…' literal, "…" with \ escaping $ ` " \, a bare \ escapes one char;
//   • PowerShell: '…' literal ('' is a '), "…" with `x escapes ("" is a "),
//     a bare `x escapes one char, a leading & call operator is dropped;
//   • cmd: "…" with the C-runtime argv rules (2n backslashes + \" = n backslashes
//     and a quote, "" inside quotes is a quote), ^x outside quotes is x.
// Line continuations (\ ` ^ at a line end) are joined; in a multi-line paste the
// line holding --batch is used; "| Out-Default" and anything after a pipe is cut.
// Sources: Microsoft Learn "Parsing C++ command-line arguments" (cmd / C-runtime argv),
// Microsoft Learn about_Quoting_Rules (PowerShell), POSIX.1-2017 Shell Command Language
// §2.2 Quoting (bash) — Docs/Resources-Bibliography.md#shell-quoting.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace FracturingFog.Cli
{
    public static class CommandLineSplitter
    {
        /// <summary>Split <paramref name="commandLine"/> as <paramref name="shell"/>
        /// would hand it to a program (all tokens, executable included).</summary>
        public static IReadOnlyList<string> Split(string commandLine, CommandShell shell)
        {
            var tokens = new List<string>();
            if (string.IsNullOrEmpty(commandLine)) return tokens;
            string s = commandLine;
            var cur = new StringBuilder();
            bool inToken = false;
            int i = 0;

            void End()
            {
                if (inToken) tokens.Add(cur.ToString());
                cur.Clear();
                inToken = false;
            }

            while (i < s.Length)
            {
                char c = s[i];
                if (char.IsWhiteSpace(c)) { End(); i++; continue; }

                switch (shell)
                {
                    case CommandShell.Bash:
                        if (c == '\'')
                        {
                            inToken = true;
                            int close = s.IndexOf('\'', i + 1);
                            if (close < 0) close = s.Length;
                            cur.Append(s, i + 1, close - i - 1);
                            i = close + 1;
                            continue;
                        }
                        if (c == '"')
                        {
                            inToken = true;
                            i++;
                            while (i < s.Length && s[i] != '"')
                            {
                                if (s[i] == '\\' && i + 1 < s.Length && s[i + 1] is '$' or '`' or '"' or '\\')
                                { cur.Append(s[i + 1]); i += 2; continue; }
                                cur.Append(s[i++]);
                            }
                            i++;
                            continue;
                        }
                        if (c == '\\' && i + 1 < s.Length) { inToken = true; cur.Append(s[i + 1]); i += 2; continue; }
                        break;

                    case CommandShell.PowerShell:
                        if (c == '\'')
                        {
                            inToken = true;
                            i++;
                            while (i < s.Length)
                            {
                                if (s[i] == '\'')
                                {
                                    if (i + 1 < s.Length && s[i + 1] == '\'') { cur.Append('\''); i += 2; continue; }
                                    break;
                                }
                                cur.Append(s[i++]);
                            }
                            i++;
                            continue;
                        }
                        if (c == '"')
                        {
                            inToken = true;
                            i++;
                            while (i < s.Length)
                            {
                                if (s[i] == '`' && i + 1 < s.Length) { cur.Append(PsEscape(s[i + 1])); i += 2; continue; }
                                if (s[i] == '"')
                                {
                                    if (i + 1 < s.Length && s[i + 1] == '"') { cur.Append('"'); i += 2; continue; }
                                    break;
                                }
                                cur.Append(s[i++]);
                            }
                            i++;
                            continue;
                        }
                        if (c == '`' && i + 1 < s.Length) { inToken = true; cur.Append(PsEscape(s[i + 1])); i += 2; continue; }
                        break;

                    default:   // cmd
                        if (c == '^' && i + 1 < s.Length) { inToken = true; cur.Append(s[i + 1]); i += 2; continue; }
                        if (c == '"' || c == '\\')
                        {
                            inToken = true;
                            i = ReadCmdQuoted(s, i, cur);
                            continue;
                        }
                        break;
                }

                inToken = true;
                cur.Append(c);
                i++;
            }
            End();
            return tokens;
        }

        private static char PsEscape(char c) => c switch { 'n' => '\n', 't' => '\t', '0' => '\0', _ => c };

        // C-runtime argv rules from a backslash run or a quote onwards, until the
        // token's quoting is closed and plain text resumes (the caller handles the
        // rest of the token).
        private static int ReadCmdQuoted(string s, int i, StringBuilder cur)
        {
            bool quoted = false;
            while (i < s.Length)
            {
                char c = s[i];
                if (c == '\\')
                {
                    int n = 0;
                    while (i < s.Length && s[i] == '\\') { n++; i++; }
                    if (i < s.Length && s[i] == '"')
                    {
                        cur.Append('\\', n / 2);
                        if (n % 2 == 1) { cur.Append('"'); i++; }
                    }
                    else cur.Append('\\', n);
                    continue;
                }
                if (c == '"')
                {
                    if (quoted && i + 1 < s.Length && s[i + 1] == '"') { cur.Append('"'); i += 2; continue; }
                    quoted = !quoted;
                    i++;
                    continue;
                }
                if (!quoted) return i;
                cur.Append(c);
                i++;
            }
            return i;
        }

        /// <summary>The arguments after <c>--batch</c> in a pasted command (or a
        /// saved script). Without <c>--batch</c>, a leading executable (the first
        /// token when it is not a flag) is dropped.</summary>
        public static IReadOnlyList<string> BatchArgs(string pasted, CommandShell shell)
        {
            string line = CommandLine(pasted, shell);
            var tokens = Split(line, shell).ToList();
            if (shell == CommandShell.PowerShell && tokens.Count > 0 && tokens[0] == "&") tokens.RemoveAt(0);
            int pipe = tokens.IndexOf("|");
            if (pipe >= 0) tokens.RemoveRange(pipe, tokens.Count - pipe);
            int batch = tokens.FindIndex(t => string.Equals(t, "--batch", StringComparison.OrdinalIgnoreCase));
            if (batch >= 0) return tokens.Skip(batch + 1).ToList();
            if (tokens.Count > 0 && !tokens[0].StartsWith('-')) tokens.RemoveAt(0);
            return tokens;
        }

        /// <summary>#1672 — the line of a pasted text that holds the command
        /// (continuations joined), as <see cref="BatchArgs"/> reads it.</summary>
        public static string CommandLineOf(string pasted, CommandShell shell) => CommandLine(pasted, shell);

        // Join continuation lines, then pick the line that holds the command.
        private static string CommandLine(string pasted, CommandShell shell)
        {
            string text = (pasted ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
            char cont = shell switch { CommandShell.PowerShell => '`', CommandShell.Cmd => '^', _ => '\\' };
            text = text.Replace(cont + "\n", " ");
            var lines = text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            var withBatch = lines.FirstOrDefault(l => l.Contains("--batch", StringComparison.OrdinalIgnoreCase));
            if (withBatch != null) return withBatch;
            return lines.FirstOrDefault(l => !IsCommentLine(l)) ?? "";
        }

        private static bool IsCommentLine(string l)
            => l.StartsWith('#') || l.StartsWith("rem ", StringComparison.OrdinalIgnoreCase)
               || l.StartsWith("@echo", StringComparison.OrdinalIgnoreCase)
               || l.StartsWith("exit", StringComparison.OrdinalIgnoreCase);
    }
}
