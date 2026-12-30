// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using FracturingFog.Models;
using Xunit;

namespace FracturingFog.Server.Tests;

/// <summary>#2220: the Math Plane scene texts for the code editor: tokens, completion, errors, layout.</summary>
public class S2220MathPlaneSceneLanguageTests
{
    private const string Sys = "\"state x y\\nparam a = 1\\nx' = a*y\\ny' = -sin(x)\\nlaunch x y\"";

    private static readonly string Scene2D = string.Join("\n",
        "v1", "point A 1 2 #E69F00", "vector v 1 0 from 0 1", "curve f explicit \"sin(x)\"", "curve g implicit \"x^2 + y^2 - 1\"",
        "region R \"x > 0\"", "trajectory h henonheiles 0.1 0.2 section", "trajectory p henonheiles 0.1 0.2", "map \"z^2 + c\"");

    private static readonly string Scene3D = string.Join("\n",
        "v1", "point A 1 2 3", "vector v 1 0 0", "surface S explicit \"x*y\"", "fractal F Mandelbulb", "orbit o Mandelbulb 0.1 0.2 0.3", "curve k \"t\" \"t\" \"t\" 0 1");

    private static List<(string Text, DslTokenKind Kind)> Tokens(string text, bool d3)
        => MathPlaneSceneLanguage.Tokenize(text, d3).Select(t => (text.Substring(t.Start, t.Length), t.Kind)).ToList();

    private static MathPlaneSceneLanguage.FamilyKeys Families => type => FamilyParamKeys.Of(type, (t, p) => RegionFractalParams.CommandKeyValues(t, p));

    /// <summary>What completion offers at the bar in <paramref name="line"/>, a line added to a scene.</summary>
    private static string[] At(string line, bool d3, string? scene = null)
    {
        string text = (scene ?? (d3 ? Scene3D : Scene2D)) + "\n" + line;
        int caret = text.IndexOf('|', text.LastIndexOf('\n'));
        text = text.Remove(caret, 1);
        return MathPlaneSceneLanguage.Complete(text, caret, d3, Families)?.Items.Select(i => i.Text).ToArray() ?? Array.Empty<string>();
    }

    private static IEnumerable<(string Text, bool D3)> Presets()
        => MathPlanePresets.All.Select(p => (p.Scene, false)).Concat(MathPlane3DPresets.All.Select(p => (p.Scene, true)));

    // ── The words are the parsers' words ──

    private static string[] ListIn(string message)
    {
        var m = Regex.Match(message, @"expected ([^)]*)\)");
        Assert.True(m.Success, message);
        return Regex.Split(m.Groups[1].Value, @", | or ").OrderBy(x => x, StringComparer.Ordinal).ToArray();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Statements_And_Actions_Are_The_Ones_The_Parser_Takes(bool d3)
    {
        string[] Sorted(IReadOnlyList<MathPlaneSceneWord> w) => w.Select(x => x.Text).OrderBy(x => x, StringComparer.Ordinal).ToArray();
        Assert.Equal(ListIn(MathPlaneSceneLanguage.Check("nosuch 1", d3)!.Message), Sorted(MathPlaneSceneLanguage.Statements(d3)));
        Assert.Equal(ListIn(MathPlaneSceneLanguage.Check("step 1 nosuch", d3)!.Message), Sorted(MathPlaneSceneLanguage.Actions(d3)));
        foreach (var w in MathPlaneSceneLanguage.Statements(d3))
            Assert.DoesNotContain("unknown statement", MathPlaneSceneLanguage.Check(w.Text, d3)?.Message ?? "");
        foreach (var w in MathPlaneSceneLanguage.Actions(d3))
            Assert.DoesNotMatch("unknown action|2D", MathPlaneSceneLanguage.Check("step 1 " + w.Text, d3)?.Message ?? "");
        foreach (var e in MathPlaneSceneLanguage.Eases)
            Assert.Null(MathPlaneSceneLanguage.Check($"step 1 ease {e.Text} wait", d3));
    }

    [Theory]
    [InlineData(MathPlaneUserUse.Path2D)]
    [InlineData(MathPlaneUserUse.Path3D)]
    [InlineData(MathPlaneUserUse.Flow)]
    [InlineData(MathPlaneUserUse.Cloud)]
    public void Every_Offered_System_Key_Is_Known(MathPlaneUserUse use)
    {
        Assert.True(MathPlaneUserSystem.TryUnquote(Sys, out var text, out _));
        var sys = MathPlaneUserSystem.Parse(text, out _)!;
        string head = use switch
        {
            MathPlaneUserUse.Path2D => $"trajectory q user {Sys} 0 0", MathPlaneUserUse.Path3D => $"orbit3 q user {Sys} 0 0",
            MathPlaneUserUse.Flow => $"flow q {Sys}", _ => $"cloud q {Sys} 0 0",
        };
        bool d3 = use == MathPlaneUserUse.Path3D;
        var keys = MathPlaneUserSystem.KeyNames(sys, use).Select(k => k.Key).ToArray();
        Assert.Contains("a", keys);
        foreach (var k in keys)
            Assert.DoesNotContain("unknown key", MathPlaneSceneLanguage.Check($"{head} {k}=1", d3)?.Message ?? "");
        Assert.Contains("a=", At(head + " |", d3));
        // The parser's own list has no key the completion leaves out.
        string list = MathPlaneSceneLanguage.Check($"{head} nosuch=1", d3)!.Message;
        foreach (var k in Regex.Match(list, @"\) or (.*)\)$").Groups[1].Value.Split(", ")) Assert.Contains(k, keys);
    }

    // ── Every preset scene ──

    [Fact]
    public void Presets_Have_Tokens_For_Everything_And_No_Error_Colour()
    {
        int scenes = 0, words = 0;
        foreach (var (text, d3) in Presets())
        {
            scenes++;
            Assert.Null(MathPlaneSceneLanguage.Check(text, d3));
            var covered = new bool[text.Length];
            int last = 0;
            foreach (var t in MathPlaneSceneLanguage.Tokenize(text, d3))
            {
                Assert.True(t.Start >= last, "tokens overlap in " + text);
                last = t.End;
                words++;
                Assert.True(t.Kind != DslTokenKind.Error, $"error colour on '{text.Substring(t.Start, t.Length)}' in {text}");
                for (int i = t.Start; i < t.End; i++) covered[i] = true;
            }
            bool quoted = false;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '"') quoted = !quoted;
                bool free = char.IsWhiteSpace(text[i]) || (!quoted && text[i] == ';') || (quoted && i > 0 && (text[i] == '\\' || text[i - 1] == '\\'));
                Assert.True(covered[i] || free, $"no token at {i} '{text[i]}' in {text}");
            }
        }
        Assert.True(scenes > 20 && words > 500, $"{scenes} scenes, {words} tokens");
    }

    /// <summary>Completion offers every keyword-like word of the presets at the place it stands.</summary>
    [Fact]
    public void Completion_Offers_The_Words_The_Presets_Use()
    {
        int asked = 0;
        foreach (var (text, d3) in Presets())
            foreach (var t in MathPlaneSceneLanguage.Tokenize(text, d3))
            {
                string word = text.Substring(t.Start, t.Length);
                bool quoted = text[..t.Start].Count(c => c == '"') % 2 == 1;
                if (quoted || t.Kind is not (DslTokenKind.Identifier or DslTokenKind.Keyword or DslTokenKind.Function or DslTokenKind.Type)) continue;
                if (t.Start > 0 && text[t.Start - 1] == '=') continue;   // a value
                int stmt = text.LastIndexOfAny(new[] { ';', '\n' }, t.Start) + 1;
                if (text[stmt..t.Start].Split(' ', StringSplitOptions.RemoveEmptyEntries).Length == 1 && t.Kind == DslTokenKind.Identifier
                    && !text[stmt..t.Start].TrimStart().StartsWith("with")) continue;   // a new name
                if (word.StartsWith("fixed:") || word.StartsWith("sci:")) continue;
                asked++;
                var c = MathPlaneSceneLanguage.Complete(text, t.Start + 1, d3, Families);
                Assert.True(c != null && c.Items.Any(i => i.Text.Equals(word, StringComparison.OrdinalIgnoreCase)), $"'{word}' at {t.Start} is not offered in {text}");
            }
        Assert.True(asked > 200, asked + " words");
    }

    // ── Token classes ──

    [Fact]
    public void Tokens_2D()
    {
        var t = Tokens("v1; vector t 1 -2.5 from 0 1 #E69F00 hidden; curve f explicit \"sin(x) + q\" #12; step 1 ease in show t; with move t 1 2; trajectory h henonheiles 0 0 E=0.1; step 2 caption \"a; b\"", false);
        DslTokenKind Kind(string w, int nth = 0) => t.Where(x => x.Text == w).ElementAt(nth).Kind;
        Assert.Equal(DslTokenKind.Comment, Kind("v1"));
        Assert.Equal(DslTokenKind.Keyword, Kind("vector"));
        Assert.Equal(DslTokenKind.Identifier, Kind("t"));          // a name that reads like an action
        Assert.Equal(DslTokenKind.Number, Kind("-2.5"));
        Assert.Equal(DslTokenKind.Type, Kind("from"));
        Assert.Equal(DslTokenKind.Color, Kind("#E69F00"));
        Assert.Equal(DslTokenKind.Error, Kind("#12"));
        Assert.Equal(DslTokenKind.Type, Kind("explicit"));
        Assert.Equal(DslTokenKind.Function, Kind("sin"));
        Assert.Equal(DslTokenKind.Variable, Kind("x"));
        Assert.Equal(DslTokenKind.Identifier, Kind("q"));
        Assert.Equal(DslTokenKind.Keyword, Kind("step"));
        Assert.Equal(DslTokenKind.Type, Kind("in"));
        Assert.Equal(DslTokenKind.Function, Kind("show"));
        Assert.Equal(DslTokenKind.Function, Kind("move"));
        Assert.Equal(DslTokenKind.Type, Kind("henonheiles"));
        Assert.Equal(DslTokenKind.Member, Kind("E"));
        Assert.Equal(DslTokenKind.String, Kind("\"a; b\""));
    }

    [Fact]
    public void Tokens_3D()
    {
        var t = Tokens("grid xy yz; fractal F Mandelbulb BulbPower=8 #11223344 mesh 32; surface S parametric \"cos(u)\" \"x\" \"v\" 0 1 0 1; step 1 matrix 1 0 0 0 1 0 0 0 1", true);
        DslTokenKind Kind(string w, int nth = 0) => t.Where(x => x.Text == w).ElementAt(nth).Kind;
        Assert.Equal(DslTokenKind.Type, Kind("xy"));
        Assert.Equal(DslTokenKind.Keyword, Kind("fractal"));
        Assert.Equal(DslTokenKind.Type, Kind("Mandelbulb"));
        Assert.Equal(DslTokenKind.Member, Kind("BulbPower"));
        Assert.Equal(DslTokenKind.Color, Kind("#11223344"));
        Assert.Equal(DslTokenKind.Type, Kind("mesh"));
        Assert.Equal(DslTokenKind.Variable, Kind("u"));
        Assert.Equal(DslTokenKind.Identifier, Kind("x"));          // a parametric surface reads u and v
        Assert.Equal(DslTokenKind.Function, Kind("matrix"));
        Assert.Equal(DslTokenKind.Error, Tokens("point A 1 1 #11223344", false).Last().Kind);   // no alpha in 2D
    }

    // ── Completion ──

    [Fact]
    public void Completion_By_Place()
    {
        Assert.Equal(new[] { "point", "polyline", "phase", "probe" }.Order(), At("p|", false).Order());
        Assert.Equal(new[] { "point", "polyline" }, At("p|", true));
        Assert.Empty(At("point |", false));                       // a new name
        Assert.Empty(At("point B |", false));                     // a number
        Assert.Contains("hidden", At("point B 1 2 |", false));
        Assert.DoesNotContain("from", At("point B 1 2 |", false));
        Assert.Contains("from", At("vector B 1 2 |", false));
        Assert.DoesNotContain("from", At("vector B 1 2 |", true)); // z is still missing
        Assert.Empty(At("step |", false));                         // seconds come first
        Assert.Contains("show", At("step 1 |", false));
        Assert.Contains("ease", At("step 1 |", false));
        Assert.DoesNotContain("ease", At("step 1 ease in |", false));
        Assert.Equal(new[] { "none", "in", "out", "inout" }, At("step 1 ease |", false));
        Assert.Contains("show", At("with |", false));
        Assert.Contains("phase", At("step 1 |", false));
        Assert.DoesNotContain("phase", At("step 1 |", true));
        Assert.Contains("fixed:3", At("labels f|", false));
        Assert.Equal(new[] { "xz" }, At("grid xy yz |", true));
        Assert.Contains("mesh", At("surface T explicit \"x\" |", true));
        Assert.Empty(At("step 1 caption \"sh|\"", false));
        Assert.Equal(7, At("point B 1 2 #|", false).Length);
        Assert.Empty(At("fractal G Mandelbulb mesh |", true));
    }

    [Fact]
    public void Names_Follow_What_The_Action_Can_Do()
    {
        Assert.Equal(new[] { "A", "v", "f", "g", "R", "h", "p" }, At("step 1 show |", false));
        Assert.Equal(new[] { "A", "f", "g", "R", "h", "p" }, At("step 1 show v |", false));
        Assert.Equal(new[] { "A", "v", "p" }, At("step 1 move |", false));            // h launches from a section
        Assert.Equal(new[] { "v", "f", "h", "p" }, At("step 1 ease in draw |", false));
        Assert.Equal(new[] { "A", "v", "S", "F", "o", "k" }, At("with 2 hide |", true));
        Assert.Equal(new[] { "A", "v" }, At("step 1 move |", true));
        Assert.Equal(new[] { "v", "o", "k" }, At("step 1 draw |", true));
        Assert.Empty(At("step 1 move A |", true));
        // Every offered name passes the parser, every other one is refused.
        foreach (bool d3 in new[] { false, true })
            foreach (string action in new[] { "move", "draw" })
            {
                var offered = At($"step 1 {action} |", d3);
                foreach (var o in MathPlaneSceneLanguage.ObjectsIn(d3 ? Scene3D : Scene2D, d3))
                {
                    string step = action == "draw" ? $"step 1 draw {o.Name}" : $"step 1 move {o.Name} 1 2" + (d3 ? " 3" : "");
                    Assert.Equal(offered.Contains(o.Name), MathPlaneSceneLanguage.Check((d3 ? Scene3D : Scene2D) + "\n" + step, d3) == null);
                }
            }
        // An unfinished line does not hide the other objects.
        Assert.Contains("A", At("step 1 show |", false, "point A 1 2\npoint B 1\n"));
    }

    [Fact]
    public void Types_Keys_And_Values()
    {
        Assert.Equal(MathPlane3DScene.FractalTypes.Select(t => t.ToString()), At("fractal G |", true));
        Assert.Equal(MathPlane3DScene.OrbitTypes.Select(t => t.ToString()), At("orbit G |", true));
        var keys = At("fractal G Mandelbulb |", true);
        Assert.Contains("BulbPower=", keys);
        Assert.DoesNotContain(keys, k => k.StartsWith("Cam3D"));
        Assert.DoesNotContain("BulbPower=", At("fractal G Mandelbulb BulbPower=8 |", true));
        Assert.Contains("BulbPower=", At("orbit G Mandelbulb 0 0 0 steps 9 |", true));
        Assert.Contains("steps", At("orbit G Mandelbulb 0 0 0 |", true));
        Assert.Equal(MathPlane3DScene.VariantOf(FractalType.Kifs)!.Names, At("fractal G Kifs KifsFold=|", true));
        Assert.Equal(new[] { "fate" }, At($"cloud G {Sys} 0 0 tint=f|", false));
        Assert.Equal(new[] { "tangential", "radial", "section" }, At("trajectory G henonheiles 0 0 |", false)[..3]);
        Assert.Contains("E=", At("trajectory G henonheiles 0 0 radial |", false));
    }

    /// <summary>The keys of every fractal and orbit type: complete enough to hold what the region
    /// snapshot writes, and each one readable back.</summary>
    [Fact]
    public void Family_Keys_Are_The_Region_Snapshots()
    {
        var all = MathPlane3DScene.FractalTypes.Concat(MathPlane3DScene.PathTypes).ToArray();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        foreach (var type in all)
        {
            var keys = Families(type);
            Assert.True(keys.Count > 3, $"{type}: {keys.Count} keys");
            Assert.All(keys, k => Assert.NotNull(typeof(RegionFractalParams).GetProperty(k.Key)));
        }
        Assert.True(clock.Elapsed.TotalSeconds < 0.5 * all.Length, $"{clock.Elapsed.TotalMilliseconds / all.Length:0} ms a type");
        Assert.Contains(Families(FractalType.Mandelbulb), k => k.Key == "BulbPower" && k.Value == "8");
        Assert.Contains(Families(FractalType.Kifs), k => k.Key == "KifsFold");
        Assert.Contains(Families(FractalType.BlackHoleShadow), k => k.Key.StartsWith("BlackHole"));
    }

    [Fact]
    public void Inside_Quotes_It_Is_The_Expression_Language()
    {
        Assert.Contains("sin", At("curve q explicit \"s|", false));
        Assert.Equal(new[] { "theta" }, At("curve q polar \"thet|\"", false));
        Assert.DoesNotContain("n", At("curve q explicit \"n|\"", false));      // the iteration number is not an input here
        Assert.Contains("u", At("surface q parametric \"u|\"", true));
        Assert.Contains("launch", At("flow q \"state x y\\nlau|\"", false));   // \n is a line break
        string text = "curve q explicit \"atan2(x, \"";
        var sig = MathPlaneSceneLanguage.SignatureAt(text, text.Length - 1, false);
        Assert.Equal(("atan2", 1), (sig?.Signature.Name, sig?.ArgIndex));
        Assert.Null(MathPlaneSceneLanguage.SignatureAt(text, 5, false));
    }

    [Fact]
    public void Hover_Text()
    {
        string text = "curve f explicit \"sin(x)\"; step 1 show f; fractal";
        string? Doc(string w) => MathPlaneSceneLanguage.DocAt(text, text.IndexOf(w, StringComparison.Ordinal), false);
        Assert.StartsWith("curve NAME", Doc("curve"));
        Assert.StartsWith("sin", Doc("sin"));
        Assert.Contains("input", Doc("x)"));
        Assert.StartsWith("show NAME", Doc("show"));
        Assert.Null(Doc("fractal"));                                          // not a 2D word
        Assert.Contains("default 8", MathPlaneSceneLanguage.DocAt("fractal F Mandelbulb BulbPower=3", 25, true, Families));
    }

    // ── Errors and layout ──

    [Theory]
    [InlineData("point A 1 1\npoint A 2 2", false, "A", 2)]                       // the second A
    [InlineData("point A 1\nvector v 1 0", false, "1", 1)]
    [InlineData("vector v 1 0; curve f explicit \"sin(\" 0 1", false, "\"sin(\"", 1)]
    [InlineData("vector v 1 0\nstep 1 draw nosuch", false, "step 1 draw nosuch", 2)]
    [InlineData("vector v 1 0 0\nstep 1 spin v", true, "spin", 2)]
    [InlineData("point A 1 1 1\n\nfractal F Nosuch", true, "Nosuch", 3)]
    public void The_Mark_Covers_What_Is_Wrong(string text, bool d3, string marked, int line)
    {
        var e = MathPlaneSceneLanguage.Check(text, d3)!;
        var span = MathPlaneSceneLanguage.ErrorSpan(text, e)!.Value;
        Assert.Equal(marked, text.Substring(span.Start, span.Length));
        Assert.StartsWith($"Line {line}, ", MathPlaneSceneLanguage.Describe(text, e));
        Assert.EndsWith(e.Message, MathPlaneSceneLanguage.Describe(text, e));
    }

    [Fact]
    public void Lines_And_Stored_Form_Are_The_Same_Scene()
    {
        foreach (var (text, d3) in Presets())
        {
            string lines = MathPlaneSceneLanguage.ToLines(text), stored = MathPlaneSceneLanguage.ToStored(lines);
            Assert.Equal(MathPlaneSceneLanguage.ToStored(text), stored);
            if (d3)
            {
                Assert.True(MathPlane3DScene.TryParse(text, out var a, out _) && MathPlane3DScene.TryParse(lines, out var b, out _) && MathPlane3DScene.TryParse(stored, out var c, out _) && a.Equals(b) && a.Equals(c));
            }
            else
                Assert.True(MathPlaneScene.TryParse(text, out var a, out _) && MathPlaneScene.TryParse(lines, out var b, out _) && MathPlaneScene.TryParse(stored, out var c, out _) && a.Equals(b) && a.Equals(c));
        }
        // What the scene writes itself is already the stored form.
        Assert.Equal(MathPlaneScene.DefaultText, MathPlaneSceneLanguage.ToStored(MathPlaneSceneLanguage.ToLines(MathPlaneScene.DefaultText)));
        Assert.Equal("map \"z; z\"; point A 1 2", MathPlaneSceneLanguage.ToStored("map \"z; z\"\r\n\r\n point A 1 2 ;"));
    }

    [Fact]
    public void Steps_Are_In_The_Order_Of_The_Steps_List()
    {
        foreach (var (text, d3) in Presets())
        {
            IReadOnlyList<MathPlaneStep> steps;
            if (d3) { MathPlane3DScene.TryParse(text, out var s, out _); steps = s.Steps; } else { MathPlaneScene.TryParse(text, out var s, out _); steps = s.Steps; }
            var timed = MathPlaneScript.Layout(steps, out _);
            var places = MathPlaneSceneLanguage.StepsIn(text);
            Assert.Equal(timed.Select(t => t.Step.With), places.Select(p => p.With));
        }
        Assert.Equal((13, 13, false), MathPlaneSceneLanguage.StepsIn("vector v 1 0;step 1 show v\nwith wait")[0]);
    }

    /// <summary>Whatever is typed, the editor gets an answer.</summary>
    [Fact]
    public void Half_Typed_Text_Never_Throws()
    {
        foreach (var (text, d3) in new[] { (Scene2D + $"\nflow w {Sys} density=9 hidden\nstep 1 ease in move A 1 2\nwith show v f", false), (Scene3D + "\nfractal K Kifs KifsFold=Tetrahedral mesh 9\nstep 1 caption \"x\"", true) })
            for (int n = 0; n <= text.Length; n++)
            {
                string part = text[..n];
                MathPlaneSceneLanguage.Tokenize(part, d3);
                MathPlaneSceneLanguage.Complete(part, n, d3, Families);
                MathPlaneSceneLanguage.SignatureAt(part, n, d3);
                MathPlaneSceneLanguage.DocAt(part, n - 1, d3, Families);
                if (MathPlaneSceneLanguage.Check(part, d3) is { } e)
                {
                    var s = MathPlaneSceneLanguage.ErrorSpan(part, e)!.Value;
                    Assert.InRange(s.Start + s.Length, 1, part.Length);
                }
            }
    }
}
