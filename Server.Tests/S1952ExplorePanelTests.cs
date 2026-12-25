// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1952 — Explore ▸ Find on the families past zoom 1e13, through the Control Center's view model: the panel is
// built as the shell builds it (a real host, input controller and shell), a command or a click goes in, and
// the view it leaves is checked against the finders and by closed forms. The finders themselves are
// S1952DeepFamilyFinderTests'.

using System;
using System.Diagnostics;
using System.Numerics;
using System.Threading;
using FracturingFog;
using FracturingFog.Abstractions.Explore;
using FracturingFog.Explore;
using FracturingFog.FFMath;
using FracturingFog.Hosting;
using FracturingFog.Input;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.Rendering;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.UI.Avalonia.ViewModels.Animation;
using FracturingFog.ViewState;
using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(LiveRenderHostCollection.Name)]
public sealed class S1952ExplorePanelTests : IDisposable
{
    private const int W = 64, H = 36;

    private sealed class NullRenderer : IFractalRenderer
    {
        public void UpdateTexture(uint[] colorBuffer, int width, int height) { }
        public void Render() { }
        public void Resize(int width, int height) { }
        public string RendererDescription => "null";
        public bool VSync { get; set; }
        public void Dispose() { }
    }

    private readonly ITestOutputHelper _output;
    private readonly FractalViewState _vs = new() { FractalType = FractalType.Mandelbrot, CenterX = -0.5, CenterY = 0, Zoom = 1.0 };
    private readonly FractalRenderHost _host;
    private readonly FractalInputController _input;
    private readonly ShellViewModel _shell;
    private readonly ControlCenterViewModel _cc;

    public S1952ExplorePanelTests(ITestOutputHelper output)
    {
        _output = output;
        AnimationBusHost.Initialize(() => { });   // before the shell's: the static bus must not keep this host
        _host = new FractalRenderHost(new NullRenderer(), _vs, W, H, ColorPalette.BuiltIns[0]);
        _input = new FractalInputController(_vs);
        _shell = new ShellViewModel(_host, _input, new HostColorThemeService(_host), new HostHelpContentProvider())
        {
            CreateDeepEquationMap = p => (DeepEquationMap.TryCreate(p, out string? why), why),
        };
        _cc = _shell.EnsureControlCenter();
    }

    public void Dispose()
    {
        AnimationBusHost.LookAhead = null;
        _host.Dispose();
    }

    private void Show(FractalType t, string cx, string cy, double zoomLog10, Action<FractalParameters>? set = null)
    {
        set?.Invoke(_vs.FractalParameters);
        _shell.Main.SelectedFractalType = t;
        int p = BigFloat.PrecisionForZoom(zoomLog10) + 64;
        _vs.SetCenterExact(new ExactCentre(BigFloat.Parse(cx, p), BigFloat.Parse(cy, p)));
        _vs.Zoom = Math.Pow(10, zoomLog10);
    }

    private string Run(Action start)
    {
        start();
        var clock = Stopwatch.StartNew();
        while (_cc.IsFinderBusy && clock.Elapsed < TimeSpan.FromSeconds(60)) Thread.Sleep(5);
        Assert.False(_cc.IsFinderBusy, "the search ended");
        _output.WriteLine($"{_cc.FinderStatus}  [zoom 10^{_vs.ZoomLog10:F2}, {clock.ElapsedMilliseconds} ms]");
        return _cc.FinderStatus;
    }

    private const double L2_10 = 3.3219280948873622;

    private static double Dist(in ExactCentre a, in ExactCentre b)
    {
        int p = Math.Max(a.Precision, b.Precision);
        return S1916DeepGeneralFinderTests.Log2Of(BigFloat.Sub(a.Re.WithPrecision(p), b.Re.WithPrecision(p), p),
                                                  BigFloat.Sub(a.Im.WithPrecision(p), b.Im.WithPrecision(p), p), p);
    }

    // The general finders frame a minibrot at 0.8 / size, the z² + c one at 1 / size.
    private static readonly double Framing = Math.Log10(0.8);

    // The period-60 nucleus on z² + c's antenna (size ~10⁻⁷¹), as decimal text.
    private static readonly string Antenna = S1916DeepGeneralFinderTests.AntennaNucleus(60, 400).ToString();

    /// <summary>c·z² + 1 is z² + c in w = c·z: the same nuclei and sizes, so the button must go exactly where
    /// the deep Mandelbrot finder goes from the same view.</summary>
    [Fact]
    public void Zoom_To_Minibrot_On_A_User_Equation_Past_Double()
    {
        const double zl = 20;
        Show(FractalType.UserEquation, Antenna, "0", zl, p => p.UserEquationSource = "c*z^2 + 1");
        var (w, h) = _host.LastPresentedSize;
        var expect = DeepNucleusFinder.FindMinibrot(_vs.CenterExact!.Value, DeepNucleusFinder.ViewDiskRadiusLog10(zl, w, h));
        Assert.True(expect.Found, "precondition");
        string status = Run(() => _cc.ZoomToMinibrotCommand.Execute().Subscribe());
        Assert.StartsWith($"Period {expect.Period} minibrot", status);
        Assert.Equal(Framing - expect.SizeLog10, _vs.ZoomLog10, 0.02);
        Assert.True(_vs.ZoomLog10 > 20);
        Assert.True(Dist(_vs.CenterExact!.Value, expect.Nucleus) < expect.SizeLog10 * L2_10 - 19);
    }

    [Theory]
    [InlineData("z^2 + z + c", "critical")]      // renders deep, no critical start
    [InlineData("abs(z) + c", "does not")]       // does not render deep
    [InlineData("z^2 + c + 0.01*n", "does not")]
    public void An_Equation_Without_A_Deep_Minibrot_Search_Says_Why(string eq, string part)
    {
        Show(FractalType.UserEquation, "-0.75", "0.1", 20, p => p.UserEquationSource = eq);
        string status = Run(() => _cc.ZoomToMinibrotCommand.Execute().Subscribe());
        Assert.Contains("1e13", status);
        Assert.Contains(part, status);
        Assert.Equal(20, _vs.ZoomLog10, 1e-9);   // the view stays
    }

    private void ClickCentre()
    {
        _cc.JuliaMorphCommand.Execute().Subscribe();
        Assert.True(_cc.IsPickArmed, _cc.FinderStatus);
        _input.OnPointerDown(new PointerInput(960, 540, 1920, 1080, PointerButton.Left, InputModifiers.None));
    }

    /// <summary>The same click on z² + c and on c·z² + 1 plans the same step, from a view past double and from
    /// one whose step crosses 1e13.</summary>
    [Theory]
    [InlineData(20)]
    [InlineData(9)]
    public void A_Morph_Click_On_A_User_Equation_Steps_As_On_The_Mandelbrot_Set(double zl)
    {
        Show(FractalType.UserEquation, Antenna, "0", zl, p => p.UserEquationSource = "c*z^2 + 1");
        var camera = new ViewCamera(_vs);
        double reach = Math.Log10(ControlCenterViewModel.MorphPickRadiusPx) + camera.ScaleLog10(1920, 1080);
        var expect = DeepNucleusFinder.FindMinibrot(camera.ExactWorldFromScreen(960, 540, 1920, 1080), reach);
        Assert.True(expect.Found, "precondition");
        double to = 0.5 * (zl + Framing - expect.SizeLog10);
        Assert.True(to > 13.1, $"precondition: the step passes 1e13 ({to:F1})");
        string status = Run(ClickCentre);
        Assert.StartsWith("Morph layer 1", status);
        Assert.Contains($"period-{expect.Period} ", status);
        Assert.Equal(to, _vs.ZoomLog10, 0.02);
        Assert.True(Dist(_vs.CenterExact ?? ExactCentre.FromDeep(_vs.GetCenter(), 400), expect.Nucleus) < -to * L2_10 - 15, "on the nucleus");
    }

    [Fact]
    public void A_Morph_Click_On_A_Multibrot_Goes_Past_Double()
    {
        // .0 1^39 (base 3): a period-40 minibrot of z³ + c (S1952DeepFamilyFinderTests), seen from 1e22.
        var at = DeepMultibrotRay.Land(new MultibrotMap(3), BaseAngle.FromDigits(3, "", "0" + new string('1', 39)));
        Assert.Equal(RayLandingStatus.Component, at.Status);
        Show(FractalType.Multibrot, at.Nucleus.Point.Re.ToString(), at.Nucleus.Point.Im.ToString(), 22, p => p.MultibrotExponent = 3);
        string status = Run(ClickCentre);
        Assert.StartsWith("Morph layer 1", status);
        Assert.True(_vs.ZoomLog10 > 23, "deeper");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_Long_Base_3_Angle_Lands_Past_Double(bool periodic)
    {
        // Beside .0(1) = 1/6: within |λ|^−40 of M(2, 1) of z³ + c, c² = ω − 1, |λ| = 3√3 (28.6 digits).
        Show(FractalType.Multibrot, "0", "0", 0, p => p.MultibrotExponent = 3);
        _cc.AngleText = periodic ? ".(0" + new string('1', 39) + ")" : ".0" + new string('1', 40) + "(0)";
        string status = Run(() => _cc.GoToAngleCommand.Execute().Subscribe());
        Assert.Contains(periodic ? "Period 40 minibrot" : "Misiurewicz point M(42,1)", status);
        Assert.True(_vs.ZoomLog10 > 25, $"zoom 10^{_vs.ZoomLog10:F1}");
        var c = _vs.CenterExact!.Value;
        var z = new Complex(c.Re.ToDouble(), c.Im.ToDouble());
        Assert.True(Complex.Abs(z * z - (Complex.FromPolarCoordinates(1, 2 * Math.PI / 3) - 1)) < 1e-14, "beside M(2, 1)");
        // A root of the orbit, by the Newton step written out in S1916's tests.
        S1916DeepGeneralFinderTests.Step f = (x, y, cr, ci, p) => { new MultibrotMap(3).StepBig(ref x, ref y, cr, ci, p); return (x, y); };
        double step = S1916DeepGeneralFinderTests.RootStepLog2(f, c, periodic ? 0 : 42, periodic ? 40 : 1, c.Precision + 200);
        Assert.True(step < -_vs.ZoomLog10 * L2_10 - 20, $"2^{step:F0}");
    }
}
