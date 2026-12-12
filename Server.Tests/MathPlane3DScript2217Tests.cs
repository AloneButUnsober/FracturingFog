// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2217 — scripted Math Plane 3D scenes: the step / with grammar with 3D actions, the fold
// at a script time, the calculator drawing it, the clock as a --param, script video / Scene
// Editor plumbing, the shared strip's VM side, and the scripted demos.
// Independent invariants: a scripted render at 0 s is pixel-identical to the scene with the
// steps removed, and at the end pixel-identical to a hand-written scene in the end state
// (objects hidden / moved, the matrix applied, the camera turned) — never re-deriving the
// evaluator's own arithmetic.

using System;
using System.Collections.Generic;
using System.Linq;
using FracturingFog;
using FracturingFog.Abstractions.Animation;
using FracturingFog.Batch;
using FracturingFog.Cli;
using FracturingFog.Input;
using FracturingFog.Models;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.ViewState;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class MathPlane3DScript2217Tests
{
    private const int W = 240, H = 160;

    private static MathPlane3DScene Parse(string text)
    {
        Assert.True(MathPlane3DScene.TryParse(text, out var s, out var err), err?.ToString());
        return s;
    }

    private static string Error(string text)
    {
        Assert.False(MathPlane3DScene.TryParse(text, out _, out var err));
        return err!.Message;
    }

    private static FractalParameters Params(string scene, double s = 0) => new()
    {
        MathPlane3DScene = scene,
        MathPlane3DCameraDistance = 8, MathPlane3DCameraTheta = 0.7, MathPlane3DCameraPhi = 1.1,
        MathPlane3DScriptTime = s,
    };

    private static uint[] Render(FractalParameters p)
    {
        var calc = new MathPlane3DCalculator(W, H) { Zoom = 1, FractalParameters = p };
        calc.Calculate();
        Assert.Null(calc.LastSceneError);
        return (uint[])calc.ColorBuffer.Clone();
    }

    private const string Objects = "v1; point a 1 0 0 #E69F00; vector v 0 1 1 #56B4E9; segment s 0 0 0 1 1 0 #009E73; "
                                 + "surface w explicit \"0.3*x*y\" -1 1 -1 1 #CC79A7 mesh 8";

    // ── Grammar ──

    [Fact]
    public void EveryAction_ParsesAndSerializesBack()
    {
        string text = Objects + "; step 1 caption \"Go\"; with 0.5 ease none show a; step 2 ease in matrix 0 -1 0 1 0 0 0 0 1; "
                    + "with t 0.5; with camera 30 -10 0.5; step 1 move a 2 1 0.5; with draw s; step 0.5 hide w; step 1 wait";
        var s = Parse(text);
        Assert.Equal(9, s.Steps.Count);
        var back = Parse(s.Serialize());
        Assert.Equal(s, back);
        Assert.Equal(9, back.Steps.Single(x => x.Action == MathPlaneStepAction.Matrix).Values.Count);
        Assert.Equal(new[] { 30.0, -10, 0.5 }, back.Steps.Single(x => x.Action == MathPlaneStepAction.Camera).Values);
        // The script is part of the scene's identity.
        Assert.NotEqual(Parse(Objects), s);
    }

    [Theory]
    [InlineData("step 1 c 0 1", "Math Plane (2D) action")]
    [InlineData("step 1 phase on", "Math Plane (2D) action")]
    [InlineData("step 1 show nobody", "no object called 'nobody'")]
    [InlineData("step 1 move w 1 2 3", "'w' is a surface")]
    [InlineData("step 1 draw w", "use 'show' for 'w'")]
    [InlineData("step 1 draw a", "use 'show' for 'a'")]
    [InlineData("with 1 show a", "a step must come first")]
    [InlineData("step 1 matrix 1 0 0 0 1 0", "nine numbers")]
    [InlineData("step 1 move a 1 2", "x y z")]
    [InlineData("step 1 camera 10 0 0", "distance factor")]
    [InlineData("step 2 show a; with hide a", "already animated")]
    [InlineData("step 1 wiggle a", "unknown action")]
    public void BadSteps_AreSceneErrors(string steps, string message)
        => Assert.Contains(message, Error(Objects + "; " + steps));

    [Fact]
    public void AnError_PointsAtItsStatement()
    {
        Assert.False(MathPlane3DScene.TryParse("v1; point a 0 0 0; step 1 show a; step 1 show b", out _, out var err));
        Assert.Equal(4, err!.Statement);
    }

    // ── The fold ──

    [Fact]
    public void AtZero_TheWrittenSceneAndParams_AreReturnedAsIs()
    {
        var s = Parse(Objects + "; step 1 move a 2 2 2; step 1 hide w; step 1 camera 20 0");
        var p = Params(s.Serialize());
        var st = MathPlane3DScript.Evaluate(s, p, 0);
        Assert.Same(s, st.Scene);
        Assert.Same(p, st.Params);
        Assert.Null(st.Camera);
        Assert.Equal(3, st.Duration);
    }

    [Fact]
    public void MembersMoveFromWhatTheyFind_ToTheirTargets()
    {
        var s = Parse(Objects + "; step 2 ease none move a 3 0 0; step 2 ease none move a 3 4 0; with ease none hide w");
        var p = Params(s.Serialize());
        (double, double, double) A(double t) => MathPlane3DScene.Point(MathPlane3DScript.Evaluate(s, p, t).Scene.Objects[0], 0);
        Assert.Equal((2.0, 0.0, 0.0), A(1));      // halfway from (1, 0, 0) to (3, 0, 0)
        Assert.Equal((3.0, 2.0, 0.0), A(3));      // the second move starts where the first left it
        Assert.Equal((3.0, 4.0, 0.0), A(99));
        var w = MathPlane3DScript.Evaluate(s, p, 3).Scene.Objects[3];
        Assert.Equal(0x80u, w.Color >> 24, 1u);   // half faded, from 0xFF
        Assert.False(MathPlane3DScript.Evaluate(s, p, 4).Scene.Objects[3].Visible);
    }

    [Fact]
    public void MapOff_AMatrixStepTurnsItOn_FromTheIdentity()
    {
        var s = Parse(Objects + "; step 2 ease none matrix 2 0 0 0 2 0 0 0 2");
        var p = Params(s.Serialize());
        Assert.False(p.MathPlane3DMapOn);
        var at0 = MathPlane3DScript.Evaluate(s, p, 0).Params;
        Assert.True(at0.MathPlane3DMapOn);
        Assert.True(MathPlane3DMap.Current(at0).IsIdentity);    // 0 s still draws the unmapped scene
        var mid = MathPlane3DMap.Current(MathPlane3DScript.Evaluate(s, p, 1).Params);
        Assert.Equal(1.5, mid.M11, 12);
        Assert.Equal(new Mat3(2, 0, 0, 0, 2, 0, 0, 0, 2), MathPlane3DMap.Current(MathPlane3DScript.Evaluate(s, p, 2).Params));
        Assert.False(p.MathPlane3DMapOn);                        // the input is never changed
    }

    [Fact]
    public void Camera_TurnsTiltsAndDollies_OnTopOfTheUsersView()
    {
        var s = Parse(Objects + "; step 2 ease none camera 90 30 0.25");
        var p = Params(s.Serialize());
        var end = MathPlane3DScript.Evaluate(s, p, 2);
        Assert.Equal(p.MathPlane3DCameraTheta + Math.PI / 2, end.Params.MathPlane3DCameraTheta, 12);
        Assert.Equal(p.MathPlane3DCameraPhi - Math.PI / 6, end.Params.MathPlane3DCameraPhi, 12);
        Assert.Equal(p.MathPlane3DCameraDistance * 0.25, end.Params.MathPlane3DCameraDistance, 12);
        // The dolly is geometric: halfway is the geometric mean, 0.5, not 0.625.
        var mid = MathPlane3DScript.Evaluate(s, p, 1);
        Assert.Equal(p.MathPlane3DCameraDistance * 0.5, mid.Params.MathPlane3DCameraDistance, 12);
        // A tilt past the pole is held off it, as the orbit drag does.
        var over = MathPlane3DScript.Evaluate(Parse(Objects + "; step 1 camera 0 200"), p, 1).Params;
        Assert.Equal(MathPlane3DCamera.PoleEpsilon, over.MathPlane3DCameraPhi, 12);
    }

    [Fact]
    public void Captions_CrossFade()
    {
        var s = Parse(Objects + "; step 1 ease none caption \"One\"; step 1 ease none caption \"Two\"");
        var r = MathPlane3DScript.Evaluate(s, Params(""), 1.5).Reveal!;
        Assert.Equal(("Two", 0.5, "One", 0.5), (r.Caption, r.CaptionAlpha, r.PreviousCaption, r.PreviousCaptionAlpha));
    }

    [Fact]
    public void Prefix_KeepsThatFractionOfTheLength()
    {
        var pieces = new List<IReadOnlyList<(double X, double Y, double Z)>>
        {
            new[] { (0.0, 0.0, 0.0), (3.0, 0.0, 0.0) },
            new[] { (0.0, 1.0, 0.0), (0.0, 1.0, 1.0) },   // total length 4
        };
        static double Len(List<List<(double X, double Y, double Z)>> ps)
            => ps.Sum(pc => pc.Zip(pc.Skip(1), (a, b) => Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y) + (b.Z - a.Z) * (b.Z - a.Z))).Sum());
        foreach (double f in new[] { 0.1, 0.5, 0.75, 0.9 })
            Assert.Equal(4 * f, Len(MathPlane3DScript.Prefix(pieces, f)), 12);
        Assert.Empty(MathPlane3DScript.Prefix(pieces, 0));
        Assert.Equal(4, Len(MathPlane3DScript.Prefix(pieces, 1)), 12);
    }

    // ── The calculator (pixel identities) ──

    [Fact]
    public void Render_AtZero_IsTheSceneWithoutItsSteps()
    {
        string steps = "; step 1 move a 2 2 2; step 1 hide w; with draw s; step 1 matrix 0 -1 0 1 0 0 0 0 1; step 1 camera 40 10 0.5";
        Assert.Equal(Render(Params(Objects)), Render(Params(Objects + steps, 0)));
    }

    [Fact]
    public void Render_AtTheEnd_IsTheHandWrittenEndState()
    {
        // Hidden surface (its mesh is looked up for the faded copy), moved point, map applied.
        var scripted = Params(Objects + "; step 1 hide w; with move a 0 0 1.5; step 1 matrix 0 -1 0 1 0 0 0 0 1", 2);
        var want = Params("v1; point a 0 0 1.5 #E69F00; vector v 0 1 1 #56B4E9; segment s 0 0 0 1 1 0 #009E73; "
                        + "surface w explicit \"0.3*x*y\" -1 1 -1 1 #CC79A7 hidden mesh 8");
        want.MathPlane3DMapOn = true;
        (want.MathPlane3DM11, want.MathPlane3DM12, want.MathPlane3DM21, want.MathPlane3DM22) = (0, -1, 1, 0);
        Assert.Equal(Render(want), Render(scripted));
    }

    [Fact]
    public void Render_TheCameraAtTheEnd_IsTheTurnedView()
    {
        var scripted = Params(Objects + "; step 1 camera 25 -15 0.6", 1);
        var want = Params(Objects);
        want.MathPlane3DCameraTheta += 25 * Math.PI / 180;
        want.MathPlane3DCameraPhi += 15 * Math.PI / 180;
        want.MathPlane3DCameraDistance *= 0.6;
        Assert.Equal(Render(want), Render(scripted));
    }

    [Fact]
    public void Render_AFinishedDraw_IsTheVisibleObject_AndAHalfDrawIsNeither()
    {
        string hidden = "v1; segment s -2 0 0 2 0 0 #009E73 hidden; curve c \"cos(t)\" \"sin(t)\" \"t/4\" 0 6 #E69F00 hidden";
        string shown = "v1; segment s -2 0 0 2 0 0 #009E73; curve c \"cos(t)\" \"sin(t)\" \"t/4\" 0 6 #E69F00";
        string steps = "; step 2 draw s; with draw c";
        Assert.Equal(Render(Params(shown)), Render(Params(hidden + steps, 2)));
        var half = Render(Params(hidden + steps, 1));
        Assert.NotEqual(Render(Params(shown)), half);
        Assert.NotEqual(Render(Params(hidden)), half);
    }

    [Fact]
    public void Render_ACaption_DrawsAtTheBottom()
    {
        var plain = Render(Params(Objects));
        var cap = Render(Params(Objects + "; step 1 caption \"Hello\"", 1));
        int bottom = Enumerable.Range(H * 3 / 4, H / 4).SelectMany(y => Enumerable.Range(0, W).Select(x => y * W + x))
                               .Count(i => plain[i] != cap[i]);
        Assert.True(bottom > 50, $"{bottom} caption pixels");
    }

    [Fact]
    public void Calculator_ReportsTheDuration_AndTheScriptCamera()
    {
        var calc = new MathPlane3DCalculator(W, H) { Zoom = 1, FractalParameters = Params(Objects + "; step 2 camera 10 0; step 1.5 wait", 1) };
        calc.Calculate();
        Assert.Equal(3.5, calc.LastScriptDuration);
        Assert.False(calc.LastScriptCamera.IsIdentity);
    }

    // ── The clock as a --param ──

    [Fact]
    public void ScriptTime_IsInTheSnapshot_WhenTheSceneHasAScript_AndRoundTripsTheBatchParser()
    {
        var plain = Params(Objects);
        Assert.DoesNotContain(RegionFractalParams.Snapshot(FractalType.MathPlane3D, plain)!.ToKeyValues(), kv => kv.Key == "MathPlane3DScriptTime");

        var p = Params(Objects + "; step 3 hide w", 1.25);
        var pairs = RegionFractalParams.Snapshot(FractalType.MathPlane3D, p)!.ToKeyValues();
        Assert.Contains(pairs, kv => kv.Key == "MathPlane3DScriptTime" && kv.Value == "1.25");

        var args = new List<string> { "--fractal", "MathPlane3D", "--x", "0", "--y", "0", "--zoom", "1", "--out", "o.png" };
        foreach (var kv in pairs) { args.Add("--param"); args.Add(kv.Key + "=" + kv.Value); }
        Assert.True(BatchOptions.TryParse(args.ToArray(), 0, out var o, out var perr), perr);
        var fresh = new FractalParameters();
        RegionFractalParams.FromKeyValues(o.Params, FractalType.MathPlane3D, out var ferr)!.ApplyTo(fresh);
        Assert.Null(ferr);
        Assert.Equal(1.25, fresh.MathPlane3DScriptTime);
        Assert.Equal(Render(p), Render(fresh));   // the camera rides Cam3D*, the clock MathPlane3DScriptTime
    }

    [Fact]
    public void ScriptTime_IsAnimatable_AndCloned()
    {
        Assert.Contains(FractalAnimatableParamsMap.For(FractalType.MathPlane3D), d => d.ParamName == "MathPlane3DScriptTime");
        var p = new FractalParameters { MathPlane3DScriptTime = 2.5 };
        Assert.Equal(2.5, p.Clone().MathPlane3DScriptTime);
    }

    [Fact]
    public void LoadingADemo_StartsItsScriptAtZero()
    {
        var p = new FractalParameters { MathPlane3DScriptTime = 4 };
        MathPlane3DPresets.All[0].Apply(p);
        Assert.Equal(0, p.MathPlane3DScriptTime);
    }

    // ── Video and Scene Editor plumbing ──

    [Fact]
    public void ScriptMotion_PlaysA3DScript()
    {
        Assert.Equal(VideoMotionKind.Script, VideoMotionPlan.Resolve(FractalType.MathPlane3D, VideoMotionMode.Auto, out var n, hasScript: true));
        Assert.Null(n);
        Assert.Equal(VideoMotionKind.Script, VideoMotionPlan.Resolve(FractalType.MathPlane3D, VideoMotionMode.Script, out _, hasScript: true));
        VideoMotionPlan.Resolve(FractalType.MathPlane3D, VideoMotionMode.Script, out var note);
        Assert.Contains("Math Plane 3D scene has no script", note);
        Assert.Equal(VideoMotionPlan.Resolve(FractalType.MathPlane3D, VideoMotionMode.Auto, out _),
                     VideoMotionPlan.Resolve(FractalType.MathPlane3D, VideoMotionMode.Auto, out _, hasScript: false));
    }

    [Fact]
    public void SceneShotScript_KnowsBothFamilies()
    {
        var p3 = Params(Objects + "; step 2 hide w; step 0.5 wait");
        Assert.True(SceneShotScript.HasScript(FractalType.MathPlane3D, p3));
        Assert.Equal(2.5, SceneShotScript.ScriptSeconds(FractalType.MathPlane3D, p3));
        Assert.False(SceneShotScript.HasScript(FractalType.MathPlane3D, Params(Objects)));
        Assert.False(SceneShotScript.HasScript(FractalType.Mandelbulb, p3));
        var shot = new SceneShot();
        Assert.True(SceneShotScript.Plays(shot, FractalType.MathPlane3D, p3));
        shot.PlayScript = false;
        Assert.False(SceneShotScript.Plays(shot, FractalType.MathPlane3D, p3));

        SceneShotScript.SetTime(FractalType.MathPlane3D, p3, 1.5);
        Assert.Equal((1.5, 0.0), (p3.MathPlane3DScriptTime, p3.MathPlaneScriptTime));
        SceneShotScript.SetTime(FractalType.MathPlane, p3, 0.75);
        Assert.Equal((1.5, 0.75), (p3.MathPlane3DScriptTime, p3.MathPlaneScriptTime));
        Assert.Equal(1.5, SceneShotScript.GetTime(FractalType.MathPlane3D, p3));

        // 2D behaviour is unchanged.
        var p2 = new FractalParameters { MathPlaneScene = "v1; point A 0 0 hidden; step 1 show A" };
        Assert.Equal(SceneShotScript.Plays(new SceneShot(), FractalType.MathPlane, p2.MathPlaneScene),
                     SceneShotScript.Plays(new SceneShot(), FractalType.MathPlane, p2));
    }

    // ── The section (the strip's VM side) ──

    private static (MathPlane3DSectionViewModel Vm, FractalViewState View) Rig(string scene)
    {
        var view = new FractalViewState { FractalType = FractalType.MathPlane3D, Zoom = 1 };
        view.FractalParameters.MathPlane3DScene = scene;
        var vm = new MathPlane3DSectionViewModel(view, () => { }, () => view.FractalType = FractalType.MathPlane3D);
        return (vm, view);
    }

    [Fact]
    public void TheStrip_ListsTheSteps_PlaysAndClamps()
    {
        var (vm, view) = Rig(Objects + "; step 1 hide w; with draw s; step 2 move a 0 0 2");
        IMathPlaneScriptStrip strip = vm;
        Assert.True(strip.HasScript);
        Assert.Equal(3, strip.ScriptRows.Count);
        Assert.Equal(3, strip.ScriptDuration);
        Assert.Equal(new[] { 0.0, 1, 3 }, strip.ScriptMarkers);
        strip.ScriptTime = 99;
        Assert.Equal(3, view.FractalParameters.MathPlane3DScriptTime);
        strip.ScriptTime = 0;

        vm.PlayScript(startTimer: false);
        vm.AdvanceScript(1.5);
        Assert.Equal(1.5, strip.ScriptTime);
        Assert.Equal(new[] { false, false, true }, strip.ScriptRows.Select(r => r.IsCurrent));
        vm.AdvanceScript(10);
        Assert.Equal(3, strip.ScriptTime);
        Assert.False(vm.IsScriptPlaying);
        strip.SelectedScriptRow = strip.ScriptRows[2];
        Assert.Equal(1, strip.ScriptTime);
        strip.RestartScriptCommand.Execute().Subscribe();
        Assert.Equal(0, strip.ScriptTime);
    }

    [Fact]
    public void MidScript_TheRenderToolsWait_ForRestart()
    {
        var (vm, view) = Rig("v1; point a 0 0 0; step 2 move a 1 0 0");
        vm.SetView(MathPlane3DViewPreset.Front);
        vm.ActiveTool = MathPlane3DTool.Point;
        var cam = MathPlane3DCamera.For(view.FractalParameters, 1, 400, 300);
        var q = cam.Project(0, 0, 1)!.Value;
        var click = new PointerInput((int)q.X, (int)q.Y, 400, 300, PointerButton.Left, InputModifiers.Shift);

        vm.ScriptTime = 1;
        Assert.Contains("Restart", vm.ToolHint);
        vm.OnPointerDown(click); vm.OnPointerUp(click);
        Assert.Single(Parse(view.FractalParameters.MathPlane3DScene).Objects);

        vm.ScriptTime = 0;
        vm.OnPointerDown(click); vm.OnPointerUp(click);
        var s = Parse(view.FractalParameters.MathPlane3DScene);
        Assert.Equal(2, s.Objects.Count);
        Assert.Single(s.Steps);   // an edit keeps the script
    }

    [Fact]
    public void TheVideoButton_RaisesTheRequest()
    {
        var (vm, _) = Rig(Objects + "; step 1 hide w");
        int raised = 0;
        vm.ScriptVideoRequested += () => raised++;
        vm.ScriptVideoCommand.Execute().Subscribe();
        Assert.Equal(1, raised);
    }

    [Fact]
    public void TheVideoSeed_CarriesTheScript_AndParses()
    {
        var p = Params(Objects + "; step 1 hide w");
        var report = BatchCommandBuilder.BuildWithReport(new BatchCommandSnapshot
        {
            Fractal = FractalType.MathPlane3D, CenterX = 0, CenterY = 0, Zoom = 1, Parameters = p,
            FamilyParams = RegionFractalParams.Snapshot(FractalType.MathPlane3D, p)!.ToKeyValues(),
        });
        var args = report.Args.Concat(BatchCommandBuilder.ScriptVideoArgs()).ToArray();
        Assert.True(BatchOptions.TryParse(args, 0, out var o, out var err), err);
        Assert.Equal(VideoMotionMode.Script, o.VideoMotion);
        var fresh = new FractalParameters();
        RegionFractalParams.FromKeyValues(o.Params, FractalType.MathPlane3D, out _)!.ApplyTo(fresh);
        Assert.Single(Parse(fresh.MathPlane3DScene).Steps);
    }

    // ── Demos ──

    [Fact]
    public void ScriptedDemos_OnePerTopic_PlayToAChangedPicture()
    {
        var scripted = MathPlane3DPresets.All.Where(d => d.Name.StartsWith("Scripted:", StringComparison.Ordinal)).ToList();
        Assert.Equal(MathPlane3DPresets.Topics, scripted.Select(MathPlane3DPresets.TopicOf));
        foreach (var d in MathPlane3DPresets.All)
        {
            var s = Parse(d.Scene);
            Assert.Equal(scripted.Contains(d), s.Steps.Count > 0);
        }
        foreach (var d in scripted)
        {
            var p = new FractalParameters();
            d.Apply(p);
            double dur = MathPlane3DScript.Duration(Parse(d.Scene));
            Assert.InRange(dur, 3, 15);
            var start = Render(p);
            p.MathPlane3DScriptTime = dur;
            Assert.NotEqual(start, Render(p));
        }
    }
}
