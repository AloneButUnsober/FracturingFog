// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1826 (#1427 part 3) — calculators of the same view share one reference orbit, and
// #1828 (item 3) — the orbit arrays hold only the limbs the tier computes.
//
// Checked independently of the sharing code: every adopted orbit is compared, limb by limb,
// and every adopted frame pixel by pixel, against a calculator that built its own. Views:
// c = the period-3 nucleus + 1e-12 (inside its bulb, so the orbit runs to the cap without a
// periodic stop: |z*|² ≈ 1e-24 stays far above any pixel tolerance here), at 1e15 (DD), 1e30
// (QD), 1e60 (OD) and 1e150 (AP).

using System;
using System.Linq;
using System.Threading;
using FracturingFog.FFMath;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.ViewState;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S1826SharedReferenceOrbitTests
{
    internal static ExactCentre Nucleus3(int prec)
    {
        var cr = BigFloat.Parse("-0.1225611668766536", prec);
        var ci = BigFloat.Parse("0.7448617666197446", prec);
        for (int step = 0; step < 30; step++)
        {
            BigFloat zr = BigFloat.Zero(prec), zi = BigFloat.Zero(prec), dr = BigFloat.Zero(prec), di = BigFloat.Zero(prec);
            for (int n = 1; n <= 3; n++)
            {
                var ndr = BigFloat.Add(BigFloat.Sub(BigFloat.Mul(zr, dr, prec), BigFloat.Mul(zi, di, prec), prec).ScaleB(1), BigFloat.FromDouble(1, prec), prec);
                var ndi = BigFloat.Add(BigFloat.Mul(zr, di, prec), BigFloat.Mul(zi, dr, prec), prec).ScaleB(1);
                var nzr = BigFloat.Add(BigFloat.Sub(BigFloat.Mul(zr, zr, prec), BigFloat.Mul(zi, zi, prec), prec), cr, prec);
                var nzi = BigFloat.Add(BigFloat.Mul(zr, zi, prec).ScaleB(1), ci, prec);
                zr = nzr; zi = nzi; dr = ndr; di = ndi;
            }
            var den = BigFloat.Add(BigFloat.Mul(dr, dr, prec), BigFloat.Mul(di, di, prec), prec);
            var qr = BigFloat.Div(BigFloat.Add(BigFloat.Mul(zr, dr, prec), BigFloat.Mul(zi, di, prec), prec), den, prec);
            var qi = BigFloat.Div(BigFloat.Sub(BigFloat.Mul(zi, dr, prec), BigFloat.Mul(zr, di, prec), prec), den, prec);
            cr = BigFloat.Sub(cr, qr, prec); ci = BigFloat.Sub(ci, qi, prec);
        }
        return new ExactCentre(cr, ci);
    }

    // The nucleus moved by `offset` along the real axis.
    private static ExactCentre Near(int zl, double offset)
    {
        int prec = BigFloat.PrecisionForZoom(zl) + 64;
        var n = Nucleus3(prec);
        return new ExactCentre(BigFloat.Add(n.Re, BigFloat.FromDouble(offset, prec), prec), n.Im);
    }

    private static MandelbrotCalculator Calc(ExactCentre c, int zl, int maxIter, int w = 16, int h = 16)
    {
        var calc = new MandelbrotCalculator(w, h) { MaxIterations = maxIter, ColorMap = new HsvPalette() };
        Move(calc, c, zl);
        return calc;
    }

    private static void Move(MandelbrotCalculator calc, ExactCentre c, int zl)
    {
        var d = c.ToDeep();
        calc.CenterX = d.Re.X0; calc.CenterXLo = d.Re.X1; calc.CenterX2 = d.Re.X2; calc.CenterX3 = d.Re.X3;
        calc.CenterX4 = d.Re.X4; calc.CenterX5 = d.Re.X5; calc.CenterX6 = d.Re.X6; calc.CenterX7 = d.Re.X7;
        calc.CenterY = d.Im.X0; calc.CenterYLo = d.Im.X1; calc.CenterY2 = d.Im.X2; calc.CenterY3 = d.Im.X3;
        calc.CenterY4 = d.Im.X4; calc.CenterY5 = d.Im.X5; calc.CenterY6 = d.Im.X6; calc.CenterY7 = d.Im.X7;
        calc.ApReferenceZoomLog10 = 100;
        calc.SetZoomLog10(zl);
        calc.SetDepth(c);
    }

    private static int TierFor(int zl) => zl switch { <= 25 => 0, <= 50 => 1, <= 100 => 2, _ => 3 };

    // Every limb of every stored Z_n.
    private static (OD Re, OD Im)[] Orbit(MandelbrotCalculator c, int len)
        => Enumerable.Range(0, len + 1).Select(c.ReferenceOrbitPoint).ToArray();

    private static void AssertSameOrbit((OD Re, OD Im)[] want, (OD Re, OD Im)[] got, string what)
    {
        Assert.True(want.Length == got.Length, $"{what}: length {got.Length - 1}, want {want.Length - 1}");
        for (int n = 0; n < want.Length; n++)
            Assert.True(want[n].Re.Equals(got[n].Re) && want[n].Im.Equals(got[n].Im),
                $"{what}: Z_{n} differs ({got[n].Re.X0}, {got[n].Im.X0}) vs ({want[n].Re.X0}, {want[n].Im.X0})");
    }

    // An independent check of the stored limbs (not a comparison with another calculator,
    // which would share any storage fault): Z_1 = c, exactly the centre's limbs at the tier's
    // width, and Z_2 = c² + c to the tier's precision, against BigFloat at 700 bits.
    private static void AssertTierExact(MandelbrotCalculator calc, ExactCentre c, int tier, string what)
    {
        const int P = 700;
        int limbs = tier switch { 0 => 2, 1 => 4, _ => 8 };
        static double[] L(OD v) => new[] { v.X0, v.X1, v.X2, v.X3, v.X4, v.X5, v.X6, v.X7 };
        var (r1, i1) = calc.ReferenceOrbitPoint(1);
        double[] wantRe = { calc.CenterX, calc.CenterXLo, calc.CenterX2, calc.CenterX3, calc.CenterX4, calc.CenterX5, calc.CenterX6, calc.CenterX7 };
        double[] wantIm = { calc.CenterY, calc.CenterYLo, calc.CenterY2, calc.CenterY3, calc.CenterY4, calc.CenterY5, calc.CenterY6, calc.CenterY7 };
        for (int k = 0; k < 8; k++)
        {
            Assert.True(L(r1)[k] == (k < limbs ? wantRe[k] : 0.0), $"{what}: Z_1 real limb {k} = {L(r1)[k]}, want {(k < limbs ? wantRe[k] : 0.0)}");
            Assert.True(L(i1)[k] == (k < limbs ? wantIm[k] : 0.0), $"{what}: Z_1 imaginary limb {k}");
        }
        static BigFloat Sum(double[] v) { var t = BigFloat.Zero(P); foreach (double x in v) t = BigFloat.Add(t, BigFloat.FromDouble(x, P), P); return t; }
        BigFloat cr = Sum(wantRe.Take(limbs).ToArray()), ci = Sum(wantIm.Take(limbs).ToArray());
        var zr2 = BigFloat.Add(BigFloat.Sub(BigFloat.Mul(cr, cr, P), BigFloat.Mul(ci, ci, P), P), cr, P);
        var zi2 = BigFloat.Add(BigFloat.Mul(cr, ci, P).ScaleB(1), ci, P);
        var (r2, i2) = calc.ReferenceOrbitPoint(2);
        double errR = Math.Abs(BigFloat.Sub(Sum(L(r2)), zr2, P).ToDouble() / zr2.ToDouble());
        double errI = Math.Abs(BigFloat.Sub(Sum(L(i2)), zi2, P).ToDouble() / zi2.ToDouble());
        double bound = Math.Pow(2, -(53 * limbs - 12));
        Assert.True(errR < bound && errI < bound, $"{what}: Z_2 off by {errR:E2} / {errI:E2}, tier bound {bound:E2}");
    }

    // ── #1828 item 3: only the tier's limbs ─────────────────────────────────────────────────

    [Fact]
    public void Each_Tier_Stores_Only_Its_Limbs_And_Tier_Switches_Stay_Exact()
    {
        const int Cap = 3000;
        var calc = Calc(Near(150, 1e-12), 60, Cap);
        // Every step changes the centre key the build compares (an AP orbit already serves an
        // OD frame at the same centre, by design, so AP is never followed by OD here).
        foreach (int zl in new[] { 60, 15, 30, 150, 30, 15, 60 })
        {
            Move(calc, Near(150, 1e-12), zl);
            int len = calc.BuildReferenceOrbit();
            Assert.Equal(Cap, len);   // runs to the cap: no periodic stop
            Assert.Equal(TierFor(zl), calc.ReferenceOrbitTier);
            int limbs = TierFor(zl) switch { 0 => 2, 1 => 4, _ => 8 };
            Assert.Equal(limbs, calc.ReferenceOrbitLimbs);
            int arrays = limbs * 2 + (limbs < 8 ? 1 : 0);   // DD 5, QD 9, OD / AP 16
            Assert.Equal((long)calc.ReferenceOrbitCapacity * 8 * arrays, calc.ReferenceOrbitBytes);
            AssertTierExact(calc, Near(150, 1e-12), TierFor(zl), $"zoom 1e{zl}");

            // A calculator that only ever built this tier: the same orbit, every limb (the
            // shared zero limbs stayed zero; the tier's own limbs are its own).
            var fresh = Calc(Near(150, 1e-12), zl, Cap);
            Assert.Equal(Cap, fresh.BuildReferenceOrbit());
            AssertSameOrbit(Orbit(fresh, Cap), Orbit(calc, len), $"zoom 1e{zl} after a tier switch");
            if (limbs < 8) Assert.All(Orbit(calc, len), z => Assert.True(z.Re.X4 == 0 && z.Im.X7 == 0));
        }
    }

    // ── #1826: sharing ──────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(15)]
    [InlineData(30)]
    [InlineData(60)]
    [InlineData(150)]
    public void An_Adopted_Orbit_Renders_As_A_Built_One_And_Copy_On_Write_Keeps_Both_Intact(int zl)
    {
        const int Cap = 2000;
        var a = Calc(Near(zl, 1e-12), zl, Cap);
        a.Calculate();
        var b = Calc(Near(zl, 1e-12), zl, Cap, 24, 20);   // another size, the same view
        b.OfferReferenceOrbit(a.ShareReferenceOrbit());
        b.Calculate();
        Assert.Equal(1, b.ReferenceOrbitsAdopted);

        var own = Calc(Near(zl, 1e-12), zl, Cap, 24, 20);
        own.Calculate();
        Assert.Equal(0, own.ReferenceOrbitsAdopted);
        Assert.Equal(own.IterationBuffer, b.IterationBuffer);
        Assert.Equal(own.ColorBuffer, b.ColorBuffer);
        var shared = Orbit(b, Cap);
        AssertSameOrbit(Orbit(own, Cap), shared, "adopted");

        // A moves and rebuilds: B's orbit (the same arrays until now) must not change.
        Move(a, Near(zl, 2e-12), zl);
        a.Calculate();
        AssertSameOrbit(shared, Orbit(b, Cap), "B after A rebuilt");
        var aOwn = Calc(Near(zl, 2e-12), zl, Cap);
        aOwn.Calculate();
        AssertSameOrbit(Orbit(aOwn, Cap), Orbit(a, Cap), "A's new orbit");
        b.Calculate();   // its own cache: nothing built, nothing adopted, the same frame
        Assert.Equal(1, b.ReferenceOrbitsAdopted);
        Assert.Equal(own.IterationBuffer, b.IterationBuffer);

        // And the other way: B moves while A's hand-out of its new orbit is adopted by C.
        var c = Calc(Near(zl, 2e-12), zl, Cap, 20, 16);
        c.OfferReferenceOrbit(a.ShareReferenceOrbit());
        c.Calculate();
        Assert.Equal(1, c.ReferenceOrbitsAdopted);
        var cOrbit = Orbit(c, Cap);
        Move(c, Near(zl, 3e-12), zl);
        c.Calculate();
        AssertSameOrbit(cOrbit, Orbit(a, Cap), "A after C rebuilt");
    }

    [Fact]
    public void A_Stale_Hand_Out_Is_Refused()
    {
        const int Cap = 2000, Zl = 30;
        var a = Calc(Near(Zl, 1e-12), Zl, Cap);
        a.Calculate();
        var s = a.ShareReferenceOrbit();
        Assert.NotNull(s);
        Move(a, Near(Zl, 2e-12), Zl);
        a.Calculate();   // nobody adopted: rebuilt in place, the hand-out's arrays now hold this orbit

        var b = Calc(Near(Zl, 1e-12), Zl, Cap, 24, 20);
        b.OfferReferenceOrbit(s);
        b.Calculate();
        Assert.Equal(0, b.ReferenceOrbitsAdopted);
        var own = Calc(Near(Zl, 1e-12), Zl, Cap, 24, 20);
        own.Calculate();
        Assert.Equal(own.IterationBuffer, b.IterationBuffer);
    }

    [Theory]
    [InlineData("centre")]
    [InlineData("tier")]
    [InlineData("cap above")]
    [InlineData("own cache")]
    public void An_Orbit_That_Would_Not_Serve_Is_Refused(string why)
    {
        const int Cap = 2000, Zl = 30;
        var a = Calc(Near(Zl, 1e-12), Zl, Cap);
        a.Calculate();
        var b = why switch
        {
            "centre" => Calc(Near(Zl, 2e-12), Zl, Cap, 24, 20),
            "tier" => Calc(Near(Zl, 1e-12), 15, Cap, 24, 20),
            "cap above" => Calc(Near(Zl, 1e-12), Zl, Cap + 500, 24, 20),
            _ => Calc(Near(Zl, 1e-12), Zl, Cap, 24, 20),
        };
        if (why == "own cache") b.Calculate();
        int genBefore = b.ReferenceOrbitGeneration;
        b.OfferReferenceOrbit(a.ShareReferenceOrbit());
        b.Calculate();
        Assert.Equal(0, b.ReferenceOrbitsAdopted);
        if (why == "own cache") Assert.Equal(genBefore, b.ReferenceOrbitGeneration);   // nothing built either
    }

    [Fact]
    public void A_Lower_Cap_Takes_A_Longer_Orbit()
    {
        const int Zl = 60;
        var a = Calc(Near(Zl, 1e-12), Zl, 3000);
        a.Calculate();
        var b = Calc(Near(Zl, 1e-12), Zl, 2000, 24, 20);
        b.OfferReferenceOrbit(a.ShareReferenceOrbit());
        b.Calculate();
        Assert.Equal(1, b.ReferenceOrbitsAdopted);
        var own = Calc(Near(Zl, 1e-12), Zl, 2000, 24, 20);
        own.Calculate();
        Assert.Equal(own.IterationBuffer, b.IterationBuffer);
    }

    [Fact]
    public void The_Rescue_Re_Render_Takes_The_Probe_Orbit()
    {
        // SM-1's "Deep Lightning in Space" (zoom 7.58e26, QD): all in set at 300 iterations.
        static MandelbrotCalculator Deep(int maxIter) => new(64, 48)
        {
            CenterX = -1.4181949444785762, CenterXLo = -7.4415882477902279E-17,
            CenterY = -0.12700786443815276, CenterYLo = -2.3429499355532375E-18,
            Zoom = 7.58348E+26, MaxIterations = maxIter, Quality = QualityPreset.Standard,
            ColorMap = new HsvPalette(),
        };
        var c = Deep(300);
        c.Calculate();
        Assert.True(IterationRescue.IsAllInSet(c));
        int found = IterationRescue.TryRescue(c, CancellationToken.None);
        Assert.True(found > 300, $"found {found}");
        Assert.Equal(1, c.ReferenceOrbitsAdopted);   // the probe built it at the cap found

        var direct = Deep(found);
        direct.Calculate();
        Assert.Equal(direct.IterationBuffer, c.IterationBuffer);
    }
}

// #1826 — a deep progressive frame on a live host: the main frame takes the orbit its preview
// stages built, and the frame is the one a calculator that built its own orbit renders.
[Collection(LiveRenderHostCollection.Name)]   // #2174: a live render host, run after the parallel phase
public sealed class S1826ProgressiveSharedOrbitTests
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

    [Fact]
    public void A_Deep_Progressive_Frame_Builds_Its_Orbit_Once()
    {
        const int W = 320, H = 256, Cap = 6000;   // progressive stages need ≥ 256×256 pixels
        var state = new FractalViewState
        {
            FractalType = FractalType.Mandelbrot, FractalParameters = new FractalParameters(),
            CenterX = -1.4181949444785762, CenterY = -0.12700786443815276, Zoom = 7.58348E+26,
        };
        state.CenterXLo = -7.4415882477902279E-17;
        state.CenterYLo = -2.3429499355532375E-18;
        state.LockedIterations = Cap;
        state.IterLocked = true;
        using var host = new FractalRenderHost(new NullRenderer(), state, W, H, new HsvPalette());
        using var done = new ManualResetEventSlim();
        host.FrameCompleted += (_, _) => done.Set();
        host.Trigger(progressive: true);
        Assert.True(done.Wait(TimeSpan.FromSeconds(120)), "no frame completed");

        var main = host.Mandelbrot;
        Assert.Equal(Cap, main.MaxIterations);
        Assert.True(main.ReferenceOrbitsAdopted >= 1, $"the main frame built its own orbit (adopted {main.ReferenceOrbitsAdopted})");
    }
}
