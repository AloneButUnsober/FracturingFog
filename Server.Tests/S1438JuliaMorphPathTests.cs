// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1438 — the Julia morph path as a thing the user keeps: a list of views in Discover that can be
// clicked, cleared and saved with a region; the video motion that flies through it, live and in --batch;
// and the box Detect period draws. Checked against what must hold rather than against the code's own
// numbers: a flight passes exactly through every layer, never zooms out and rests at each; a region
// written and read back flies the same flight; clicking a layer gives back the view it was made from; the
// box's edges sit on the period-3 minibrot's cusp and tip, which are known.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using System.Threading;

using FracturingFog.Abstractions.Animation;
using FracturingFog.Abstractions.Explore;
using FracturingFog.Batch;
using FracturingFog.FFMath;
using FracturingFog.Hosting;
using FracturingFog.Input;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.Rendering;
using FracturingFog.Slideshow;
using FracturingFog.UI.Avalonia.Services;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.UI.Avalonia.ViewModels.Animation;
using FracturingFog.ViewState;

using Xunit;

using LibraryService = FracturingFog.Server.Tests.SceneEditorPickerRefreshTests.LibraryService;

namespace FracturingFog.Server.Tests;

[Collection(FractalRegionLibraryCollection.Name)]
public sealed class S1438JuliaMorphPathTests
{
    internal static FractalRegion BuiltIn => FractalRegionLibrary.Instance.BuiltIns.Single(r => r.Name == "Seahorse Julia Morph");

    private static FractalViewState At(MorphPathStep s)
    {
        var vs = new FractalViewState { FractalType = FractalType.Mandelbrot };
        Assert.True(View2DTrack.TryCentre(s.ToKey(), out var c));
        new View2DPose(c, s.ZoomLog10, s.RotationDeg).ApplyTo(vs);
        return vs;
    }

    // ── The flight ────────────────────────────────────────────────────────

    [Fact]
    public void A_Flight_Passes_Through_Every_Layer_Rests_There_And_Never_Zooms_Out()
    {
        var region = BuiltIn;
        var f = region.BuildMorphFlight()!;
        Assert.Equal(4, f.Layers);
        Assert.Equal(0, f.SkippedLayers);
        Assert.Equal(38300, f.Iterations);
        Assert.Equal(6, f.ViewCount);                       // the full view, the start view, four layers
        Assert.Equal(Math.Log10(FractalViewState.DefaultZoom), f.StartZoomLog10, 9);

        for (int i = 0; i < region.MorphPath!.Count; i++)
        {
            var s = region.MorphPath[i];
            double e = f.ProgressOf(i + 1);
            var p = f.PoseAt(e);
            Assert.Equal(s.ZoomLog10, p.ZoomLog10, 9);
            var vs = new FractalViewState(); p.ApplyTo(vs);
            Assert.Equal(i, MorphPath.IndexOfView(region.MorphPath, vs));
            // At rest: a thousandth of the flight either way hardly moves it, compared with mid-leg.
            if (i < region.MorphPath.Count - 1)
            {
                double near = Math.Abs(f.PoseAt(e + 1e-3).ZoomLog10 - s.ZoomLog10);
                double mid = (e + f.ProgressOf(i + 2)) / 2;
                double fast = Math.Abs(f.PoseAt(mid + 1e-3).ZoomLog10 - f.PoseAt(mid).ZoomLog10);
                Assert.True(near < 0.1 * fast, $"layer {i}: {near:g3} vs {fast:g3}");
            }
        }
        double last = double.NegativeInfinity;
        for (int i = 0; i <= 400; i++)
        {
            double z = f.PoseAt(i / 400.0).ZoomLog10;
            Assert.True(z >= last - 1e-12, $"zooms out at {i / 400.0}");
            last = z;
        }
    }

    [Fact]
    public void The_Built_In_Path_Is_A_Real_Morph()
    {
        // Each layer's nucleus is the centre of a component of the period it names, and each layer lies
        // inside the view before it: independent of the numbers' origin.
        var path = BuiltIn.MorphPath!;
        for (int i = 1; i < path.Count; i++)
        {
            Assert.True(View2DTrack.TryCentre(path[i].ToKey(), out var c));
            Assert.True(View2DTrack.TryCentre(path[i - 1].ToKey(), out var before));
            var found = PeriodDetector.Detect(c.ToDeep(), Math.Pow(10, -2 * path[i].ZoomLog10 + path[i - 1].ZoomLog10 - 2));
            Assert.Equal(path[i].Period, found.Period);
            var (dx, dy) = ZoomPathEditing.Offset(c, before, path[i - 1].ZoomLog10);
            Assert.True(Math.Abs(dx) < 0.5 && Math.Abs(dy) < 0.5, $"layer {i} is outside the view before it");
            Assert.True(path[i].ZoomLog10 > path[i - 1].ZoomLog10);
        }
    }

    [Fact]
    public void A_Depth_Limit_Trims_The_Deep_Layers_And_A_Deeper_Region_View_Is_Flown_To_Last()
    {
        var path = BuiltIn.MorphPath!;
        var trimmed = MorphFlight.Build(path, maxZoomLog10: 7)!;
        Assert.Equal((2, 2), (trimmed.Layers, trimmed.SkippedLayers));
        Assert.Equal(path[2].ZoomLog10, trimmed.EndZoomLog10, 12);
        Assert.Null(MorphFlight.Build(path, maxZoomLog10: 3));     // not even the first layer

        var closing = path[^1].ToKey(); closing.ZoomLog10 += 1;
        Assert.Equal(path[^1].ZoomLog10 + 1, MorphFlight.Build(path, closing: closing)!.EndZoomLog10, 12);
        Assert.Equal(path[2].ZoomLog10, MorphFlight.Build(path, closing: closing, maxZoomLog10: 7)!.EndZoomLog10, 12);
        closing.ZoomLog10 -= 3;                                   // saved from a shallower view: not flown back to
        Assert.Equal(path[^1].ZoomLog10, MorphFlight.Build(path, closing: closing)!.EndZoomLog10, 12);
    }

    [Fact]
    public void An_Unreadable_Path_Is_Not_Used()
    {
        Assert.False(MorphPath.IsUsable(null));
        Assert.False(MorphPath.IsUsable(new List<MorphPathStep> { new() }));
        Assert.False(MorphPath.IsUsable(new List<MorphPathStep> { new(), new() { CenterX = "abc", ZoomLog10 = 3 } }));
        Assert.False(MorphPath.IsUsable(new List<MorphPathStep> { new(), new() { ZoomLog10 = double.NaN } }));
        Assert.True(MorphPath.IsUsable(new List<MorphPathStep> { new(), new() { ZoomLog10 = 3 } }));
    }

    // ── The region ────────────────────────────────────────────────────────

    [Fact]
    public void A_Region_Keeps_Its_Path_Through_A_File_And_Writes_Nothing_Without_One()
    {
        var r = BuiltIn;
        string json = JsonSerializer.Serialize(r);
        var back = JsonSerializer.Deserialize<FractalRegion>(json)!;
        Assert.True(back.IsJuliaMorph);
        Assert.Equal(JsonSerializer.Serialize(r.MorphPath), JsonSerializer.Serialize(back.MorphPath));
        Assert.Equal(r.BuildMorphFlight()!.PoseAt(0.7).ZoomLog10, back.BuildMorphFlight()!.PoseAt(0.7).ZoomLog10);

        var plain = FractalRegionLibrary.Instance.BuiltIns.First(x => x.MorphPath == null);
        Assert.DoesNotContain("MorphPath", JsonSerializer.Serialize(plain));
        Assert.DoesNotContain("JuliaMorph", JsonSerializer.Serialize(plain));
        Assert.Null(plain.BuildMorphFlight());
    }

    [Fact]
    public void A_Frame_Of_The_Flight_Is_The_Region_At_That_View_At_A_Tier_That_Reaches_It()
    {
        var r = BuiltIn;
        var s = new MorphPathStep { CenterX = r.MorphPath![^1].CenterX, CenterY = r.MorphPath[^1].CenterY, ZoomLog10 = 20 };
        Assert.True(View2DTrack.TryCentre(s.ToKey(), out var c));
        var at = r.LookingAt(new View2DPose(c, 20, 0));
        Assert.Equal(1e20, at.Zoom, 1e6);
        Assert.True(at.QualityPreset!.ZoomMax >= 1e20, at.QualityPreset.Name);
        Assert.Equal(QualityPreset.High.Name, r.QualityPreset!.Name);   // the library's region is untouched
        Assert.Equal((r.Name, r.FractalType), (at.Name, at.FractalType));
    }

    [Fact]
    public void The_Service_Saves_The_Path_With_The_Region_And_Gives_It_Back()
    {
        var svc = new HostColorThemeService();
        var lib = FractalRegionLibrary.Instance;
        string with = $"FF-Morph-{Guid.NewGuid():N}", without = with + "-no";
        var path = BuiltIn.MorphPath!;
        try
        {
            Assert.True(svc.SaveCurrentAsRegion(with, At(path[^1]), morphPath: path));
            Assert.True(svc.SaveCurrentAsRegion(without, At(path[^1])));
            Assert.Equal(path.Count, svc.GetRegionMorphPath(with)!.Count);
            Assert.NotSame(path, lib.FindByName(with)!.MorphPath);
            Assert.Null(svc.GetRegionMorphPath(without));
            Assert.False(lib.FindByName(without)!.IsJuliaMorph);
        }
        finally { lib.RemoveUserRegion(with); lib.RemoveUserRegion(without); }
    }

    [Fact]
    public void Editing_A_Region_Keeps_Its_Path_And_Audio()
    {
        var svc = new HostColorThemeService();
        var lib = FractalRegionLibrary.Instance;
        string name = $"FF-MorphEdit-{Guid.NewGuid():N}", renamed = name + "-2";
        var path = BuiltIn.MorphPath!;
        var audio = lib.BuiltIns.First(r => r.AudioBindings is { Count: > 0 }).AudioBindings!;
        try
        {
            Assert.True(svc.SaveCurrentAsRegion(name, At(path[^1]), audioBindings: audio, morphPath: path));
            var model = svc.GetRegionForEdit(name)!;
            model.Name = renamed;
            Assert.True(svc.UpdateRegionMetadata(model).Success);
            var r = lib.FindByName(renamed)!;
            Assert.Equal(JsonSerializer.Serialize(path), JsonSerializer.Serialize(r.MorphPath));
            Assert.Equal(audio.Count, r.AudioBindings!.Count);

            var other = At(path[^1]); other.FractalType = FractalType.BurningShip;   // framed again in another type
            Assert.True(svc.UpdateRegionMetadata(svc.GetRegionForEdit(renamed)!, other).Success);
            Assert.False(lib.FindByName(renamed)!.IsJuliaMorph);
        }
        finally { lib.RemoveUserRegion(name); lib.RemoveUserRegion(renamed); }
    }

    // ── The motion ────────────────────────────────────────────────────────

    [Fact]
    public void The_Motion_Needs_A_Path_And_Parses()
    {
        Assert.Equal(VideoMotionKind.JuliaMorph,
            VideoMotionPlan.Resolve(FractalType.Mandelbrot, VideoMotionMode.JuliaMorph, out _, hasMorphPath: true));
        Assert.Equal(VideoMotionPlan.Resolve(FractalType.Mandelbrot, VideoMotionMode.Auto, out _),
            VideoMotionPlan.Resolve(FractalType.Mandelbrot, VideoMotionMode.JuliaMorph, out var note));
        Assert.False(string.IsNullOrEmpty(note));

        Assert.True(BatchOptions.TryParse(new[] { "--batch", "--mode", "video", "--region", "Seahorse Julia Morph",
            "--video-motion", "juliamorph", "--out", "o.mp4" }, 1, out var o, out var err), err);
        Assert.Equal(VideoMotionMode.JuliaMorph, o!.VideoMotion);
        Assert.True(o.VideoMotionSet);
    }

    [Fact]
    public void Every_Motion_The_Forms_Offer_Comes_Back_As_Itself()
    {
        foreach (var m in VideoMotionPlan.FormModes)
            Assert.Equal(m, VideoMotionPlan.FormModes[VideoMotionPlan.FormIndex(m)]);
        Assert.Equal(VideoMotionPlan.FormModes.Length, VideoZoomViewModel.MotionLabels.Count);
        Assert.Equal(VideoMotionMode.Auto, VideoMotionPlan.FormModes[VideoMotionPlan.FormIndex(VideoMotionMode.Script)]);
    }

    [Fact]
    public void A_Julia_Morph_Slideshow_Plays_The_Regions_With_A_Path_Even_Extreme_Ones()
    {
        var plain = FractalRegionLibrary.Instance.BuiltIns.First(x => x.Name == "Seahorse Valley");
        Assert.True(FractalRenderHost.IsVideoSlideshowEligible(BuiltIn, VideoMotionMode.JuliaMorph));
        Assert.True(FractalRenderHost.IsVideoSlideshowEligible(BuiltIn));
        Assert.False(FractalRenderHost.IsVideoSlideshowEligible(plain, VideoMotionMode.JuliaMorph));
        var deep = JsonSerializer.Deserialize<FractalRegion>(JsonSerializer.Serialize(BuiltIn))!;
        deep.QualityPreset = QualityPreset.Extreme;
        Assert.True(FractalRenderHost.IsVideoSlideshowEligible(deep, VideoMotionMode.JuliaMorph));
        Assert.False(FractalRenderHost.IsVideoSlideshowEligible(deep));

        deep.Name = $"FF-Deep-{Guid.NewGuid():N}";
        var lib = FractalRegionLibrary.Instance;
        lib.UserRegions.Add(deep);
        try
        {
            Assert.Contains(deep, lib.SlideshowRegionsFor(VideoMotionMode.JuliaMorph));
            Assert.DoesNotContain(deep, lib.SlideshowRegionsFor(VideoMotionMode.Auto));
            Assert.All(lib.SlideshowRegionsFor(VideoMotionMode.JuliaMorph), r => Assert.True(r.IsJuliaMorph));
        }
        finally { lib.UserRegions.Remove(deep); }
    }

    [Fact]
    public void The_Slideshow_Form_Saves_The_Motion_And_Switches_Its_Region_Pool()
    {
        SlideshowRegionInfo Row(FractalRegion r) => FractalRenderHost.VideoSlideshowRows(new[] { r }).Single();
        var plain = Row(FractalRegionLibrary.Instance.BuiltIns.First(x => x.Name == "Seahorse Valley"));
        var morph = Row(BuiltIn);
        var file = new SlideshowConfigFile { Configs = { new SlideshowConfig { Name = "p", Type = SlideshowType.Video } }, ActiveName = "p" };
        var vm = new SlideshowSettingsViewModel(file, false, null) { MorphUniverse = () => new[] { morph }, RegionUniverse = _ => new[] { plain, morph } };
        vm.PopulateAvailableLists(new[] { plain.Name, morph.Name }, new[] { "Fire" });
        Assert.Equal(2, vm.PlayingCount);
        vm.VideoMotionIndex = VideoMotionPlan.FormIndex(VideoMotionMode.JuliaMorph);
        Assert.Equal(1, vm.PlayingCount);
        Assert.Equal(morph.Name, vm.UpNext[0].Name);

        vm.OkCommand.Execute().Subscribe(_ => { });
        Assert.Equal(VideoMotionMode.JuliaMorph, vm.Result!.VideoMotion);
        file.Configs[0].VideoMotion = VideoMotionMode.JuliaMorph;
        var again = new SlideshowSettingsViewModel(file, false, null) { MorphUniverse = () => Array.Empty<SlideshowRegionInfo>(), RegionUniverse = _ => new[] { plain, morph } };
        again.PopulateAvailableLists(new[] { plain.Name, morph.Name }, new[] { "Fire" });
        Assert.Equal(VideoMotionMode.JuliaMorph, VideoMotionPlan.FormModes[again.VideoMotionIndex]);
        Assert.Contains("Julia morph", again.StartBlockedText);
    }

    [Fact]
    public void The_Video_Zoom_Form_Asks_For_The_Motion_And_Says_What_It_Needs()
    {
        var current = new VideoZoomPoint(-0.5, 0, 0, 0, 0, 0, 0, 0, 1000, "Mandelbrot");
        var regions = new[]
        {
            new VideoZoomRegion("Plain", current, 500, "High"),
            new VideoZoomRegion("Morph", current, 500, "High", HasMorphPath: true),
        };
        var choices = new VideoZoomChoices { ToKind = 1 /* Region */, ToRegion = "Plain" };
        var vm = new VideoZoomViewModel(current, current with { Zoom = 0.13 }, regions, 5e27, choices, null);
        Assert.False(vm.HasTypeNote);
        vm.MotionIndex = VideoMotionPlan.FormIndex(VideoMotionMode.JuliaMorph);
        Assert.Contains("needs a To region", vm.TypeNote);
        vm.Target.RegionName = "Morph";
        Assert.Contains("flies", vm.TypeNote);
        vm.StartCommand.Execute().Subscribe();
        Assert.Equal(VideoMotionMode.JuliaMorph, vm.Result!.Motion);
        Assert.Equal("Morph", vm.Result.TargetRegionName);
        Assert.Equal(VideoMotionMode.JuliaMorph, choices.Motion);
    }

    [Fact]
    public void A_Scene_Shot_Imports_The_Path_Of_Its_Own_Region_First()
    {
        var (svc, state) = LibraryService.Create();
        state.Regions.Add("Morph");
        var vm = new SceneEditorViewModel(svc);
        var row = vm.Shots.Single();
        row.SelectedRegion = "Morph";
        string region = row.SelectedRegion;
        var session = new[] { new View2DKey(), new View2DKey { ZoomLog10 = 2 } };
        var saved = new[] { new View2DKey(), new View2DKey { ZoomLog10 = 2 }, new View2DKey { ZoomLog10 = 5 } };
        vm.MorphPathKeys = () => session;
        Assert.Equal("Morph", region);
        vm.RegionMorphPathKeys = n => n == region ? saved : null;
        Assert.Equal(3, vm.ZoomPathEditorContextFor(row).MorphPath!.Count);
        vm.RegionMorphPathKeys = _ => null;
        Assert.Equal(2, vm.ZoomPathEditorContextFor(row).MorphPath!.Count);
        Assert.NotEqual(SceneShotRowViewModel.RegionNone, region);   // the fixture's shot has a region
    }

    // ── The box ───────────────────────────────────────────────────────────

    // The period-3 minibrot on the antenna: cusp at exactly -1.75, tip at -1.7903274920…
    // (z² + c lands on the repelling period-3 point); nucleus -1.7548776662466927.
    private const double Cusp = -1.75, Tip = -1.7903274920, Nucleus3 = -1.7548776662466927;

    private static Complex Seen(FractalViewState vs, Complex pixel, int w, int h)
    {
        var c = new ViewCamera(vs).WorldFromScreen(pixel.Real, pixel.Imaginary, w, h);
        return new Complex(c.Re.X0, c.Im.X0);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(37)]
    public void The_Box_Sits_On_The_Period_3_Minibrot(double turn)
    {
        const int W = 1600, H = 900;
        var vs = new FractalViewState { FractalType = FractalType.Mandelbrot, CenterX = -1.76, CenterY = 0.004, Zoom = 40, ViewRotationDeg = turn };
        var found = NucleusFinder.FindMinibrot(new DeepComplex(-1.755, 0.0), 0.01);
        Assert.Equal(3, found.Period);
        var b = MinibrotBox.For(found, vs, W, H)!.Value;

        // Where the camera draws a point, by inverting its own pixel → plane map.
        double s = ViewCamera.PlaneExtent / (Math.Max(W, H) * vs.Zoom);
        var back = Complex.FromPolarCoordinates(1, turn * Math.PI / 180);
        Complex Pixel(double re, double im) => (new Complex(re, im) - new Complex(vs.CenterX, vs.CenterY)) * back / s + new Complex(W / 2.0, H / 2.0);
        var probe = Seen(vs, Pixel(Nucleus3, 0), W, H);
        Assert.Equal(Nucleus3, probe.Real, 1e-9);
        Assert.Equal(0, probe.Imaginary, 1e-9);

        foreach (double x in new[] { Cusp, Tip, Nucleus3 })
        {
            var p = Pixel(x, 0);
            Assert.InRange(p.Real, b.X - 8, b.X + b.W + 8);
            Assert.InRange(p.Imaginary, b.Y - 8, b.Y + b.H + 8);
        }
        if (turn is 0 or 90 or 180)
        {
            // Snug along the axis. Cusp to tip is 2.25 of the main set's units; the bulbs reach
            // right of the cusp, to 2.48 from the tip.
            double length = (Cusp - Tip) / s * 2.48 / 2.25, along = turn == 90 ? b.H : b.W;
            Assert.InRange(along, 0.9 * length, 1.1 * length);
        }
    }

    [Fact]
    public void A_Tiny_Minibrot_Gets_A_Box_That_Can_Be_Seen_And_One_Out_Of_View_None()
    {
        var found = NucleusFinder.FindMinibrot(new DeepComplex(-1.755, 0.0), 0.01);
        var wide = new FractalViewState { CenterX = -0.5, CenterY = 0, Zoom = 0.3 };
        var b = MinibrotBox.For(found, wide, 800, 600)!.Value;
        Assert.InRange(b.W, MinibrotBox.MinPixels, MinibrotBox.MinPixels + 2);
        double s = ViewCamera.PlaneExtent / (800 * 0.3);
        Assert.Equal((Nucleus3 + 0.5) / s + 400, b.X + b.W / 2.0, 1.5);
        Assert.Null(MinibrotBox.For(found, new FractalViewState { CenterX = 0.3, CenterY = 0, Zoom = 50 }, 800, 600));
        Assert.Null(MinibrotBox.For(default(NucleusResult) with { Status = NucleusStatus.NoConvergence }, wide, 800, 600));
    }

    [Fact]
    public void The_Deep_Finder_Gives_The_Same_Box()
    {
        var vs = new FractalViewState { CenterX = -1.76, CenterY = 0.004, Zoom = 40, ViewRotationDeg = 20 };
        int p = BigFloat.PrecisionForZoom(1.6);
        var deep = DeepNucleusFinder.FindMinibrot(ExactCentre.FromDeep(new DeepComplex(-1.755, 0.0), p), -2);
        Assert.Equal(3, deep.Period);
        var a = MinibrotBox.For(deep, vs, 1600, 900)!.Value;
        var b = MinibrotBox.For(NucleusFinder.FindMinibrot(new DeepComplex(-1.755, 0.0), 0.01), vs, 1600, 900)!.Value;
        Assert.InRange(a.X - b.X, -1, 1); Assert.InRange(a.Y - b.Y, -1, 1);
        Assert.InRange(a.W - b.W, -1, 1); Assert.InRange(a.H - b.H, -1, 1);
    }
}

/// <summary>#1438 — the Find panel on a live render host.</summary>
[Collection(LiveRenderHostCollection.Name)]
public sealed class S1438MorphPanelTests : IDisposable
{
    private sealed class CountingRenderer(Func<FractalViewState?> state) : IFractalRenderer
    {
        public readonly List<double> Zooms = new();
        public void UpdateTexture(uint[] colorBuffer, int width, int height) { if (state() is { } s) lock (Zooms) Zooms.Add(s.ZoomLog10); }
        public void Render() { }
        public void Resize(int width, int height) { }
        public string RendererDescription => "zooms";
        public bool VSync { get; set; }
        public void Dispose() { }
    }

    private readonly FractalViewState _vs = new() { FractalType = FractalType.Mandelbrot, CenterX = -0.7453, CenterY = 0.1127, Zoom = 300 };
    private readonly CountingRenderer _renderer;
    private readonly FractalRenderHost _host;
    private readonly FractalInputController _input;
    private readonly ShellViewModel _shell;
    private readonly ControlCenterViewModel _cc;

    public S1438MorphPanelTests()
    {
        AnimationBusHost.Initialize(() => { });
        FractalRenderHost? host = null;
        _renderer = new CountingRenderer(() => host?.ViewState);
        _host = host = new FractalRenderHost(_renderer, _vs, 64, 36, ColorPalette.BuiltIns[0]);
        _input = new FractalInputController(_vs);
        _shell = new ShellViewModel(_host, _input, new HostColorThemeService(_host), new HostHelpContentProvider());
        _cc = _shell.EnsureControlCenter();
        _host.Trigger();                                          // the finders read the presented size
        var clock = Stopwatch.StartNew();
        while (_host.LastPresentedSize.Width == 0 && clock.Elapsed < TimeSpan.FromSeconds(30)) Thread.Sleep(5);
    }

    public void Dispose()
    {
        AnimationBusHost.LookAhead = null;
        _host.Dispose();
    }

    private void Finish()
    {
        var clock = Stopwatch.StartNew();
        while (_cc.IsFinderBusy && clock.Elapsed < TimeSpan.FromSeconds(60)) Thread.Sleep(5);
        Assert.False(_cc.IsFinderBusy, "the search ended");
    }

    // The region combo's own path into the shell.
    private static void Open(ShellViewModel shell, string region)
    {
        shell.FloatingMenu.SetRegionSilent(null);
        shell.FloatingMenu.SelectedRegion = region;
    }

    private void OpenBuiltIn()
    {
        Open(_shell, "Seahorse Julia Morph");
        Assert.Equal(5, _cc.MorphPathEntries.Count);
    }

    private void Click(int entry) => _cc.MorphPathEntries[entry].Go.Execute(entry).Subscribe();

    [Fact]
    public void Opening_A_Morph_Region_Lists_Its_Path_And_A_Click_Goes_To_Each_View()
    {
        OpenBuiltIn();
        Assert.True(_cc.HasMorphSteps);
        Assert.True(_cc.MorphPathEntries[4].IsCurrent);           // the region's own view is the last layer
        var path = S1438JuliaMorphPathTests.BuiltIn.MorphPath!;
        foreach (int i in new[] { 1, 0, 4, 2 })
        {
            Click(i);
            Assert.Equal(path[i].ZoomLog10, _vs.ZoomLog10, 9);
            Assert.Equal(i, MorphPath.IndexOfView(path, _vs));
            Assert.Equal(path[i].Iterations, _vs.PreferredIterations);
            Assert.Equal(i, _cc.MorphPathEntries.Single(e => e.IsCurrent).Index);
        }
        Assert.Equal(5, _cc.MorphPathKeys.Count);                 // going back removes nothing
        _shell.RecordNavChange();                                 // what the settle timer does after each frame
        Assert.True(_shell.GoBack());                             // a click is ordinary navigation
        Assert.Equal(path[4].ZoomLog10, _vs.ZoomLog10, 9);
    }

    [Fact]
    public void A_Region_Opened_Before_The_Panel_Exists_Is_Listed_When_It_Does()
    {
        var shell = new ShellViewModel(_host, _input, new HostColorThemeService(_host), new HostHelpContentProvider());
        Open(shell, "Seahorse Julia Morph");
        Assert.Equal(5, shell.EnsureControlCenter().MorphPathEntries.Count);
        Open(shell, "Seahorse Valley");                    // a region without a path leaves it
        Assert.Equal(5, shell.EnsureControlCenter().MorphPathEntries.Count);
    }

    [Fact]
    public void Undo_Drops_The_Last_Layer_And_Clear_Drops_All_And_Keeps_The_View()
    {
        OpenBuiltIn();
        var path = S1438JuliaMorphPathTests.BuiltIn.MorphPath!;
        Click(1);                                                 // from elsewhere: undo still removes the last
        _cc.UndoMorphStepCommand.Execute().Subscribe();
        Assert.Equal(4, _cc.MorphPathEntries.Count);
        Assert.Equal(path[3].ZoomLog10, _vs.ZoomLog10, 9);

        double here = _vs.ZoomLog10;
        _cc.ClearMorphPathCommand.Execute().Subscribe();
        Assert.False(_cc.HasMorphSteps);
        Assert.Empty(_cc.MorphPathEntries);
        Assert.Empty(_cc.MorphPathKeys);
        Assert.Equal(here, _vs.ZoomLog10);

        OpenBuiltIn();
        for (int i = 0; i < 4; i++) _cc.UndoMorphStepCommand.Execute().Subscribe();
        Assert.False(_cc.HasMorphSteps);
        Assert.Equal(path[0].ZoomLog10, _vs.ZoomLog10, 9);        // the view before the first step
    }

    [Fact]
    public void A_Step_From_An_Earlier_Layer_Branches_The_Path()
    {
        OpenBuiltIn();
        var path = S1438JuliaMorphPathTests.BuiltIn.MorphPath!;
        Click(1);
        _cc.JuliaMorphCommand.Execute().Subscribe();
        // The click waits for the layer's frame (#1827): click until it is taken.
        var clock = Stopwatch.StartNew();
        while (_cc.MorphPathEntries.Count != 3 && clock.Elapsed < TimeSpan.FromSeconds(60))
        {
            if (_cc.IsPickArmed) _input.OnPointerDown(new PointerInput(1100, 480, 1920, 1080, PointerButton.Left, InputModifiers.None));
            Finish();
            Thread.Sleep(20);
        }
        Assert.Equal(3, _cc.MorphPathEntries.Count);
        var keys = _cc.MorphPathKeys;
        Assert.Equal(path[1].ZoomLog10, keys[1].ZoomLog10, 9);
        Assert.Equal(_vs.ZoomLog10, keys[2].ZoomLog10, 9);
        Assert.True(keys[2].ZoomLog10 > keys[1].ZoomLog10);
        Assert.Contains("replaces the 3 layers", _cc.FinderStatus);
    }

    [Fact]
    public void Save_Offers_The_Path_Ticked_And_Only_For_Its_Own_Type()
    {
        SaveRegionEventArgs? asked = null;
        _shell.SaveRegionRequested += (_, e) => asked = e;
        _cc.SaveMorphPathCommand.Execute().Subscribe();
        Assert.Null(asked!.MorphPath);
        Assert.False(asked.IncludeMorphPath);

        OpenBuiltIn();
        _vs.Zoom = 1e6;                                           // not one of the path's views
        _cc.SaveMorphPathCommand.Execute().Subscribe();
        Assert.Equal(5, asked.MorphPath!.Count);
        Assert.True(asked.IncludeMorphPath);

        _shell.Main.SelectedFractalType = FractalType.Julia;
        _cc.SaveMorphPathCommand.Execute().Subscribe();
        Assert.Null(asked.MorphPath);
        Click(1);
        Assert.Equal(FractalType.Julia, _vs.FractalType);
        Assert.Contains("belongs to Mandelbrot", _cc.FinderStatus);
    }

    [Fact]
    public void Detect_Period_Marks_The_Minibrot_Only_When_Show_Is_Ticked()
    {
        (_vs.CenterX, _vs.CenterY, _vs.Zoom) = (-1.76, 0.0, 40);
        Assert.True(_cc.ShowDetectedPeriod);
        _cc.DetectPeriodCommand.Execute().Subscribe();
        Finish();
        Assert.NotNull(_host.MarkerBox);
        Assert.Contains("eriod 3", _cc.FinderStatus);
        _vs.Zoom = 41;                                            // the view moved: the box is stale
        Assert.Null(_host.MarkerBox);

        _cc.DetectPeriodCommand.Execute().Subscribe();
        Finish();
        Assert.NotNull(_host.MarkerBox);
        _cc.ShowDetectedPeriod = false;
        Assert.Null(_host.MarkerBox);
        _cc.DetectPeriodCommand.Execute().Subscribe();
        Finish();
        Assert.Null(_host.MarkerBox);
        Assert.StartsWith("Lowest period candidate in view: 3", _cc.FinderStatus);
    }

    [Fact]
    public void A_Live_Video_Flies_Down_The_Path_And_Ends_On_The_Region()
    {
        var region = S1438JuliaMorphPathTests.BuiltIn;
        var stopped = new ManualResetEventSlim(false);
        _host.Stopped += (_, _) => stopped.Set();
        lock (_renderer.Zooms) _renderer.Zooms.Clear();
        _host.StartVideo(new VideoZoomRequest
        {
            TargetRegionName = region.Name, TargetCXHi = region.CenterX, TargetCXLo = region.CenterXLo,
            TargetCYHi = region.CenterY, TargetCYLo = region.CenterYLo, TargetZoom = region.Zoom,
            TargetIterations = region.Iterations, TargetQualityPresetName = "High",
            Motion = VideoMotionMode.JuliaMorph, Seconds = 3, TaaSmoothing = 0,
        });
        Assert.True(stopped.Wait(TimeSpan.FromSeconds(120)), "the video did not finish");
        List<double> z; lock (_renderer.Zooms) z = new(_renderer.Zooms);
        Assert.True(z.Count >= 6, $"frames: {z.Count}");
        Assert.True(z.Min() < 1, $"opens on the full view: {z.Min()}");
        Assert.Contains(z, v => v is > 1 and < 12);
        Assert.Equal(region.MorphPath![^1].ZoomLog10, z[^1], 6);
        Assert.Equal(region.MorphPath.Count - 1, MorphPath.IndexOfView(region.MorphPath, _host.ViewState));
    }
}
