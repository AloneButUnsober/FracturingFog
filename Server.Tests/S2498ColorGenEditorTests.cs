// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System.Linq;

using FracturingFog.ColorGen.Parser;
using FracturingFog.Models;

using Xunit;

namespace FracturingFog.Server.Tests;

/// <summary>#2498: the ColorGen language in the code box, and the category of a theme.</summary>
public class S2498ColorGenEditorTests
{
    [Fact]
    public void The_Words_Are_Those_Of_The_Parser()
    {
        var inputs = ColorGenVocabulary.Inputs.SelectMany(g => g.Inputs).Select(i => i.Name).ToList();
        Assert.Equal(CgInputs.Scalars.Order(), inputs.Order());
        Assert.Equal(CgInputs.Constants.Keys.Order(), ColorGenVocabulary.Constants.Select(c => c.Name).Order());
        var table = DslSignatures.For(DslDialect.ColorGen);
        Assert.Equal(CgFunctions.Table.Keys.Order(), table.Values.Select(s => s.Name).Order());
        foreach (var (name, sig) in CgFunctions.Table)
        {
            Assert.Equal(sig.ArgArity, table[name].Arity - table[name].Optional);
            Assert.Equal(sig.IsVariadic, table[name].Optional > 0);
        }
        Assert.All(ColorGenVocabulary.Names.Values.Concat(table.Values.Select(s => s.Doc)), d => Assert.EndsWith(d.EndsWith('…') ? "…" : ".", d));
        foreach (var k in ColorGenVocabulary.Keywords)
            Assert.NotEqual(CgTokenKind.Ident, ColorGenLexer.Tokenize(k)[0].Kind);
        foreach (var ch in ColorGenVocabulary.Channels)
            ColorGenParser.Parse($"let v = rgb(1, 1, 1).{ch.Name}; return rgb(v, v, v);");
        // The groups say what they need: the parser's sets.
        var by = ColorGenVocabulary.Inputs.Select(g => g.Inputs.Select(i => i.Name).ToHashSet()).ToArray();
        Assert.True(by[1].SetEquals(CgInputs.OrbitScalars) && by[2].SetEquals(CgInputs.BilliardScalars) && by[3].SetEquals(CgInputs.WaveScalars)
                    && by[4].Union(by[5]).ToHashSet().SetEquals(CgInputs.OutcomeScalars));
    }

    [Fact]
    public void The_Text_Is_Coloured_And_Completed()
    {
        const string text = "// c\nlet Smooth = smooth * 2.5e-1;\nreturn hsv(Smooth, pi, rgb(1, 0, 0).r);";
        var kinds = DslTokenizer.Tokenize(text, DslDialect.ColorGen).ToLookup(t => text.Substring(t.Start, t.Length), t => t.Kind);
        Assert.Equal(DslTokenKind.Keyword, kinds["let"].Single());
        Assert.Equal(DslTokenKind.Identifier, kinds["Smooth"].First());   // names are case-sensitive
        Assert.Equal(DslTokenKind.Variable, kinds["smooth"].Single());
        Assert.Equal(DslTokenKind.Function, kinds["hsv"].Single());
        Assert.Equal(DslTokenKind.Member, kinds["r"].Single());
        Assert.Equal(DslTokenKind.Number, kinds["2.5e-1"].Single());
        Assert.DoesNotContain(kinds, k => k.Contains(DslTokenKind.Error));

        static string[] Offered(string s) => DslCompletion.Items(s, s.Length, DslDialect.ColorGen).Select(i => i.Text).ToArray();
        Assert.Contains("smoothstep", Offered("let a = smo"));
        Assert.Contains("smooth", Offered("let a = smo"));
        Assert.Contains("hue", Offered("let hue = 1; return hsv(hu"));
        Assert.Equal(["r", "g", "b"], Offered("let a = rgb(1,1,1)."));
        Assert.DoesNotContain("conj", Offered("let a = co"));
        Assert.Equal((2, "palette"), DslCompletion.SignatureAt("return palette(t, rgb(1,0,0), ", 30, DslDialect.ColorGen) is { } s ? (s.ArgIndex, s.Signature.Name) : default);
        Assert.StartsWith("palette(t, c0, c1[, …])", DslCompletion.DocFor("palette", DslDialect.ColorGen));
    }

    [Fact]
    public void The_Category_Reaches_The_Lists()
    {
        Assert.Equal("Ocean", ColorPalette.GetStaticCategory(ColorGenThemeLoader.Create("return rgb(1, 0, 0);", ColorGenThemeLoader.Options("S2498", "", null, null, " Ocean "), out _)!));
        Assert.Equal("User", ColorGenThemeLoader.Options("S2498", "", null, null).Category);
        // A file from before has no category.
        Assert.Equal("User", System.Text.Json.JsonSerializer.Deserialize<UserColorGenEntry>("""{ "Name": "x", "Source": "return rgb(1,0,0);" }""")!.Category);
    }

    [Fact]
    public void The_Strip_Shows_The_Outside()
    {
        var map = ColorGenThemeLoader.Create("return isInSet > 0.5 ? rgb(1, 0, 0) : rgb(0, t, 1);", ColorGenThemeLoader.Options("S2498", "", null, null), out _)!;
        var strip = FracturingFog.Assets.ColorMapStrip.SampleArgb(map, 16)!;
        Assert.All(strip, c => Assert.Equal(0xFF0000FFu, c & 0xFFFF00FF));
        Assert.True(strip[15] > strip[0]);
    }
}
