// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2282 — Relief 3D height from a physical field. The checks are properties the physics fixes
// (the triangular points are the hilltops, the three Henon-Heiles passes stand equally high, a
// saddle stays a saddle under the curve), not the values the code happened to give.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using FracturingFog.Cli;
using FracturingFog.Batch;
using FracturingFog.Imaging;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.Rendering.Lighting;
using FracturingFog.Scattering;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.ViewState;
using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(LiveRenderHostCollection.Name)]   // #2174: a live render host, run after the parallel phase
public sealed class S2282PhysicalHeightTests
{
    private const int W = 96, H = 64;
    private const string TwoCentres = "0.5/sqrt((x+0.5)^2+y^2)+0.5/sqrt((x-0.5)^2+y^2)+0.5*(x^2+y^2)";

    private sealed class CapturingRenderer : IFractalRenderer
    {
        public uint[]? Last;
        public void UpdateTexture(uint[] colorBuffer, int width, int height) => Last = colorBuffer.Take(width * height).ToArray();
        public void Render() { }
        public void Resize(int width, int height) { }
        public string RendererDescription => "capture";
        public bool VSync { get; set; }
        public void Dispose() { }
    }

    private static FractalParameters P(Action<FractalParameters>? set = null)
    {
        var p = new FractalParameters { Relief2DEnabled = true, Relief2DRaymarch = true, Relief2DHeightSource = ReliefHeightSource.Physical };
        set?.Invoke(p);
        return p;
    }

    private static HenonHeilesCalculator HenonHeiles(FractalParameters p, double cx = 0, double cy = 0, double zoom = 1)
        => new(W, H) { CenterX = cx, CenterY = cy, Zoom = zoom, MaxIterations = 64, FractalParameters = p };

    private static float[] HeightOf(IPhysicalFieldSource c, FractalParameters p, int n = W * H)
        => PhysicalHeight.Decode(PhysicalHeight.Build(c.PhysicalFieldOf(p.Relief2DPhysicalField)!, n, p, out _, out _)!, n);

    // ── the mapping ────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(HeightCurve2D.Linear)]
    [InlineData(HeightCurve2D.Sqrt)]
    [InlineData(HeightCurve2D.Log)]
    public void Mapping_KeepsOrder_ClampsPoles_AndGroundsUndefined(HeightCurve2D curve)
    {
        var v = new[] { double.NegativeInfinity, -50.0, -2.0, -1.0, 0.0, 0.5, 1.0, 40.0, double.PositiveInfinity, double.NaN };
        var p = P(q => { q.Relief2DHeightCurve = curve; q.Relief2DPhysicalAutoLimits = false; q.Relief2DPhysicalMin = -2; q.Relief2DPhysicalMax = 1; });
        var f = new PhysicalField { Values = v, Reference = 0, Unit = 0.5 };
        var enc = PhysicalHeight.Build(f, v.Length, p, out double lo, out double hi)!;
        Assert.Equal((-2.0, 1.0), (lo, hi));
        Assert.All(enc, e => Assert.True(e <= -1f));          // no count field is negative
        Assert.True(PhysicalHeight.IsEncoded(enc, p));
        var h = PhysicalHeight.Decode(enc, v.Length);
        Assert.Equal(new[] { 0f, 0f, 0f }, h[..3]);
        for (int i = 3; i <= 6; i++) Assert.True(h[i] > h[i - 1], $"{curve}: not rising at {v[i]}");
        for (int i = 6; i <= 8; i++) Assert.Equal(PhysicalHeight.FullHeight, h[i], 5);
        Assert.Equal(0f, h[9]);
        if (curve == HeightCurve2D.Linear) Assert.Equal(PhysicalHeight.FullHeight * 2.0 / 3.0, h[4], 5);

        p.Relief2DPhysicalInvert = true;
        var up = PhysicalHeight.Decode(PhysicalHeight.Build(f, v.Length, p, out _, out _)!, v.Length);
        for (int i = 0; i < 9; i++) Assert.Equal(PhysicalHeight.FullHeight - h[i], up[i], 4);
        Assert.Equal(0f, up[9]);   // undefined stays on the ground

        // Limits the wrong way round are swapped, equal ones mean automatic.
        p.Relief2DPhysicalInvert = false;
        (p.Relief2DPhysicalMin, p.Relief2DPhysicalMax) = (1, -2);
        Assert.Equal(enc, PhysicalHeight.Build(f, v.Length, p, out _, out _));
        p.Relief2DPhysicalMax = 1;
        PhysicalHeight.Build(f, v.Length, p, out lo, out hi);
        Assert.True(hi > lo);
    }

    [Fact]
    public void Mapping_ConstantAndEmptyFields_AreSafe()
    {
        var p = P();
        var flat = PhysicalHeight.Build(new PhysicalField { Values = Enumerable.Repeat(3.0, 16).ToArray() }, 16, p, out _, out _)!;
        Assert.All(PhysicalHeight.Decode(flat, 16), h => Assert.InRange(h, 0f, PhysicalHeight.FullHeight));
        Assert.Null(PhysicalHeight.Build(new PhysicalField { Values = Enumerable.Repeat(double.NaN, 16).ToArray() }, 16, p, out _, out _));
    }

    // The curve was applied when the height was built: the pre-pass must not apply it, or the count
    // field's automatic ground level, a second time.
    [Fact]
    public void Prepass_DoesNotCurveOrLowerTheFieldAgain()
    {
        var p = P(q => { q.Relief2DEdgeFade = 0; q.Relief2DHeightCurve = HeightCurve2D.Log; });
        var enc = PhysicalHeight.Build(HenonHeiles(p).PhysicalFieldOf(PhysicalHeightField.Potential)!, W * H, p, out _, out _)!;
        var log = HeightfieldRaymarch2D.MeasureHeightNormalization(enc, W, H, p);
        p.Relief2DHeightCurve = HeightCurve2D.Linear;
        var lin = HeightfieldRaymarch2D.MeasureHeightNormalization(enc, W, H, p);
        Assert.NotNull(log);
        Assert.Equal(lin, log);
        Assert.Equal(0.0, log!.Value.Baseline);
        Assert.InRange(log.Value.Reference, 5.0, PhysicalHeight.FullHeight + 0.01);
    }

    // ── the families ───────────────────────────────────────────────────────────

    // One table answers the panel, the batch warning and the calculators: every type and view, both fields.
    [Fact]
    public void Table_AgreesWithEveryCalculator()
    {
        using var host = new FractalRenderHost(new CapturingRenderer(), new FractalViewState(), W, H, ColorPalette.BuiltIns[0]);
        var select = typeof(FractalRenderHost).GetMethod("SelectAltCalculatorByType", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var variants = new Action<FractalParameters>[]
        {
            _ => { },
            p => { p.ThreeBodyView = ThreeBodyView.LagrangeBasins; p.HenonHeilesView = HenonHeilesView.Section; p.UserPotentialView = UserPotentialView.Section;
                   p.MagBhView = MagnetisedBhView.Meridional; p.BhRingView = BlackHoleRingView.Fates; p.BlackHoleChannel = BlackHoleChannel.Winding;
                   p.UserEquationPotential = TwoCentres; },
        };
        var potential = new HashSet<FractalType>(); var time = new HashSet<FractalType>();
        foreach (var type in Enum.GetValues<FractalType>())
        {
            var calc = (IFractalCalculator?)select.Invoke(host, new object[] { type });
            if (calc is not IPhysicalFieldSource src)
            {
                foreach (var v in variants) { var p = P(v); Assert.NotNull(ReliefPhysicalFields.Refusal(type, p, PhysicalHeightField.Potential)); Assert.NotNull(ReliefPhysicalFields.Refusal(type, p, PhysicalHeightField.Time)); }
                continue;
            }
            calc.Resize(W, H); calc.Zoom = 1;
            foreach (var v in variants)
            {
                var p = P(v);
                calc.GetType().GetProperty("FractalParameters")!.SetValue(calc, p);
                foreach (var field in Enum.GetValues<PhysicalHeightField>())
                {
                    var f = src.PhysicalFieldOf(field);
                    Assert.True((f != null) == (ReliefPhysicalFields.Describe(type, p, field) != null), $"{type} {field}: table and calculator disagree");
                    Assert.True((f != null) == (ReliefPhysicalFields.Refusal(type, p, field) == null), $"{type} {field}: refusal");
                    if (f == null) continue;
                    Assert.True(f.Values.Length >= W * H);
                    (field == PhysicalHeightField.Time ? time : potential).Add(type);
                }
            }
        }
        Assert.Equal(new[] { FractalType.UserEquation, FractalType.ThreeBodyBasins, FractalType.HenonHeilesBasins, FractalType.UserPotentialBasins, FractalType.MagnetisedBlackHole }.Order(), potential.Order());
        Assert.Equal(11, time.Count);
        Assert.Contains("Time works here", ReliefPhysicalFields.Refusal(FractalType.SpinningBinaryBasins, P(), PhysicalHeightField.Potential));
    }

    // −Ω is highest at the two triangular points, for any mass ratio; both primaries are wells.
    [Theory]
    [InlineData(ThreeBodyView.LagrangeBasins)]
    [InlineData(ThreeBodyView.Fates)]
    public void ThreeBody_HilltopsAreTheTriangularPoints(ThreeBodyView view)
    {
        var p = P(q => q.ThreeBodyView = view);
        double mu = ThreeBodyScene.Build(p).Mu;
        var l = ThreeBodySystem.LagrangePoints(mu);
        float[] At(double x, double y, double zoom)
        {
            var c = new ThreeBodyCalculator(33, 33) { CenterX = x, CenterY = y, Zoom = zoom, FractalParameters = p };
            return HeightOf(c, p, 33 * 33);
        }
        const int mid = 16 * 33 + 16;
        for (int k = 3; k <= 4; k++)   // a window around L4 / L5: its middle is the top
        {
            var h = At(l[k].X, l[k].Y, 4);
            Assert.Equal(PhysicalHeight.FullHeight, h[mid], 2);
            Assert.True(h[mid] >= h.Max() - 1e-3f && h[mid] > h[0] && h[mid] > h[32]);
        }
        // L1 is a pass on the axis between the bodies: the top along x, the bottom along y.
        var s = At(l[0].X, l[0].Y, 40);
        Assert.True(s[mid] > s[mid - 12] && s[mid] > s[mid + 12], "L1 is the top along the axis");
        Assert.True(s[mid] < s[mid - 12 * 33] && s[mid] < s[mid + 12 * 33], "L1 is the bottom across the axis");
        Assert.InRange(s[mid], 0.5f, PhysicalHeight.FullHeight - 0.05f);
        Assert.Equal(0f, At(-mu, 0, 1000)[mid]);   // the well has no floor: it is cut at the ground
        Assert.Equal(0f, At(1 - mu, 0, 1000)[mid]);
    }

    // The potential has the symmetry of a triangle: its three passes are at 1/6 and stand equally high.
    [Fact]
    public void HenonHeiles_ThreePassesAtOneHeight_AboveTheWell()
    {
        var p = P();
        float Height(double x, double y) => HeightOf(HenonHeiles(p, x, y, 1e6), p)[H / 2 * W + W / 2];
        double r = Math.Sqrt(3) / 2;
        float a = Height(0, 1), b = Height(r, -0.5), c = Height(-r, -0.5), well = Height(0, 0);
        Assert.Equal(a, b, 3); Assert.Equal(a, c, 3);
        Assert.True(a > well + 0.5f && well > 0.5f);
        // The user potential's default formula is the same system: same values over the same view.
        var mine = HenonHeiles(p).PhysicalFieldOf(PhysicalHeightField.Potential)!.Values;
        var user = new UserPotentialCalculator(W, H) { CenterX = 0, CenterY = 0, Zoom = 1, FractalParameters = p }.PhysicalFieldOf(PhysicalHeightField.Potential)!.Values;
        for (int i = 0; i < W * H; i++) Assert.Equal(mine[i], user[i], 12);
    }

    // Potential mode: Φ is stationary at the points the solver converges to, so the terrain is level there.
    [Fact]
    public void UserEquation_FieldIsPhi_AndLevelAtItsRoots()
    {
        var p = P(q => { q.UserEquationPotential = TwoCentres; q.Relief2DHeightCurve = HeightCurve2D.Linear;
                         q.Relief2DPhysicalAutoLimits = false; q.Relief2DPhysicalMin = 1; q.Relief2DPhysicalMax = 3; });
        var model = RealNewtonModel.For(TwoCentres);
        Assert.Equal(0.5 / Math.Sqrt(0.64 + 0.09) + 0.5 / Math.Sqrt(0.04 + 0.09) + 0.5 * (0.09 + 0.09), model.PotentialAt(0.3, 0.3), 12);
        var (x, y, _, ok) = model.Solve(0.1, 0.8, 100, new double[2]);
        Assert.True(ok);
        Assert.Equal(Math.Sqrt(3) / 2, Math.Abs(y), 9);   // equal masses: L4 makes an equilateral triangle
        UserEquationCalculator At(double cx, double cy) => new(33, 33) { CenterX = cx, CenterY = cy, Zoom = 50, FractalParameters = p };
        const int mid = 16 * 33 + 16;
        double Slope(float[] h) => Math.Abs(h[mid + 4] - h[mid - 4]) + Math.Abs(h[mid + 4 * 33] - h[mid - 4 * 33]);
        Assert.True(Slope(HeightOf(At(x, y), p, 33 * 33)) < 0.02 * Slope(HeightOf(At(x, y + 0.2), p, 33 * 33)));
    }

    [Fact]
    public void Time_IsTheTimeOfTheLastFrame()
    {
        var p = P(q => q.Relief2DPhysicalField = PhysicalHeightField.Time);
        var c = HenonHeiles(p); c.ColorMap = ColorPalette.BuiltIns[0];
        c.Calculate(CancellationToken.None);
        var t = c.PhysicalFieldOf(PhysicalHeightField.Time)!.Values;
        Assert.Contains(t, double.IsNaN);          // forbidden pixels have no time
        Assert.Contains(t, v => v > 1);
        for (int i = 0; i < W * H; i++)
            if (!double.IsNaN(t[i])) Assert.Equal(c.SmoothBuffer[i], Math.Log(1 + t[i]), 4);
        var h = HeightOf(c, p);
        int slow = Array.IndexOf(t, t.Where(double.IsFinite).Max());
        Assert.Equal(PhysicalHeight.FullHeight, h[slow], 3);
    }

    // ── the callers ────────────────────────────────────────────────────────────

    [Fact]
    public void ViewWithoutAField_KeepsTheSmoothHeight()
    {
        var smooth = new float[] { 0, 1, 2, 3 };
        var p = P();
        Assert.Same(smooth, ReliefHeightField.For(new EscapeTimeCalculator(2, 2), smooth, null, 4, 2, 2, p, out var limits));
        Assert.Null(limits);
        Assert.False(PhysicalHeight.IsEncoded(smooth, p));
        p.UserPotentialSource = "x +* y";   // does not parse
        Assert.Same(smooth, ReliefHeightField.For(new UserPotentialCalculator(2, 2) { FractalParameters = p, Zoom = 1 }, smooth, null, 4, 2, 2, p));
    }

    private static PosterRequest Poster(FractalParameters p) => new()
    {
        FractalType = FractalType.HenonHeilesBasins, CenterX = 0, CenterY = 0, Zoom = 1, MaxIterations = 64, Width = W, Height = H,
        ColorMap = ColorPalette.BuiltIns[0], Quality = QualityPreset.Standard, FractalParameters = p, Path = "unused.png", Format = ImageFileFormat.Png,
    };

    // Export: both the raymarch and the hillshade draw the chosen source (the hillshade ignored it).
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Export_DrawsThePhysicalHeight(bool raymarch)
    {
        uint[] Render(ReliefHeightSource s, bool invert = false) => PosterRenderer.RenderToPixels(Poster(P(q =>
        { q.Relief2DRaymarch = raymarch; q.Relief2DGpuRaymarch = false; q.Relief2DHeightSource = s; q.Relief2DPhysicalInvert = invert; })), CancellationToken.None, out _, out _);
        var physical = Render(ReliefHeightSource.Physical);
        Assert.NotEqual(Render(ReliefHeightSource.Smooth), physical);
        Assert.NotEqual(Render(ReliefHeightSource.Physical, invert: true), physical);
    }

    [Fact]
    public void Live_DrawsThePhysicalHeight_AndPublishesItsLimits()
    {
        ReliefPhysicalFields.Live = null;
        uint[] Frame(ReliefHeightSource s)
        {
            var renderer = new CapturingRenderer();
            var state = new FractalViewState { FractalType = FractalType.HenonHeilesBasins };
            state.FractalParameters.Relief2DEnabled = true;
            state.FractalParameters.Relief2DRaymarch = true;
            state.FractalParameters.Relief2DGpuRaymarch = false;
            state.FractalParameters.Relief2DHeightSource = s;
            using var host = new FractalRenderHost(renderer, state, W, H, ColorPalette.BuiltIns[0]);
            using var done = new ManualResetEventSlim();
            host.FrameCompleted += (_, _) => done.Set();
            host.Trigger(progressive: false);
            Assert.True(done.Wait(TimeSpan.FromSeconds(60)), "no frame");
            var snap = host.SnapshotFrame(out _, out _);
            return snap;
        }
        var smooth = Frame(ReliefHeightSource.Smooth);
        Assert.Null(ReliefPhysicalFields.Live);
        Assert.NotEqual(smooth, Frame(ReliefHeightSource.Physical));
        var live = ReliefPhysicalFields.Live;
        Assert.NotNull(live);
        Assert.Equal((FractalType.HenonHeilesBasins, PhysicalHeightField.Potential), (live!.Type, live.Field));
        Assert.True(live.Max > 1.0 / 6 && live.Min < 0);

        // Switching the automatic limits off keeps the terrain: the panel takes the drawn limits over.
        var p = P();
        var vm = new FractalParamsViewModel(FractalType.HenonHeilesBasins, p);
        vm.Relief2DPhysicalAutoLimits = false;
        Assert.Equal((live.Min, live.Max), (p.Relief2DPhysicalMin, p.Relief2DPhysicalMax));
        var auto = P();
        Assert.Equal(HeightOf(HenonHeiles(auto), auto), HeightOf(HenonHeiles(p), p));
    }

    [Fact]
    public void Panel_SaysWhatTheHeightIs_OrWhyThereIsNone()
    {
        var vm = new FractalParamsViewModel(FractalType.HenonHeilesBasins, P());
        Assert.True(vm.Relief2DPhysicalWorks); Assert.False(vm.Relief2DPhysicalRefused);
        Assert.Contains("V(x, y)", vm.Relief2DPhysicalStatus);
        vm = new FractalParamsViewModel(FractalType.Mandelbrot, P());
        Assert.True(vm.Relief2DPhysicalRefused);
        Assert.Contains("Smooth is used", vm.Relief2DPhysicalStatus);
        vm.Relief2DHeightSource = ReliefHeightSource.Smooth;
        Assert.False(vm.Relief2DPhysicalRefused || vm.Relief2DPhysicalApplies || vm.Relief2DPhysicalLimitsApply);
        Assert.True(vm.Relief2DHeightCurveApplies);
    }

    [Fact]
    public void Batch_Builder_Region_CarryTheSource()
    {
        string[] Argv(params string[] extra) => new[] { "FracturingFog", "--batch", "--fractal", "HenonHeilesBasins", "--x", "0", "--y", "0", "--zoom", "1" }
            .Concat(extra).Concat(new[] { "--out", "o.png" }).ToArray();
        Assert.True(BatchOptions.TryParse(Argv("--relief-height-source", "physical", "--relief-physical-field", "time", "--relief-physical-range", "-3,1.5",
                                               "--relief-physical-invert", "--relief-height-curve", "sqrt"), 2, out var o, out var e), e);
        // The command line's settings, applied as BatchRenderer.BuildFractalParameters does (it lives in the app).
        static FractalParameters Apply(BatchOptions b) => new()
        {
            Relief2DEnabled = b.Relief, Relief2DHeightSource = b.ReliefHeightSource!.Value, Relief2DPhysicalField = b.ReliefPhysicalField!.Value,
            Relief2DPhysicalAutoLimits = b.ReliefPhysicalRange == null, Relief2DPhysicalMin = b.ReliefPhysicalRange!.Value.Min,
            Relief2DPhysicalMax = b.ReliefPhysicalRange.Value.Max, Relief2DPhysicalInvert = b.ReliefPhysicalInvert,
            Relief2DHeightCurve = b.ReliefHeightCurve!.Value,
        };
        var p = Apply(o);
        void Check(FractalParameters q)
        {
            Assert.Equal(ReliefHeightSource.Physical, q.Relief2DHeightSource);
            Assert.Equal(PhysicalHeightField.Time, q.Relief2DPhysicalField);
            Assert.False(q.Relief2DPhysicalAutoLimits);
            Assert.Equal((-3.0, 1.5), (q.Relief2DPhysicalMin, q.Relief2DPhysicalMax));
            Assert.True(q.Relief2DPhysicalInvert);
            Assert.Equal(HeightCurve2D.Sqrt, q.Relief2DHeightCurve);
        }
        Check(p);
        Check(p.Clone());
        var dst = new FractalParameters();
        JsonSerializer.Deserialize<Relief3DSettings>(JsonSerializer.Serialize(Relief3DSettings.Snapshot(p)))!.ApplyTo(dst);
        Check(dst);
        foreach (var bad in new[] { "1", "2,1", "1,1", "a,b", "1,NaN", "1,2,3" })
        {
            Assert.False(BatchOptions.TryParse(Argv("--relief-physical-range", bad), 2, out _, out var err));
            Assert.Contains("--relief-physical-range", err);
        }
        Assert.False(BatchOptions.TryParse(Argv("--relief-physical-field", "mass"), 2, out _, out _));
        Assert.False(BatchOptions.TryParse(Argv("--relief-height-curve", "cubic"), 2, out _, out _));

        var snap = new BatchCommandSnapshot
        {
            Fractal = FractalType.HenonHeilesBasins, ReliefEnabled = true, ReliefRaymarch = true, ReliefHeightSource = ReliefHeightSource.Physical,
            ReliefPhysicalField = PhysicalHeightField.Time, ReliefPhysicalRange = (-3, 1.5), ReliefPhysicalInvert = true, ReliefHeightCurve = HeightCurve2D.Sqrt,
        };
        var back = new[] { "FracturingFog", "--batch" }.Concat(BatchCommandBuilder.BuildWithReport(snap).Args.Select(a => a == "<OUTPUT.png>" ? "o.png" : a)).ToArray();
        Assert.True(BatchOptions.TryParse(back, 2, out var ob, out var eb), eb);
        Check(Apply(ob));
        var plain = BatchCommandBuilder.Build(new BatchCommandSnapshot { Fractal = FractalType.HenonHeilesBasins, ReliefEnabled = true, ReliefHeightSource = ReliefHeightSource.Physical });
        Assert.Contains("--relief-height-source physical", plain);
        Assert.DoesNotContain("--relief-physical", plain);
        Assert.DoesNotContain("--relief-height-curve", plain);
    }
}
