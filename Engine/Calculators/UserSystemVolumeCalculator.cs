// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// UserSystemVolumeCalculator.cs (#2167, Physics DSL P8 — epic #2159)
//
// User System Volume: the fates of a user system with three launch variables on a 3D grid over a
// launch box (Scattering/UserSystemFateVolume.cs), raymarched through the orbit camera. The grid is
// cached (one entry, keyed by everything that changes a fate or a colour), so camera moves and the
// Show / opacity settings only re-march. A text that does not parse, or one with two launch variables
// and no param, paints the frame yellow and the status bar says why.
//
// #2253 — GPU routes for both stages. The trace takes the 2D User System's GPU ODE route
// (Scattering/UserSystemFateVolumeGpu: fp32, the same gate and switches); a live frame may trace in
// fp32 where the GPU precision is Double, and the host's settle frame then traces in double on the
// CPU (an fp32 grid in the cache serves live frames only). The raymarch runs on the D3D11 / Vulkan
// kernel (Calculators/Gpu/UserSystemVolumeBackends) behind the same gate, else the CPU reference.
// LastGpuRoute names both stages.

using System;
using System.Linq;
using System.Threading;

using FracturingFog.Calculators.Gpu;
using FracturingFog.CosmicWeb;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Rendering.Lighting;
using FracturingFog.Scattering;

namespace FracturingFog;

public sealed class UserSystemVolumeCalculator : IFractalCalculator, FracturingFog.Render.IFrameReadoutSource, IStereoEyeCamera, IDepthAovSource,
    FracturingFog.Rendering.ILiveFrameCalculator, FracturingFog.Render.IGpuRouteSource
{
    public int Width { get; private set; }
    public int Height { get; private set; }
    public uint[] ColorBuffer { get; private set; } = Array.Empty<uint>();

    public double CenterX { get; set; }
    public double CenterY { get; set; }
    public double Zoom { get; set; } = 1.0;
    public int MaxIterations { get; set; } = 256;
    public QualityPreset Quality { get; set; } = QualityPreset.Standard;
    public IColorMap ColorMap { get; set; } = new HsvPalette();
    public bool SupportsZoomPan => true;
    public FractalParameters FractalParameters { get; set; } = new();

    public double StereoEyeOffset { get; set; }
    public float[]? DepthBuffer { get; private set; }
    public bool DepthRequested { get; set; }

    /// <summary>The parse error, or why there is no volume; null when the last frame rendered.</summary>
    public string? LastError { get; private set; }
    /// <summary>Status-bar text: the error, else the grid summary.</summary>
    public string? LastPrecisionLabel { get; private set; }
    string? FracturingFog.Render.IFrameReadoutSource.LastReadout => LastPrecisionLabel;   // #2272
    bool FracturingFog.Render.IFrameReadoutSource.LastReadoutIsProblem => LastError != null;
    /// <summary>The fate grid of the last frame (tests, status bar).</summary>
    public UserSystemFateGrid? LastGrid { get; private set; }

    // #2253 — the live host's switches (ILiveFrameCalculator) and the route of the last frame.
    public bool LiveFrame { get; set; }
    public LivePrecision LivePrecision { get; set; }
    public bool? GpuComputeAllowed { get; set; }
    public bool LastFrameApproximate { get; private set; }
    public FracturingFog.Render.GpuRoute LastGpuRoute { get; private set; }
    /// <summary>The raymarch backend of the last frame ("D3D11 (device)", "Vulkan (device)") or "CPU".</summary>
    public string? LastRaymarchBackend { get; private set; }

    public const uint ErrorColor = UserSystemCalculator.ErrorColor;

    private static readonly object s_lock = new();
    private static string? s_key;
    private static UserSystemFateGrid? s_grid;

    public UserSystemVolumeCalculator(int width, int height) => Resize(width, height);

    public void Resize(int width, int height)
    {
        Width = width;
        Height = height;
        ColorBuffer = new uint[width * height];
    }

    public static MathPlane3DCamera CameraFor(FractalParameters p, double zoom, int w, int h)
        => MathPlane3DCamera.For(p.UserSysVolumeCameraDistance, p.UserSysVolumeCameraTheta, p.UserSysVolumeCameraPhi,
                                 (p.CameraTargetX, p.CameraTargetY, p.CameraTargetZ), zoom, w, h,
                                 p.CameraRoll, p.CameraFovDegrees, MathPlane3DCamera.AdaptiveDetailDistance(p));

    /// <summary>Everything that changes a cell's fate or colour (the cache key).</summary>
    private static string KeyOf(FractalParameters p, UserSystemScene scene, UserSystemLaunchBox box, int grid)
        => string.Join("|", p.UserSysText, string.Join(",", scene.ParamValues.Select(v => v.ToString("R"))),
                       scene.TimeCap.ToString("R"), scene.StepCap.ToString("R"), scene.Settings.RelTol.ToString("R"),
                       scene.Settings.InitialStep.ToString("R"), scene.Settings.MaxSteps, box, grid,
                       p.UserSysGpuPrecision);   // #2253: Single may trace in fp32 on the GPU

    /// <summary>The fate grid for <paramref name="p"/> (cached; colours are applied per frame). #2253: with
    /// <paramref name="frame"/> the trace may take the GPU route; an fp32 grid traced for a live frame
    /// (<see cref="UserSystemFateGrid.Approximate"/>) serves later live frames, and a final frame traces again.</summary>
    public static UserSystemFateGrid GridFor(FractalParameters p, CancellationToken ct = default,
        FracturingFog.Rendering.ILiveFrameCalculator? frame = null)
    {
        var scene = UserSystemScene.Build(p);
        var box = UserSystemLaunchBox.Of(p);
        int g = UserSystemFateVolume.SanitiseGrid(p.UserSysVolumeGrid);
        string key = KeyOf(p, scene, box, g);
        bool live = frame?.LiveFrame == true;
        lock (s_lock)
            if (s_grid != null && s_key == key && (!s_grid.Approximate || live)) return s_grid;
        var grid = UserSystemFateVolume.Build(p, box, g, frame, ct);
        if (ct.IsCancellationRequested) return grid;
        lock (s_lock) { s_key = key; s_grid = grid; }
        return grid;
    }

    /// <summary>Kernel parameters for this frame (the Cosmic Web volume's, with this type's opacity and steps).</summary>
    public static CosmicWebVolumeParams ParamsFor(FractalParameters p, MathPlane3DCamera cam, int grid, uint background)
        => VolumeRaymarch.ParamsFor(cam, grid, p.UserSysVolumeSteps, p.UserSysVolumeOpacity, 1.0, false, background, Brightness);

    /// <summary>Emission gain: a one-cell sheet is only partly opaque, so its colour is lifted (FF's pick).</summary>
    public const double Brightness = 1.6;

    public void Calculate(CancellationToken ct = default)
    {
        var p = FractalParameters;
        DepthBuffer = null;
        UserSystemFateGrid grid;
        try { grid = GridFor(p, ct, this); }
        catch (OperationCanceledException) { return; }   // #2214: a cancelled frame keeps the last route
        if (ct.IsCancellationRequested) return;
        LastGrid = grid;
        LastError = grid.Error;
        LastFrameApproximate = grid.Approximate;
        var fx = p.Lighting;
        if (DepthRequested) fx.OverlayDepth = true;
        bool wantDepth = ScreenSpacePost.WantsDepthOutput(in fx);
        if (grid.Error != null)
        {
            LastPrecisionLabel = grid.Error;
            LastGpuRoute = default;
            LastRaymarchBackend = null;
            Array.Fill(ColorBuffer, ErrorColor);
            if (wantDepth) { DepthBuffer = new float[Width * Height]; Array.Fill(DepthBuffer, ScreenSpacePost.DepthMiss); }
            return;
        }
        int w = Width, h = Height;
        var cam = CameraFor(p, Zoom, w, h);
        if (StereoEyeOffset != 0)
        {
            double o = StereoEyeOffset;
            cam = cam with { Eye = (cam.Eye.X + cam.Right.X * o, cam.Eye.Y + cam.Right.Y * o, cam.Eye.Z + cam.Right.Z * o) };
        }
        var cover = UserSystemFateVolume.Coverage(grid, p.UserSysVolumeShow, p.UserSysVolumeFate);
        var colours = grid.Colours(UserSystemCalculator.ColourFn(ColorMap, MaxIterations, UserSystemScene.Build(p)));
        var vp = ParamsFor(p, cam, grid.Grid, ColorMap.InSetColor);
        // #2253 — the raymarch on the GPU when the gate and a kernel allow, else the CPU reference.
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var (frame, rmRoute, rmBackend) = RaymarchGpu(p, vp, grid, colours, cover, ct);
        if (ct.IsCancellationRequested) return;
        if (frame == null)
        {
            var (r, gr, b) = UserSystemFateVolume.Premultiplied(colours, cover);
            try { frame = UserSystemFateVolume.Render(vp, cover, r, gr, b, ct); }
            catch (OperationCanceledException) { return; }
        }
        double rmMs = sw.Elapsed.TotalMilliseconds;
        LastRaymarchBackend = rmBackend ?? "CPU";
        LastGpuRoute = RouteOf(grid, rmRoute, rmBackend != null);
        Array.Copy(frame.Colour, ColorBuffer, Math.Min(frame.Colour.Length, ColorBuffer.Length));
        if (wantDepth)
        {
            var d = new float[frame.Depth.Length];
            for (int i = 0; i < d.Length; i++) d[i] = float.IsPositiveInfinity(frame.Depth[i]) ? ScreenSpacePost.DepthMiss : frame.Depth[i];
            DepthBuffer = d;
        }
        int decided = grid.FateCells.Sum();
        string fates = string.Join(", ", grid.FateCells.Select((n, k) => (n, k)).Where(x => x.n > 0).Select(x => $"fate {x.k}: {x.n}"));
        string depth = grid.Depth == UserSystemFateVolume.DepthAxis.FirstParam ? "; up = the first param (two launch variables)" : "";
        string traced = grid.Backend != null ? $"on the GPU, {grid.Backend}" : "on the CPU";
        LastPrecisionLabel = $"volume {grid.Grid}^3 ({grid.Seconds:0.#} s to trace {traced}{(grid.Approximate ? ", live" : "")}){depth}; {fates}; " +
                             $"undecided or not a launch: {grid.Fates.Length - decided}; raymarch {LastRaymarchBackend} {rmMs:0} ms";
    }

    // #2253 — the packed field of the last GPU raymarch: a frame with the same cells reuses it, so the
    // kernel keeps its upload (camera moves, opacity and steps).
    private static readonly object s_fieldLock = new();
    private static UserSystemVolumeField? s_field;

    /// <summary>The packed field for <paramref name="colours"/> and <paramref name="cover"/> (the cached one when
    /// the cells are the same), or null when the coverage is not 0 / 1.</summary>
    public static UserSystemVolumeField? FieldFor(int g, uint[] colours, float[] cover)
    {
        var cells = UserSystemVolumeField.PackCells(colours, cover);
        if (cells == null) return null;
        lock (s_fieldLock)
            if (s_field != null && s_field.Grid == g && s_field.Cells.AsSpan().SequenceEqual(cells)) return s_field;
        var field = new UserSystemVolumeField(g, cells, UserSystemFateVolume.Smoothed(cover, g));
        lock (s_fieldLock) s_field = field;
        return field;
    }

    private (CosmicWebVolumeFrame? Frame, FracturingFog.Render.GpuRoute Route, string? Backend) RaymarchGpu(
        FractalParameters p, in CosmicWebVolumeParams vp, UserSystemFateGrid grid, uint[] colours, float[] cover, CancellationToken ct)
    {
        var fx = p.Lighting;
        if (FracturingFog.Calculators.Gpu.OdeGpuRoute.Gate(GpuComputeAllowed, in fx) is { } gate) return (null, gate, null);
        var choice = UserSystemVolumeBackends.Selection;
        if (choice == UserSystemVolumeBackends.Choice.Cpu)
            return (null, FracturingFog.Render.GpuRoute.Cpu("CPU forced", $"{UserSystemVolumeBackends.EnvName} selects the CPU raymarch"), null);
        var kernel = UserSystemVolumeBackends.KernelFor(choice);
        if (kernel == null)
            return (null, FracturingFog.Render.GpuRoute.Cpu("no GPU backend", "no D3D11 / Vulkan volume raymarch kernel on this machine"), null);
        var field = FieldFor(grid.Grid, colours, cover);
        if (field == null)
            return (null, FracturingFog.Render.GpuRoute.Cpu("CPU raymarch", "the coverage is not 0 / 1, so the field does not pack"), null);
        var frame = kernel.Render(vp, field, ct);
        if (frame == null)
            return (null, ct.IsCancellationRequested ? default
                : FracturingFog.Render.GpuRoute.Cpu("GPU failed", $"{kernel.Backend} volume raymarch failed: {kernel.LastError}"), null);
        return (frame, FracturingFog.Render.GpuRoute.OnDevice(kernel.Backend, kernel.DeviceName, "fate raymarch"),
                $"{kernel.Backend} ({kernel.DeviceName})");
    }

    /// <summary>#2253 — one route for both stages: a GPU trace leads ("[GPU fp32: device]"); a CPU trace
    /// under a GPU raymarch says "[GPU raymarch: device]"; else the CPU and the trace's reason.</summary>
    public static FracturingFog.Render.GpuRoute RouteOf(UserSystemFateGrid grid, FracturingFog.Render.GpuRoute raymarch, bool raymarchOnGpu)
    {
        var trace = grid.Route;
        string rm = raymarchOnGpu ? $"raymarch on {raymarch.Detail ?? raymarch.Reason}" : $"raymarch on the CPU{(raymarch.Reason is { } why ? $" ({why})" : "")}";
        if (trace.State == FracturingFog.Render.GpuRouteState.Gpu)
            return trace with { Detail = $"trace: {trace.Detail ?? trace.Reason}; {rm}" };
        string tr = trace.State == FracturingFog.Render.GpuRouteState.CpuFallback
            ? $"trace on the CPU ({trace.Reason}{(trace.Detail is { } d && d != trace.Reason ? $": {d}" : "")})" : "trace on the CPU";
        if (raymarchOnGpu)
            return raymarch with { Detail = $"{raymarch.Detail}; {tr}", Mode = "raymarch" };
        if (trace.State == FracturingFog.Render.GpuRouteState.CpuFallback)
            return trace with { Detail = $"{tr}; {rm}" };
        return raymarch.State == FracturingFog.Render.GpuRouteState.CpuFallback ? raymarch with { Detail = $"{rm}; {tr}" } : raymarch;
    }
}
