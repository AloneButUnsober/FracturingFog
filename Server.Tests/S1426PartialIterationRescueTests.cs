// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1426 — partly solid frames. A cap from the quality formula (a Descend landing, a view
// the user zoomed to) can be short for part of a view: that part renders black although a
// higher cap colours it. The rescue now looks at such a frame (many escapes in the cap's
// last octave) and climbs while each x4 step colours part of it; a count the user saved
// or locked is left as it is, and so is black that is genuine interior. The views are
// built-in regions measured for the issue (Resources/regions.json), at 192 x 108.

using System;
using System.Linq;
using System.Threading;
using FracturingFog;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.Rendering;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.ViewState;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S1426PartialIterationRescueTests
{
    private const int W = 192, H = 108;

    private static MandelbrotCalculator At(double cx, double cy, double zoom, int cap, int w = W, int h = H) => new(w, h)
    {
        CenterX = cx, CenterY = cy, Zoom = zoom, MaxIterations = cap,
        Quality = QualityPreset.Standard, ColorMap = new HsvPalette(),
    };

    // "Leaves" at its Standard formula cap (1,230, also its saved count): 60 % in-set,
    // 40 % escaping in the last octave; 0.24 % in-set at 4x.
    private const double LeavesX = -1.1846944115509614, LeavesY = -0.3027157915809806, LeavesZoom = 41408987.26100714;
    private const int LeavesCap = 1230;
    private static MandelbrotCalculator Leaves(int cap = LeavesCap) => At(LeavesX, LeavesY, LeavesZoom, cap);

    // "Parab Valley": a parabolic interior (45 % in-set; its boundary escapes slowly).
    private static MandelbrotCalculator ParabValley(int cap = 541)
        => At(-1.7719275337583773, -0.004891340407272891, 170.9109459358341, cap);

    // "Mini N Daggers": a minibrot in view (0.4 % in-set, resolved).
    private static MandelbrotCalculator MiniNDaggers(int cap = 1271)
        => At(-0.10480196408102489, -0.9285304024518232, 85865675.9844244, cap);

    // "Deep Lightning in Space" (7.58e26): solid at 300 (SM-1's test view).
    private static MandelbrotCalculator DeepLightning(int cap) => new(64, 48)
    {
        CenterX = -1.4181949444785762, CenterXLo = -7.4415882477902279E-17,
        CenterY = -0.12700786443815276, CenterYLo = -2.3429499355532375E-18,
        Zoom = 7.58348E+26, MaxIterations = cap, Quality = QualityPreset.Standard, ColorMap = new HsvPalette(),
    };

    private static double InSetShare(MandelbrotCalculator c)
    {
        int n = c.Width * c.Height, cap = c.MaxIterations;
        return c.IterationBuffer.Take(n).Count(v => v >= cap) / (double)n;
    }

    private static MandelbrotCalculator Rendered(MandelbrotCalculator c) { c.Calculate(); return c; }

    [Fact]
    public void The_Late_Split_Is_The_Last_Octave()
    {
        Assert.Equal(615, IterationRescue.LateFrom(1230));
        Assert.Equal(0, IterationRescue.LateFrom(1));
    }

    [Fact]
    public void Count_Is_The_Frame_Scan_With_Per_Row_Caps()
    {
        var c = new MandelbrotCalculator(4, 2) { MaxIterations = 100 };
        c.PerRowMaxIter = new[] { 50, 100 };
        int[] it = { 50, 25, 24, 10, 100, 99, 50, 49 };
        Array.Copy(it, c.IterationBuffer, 8);
        // Row 0 (cap 50): in-set 50; late 25. Row 1 (cap 100): in-set 100; late 99, 50.
        Assert.Equal(new IterationFrameCounts(8, 2, 3), IterationRescue.Count(c));

        var f = Rendered(Leaves());
        int n = W * H;
        var v = f.IterationBuffer.Take(n).ToArray();
        Assert.Equal(new IterationFrameCounts(n, v.Count(x => x >= LeavesCap), v.Count(x => x < LeavesCap && x >= LeavesCap / 2)),
            IterationRescue.Count(f));
    }

    [Fact]
    public void A_Formula_Short_Frame_Is_Raised_Until_Its_Black_Is_Not_Short()
    {
        var c = Rendered(Leaves());
        Assert.True(IterationRescue.LooksShort(IterationRescue.Count(c)), $"precondition: in-set {InSetShare(c):P1}");
        Assert.True(InSetShare(c) > 0.5);

        int raised = IterationRescue.TryRescue(c, CancellationToken.None, partial: true);
        Assert.True(raised > LeavesCap, $"raised = {raised}");
        Assert.Equal(raised, c.MaxIterations);
        Assert.True(InSetShare(c) < 0.01, $"still {InSetShare(c):P2} in-set at {raised}");

        // Independent of the probe: x4 the raised cap colours little more of the frame
        // (the climb stopped because the black left is not short).
        double freedPast = InSetShare(c) - InSetShare(Rendered(Leaves(raised * 4)));
        Assert.True(freedPast < 0.01, $"x4 past {raised} still colours {freedPast:P2}");
    }

    [Fact]
    public void A_Saved_Count_Is_Left_Alone()
    {
        var c = Rendered(Leaves());
        var before = (uint[])c.ColorBuffer.Clone();
        Assert.Equal(0, IterationRescue.TryRescue(c, CancellationToken.None));   // partial: false
        Assert.Equal(LeavesCap, c.MaxIterations);
        Assert.Equal(before, c.ColorBuffer);
    }

    public static TheoryData<string> GenuineBlack => new() { "parabolic", "minibrot" };

    [Theory]
    [MemberData(nameof(GenuineBlack))]
    public void Genuine_Black_Is_Left_Alone(string which)
    {
        Func<int, MandelbrotCalculator> make = which == "parabolic" ? cap => ParabValley(cap) : cap => MiniNDaggers(cap);
        var c = Rendered(make(which == "parabolic" ? 541 : 1271));
        double inSet = InSetShare(c);
        Assert.True(inSet >= IterationRescue.MinInSetShare, $"precondition: in-set {inSet:P2}");
        // Independent: the black is interior, not a short cap: 16x the cap colours under 1 %.
        double freed16 = inSet - InSetShare(Rendered(make(c.MaxIterations * 16)));
        Assert.True(freed16 < 0.01, $"precondition: 16x colours {freed16:P2}");

        Assert.False(IterationRescue.LooksShort(IterationRescue.Count(c)));
        // Past the gate too: the climb takes no step (a parabolic boundary colours about
        // 0.6 % of the frame per x4, but a few % of its black).
        Assert.Equal(0, IterationRescue.FindRescueIterations(c, partial: true, CancellationToken.None));
        int cap = c.MaxIterations;
        Assert.Equal(0, IterationRescue.TryRescue(c, CancellationToken.None, partial: true));
        Assert.Equal(cap, c.MaxIterations);
    }

    [Fact]
    public void Without_Partial_The_Climb_Is_SM1s()
    {
        var c = Rendered(DeepLightning(300));
        Assert.True(IterationRescue.IsAllInSet(c));
        int sm1 = IterationRescue.FindEscapingIterations(c, IterationRescue.Ceiling, CancellationToken.None);
        Assert.True(sm1 > 300);
        Assert.Equal(sm1, IterationRescue.FindRescueIterations(c, partial: false, CancellationToken.None));
        // With partial, a solid frame takes at least SM-1's cap (the first escape), and goes on
        // only while a step still colours part of it.
        int partial = IterationRescue.FindRescueIterations(c, partial: true, CancellationToken.None);
        Assert.True(partial >= sm1, $"partial {partial} < SM-1 {sm1}");
    }

    [Fact]
    public void The_Work_Budget_Stops_The_Climb()
    {
        var c = Rendered(Leaves());
        Assert.True(IterationRescue.FindRescueIterations(c, partial: true, CancellationToken.None) > LeavesCap);
        // The first probe (all 96 x 54 pixels counted in-set at the frame's cap, x 4,920) is over 1,000.
        Assert.Equal(0, IterationRescue.FindRescueIterations(c, partial: true, CancellationToken.None, workBudget: 1000));
    }

    [Fact]
    public void A_Cancelled_Partial_Climb_Returns_Zero()
    {
        var c = Rendered(Leaves());
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Equal(0, IterationRescue.TryRescue(c, cts.Token, partial: true));
        Assert.Equal(LeavesCap, c.MaxIterations);
    }

    // ── The Command builder's live seed ─────────────────────────────────────────

    [Fact]
    public void The_Live_Seed_Emits_The_Raised_Cap_Of_The_Frame_On_Screen()
    {
        double zl = Math.Log10(LeavesZoom);
        var raised = new RenderFrameInfo(LeavesX, LeavesY, LeavesZoom, 4920, 0, W, H, false, false,
            FractalType.Mandelbrot, ZoomLog10: zl, IterationsRaised: 4920);
        Assert.Equal(4920, LiveSeedIterations.For(false, 0, 0, LeavesCap, raised, LeavesX, zl));
        // A frame of another view, or none: the view's own count.
        Assert.Equal(LeavesCap, LiveSeedIterations.For(false, 0, 0, LeavesCap, raised, Math.BitIncrement(LeavesX), zl));
        Assert.Equal(LeavesCap, LiveSeedIterations.For(false, 0, 0, LeavesCap, raised, LeavesX, zl + 1e-6));
        Assert.Equal(LeavesCap, LiveSeedIterations.For(false, 0, 0, LeavesCap, null, LeavesX, zl));
        // A locked count is emitted as locked; an unraised frame keeps the saved count.
        Assert.Equal(300, LiveSeedIterations.For(true, 300, 0, LeavesCap, raised, LeavesX, zl));
        Assert.Equal(906, LiveSeedIterations.For(false, 0, 906, LeavesCap, raised with { IterationsRaised = 0 }, LeavesX, zl));
        // A raise never lowers the count (a raise reported for a lower cap than the view's).
        Assert.Equal(9000, LiveSeedIterations.For(false, 0, 9000, LeavesCap, raised, LeavesX, zl));
    }
}

/// <summary>#1426 — the live view: a formula cap is raised for a partly short frame, a
/// saved one is not, and the frame reports the raise.</summary>
[Collection(LiveRenderHostCollection.Name)]   // #2174: a live render host, run after the parallel phase
public sealed class S1426PartialIterationRescueHostTests
{
    private sealed class NullRenderer : IFractalRenderer
    {
        public void UpdateTexture(uint[] colorBuffer, int width, int height) { }
        public void Render() { }
        public void Resize(int width, int height) { }
        public string RendererDescription => "null";
        public bool VSync { get; set; }
        public void Dispose() { }
    }

    private static FractalViewState LeavesState(int savedIterations) => new()
    {
        FractalType = FractalType.Mandelbrot,
        CenterX = -1.1846944115509614, CenterY = -0.3027157915809806,
        Zoom = 41408987.26100714, Quality = QualityPreset.Standard,
        PreferredIterations = savedIterations,
    };

    private static RenderFrameInfo HostRender(FractalRenderHost host)
    {
        RenderFrameInfo info = default;
        using var done = new ManualResetEventSlim();
        EventHandler<RenderFrameInfo> h = (_, i) => { info = i; done.Set(); };
        host.FrameCompleted += h;
        try
        {
            host.Trigger(progressive: false);
            Assert.True(done.Wait(TimeSpan.FromSeconds(120)), "no frame completed");
        }
        finally { host.FrameCompleted -= h; }
        return info;
    }

    [Fact]
    public void A_Formula_Cap_Is_Raised_And_The_Frame_Says_So()
    {
        var state = LeavesState(0);
        int formula = state.Quality.ComputeIterationsLog10(state.ZoomLog10);
        Assert.Equal(1230, formula);   // precondition: the view measured for the issue
        using var host = new FractalRenderHost(new NullRenderer(), state, 192, 108, ColorPalette.BuiltIns[0]);
        var info = HostRender(host);
        Assert.True(info.Iterations > formula, $"reported {info.Iterations}");
        Assert.Equal(info.Iterations, info.IterationsRaised);

        // A re-render of the same view keeps the raise and says so again.
        var again = HostRender(host);
        Assert.Equal(info.Iterations, again.Iterations);
        Assert.Equal(info.Iterations, again.IterationsRaised);
    }

    [Fact]
    public void A_Saved_Cap_Is_Not_Raised()
    {
        var state = LeavesState(1230);
        using var host = new FractalRenderHost(new NullRenderer(), state, 192, 108, ColorPalette.BuiltIns[0]);
        var info = HostRender(host);
        Assert.Equal(1230, info.Iterations);
        Assert.Equal(0, info.IterationsRaised);
    }
}
