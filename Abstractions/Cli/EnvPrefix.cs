// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1672 (epic #1667, S5) — the environment prefix of a batch command: the FF_* switches
// that change what is rendered (EnvVarCatalog AffectsRender), written before the
// executable so the headless run takes the same route as the live session.
//   PowerShell: $env:FF_X='1'; FracturingFog.exe --batch ...
//   cmd:        set "FF_X=1" && FracturingFog.exe --batch ...
//   bash:       FF_X=1 ./FracturingFog --batch ...
// Syntax: PowerShell about_Environment_Variables ("Use the variable syntax"), cmd `set`,
// POSIX.1-2017 §2.9.1 Simple Commands (assignments before the command name are exported
// to it); see Docs/Resources-Bibliography.md#shell-quoting.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace FracturingFog.Cli
{
    public static class EnvPrefix
    {
        /// <summary>The rendering switches set in an environment (catalog order).</summary>
        public static IReadOnlyList<EnvSetting> Live(Func<string, string?> get)
        {
            ArgumentNullException.ThrowIfNull(get);
            var list = new List<EnvSetting>();
            foreach (var e in EnvVarCatalog.All)
            {
                if (!e.AffectsRender) continue;
                string? v = get(e.Name);
                if (!string.IsNullOrEmpty(v)) list.Add(new EnvSetting(e.Name, v));
            }
            return list;
        }

        /// <summary>This process's rendering switches.</summary>
        public static IReadOnlyList<EnvSetting> Live() => Live(Environment.GetEnvironmentVariable);

        /// <summary>The prefix for <paramref name="shell"/>, with a trailing separator
        /// ("" with no switches).</summary>
        public static string Format(IReadOnlyList<EnvSetting>? env, CommandShell shell)
        {
            if (env == null || env.Count == 0) return "";
            var sb = new StringBuilder();
            foreach (var s in env)
            {
                switch (shell)
                {
                    case CommandShell.PowerShell:
                        sb.Append("$env:").Append(s.Name).Append("='").Append(s.Value.Replace("'", "''")).Append("'; ");
                        break;
                    case CommandShell.Cmd:
                        // set "N=V": the quotes keep a trailing space out of the value.
                        sb.Append("set \"").Append(s.Name).Append('=').Append(s.Value).Append("\" && ");
                        break;
                    default:
                        sb.Append(s.Name).Append('=').Append(ShellQuoting.Quote(s.Value, CommandShell.Bash)).Append(' ');
                        break;
                }
            }
            return sb.ToString();
        }

        private static readonly Regex PowerShellSet = new(
            @"\$env:(?<n>FF_[A-Za-z0-9_]+)\s*=\s*(?:'(?<v>(?:[^']|'')*)'|""(?<v>[^""]*)""|(?<v>[^\s;]+))\s*;",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex CmdSet = new(
            @"\bset\s+(?:""(?<n>FF_[A-Za-z0-9_]+)=(?<v>[^""]*)""|(?<n>FF_[A-Za-z0-9_]+)=(?<v>[^&\s]*))\s*&&?",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex BashAssign = new(@"^(?<n>FF_[A-Za-z0-9_]+)=(?<v>.*)$", RegexOptions.CultureInvariant);

        /// <summary>The switches a pasted command sets before the executable (names
        /// upper-cased; a name the catalog does not know is skipped; last one wins).</summary>
        public static IReadOnlyList<EnvSetting> Parse(string? pasted, CommandShell shell)
        {
            string line = CommandLineSplitter.CommandLineOf(pasted ?? "", shell);
            int batch = line.IndexOf("--batch", StringComparison.OrdinalIgnoreCase);
            if (batch >= 0) line = line[..batch];
            var found = new List<EnvSetting>();
            if (shell == CommandShell.Bash)
            {
                foreach (var tok in CommandLineSplitter.Split(line, shell))
                {
                    var m = BashAssign.Match(tok);
                    if (!m.Success) { if (tok == "export" || tok == "env") continue; break; }
                    found.Add(new EnvSetting(m.Groups["n"].Value.ToUpperInvariant(), m.Groups["v"].Value));
                }
            }
            else
            {
                var re = shell == CommandShell.PowerShell ? PowerShellSet : CmdSet;
                foreach (Match m in re.Matches(line))
                {
                    string v = m.Groups["v"].Value;
                    if (shell == CommandShell.PowerShell && m.Value.Contains("='", StringComparison.Ordinal)) v = v.Replace("''", "'");
                    found.Add(new EnvSetting(m.Groups["n"].Value.ToUpperInvariant(), v));
                }
            }
            var byName = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var s in found)
                if (EnvVarCatalog.Find(s.Name) != null) byName[s.Name] = s.Value;
            return EnvVarCatalog.All.Where(e => byName.ContainsKey(e.Name))
                .Select(e => new EnvSetting(e.Name, byName[e.Name])).ToList();
        }

        /// <summary>Rendering switches set in the live session that the command does not
        /// carry with the same value (fidelity gaps).</summary>
        public static IReadOnlyList<string> Gaps(IReadOnlyList<EnvSetting>? live, IReadOnlyList<EnvSetting>? carried)
        {
            var gaps = new List<string>();
            if (live == null) return gaps;
            var c = (carried ?? []).ToDictionary(s => s.Name, s => s.Value, StringComparer.Ordinal);
            foreach (var s in live)
            {
                if (!c.TryGetValue(s.Name, out var v))
                    gaps.Add($"{s.Name}={s.Value} is set in this session but not in the command's environment prefix (the batch takes its default route)");
                else if (!string.Equals(v, s.Value, StringComparison.Ordinal))
                    gaps.Add($"{s.Name} is {s.Value} in this session but {v} in the command");
            }
            return gaps;
        }
    }
}
