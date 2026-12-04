// #2170 — a test that writes a process-wide render switch runs in a serial collection.
//
// xUnit v3 runs every collection marked DisableParallelization after the parallel phase, one
// test at a time. MandelbrotCalculator's GPU / deep-route switches and the other statics below
// steer every render in the process, so a class that writes one while other tests run can
// change their route or pixels, and two such classes that save / set / restore interleave and
// can leave a switch flipped for good (#2170 found four InterpretedOrbitColorMap.GpuEnabled
// writers doing that). With every writer in a serial collection, the parallel phase only ever
// sees the defaults, which is what lets readers such as S1173MGpuRouteTests run in it.
//
// The check: find each assignment `Type.Member =` to a writable static of the types below in
// Server.Tests' sources, take the class that encloses it (innermost first, then outward), and
// require the first one carrying [Collection] to name a collection whose definition sets
// DisableParallelization = true. The writable statics come from reflection, so a switch added
// later is covered without editing this file.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using FracturingFog.Calculators.Gpu;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.Rendering.Vulkan;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S2170SerialStaticsGuardTests
{
    /// <summary>Types whose writable statics steer every render in the process.</summary>
    private static readonly Type[] SwitchTypes =
    [
        typeof(MandelbrotCalculator), typeof(InterpretedOrbitColorMap), typeof(GpuDeferredReadback),
        typeof(MandelbrotKernelSource), typeof(LaKernelSource), typeof(VulkanComputeKernel), typeof(HeadlessGpu),
        typeof(DeepRouteCalibration), typeof(MandelbrotRefOrbitGpu),
    ];

    private static string TestsDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "FracturingFogCLD.sln"))) dir = dir.Parent;
        return Path.Combine(dir?.FullName ?? throw new InvalidOperationException("repo root not found"), "Server.Tests");
    }

    private static HashSet<string> WritableStatics(Type t)
    {
        const BindingFlags F = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly;
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in t.GetProperties(F))
            if (p.SetMethod != null) names.Add(p.Name);
        foreach (var f in t.GetFields(F))
            if (!f.IsInitOnly && !f.IsLiteral && !f.Name.Contains('<')) names.Add(f.Name);
        return names;
    }

    // Collection names whose definition sets DisableParallelization = true.
    private static HashSet<string> SerialCollections(Assembly asm)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var t in asm.GetTypes())
            foreach (var a in t.GetCustomAttributesData())
            {
                if (a.AttributeType != typeof(CollectionDefinitionAttribute)) continue;
                bool serial = a.NamedArguments.Any(n => n.MemberName == nameof(CollectionDefinitionAttribute.DisableParallelization)
                                                         && n.TypedValue.Value is true);
                if (serial && a.ConstructorArguments.Count > 0 && a.ConstructorArguments[0].Value is string name) set.Add(name);
            }
        return set;
    }

    // The [Collection] a type names, if any (by name or by definition type).
    private static string? CollectionOf(Type t)
    {
        foreach (var a in t.GetCustomAttributesData())
        {
            if (a.AttributeType != typeof(CollectionAttribute) || a.ConstructorArguments.Count == 0) continue;
            return a.ConstructorArguments[0].Value switch
            {
                string s => s,
                Type def => def.GetCustomAttributesData()
                    .Where(d => d.AttributeType == typeof(CollectionDefinitionAttribute) && d.ConstructorArguments.Count > 0)
                    .Select(d => d.ConstructorArguments[0].Value as string).FirstOrDefault() ?? def.FullName,
                _ => null,
            };
        }
        return null;
    }

    // Class declarations of a file with their body ranges (brace matching that skips comments,
    // strings and chars), innermost found by the smallest range containing an offset.
    private static List<(string Name, int Start, int End)> ClassRanges(string text)
    {
        var decl = new Regex(@"\b(?:class|record|struct)\s+(\w+)");
        var ranges = new List<(string, int, int)>();
        foreach (Match m in decl.Matches(text))
        {
            int open = text.IndexOf('{', m.Index);
            int semi = text.IndexOf(';', m.Index);
            if (open < 0 || (semi >= 0 && semi < open && !text.Substring(m.Index, semi - m.Index).Contains('('))) continue;
            int depth = 0, i = open;
            for (; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '/' && i + 1 < text.Length && text[i + 1] == '/') { i = text.IndexOf('\n', i); if (i < 0) break; continue; }
                if (c == '/' && i + 1 < text.Length && text[i + 1] == '*') { i = text.IndexOf("*/", i + 2, StringComparison.Ordinal) + 1; if (i <= 0) break; continue; }
                if (c == '"' || c == '\'')
                {
                    bool verbatim = c == '"' && i > 0 && (text[i - 1] == '@' || (i > 1 && text[i - 1] == '$' && text[i - 2] == '@'));
                    for (i++; i < text.Length; i++)
                    {
                        if (!verbatim && text[i] == '\\') { i++; continue; }
                        if (text[i] == c) { if (verbatim && i + 1 < text.Length && text[i + 1] == '"') { i++; continue; } break; }
                    }
                    continue;
                }
                if (c == '{') depth++;
                else if (c == '}' && --depth == 0) break;
            }
            ranges.Add((m.Groups[1].Value, open, i));
        }
        return ranges;
    }

    internal static List<string> Violations()
    {
        var asm = typeof(S2170SerialStaticsGuardTests).Assembly;
        var serial = SerialCollections(asm);
        var typesByName = asm.GetTypes().GroupBy(t => t.Name).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        var targets = SwitchTypes.ToDictionary(t => t.Name, WritableStatics, StringComparer.Ordinal);
        var write = new Regex(@"\b(" + string.Join("|", targets.Keys) + @")\.(\w+)\s*=(?![=>])");
        var bad = new List<string>();
        foreach (string f in Directory.EnumerateFiles(TestsDir(), "*.cs", SearchOption.AllDirectories))
        {
            var parts = f.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (parts.Any(p => p is "bin" or "obj")) continue;
            if (Path.GetFileName(f) == "S2170SerialStaticsGuardTests.cs") continue;
            string text = File.ReadAllText(f);
            List<(string Name, int Start, int End)>? ranges = null;
            foreach (Match m in write.Matches(text))
            {
                if (!targets[m.Groups[1].Value].Contains(m.Groups[2].Value)) continue;
                int lineStart = text.LastIndexOf('\n', m.Index) + 1;
                if (text.AsSpan(lineStart, m.Index - lineStart).TrimStart().StartsWith("//")) continue;
                ranges ??= ClassRanges(text);
                var enclosing = ranges.Where(r => r.Start < m.Index && m.Index < r.End).OrderBy(r => r.End - r.Start).ToList();
                string? collection = null;
                string where = enclosing.Count > 0 ? enclosing[0].Name : "(no class)";
                foreach (var r in enclosing)
                {
                    if (!typesByName.TryGetValue(r.Name, out var ts)) continue;
                    collection = ts.Select(CollectionOf).FirstOrDefault(c => c != null);
                    if (collection != null) { where = r.Name; break; }
                }
                if (collection == null || !serial.Contains(collection))
                {
                    int line = text.Take(m.Index).Count(ch => ch == '\n') + 1;
                    bad.Add($"{Path.GetFileName(f)}:{line} {where} writes {m.Groups[1].Value}.{m.Groups[2].Value} "
                            + (collection == null ? "outside any collection" : $"in non-serial collection \"{collection}\""));
                }
            }
        }
        return bad;
    }

    [Fact]
    public void Every_Writer_Of_A_Render_Switch_Runs_In_A_Serial_Collection()
    {
        var bad = Violations();
        Assert.True(bad.Count == 0,
            "These tests write a process-wide render switch while the parallel phase runs. Put the class in\n"
            + "[Collection(MandelbrotGpuStaticsCollection.Name)] (or another DisableParallelization collection):\n  "
            + string.Join("\n  ", bad));
    }

    [Fact]
    public void The_Switch_Types_Have_Writable_Statics_And_A_Serial_Collection_Exists()
    {
        // Preconditions: the reflection finds the switches this guard exists for, and the
        // collection the fix points at is serial.
        Assert.Contains("UseGpuPerturbation", WritableStatics(typeof(MandelbrotCalculator)));
        Assert.Contains("GpuEnabled", WritableStatics(typeof(InterpretedOrbitColorMap)));
        Assert.Contains(MandelbrotGpuStaticsCollection.Name, SerialCollections(typeof(S2170SerialStaticsGuardTests).Assembly));
    }
}
