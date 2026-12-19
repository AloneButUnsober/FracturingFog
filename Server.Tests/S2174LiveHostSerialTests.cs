// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2174 — every test class that drives a live FractalRenderHost runs in a serial collection
// (DisableParallelization), after the parallel phase. In the parallel phase the thread pool its
// frames need is full, and frame waits of 60-180 s timed out (LiveRenderHostCollection has the
// measurements). A new live-host class left in the parallel phase would bring the flake back.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S2174LiveHostSerialTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "FracturingFogCLD.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    private static readonly Assembly Tests = typeof(S2174LiveHostSerialTests).Assembly;

    private static string? CollectionOf(Type t)
    {
        var a = t.GetCustomAttributesData().FirstOrDefault(d => d.AttributeType == typeof(CollectionAttribute));
        return a?.ConstructorArguments.Count > 0 ? a.ConstructorArguments[0].Value as string : null;
    }

    private static HashSet<string> SerialCollections() => Tests.GetTypes()
        .SelectMany(t => t.GetCustomAttributesData())
        .Where(d => d.AttributeType == typeof(CollectionDefinitionAttribute)
                    && d.ConstructorArguments.Count > 0 && d.ConstructorArguments[0].Value is string
                    && d.NamedArguments.Any(n => n.MemberName == nameof(CollectionDefinitionAttribute.DisableParallelization)
                                                 && n.TypedValue.Value is true))
        .Select(d => (string)d.ConstructorArguments[0].Value!)
        .ToHashSet();

    private static bool IsTestClass(Type t) =>
        t.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
         .Any(m => m.GetCustomAttributes(typeof(FactAttribute), inherit: true).Length > 0);

    // The test classes whose own code constructs a live host. Files may split a parallel class
    // of pure checks from a serial host class (S1380, S1448, S1656), so this goes by class: each
    // construction counts for the innermost enclosing class that is a test class. One outside
    // any test class (a helper that builds hosts for other classes) is reported by name.
    private static (List<Type> Classes, List<string> Outside) LiveHostTestClasses()
    {
        string dir = Path.Combine(RepoRoot(), "Server.Tests");
        var byName = Tests.GetTypes().ToLookup(t => t.Name);
        var found = new List<Type>();
        var outside = new List<string>();
        foreach (var file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(dir, file);
            if (rel.StartsWith("obj" + Path.DirectorySeparatorChar) || rel.StartsWith("bin" + Path.DirectorySeparatorChar)) continue;
            string src = File.ReadAllText(file);
            if (!src.Contains(nameof(FracturingFog.Rendering.FractalRenderHost))) continue;
            var root = CSharpSyntaxTree.ParseText(src).GetRoot();
            foreach (var ctor in root.DescendantNodes().OfType<BaseObjectCreationExpressionSyntax>())
            {
                // new FractalRenderHost(...), or a target-typed new(...) declared as one.
                var type = ctor switch
                {
                    ObjectCreationExpressionSyntax o => o.Type,
                    ImplicitObjectCreationExpressionSyntax { Parent: EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax d } } } => d.Type,
                    _ => null,
                };
                if (type is NullableTypeSyntax n) type = n.ElementType;
                string? typeName = type is QualifiedNameSyntax q ? q.Right.Identifier.Text : type?.ToString();
                if (typeName != nameof(FracturingFog.Rendering.FractalRenderHost)) continue;
                var owner = ctor.Ancestors().OfType<ClassDeclarationSyntax>()
                    .SelectMany(c => byName[c.Identifier.Text].Where(IsTestClass)).FirstOrDefault();
                if (owner != null) found.Add(owner);
                else outside.Add($"{rel}:{ctor.GetLocation().GetLineSpan().StartLinePosition.Line + 1}");
            }
        }
        return (found.Distinct().ToList(), outside);
    }

    [Fact]
    public void Every_Live_Host_Test_Class_Runs_In_A_Serial_Collection()
    {
        var serial = SerialCollections();
        // The scan's own preconditions: it reads the collections and finds the live-host classes.
        Assert.Contains(LiveRenderHostCollection.Name, serial);
        Assert.Contains(MandelbrotGpuStaticsCollection.Name, serial);
        var (live, outside) = LiveHostTestClasses();
        Assert.True(outside.Count == 0, "live hosts built outside a test class (check the classes that use them): " + string.Join(", ", outside));
        Assert.True(live.Count >= 40, $"only {live.Count} live-host test classes found");
        Assert.Contains(typeof(S1321PrecisionLabelTests), live);
        Assert.Contains(typeof(DragFrameStarvationTests), live);

        var parallel = live.Where(t => CollectionOf(t) is not { } c || !serial.Contains(c))
                           .Select(t => $"{t.Name} ({CollectionOf(t) ?? "no collection"})").OrderBy(s => s).ToList();
        Assert.True(parallel.Count == 0,
            "live-host test classes in the parallel phase (join LiveRenderHostCollection or another serial collection): "
            + string.Join(", ", parallel));
    }
}
