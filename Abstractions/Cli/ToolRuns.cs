// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Cli/ToolRuns.cs
//
// #1210 — the benchmark and test-suite commands the Command panel builds. They are not
// --batch renders: benchmarks are the program's own --bench / --gentestbench /
// --benchmark, and the tests are dotnet commands on a source checkout.

using System;
using System.Collections.Generic;
using System.IO;

namespace FracturingFog.Cli
{
    /// <summary>#1210 — what a benchmark / test command runs.</summary>
    public enum ToolRunKind { FullBenchmark, QuickBenchmark, EquationBenchmark, FastTests, SlowTests, AllTests, PictureCheck }

    /// <summary>#1210 — a command to run or copy; <see cref="Error"/> says why there is none.</summary>
    public sealed record ToolRunPlan(string Executable, IReadOnlyList<string> Args, IReadOnlyList<EnvSetting> Environment, string Error = "")
    {
        public string CommandLine(CommandShell shell) => ShellQuoting.JoinCommand(Executable, Args, shell, Environment);
    }

    /// <summary>#1210 — builds <see cref="ToolRunPlan"/>s.</summary>
    public static class ToolRuns
    {
        /// <summary>The folder the tests keep their files in, when set (Server.Tests/TestDataRootIsolation.cs).</summary>
        public const string TestDataVariable = "FF_TEST_DATA_DIR";

        /// <summary>The default <c>--bench</c> set, named because --bench with any option asks which set to run.</summary>
        public const string DefaultBenchFilter = "*MandelbrotBench*";

        public static bool NeedsSource(ToolRunKind kind) => kind >= ToolRunKind.FastTests;
        public static bool IsTestSuite(ToolRunKind kind) => kind is ToolRunKind.FastTests or ToolRunKind.SlowTests or ToolRunKind.AllTests;
        public static bool TakesFilter(ToolRunKind kind) => kind == ToolRunKind.FullBenchmark || IsTestSuite(kind);

        /// <summary>The source checkout at or above <paramref name="start"/>, or null.</summary>
        public static string? FindSource(string start)
        {
            var dir = new DirectoryInfo(start);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "FracturingFogCLD.sln"))) dir = dir.Parent;
            return dir?.FullName;
        }

        /// <param name="folder">Where reports go; empty = where each tool puts them itself.</param>
        /// <param name="filter">A benchmark pattern (<c>*GpuCalculatorBench*</c>), or part of a test's name.</param>
        /// <param name="keepTestFiles">Keep the settings, libraries and caches the tests write, in the report folder.</param>
        public static ToolRunPlan Build(ToolRunKind kind, string program, string? source, string folder = "", string filter = "",
            string equation = "", bool keepTestFiles = false)
        {
            folder = folder.Trim();
            filter = filter.Trim();
            var args = new List<string>();
            var env = new List<EnvSetting>();
            ToolRunPlan Fail(string why) => new("", args, env, why);

            if (folder.Length > 0 && !Path.IsPathFullyQualified(folder)) return Fail("The report folder must be a full path.");
            if (NeedsSource(kind) && source == null)
                return Fail("Tests need the source code and the .NET SDK: run the program from a source checkout.");

            switch (kind)
            {
                case ToolRunKind.FullBenchmark:
                    args.AddRange(["--bench", "--filter", filter.Length > 0 ? filter : DefaultBenchFilter]);
                    if (folder.Length > 0) args.AddRange(["--artifacts", folder]);
                    return new(program, args, env);

                case ToolRunKind.QuickBenchmark:
                    args.Add("--gentestbench");
                    if (folder.Length > 0) args.AddRange(["--out", folder]);
                    return new(program, args, env);

                case ToolRunKind.EquationBenchmark:
                    if (string.IsNullOrWhiteSpace(equation)) return Fail("Type the equation to time, such as z^2 + c.");
                    args.AddRange(["--benchmark", "--equation", equation.Trim()]);
                    if (folder.Length > 0) args.AddRange(["--out", folder]);
                    return new(program, args, env);

                case ToolRunKind.PictureCheck:
                    args.AddRange(["run", "--project", Path.Combine(source!, "Tools", "VisualRegression"), "--", "verify"]);
                    if (folder.Length > 0) args.AddRange(["--out", folder]);
                    // The check draws with the Release build. When that is the running program it cannot be rebuilt.
                    if (program.StartsWith(Path.Combine(source!, "bin", "Release") + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                        args.Add("--no-build");
                    return new("dotnet", args, env);

                default:
                    if (keepTestFiles && folder.Length == 0) return Fail("Choose a report folder to keep the test files in.");
                    args.AddRange(["test", Path.Combine(source!, "Server.Tests"), "-c", "Release"]);
                    string set = kind switch { ToolRunKind.FastTests => "Speed!=Slow", ToolRunKind.SlowTests => "Speed=Slow", _ => "" };
                    // A bare word is a name to look for; anything with an operator is a filter as dotnet test takes it.
                    string own = filter.Length == 0 ? "" : filter.IndexOfAny(['=', '~', '|', '&']) >= 0 ? filter : "FullyQualifiedName~" + filter;
                    string both = set.Length > 0 && own.Length > 0 ? $"({set})&({own})" : set + own;
                    if (both.Length > 0) args.AddRange(["--filter", both]);
                    args.AddRange(["--blame-hang-timeout", "15m"]);   // a stuck test ends the run instead of holding it
                    args.AddRange(["--logger", "console;verbosity=normal"]);   // a line per finished test: the run is seen to move
                    if (folder.Length > 0) args.AddRange(["--logger", "trx;LogFileName=tests.trx", "--results-directory", folder]);
                    if (keepTestFiles) env.Add(new EnvSetting(TestDataVariable, Path.Combine(folder, "test-files")));
                    return new("dotnet", args, env);
            }
        }
    }
}
