// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2049 part B — solid blocks for every basin family (Engine/Calculators/SolidBlockFill.cs): the ring of
// each 16 x 16 tile is traced and a tile with a uniform ring is filled. Independent checks:
//   • on built-in presets of the nine families, with flat colours, the skipped frame equals the full one
//     pixel for pixel, colours and outcomes, and a real share of the pixels was not traced; a preset with
//     an island the skip misses is listed with its pixels. The presets that take seconds a frame are left
//     to the probe, which covers all of them at full size (--odegpuprobe solid);
//   • what the skip can miss is stated and measured: an island wholly inside a tile is lost, exactly its
//     pixels and no others, and the same island across a tile edge is not;
//   • it stays off when a pixel's colour (or height) is more than its outcome: shaded fates, a channel, a
//     categorical or outcome theme, Relief 3D, a masked anti-aliasing pass;
//   • the two-step form the GPU uses (rings, fill, rest) fills the same pixels as the one-pass form on
//     random pictures, and on a stand-in kernel the frame driver traces each pixel once, falls back to the
//     CPU when the second batch fails and leaves the route alone when it is cancelled;
//   • the setting round-trips through save / load, the command line, the user system library and the panel.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using FracturingFog;
using FracturingFog.Batch;
using FracturingFog.Calculators.Gpu;
using FracturingFog.Cli;
using FracturingFog.Imaging;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.Rendering;
using FracturingFog.Scattering;
using Xunit;

namespace FracturingFog.Server.Tests;

// The frame-driver tests swap OdeTraceBackends' static kernels: one serial collection.
[Collection(OdeGpuBackendsCollection.Name)]
public sealed class S2049SolidBlocksTests
{
    private readonly ITestOutputHelper _out;
    public S2049SolidBlocksTests(ITestOutputHelper o) => _out = o;

    public static TheoryData<FractalType> Families => new()
    {
        FractalType.HenonHeilesBasins, FractalType.ThreeBodyBasins, FractalType.SpinningBinaryBasins, FractalType.MixmasterBasins,
        FractalType.MagnetisedBlackHole, FractalType.BlackHoleRingOrbits, FractalType.UserPotentialBasins,
        FractalType.UserHamiltonianBasins, FractalType.UserSystemBasins,
    };

    private static void Switch(FractalType t, FractalParameters p, bool on)
    {
        if (t == FractalType.HenonHeilesBasins) p.HenonHeilesSolidBlocks = on; else p.PhysicsSolidBlocks = on;
    }

    private static IFractalCalculator Calc(FractalType t, FractalParameters p, int w, int h, double cx, double cy, double zoom, IColorMap? map = null)
    {
        var c = PosterRenderer.BuildCaptureCalculator(new PosterRequest
        {
            FractalType = t, Width = w, Height = h, CenterX = cx, CenterY = cy, Zoom = zoom, MaxIterations = 256,
            ColorMap = map ?? new HsvPalette(), FractalParameters = p,
        }, w, h)!;
        c.CenterX = cx; c.CenterY = cy; c.Zoom = zoom;
        c.ColorMap = map ?? new HsvPalette();
        return c;
    }

    private static sbyte[] Gates(IFractalCalculator c) => c switch
    {
        HenonHeilesCalculator x => x.ExitBuffer,
        ThreeBodyCalculator x => x.GateBuffer,
        SpinningBinaryCalculator x => x.GateBuffer,
        MixmasterCalculator x => x.GateBuffer,
        MagnetisedBlackHoleCalculator x => x.GateBuffer,
        BlackHoleRingCalculator x => x.GateBuffer,
        UserPotentialCalculator x => x.GateBuffer,
        UserHamiltonianCalculator x => x.GateBuffer,
        UserSystemCalculator x => x.GateBuffer,
        _ => throw new InvalidOperationException(c.GetType().Name),
    };

    // Presets with an outcome island wholly inside one tile at this size, and its pixels (what the skip
    // can miss: An_Island_Inside_One_Tile_Is_Missed_And_Only_That). A change here is a change in the picture.
    private static readonly Dictionary<string, int> Islands = new() { ["Black Hole + Ring - Heavy Ring"] = 3 };

    // Presets that need seconds a frame here (the probe covers them).
    private static readonly HashSet<string> Slow = new()
    {
        "Three-Body - Copenhagen Trapped Zone", "Three-Body - Retrograde Launch",
        "Spinning Binary - Levin Conservative", "Spinning Binary - Conservative Close-Up",
        "Spinning Binary - Merger Side (Dissipative)", "Spinning Binary - No Spins",
        "Magnetised Black Hole - Kick Close-Up", "Magnetised Black Hole - Minus Branch",
        "Mixmaster - Kasner Basins", "Mixmaster - Kasner Close-Up", "Mixmaster - Late Exit",
        // All four show the same Fates picture once the outcomes are flat.
        "Black Hole + Ring - Poincare Section", "Black Hole + Ring - Section Density",
        "Black Hole + Ring - Fates", "Black Hole + Ring - Chaotic Sea",
    };

    [Theory]
    [MemberData(nameof(Families))]
    public void The_Skipped_Frame_Equals_The_Full_One_On_The_Presets(FractalType type)
    {
        const int W = 128, H = 80;
        long filled = 0, pixels = 0;
        var regions = FractalRegionLibrary.Instance.BuiltIns.Where(r => r.FractalType == type && !Slow.Contains(r.Name)).ToArray();
        Assert.NotEmpty(regions);
        foreach (var region in regions)
        {
            var p = new FractalParameters();
            region.ApplyFamilyParams(p);
            PhysicsColouringCapabilities.MakeOutcomesFlat(type, p);
            Assert.True(PhysicsColouringCapabilities.FlatOutcomes(type, p));
            IFractalCalculator Render(bool solid)
            {
                Switch(type, p, solid);
                var c = Calc(type, p, W, H, region.CenterX, region.CenterY, region.Zoom);
                c.Calculate(TestContext.Current.CancellationToken);
                return c;
            }
            var full = Render(false);
            Assert.Equal(0, ((ISolidBlockSource)full).LastSolidFilled);
            var solid = Render(true);
            long n = ((ISolidBlockSource)solid).LastSolidFilled;
            int differ = Enumerable.Range(0, W * H).Count(i => full.ColorBuffer[i] != solid.ColorBuffer[i]);
            _out.WriteLine($"{region.Name}: {(double)n / (W * H):P1} filled, {differ} px differ");
            Assert.Equal(Islands.GetValueOrDefault(region.Name), differ);
            if (differ == 0) Assert.Equal(Gates(full), Gates(solid));
            // Whatever it misses lies inside a tile whose ring is one colour in the full frame.
            SolidBlockFill.FillUniform(W, H, i => (int)full.ColorBuffer[i], _ => true, (_, _) => { }, out var rest);
            var seen = SolidBlockFill.RingMask(W, H);
            for (int i = 0; i < W * H; i++) if (seen[i] != 0 || rest[i] != 0) Assert.Equal(full.ColorBuffer[i], solid.ColorBuffer[i]);
            if (solid is IAdaptiveAaCalculator aa) Assert.False(aa.MaskExact);
            Assert.Equal(SolidBlocks.SubRectRefusal, ((ISubRectRender)solid).SubRectRefusal);
            filled += n; pixels += W * H;
        }
        Assert.True(filled > pixels / 12, $"only {filled} of {pixels} pixels were filled");
    }

    // ── What it can miss ──────────────────────────────────────────────────

    // Fate 0 in a disc of 3 pixels about pixel position (x, y), fate 1 elsewhere, decided at the launch.
    private static (UserSystemCalculator Full, UserSystemCalculator Solid) Island(double x, double y)
    {
        const int N = 64;
        const double zoom = 1.0;
        var (cx, cy) = UserSystemCalculator.PlaneAt(x, y, N, N, 0, 0, zoom);
        double r = 3 * FracturingFog.ViewState.ViewCamera.PixelPitch(N, N, zoom);
        string F(double v) => v.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        string text = $"state x y\nx' = 0\ny' = 0\nexit if (x - ({F(cx)}))^2 + (y - ({F(cy)}))^2 < {F(r * r)}\nexit if x < 1000";
        UserSystemCalculator Render(bool on)
        {
            var p = new FractalParameters { UserSysText = text, UserSysShadeByTime = 0, PhysicsSolidBlocks = on };
            var c = (UserSystemCalculator)Calc(FractalType.UserSystemBasins, p, N, N, 0, 0, zoom);
            c.Calculate(TestContext.Current.CancellationToken);
            Assert.Null(c.LastError);
            return c;
        }
        return (Render(false), Render(true));
    }

    [Fact]
    public void An_Island_Inside_One_Tile_Is_Missed_And_Only_That()
    {
        var (full, solid) = Island(24, 24);   // the middle of tile (1, 1)
        int island = full.GateBuffer.Count(g => g == 0);
        Assert.InRange(island, 20, 36);
        Assert.DoesNotContain((sbyte)0, solid.GateBuffer);   // the ring cannot see it: the documented risk
        for (int i = 0; i < full.GateBuffer.Length; i++)
            Assert.Equal(full.GateBuffer[i] == 0, full.ColorBuffer[i] != solid.ColorBuffer[i]);
        Assert.Equal(16 * 14 * 14, solid.LastSolidFilled);

        var (full2, solid2) = Island(32, 24);   // the same island across a tile edge
        Assert.Contains((sbyte)0, full2.GateBuffer);
        Assert.Equal(full2.ColorBuffer, solid2.ColorBuffer);
        Assert.Equal(14 * 14 * 14, solid2.LastSolidFilled);   // the two tiles it touches are traced
    }

    [Fact]
    public void Filled_Pixels_Report_No_Steps_And_Traced_Ones_Keep_Theirs()
    {
        var (full, solid) = Island(32, 24);
        Assert.Equal(solid.LastSolidFilled, solid.StepsBuffer.LongCount(n => n < 0));
        Assert.DoesNotContain(-1, full.StepsBuffer);
        Assert.Equal(64 * 64 - solid.LastSolidFilled, solid.LastReport!.Launches);
        Assert.Equal(64 * 64, full.LastReport!.Launches);
    }

    // ── When it stays off ─────────────────────────────────────────────────

    [Theory]
    [MemberData(nameof(Families))]
    public void It_Stays_Off_When_A_Pixel_Is_More_Than_Its_Outcome(FractalType type)
    {
        FractalParameters Flat()
        {
            var p = new FractalParameters();
            PhysicsColouringCapabilities.MakeOutcomesFlat(type, p);
            Switch(type, p, true);
            return p;
        }
        var hsv = new HsvPalette();
        Assert.True(SolidBlocks.Active(type, Flat(), hsv));
        var off = Flat(); Switch(type, off, false);
        Assert.False(SolidBlocks.Active(type, off, hsv));

        var shaded = Flat();
        shaded.CategoryShade = 1.0; shaded.HenonHeilesShadeExits = true; shaded.UserSysShadeByTime = 0.5;
        Assert.False(SolidBlocks.Active(type, shaded, hsv));
        var channel = Flat();
        channel.PhysicsColourBy = PhysicsColourBy.Time; channel.HenonHeilesChannel = HenonHeilesChannel.EscapeTime; channel.UserSysColourBy = UserSystemColourBy.TimeToFate;
        Assert.False(SolidBlocks.Active(type, channel, hsv));
        var relief = Flat();
        relief.Relief2DEnabled = true;   // reads each pixel's height
        Assert.False(SolidBlocks.Active(type, relief, hsv));

        var themes = ColorPalette.BuiltIns.Where(m => m is IBilliardColorMap or IOutcomeColorMap).ToArray();
        Assert.NotEmpty(themes);
        Assert.All(themes, m => Assert.False(SolidBlocks.Active(type, Flat(), m)));

        int n = 16 * 16;
        var gates = new sbyte[n]; var smooth = new float[n]; var colour = new uint[n];
        Assert.NotNull(SolidBlocks.For(type, Flat(), hsv, null, gates, smooth, colour));
        Assert.Null(SolidBlocks.For(type, Flat(), hsv, new byte[n], gates, smooth, colour));   // an anti-aliasing pass
    }

    [Fact]
    public void Other_Families_Ignore_The_Setting()
    {
        var p = new FractalParameters { PhysicsSolidBlocks = true, CategoryShade = 0 };
        foreach (var t in Enum.GetValues<FractalType>())
            Assert.Equal(PhysicsColouringCapabilities.UsesSolidBlocks(t), RegionFractalParams.Snapshot(t, p)?.PhysicsSolidBlocks == true);
        Assert.False(PhysicsColouringCapabilities.UsesSolidBlocks(FractalType.Mandelbrot));
        Assert.False(PhysicsColouringCapabilities.UsesSolidBlocks(FractalType.UserSystemVolume));   // cells, not pixels
    }

    // ── The two-step form and the frame driver ────────────────────────────

    [Theory]
    [InlineData(64, 48)]
    [InlineData(65, 34)]   // a last column of one pixel, a last row of two: tiles with no inside
    [InlineData(19, 50)]
    [InlineData(2, 2)]
    public void Rings_Then_Rest_Fills_What_The_One_Pass_Form_Fills(int w, int h)
    {
        var rnd = new Random(2049);
        for (int round = 0; round < 20; round++)
        {
            // Coarse blobs, so that some rings are uniform and some are not.
            int cell = 3 + rnd.Next(30);
            var picture = new int[w * h];
            int seed = rnd.Next();
            for (int i = 0; i < picture.Length; i++) picture[i] = new Random(HashCode.Combine(seed, i % w / cell, i / w / cell)).Next(3);
            var one = new int[w * h];
            var traced1 = new int[w * h];
            long f1 = SolidBlockFill.Run(w, h, (x, y) => { one[y * w + x] = picture[y * w + x]; Interlocked.Increment(ref traced1[y * w + x]); },
                i => one[i], _ => true, (from, to) => one[to] = one[from], TestContext.Current.CancellationToken);

            var two = new int[w * h];
            var traced2 = new int[w * h];
            void Trace(byte[] mask) { for (int i = 0; i < mask.Length; i++) if (mask[i] != 0) { two[i] = picture[i]; traced2[i]++; } }
            Trace(SolidBlockFill.RingMask(w, h));
            long f2 = SolidBlockFill.FillUniform(w, h, i => two[i], _ => true, (from, to) => two[to] = two[from], out var rest);
            Trace(rest);

            Assert.Equal(f1, f2);
            Assert.Equal(one, two);
            Assert.All(traced2, n => Assert.InRange(n, 0, 1));
            Assert.Equal(w * h - f2, traced2.Sum());
            Assert.Equal(traced2, traced1.Select(n => Math.Min(n, 1)));   // the one-pass form traces ring corners twice
        }
    }

    // A stand-in GPU: every launch leaves along its own direction (final state = 10 x the launch), so
    // Hénon-Heiles has its three exits as three sectors.
    private sealed class SectorKernel : IOdeTraceKernel
    {
        public readonly List<int> Counts = new();
        public Func<int, bool>? Fail;       // batch number -> no result
        public string Backend => "Vulkan";
        public string DeviceName => "stand-in";
        public string LastError => "stand-in failure";
        public bool SupportsDouble => true;
        public void Dispose() { }
        public OdeResult? Trace(OdeJob job, CancellationToken ct = default)
        {
            Counts.Add(job.Count);
            if (Fail?.Invoke(Counts.Count) == true) return null;
            int dim = job.Family.Dimension;
            var r = new OdeResult(job.Count, dim, job.Family.Channels);
            var s = new double[job.Count * dim];
            job.Launches(0, job.Count, s);
            for (int i = 0; i < job.Count; i++) { r.Fate[i] = (int)ScatterFate.Escaped; r.Steps[i] = 1; r.T[i] = 1; }
            for (int k = 0; k < s.Length; k++) r.Final[k] = 10 * s[k];
            return r;
        }
    }

    private static T On<T>(SectorKernel k, OdeGpuRoute.Mode mode, Func<T> run)
    {
        var before = OdeTraceBackends.VulkanFactory;
        try
        {
            OdeTraceBackends.ResetForTests();
            OdeTraceBackends.VulkanFactory = () => k;
            OdeTraceBackends.Selection = OdeTraceBackends.Choice.Vulkan;
            HenonHeilesCalculator.GpuSelection = mode;
            return run();
        }
        finally
        {
            HenonHeilesCalculator.GpuSelection = OdeGpuRoute.Mode.Auto;
            OdeTraceBackends.Selection = OdeTraceBackends.Choice.Auto;
            OdeTraceBackends.ResetForTests();
            OdeTraceBackends.VulkanFactory = before;
        }
    }

    private static HenonHeilesCalculator Hh(bool solid, bool gpu = true)
    {
        var p = new FractalParameters { HenonHeilesSolidBlocks = solid };
        PhysicsColouringCapabilities.MakeOutcomesFlat(FractalType.HenonHeilesBasins, p);
        var fx = p.Lighting; fx.UseGpuRender = gpu; p.Lighting = fx;
        return new HenonHeilesCalculator(96, 64) { ColorMap = new HsvPalette(), FractalParameters = p, Zoom = 3 * HenonHeilesCalculator.DefaultZoom };   // closer in: tiles wholly inside a sector
    }

    [Fact]
    public void The_Gpu_Traces_The_Rings_Then_The_Rest()
    {
        var ct = TestContext.Current.CancellationToken;
        var k = new SectorKernel();
        var full = On(k, OdeGpuRoute.Mode.Gpu, () => { var c = Hh(false); c.Calculate(ct); return c; });
        Assert.StartsWith("Vulkan", full.LastGpuBackend);
        int launches = Assert.Single(k.Counts);

        k = new SectorKernel();
        var solid = On(k, OdeGpuRoute.Mode.Gpu, () => { var c = Hh(true); c.Calculate(ct); return c; });
        Assert.StartsWith("Vulkan", solid.LastGpuBackend);
        _out.WriteLine($"{launches} launches; rings {k.Counts[0]}, rest {k.Counts[1]}; {solid.LastSolidFilled} filled; exits {string.Join(' ', solid.ExitBuffer.GroupBy(g => g).Select(g => g.Key + ":" + g.Count()))}");
        Assert.Equal(2, k.Counts.Count);
        Assert.True(solid.LastSolidFilled > 0);
        Assert.True(k.Counts.Sum() < launches);
        Assert.InRange(k.Counts.Sum(), launches - solid.LastSolidFilled, launches);   // filled walls were no launches
        Assert.Equal(full.ColorBuffer, solid.ColorBuffer);
        Assert.Equal(full.ExitBuffer, solid.ExitBuffer);
    }

    [Fact]
    public void Auto_Measures_The_Traced_Pixels_And_Keeps_The_Frame()
    {
        var ct = TestContext.Current.CancellationToken;
        var k = new SectorKernel();
        var (first, forced) = On(k, OdeGpuRoute.Mode.Auto, () =>
        {
            var a = Hh(true); a.Calculate(ct);
            HenonHeilesCalculator.GpuSelection = OdeGpuRoute.Mode.Gpu;
            var b = Hh(true); b.Calculate(ct);
            return (a, b);
        });
        Assert.NotNull(first.LastGpuMeasurement);
        Assert.Equal(96 * 64, first.LastGpuMeasurement!.Pixels);
        Assert.False(first.LastGpuMeasurement.GpuStopped);
        Assert.True(first.LastGpuMeasurement.CpuNsPerPixel > 0 && first.LastGpuMeasurement.GpuNsPerPixel > 0);
        Assert.Equal(forced.ColorBuffer, first.ColorBuffer);   // the CPU's timing pixels were overwritten
        Assert.Equal(forced.ExitBuffer, first.ExitBuffer);
    }

    [Fact]
    public void A_Failed_Second_Batch_Falls_Back_And_A_Cancelled_One_Keeps_The_Route()
    {
        var ct = TestContext.Current.CancellationToken;
        var cpu = Hh(true, gpu: false);
        cpu.Calculate(ct);
        var k = new SectorKernel { Fail = n => n == 2 };
        var c = On(k, OdeGpuRoute.Mode.Gpu, () => { var x = Hh(true); x.Calculate(ct); return x; });
        Assert.Equal(2, k.Counts.Count);
        Assert.Null(c.LastGpuBackend);
        Assert.NotEqual(GpuRouteState.Gpu, c.LastGpuRoute.State);
        Assert.Equal(cpu.ColorBuffer, c.ColorBuffer);
        Assert.Equal(cpu.LastSolidFilled, c.LastSolidFilled);

        using var cts = new CancellationTokenSource();
        k = new SectorKernel { Fail = n => { if (n == 4) cts.Cancel(); return n == 4; } };
        On(k, OdeGpuRoute.Mode.Gpu, () =>
        {
            var x = Hh(true);
            x.Calculate(ct);
            var route = x.LastGpuRoute;
            Assert.Equal(GpuRouteState.Gpu, route.State);
            x.Calculate(cts.Token);   // its second batch (the fourth in all) is cancelled
            Assert.Equal(route, x.LastGpuRoute);
            return 0;
        });
        Assert.Equal(4, k.Counts.Count);
    }

    // ── The setting ───────────────────────────────────────────────────────

    [Theory]
    [MemberData(nameof(Families))]
    public void The_Setting_And_The_Gpu_Switch_Round_Trip(FractalType type)
    {
        var p = new FractalParameters();
        PhysicsColouringCapabilities.MakeOutcomesFlat(type, p);
        Switch(type, p, true);
        bool On(FractalParameters q) => SolidBlocks.Active(type, q, new HsvPalette());
        Assert.True(On(p) && On(p.Clone()));

        var snap = RegionFractalParams.Snapshot(type, p)!;
        var loaded = new FractalParameters();
        System.Text.Json.JsonSerializer.Deserialize<RegionFractalParams>(System.Text.Json.JsonSerializer.Serialize(snap))!.ApplyTo(loaded);
        Assert.True(On(loaded));

        foreach (bool gpu in new[] { true, false })
        {
            var report = BatchCommandBuilder.BuildWithReport(new BatchCommandSnapshot
            {
                Fractal = type, Parameters = p, FamilyParams = snap.ToKeyValues(), GpuCompute = gpu,
            });
            Assert.DoesNotContain(report.Gaps, g => g.Contains("solid", StringComparison.OrdinalIgnoreCase));
            Assert.True(BatchOptions.TryParse(report.Args.ToArray(), 0, out var o, out var err), err);
            var q = new FractalParameters();
            RegionFractalParams.FromKeyValues(o.Params, type, out var perr)!.ApplyTo(q);
            Assert.Null(perr);
            Assert.True(On(q));
            Assert.Equal(gpu ? BatchGpuMode.Auto : BatchGpuMode.Off, o.Gpu);
        }

        var stock = new FractalParameters();
        Assert.DoesNotContain(RegionFractalParams.Snapshot(type, stock)!.ToKeyValues(), kv => kv.Key == "PhysicsSolidBlocks");
        RegionFractalParams.ResetFamilyToDefaults(type, loaded);
        Assert.False(On(loaded));
        if (type == FractalType.UserSystemBasins)
        {
            var saved = new FractalParameters();   // the user system library keeps it too
            UserSystemEntry.Capture("t", type, p, null, null, null).ApplyTo(saved);
            Assert.True(saved.PhysicsSolidBlocks);
        }
    }

    [Theory]
    [MemberData(nameof(Families))]
    public void The_Panel_Writes_It_And_Says_When_It_Waits_For_Flat_Colours(FractalType type)
    {
        var p = new FractalParameters();
        if (type == FractalType.BlackHoleRingOrbits) p.BhRingView = BlackHoleRingView.Fates;
        var vm = new FracturingFog.UI.Avalonia.ViewModels.FractalParamsViewModel(type, p);
        Assert.False(vm.SolidBlocksWaiting);
        if (type == FractalType.HenonHeilesBasins) vm.HenonHeilesSolidBlocks = true; else vm.PhysicsSolidBlocks = true;
        Assert.True(vm.SolidBlocksWaiting);   // the default colours are shaded
        Assert.Contains("flat colours", vm.SolidBlocksWaitingText);
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        if (type == FractalType.HenonHeilesBasins) vm.HenonHeilesShadeExits = false;
        else if (type == FractalType.UserSystemBasins) vm.UserSysShadeByTime = 0;
        else vm.CategoryShade = 0;
        Assert.False(vm.SolidBlocksWaiting);
        Assert.Contains(nameof(vm.SolidBlocksWaiting), raised);
        Assert.True(SolidBlocks.Active(type, p, new HsvPalette()));
    }
}
