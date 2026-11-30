// #2125 — the Speed=Slow tags agree with the measured list (SlowTests.txt, written by
// Tools/TestSpeed/slow_tests.py from a one-test-at-a-time trx run). Nothing here times a test,
// so the check can't flake: it only compares the tags in the assembly with the list.
//   - every listed test exists (a renamed or deleted test must leave the list);
//   - every listed test carries the trait (on the method, its declaring class or the test class);
//   - every tagged test is listed (a tag is never added by hand without a measurement).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S2125TestSpeedTagTests
{
    private static HashSet<string> Listed()
    {
        var asm = typeof(S2125TestSpeedTagTests).Assembly;
        using var s = asm.GetManifestResourceStream("FracturingFog.Server.Tests.SlowTests.txt")
            ?? throw new InvalidOperationException("SlowTests.txt is not embedded in the test assembly");
        using var r = new StreamReader(s);
        var set = new HashSet<string>(StringComparer.Ordinal);
        string? line;
        while ((line = r.ReadLine()) != null)
        {
            line = line.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            set.Add(line);
        }
        return set;
    }

    private static bool IsSlowTrait(CustomAttributeData a) =>
        a.AttributeType == typeof(TraitAttribute)
        && a.ConstructorArguments.Count == 2
        && (string?)a.ConstructorArguments[0].Value == TestSpeed.Name
        && (string?)a.ConstructorArguments[1].Value == TestSpeed.Slow;

    private static bool IsTest(MethodInfo m) =>
        m.GetCustomAttributesData().Any(a => typeof(FactAttribute).IsAssignableFrom(a.AttributeType));

    // Test name as the list (and a trx) writes it: the test class's full name, nested classes
    // with '+', then the method.
    private static IEnumerable<(string Name, bool Tagged)> Tests()
    {
        foreach (var t in typeof(S2125TestSpeedTagTests).Assembly.GetTypes())
        {
            if (!t.IsClass || t.IsAbstract) continue;
            bool classTagged = t.GetCustomAttributesData().Any(IsSlowTrait);
            foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            {
                if (!IsTest(m)) continue;
                bool tagged = classTagged
                    || m.GetCustomAttributesData().Any(IsSlowTrait)
                    || (m.DeclaringType != null && m.DeclaringType.GetCustomAttributesData().Any(IsSlowTrait));
                yield return ($"{t.FullName}.{m.Name}", tagged);
            }
        }
    }

    [Fact]
    public void The_Slow_Tags_Match_The_Measured_List()
    {
        var listed = Listed();
        var tests = Tests().GroupBy(x => x.Name).ToDictionary(g => g.Key, g => g.Any(x => x.Tagged), StringComparer.Ordinal);
        var missing = listed.Where(n => !tests.ContainsKey(n)).OrderBy(n => n, StringComparer.Ordinal).ToList();
        var untagged = listed.Where(n => tests.TryGetValue(n, out bool tg) && !tg).OrderBy(n => n, StringComparer.Ordinal).ToList();
        var unlisted = tests.Where(kv => kv.Value && !listed.Contains(kv.Key)).Select(kv => kv.Key).OrderBy(n => n, StringComparer.Ordinal).ToList();
        Assert.True(missing.Count == 0 && untagged.Count == 0 && unlisted.Count == 0,
            "Speed=Slow tags and SlowTests.txt disagree (refresh both with Tools/TestSpeed/slow_tests.py):\n"
            + (missing.Count > 0 ? "listed but no such test:\n  " + string.Join("\n  ", missing) + "\n" : "")
            + (untagged.Count > 0 ? "listed but not tagged:\n  " + string.Join("\n  ", untagged) + "\n" : "")
            + (unlisted.Count > 0 ? "tagged but not listed:\n  " + string.Join("\n  ", unlisted) + "\n" : ""));
    }

    [Fact]
    public void The_List_Is_Not_Empty_And_Has_No_Duplicates()
    {
        var asm = typeof(S2125TestSpeedTagTests).Assembly;
        using var s = asm.GetManifestResourceStream("FracturingFog.Server.Tests.SlowTests.txt")!;
        var lines = new StreamReader(s).ReadToEnd().Split('\n').Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith('#')).ToList();
        Assert.NotEmpty(lines);
        Assert.Equal(lines.Count, lines.Distinct(StringComparer.Ordinal).Count());
    }
}
