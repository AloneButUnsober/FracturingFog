// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2087 — Math Studio: the Transform presets, the property card, drag-to-reorder,
// the expression field, the demo topics, Fit scene, the render tools and Undo after
// an open. Card edits are checked the independent way: the scene text they leave
// parses, survives --param MathPlaneScene through the batch parser, and holds the
// typed number.

using System;
using System.Collections.Generic;
using System.Linq;
using FracturingFog;
using FracturingFog.Batch;
using FracturingFog.Cli;
using FracturingFog.Input;
using FracturingFog.Models;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.ViewState;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class MathStudio2087Tests
{
    private const int W = 800, H = 450;

    private static (MathPlaneSectionViewModel Vm, FractalViewState View) Rig(string scene)
    {
        var view = new FractalViewState { FractalType = FractalType.MathPlane, CenterX = 0, CenterY = 0, Zoom = 1 };
        view.FractalParameters.MathPlaneScene = scene;
        var vm = new MathPlaneSectionViewModel(view, () => { }, () => { });
        return (vm, view);
    }

    private static MathPlaneScene Parse(string text)
    {
        Assert.True(MathPlaneScene.TryParse(text, out var s, out var err), err?.Message);
        return s!;
    }

    /// <summary>The pixel of world (x, y) for the rig's view (centre 0, 0, zoom 1).</summary>
    private static PointerInput At(double x, double y, PointerButton b = PointerButton.Left, InputModifiers m = InputModifiers.None)
    {
        double pitch = MathPlaneSceneEdit.Pitch(W, H, 1);
        return new PointerInput((int)Math.Round(W / 2.0 + x / pitch), (int)Math.Round(H / 2.0 - y / pitch), W, H, b, m);
    }

    // ── Transform presets ──

    [Theory]
    [InlineData(MathPlaneMapPreset.Rotate, 90)]
    [InlineData(MathPlaneMapPreset.Rotate, -45)]
    [InlineData(MathPlaneMapPreset.Scale, 2)]
    [InlineData(MathPlaneMapPreset.Scale, -0.5)]
    [InlineData(MathPlaneMapPreset.Shear, 1.5)]
    [InlineData(MathPlaneMapPreset.Reflect, 30)]
    [InlineData(MathPlaneMapPreset.Projection, 60)]
    public void MapPreset_BuildThenInfer_GivesThePresetBack(MathPlaneMapPreset preset, double value)
    {
        var m = MathPlaneMapBuilder.Build(preset, value);
        var (p, v) = MathPlaneMapBuilder.Infer(m);
        Assert.Equal(preset, p);
        Assert.Equal(value, v, 6);
    }

    [Fact]
    public void MapPreset_MatricesHaveTheirDefiningProperties()
    {
        // Independent of Build's formulas: rotations keep lengths and det 1; reflections
        // are involutions with det -1; projections are idempotent with det 0.
        var r = MathPlaneMapBuilder.Build(MathPlaneMapPreset.Rotate, 37);
        Assert.Equal(1, r.Det, 9);
        Assert.Equal(1, Math.Sqrt(r.A * r.A + r.C * r.C), 9);
        var f = MathPlaneMapBuilder.Build(MathPlaneMapPreset.Reflect, 25);
        Assert.Equal(-1, f.Det, 9);
        var ff = Mul(f, f);
        Assert.Equal(1, ff.A, 9); Assert.Equal(0, ff.B, 9); Assert.Equal(0, ff.C, 9); Assert.Equal(1, ff.D, 9);
        var pr = MathPlaneMapBuilder.Build(MathPlaneMapPreset.Projection, 70);
        var pp = Mul(pr, pr);
        Assert.Equal(0, pr.Det, 9);
        Assert.Equal(pr.A, pp.A, 9); Assert.Equal(pr.B, pp.B, 9); Assert.Equal(pr.C, pp.C, 9); Assert.Equal(pr.D, pp.D, 9);
        Assert.Equal(MathPlaneMapPreset.Custom, MathPlaneMapBuilder.Infer(new Mat2(1, 2, 3, 4)).Preset);
        Assert.Equal(MathPlaneMapPreset.Identity, MathPlaneMapBuilder.Infer(Mat2.Identity).Preset);
    }

    private static Mat2 Mul(Mat2 x, Mat2 y)
        => new(x.A * y.A + x.B * y.C, x.A * y.B + x.B * y.D, x.C * y.A + x.D * y.C, x.C * y.B + x.D * y.D);

    [Fact]
    public void TransformTab_SliderBuildsM_AndTypingACellMakesItCustom()
    {
        var (vm, view) = Rig("v1; vector u 1 0");
        vm.SetMapPreset(MathPlaneMapPreset.Rotate);
        Assert.Equal(MathPlaneMapPreset.Rotate, vm.ActiveMapPreset);
        vm.MapPresetValue = 90;
        var p = view.FractalParameters;
        Assert.Equal(MathPlaneMapMode.Matrix, p.MathPlaneMapMode);
        Assert.Equal(0, p.MathPlaneM11, 9); Assert.Equal(-1, p.MathPlaneM12, 9);
        Assert.Equal(1, p.MathPlaneM21, 9); Assert.Equal(0, p.MathPlaneM22, 9);
        vm.M12 = -2;
        Assert.Equal(MathPlaneMapPreset.Custom, vm.ActiveMapPreset);
        vm.SetBasis(0, 2, 0.5);
        Assert.Equal(2, p.MathPlaneM11); Assert.Equal(0.5, p.MathPlaneM21);
        Assert.Equal(MathPlaneMapPreset.Custom, vm.ActiveMapPreset);
    }

    // ── Property card ──

    [Fact]
    public void Fields_VectorTailBackToOrigin_DropsFrom()
    {
        var o = Parse("v1; vector u 2 1.5 from 1 1").Objects[0];
        var f = MathPlaneStudioEdit.Fields(o);
        Assert.Equal(new[] { "dx", "dy", "x0", "y0" }, f.Select(x => x.Label));
        Assert.Equal(new[] { 2, 1.5, 1, 1 }, f.Select(x => MathPlaneStudioEdit.Get(o, x)));
        o = MathPlaneStudioEdit.Set(o, f[2], 0);
        Assert.True(o.HasFrom);
        o = MathPlaneStudioEdit.Set(o, f[3], 0);
        Assert.False(o.HasFrom);
        Assert.Equal(2, o.Coords.Count);
        Assert.Equal(new[] { 2, 1.5 }, o.Coords);
    }

    [Fact]
    public void Card_WriteBack_RoundTripsThroughBatchParam()
    {
        var (vm, view) = Rig("v1; point A 1 1; segment s 0 0 2 2; polyline p 0 0 1 1 2 0");
        vm.SelectedIndex = 1;
        var end = vm.CardGroups.Single(g => g.Title == "END").Items.Single(i => i.Label == "y2");
        end.Value = -3.25;
        vm.SelectedIndex = 2;
        var v2 = vm.CardGroups.Single(g => g.Title == "VERTEX 2").Items.Single(i => i.Label == "x");
        v2.Nudge(2);   // scrub two steps

        string text = view.FractalParameters.MathPlaneScene;
        var args = new[] { "--fractal", "MathPlane", "--x", "0", "--y", "0", "--zoom", "1", "--out", "o.png",
                           "--param", "MathPlaneScene=" + text };
        Assert.True(BatchOptions.TryParse(args, 0, out var o, out var perr), perr);
        var fresh = new FractalParameters { MathPlaneScene = "" };
        RegionFractalParams.FromKeyValues(o.Params, FractalType.MathPlane, out var ferr)!.ApplyTo(fresh);
        Assert.Null(ferr);
        var s = Parse(fresh.MathPlaneScene);
        Assert.Equal(-3.25, s.Objects[1].Coords[3]);
        Assert.Equal(1 + 2 * end.Increment, s.Objects[2].Coords[2], 9);
        Assert.Equal(new[] { 1.0, 1.0 }, s.Objects[0].Coords);
    }

    [Fact]
    public void Card_SameShape_KeepsTheBoxesAndUpdatesTheirValues()
    {
        var (vm, _) = Rig("v1; point A 1 1; point B 2 2");
        vm.SelectedIndex = 0;
        var box = vm.CardGroups[0].Items[0];
        vm.SelectedIndex = 1;
        Assert.Same(box, vm.CardGroups[0].Items[0]);
        Assert.Equal(2, box.Value);
    }

    [Fact]
    public void Polyline_AddAndRemoveVertex_KeepsTwo()
    {
        var o = Parse("v1; polyline p 0 0 1 1").Objects[0];
        var more = MathPlaneStudioEdit.AddVertex(o);
        Assert.Equal(3, more.PointCount);
        Assert.Equal((2.0, 2.0), more.Point(2));
        Assert.Equal(2, MathPlaneStudioEdit.RemoveVertex(MathPlaneStudioEdit.RemoveVertex(more, 2), 0).PointCount);
    }

    // ── Object list ──

    [Fact]
    public void MoveObject_ReordersTheSceneText_AndKeepsTheMovedSelected()
    {
        var (vm, view) = Rig("v1; point A 1 1; point B 2 2; point C 3 3");
        vm.MoveObject(0, 2);
        var s = Parse(view.FractalParameters.MathPlaneScene);
        Assert.Equal(new[] { "B", "C", "A" }, s.Objects.Select(o => o.Name));
        Assert.Equal(2, vm.SelectedIndex);
        Assert.Equal(new[] { "B", "C", "A" }, vm.ObjectRows.Select(r => r.Name));
        Assert.True(vm.ObjectRows[2].IsSelected);
    }

    [Fact]
    public void Duplicate_And_ToggleVisible_WriteTheScene()
    {
        var (vm, view) = Rig("v1; vector u 1 2");
        vm.DuplicateObject(0);
        var s = Parse(view.FractalParameters.MathPlaneScene);
        Assert.Equal(2, s.Objects.Count);
        Assert.NotEqual(s.Objects[0].Name, s.Objects[1].Name);
        Assert.Equal(s.Objects[0].Coords, s.Objects[1].Coords);
        vm.ToggleVisibleCommand.Execute(vm.ObjectRows[1]).Subscribe();
        Assert.False(Parse(view.FractalParameters.MathPlaneScene).Objects[1].Visible);
        Assert.Equal("○", vm.ObjectRows[1].EyeGlyph);
    }

    // ── Expression field ──

    [Fact]
    public void CheckExpression_OffersDidYouMean_AndApplyFixParses()
    {
        var c = MathPlaneStudioEdit.CheckExpression("sinn(x)", MathPlaneObjectKind.Curve, MathPlaneCurveKind.Explicit);
        Assert.False(c.Ok);
        Assert.Equal("sin", c.Fix);
        var fixedText = MathPlaneStudioEdit.ApplyFix("sinn(x)", c);
        Assert.Equal("sin(x)", fixedText);
        Assert.True(MathPlaneStudioEdit.CheckExpression(fixedText, MathPlaneObjectKind.Curve, MathPlaneCurveKind.Explicit).Ok);
        // A variable the kind does not have is refused (polar curves are in theta).
        Assert.False(MathPlaneStudioEdit.CheckExpression("x + 1", MathPlaneObjectKind.Curve, MathPlaneCurveKind.Polar).Ok);
        Assert.True(MathPlaneStudioEdit.CheckExpression("1 + cos(theta)", MathPlaneObjectKind.Curve, MathPlaneCurveKind.Polar).Ok);
    }

    [Fact]
    public void Examples_AreTheAddStarters()
    {
        // Independent: the "+ kind" buttons' objects carry the same text.
        var (vm, view) = Rig("v1");
        vm.AddFunctionCommand.Execute().Subscribe();
        vm.AddParametricCommand.Execute().Subscribe();
        vm.AddPolarCommand.Execute().Subscribe();
        vm.AddImplicitCommand.Execute().Subscribe();
        vm.AddRegionCommand.Execute().Subscribe();
        var added = Parse(view.FractalParameters.MathPlaneScene).Objects;
        Assert.Equal(added.Select(o => string.Join("|", o.Expressions)),
                     MathPlaneStudioEdit.Examples.Select(x => string.Join("|", x.Sources)));
    }

    [Fact]
    public void SwitchingKind_KeepsTheText()
    {
        var (vm, view) = Rig("v1; curve f explicit \"cos(x)\"");
        vm.SelectedIndex = 0;
        vm.ExprCurveKind = MathPlaneCurveKind.Parametric;
        Assert.Equal("cos(x)", vm.ExprDraft);
        // cos(x) is not a function of t: the switch stays a draft (kind and text kept in
        // the field, with its message); the scene is not written yet.
        Assert.False(vm.ExprOk);
        Assert.True(vm.ExprPending);
        var o = Parse(view.FractalParameters.MathPlaneScene).Objects[0];
        Assert.Equal(MathPlaneCurveKind.Explicit, o.CurveKind);
        vm.ExprDraft = "cos(t)";
        Assert.True(vm.CommitExpression());
        o = Parse(view.FractalParameters.MathPlaneScene).Objects[0];
        Assert.Equal(MathPlaneCurveKind.Parametric, o.CurveKind);
        Assert.Equal(new[] { "cos(t)", "t" }, o.Expressions);
        Assert.NotNull(o.Domain);
    }

    [Fact]
    public void BadDraft_IsNotWritten()
    {
        var (vm, view) = Rig("v1; curve f explicit \"sin(x)\"");
        string before = view.FractalParameters.MathPlaneScene;
        vm.SelectedIndex = 0;
        vm.ExprDraft = "sin(x";
        Assert.False(vm.ExprOk);
        Assert.False(vm.CommitExpression());
        Assert.Equal(before, view.FractalParameters.MathPlaneScene);
        Assert.NotNull(vm.ExprMessage);
    }

    // ── Demos ──

    [Fact]
    public void EveryDemo_HasATopicFromTheList_AndEveryTopicHasDemos()
    {
        Assert.All(MathPlanePresets.All, d => Assert.Contains(MathPlanePresets.TopicOf(d), MathPlanePresets.Topics));
        Assert.Equal("", MathPlanePresets.TopicOf(MathPlanePresets.All[0] with { Name = "mine" }));
        Assert.All(MathPlanePresets.Topics, t => Assert.Contains(MathPlanePresets.All, d => MathPlanePresets.TopicOf(d) == t));
        var (vm, _) = Rig("v1");
        Assert.Equal(MathPlanePresets.All.Count, vm.DemoRows.Count(r => r.IsDemo));
        Assert.Equal(MathPlanePresets.Topics.Count, vm.DemoRows.Count(r => r.IsHeader));
        vm.DemoFilter = "cobweb";
        Assert.All(vm.DemoRows.Where(r => r.IsDemo), r =>
            Assert.True(r.Demo!.Name.Contains("cobweb", StringComparison.OrdinalIgnoreCase)
                        || r.Demo.Idea.Contains("cobweb", StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public void OpeningADemo_CanBeUndone()
    {
        var (vm, view) = Rig("v1; point Mine 1 2");
        view.FractalParameters.MathPlaneM11 = 3;
        string mine = view.FractalParameters.MathPlaneScene;
        var demo = MathPlanePresets.All.First(d => MathPlanePresets.TopicOf(d) == "Linear maps");
        vm.Open(demo, demo.Name, play: false);
        Assert.Equal(demo.Scene, view.FractalParameters.MathPlaneScene);
        Assert.Equal(demo.Name, vm.SceneTitle);
        Assert.True(vm.CanUndoOpen);
        Assert.True(vm.UndoOpen());
        Assert.Equal(mine, view.FractalParameters.MathPlaneScene);
        Assert.Equal(3, view.FractalParameters.MathPlaneM11);
        Assert.False(vm.CanUndoOpen);
        Assert.False(vm.UndoOpen());
    }

    // ── Fit scene ──

    [Theory]
    [InlineData("v1; point A 10 5; point B 14 -3")]
    [InlineData("v1; vector u 3 4 from -6 -2")]
    [InlineData("v1; point A 0.1 0.1")]
    public void Fit_ShowsEveryObject(string scene)
    {
        var s = Parse(scene);
        var box = MathPlaneStudioEdit.Bounds(s)!.Value;
        var (x, y, zoom) = MathPlaneStudioEdit.Fit(box, (double)W / H);
        double pitch = MathPlaneSceneEdit.Pitch(W, H, zoom);
        double hw = W / 2.0 * pitch, hh = H / 2.0 * pitch;
        foreach (var o in s.Objects)
            for (int k = 0; k < (o.Kind == MathPlaneObjectKind.Vector ? 2 : MathPlaneSceneEdit.HandleCount(o)); k++)
            {
                var (px, py) = MathPlaneSceneEdit.HandlePosition(o, k);
                Assert.InRange(px, x - hw, x + hw);
                Assert.InRange(py, y - hh, y + hh);
            }
    }

    // ── Layout guards ──

    [Fact]
    public void Panel_HasTheFiveTabs_TheCPicker_AndTheStudioWindow()
    {
        string root = ParamFormXaml.RepoRoot();
        string panel = System.IO.File.ReadAllText(System.IO.Path.Combine(root, "UI.Avalonia", "Views", "MathPlanePanel.axaml"));
        foreach (var tab in new[] { "Start", "Objects", "Transform", "Explore", "Display" })
            Assert.Contains($"x:Name=\"Tab{tab}\"", panel);
        Assert.Contains("Caption=\"Pick on Mandelbrot…\"", panel);
        Assert.Contains("Header=\"Edit scene text\"", panel);
        Assert.DoesNotContain("Edit on the render", panel);
        Assert.DoesNotContain("MoveUpCommand", panel);
        string section = System.IO.File.ReadAllText(System.IO.Path.Combine(root, "UI.Avalonia", "Views", "ControlCenterSections", "MathPlaneSectionView.axaml"));
        Assert.Contains("<v:MathPlanePanel", section);
        Assert.Contains("OpenStudioCommand", section);
        string main = System.IO.File.ReadAllText(System.IO.Path.Combine(root, "UI.Avalonia", "Views", "MainWindow.axaml.cs"));
        Assert.Contains("new MathStudioView(), \"MathStudio\"", main);
        string studio = System.IO.File.ReadAllText(System.IO.Path.Combine(root, "UI.Avalonia", "Views", "MathStudioView.cs"));
        Assert.Contains("IDockedRenderClient", studio);
        Assert.Contains("Key.Escape", studio);
    }

    [Fact]
    public void OpenStudio_RaisesTheRequest()
    {
        var (vm, _) = Rig("v1");
        int n = 0;
        vm.StudioRequested += () => n++;
        vm.OpenStudioCommand.Execute().Subscribe();
        Assert.Equal(1, n);
        Assert.Equal(36, (int)WindowRole.MathStudio);
    }

    // ── Tools on the render ──

    [Fact]
    public void PointTool_PressAddsAPointThere()
    {
        var (vm, view) = Rig("v1");
        vm.ActiveTool = MathPlaneTool.Point;
        Assert.True(vm.OnPointerDown(At(1, 0.5)));
        vm.OnPointerUp(At(1, 0.5));
        var o = Parse(view.FractalParameters.MathPlaneScene).Objects.Single();
        Assert.Equal(MathPlaneObjectKind.Point, o.Kind);
        double tol = MathPlaneSceneEdit.Pitch(W, H, 1);
        Assert.InRange(o.Coords[0], 1 - tol, 1 + tol);
        Assert.InRange(o.Coords[1], 0.5 - tol, 0.5 + tol);
    }

    [Fact]
    public void VectorTool_DragFromTailToTip_AndShowsTheReadout()
    {
        var (vm, view) = Rig("v1");
        vm.ActiveTool = MathPlaneTool.Vector;
        Assert.True(vm.OnPointerDown(At(1, 1)));
        vm.OnPointerMove(At(3, 2.5));
        Assert.NotNull(vm.DragReadout);
        Assert.Contains("|", vm.DragReadout);
        vm.OnPointerUp(At(3, 2.5));
        Assert.Null(vm.DragReadout);
        var o = Parse(view.FractalParameters.MathPlaneScene).Objects.Single();
        Assert.Equal(MathPlaneObjectKind.Vector, o.Kind);
        double tol = 2 * MathPlaneSceneEdit.Pitch(W, H, 1);
        var (tx, ty) = o.Tail;
        Assert.InRange(tx, 1 - tol, 1 + tol); Assert.InRange(ty, 1 - tol, 1 + tol);
        Assert.InRange(o.Coords[0], 2 - tol, 2 + tol); Assert.InRange(o.Coords[1], 1.5 - tol, 1.5 + tol);
    }

    [Fact]
    public void SegmentTool_AClickWithoutDrag_GetsALength()
    {
        var (vm, view) = Rig("v1");
        vm.ActiveTool = MathPlaneTool.Segment;
        vm.OnPointerDown(At(0, 0));
        vm.OnPointerUp(At(0, 0));
        var o = Parse(view.FractalParameters.MathPlaneScene).Objects.Single();
        Assert.Equal(MathPlaneObjectKind.Segment, o.Kind);
        Assert.True(Math.Abs(o.Coords[2] - o.Coords[0]) + Math.Abs(o.Coords[3] - o.Coords[1]) > 0);
    }

    [Fact]
    public void PolylineTool_ClicksAddVertices_EscFinishesAndSelects()
    {
        var (vm, view) = Rig("v1");
        vm.ActiveTool = MathPlaneTool.Polyline;
        foreach (var (x, y) in new[] { (0.0, 0.0), (1.0, 1.0), (2.0, 0.0) })
        {
            vm.OnPointerDown(At(x, y));
            vm.OnPointerUp(At(x, y));
        }
        Assert.True(vm.OnKey(new KeyInput(InputKey.Escape, InputModifiers.None, W, H)));
        Assert.Equal(MathPlaneTool.Select, vm.ActiveTool);
        var o = Parse(view.FractalParameters.MathPlaneScene).Objects.Single();
        Assert.Equal(MathPlaneObjectKind.Polyline, o.Kind);
        Assert.Equal(3, o.PointCount);
        double tol = 2 * MathPlaneSceneEdit.Pitch(W, H, 1);
        Assert.InRange(o.Point(2).X, 2 - tol, 2 + tol);
    }

    [Fact]
    public void PanTool_NeverClaimsThePress_AndCanvasEditingFollowsIt()
    {
        var (vm, view) = Rig("v1; point A 0 0");
        vm.ActiveTool = MathPlaneTool.Pan;
        Assert.False(vm.CanvasEditing);
        Assert.False(vm.OnPointerDown(At(0, 0)));
        vm.CanvasEditing = true;
        Assert.Equal(MathPlaneTool.Select, vm.ActiveTool);
        Assert.True(vm.OnPointerDown(At(0, 0)));   // the point's handle
        vm.OnPointerUp(At(0, 0));
        Assert.Single(Parse(view.FractalParameters.MathPlaneScene).Objects);
    }

    [Fact]
    public void Tools_AreOffMidScript()
    {
        var (vm, view) = Rig("v1; point A 0 0; step 1 move A 1 1");
        vm.ScriptTime = 0.5;
        vm.ActiveTool = MathPlaneTool.Point;
        Assert.False(vm.OnPointerDown(At(2, 2)));
        Assert.Contains("0 s", vm.ToolHint);
        Assert.Single(Parse(view.FractalParameters.MathPlaneScene).Objects);
    }
}
