// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2214 — physics GPU frames showed "GPU error" in the status bar on an RTX 5080. The GPU was fine
// (--odegpuprobe passes there): the ODE / black hole kernels return null when the frame's token is
// cancelled, and the route code read every null as a device failure. Since #2197 the live view sends
// physics frames to the GPU and cancels them on every drag, zoom and superseded settle frame, and the
// host keeps a superseded frame's status bookkeeping (#86), so the error tag stuck on fast GPUs.
//
// Independent checks (fake backends that behave as the real ones do: cancel = return null):
//   • every ODE family and the black hole tracer: a frame cancelled during its GPU trace keeps the
//     route of the last finished frame, and never reports "GPU error";
//   • a real failure (null without cancellation) still reports "GPU error" with the kernel's message,
//     so the fix does not hide genuine device problems.

using System;
using System.Linq;
using System.Threading;
using FracturingFog;
using FracturingFog.Calculators.Gpu;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.Rendering;
using FracturingFog.Scattering;
using Xunit;

namespace FracturingFog.Server.Tests;

// Installs OdeTraceBackends / BlackHoleTraceBackends factories (process-wide): the ODE backend tests' serial collection.
[Collection(OdeGpuBackendsCollection.Name)]
public sealed class S2214CancelledGpuFrameTests
{
    private const int W = 48, H = 32;
    private const string Tag = "[GPU fp32 live: test device]";

    /// <summary>How the fake backend ends its next trace.</summary>
    private enum Next { Finish, CancelMidTrace, Fail }

    /// <summary>An ODE backend that finishes, cancels the frame mid-trace (returning null, as
    /// OdeD3D11Kernel / OdeVulkanKernel do), or fails (null with an error, no cancellation).</summary>
    private sealed class FakeOdeKernel : IOdeTraceKernel
    {
        public Next Next;
        public CancellationTokenSource? Cts;
        public string Backend => "Fake";
        public string DeviceName => "test device";
        public string LastError { get; private set; } = "";
        public bool SupportsDouble => true;
        public OdeResult? Trace(OdeJob job, CancellationToken ct = default)
        {
            switch (Next)
            {
                case Next.CancelMidTrace: Cts!.Cancel(); LastError = ""; return null;
                case Next.Fail: LastError = "ODE D3D11 trace failed: device hung"; return null;
            }
            LastError = "";
            var r = new OdeResult(job.Count, job.Family.Dimension, job.Family.Channels);
            Array.Fill(r.Fate, 3);
            return r;
        }
        public void Dispose() { }
    }

    private sealed class FakeBlackHoleKernel : IBlackHoleTraceKernel
    {
        public Next Next;
        public CancellationTokenSource? Cts;
        public string Backend => "Fake";
        public string DeviceName => "test device";
        public string LastError { get; private set; } = "";
        public BlackHoleShadowGpuCalculator.Outcomes? Trace(in BlackHoleGpuParams p, bool single, CancellationToken ct = default)
        {
            switch (Next)
            {
                case Next.CancelMidTrace: Cts!.Cancel(); LastError = ""; return null;
                case Next.Fail: LastError = "black hole trace failed: device hung"; return null;
            }
            LastError = "";
            int n = p.Width * p.Height;
            return new BlackHoleShadowGpuCalculator.Outcomes(new int[n], new double[n * BlackHoleShadowGpuCalculator.DataStride]);
        }
        public void Dispose() { }
    }

    /// <summary>Finish a live frame, cancel the next mid-trace, then fail one: the cancelled frame
    /// keeps the finished frame's route; the failed one says "GPU error".</summary>
    private static void CheckFamily(string name, IFractalCalculator calc, Action<Next, CancellationTokenSource> arm)
    {
        var lf = (ILiveFrameCalculator)calc;
        var route = (IGpuRouteSource)calc;
        lf.GpuComputeAllowed = true;
        lf.LiveFrame = true;

        using (var cts = new CancellationTokenSource())
        {
            arm(Next.Finish, cts);
            calc.Calculate(cts.Token);
            Assert.True(Tag == route.LastGpuRoute.StatusTag, $"{name}: finished frame {route.LastGpuRoute.StatusTag}");
        }
        using (var cts = new CancellationTokenSource())
        {
            arm(Next.CancelMidTrace, cts);
            calc.Calculate(cts.Token);
            Assert.True(cts.IsCancellationRequested, $"{name}: the fake did not reach the GPU trace");
            Assert.True(Tag == route.LastGpuRoute.StatusTag,
                $"{name}: cancelled frame reported {route.LastGpuRoute.StatusTag} ({route.LastGpuRoute.Detail})");
        }
        using (var cts = new CancellationTokenSource())
        {
            arm(Next.Fail, cts);
            calc.Calculate(cts.Token);
            Assert.True("[CPU: GPU error]" == route.LastGpuRoute.StatusTag, $"{name}: failed frame {route.LastGpuRoute.StatusTag}");
            Assert.Contains("device hung", route.LastGpuRoute.Detail);
        }
    }

    [Fact]
    public void A_Cancelled_Ode_Frame_Keeps_The_Last_Route_And_A_Failed_One_Still_Says_Gpu_Error()
    {
        var d3d = OdeTraceBackends.D3D11Factory;
        var vk = OdeTraceBackends.VulkanFactory;
        var hh = HenonHeilesCalculator.GpuSelection;
        var us = UserSystemCalculator.GpuSelection;
        var shared = OdeGpuRoute.Shared;
        var fake = new FakeOdeKernel();
        try
        {
            OdeTraceBackends.ResetForTests();
            OdeTraceBackends.D3D11Factory = () => fake;
            OdeTraceBackends.VulkanFactory = null;
            HenonHeilesCalculator.GpuSelection = OdeGpuRoute.Mode.Gpu;
            UserSystemCalculator.GpuSelection = OdeGpuRoute.Mode.Gpu;
            OdeGpuRoute.Shared = OdeGpuRoute.Mode.Gpu;
            void Arm(Next n, CancellationTokenSource c) { fake.Next = n; fake.Cts = c; }

            CheckFamily("Henon-Heiles", new HenonHeilesCalculator(W, H) { FractalParameters = new FractalParameters(), ColorMap = new HsvPalette() }, Arm);
            CheckFamily("three-body", new ThreeBodyCalculator(W, H) { FractalParameters = new FractalParameters(), ColorMap = new HsvPalette() }, Arm);
            CheckFamily("spinning binaries", new SpinningBinaryCalculator(W, H) { FractalParameters = new FractalParameters(), ColorMap = new HsvPalette() }, Arm);

            var region = FractalRegionLibrary.Instance.BuiltIns.Single(r => r.Name == "User System - Driven Pendulum");
            var up = new FractalParameters();
            region.Params!.ApplyTo(up);
            CheckFamily("user system", new UserSystemCalculator(W, H)
            {
                FractalParameters = up, ColorMap = new HsvPalette(), CenterX = region.CenterX, CenterY = region.CenterY, Zoom = region.Zoom,
            }, Arm);
        }
        finally
        {
            HenonHeilesCalculator.GpuSelection = hh;
            UserSystemCalculator.GpuSelection = us;
            OdeGpuRoute.Shared = shared;
            OdeTraceBackends.ResetForTests();
            OdeTraceBackends.D3D11Factory = d3d;
            OdeTraceBackends.VulkanFactory = vk;
        }
    }

    [Fact]
    public void A_Cancelled_Black_Hole_Frame_Keeps_The_Last_Route_And_A_Failed_One_Still_Says_Gpu_Error()
    {
        var beforeFactory = BlackHoleTraceBackends.D3D11Factory;
        var beforeSel = BlackHoleTraceBackends.Selection;
        var beforeGpu = BlackHoleShadowCalculator.GpuSelection;
        var fake = new FakeBlackHoleKernel();
        try
        {
            BlackHoleTraceBackends.ResetForTests();
            BlackHoleTraceBackends.D3D11Factory = () => fake;
            BlackHoleTraceBackends.Selection = BlackHoleTraceBackends.Choice.D3D11;
            BlackHoleShadowCalculator.GpuSelection = BlackHoleShadowCalculator.GpuBlackHoleMode.Gpu;
            CheckFamily("black hole", new BlackHoleShadowCalculator(W, H) { FractalParameters = new FractalParameters(), ColorMap = new HsvPalette() },
                (n, c) => { fake.Next = n; fake.Cts = c; });
        }
        finally
        {
            BlackHoleShadowCalculator.GpuSelection = beforeGpu;
            BlackHoleTraceBackends.Selection = beforeSel;
            BlackHoleTraceBackends.ResetForTests();
            BlackHoleTraceBackends.D3D11Factory = beforeFactory;
        }
    }
}
