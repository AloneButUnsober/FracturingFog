// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Text.RegularExpressions;

namespace FracturingFog.UI.Avalonia.Services;

/// <summary>#1210 - counts the results a <c>dotnet test</c> run prints, one line per finished
/// test, so the Command panel can show that a long run is still moving. The last tests run one
/// at a time, and without this a slow stretch looks the same as a stuck run.</summary>
public sealed partial class TestRunProgress
{
    public int Passed { get; private set; }
    public int Failed { get; private set; }
    public int Skipped { get; private set; }

    [GeneratedRegex(@"^\s+(Passed|Failed|Skipped) (.+?)(?: \[[^\[\]]*\])?\s*$")]
    private static partial Regex ResultLine();

    /// <summary>Take one output line. True when it is a test's result; <paramref name="keep"/> is
    /// false for a passed test, whose line would only push the failures out of the log.</summary>
    public bool Take(string line, DateTime now, out string status, out bool keep)
    {
        status = "";
        keep = true;
        var m = ResultLine().Match(line);
        if (!m.Success) return false;
        switch (m.Groups[1].Value)
        {
            case "Passed": Passed++; keep = false; break;
            case "Failed": Failed++; break;
            default: Skipped++; break;
        }
        string name = m.Groups[2].Value;
        int args = name.IndexOf('(');
        if (args > 0) name = name[..args];
        int method = name.LastIndexOf('.');
        int type = method > 0 ? name.LastIndexOf('.', method - 1) : -1;
        status = $"Running… {Passed + Failed + Skipped:N0} tests done, {Failed:N0} failed. Last one at {now:HH:mm:ss}: {name[(type + 1)..]}";
        return true;
    }
}
