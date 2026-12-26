// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

using FracturingFog.Batch;
using FracturingFog.Calculators;
using FracturingFog.Cli;
using FracturingFog.Models;
using Xunit;

namespace FracturingFog.Server.Tests;

/// <summary>#2318 — everything that draws a User Bulb reaches a saved region and the command line.
/// The check that must hold: the parameters a replay ends with are the live ones, field by field,
/// whether the bulb is saved, saved and then edited, deleted, or never saved.</summary>
[Collection(FractalRegionLibraryCollection.Name)]
public sealed class S2318BulbSettingsParamTests
{
    private static readonly string[] Lights =
        S1313UserBulbLightingParamTests.Keys.Concat(new[] { "UserBulbCameraDistance", "UserBulbCameraTheta", "UserBulbCameraPhi" }).ToArray();

    // On the region / command line by another way, or not part of the picture.
    private static readonly string[] Elsewhere =
    {
        "UserBulbSource", "UserBulbName",                     // --equation / --equation-source, region fields
        "UserBulbBackend", "UserBulbTemporalReuse",           // how it is computed
        "UserBulbCompiler",                                   // always Sandbox
        "UserBulbDoFAperture", "UserBulbDoFFocusDist", "UserBulbDoFSamples",   // no renderer reads them
    };

    private static PropertyInfo[] BulbProps => typeof(FractalParameters).GetProperties()
        .Where(q => q.Name.StartsWith("UserBulb", StringComparison.Ordinal) && q.CanWrite).ToArray();

    private static PropertyInfo[] Carried => BulbProps.Where(q => !Elsewhere.Contains(q.Name)).ToArray();

    private static string Show(object? v) => v switch
    {
        List<UserBulbParam> l => string.Join("|", l.OrderBy(q => q.Name).Select(q => $"{q.Name},{q.Value:R},{q.Min:R},{q.Max:R}")),
        List<UserBulbChainStep> l => string.Join("|", l.Select(q => q.OutputName + ":" + q.Source)),
        double d => d.ToString("R"),
        null => "",
        _ => v.ToString()!,
    };

    private static void AssertSame(FractalParameters want, FractalParameters got, IEnumerable<PropertyInfo>? props = null)
    {
        foreach (var q in props ?? Carried)
            Assert.True(Show(q.GetValue(want)) == Show(q.GetValue(got)), $"{q.Name}: {Show(q.GetValue(want))} became {Show(q.GetValue(got))}");
    }

    /// <summary>Every carried setting moved off its default, each by its own amount.</summary>
    private static FractalParameters Dirty(string? name = null)
    {
        var p = new FractalParameters { UserBulbSource = "z^Pow + c", UserBulbName = name };
        int k = 1;
        foreach (var q in Carried)
        {
            object? v = q.GetValue(p);
            object? w = v switch
            {
                double d => d + 0.1 * k++ + 1.0 / 3,
                int i => i + 1,
                uint u => u ^ 0x00123456u,
                bool b => !b,
                Enum e => Enum.GetValues(e.GetType()).Cast<object>().First(x => !x.Equals(e)),
                _ => v,
            };
            q.SetValue(p, w);
        }
        p.UserBulbDeBody = "let a = dr*2\nin a + offset";
        p.UserBulbDistanceBody = "length(z)/dr";
        p.UserBulbParams = new() { new() { Name = "Pow", Value = -7.25e-3, Min = -1e-5, Max = 9 }, new() { Name = "Fold", Value = 1.0 / 3 } };
        p.UserBulbChain = new() { new() { OutputName = "s0", Source = "boxfold(z, Fold)" }, new() { OutputName = "s1", Source = "let q = s0*2\nin q + c" } };
        return p;
    }

    /// <summary>The command the builder writes for <paramref name="live"/>, parsed and applied in the
    /// batch renderer's order: the equation, then the parameters.</summary>
    private static FractalParameters Replay(FractalParameters live, out BatchOptions o)
    {
        var report = BatchCommandBuilder.BuildWithReport(new BatchCommandSnapshot
        {
            Fractal = FractalType.UserBulb, Parameters = live,
            EquationName = UserCodeSource.SavedNameMatching(FractalType.UserBulb, live),
            EquationSource = live.UserBulbSource,
            FamilyParams = RegionFractalParams.CommandKeyValues(FractalType.UserBulb, live),
        });
        Assert.All(report.Args, a => Assert.DoesNotContain('\n', a));   // the command is one line
        Assert.True(BatchOptions.TryParse(report.Args.ToArray(), 0, out o, out var err), err);
        var p = new FractalParameters();
        if (o.EquationName != null) Assert.True(UserCodeSource.TryApplySaved(FractalType.UserBulb, o.EquationName, p, out err), err);
        else if (o.EquationSource != null) Assert.True(UserCodeSource.TryApplyInline(FractalType.UserBulb, o.EquationSource, p, out err), err);
        if (o.Params.Count == 0) return p;
        var overlay = RegionFractalParams.FromKeyValues(o.Params, FractalType.UserBulb, out err);
        Assert.True(overlay != null, err);
        overlay!.ApplyTo(p);
        return p;
    }

    private static FractalRegion Save(FractalParameters p) => new()
    {
        Name = "r", FractalType = FractalType.UserBulb, UserBulbName = p.UserBulbName, UserBulbSource = p.UserBulbSource,
        UserBulbLanguageVersion = UserBulbEntry.CurrentBulbLanguageVersion,
        Params = RegionFractalParams.Snapshot(FractalType.UserBulb, p),
    };

    private static FractalParameters Recall(FractalRegion r)
    {
        // Through the file format, over a session full of something else.
        r = System.Text.Json.JsonSerializer.Deserialize<FractalRegion>(System.Text.Json.JsonSerializer.Serialize(r))!;
        var p = Dirty();
        p.UserBulbParams.Add(new() { Name = "left over", Value = 4 });
        r.ApplyHeadlessParams(p);
        r.ApplyFamilyParams(p);
        return p;
    }

    private static PropertyInfo[] Owned => Carried.Where(q => !Lights.Contains(q.Name)).ToArray();

    private static void WithSaved(FractalParameters settings, Action<UserBulbEntry> run)
    {
        var q = settings;
        var e = new UserBulbEntry
        {
            Name = "zz2318-" + Guid.NewGuid().ToString("N"), Source = q.UserBulbSource!, LanguageVersion = UserBulbEntry.CurrentBulbLanguageVersion,
            Chain = q.UserBulbChain.ConvertAll(s => s.Clone()),
            Settings = new UserBulbSnapshot
            {
                AxisMode = q.UserBulbAxisMode, DEMode = q.UserBulbDEMode, QuatSliceW = q.UserBulbQuatSliceW,
                JuliaMode = q.UserBulbJuliaMode, JuliaCX = q.UserBulbJuliaCX, JuliaCY = q.UserBulbJuliaCY, JuliaCZ = q.UserBulbJuliaCZ, JuliaCW = q.UserBulbJuliaCW,
                CameraDistance = q.UserBulbCameraDistance, CameraTheta = q.UserBulbCameraTheta, CameraPhi = q.UserBulbCameraPhi,
                AOSamples = q.UserBulbAOSamples, FogDensity = q.UserBulbFogDensity, LightTheta = q.UserBulbLightTheta, Light2Intensity = q.UserBulbLight2Intensity,
                ColorDriver = q.UserBulbColorDriver, OrbitTrapX = q.UserBulbOrbitTrapX, OrbitTrapY = q.UserBulbOrbitTrapY, OrbitTrapZ = q.UserBulbOrbitTrapZ,
                IterComponentAxis = q.UserBulbIterComponentAxis, Iterations = q.UserBulbIterations, MaxSteps = q.UserBulbMaxSteps, Epsilon = q.UserBulbEpsilon,
                Bailout = q.UserBulbBailout, JacobianH = q.UserBulbJacobianH, CullRadius = q.UserBulbCullRadius, KifsScale = q.UserBulbKifsScale,
                NonEscDEMultiplier = q.UserBulbNonEscDEMultiplier, NonEscStabilityAxis = q.UserBulbNonEscStabilityAxis, NonEscStabilityLimit = q.UserBulbNonEscStabilityLimit,
                NonEscBailout = q.UserBulbNonEscBailout, NonEscDistanceAtEnd = q.UserBulbNonEscDistanceAtEnd, DeBody = q.UserBulbDeBody, DistanceBody = q.UserBulbDistanceBody,
                FovDegrees = q.UserBulbFovDegrees, ClipPlaneEnabled = q.UserBulbClipPlaneEnabled, SuperSample = q.UserBulbSuperSample, Time = q.UserBulbTime,
                Params = q.UserBulbParams.ConvertAll(s => s.Clone()),
            },
        };
        var store = UserBulbStore.Instance;
        lock (store.Equations) store.Equations.Add(e);
        try { run(e); }
        finally { lock (store.Equations) store.Equations.Remove(e); }
    }

    /// <summary>A bulb setting added later must be carried, or listed in <see cref="Elsewhere"/> on purpose.</summary>
    [Fact]
    public void Every_Bulb_Setting_Is_Carried_Or_Listed()
    {
        var owned = RegionFractalParams.FamilyProperties(FractalType.UserBulb).Select(q => q.Name).ToHashSet();
        foreach (var q in BulbProps)
        {
            if (Elsewhere.Contains(q.Name)) { Assert.DoesNotContain(q.Name, owned); continue; }
            Assert.Contains(q.Name, RegionFractalParams.KeyNames);
            Assert.True(owned.Contains(q.Name) != Lights.Contains(q.Name), q.Name);
        }
        Assert.All(Elsewhere, n => Assert.Contains(BulbProps, q => q.Name == n));
    }

    [Fact]
    public void An_Unsaved_Bulb_Replays_From_The_Command_And_The_Region()
    {
        var live = Dirty();
        AssertSame(live, Replay(live, out var o));
        Assert.Equal("z^Pow + c", o.EquationSource);
        AssertSame(live, Recall(Save(live)), Owned);
    }

    [Fact]
    public void Defaults_Write_Nothing()
    {
        Assert.Empty(RegionFractalParams.CommandKeyValues(FractalType.UserBulb, new FractalParameters()));
        Assert.Null(RegionFractalParams.Snapshot(FractalType.UserBulb, new FractalParameters()));
    }

    /// <summary>A saved bulb put back to stock settings: every one of them differs from the bulb, so
    /// each has to be written although it is at its default.</summary>
    [Fact]
    public void Off_Wins_Over_The_Saved_Bulb() => WithSaved(Dirty(), e =>
    {
        var live = new FractalParameters { UserBulbSource = e.Source, UserBulbName = e.Name };
        AssertSame(live, Replay(live, out var o));
        Assert.Equal(e.Name, o.EquationName);
        AssertSame(live, Recall(Save(live)), Owned);
    });

    [Fact]
    public void A_Saved_Bulb_Edited_Or_Not_Replays_And_So_Does_Its_Region_Once_It_Is_Deleted()
    {
        FractalRegion? kept = null;
        var live = new FractalParameters();
        WithSaved(Dirty(), e =>
        {
            e.ApplyTo(live);
            AssertSame(live, Replay(live, out var o));
            Assert.Equal(e.Name, o.EquationName);

            live.UserBulbKifsScale = 0;                       // back to the default
            live.UserBulbIterations = 31;                     // neither
            live.UserBulbDistanceBody = null;
            live.UserBulbCameraTheta += 0.5;
            live.UserBulbParams.RemoveAt(0);
            live.UserBulbParams[0].Value = 5;
            AssertSame(live, Replay(live, out _));
            AssertSame(live, Recall(kept = Save(live)), Owned);

            // Saved before #2318: no settings in it, so the bulb's own are used.
            var old = Save(live);
            old.Params = null;
            var want = new FractalParameters();
            e.ApplyTo(want);
            AssertSame(want, Recall(old), Owned);
        });
        AssertSame(live, Recall(kept!), Owned);
    }

    [Fact]
    public void Recall_Keeps_The_Region_Camera_And_The_Lighting() => WithSaved(Dirty(), e =>
    {
        var p = new FractalParameters();
        p.UserBulbLight2Intensity = 0.77;
        var r = Save(new FractalParameters { UserBulbName = e.Name, UserBulbSource = e.Source });
        r.UserBulbCameraDistance = 4.5; r.UserBulbCameraTheta = 0.25; r.UserBulbCameraPhi = 1.25;
        r.ApplyHeadlessParams(p);
        r.ApplyFamilyParams(p);
        Assert.Equal((4.5, 0.25, 1.25, 0.77), (p.UserBulbCameraDistance, p.UserBulbCameraTheta, p.UserBulbCameraPhi, p.UserBulbLight2Intensity));
    });

    [Fact]
    public void The_Replay_Draws_The_Same_Picture()
    {
        var live = new FractalParameters();
        UserBulbStore.OctahedronEntry().ApplyTo(live);
        live.UserBulbName = null;
        live.UserBulbParams.Single(q => q.Name == "ShellRadius").Value = 0.4;
        live.UserBulbCameraTheta = 1.1;
        uint[] Draw(FractalParameters p)
        {
            var c = new UserBulbCalculator(64, 48) { FractalParameters = p, Zoom = 1 };
            c.Calculate();
            Assert.True(string.IsNullOrEmpty(c.LastError), c.LastError);
            return c.ColorBuffer.ToArray();
        }
        var a = Draw(live);
        Assert.True(a.Distinct().Count() > 20);   // precondition: a picture
        Assert.Equal(a, Draw(Replay(live, out _)));
    }

    [Fact]
    public void Typed_Parameters_Set_By_Name()
    {
        var had = new List<UserBulbParam> { new() { Name = "Scale", Value = 1, Min = 0, Max = 5 }, new() { Name = "Fold", Value = 2 } };
        Assert.True(UserBulbText.TryApplyParams("Scale = -1.5e-3 ;-Fold; New=2[-1..3]", had, out var got, out var err), err);
        Assert.Equal("New,2,-1,3|Scale,-0.0015,0,5", Show(got));
        Assert.Equal(1, had[0].Value);   // the list given is left alone
    }

    [Theory]
    [InlineData("UserBulbParams", "Scale", "Name=Value")]
    [InlineData("UserBulbParams", "Scale=x", "Name=Value")]
    [InlineData("UserBulbParams", "Scale=1[0,2]", "Name=Value")]
    [InlineData("UserBulbParams", "=1", "Name=Value")]
    [InlineData("UserBulbChain", "a: z |> ", "step is empty")]
    [InlineData("UserBulbDEMode", "Nope", "NonEscaping")]
    public void A_Typo_Is_Reported(string key, string value, string says)
    {
        Assert.Null(RegionFractalParams.FromKeyValues(new[] { new KeyValuePair<string, string>(key, value) }, FractalType.UserBulb, out var err));
        Assert.Contains(says, err);
        Assert.Contains(key, err);
    }

    [Fact]
    public void A_Chain_Needs_No_Names_And_Keeps_A_Colon_In_A_Step()
    {
        Assert.True(UserBulbText.TryParseChain("z^8 |> b1: n > 2 ? z : z + c", out var chain, out _));
        Assert.Equal("out:z^8|b1:n > 2 ? z : z + c", Show(chain));
        Assert.True(UserBulbText.TryParseChain("n > 2 ? z : c", out chain, out _));
        Assert.Equal("out:n > 2 ? z : c", Show(chain));
    }

    [Fact]
    public void A_Chain_Without_A_Source_Is_Not_Reported_As_Blank()
    {
        bool Blank(FractalParameters p) => BatchCommandBuilder.DetectGaps(new BatchCommandSnapshot
        {
            Fractal = FractalType.UserBulb, EquationSource = p.UserBulbSource,
            FamilyParams = RegionFractalParams.CommandKeyValues(FractalType.UserBulb, p),
        }).Any(g => g.Contains("no equation"));
        var p = Dirty();
        p.UserBulbSource = null;
        Assert.False(Blank(p));
        p.UserBulbChain.Clear();
        Assert.True(Blank(p));
    }

    /// <summary>The same text with a parameter that was missing when it was first compiled.</summary>
    [Fact]
    public void A_Parameter_That_Arrives_Later_Is_Compiled_In()
    {
        var p = new FractalParameters
        {
            UserBulbSource = "z^8 + c", UserBulbDEMode = UserBulbDEModeKind.NonEscaping,
            UserBulbDistanceBody = "0.2*Late",
        };
        var c = new UserBulbCalculator(16, 16) { FractalParameters = p, Zoom = 1 };
        c.Calculate();
        Assert.Contains("Late", c.LastError);
        p.UserBulbParams.Add(new() { Name = "Late", Value = 0.5 });
        c.Calculate();
        Assert.True(string.IsNullOrEmpty(c.LastError), c.LastError);
    }
}
