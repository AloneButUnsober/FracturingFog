// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2088 — Math Studio 3D: the 3D Transform presets, the demo topics, My scenes for 3D
// (store, capture, batch parity), the view cube, Frame selection, the render tools and
// Move in, Undo after an open, and the fractal object's Params form writing KEY=VALUE.
// Presets are checked by their defining properties (orthogonal / involution / fixed
// axis), not by re-deriving Build's formulas; saved scenes by what the batch parser
// reproduces from their --param list.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FracturingFog;
using FracturingFog.Batch;
using FracturingFog.Calculators;
using FracturingFog.Cli;
using FracturingFog.Input;
using FracturingFog.Models;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.ViewState;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class MathStudio3D2088Tests
{
    private const int W = 800, H = 450;

    internal static (MathPlane3DSectionViewModel Vm, FractalViewState View) Rig(string scene, string? storePath = null)
    {
        var view = new FractalViewState { FractalType = FractalType.MathPlane3D, Zoom = 1 };
        view.FractalParameters.MathPlane3DScene = scene;
        var vm = new MathPlane3DSectionViewModel(view, () => { }, () => view.FractalType = FractalType.MathPlane3D);
        var store = new MathPlane3DSceneStore(storePath ?? Path.Combine(Path.GetTempPath(), "ff2088-" + Guid.NewGuid().ToString("N") + ".json"));
        vm.SceneStore = store;
        return (vm, view);
    }

    private static MathPlane3DScene Parse(string text)
    {
        Assert.True(MathPlane3DScene.TryParse(text, out var s, out var err), err?.Message);
        return s!;
    }

    /// <summary>The pixel where world point (x, y, z) is drawn, for the rig's camera.</summary>
    private static PointerInput At(FractalViewState v, double x, double y, double z, InputModifiers m = InputModifiers.Shift)
    {
        var cam = MathPlane3DCamera.For(v.FractalParameters, v.Zoom, W, H);
        var q = cam.Project(x, y, z)!.Value;
        return new PointerInput((int)Math.Floor(q.X), (int)Math.Floor(q.Y), W, H, PointerButton.Left, m);
    }

    private static void Near((double X, double Y, double Z) want, IReadOnlyList<double> c, int at, double tol = 1e-9)
    {
        Assert.Equal(want.X, c[at], tol);
        Assert.Equal(want.Y, c[at + 1], tol);
        Assert.Equal(want.Z, c[at + 2], tol);
    }

    // ── Transform presets ──

    [Theory]
    [InlineData(MathPlane3DMapPreset.RotateX, 30)]
    [InlineData(MathPlane3DMapPreset.RotateY, -60)]
    [InlineData(MathPlane3DMapPreset.RotateZ, 135)]
    [InlineData(MathPlane3DMapPreset.Scale, 1.5)]
    [InlineData(MathPlane3DMapPreset.Scale, -0.5)]
    [InlineData(MathPlane3DMapPreset.Shear, -0.7)]
    [InlineData(MathPlane3DMapPreset.Reflect, 30)]
    [InlineData(MathPlane3DMapPreset.Reflect, 120)]
    [InlineData(MathPlane3DMapPreset.KifsFold, 2)]
    [InlineData(MathPlane3DMapPreset.KifsFold, 1)]
    public void MapPreset_BuildThenInfer_GivesThePresetBack(MathPlane3DMapPreset preset, double value)
    {
        var (p, v) = MathPlane3DMapBuilder.Infer(MathPlane3DMapBuilder.Build(preset, value));
        Assert.Equal(preset, p);
        Assert.Equal(value, v, 6);
    }

    [Theory]
    [InlineData(MathPlane3DMapPreset.RotateX, 0)]
    [InlineData(MathPlane3DMapPreset.RotateY, 1)]
    [InlineData(MathPlane3DMapPreset.RotateZ, 2)]
    public void Rotations_AreOrthogonal_Det1_AndFixTheirAxis(MathPlane3DMapPreset preset, int axis)
    {
        var r = MathPlane3DMapBuilder.Build(preset, 37);
        Assert.Equal(1, r.Det, 9);
        var rtr = r.Transposed() * r;
        Assert.True((rtr + (-1) * Mat3.Identity).Norm < 1e-9);
        var e = axis == 0 ? (1.0, 0.0, 0.0) : axis == 1 ? (0.0, 1.0, 0.0) : (0.0, 0.0, 1.0);
        var fixedAxis = r.Apply(e);
        Assert.Equal(e, (Math.Round(fixedAxis.X, 12), Math.Round(fixedAxis.Y, 12), Math.Round(fixedAxis.Z, 12)));
    }

    [Fact]
    public void QuarterTurns_MatchTheDemosMatrices_AndTurnAnticlockwise()
    {
        Assert.Equal(MathPlane3DPresets.RotX, MathPlane3DMapBuilder.Build(MathPlane3DMapPreset.RotateX, 90));
        Assert.Equal(MathPlane3DPresets.RotY, MathPlane3DMapBuilder.Build(MathPlane3DMapPreset.RotateY, 90));
        Assert.Equal(MathPlane3DPresets.RotZ, MathPlane3DMapBuilder.Build(MathPlane3DMapPreset.RotateZ, 90));
        // Right-handed: a quarter turn about z sends x to y.
        Assert.Equal((0.0, 1.0, 0.0), MathPlane3DMapBuilder.Build(MathPlane3DMapPreset.RotateZ, 90).Apply(1, 0, 0));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(25)]
    [InlineData(90)]
    [InlineData(160)]
    public void Reflect_IsAnInvolution_WithDetMinus1_ThatFlipsItsNormal(double theta)
    {
        var f = MathPlane3DMapBuilder.Build(MathPlane3DMapPreset.Reflect, theta);
        Assert.Equal(-1, f.Det, 9);
        Assert.True((f * f + (-1) * Mat3.Identity).Norm < 1e-9);
        double r = theta * Math.PI / 180;
        var n = (Math.Sin(r), 0.0, Math.Cos(r));
        var fn = f.Apply(n);
        Assert.Equal(-n.Item1, fn.X, 9); Assert.Equal(0, fn.Y, 9); Assert.Equal(-n.Item3, fn.Z, 9);
        Assert.Equal((0.0, 1.0, 0.0), f.Apply(0, 1, 0));   // y lies in every one of these mirrors
    }

    [Fact]
    public void KifsFold_AtScale1_IsTheSierpinskiFold()
        => Assert.Equal(MathPlane3DPresets.SierpinskiFold, MathPlane3DMapBuilder.Build(MathPlane3DMapPreset.KifsFold, 1));

    [Theory]
    [InlineData("Shear", MathPlane3DMapPreset.Shear, 1)]
    [InlineData("Scale 2", MathPlane3DMapPreset.Scale, 2)]
    [InlineData("Reflect", MathPlane3DMapPreset.Reflect, 0)]
    [InlineData("Rotate x", MathPlane3DMapPreset.RotateX, 90)]
    [InlineData("Stretch", MathPlane3DMapPreset.Custom, 0)]
    [InlineData("Project xy", MathPlane3DMapPreset.Custom, 0)]
    public void OldPresetButtons_InferToTheirChip(string name, MathPlane3DMapPreset preset, double value)
    {
        var m = MathPlane3DSceneEdit.Presets.Single(p => p.Name == name).M;
        Assert.Equal((preset, value), MathPlane3DMapBuilder.Infer(m));
    }

    [Fact]
    public void Vm_Chip_SliderAndTypedCell()
    {
        var (vm, view) = Rig("");
        var p = view.FractalParameters;
        vm.SetMapPreset(MathPlane3DMapPreset.RotateZ);
        Assert.True(p.MathPlane3DMapOn);
        Assert.Equal(MathPlane3DMapBuilder.Build(MathPlane3DMapPreset.RotateZ, 90), MathPlane3DMap.Matrix(p));
        vm.MapPresetValue = 45;
        Assert.Equal(MathPlane3DMapBuilder.Build(MathPlane3DMapPreset.RotateZ, 45), MathPlane3DMap.Matrix(p));
        Assert.Equal(MathPlane3DMapPreset.RotateZ, vm.MapPreset);
        Assert.Contains("R_z", vm.MapFormula);
        Assert.Equal("θ = 45°", vm.MapPresetValueText);

        vm.M13 = 0.25;   // typing in a cell
        Assert.Equal(MathPlane3DMapPreset.Custom, vm.MapPreset);
        Assert.Equal(0.25, p.MathPlane3DM13);
        Assert.Single(vm.MapPresetItems, i => i.IsOn);

        vm.M13 = 0.25;   // a binding echo of the same value is not an edit
        vm.SetMapPreset(MathPlane3DMapPreset.Scale);
        vm.M11 = vm.M11;
        Assert.Equal(MathPlane3DMapPreset.Scale, vm.MapPreset);
    }

    [Fact]
    public void Vm_LoadingADemo_PutsItsChipOn()
    {
        var (vm, _) = Rig("");
        vm.LoadDemo(MathPlane3DPresets.Find("Rotation about x")!);
        Assert.Equal(MathPlane3DMapPreset.RotateX, vm.MapPreset);
        Assert.Equal(90, vm.MapPresetValue, 6);
        vm.LoadDemo(MathPlane3DPresets.Find("KIFS fold: a reflection")!);
        Assert.Equal(MathPlane3DMapPreset.KifsFold, vm.MapPreset);
        vm.LoadDemo(MathPlane3DPresets.Find("det is the volume of the cube's image")!);
        Assert.Equal(MathPlane3DMapPreset.Custom, vm.MapPreset);
    }

    // ── Start tab: topics ──

    [Fact]
    public void Demos_AreGroupedUnderTheFourTopics()
    {
        Assert.Equal(17, MathPlane3DPresets.All.Count);   // #2217 added one scripted demo per topic
        Assert.All(MathPlane3DPresets.All, d => Assert.Contains(MathPlane3DPresets.TopicOf(d), MathPlane3DPresets.Topics));
        var counts = MathPlane3DPresets.Topics.Select(t => MathPlane3DPresets.All.Count(d => MathPlane3DPresets.TopicOf(d) == t)).ToArray();
        Assert.Equal(new[] { 5, 4, 3, 5 }, counts);
        // A saved copy is not a built-in, whatever its name.
        var copy = MathPlane3DPresets.All[0] with { Idea = "mine" };
        Assert.Equal("", MathPlane3DPresets.TopicOf(copy));
    }

    [Fact]
    public void DemoList_HasHeadersThenDemos_AndFilters()
    {
        var (vm, _) = Rig("");
        Assert.Equal(MathPlane3DPresets.Topics, vm.DemoRows.Where(r => r.IsHeader).Select(r => r.Text));
        Assert.Equal(17, vm.DemoRows.Count(r => r.IsDemo));
        vm.DemoFilter = "torus";
        Assert.Equal(new[] { "Surfaces", "Parametric torus" }, vm.DemoRows.Select(r => r.Text));
        vm.SelectedDemoRow = vm.DemoRows[0];   // a header: not selectable
        Assert.False(vm.HasSelectedDemo);
        vm.SelectedDemoRow = vm.DemoRows[1];
        Assert.Equal("Parametric torus", vm.SelectedDemoName);
    }

    [Fact]
    public void Open_ThenUndo_BringsBackTheScene()
    {
        var (vm, view) = Rig("point a 1 2 3");
        view.FractalParameters.MathPlane3DTargetX = 0.5;
        vm.Open(MathPlane3DPresets.All[0], MathPlane3DPresets.All[0].Name);
        Assert.Equal(MathPlane3DPresets.All[0].Scene, view.FractalParameters.MathPlane3DScene);
        Assert.True(vm.CanUndoOpen);
        Assert.True(vm.UndoOpen());
        Assert.Equal("point a 1 2 3", view.FractalParameters.MathPlane3DScene);
        Assert.Equal(0.5, view.FractalParameters.MathPlane3DTargetX);
        Assert.False(vm.UndoOpen());
    }

    // ── My scenes (3D) ──

    private static FractalParameters Edited()
    {
        var p = new FractalParameters();
        MathPlane3DPresets.Find("Rotation about z: polar, halfway")!.Apply(p);
        p.MathPlane3DScene += "; point q 1 -2 0.5 #CC79A7";
        p.MathPlane3DCameraDistance = 6.5; p.MathPlane3DCameraTheta = -0.4; p.MathPlane3DCameraPhi = 0.8;
        (p.MathPlane3DTargetX, p.MathPlane3DTargetY, p.MathPlane3DTargetZ) = (0.25, -1, 2);
        p.MathPlane3DM13 = 0.3;
        return p;
    }

    [Fact]
    public void Capture_ThenApply_GivesEveryParamBack()
    {
        var p = Edited();
        var saved = MathPlane3DPreset.Capture("mine", p, 1.75);
        var q = new FractalParameters { MathPlane3DScene = "", MathPlane3DCameraDistance = 2, MathPlane3DTargetY = 9 };
        saved.Apply(q);
        Assert.Equal(RegionFractalParams.Snapshot(FractalType.MathPlane3D, p)!.ToKeyValues(),
                     RegionFractalParams.Snapshot(FractalType.MathPlane3D, q)!.ToKeyValues());
        Assert.Equal(1.75, saved.Zoom);
    }

    [Fact]
    public void SavedScene_ReproducesThroughTheBatchParser()
    {
        // Batch parity: the saved scene's --param list, parsed as the batch CLI would,
        // sets the same Math Plane 3D params as loading it.
        var saved = MathPlane3DPreset.Capture("mine", Edited(), 1.75);
        var args = new List<string> { "--fractal", "MathPlane3D", "--x", "0", "--y", "0", "--zoom", "1.75", "--out", "o.png" };
        foreach (var a in saved.ParamArgs()) { args.Add("--param"); args.Add(a); }
        Assert.True(BatchOptions.TryParse(args.ToArray(), 0, out var o, out var perr), perr);
        var fresh = new FractalParameters { MathPlane3DScene = "" };
        RegionFractalParams.FromKeyValues(o.Params, FractalType.MathPlane3D, out var ferr)!.ApplyTo(fresh);
        Assert.Null(ferr);
        var direct = new FractalParameters();
        saved.Apply(direct);
        Assert.Equal(RegionFractalParams.Snapshot(FractalType.MathPlane3D, direct)!.ToKeyValues(),
                     RegionFractalParams.Snapshot(FractalType.MathPlane3D, fresh)!.ToKeyValues());
        Assert.Equal(1.75, o.Zoom);
    }

    [Fact]
    public void Store_SaveRenameDelete_AndBuiltInNamesAreRefused()
    {
        string path = Path.Combine(Path.GetTempPath(), "ff2088-store-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var s = new MathPlane3DSceneStore(path);
            Assert.NotNull(MathPlane3DSceneStore.NameProblem(MathPlane3DPresets.All[2].Name));
            Assert.Null(s.SaveScene(MathPlane3DPresets.All[2]));
            var a = s.SaveScene(MathPlane3DPreset.Capture("Scene A", Edited(), 2))!;
            Assert.Null(s.Rename("Scene A", "Scene B"));
            var reread = new MathPlane3DSceneStore(path);
            reread.Load();
            var b = Assert.Single(reread.Scenes);
            Assert.Equal(a with { Name = "Scene B" }, b);   // matrix, target, camera and zoom all survive JSON
            Assert.DoesNotContain("\"M\":", File.ReadAllText(path));   // the derived matrix is not written
            Assert.True(reread.Remove("Scene B"));
            Assert.Empty(reread.Scenes);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Store_Import_RenamesClashes_AndSkipsUnreadableEntries()
    {
        string path = Path.Combine(Path.GetTempPath(), "ff2088-imp-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var s = new MathPlane3DSceneStore(path);
            s.SaveScene(MathPlane3DPreset.Capture("Mine", Edited(), 1));
            string demoName = MathPlane3DPresets.All[0].Name;
            string json = MathPlane3DSceneStore.ExportJson(new[]
            {
                MathPlane3DPreset.Capture("Mine", Edited(), 1),
                MathPlane3DPresets.All[0],
            });
            json = json.TrimEnd().TrimEnd(']') + ", 42 ]";   // one entry this build can't read
            var r = s.ImportJson(json);
            Assert.Null(r.Error);
            Assert.Equal(2, r.Added);
            Assert.Equal(2, r.Renamed);
            Assert.Equal(1, r.Skipped);
            Assert.Contains("Mine (2)", r.Names);
            Assert.Contains(demoName + " (2)", r.Names);
            Assert.Equal(MathPlane3DPresets.All[0].Scene, s.GetByName(demoName + " (2)")!.Scene);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Vm_HeaderSave_GivesADemoNameMine_AndExportImportRoundTrips()
    {
        var (vm, _) = Rig("");
        vm.Open(MathPlane3DPresets.All[4], MathPlane3DPresets.All[4].Name);
        var saved = vm.SaveScene();
        Assert.NotNull(saved);
        Assert.Equal(MathPlane3DPresets.All[4].Name + " (mine)", saved!.Name);
        Assert.Single(vm.MyScenes);

        string file = Path.Combine(Path.GetTempPath(), "ff2088-exp-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            vm.SelectedMyScene = vm.MyScenes[0];
            Assert.True(vm.ExportMyScenesTo(file, all: false));
            var (vm2, _) = Rig("");
            var r = vm2.ImportMyScenesFrom(file);
            Assert.Equal(1, r.Added);
            Assert.Equal(saved, vm2.MyScenes.Single());
        }
        finally { File.Delete(file); }
    }

    // ── View cube ──

    [Fact]
    public void ViewCube_Front_Side_Top_Iso_LookTheWayTheirNamesSay()
    {
        var (vm, view) = Rig("");
        var p = view.FractalParameters;
        MathPlane3DCamera Cam() => MathPlane3DCamera.For(p, 1, W, H);

        vm.SetView(MathPlane3DViewPreset.Front);
        var c = Cam();
        Assert.True(c.Project(1, 0, 0)!.Value.X > W / 2.0 + 1);    // x to the right
        Assert.True(c.Project(0, 0, 1)!.Value.Y < H / 2.0 - 1);    // z up
        Assert.Equal(1, c.Forward.Y, 9);                          // looking along +y

        vm.SetView(MathPlane3DViewPreset.Side);
        c = Cam();
        Assert.True(c.Project(0, 1, 0)!.Value.X > W / 2.0 + 1);    // y to the right
        Assert.Equal(-1, c.Forward.X, 9);

        vm.SetView(MathPlane3DViewPreset.Top);
        c = Cam();
        Assert.True(c.Project(1, 0, 0)!.Value.X > W / 2.0 + 1);    // x to the right
        Assert.True(c.Project(0, 1, 0)!.Value.Y < H / 2.0 - 1);    // y up the screen
        Assert.True(c.Forward.Z < -0.99);

        vm.SetView(MathPlane3DViewPreset.Iso);
        c = Cam();
        double k = -1 / Math.Sqrt(3);
        Assert.Equal(k, c.Forward.X, 9); Assert.Equal(k, c.Forward.Y, 9); Assert.Equal(k, c.Forward.Z, 9);
    }

    [Fact]
    public void ViewCube_KeepsTheTargetAndDistance()
    {
        var (vm, view) = Rig("");
        var p = view.FractalParameters;
        (p.MathPlane3DTargetX, p.MathPlane3DCameraDistance) = (1.5, 4);
        vm.SetView(MathPlane3DViewPreset.Top);
        Assert.Equal(1.5, p.MathPlane3DTargetX);
        Assert.Equal(4, p.MathPlane3DCameraDistance);
    }

    // ── Frame selection ──

    [Fact]
    public void Frame_AimsAtTheSelection_AfterTheMap_AndFitsIt()
    {
        var (vm, view) = Rig("point a 5 5 5; segment s 0 0 0 2 0 0");
        var p = view.FractalParameters;
        view.Zoom = 3;
        vm.SelectedIndex = 0;
        Assert.True(vm.FrameSelection());
        Assert.Equal((5.0, 5.0, 5.0), (p.MathPlane3DTargetX, p.MathPlane3DTargetY, p.MathPlane3DTargetZ));
        Assert.Equal(1, view.Zoom);

        vm.SetMapPreset(MathPlane3DMapPreset.Scale);   // s = 2, drawn at t = 1
        vm.SelectedIndex = 1;
        Assert.True(vm.FrameSelection());
        Assert.Equal((2.0, 0.0, 0.0), (p.MathPlane3DTargetX, p.MathPlane3DTargetY, p.MathPlane3DTargetZ));
        // The segment (length 4 after the map) fits: its ends project inside the image.
        var cam = MathPlane3DCamera.For(p, view.Zoom, W, H);
        foreach (var x in new[] { 0.0, 4.0 })
        {
            var q = cam.Project(x, 0, 0)!.Value;
            Assert.InRange(q.X, 0, W); Assert.InRange(q.Y, 0, H);
        }
    }

    [Fact]
    public void Frame_WithNothingPlaced_FramesTheOrigin()
    {
        var (vm, view) = Rig("fractal bulb Mandelbulb");
        view.FractalParameters.MathPlane3DTargetX = 3;
        Assert.True(vm.FrameSelection());
        Assert.Equal(0, view.FractalParameters.MathPlane3DTargetX);
        Assert.Equal(MathPlane3DSectionViewModel.DefaultDistance, view.FractalParameters.MathPlane3DCameraDistance);
    }

    // ── Tools and Move in ──

    private static (MathPlane3DSectionViewModel Vm, FractalViewState View) FrontRig(string scene)
    {
        var r = Rig(scene);
        r.Vm.SetView(MathPlane3DViewPreset.Front);   // the plane facing the camera is y = 0
        return r;
    }

    [Fact]
    public void PointTool_PlacesAPointWhereYouClick()
    {
        var (vm, view) = FrontRig("");
        vm.ActiveTool = MathPlane3DTool.Point;
        vm.OnPointerDown(At(view, 2, 0, 1));
        vm.OnPointerUp(At(view, 2, 0, 1));
        var s = Parse(view.FractalParameters.MathPlane3DScene);
        var o = Assert.Single(s.Objects);
        Assert.Equal(MathPlaneObjectKind.Point, o.Kind);
        Near((2, 0, 1), o.Coords, 0);
        Assert.Equal(MathPlane3DTool.Point, vm.ActiveTool);   // stays on for the next point
    }

    [Fact]
    public void SegmentTool_PressThenDrag_DrawsFromStartToEnd()
    {
        var (vm, view) = FrontRig("");
        vm.ActiveTool = MathPlane3DTool.Segment;
        vm.OnPointerDown(At(view, -1, 0, 0));
        vm.OnPointerMove(At(view, 2, 0, 2));
        vm.OnPointerUp(At(view, 2, 0, 2));
        var o = Assert.Single(Parse(view.FractalParameters.MathPlane3DScene).Objects);
        Assert.Equal(MathPlaneObjectKind.Segment, o.Kind);
        Near((-1, 0, 0), o.Coords, 0);
        Near((2, 0, 2), o.Coords, 3);
    }

    [Fact]
    public void VectorTool_DrawsTailToTip()
    {
        var (vm, view) = FrontRig("");
        vm.ActiveTool = MathPlane3DTool.Vector;
        vm.OnPointerDown(At(view, 1, 0, 1));
        vm.OnPointerMove(At(view, 3, 0, 0));
        vm.OnPointerUp(At(view, 3, 0, 0));
        var o = Assert.Single(Parse(view.FractalParameters.MathPlane3DScene).Objects);
        Assert.True(o.HasFrom);
        Near((2, 0, -1), o.Coords, 0);   // the direction
        Near((1, 0, 1), o.Coords, 3);    // the tail
    }

    [Fact]
    public void PolylineTool_ClickEachVertex_EscFinishes()
    {
        var (vm, view) = FrontRig("");
        vm.ActiveTool = MathPlane3DTool.Polyline;
        foreach (var (x, z) in new[] { (0.0, 0.0), (2.0, 0.0), (2.0, 2.0) })
        {
            vm.OnPointerDown(At(view, x, 0, z));
            vm.OnPointerUp(At(view, x, 0, z));
        }
        vm.OnHover(At(view, -2, 0, 3));   // the next vertex follows the pointer
        Assert.True(vm.OnEscape());       // finish: the moving vertex is dropped
        var o = Assert.Single(Parse(view.FractalParameters.MathPlane3DScene).Objects);
        Assert.Equal(MathPlaneObjectKind.Polyline, o.Kind);
        Assert.Equal(9, o.Coords.Count);
        Near((2, 0, 2), o.Coords, 6);
        Assert.True(vm.OnEscape());       // then back to Select
        Assert.Equal(MathPlane3DTool.Select, vm.ActiveTool);
        Assert.False(vm.OnEscape());
    }

    [Fact]
    public void PolylineTool_OneClickThenEsc_LeavesNothing()
    {
        var (vm, view) = FrontRig("point keep 0 0 0");
        vm.ActiveTool = MathPlane3DTool.Polyline;
        vm.OnPointerDown(At(view, 1, 0, 1));
        vm.OnPointerUp(At(view, 1, 0, 1));
        vm.OnEscape();
        Assert.Single(Parse(view.FractalParameters.MathPlane3DScene).Objects);
    }

    [Fact]
    public void CurveTool_CentresTheHelixOnTheClick_ThenReturnsToSelect()
    {
        var (vm, view) = FrontRig("");
        vm.ActiveTool = MathPlane3DTool.Curve;
        vm.OnPointerDown(At(view, 2, 0, -1));
        vm.OnPointerUp(At(view, 2, 0, -1));
        var o = Assert.Single(Parse(view.FractalParameters.MathPlane3DScene).Objects);
        Assert.Equal(new[] { "2 + cos(t)", "sin(t)", "-1 + t/4" }, o.Expressions);
        Assert.Equal(MathPlane3DTool.Select, vm.ActiveTool);
    }

    [Fact]
    public void MoveIn_Z_KeepsXAndY()
    {
        var (vm, view) = FrontRig("point a 1 0 1");
        vm.MoveIn = MathPlane3DMoveIn.Z;
        vm.OnPointerDown(At(view, 1, 0, 1, InputModifiers.None));
        vm.OnPointerMove(At(view, 3, 0, 2, InputModifiers.Shift));   // diagonal drag
        vm.OnPointerUp(At(view, 3, 0, 2));
        var c = Parse(view.FractalParameters.MathPlane3DScene).Objects[0].Coords;
        Assert.Equal(1, c[0]);
        Assert.Equal(0, c[1]);
        Assert.Equal(2, c[2], 9);
    }

    [Fact]
    public void OrbitTool_And_TheDragObjectsBox_AreOneSwitch()
    {
        var (vm, _) = Rig("");
        vm.ActiveTool = MathPlane3DTool.Orbit;
        Assert.False(vm.CanvasEditing);
        vm.CanvasEditing = true;
        Assert.Equal(MathPlane3DTool.Select, vm.ActiveTool);
        vm.CanvasEditing = false;
        Assert.Equal(MathPlane3DTool.Orbit, vm.ActiveTool);
        Assert.Contains("F frames the selection", vm.ToolHint);
    }

    // ── Source guards (no headless Avalonia in the suite) ──

    [Fact]
    public void Studio_IsWired_AndThePanelHasTheBoardsPieces()
    {
        Assert.Equal(37, (int)WindowRole.MathStudio3D);
        string root = ParamFormXaml.RepoRoot();
        string R(params string[] p) => File.ReadAllText(Path.Combine(new[] { root }.Concat(p).ToArray()));
        string panel = R("UI.Avalonia", "Views", "MathPlane3DPanel.axaml");
        foreach (var tab in new[] { "Content=\"Start\"", "Content=\"Objects\"", "Content=\"Transform\"", "Content=\"Display\"" })
            Assert.Contains(tab, panel);
        foreach (var head in new[] { "î goes to", "ĵ goes to", "k̂ goes to", "MathPlane3DViewCube", "MathPlane3DMoveInBar", "FractalFormHost" })
            Assert.Contains(head, panel);
        Assert.Contains("v:MathPlane3DPanel", R("UI.Avalonia", "Views", "ControlCenterSections", "MathPlane3DSectionView.axaml"));
        Assert.Contains("SyncMathStudio3D", R("UI.Avalonia", "Views", "MainWindow.axaml.cs"));
        Assert.Contains("WindowRole.MathStudio3D", R("Hosting", "AvaloniaShellBootstrap.cs"));
        Assert.Contains("IsMathStudio3DVisible", R("UI.Avalonia", "Services", "WorkspaceService.cs"));
        string studio = R("UI.Avalonia", "Views", "MathStudio3DView.cs");
        Assert.Contains("Key.F", studio);
        Assert.Contains("OnEscape", studio);
    }
}

/// <summary>#2088 — the fractal object's Params form; it sets the shared
/// FractalParamsViewModel statics, so it runs in their collection.</summary>
[Collection("FractalParamsStatics")]
public sealed class MathStudio3DFractalForm2088Tests
{
    private static void UseEngineHooks()
    {
        try { ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp(); }
        catch (InvalidOperationException) { }
        FractalParamsViewModel.FamilyParamsSerializer = (type, fp) =>
            RegionFractalParams.Snapshot(type, fp)?.ToKeyValues()
            ?? (IReadOnlyList<KeyValuePair<string, string>>)Array.Empty<KeyValuePair<string, string>>();
        FractalParamsViewModel.FamilyParamsApplier = (type, fp, pairs) =>
        {
            var rp = RegionFractalParams.FromKeyValues(pairs, type, out var err);
            if (rp == null) return err ?? "none";
            rp.ApplyTo(fp);
            return null;
        };
    }

    [Fact]
    public void Form_EditsTheObject_AndTheSceneKeepsKeyValueTokens()
    {
        UseEngineHooks();
        var (vm, view) = MathStudio3D2088Tests.Rig("fractal bulb Mandelbulb BulbPower=6 #56B4E9 mesh 32");
        vm.FractalFormDebounce = TimeSpan.Zero;
        vm.SelectedIndex = 0;
        Assert.True(vm.HasFractalForm);
        Assert.Equal(ParamsTemplate.Raymarch3D, vm.FractalFormTemplate);
        Assert.Equal(6, vm.FractalForm!.BulbPower);   // the form shows the object's settings

        vm.FractalForm.BulbPower = 5;                 // edit in the form
        string text = view.FractalParameters.MathPlane3DScene;
        Assert.Contains("BulbPower=5", text);
        Assert.DoesNotContain("BulbPower=6", text);

        // Independent check: the batch parser and the mesher read power 5 from the scene.
        var args = new[] { "--fractal", "MathPlane3D", "--x", "0", "--y", "0", "--zoom", "1", "--out", "o.png", "--param", "MathPlane3DScene=" + text };
        Assert.True(BatchOptions.TryParse(args, 0, out var o, out var perr), perr);
        var fresh = new FractalParameters { MathPlane3DScene = "" };
        RegionFractalParams.FromKeyValues(o.Params, FractalType.MathPlane3D, out var ferr)!.ApplyTo(fresh);
        Assert.Null(ferr);
        Assert.True(MathPlane3DScene.TryParse(fresh.MathPlane3DScene, out var s, out _));
        Assert.True(MathPlane3DFractalMesher.TryParameters(s!.Objects[0], out var t, out var fp, out var merr), merr);
        Assert.Equal(FractalType.Mandelbulb, t);
        Assert.Equal(5, fp.BulbPower);
        Assert.Equal(32, MathPlane3DScene.MeshOf(s.Objects[0]));   // the rest of the object is kept

        // Back at the default: the token goes; the type's default is implied.
        vm.FractalForm.BulbPower = new FractalParameters().BulbPower;
        Assert.DoesNotContain("BulbPower", view.FractalParameters.MathPlane3DScene);
    }

    [Fact]
    public void Form_WritesASubTypeByName()
    {
        UseEngineHooks();
        var p = new FractalParameters();
        var v = MathPlane3DScene.VariantOf(FractalType.Kifs)!;
        int dodeca = (int)Enum.Parse(v.Enum, "Dodecahedron");
        RegionFractalParams.FromKeyValues(new[] { new KeyValuePair<string, string>(v.Key, dodeca.ToString()) }, FractalType.Kifs, out _)!.ApplyTo(p);
        Assert.Contains(v.Key + "=Dodecahedron", MathPlane3DSectionViewModel.FormTokens(FractalType.Kifs, p));
    }

    [Fact]
    public void NoHostSerializer_LeavesTheTextBox()
    {
        var ser = FractalParamsViewModel.FamilyParamsSerializer;
        try
        {
            FractalParamsViewModel.FamilyParamsSerializer = null;
            var (vm, _) = MathStudio3D2088Tests.Rig("fractal bulb Mandelbulb");
            vm.SelectedIndex = 0;
            Assert.False(vm.HasFractalForm);
            Assert.True(vm.NoFractalForm);
        }
        finally { FractalParamsViewModel.FamilyParamsSerializer = ser; }
    }
}

/// <summary>Bug fix (after #2217): the object card hosts a paged #2072 template form with
/// no tab bar, so all its pages drew on top of each other. ParamsForms.Unpage stacks them.</summary>
public sealed class MathPlane3DCardFormUnpageTests
{
    // A form shaped like the XAML ones (the real forms need the Avalonia platform): a
    // name scope and one root Panel holding the template's named pages, plus a non-page.
    private static (Avalonia.Controls.UserControl Form, Avalonia.Controls.Control Extra) Paged(ParamsTemplate t)
    {
        var form = new Avalonia.Controls.UserControl();
        var scope = new Avalonia.Controls.NameScope();
        Avalonia.Controls.NameScope.SetNameScope(form, scope);
        var root = new Avalonia.Controls.Panel();
        foreach (var spec in ParamsFormRegistry.TabsOf(t)!)
        {
            var page = new Avalonia.Controls.StackPanel { Name = spec.PageName };
            scope.Register(spec.PageName, page);
            root.Children.Add(page);
        }
        var extra = new Avalonia.Controls.Border();
        root.Children.Add(extra);
        form.Content = root;
        return (form, extra);
    }

    [Fact]
    public void Unpage_StacksThePages_UnderTheirTitles_AndDropsSkipped()
    {
        var (form, extra) = Paged(ParamsTemplate.Raymarch3D);
        FracturingFog.UI.Avalonia.Views.ParamForms.ParamsForms.Unpage(form, ParamsTemplate.Raymarch3D, "MeshPage");
        var stack = Assert.IsType<Avalonia.Controls.StackPanel>(form.Content);
        var kids = stack.Children.ToList();
        Assert.Equal(new[] { "Shape", "ShapePage", "4D slice", "SlicePage", "Quality", "QualityPage" },
                     kids.Take(6).Select(c => c is Avalonia.Controls.TextBlock tb ? tb.Text : c.Name));
        Assert.Same(extra, kids[6]);              // a non-page keeps its place after the pages
        Assert.Equal(7, kids.Count);              // Mesh export is gone
        Assert.DoesNotContain(kids, c => c.Name == "MeshPage");
    }

    [Fact]
    public void Unpage_LeavesAFormWithoutTabsOrScopeAlone()
    {
        var plain = new Avalonia.Controls.UserControl { Content = new Avalonia.Controls.Panel() };
        var before = plain.Content;
        FracturingFog.UI.Avalonia.Views.ParamForms.ParamsForms.Unpage(plain, ParamsTemplate.Raymarch3D);
        Assert.Same(before, plain.Content);       // no name scope: nothing to find
        var (form, _) = Paged(ParamsTemplate.Raymarch3D);
        var stacked = form.Content;
        FracturingFog.UI.Avalonia.Views.ParamForms.ParamsForms.Unpage(form, ParamsTemplate.Raymarch3D);
        var once = form.Content;
        FracturingFog.UI.Avalonia.Views.ParamForms.ParamsForms.Unpage(form, ParamsTemplate.Raymarch3D);
        Assert.Same(once, form.Content);          // a second call changes nothing
        Assert.NotSame(stacked, once);
    }

    [Fact]
    public void TheRaymarchForm_OverlaysItsPages_AndTheCardUnpagesIt()
    {
        string root = ParamFormXaml.RepoRoot();
        string form = System.IO.File.ReadAllText(System.IO.Path.Combine(root, "UI.Avalonia", "Views", "ParamForms", "Raymarch3DForm.axaml"));
        Assert.Contains("    <Panel>", form);   // the precondition of the bug: one Panel for all pages
        foreach (var spec in ParamsFormRegistry.TabsOf(ParamsTemplate.Raymarch3D)!)
            Assert.Contains($"x:Name=\"{spec.PageName}\"", form);
        string src = System.IO.File.ReadAllText(System.IO.Path.Combine(root, "UI.Avalonia", "Views", "MathPlane3DPanel.axaml.cs"));
        Assert.Contains("ParamsForms.Unpage(ParamsForms.Create(_vm.FractalFormTemplate)", src);
        Assert.Contains("\"MeshPage\"", src);
    }
}
