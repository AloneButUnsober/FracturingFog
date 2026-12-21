// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1670 (epic #1667, S3) — relaunch FF so saved FF_* switches take effect, at the same view.
//
// The shell writes the live view (a region snapshot) to a hand-off file, closes through its
// normal close path, and starts the same program again with its original arguments plus
// --restore-view <file>. The new process applies that view before its first render and deletes
// the file. This class holds the parts that need no UI: the hand-off path, the relaunch
// arguments, and reading the flag at startup.

using System;
using System.Collections.Generic;
using System.IO;
using FracturingFog.Abstractions;

namespace FracturingFog.Cli
{
    public static class EnvRestart
    {
        /// <summary>The switches this process set from the saved file
        /// (<see cref="EnvVarSource.Saved"/>). A restart removes them from the child's
        /// environment: inherited, they would read as set outside FF ("shell wins") and
        /// a switch turned off in the panel would stay on through every restart.
        /// Switches set outside FF are kept.</summary>
        public static IReadOnlyList<string> NamesAppliedFromSaved(IReadOnlyDictionary<string, EnvVarState> states)
        {
            var names = new List<string>();
            foreach (var kv in states)
                if (kv.Value.Source == EnvVarSource.Saved) names.Add(kv.Key);
            names.Sort(StringComparer.Ordinal);
            return names;
        }

        public const string RestoreViewFlag = "--restore-view";

        /// <summary>A new hand-off file path (not created).</summary>
        public static string NewHandoffPath() =>
            AppDataPaths.Combine(Path.Combine("handoff", $"view-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.json"));

        /// <summary>The hand-off file named on the command line, or null.</summary>
        public static string? RestorePathFrom(IReadOnlyList<string> args)
        {
            for (int i = 0; i < args.Count - 1; i++)
                if (string.Equals(args[i], RestoreViewFlag, StringComparison.OrdinalIgnoreCase))
                    return args[i + 1];
            return null;
        }

        /// <summary>The hand-off file this process was started with; set by Program.Main and
        /// taken (once) by the shell before its first render.</summary>
        public static string? PendingRestorePath { get; set; }

        /// <summary>Returns <see cref="PendingRestorePath"/> and clears it.</summary>
        public static string? TakePendingRestorePath()
        {
            var p = PendingRestorePath;
            PendingRestorePath = null;
            return p;
        }

        /// <summary>The program and arguments that start this process again.</summary>
        /// <param name="processPath">Environment.ProcessPath: the apphost, or dotnet when run
        /// as <c>dotnet FracturingFog.dll</c>.</param>
        /// <param name="commandLineArgs">Environment.GetCommandLineArgs(): [0] is the program
        /// (the .exe, or the .dll under dotnet), the rest the arguments.</param>
        /// <param name="handoffPath">The hand-off file, or null for none.</param>
        public static (string FileName, List<string> Arguments) RelaunchCommand(
            string processPath, IReadOnlyList<string> commandLineArgs, string? handoffPath)
        {
            var args = new List<string>();
            string host = Path.GetFileNameWithoutExtension(processPath);
            // Under dotnet the entry assembly is the first argument; an apphost is the program itself.
            if (string.Equals(host, "dotnet", StringComparison.OrdinalIgnoreCase) && commandLineArgs.Count > 0)
                args.Add(commandLineArgs[0]);
            for (int i = 1; i < commandLineArgs.Count; i++)
            {
                // Drop a previous hand-off: it was used up. #2018 — and a launch recipe: the
                // restart applies the switches saved in the Environment panel.
                if (string.Equals(commandLineArgs[i], RestoreViewFlag, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(commandLineArgs[i], EnvRecipeLibrary.Flag, StringComparison.OrdinalIgnoreCase))
                {
                    i++;
                    continue;
                }
                args.Add(commandLineArgs[i]);
            }
            if (handoffPath != null) { args.Add(RestoreViewFlag); args.Add(handoffPath); }
            return (processPath, args);
        }
    }
}
