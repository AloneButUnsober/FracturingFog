// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// UserSystemVolumeCalculator.cs (#2167, Physics DSL P8 — epic #2159)
//
// User System Volume: the fates of a user system with three launch variables on a 3D grid over a
// launch box (Scattering/UserSystemFateVolume.cs), raymarched through the orbit camera. The grid is
// cached (one entry, keyed by everything that changes a fate or a colour), so camera moves and the
// Show / opacity settings only re-march. The trace and the raymarch run on the CPU; GPU routes for
// both are a follow-up (#2253). A text that does not parse, or one with two launch variables and no param, paints
// the frame yellow and the status bar says why.

using System;
using System.Linq;
using System.Threading;

using FracturingFog.CosmicWeb;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Rendering.Lighting;
using FracturingFog.Scattering;

namespace FracturingFog;

public sealed class UserSystemVolumeCalculator : IFractalCalculator, IStereoEyeCamera, IDepthAovSource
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
    /// <summary>The fate grid of the last frame (tests, status bar).</summary>
    public UserSystemFateGrid? LastGrid { get; private set; }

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
                       scene.Settings.InitialStep.ToString("R"), scene.Settings.MaxSteps, box, grid);

    /// <summary>The fate grid for <paramref name="p"/> (cached; colours are applied per frame).</summary>
    public static UserSystemFateGrid GridFor(FractalParameters p, CancellationToken ct = default)
    {
        var scene = UserSystemScene.Build(p);
        var box = UserSystemLaunchBox.Of(p);
        int g = UserSystemFateVolume.SanitiseGrid(p.UserSysVolumeGrid);
        string key = KeyOf(p, scene, box, g);
        lock (s_lock)
            if (s_grid != null && s_key == key) return s_grid;
        var grid = UserSystemFateVolume.Build(p, box, g, ct);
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
        try { grid = GridFor(p, ct); }
        catch (OperationCanceledException) { return; }
        if (ct.IsCancellationRequested) return;
        LastGrid = grid;
        LastError = grid.Error;
        var fx = p.Lighting;
        if (DepthRequested) fx.OverlayDepth = true;
        bool wantDepth = ScreenSpacePost.WantsDepthOutput(in fx);
        if (grid.Error != null)
        {
            LastPrecisionLabel = grid.Error;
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
        var (r, gr, b) = UserSystemFateVolume.Premultiplied(colours, cover);
        var vp = ParamsFor(p, cam, grid.Grid, ColorMap.InSetColor);
        CosmicWebVolumeFrame frame;
        try { frame = UserSystemFateVolume.Render(vp, cover, r, gr, b, ct); }
        catch (OperationCanceledException) { return; }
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
        LastPrecisionLabel = $"volume {grid.Grid}^3 ({grid.Seconds:0.#} s to trace){depth}; {fates}; undecided or not a launch: {grid.Fates.Length - decided}";
    }
}
