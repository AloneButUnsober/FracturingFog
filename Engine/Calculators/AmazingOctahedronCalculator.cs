// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// AmazingOctahedronCalculator.cs
//
// #2229 - CPU distance-estimation raymarcher for Pupukuusikko's Amazing Octahedron
// (fractalforums.org, topic 5705, 2026-12-09), a variant of Tom Lowe's Amazing Box /
// Mandelbox (2010). Per iteration:
//
//   k  = MaxR^2 / max(|z|^2, MinR^2);  z *= k;  dr *= k       sphere inversion, BEFORE the fold
//   z  = 2*clamp(z, -Fold, Fold) - z                          box fold
//   z  = Scale*z + c;  dr = |Scale|*dr + (Julia ? 0 : 1)      scale + add
//   de = min(de, | |z| - Shell | / dr)                        running distance to a sphere shell
//
// The surface is the sphere of radius Shell seen through every iterate, so the distance is a
// running minimum and there is no escape test in it. Map, distance rule, default values and the
// step multiplier are the author's, as passed on by the project owner
// (Docs/Resources-Bibliography.md); the raymarcher around them is FF's own, the same as
// MandelboxCalculator. The De struct below is the one copy of the formula: the GPU kernel
// (Gpu/AmazingOctahedronGpuCalculator.cs) runs the same struct.
//
// That distance is linear: it leaves out that the inversion bends space, so it is an estimate and a
// step by it can be too long. AmazingOctaDeMultiplier shortens every step. FF adds a second rule
// (AmazingOctaStepRule) that cannot be too long. A ball of radius t about z, |z| = r, goes into a ball
// of radius MaxR^2 t / (r (r - t)) under the inversion, from |w - w'| = MaxR^2 |z - z'| / (|z| |z'|);
// the fold never lengthens a distance. Written as A t / (1 - B t), the bounds of all steps chain into
//
//   A = dr (the same running derivative),  B += dr / |z| before each inversion
//   safe distance to the shell from this iterate = d / (dr + B d),  d = | |z| - Shell |
//
// which is the author's d / dr with one more term, and is a proven lower bound with or without the
// + 1 of the added point (1 <= 1 / (1 - B t)).

using System;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.Calculators.Gpu;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.Rendering.Lighting;

namespace FracturingFog;

public sealed class AmazingOctahedronCalculator : IFractalCalculator, IStereoEyeCamera, IDepthAovSource, FracturingFog.Rendering.ILowResPreviewCalculator, FracturingFog.Rendering.IAdaptiveAaCalculator, FracturingFog.Render.IGpuRouteSource, FracturingFog.Rendering.IRaymarch3DCameraSource, FracturingFog.Render.IDistanceProbeSource
{
    /// <summary>#1733 — the camera of the last frame (B3: overlays draw with it).</summary>
    public FracturingFog.Rendering.Raymarch3DCamera? LastCamera { get; private set; }
    /// <summary>#2077 — the distance estimator of the last frame (CameraPathProbe).</summary>
    public Func<double, double, double, double>? LastDistanceEstimator { get; private set; }

    public int Width { get; private set; }
    public int Height { get; private set; }
    public uint[] ColorBuffer { get; private set; } = Array.Empty<uint>();

    /// <summary>P2 — low-res interactive preview. See Mandelbulb for contract.</summary>
    public bool LowResPreview { get; set; } = false;
    /// <summary>#1373 — the host preview stage's scale for the next frame (null: the default).</summary>
    public double? LowResPreviewScaleOverride { get; set; }

    /// <summary>#1382 — adaptive anti-aliasing (Supersampling.AccumulateAlt): with a
    /// mask the CPU march computes only the marked pixels of a jittered sample.</summary>
    public byte[]? PixelMask { get; set; }
    public FracturingFog.Rendering.AdaptiveAa AdaptiveAa => FracturingFog.Rendering.AdaptiveAa.From(FractalParameters);
    public bool MaskExact => FractalParameters is { } maskFp && ScreenSpacePost.PixelLocal3D(maskFp.Lighting);

    public double CenterX { get; set; } = 0.0;
    public double CenterY { get; set; } = 0.0;
    public double Zoom { get; set; } = 1.0;
    public int MaxIterations { get; set; } = 96;

    public QualityPreset Quality { get; set; } = QualityPreset.Standard;
    public IColorMap ColorMap { get; set; } = new HsvPalette();

    public bool SupportsZoomPan => true;

    public FractalParameters FractalParameters { get; set; } = new();

    /// <inheritdoc/>
    public double StereoEyeOffset { get; set; }

    /// <inheritdoc/>
    public float[]? DepthBuffer { get; private set; }
    /// <summary>#1734 — publish the depth for the 3D math overlay.</summary>
    public bool DepthRequested { get; set; }

    // Lazily-constructed GPU calculator (see MandelbulbCalculator for the contract).
    private AmazingOctahedronGpuCalculator? _gpu;

    public AmazingOctahedronCalculator(int width, int height) => Resize(width, height);

    public void Resize(int width, int height)
    {
        Width = width;
        Height = height;
        ColorBuffer = new uint[width * height];
    }

    /// <summary>#1173-M — GPU route of the last frame (GPU, or CPU and why).</summary>
    public FracturingFog.Render.GpuRoute LastGpuRoute { get; private set; }

    public void Calculate(CancellationToken ct = default)
    {
        DepthBuffer = null;   // #1009 — never describe an older frame
        ColorMap.MaxIterations = 256;
        int fullW = Width;
        int fullH = Height;
        // P2 — low-res preview.
        bool lowRes = LowResPreview;
        double lrScale = FracturingFog.Rendering.LowResPreview.EffectiveScale(lowRes, LowResPreviewScaleOverride, FractalParameters.LowResPreviewScale);   // #1373
        var dims = FracturingFog.Rendering.LowResPreview.ComputeDims(fullW, fullH, lrScale);
        int width = dims.Width;
        int height = dims.Height;
        uint[] renderBuffer = lowRes ? new uint[width * height] : ColorBuffer;

        int maxSteps = Math.Max(16, FractalParameters.AmazingOctaMaxSteps);
        double omega = SphereRelax.Clamp(FractalParameters.MarchRelaxation);   // #1335 over-relaxed sphere tracing
        double eps = Math.Max(1e-5, FractalParameters.AmazingOctaEpsilon);
        // The one distance the march, the shading, the GPU kernel and the mesh export use.
        var deStruct = AmazingOctahedronDe.From(FractalParameters);

        // Keep the camera outside the ball that holds the set, whatever the Zoom: past the floor
        // the lens zooms in (smaller FOV) instead of the camera going into the set.
        double setRadius = AmazingOctahedronDe.SetRadius(FractalParameters);
        double camDistFloor = setRadius;
        double rawCamDist = FractalParameters.AmazingOctaCameraDistance / Math.Max(0.05, Zoom);
        camDistFloor = CameraPoseRig.Floor(FractalParameters, camDistFloor);   // #2077 — a free camera may come close
        double camDist = Math.Max(camDistFloor, rawCamDist);
        double camTheta = FractalParameters.AmazingOctaCameraTheta;
        double camPhi = FractalParameters.AmazingOctaCameraPhi;

        double camX = camDist * Math.Sin(camPhi) * Math.Cos(camTheta);
        double camY = camDist * Math.Cos(camPhi);
        double camZ = camDist * Math.Sin(camPhi) * Math.Sin(camTheta);

        double[] fwd = Normalize3(-camX, -camY, -camZ);
        double[] worldUp = { 0, 1, 0 };
        double[] right = Normalize3(
            fwd[1] * worldUp[2] - fwd[2] * worldUp[1],
            fwd[2] * worldUp[0] - fwd[0] * worldUp[2],
            fwd[0] * worldUp[1] - fwd[1] * worldUp[0]);
        double[] up = {
            right[1] * fwd[2] - right[2] * fwd[1],
            right[2] * fwd[0] - right[0] * fwd[2],
            right[0] * fwd[1] - right[1] * fwd[0],
        };
        CameraPoseRig.Place(FractalParameters, ref camX, ref camY, ref camZ, right, up);   // #2077 — pose target + roll

        // Phase 20b — true per-eye camera offset along the right basis.
        double eyeOffset = StereoEyeOffset;
        if (eyeOffset != 0)
        {
            camX += right[0] * eyeOffset;
            camY += right[1] * eyeOffset;
            camZ += right[2] * eyeOffset;
        }

        double aspect = (double)width / height;
        // FOV narrows once camera is at its floor — so additional Zoom past
        // the floor acts as a lens zoom rather than a no-op.
        double fovBase = CameraPoseRig.FovScale(FractalParameters, Math.Tan(0.5 * Math.PI / 3.0)); // 60° FOV
        double zoomLensFactor = rawCamDist >= camDistFloor
            ? 1.0
            : Math.Max(0.05, rawCamDist / camDistFloor);
        double fovScale = fovBase * zoomLensFactor;

        double panU = CenterX;
        double panV = -CenterY;
        // #1079 — the froxel volume frames this exact camera (zoom / floor clamp,
        // eye offset, zoom lens, pan).
        var froxelView = ScreenSpacePost.Froxel3DViewOf(camX, camY, camZ, fwd[0], fwd[1], fwd[2],
            right[0], right[1], right[2], up[0], up[1], up[2], fovScale, panU, panV, camDist);
        LastCamera = FracturingFog.Rendering.Raymarch3DCamera.From(froxelView, width, height);   // #1733

        double[] light = Normalize3(
            Math.Sin(FractalParameters.AmazingOctaLightPhi) * Math.Cos(FractalParameters.AmazingOctaLightTheta),
            Math.Cos(FractalParameters.AmazingOctaLightPhi),
            Math.Sin(FractalParameters.AmazingOctaLightPhi) * Math.Sin(FractalParameters.AmazingOctaLightTheta));

        // Phase 1c — Lighting struct is authoritative for Light1/2/3.
        var fx = FractalParameters.Lighting;
        if (DepthRequested) fx.OverlayDepth = true;   // #1734 — the 3D math overlay wants the depth
        // #1068 — froxel volumetrics: shade fog-free + arm the depth G-buffer;
        // the volume is composited after SSAO from the unstripped froxelFx.
        var froxelFx = fx;
        fx = ScreenSpacePost.FogFreeForFroxel3D(in fx);
        // Vol-color slice D (#180) — bake the active theme gradient for the
        // volumetric palette remap (no-op unless VolumePaletteStrength > 0).
        VolumePaletteBaker.Bake(ref fx, ColorMap);
        eps = CameraPoseRig.DetailEps(FractalParameters, eps, in deStruct, camX, camY, camZ);   // #2077 — distance-aware detail
        LastDistanceEstimator = ((IDistanceEstimator)deStruct).Evaluate;   // #2077 — boxed copy for the path probe

        // Scene escape budget: from the camera through the set and out of the far side. Shared
        // by the CPU and the GPU path.
        double sceneRadius = CameraPoseRig.Far(FractalParameters, camDist + setRadius * 2.0 + 4.0, camDist, setRadius * 2.0 + 4.0);   // #2077

        // Opt-in GPU raymarch path; Gpu3DRoute.Gate says why a frame stays on the CPU.
        var gpuGate = Gpu3DRoute.Gate(in fx, lowRes);
        LastGpuRoute = gpuGate ?? default;
        if (gpuGate is null)
        {
            // The post stack's G-buffers, from the kernel, allocated under the CPU path's
            // conditions (#1070 / #1172). Beauty only: a view mode leaves them empty on the CPU too.
            bool gpuPost = fx.DebugAov == AovView.Beauty;
            bool gpuG = gpuPost && ScreenSpacePost.WantsGBuffer(in fx);
            float[]? gpuDepth = ScreenSpacePost.GpuWantsDepth(in fx) || gpuG ? new float[width * height] : null;   // #323 — froxel and/or stereo depth
            float[]? gpuNormal = gpuG ? new float[3 * width * height] : null;
            float[]? gpuHdr = gpuPost && ScreenSpacePost.WantsHdrPost(in fx) ? new float[3 * width * height] : null;
            var rp = new GpuRaymarchParams
            {
                Width = width, Height = height,
                CamX = camX, CamY = camY, CamZ = camZ,
                TargetX = 0, TargetY = 0, TargetZ = 0,
                FwdX = fwd[0], FwdY = fwd[1], FwdZ = fwd[2],
                RightX = right[0], RightY = right[1], RightZ = right[2],
                UpX = up[0], UpY = up[1], UpZ = up[2],
                FovScale = fovScale, Aspect = aspect,
                PanU = panU, PanV = panV,
                LightX = light[0], LightY = light[1], LightZ = light[2],
                MaxSteps = maxSteps, Eps = eps, Relaxation = omega,   // #1335
                CullRadiusSq = 0.0,
                InSetColor = ColorMap.InSetColor,
                // S3 (#567) — thin-lens DOF on the GPU kernel. Inactive (aperture 0 /
                // one sample) -> the single centre ray -> byte-identical. Focus auto-
                // resolves to the camera distance when unset.
                DofAperture = ThinLensDof.IsActive(in fx) ? fx.DofAperture : 0.0,
                DofFocus = ThinLensDof.FocusDistance(in fx, camDist),
                DofSamples = ThinLensDof.SampleCount(in fx),
            };
            var sp = GpuShadingParams.Build(in fx);
            // The CPU trace's colour-map albedo (#1172): same smooth coefficients, and wide enough
            // for the trap colours.
            uint[] albedoLut = GpuAlbedoLut.Bake(ColorMap, 192.0, 0.5, sceneRadius, ref sp, minSMax: AmazingOctahedronDe.TrapSmoothMax);
            uint[]? hdriEnv = GpuHdriEnv.Resolve(in fx, ref sp);   // #1173-B / G2.3 — HDRI sky, ambient + reflections
            _gpu ??= new AmazingOctahedronGpuCalculator();
            bool gpuOk = _gpu.Render(renderBuffer, rp, sp, deStruct, sceneRadius, fx.VolumePalette, gpuDepth, ct, gpuNormal, gpuHdr, albedoLut, hdriEnv);
            LastGpuRoute = Gpu3DRoute.AfterRender(gpuOk, _gpu.LastError);
            if (gpuOk)
            {
                DepthBuffer = ScreenSpacePost.PublishDepth(gpuDepth, width, height, width, height, in fx, valid: !ThinLensDof.IsActive(in fx));   // #323 — stereo depth from the GPU trace
                ScreenSpacePost.ApplyPost3D(renderBuffer, gpuHdr, gpuDepth, gpuNormal, width, height,
                    ThinLensDof.IsActive(in fx), in fx, in froxelView, in froxelFx, in deStruct);   // #1172 — the full post stack on the GPU frame
                // #84 — the GPU branch returns before the CPU tail; draw the debug
                // HUD directly so the light compass still appears on GPU frames.
                ScreenSpacePost.FinishFrame3D(renderBuffer, width, height, in fx, preview: lowRes);
                return;
            }
        }

        // Phase 4 — G-buffer for SSAO post-pass.
        float[]? depthBuf = null;
        float[]? normalBuf = null;
        if (ScreenSpacePost.WantsGBuffer(in fx))   // #1009 — was SSAO-only
        {
            depthBuf = new float[width * height];
            normalBuf = new float[3 * width * height];
            ScreenSpacePost.ClearGBuffer(depthBuf, normalBuf);
        }
        // Phase 7 — HDR buffer for tonemap/bloom.
        float[]? hdrBuf = null;
        bool wantPost = fx.ToneMap != ToneMapOperator.None || fx.BloomStrength > 0;
        if (wantPost)
        {
            hdrBuf = new float[3 * width * height];
            ScreenSpacePost.ClearHdrBuffer(hdrBuf);
        }

        // S3 (#389/#567) — physically-based thin-lens DoF. When armed, each pixel
        // averages fx.DofSamples aperture taps re-aimed through the focal point
        // (shared ThinLensDof accumulator), replacing the screen-space gather. Off
        // / aperture 0 → the single-ray path below, untouched (byte-identical).
        bool thinLensDof = ThinLensDof.IsActive(in fx);
        int dofN = ThinLensDof.SampleCount(in fx);
        double dofFocus = ThinLensDof.FocusDistance(in fx, camDist);
        double dofAperture = fx.DofAperture;

        // #1337 — the live view's temporal AO / shadow reuse (no-op without a cache).
        TemporalLighting.BeginFrame(width, height,
            new PinholeCamera(camX, camY, camZ, right[0], right[1], right[2], up[0], up[1], up[2],
                fwd[0], fwd[1], fwd[2], fovScale, aspect, panU, panV),
            TemporalLighting.SceneKey(in fx, eps, in deStruct),
            usable: !thinLensDof && eyeOffset == 0 && fx.DebugAov == AovView.Beauty);

        // #1390 — the live view's distance-field cache (#1336): march the baked field
        // while only the camera moves (no field: the DE itself, the same frame).
        var fde = DistanceFieldCache.For(in deStruct, setRadius, eps, camX, camY, camZ, camDist,
            2.0 * fovScale / height, usable: !thinLensDof);

        // #1382 — adaptive AA: only the marked pixels (a full-size, full-detail frame).
        byte[]? mask = !lowRes && width == fullW && height == fullH
            && PixelMask is { } pmask && pmask.Length == width * height ? pmask : null;
        Parallel.For(0, height, new ParallelOptions { CancellationToken = ct }, y =>
        {
            if (ct.IsCancellationRequested) return;
            double v = (1.0 - 2.0 * (y + 0.5) / height) * fovScale + panV;
            int rowBase = y * width;
            float[] hdrScratch = thinLensDof ? new float[3] : null!;

            // Trace + shade one primary ray for a thin-lens aperture tap (mirrors
            // the single-ray path below; returns the LDR colour + a linear-HDR
            // sample). Defined per-thread so hdrScratch isn't shared across rows.
            uint ShadeRay(double ox, double oy, double oz, double dx, double dy, double dz,
                          out float hr, out float hg, out float hb)
            {
                double sx = ox, sy = oy, sz = oz, tT = 0; bool sHit = false; int sStep = 0;
                var relax = new SphereRelax(omega);   // #1335 over-relaxed sphere tracing
                for (int step = 0; step < maxSteps; step++)
                {
                    double dist = deStruct.Evaluate(sx, sy, sz);
                    // #1335: the step here overshot (spheres apart): back up, march plainly.
                    double back = relax.BackOff(dist);
                    if (back > 0) { sx -= dx * back; sy -= dy * back; sz -= dz * back; tT -= back; continue; }
                    if (dist < eps) { sHit = true; sStep = step; break; }
                    if (tT > sceneRadius) break;
                    double rs = relax.Step(dist);   // #1335
                    sx += dx * rs; sy += dy * rs; sz += dz * rs; tT += rs;
                }
                if (!sHit)
                {
                    uint sky = ShadingPipeline.MissColor(dx, dy, dz, in fx, ColorMap.InSetColor);
                    hr = ((sky >> 16) & 0xFF) / 255f; hg = ((sky >> 8) & 0xFF) / 255f; hb = (sky & 0xFF) / 255f;
                    return sky;
                }
                double hn = eps * 2;
                double sn0 = deStruct.Evaluate(sx + hn, sy, sz) - deStruct.Evaluate(sx - hn, sy, sz);
                double sn1 = deStruct.Evaluate(sx, sy + hn, sz) - deStruct.Evaluate(sx, sy - hn, sz);
                double sn2 = deStruct.Evaluate(sx, sy, sz + hn) - deStruct.Evaluate(sx, sy, sz - hn);
                var snrm = Normalize3(sn0, sn1, sn2);
                float ssmooth = deStruct.ColorValue(sx, sy, sz);
                if (ssmooth < 0f) ssmooth = (float)sStep * (192f / Math.Max(1, maxSteps)) + (float)(tT * 0.5);
                uint sbase = (uint)ColorMap.Map(ssmooth, 0f, 256, (float)snrm[0], (float)snrm[1]);
                var sinputs = new ShadingInputs(sx, sy, sz, snrm[0], snrm[1], snrm[2], dx, dy, dz, tT, 0.0, sStep, eps);
                ScreenSpacePost.ClearHdrBuffer(hdrScratch);
                uint col = ShadingPipeline.Shade<AmazingOctahedronDe>(
                    in sinputs, sbase, in fx, in deStruct, true, 0, null, null, hdrScratch);
                if (!float.IsNaN(hdrScratch[0])) { hr = hdrScratch[0]; hg = hdrScratch[1]; hb = hdrScratch[2]; }
                else { hr = ((col >> 16) & 0xFF) / 255f; hg = ((col >> 8) & 0xFF) / 255f; hb = (col & 0xFF) / 255f; }
                return col;
            }

            for (int x = 0; x < width; x++)
            {
                if (mask != null && mask[rowBase + x] == 0) continue;   // #1382
                double u = (2.0 * (x + 0.5) / width - 1.0) * fovScale * aspect + panU;
                double rdx = right[0] * u + up[0] * v + fwd[0];
                double rdy = right[1] * u + up[1] * v + fwd[1];
                double rdz = right[2] * u + up[2] * v + fwd[2];
                var dn = Normalize3(rdx, rdy, rdz);
                rdx = dn[0]; rdy = dn[1]; rdz = dn[2];

                if (thinLensDof)
                {
                    ThinLensDof.AccumulatePixel(
                        x, y, rowBase + x, dofN, 13,
                        camX, camY, camZ, rdx, rdy, rdz,
                        right[0], right[1], right[2], up[0], up[1], up[2],
                        dofFocus, dofAperture, renderBuffer, hdrBuf, ShadeRay);
                    continue;
                }

                double px = camX, py = camY, pz = camZ;
                double tTotal = 0;
                bool hit = false;
                int hitStep = 0;

                var relax = new SphereRelax(omega);   // #1335 over-relaxed sphere tracing
                for (int step = 0; step < maxSteps; step++)
                {
                    double dist = fde.Evaluate(px, py, pz);
                    // #1335: the step here overshot (spheres apart): back up, march plainly.
                    double back = relax.BackOff(dist);
                    if (back > 0) { px -= rdx * back; py -= rdy * back; pz -= rdz * back; tTotal -= back; continue; }
                    if (dist < eps) { hit = true; hitStep = step; break; }
                    if (tTotal > sceneRadius) break;
                    double rs = relax.Step(dist);   // #1335
                    px += rdx * rs; py += rdy * rs; pz += rdz * rs;
                    tTotal += rs;
                }

                int idx = rowBase + x;
                if (!hit)
                {
                    // Ray-miss → sky backdrop when toggle on; InSetColor off (see MandelbulbCalculator).
                    renderBuffer[idx] = ShadingPipeline.MissColor(rdx, rdy, rdz, in fx, ColorMap.InSetColor);
                    continue;
                }

                fde.ObserveHit(x, y, tTotal);   // #1390: the next frame's voxel level
                double h = fde.NormalStep(eps * 2);   // #1390: half a voxel on the field
                double n0 = fde.Evaluate(px + h, py, pz) - fde.Evaluate(px - h, py, pz);
                double n1 = fde.Evaluate(px, py + h, pz) - fde.Evaluate(px, py - h, pz);
                double n2 = fde.Evaluate(px, py, pz + h) - fde.Evaluate(px, py, pz - h);
                var nrm = Normalize3(n0, n1, n2);

                // Colour: the orbit trap at the hit, or (Step + depth) the scaled step count
                // plus a small depth part, as the other 3D families.
                float smooth = deStruct.ColorValue(px, py, pz);
                if (smooth < 0f) smooth = (float)hitStep * (192f / Math.Max(1, maxSteps)) + (float)(tTotal * 0.5);
                uint baseColor = (uint)ColorMap.Map(smooth, 0f, 256, (float)nrm[0], (float)nrm[1]);

                // Phase 2 — shading via shared pipeline.
                var inputs = new ShadingInputs(
                    px, py, pz, nrm[0], nrm[1], nrm[2],
                    rdx, rdy, rdz, tTotal, 0.0, hitStep, eps);
                renderBuffer[idx] = ShadingPipeline.Shade<FieldOrDe<AmazingOctahedronDe>>(
                    in inputs, baseColor, in fx, in fde, true,
                    idx, depthBuf, normalBuf, hdrBuf);
            }
        });

        // Thin-lens DoF integrates the lens itself and skips the depth/normal
        // G-buffer, so the screen-space passes keyed on it (SSAO / screen DoF /
        // edge-ink) are bypassed while it's on; tonemap/bloom still consume the
        // averaged HDR.
        ScreenSpacePost.BeginGpuFrame(renderBuffer, width, height, in fx);
        if (depthBuf is not null && normalBuf is not null && !thinLensDof)
            ScreenSpacePost.ApplySsao(renderBuffer, depthBuf, normalBuf, width, height, in fx);
        ScreenSpacePost.ApplyFroxel3D(renderBuffer, hdrBuf, depthBuf, width, height,
            in froxelView, in froxelFx, in fde);   // #1068 / #1069 shadowed by the DE
        if (hdrBuf is not null && depthBuf is not null && !thinLensDof)
            ScreenSpacePost.ApplyHdrDof(hdrBuf, depthBuf, width, height, in fx);
        if (hdrBuf is not null)
            ScreenSpacePost.ApplyToneMapBloom(renderBuffer, hdrBuf, width, height, in fx);
        if (depthBuf is not null && normalBuf is not null && !thinLensDof)
            ScreenSpacePost.ApplyEdgeInk(renderBuffer, depthBuf, normalBuf, width, height, in fx);
        ScreenSpacePost.EndGpuFrame(in fx);

        // #1009 — publish the depth for post-frame passes (Fake stereo).
        DepthBuffer = ScreenSpacePost.PublishDepth(depthBuf, width, height, fullW, fullH, in fx, valid: !thinLensDof);

        if (lowRes)
            FracturingFog.Rendering.LowResPreview.UpscaleNearest(
                renderBuffer, width, height, ColorBuffer, fullW, fullH);

        // #84 — light-direction compass / param bars / scene clock. Standalone
        // final pass on the composited full-res buffer so it survives both the
        // low-res upscale and the GPU-raymarch early-out. Self-guards on flags.
        ScreenSpacePost.FinishFrame3D(ColorBuffer, fullW, fullH, in fx, preview: lowRes);
    }

    private static double[] Normalize3(double x, double y, double z)
    {
        double len = Math.Sqrt(x * x + y * y + z * z);
        if (len < 1e-10) return new[] { 0.0, 0.0, 0.0 };
        return new[] { x / len, y / len, z / len };
    }
}

/// <summary>#2229 - the Amazing Octahedron's distance and orbit trap (formula and credit: the header of
/// this file). A value struct with plain fields, so the CPU march, the shading pipeline, the mesh
/// export and the ILGPU kernel all run this one copy.
/// <para>Rays that pass the surface, measured against 1/25 of the step from a camera at
/// <see cref="SetRadius"/>. The author's rule at his multiplier 0.5: 0.4 % at the default values, 9 % at
/// Fold 0.35, 64 to 80 % in Julia mode; at 0.25 it is 0.1 % or less, 3 % at worst in Julia mode. The bound at
/// full step: none in any of twelve settings, in 16 to 20 steps a ray in Julia mode and 70 to 114
/// outside it, against 8 to 22 for the author's rule at 0.5. Hence the Auto choice.</para></summary>
public readonly struct AmazingOctahedronDe : IDistanceEstimator, IOrbitTrapEstimator, IGpuSurface
{
    private readonly double _scale, _fold, _maxR2, _minR2, _shell, _bailout2, _multiplier;
    private readonly double _jx, _jy, _jz;
    private readonly int _iter, _julia, _bound, _color, _colorIter;

    /// <summary>Colour-map value of one unit of trap distance: a trap of 2 is one pass of the palette
    /// (the 0..256 range the 3D families map).</summary>
    public const double TrapSmoothScale = 128.0;
    /// <summary>The largest colour-map value the trap colours give.</summary>
    public const double TrapSmoothMax = 256.0;

    public AmazingOctahedronDe(double scale, double fold, double inversionRadius, double innerRadius, double shellRadius,
        int iterations, double bailout, double multiplier, bool julia, double jx, double jy, double jz,
        AmazingOctaStepRule stepRule = AmazingOctaStepRule.Auto,
        AmazingOctaColorSource colorSource = AmazingOctaColorSource.TrapRadius, int colorIterations = 3)
    {
        double maxR = Math.Max(1e-3, Math.Abs(inversionRadius));
        double minR = Math.Max(1e-12, innerRadius);   // never 0: the centre would give 0 * infinity
        _scale = scale; _fold = Math.Max(0.0, fold); _maxR2 = maxR * maxR; _minR2 = minR * minR;
        _shell = Math.Max(0.0, shellRadius);
        double bail = Math.Max(1.0, bailout);
        _bailout2 = bail * bail;
        _multiplier = Math.Max(1e-3, multiplier);
        _julia = julia ? 1 : 0; _jx = jx; _jy = jy; _jz = jz;
        _bound = stepRule == AmazingOctaStepRule.Bound || (stepRule == AmazingOctaStepRule.Auto && julia) ? 1 : 0;
        _iter = Math.Max(1, iterations);
        _color = (int)colorSource; _colorIter = Math.Max(1, colorIterations);
    }

    /// <summary>The distance of <paramref name="p"/>'s Amazing Octahedron settings.</summary>
    public static AmazingOctahedronDe From(FractalParameters p) => new(
        p.AmazingOctaScale, p.AmazingOctaFold, p.AmazingOctaInversionRadius, p.AmazingOctaInnerRadius, p.AmazingOctaShellRadius,
        p.AmazingOctaIterations, p.AmazingOctaBailout, p.AmazingOctaDeMultiplier,
        p.AmazingOctaJulia, p.AmazingOctaJuliaX, p.AmazingOctaJuliaY, p.AmazingOctaJuliaZ,
        p.AmazingOctaStepRule, p.AmazingOctaColorSource, p.AmazingOctaColorIterations);

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public double Evaluate(double x, double y, double z)
    {
        double cx = _julia != 0 ? _jx : x, cy = _julia != 0 ? _jy : y, cz = _julia != 0 ? _jz : z;
        double add = _julia != 0 ? 0.0 : 1.0, absScale = Math.Abs(_scale), two = 2.0 * _fold;
        double dr = 1.0, de = 1e20, bend = 0.0;
        for (int i = 0; i < _iter; i++)
        {
            // Sphere inversion (inside the inner radius: a constant zoom, which bends nothing).
            double r2 = x * x + y * y + z * z;
            if (_bound != 0 && r2 > _minR2) bend += dr / Math.Sqrt(r2);
            double k = _maxR2 / (r2 > _minR2 ? r2 : _minR2);
            x *= k; y *= k; z *= k; dr *= k;
            // Box fold: 2*clamp(z, -Fold, Fold) - z.
            if (x > _fold) x = two - x; else if (x < -_fold) x = -two - x;
            if (y > _fold) y = two - y; else if (y < -_fold) y = -two - y;
            if (z > _fold) z = two - z; else if (z < -_fold) z = -two - z;
            x = _scale * x + cx; y = _scale * y + cy; z = _scale * z + cz;
            dr = absScale * dr + add;
            r2 = x * x + y * y + z * z;
            double d = Math.Abs(Math.Sqrt(r2) - _shell);
            d /= dr + bend * d;
            if (d < de) de = d;
            if (r2 > _bailout2) break;
        }
        return _multiplier * de;
    }

    /// <summary>How near the first iterates come to the origin, a coordinate plane or both: the smallest
    /// of |x|, |y|, |z| and |z| squared, the trap the author's script fills
    /// (<c>min(abs(vec4(z, dot(z,z))))</c>), or one of its parts.</summary>
    public double Trap(double x, double y, double z)
    {
        double cx = _julia != 0 ? _jx : x, cy = _julia != 0 ? _jy : y, cz = _julia != 0 ? _jz : z;
        double two = 2.0 * _fold, tx = 1e20, ty = 1e20, tz = 1e20, tr = 1e20;
        int n = _iter < _colorIter ? _iter : _colorIter;
        for (int i = 0; i < n; i++)
        {
            double r2 = x * x + y * y + z * z;
            double k = _maxR2 / (r2 > _minR2 ? r2 : _minR2);
            x *= k; y *= k; z *= k;
            if (x > _fold) x = two - x; else if (x < -_fold) x = -two - x;
            if (y > _fold) y = two - y; else if (y < -_fold) y = -two - y;
            if (z > _fold) z = two - z; else if (z < -_fold) z = -two - z;
            x = _scale * x + cx; y = _scale * y + cy; z = _scale * z + cz;
            r2 = x * x + y * y + z * z;
            tx = Math.Min(tx, Math.Abs(x)); ty = Math.Min(ty, Math.Abs(y)); tz = Math.Min(tz, Math.Abs(z));
            tr = Math.Min(tr, r2);
            if (r2 > _bailout2) break;
        }
        if (_color == (int)AmazingOctaColorSource.TrapX) return tx;
        if (_color == (int)AmazingOctaColorSource.TrapY) return ty;
        if (_color == (int)AmazingOctaColorSource.TrapZ) return tz;
        if (_color == (int)AmazingOctaColorSource.TrapNearest) return Math.Min(Math.Min(tx, ty), Math.Min(tz, tr));
        return Math.Sqrt(tr);
    }

    /// <summary>The colour-map value at a surface point, or -1 for the step + depth colours.</summary>
    public float ColorValue(double x, double y, double z)
        => _color == (int)AmazingOctaColorSource.StepDepth ? -1f : (float)Math.Min(TrapSmoothMax, TrapSmoothScale * Trap(x, y, z));

    /// <summary>Mesh colours (0..1 over the palette): the same trap as the picture; the radius trap for
    /// the step + depth colours, which need a camera.</summary>
    public double OrbitTrap(double x, double y, double z)
        => Math.Min(1.0, Trap(x, y, z) * (TrapSmoothScale / TrapSmoothMax));

    /// <summary>Radius of a ball about the origin that holds the whole set (Julia mode: capped at 20).
    /// <para>Normal mode, a proof: the fold never lengthens a vector and the inversion gives
    /// |w| &lt;= MaxR^2/|z|, so an iterate of size at least rho goes to one of size at least
    /// |c| - |Scale| MaxR^2/rho. With |c| at least rho + |Scale| MaxR^2/rho every iterate stays at rho or
    /// more, and with rho at least Shell none meets the shell. rho = max(Shell, MaxR sqrt|Scale|) makes
    /// that radius smallest.</para>
    /// <para>Julia mode, a proof too: the first step takes z to C plus a vector no longer than
    /// |Scale| MaxR^2/|z|, so the set reaches out no farther than |Scale| MaxR^2 over a safe distance from C
    /// to the set, C itself counted as an iterate. A C on or near the set has a set without end:
    /// capped.</para></summary>
    public static double SetRadius(FractalParameters p)
    {
        const double Cap = 20.0;
        double maxR = Math.Max(1e-3, Math.Abs(p.AmazingOctaInversionRadius));
        double shell = Math.Max(0.0, p.AmazingOctaShellRadius), s = Math.Abs(p.AmazingOctaScale);
        double rho = Math.Max(Math.Max(shell, 1e-3), maxR * Math.Sqrt(s));
        if (!p.AmazingOctaJulia) return rho + s * maxR * maxR / rho;
        double cx = p.AmazingOctaJuliaX, cy = p.AmazingOctaJuliaY, cz = p.AmazingOctaJuliaZ;
        double toSet = Math.Min(Math.Abs(Math.Sqrt(cx * cx + cy * cy + cz * cz) - shell), SafeDistance(p).Evaluate(cx, cy, cz));
        return Math.Clamp(s * maxR * maxR / Math.Max(toSet, 1e-9), 0.05, Cap);
    }

    /// <summary>The proven lower bound at full step, whatever the settings step by.</summary>
    private static AmazingOctahedronDe SafeDistance(FractalParameters p) => new(
        p.AmazingOctaScale, p.AmazingOctaFold, p.AmazingOctaInversionRadius, p.AmazingOctaInnerRadius, p.AmazingOctaShellRadius,
        p.AmazingOctaIterations, p.AmazingOctaBailout, 1.0,
        p.AmazingOctaJulia, p.AmazingOctaJuliaX, p.AmazingOctaJuliaY, p.AmazingOctaJuliaZ, AmazingOctaStepRule.Bound);

    /// <summary>Half width of the mesh export's cube: how far out rays from a sphere at
    /// <see cref="SetRadius"/> first meet the surface, plus a margin. The proven ball is more than twice
    /// as wide as the default form, which would leave nine tenths of the sampling grid empty.</summary>
    public static double MeshRange(FractalParameters p)
    {
        double from = SetRadius(p), far = 0;
        var de = SafeDistance(p);
        const int Rays = 4096;
        for (int i = -7; i < Rays; i++)
        {
            double x, y, z;
            if (i < 0)
            {
                // The octahedron's tips and the cube's corners and their mirror images: the likely extremes.
                int k = i + 7;
                (x, y, z) = k < 3 ? (k == 0 ? 1.0 : 0, k == 1 ? 1.0 : 0, k == 2 ? 1.0 : 0)
                    : ((k & 1) != 0 ? 1.0 : -1.0, 1.0, (k & 2) != 0 ? 1.0 : -1.0);
                double l = Math.Sqrt(x * x + y * y + z * z);
                x /= l; y /= l; z /= l;
            }
            else
            {
                y = 1.0 - 2.0 * (i + 0.5) / Rays;   // Fibonacci sphere
                double ring = Math.Sqrt(1.0 - y * y), a = i * 2.399963229728653;
                x = ring * Math.Cos(a); z = ring * Math.Sin(a);
            }
            for (int side = 1; side >= -1; side -= 2)
            {
                double r = from;
                for (int step = 0; step < 400 && r > far; step++)
                {
                    double d = de.Evaluate(side * x * r, side * y * r, side * z * r);
                    if (d < 1e-3) { far = r; break; }
                    r -= d;
                }
            }
        }
        return far > 0 ? Math.Min(from, far * 1.1) : from;
    }
}
