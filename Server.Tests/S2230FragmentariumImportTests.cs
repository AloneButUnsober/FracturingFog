// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

using FracturingFog.Batch;
using FracturingFog.Calculators;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.Rendering.Lighting;
using FracturingFog.UI.Avalonia.ViewModels;
using Xunit;

namespace FracturingFog.Server.Tests;

/// <summary>#2230 — a Fragmentarium script's controls and presets on a User Bulb. The scripts here
/// are our own. The checks are the format's formulas written out again: the rays of its camera, its
/// hit distance, fog and light, against what FF's own renderer code makes of the imported values;
/// and that no value of the script or preset goes unreported.</summary>
[Collection(FractalRegionLibraryCollection.Name)]
public sealed class S2230FragmentariumImportTests
{
    private const string Script = """
        #info A test script: https://example.org/a//b
        #define providesColor
        #include "DE-Raytracer.frag"
        #include "MathUtils.frag"
        /* uniform float Hidden; slider[0,1,2]
        uniform float InBlock; slider[0,1,2]
           still a comment */
        #group Shape
        uniform float Scale; slider[-5.00,2,4.00]
        uniform int Iterations;  slider[0,13,300] Locked
        // uniform float AlsoHidden; slider[0,1,2]
        uniform vec3 Offset; slider[(-1,-2,-3),(0.1,0.2,0.3),(1,2,3)]  // a remark
        uniform vec2 Shift; slider[(0,0),(0.25,0.5),(1,1)] NotLockable
        #group Look
        uniform bool Julia; checkbox[true]
        uniform vec3 Tint; color[0.1,0.2,0.3]
        uniform vec4 Mist; color[0.0,0.7,2.0,1.0,0.5,0.25]
        uniform vec3 Axis; slider[(0,0,0),(0,1,0),(0,0,0)]
        #group Shape
        uniform float z; slider[0, 0.5 , 1]
        uniform float time;
        uniform float Broken; slider[0,1]
        float DE(vec3 p) { return length(p) - Scale; }
        #preset First
        FOV = 0.5
        Eye = 1,2,3
        Scale = 3
        #endpreset
        #preset default view
        FOV = 0.62
        Eye = 3.0,-1.0, 2.0
        Target = 0.5,0.25,-0.5 NotLocked
        Up = 0.1,0.3,0.9
        # a remark
        Detail = -3
        FudgeFactor = 0.7
        MaxRaySteps = 200
        Scale = -1.5
        Iterations = 9 Locked
        Offset = 0.5,0.6,9
        Julia = False
        Mist = 0.2,0.3,0.4,1.5
        Fog = 0.6
        SpotLight = 1,0.5,0,0.8
        SpotLightDir = 0.4,-0.6
        CamLight = 0.2,0.4,0.6,1.5
        AO = 0,0,0,0.9
        Specular = 0
        HardShadow = 1
        ShadowSoft = 3 // remark
        BackgroundColor = 0,0.5,1
        Glow = 1,1,1,0.3
        BaseColor = 1,1,1
        SomethingNew = 4
        #endpreset
        """;

    private static FragmentariumFile Parse(string text)
    {
        Assert.True(FragmentariumFile.TryParse(text, out var f, out string? err), err);
        return f!;
    }

    private static (FractalParameters P, FragImportReport R) Import(string text, string? preset = null, FractalParameters? onto = null)
    {
        var p = onto ?? new FractalParameters();
        Assert.True(FragmentariumImport.TryApply(Parse(text), preset, p, out var r, out string? err, translate: false), err);   // the distance function: S2231
        return (p, r!);
    }

    // ── the file ──────────────────────────────────────────────────────────

    [Fact]
    public void Reads_Every_Kind_Of_Control_With_Its_Group_Range_And_Default()
    {
        var f = Parse(Script);
        string Show(string n) => f.Uniform(n) is { } u
            ? $"{u.Kind} {u.Group} [{string.Join(",", u.Min)}] [{string.Join(",", u.Default)}] [{string.Join(",", u.Max)}]" : "none";
        Assert.Equal("Float Shape [-5] [2] [4]", Show("Scale"));
        Assert.Equal("Int Shape [0] [13] [300]", Show("Iterations"));
        Assert.Equal("Vec3 Shape [-1,-2,-3] [0.1,0.2,0.3] [1,2,3]", Show("Offset"));
        Assert.Equal("Vec2 Shape [0,0] [0.25,0.5] [1,1]", Show("Shift"));
        Assert.Equal("Bool Look [0] [1] [1]", Show("Julia"));
        Assert.Equal("Color3 Look [0,0,0] [0.1,0.2,0.3] [1,1,1]", Show("Tint"));
        // Declared as strength (min, default, max) then colour; kept as colour then strength.
        Assert.Equal("Color4 Look [0,0,0,0] [1,0.5,0.25,0.7] [1,1,1,2]", Show("Mist"));
        Assert.Equal("Float Shape [0] [0.5] [1]", Show("z"));
        foreach (string n in new[] { "Hidden", "InBlock", "AlsoHidden", "time", "Broken" }) Assert.Null(f.Uniform(n));
        Assert.Contains(f.Warnings, w => w.StartsWith("time"));
        Assert.Contains(f.Warnings, w => w.StartsWith("Broken"));
        Assert.Equal(new[] { "DE-Raytracer.frag", "MathUtils.frag" }, f.Includes);
        Assert.Equal("A test script: https://example.org/a//b", Assert.Single(f.Info));
        Assert.Equal("providesColor", Assert.Single(f.Defines));
    }

    [Fact]
    public void Reads_Presets_And_Picks_The_One_Named_Default()
    {
        var f = Parse(Script);
        Assert.Equal(new[] { "First", "default view" }, f.Presets.Select(p => p.Name));
        Assert.Equal("default view", f.DefaultPreset!.Name);
        var v = f.DefaultPreset.Values;
        Assert.Equal("0.5,0.25,-0.5", v["Target"]);   // the lock word is gone
        Assert.Equal("9", v["Iterations"]);
        Assert.Equal("3", v["ShadowSoft"]);           // and the remark
        Assert.Equal("First", Parse(Script.Replace("default view", "Other")).DefaultPreset!.Name);
        Assert.Same(f.Presets[0], f.Preset("FIRST"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("void main() { gl_FragColor = vec4(1.0); }")]
    [InlineData("{ \"Name\": \"not a script\" }")]
    [InlineData("uniform float a, b; slider[0,1,2]")]
    public void Refuses_Text_Without_Controls_Or_Presets(string text)
    {
        Assert.False(FragmentariumFile.TryParse(text, out var f, out string? err));
        Assert.Null(f);
        Assert.Contains("no Fragmentarium controls", err);
    }

    [Fact]
    public void An_Unclosed_Preset_A_Repeated_Name_And_Bad_Numbers_Are_Kept_Or_Reported()
    {
        var f = Parse("#preset A\nx = 1\n#endpreset\n#preset A\nx = 2\nno value here\ny = NaN");
        Assert.Equal(new[] { "A", "A (2)" }, f.Presets.Select(p => p.Name));
        Assert.Equal("2", f.Presets[1].Values["x"]);
        Assert.Equal(2, f.Warnings.Count);
        foreach (string bad in new[] { "NaN", "Infinity", "1e999", "", "1,2", "one" })
            Assert.Null(FragmentariumFile.ParseValue(FragUniformKind.Float, bad));
        Assert.Null(FragmentariumFile.ParseValue(FragUniformKind.Vec3, "1,2"));
    }

    [Fact]
    public void Cut_Or_Damaged_Files_Never_Throw()
    {
        var rng = new Random(2230);
        byte[] whole = Encoding.UTF8.GetBytes(Script);
        for (int i = 0; i < 1500; i++)
        {
            byte[] b = whole[..rng.Next(whole.Length)];
            for (int k = rng.Next(12); k > 0 && b.Length > 0; k--) b[rng.Next(b.Length)] = (byte)rng.Next(256);
            if (!FragmentariumFile.TryParse(FracturingFog.Abstractions.ImportedJson.DecodeBytes(b), out var f, out _)) continue;
            foreach (string? name in f!.Presets.Select(q => (string?)q.Name).Append(null))
            {
                var p = new FractalParameters();
                Assert.True(FragmentariumImport.TryApply(f, name, p, out _, out _, translate: false));
                foreach (double v in new[] { p.UserBulbCameraDistance, p.UserBulbCameraTheta, p.UserBulbCameraPhi, p.CameraRoll, p.UserBulbFovDegrees,
                                             p.UserBulbEpsilon, p.CameraDetailDistance, p.Lighting.FogDensity, p.Lighting.Roughness, p.Lighting.Light1.Theta })
                    Assert.True(double.IsFinite(v));
            }
        }
    }

    [Fact]
    public void A_File_Is_Read_In_Any_Encoding_And_A_Huge_One_Is_Refused()
    {
        string path = Path.Combine(Path.GetTempPath(), "ff2230-" + Guid.NewGuid().ToString("N") + ".frag");
        try
        {
            File.WriteAllText(path, Script.Replace("\n", "\r\n"), Encoding.Unicode);
            Assert.True(FragmentariumFile.TryReadFile(path, out var f, out string? err), err);
            Assert.Equal(2, f!.Presets.Count);
            File.WriteAllBytes(path, new byte[FragmentariumFile.MaxBytes + 1]);
            Assert.False(FragmentariumFile.TryReadFile(path, out _, out err));
            Assert.Contains("MB", err);
        }
        finally { File.Delete(path); }
        Assert.False(FragmentariumFile.TryReadFile(path, out _, out string? gone));
        Assert.Contains("can't read", gone);
    }

    // ── the camera ────────────────────────────────────────────────────────

    /// <summary>The ray of Fragmentarium's 3D.frag through (x, y), y up and in -1..1 over the height.</summary>
    private static double[] FragRay(double[] eye, double[] target, double[] up, double fov, double x, double y)
    {
        static double Dot(double[] a, double[] b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
        static double[] Unit(double[] a) { double l = Math.Sqrt(Dot(a, a)); return new[] { a[0] / l, a[1] / l, a[2] / l }; }
        var dir = Unit(new[] { target[0] - eye[0], target[1] - eye[1], target[2] - eye[2] });
        double k = Dot(dir, up);
        var u = Unit(new[] { up[0] - k * dir[0], up[1] - k * dir[1], up[2] - k * dir[2] });
        var r = Unit(new[] { dir[1] * u[2] - dir[2] * u[1], dir[2] * u[0] - dir[0] * u[2], dir[0] * u[1] - dir[1] * u[0] });
        return Unit(new[] { dir[0] + fov * (x * r[0] + y * u[0]), dir[1] + fov * (x * r[1] + y * u[1]), dir[2] + fov * (x * r[2] + y * u[2]) });
    }

    private static Raymarch3DCamera RenderCamera(FractalParameters p, int w = 24, int h = 16)
    {
        p.UserBulbSource = "z^2 + c";
        p.UserBulbMaxSteps = 16;
        p.UserBulbIterations = 2;
        var calc = new UserBulbCalculator(w, h) { FractalParameters = p, ColorMap = ColorPalette.BuiltIns[39], CenterX = 0, CenterY = 0, Zoom = 1 };
        calc.Calculate();
        return ((IRaymarch3DCameraSource)calc).LastCamera!.Value;
    }

    private static string V3(double[] v) => string.Join(",", v.Select(x => x.ToString("R", System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public void The_Renderer_Casts_The_Rays_Of_The_Imported_Camera()
    {
        var rng = new Random(77);
        double[] R3(double s) => new[] { s * (rng.NextDouble() * 2 - 1), s * (rng.NextDouble() * 2 - 1), s * (rng.NextDouble() * 2 - 1) };
        var cases = new List<(double[] Eye, double[] Target, double[] Up, double Fov, double Tol)>
        {
            (new[] { 0.0, 0, -10 }, new double[3], new[] { 0.0, 1, 0 }, 0.4, 1e-9),    // the stock view
            (new[] { 0.0, 0, 5 }, new double[3], new[] { 0.0, -1, 0 }, 0.4, 1e-9),     // upside down
            (new[] { 0.0, 4, 0 }, new double[3], new[] { 0.0, 0, 1 }, 0.4, 3e-4),      // straight down: the pole margin
            (new[] { 1.0, -4, 2 }, new[] { 1.0, 0, 2 }, new[] { 1.0, 0, 0 }, 0.4, 3e-4),   // straight up
            (new[] { 2.0, 1, 0 }, new double[3], new[] { 0.0, 1, 0 }, 0.02, 1e-9),     // a tele lens under the editor's limit
        };
        for (int i = 0; i < 40; i++) cases.Add((R3(6), R3(2), R3(1), 0.05 + 1.9 * rng.NextDouble(), 1e-9));
        foreach (var (eye, target, up, fov, tol) in cases)
        {
            var (p, r) = Import($"#preset A\nEye = {V3(eye)}\nTarget = {V3(target)}\nUp = {V3(up)}\nFOV = {fov:R}\n#endpreset");
            Assert.All(r.Items, i => Assert.Equal(FragImportStatus.Applied, i.Status));
            var cam = RenderCamera(p);
            double dist = Math.Sqrt(eye.Zip(target, (a, b) => (a - b) * (a - b)).Sum());
            Assert.True(Math.Abs(cam.Eye.X - eye[0]) + Math.Abs(cam.Eye.Y - eye[1]) + Math.Abs(cam.Eye.Z - eye[2]) < tol * 3 * Math.Max(1, dist), $"eye {V3(eye)}");
            foreach (var (px, py) in new[] { (0.0, 0.0), (24.0, 0.0), (3.0, 12.5), (17.0, 9.0), (12.0, 8.0) })
            {
                var want = FragRay(eye, target, up, fov, (2 * px / 24 - 1) * 1.5, 1 - 2 * py / 16);
                var got = cam.RayDirection(px, py);
                Assert.True(Math.Abs(want[0] - got.X) + Math.Abs(want[1] - got.Y) + Math.Abs(want[2] - got.Z) < 3 * tol, $"eye {V3(eye)} up {V3(up)} at {px},{py}");
            }
        }
    }

    [Fact]
    public void A_View_With_No_Direction_Or_No_Top_Is_Reported()
    {
        var (p, r) = Import("#preset A\nEye = 1,1,1\nTarget = 1,1,1\n#endpreset");
        Assert.Equal(new FractalParameters().UserBulbCameraDistance, p.UserBulbCameraDistance);
        Assert.Equal(FragImportStatus.NotImported, r.Items.Single(i => i.Name == "Eye").Status);
        (p, r) = Import("#preset A\nEye = 1,2,3\nUp = 1,2,3\n#endpreset");
        Assert.Equal(0, p.CameraRoll);
        Assert.Equal(FragImportStatus.NotImported, r.Items.Single(i => i.Name == "Up").Status);
        Assert.Equal(FragImportStatus.Applied, r.Items.Single(i => i.Name == "Eye").Status);
    }

    // ── the raytracer and the light ───────────────────────────────────────

    [Theory]
    [InlineData(-2.3, 10)]
    [InlineData(-7, 0.5)]    // finer than FF's smallest epsilon
    [InlineData(-0.5, 8)]    // coarser than its largest
    public void The_Hit_Distance_Is_Detail_Times_The_Distance_To_The_Surface(double detail, double distance)
    {
        var (p, _) = Import(FormattableString.Invariant($"#preset A\nEye = 0,0,{distance}\nDetail = {detail}\n#endpreset"));
        Assert.InRange(p.UserBulbEpsilon, 1e-5, 0.1);
        foreach (double near in new[] { 0.9, 0.1, 0.01 })
        {
            double surface = near * Math.Min(distance, p.CameraDetailDistance);
            // FF's rule (CameraPoseRig.DetailEps): the epsilon, scaled by surface / detail distance up to 1.
            Assert.True(p.CameraAdaptiveDetail);
            double got = p.UserBulbEpsilon * Math.Clamp(surface / p.CameraDetailDistance, 1e-7, 1);
            Assert.Equal(1, got / (Math.Pow(10, detail) * surface), 9);
        }
    }

    [Fact]
    public void Light_Fog_And_Shadow_Follow_The_Formulas_Of_The_Raytracer()
    {
        var (p, r) = Import(Script);
        var fx = p.Lighting;
        // The spot light's direction, as the include writes it.
        double a = 0.4 * Math.PI, b = -0.6 * Math.PI / 2;
        double[] want = { Math.Sin(a) * Math.Cos(b), Math.Sin(b) * Math.Sin(a), Math.Cos(a) };
        double[] got = { Math.Sin(fx.Light1.Phi) * Math.Cos(fx.Light1.Theta), Math.Cos(fx.Light1.Phi), Math.Sin(fx.Light1.Phi) * Math.Sin(fx.Light1.Theta) };
        for (int i = 0; i < 3; i++) Assert.Equal(want[i], got[i], 12);
        Assert.Equal((0.8, 0xFFFF8000u), (fx.Light1.Intensity, fx.Light1.Color));
        Assert.Equal((1.5, 0xFF336699u), (fx.Light2.Intensity, fx.Light2.Color));
        Assert.Equal((p.UserBulbCameraTheta, p.UserBulbCameraPhi), (fx.Light2.Theta, fx.Light2.Phi));
        // Fog: the same share of background at the target.
        double t = p.UserBulbCameraDistance;
        Assert.Equal(1 - Math.Exp(-Math.Pow(0.6, 4) * t * t), 1 - Math.Exp(-fx.FogDensity * t), 12);
        // Shadow: full light from the same distance ratio on, ShadowSoft sqrt(q) = 1 and k q = 1.
        double q = 1 / 9.0;
        Assert.Equal(1, 3 * Math.Sqrt(q), 12);
        Assert.Equal(1, fx.ShadowSoftK * q, 12);
        Assert.True(fx.ShadowSteps > 0);
        Assert.Equal((0.9, 5, 5), (fx.AoStrength, fx.AoSamples, p.UserBulbAOSamples));
        Assert.Equal(0, fx.SpecularStrength);
        Assert.Equal((0xFF0080FFu, 0xFF0080FFu, true), (fx.BgTopColor, fx.BgBottomColor, fx.ShowSkyBackdrop));
        Assert.Equal((200, 0.7, 9), (p.UserBulbMaxSteps, p.UserBulbNonEscDEMultiplier, p.UserBulbIterations));
        // SpecularExp is not in the preset: the include's default 16 applies.
        Assert.Equal(16, 2 / Math.Pow(fx.Roughness, 4) - 2, 9);
        Assert.Contains(r.Items, i => i.Name == "SpecularExp" && i.Value.Contains("default"));
    }

    [Fact]
    public void Without_The_Stock_Raytracer_Only_What_The_Preset_Says_Changes()
    {
        var d = new FractalParameters();
        var (p, r) = Import("#include \"My-Own.frag\"\nuniform float A; slider[0,1,2]\n#preset P\nFog = 0\n#endpreset");
        Assert.Equal(new[] { "Fog", "A" }, r.Items.Select(i => i.Name));
        Assert.Equal(d.Lighting.SceneSignature(), p.Lighting.SceneSignature());
        Assert.Equal((d.UserBulbCameraDistance, d.UserBulbEpsilon, d.UserBulbMaxSteps, false), (p.UserBulbCameraDistance, p.UserBulbEpsilon, p.UserBulbMaxSteps, p.CameraAdaptiveDetail));
        // With it, a script that has no preset at all shows the include's defaults.
        (p, _) = Import("#include \"DE-Raytracer.frag\"\nuniform float A; slider[0,1,2]");
        Assert.Equal((10.0, 96, 1.0, 0.4), (p.UserBulbCameraDistance, p.UserBulbMaxSteps, p.Lighting.Light2.Intensity, p.Lighting.Light1.Intensity));
    }

    [Fact]
    public void Values_Past_The_Editors_Limits_Are_Held_There_And_Say_So()
    {
        var (p, r) = Import("uniform int Iterations; slider[0,5,1000]\n#preset P\nIterations = 500\nMaxRaySteps = 2000\nBoundingSphere = 90\nHardShadow = 0.5\n#endpreset");
        Assert.Equal((64, 512, 50.0), (p.UserBulbIterations, p.UserBulbMaxSteps, p.UserBulbCullRadius));
        Assert.Equal(300, Import("#preset P\nMaxRaySteps = 300\n#endpreset").P.UserBulbMaxSteps);
        // Fewer steps than FF's own default would lose surface: its estimators step shorter.
        var few = Import("#preset P\nMaxRaySteps = 56\n#endpreset");
        Assert.Equal(new FractalParameters().UserBulbMaxSteps, few.P.UserBulbMaxSteps);
        Assert.Equal(FragImportStatus.Approximate, few.R.Items.Single().Status);
        foreach (string n in new[] { "Iterations", "MaxRaySteps", "BoundingSphere" })
            Assert.Contains("limited to", r.Items.Single(i => i.Name == n).Note);
        Assert.Equal(FragImportStatus.Approximate, r.Items.Single(i => i.Name == "HardShadow").Status);
    }

    // ── parameters and the report ─────────────────────────────────────────

    [Fact]
    public void The_Scripts_Controls_Become_Parameters_With_Range_And_Group()
    {
        var old = new FractalParameters();
        old.UserBulbParams.Add(new UserBulbParam { Name = "Mine", Value = 3 });
        old.UserBulbParams.Add(new UserBulbParam { Name = "Scale", Value = 8, Min = 0, Max = 9 });
        var (p, _) = Import(Script, null, old);
        string Show(string n) { var q = p.UserBulbParams.Single(x => x.Name == n); return FormattableString.Invariant($"{q.Value} [{q.Min}..{q.Max}] {q.Group}"); }
        Assert.Equal("-1.5 [-5..4] Shape", Show("Scale"));
        Assert.Equal("3 [-2..2] ", Show("Mine"));          // not the script's: left alone
        Assert.Equal("9 [-3..9] Shape", Show("OffsetZ"));   // the range grows to hold the value
        Assert.Equal("0.25 [0..1] Shape", Show("ShiftX"));  // not in the preset: its default
        Assert.Equal("0 [0..1] Look", Show("Julia"));
        Assert.Equal("1.5 [0..2] Look", Show("MistW"));
        Assert.Equal("1 [-1..1] Look", Show("AxisY"));      // equal ends mean a direction
        Assert.Equal("0.5 [0..1] Shape", Show("z_"));       // z is the bulb language's own
        Assert.DoesNotContain(p.UserBulbParams, q => q.Name is "Iterations" or "z");
        // One group after the other.
        var groups = p.UserBulbParams.Where(q => q.Group != null && q.Name != "Scale").Select(q => q.Group).ToList();
        Assert.Equal(2, groups.Zip(groups.Skip(1), (x, y) => x != y).Count(x => x) + 1);
    }

    [Fact]
    public void Every_Imported_Name_Works_In_A_Step()
    {
        string[] names = { "t", "z", "c", "n", "dr", "de", "offset", "pi", "e", "let", "in", "if", "then", "else", "return",
                           "x", "y", "w", "i", "abs", "min", "max", "length", "r", "R", "PI", "Power", "scale", "angle", "true" };
        var (p, _) = Import(string.Join("\n", names.Select(n => $"uniform float {n}; slider[0,1,2]")));
        Assert.Equal(names.Length, p.UserBulbParams.Count);
        Assert.Contains(p.UserBulbParams, q => q.Name == "offset_");   // the DE and distance bodies have an offset of their own (#2228)
        foreach (string n in names)
        {
            var calc = new UserBulbCalculator(16, 16) { FractalParameters = p };
            string name = FragmentariumImport.ParamName(n);
            calc.Compile($"z^2 + c*{name}");
            Assert.True(calc.IsCompiled && string.IsNullOrEmpty(calc.LastError), $"{n} as {name}: {calc.LastError}");
        }
    }

    [Fact]
    public void Two_Controls_Never_Share_A_Parameter()
    {
        var (p, r) = Import("uniform vec2 Offset; slider[(0,0),(1,2),(3,3)]\nuniform float OffsetX; slider[0,3,4]");
        Assert.Equal(new[] { ("OffsetX", 1.0), ("OffsetY", 2.0), ("OffsetX_", 3.0) }, p.UserBulbParams.Select(q => (q.Name, q.Value)));
        Assert.Contains("already", r.Items.Single(i => i.Name == "OffsetX").Note);
    }

    [Theory]
    [InlineData("First")]
    [InlineData("default view")]
    public void Every_Value_Of_The_Script_And_The_Preset_Is_In_The_Report_Once(string preset)
    {
        var f = Parse(Script);
        var (_, r) = Import(Script, preset);
        Assert.Equal(r.Items.Count, r.Items.Select(i => i.Name).Distinct().Count());
        var names = r.Items.Select(i => i.Name).ToHashSet();
        Assert.Empty(f.Preset(preset)!.Values.Keys.Concat(f.Uniforms.Select(u => u.Name)).Where(n => !names.Contains(n)));
        foreach (var i in r.Items) Assert.True(i.Target.Length > 0 || i.Note.Length > 0, i.ToString());
    }

    [Fact]
    public void What_FF_Cannot_Take_Is_Named_With_The_Reason()
    {
        var (_, r) = Import(Script);
        Assert.Equal(new[] { "BaseColor", "Glow", "SomethingNew" },
            r.Items.Where(i => i.Status == FragImportStatus.NotImported).Select(i => i.Name).OrderBy(n => n));
        Assert.Contains(r.Notes, n => n.Contains("https://example.org/a//b"));
        Assert.Contains(r.Notes, n => n.Contains("Broken"));
        var (p, r2) = Import("uniform float A; slider[0,1,2]\n#preset P\nA = x\nFOV = wide\n#endpreset");
        Assert.Equal(1, p.UserBulbParams.Single().Value);
        Assert.All(r2.Items.Where(i => i.Name is "A" or "FOV"), i => Assert.Contains("could not be read", i.ToString()));
    }

    // ── saved bulbs, regions, the command line ────────────────────────────

    private static readonly string[] Pose = { "CameraTargetX", "CameraTargetY", "CameraTargetZ", "CameraRoll", "CameraFovDegrees", "CameraAdaptiveDetail", "CameraDetailDistance",
        "UserBulbCameraDistance", "UserBulbCameraTheta", "UserBulbCameraPhi", "UserBulbFovDegrees", "UserBulbEpsilon", "UserBulbMaxSteps", "UserBulbIterations", "UserBulbNonEscDEMultiplier" };

    private static void AssertSameView(FractalParameters want, FractalParameters got)
    {
        foreach (string n in Pose)
        {
            var q = typeof(FractalParameters).GetProperty(n)!;
            Assert.True(Equals(q.GetValue(want), q.GetValue(got)), $"{n}: {q.GetValue(want)} became {q.GetValue(got)}");
        }
        Assert.Equal(want.UserBulbParams.Select(q => (q.Name, q.Value, q.Min, q.Max)), got.UserBulbParams.Select(q => (q.Name, q.Value, q.Min, q.Max)));
    }

    [Fact]
    public void A_Region_And_The_Command_Line_Bring_The_Imported_View_Back()
    {
        var (p, _) = Import(Script);
        var pairs = RegionFractalParams.CommandKeyValues(FractalType.UserBulb, p);
        var overlay = RegionFractalParams.FromKeyValues(pairs, FractalType.UserBulb, out string? err);
        Assert.True(overlay != null, err);
        var q = new FractalParameters();
        overlay!.ApplyTo(q);
        AssertSameView(p, q);
    }

    [Fact]
    public void A_Saved_Bulb_Keeps_The_Imported_View_And_The_Next_Bulb_Does_Not_Inherit_It()
    {
        var (p, _) = Import(Script);
        var s = new UserBulbSnapshot { CameraDistance = p.UserBulbCameraDistance, CameraTheta = p.UserBulbCameraTheta, CameraPhi = p.UserBulbCameraPhi, FovDegrees = p.UserBulbFovDegrees,
            Epsilon = p.UserBulbEpsilon, MaxSteps = p.UserBulbMaxSteps, Iterations = p.UserBulbIterations, NonEscDEMultiplier = p.UserBulbNonEscDEMultiplier, Params = p.UserBulbParams };
        s.TakeCameraPose(p);
        s = System.Text.Json.JsonSerializer.Deserialize<UserBulbSnapshot>(System.Text.Json.JsonSerializer.Serialize(s))!;
        var q = new FractalParameters();
        s.ApplyRenderFieldsTo(q, resetMissing: true);
        AssertSameView(p, q);
        Assert.Equal("Shape", q.UserBulbParams.Single(x => x.Name == "Scale").Group);
        new UserBulbSnapshot().ApplyRenderFieldsTo(q, resetMissing: false);   // a .fbulb without the fields changes nothing
        AssertSameView(p, q);
        new UserBulbSnapshot().ApplyRenderFieldsTo(q, resetMissing: true);
        AssertSameView(new FractalParameters(), q);
        // A bulb with a plain camera writes none of the new fields.
        s = new UserBulbSnapshot();
        s.TakeCameraPose(new FractalParameters());
        string json = System.Text.Json.JsonSerializer.Serialize(s);
        foreach (string n in new[] { "CameraTarget", "CameraRoll", "CameraFov", "AdaptiveDetailDistance" }) Assert.DoesNotContain(n, json);
    }

    [Fact]
    public void The_Command_Line_Puts_Back_A_Camera_The_Saved_Bulb_Had_And_The_User_Reset()
    {
        var store = UserBulbStore.Instance;
        store.Load();
        var (p, _) = Import(Script);
        var s = new UserBulbSnapshot();
        s.TakeCameraPose(p);
        var e = new UserBulbEntry { Name = "zz2230-" + Guid.NewGuid().ToString("N"), Source = "z^2 + c", Settings = s };
        store.Equations.Add(e);
        try
        {
            var live = new FractalParameters { UserBulbSource = e.Source, UserBulbName = e.Name };   // everything at its default
            var got = new FractalParameters();
            e.ApplyTo(got);
            Assert.NotEqual(0, got.CameraRoll);
            RegionFractalParams.FromKeyValues(RegionFractalParams.CommandKeyValues(FractalType.UserBulb, live), FractalType.UserBulb, out _)!.ApplyTo(got);
            AssertSameView(live, got);
        }
        finally { store.Equations.Remove(e); }
    }

    private static bool ParseCli(out BatchOptions o, out string? err, params string[] args)
        => BatchOptions.TryParse(args.Concat(new[] { "--out", "o.png" }).ToArray(), 0, out o, out err);

    [Fact]
    public void Batch_Flags_Read_The_Script_And_Say_What_Is_Wrong()
    {
        string path = Path.Combine(Path.GetTempPath(), "ff2230-" + Guid.NewGuid().ToString("N") + ".frag");
        File.WriteAllText(path, Script);
        try
        {
            Assert.True(ParseCli(out var o, out string? err, "--fractal", "UserBulb", "--equation-source", "z^2 + c", "--frag-import", path), err);
            Assert.True(BatchOptions.ResolveFrag(o, out var r, out err), err);
            Assert.Equal((0.0, 0.0, 1.0), (o.CenterX!.Value, o.CenterY!.Value, o.Zoom!.Value));
            Assert.Equal("default view", r!.PresetName);
            Assert.NotNull(o.FragFile);

            Assert.True(ParseCli(out o, out err, "--fractal", "UserBulb", "--equation-source", "z^2 + c", "--frag-import", path, "--frag-preset", "first", "--x", "0.5", "--y", "0", "--zoom", "2"), err);
            Assert.True(BatchOptions.ResolveFrag(o, out r, out err), err);
            Assert.Equal((0.5, 2.0, "First"), (o.CenterX!.Value, o.Zoom!.Value, r!.PresetName));

            Assert.True(ParseCli(out o, out err, "--fractal", "UserBulb", "--equation-source", "z^2 + c", "--frag-import", path, "--frag-preset", "nope"), err);
            Assert.False(BatchOptions.ResolveFrag(o, out _, out err));
            Assert.Contains("First, default view", err);
            Assert.True(ParseCli(out o, out _, "--fractal", "UserBulb", "--equation-source", "z^2 + c", "--frag-import", path + ".missing"));
            Assert.False(BatchOptions.ResolveFrag(o, out _, out err));
            Assert.Contains("can't read", err);

            Assert.True(ParseCli(out o, out err, "--frag-import", path), err);
            Assert.False(BatchOptions.ResolveFrag(o, out _, out err));
            Assert.Contains("--fractal UserBulb", err);
            Assert.False(ParseCli(out _, out err, "--fractal", "UserBulb", "--equation-source", "z^2 + c", "--frag-import", path, "--region", "x"));
            Assert.Contains("cannot be combined", err);
            Assert.True(ParseCli(out o, out err, "--fractal", "UserBulb", "--x", "0", "--y", "0", "--zoom", "1", "--frag-preset", "First"), err);
            Assert.False(BatchOptions.ResolveFrag(o, out _, out err));
            Assert.Contains("--frag-import", err);
        }
        finally { File.Delete(path); }
    }

    // ── the editor ────────────────────────────────────────────────────────

    [Fact]
    public void The_Editor_Applies_The_Default_Preset_Then_The_Chosen_One_And_Shows_The_Report()
    {
        string path = Path.Combine(Path.GetTempPath(), "ff2230-" + Guid.NewGuid().ToString("N") + ".frag");
        File.WriteAllText(path, Script);
        try
        {
            var p = new FractalParameters();
            var vm = new UserBulbViewModel(p);
            int home = 0, compiles = 0, replaced = 0;
            var messages = new List<string>();
            vm.ViewHomeRequested += (_, _) => home++;
            vm.ParametersReplaced += (_, _) => replaced++;
            vm.CompileRequested += (_, _) => compiles++;
            vm.MessageRequested += (_, m) => messages.Add(m);
            string source = vm.Source;
            Assert.False(vm.FragPanelVisible);

            Assert.True(vm.ImportFragFile(path));
            Assert.Equal((1, 1, 1), (home, compiles, replaced));
            Assert.True(vm.FragPanelVisible);
            Assert.Equal("default view", vm.SelectedFragPreset);
            Assert.Equal(new[] { "First", "default view" }, vm.FragPresets);
            Assert.Equal(p.UserBulbCameraDistance, vm.CamDistance);
            Assert.Equal(-1.5, vm.ParamRows.Single(q => q.Name == "Scale").Value);
            Assert.Contains("Shape", vm.ParamRows.Single(q => q.Name == "Scale").RangeText);
            Assert.True(vm.FragReport[0].IsMissing);                        // what is missing comes first
            Assert.Contains("4 not imported", vm.FragSummary);              // the three, and a DE without a loop
            Assert.Equal(source, vm.Source);                                // the equation stays

            vm.SelectedFragPreset = "First";
            Assert.Equal((2, 2, 2), (home, compiles, replaced));
            Assert.Equal(3, vm.ParamRows.Single(q => q.Name == "Scale").Value);
            Assert.Equal(Math.Sqrt(14), vm.CamDistance, 12);
            Assert.Equal(0, p.CameraTargetX);                               // back to its default, not the last preset's
            vm.SelectedFragPreset = "default view";
            Assert.NotEqual(0, p.CameraRoll);
            vm.ResetCameraCommand.Execute().Subscribe();
            Assert.Equal((0.0, 0.0, 3.0), (p.CameraRoll, p.CameraTargetX, p.UserBulbCameraDistance));

            vm.CloseFragCommand.Execute().Subscribe();
            Assert.False(vm.FragPanelVisible);
            Assert.Equal(-1.5, vm.ParamRows.Single(q => q.Name == "Scale").Value);

            File.WriteAllText(path, "nothing");
            Assert.False(vm.ImportFragFile(path));
            Assert.Contains("no Fragmentarium controls", Assert.Single(messages));
        }
        finally { File.Delete(path); }
    }
}
