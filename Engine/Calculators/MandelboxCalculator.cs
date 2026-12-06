// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// MandelboxCalculator.cs
//
// CPU distance-estimation raymarcher for the Mandelbox (box-fold +
// sphere-fold + scale, Tom Lowe 2010). Parallel-scanline render mirroring
// MandelbulbCalculator. Output color blended from surface normal + step
// count via the active IColorMap. DE is exact in the linear-derivative
// sense — folds are tracked as conditional sign flips on dz with a single
// scale-by-r²/min² (or fixed²/r²) inside the sphere-fold band.

using System;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.Calculators.Gpu;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.Rendering.Lighting;

namespace FracturingFog;

public sealed class MandelboxCalculator : IFractalCalculator, IStereoEyeCamera, IDepthAovSource, FracturingFog.Rendering.ILowResPreviewCalculator, FracturingFog.Rendering.IAdaptiveAaCalculator, FracturingFog.Render.IGpuRouteSource, FracturingFog.Rendering.IRaymarch3DCameraSource, FracturingFog.Render.IDistanceProbeSource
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

    // P7a — lazily-constructed GPU calculator (see MandelbulbCalculator for contract).
    private MandelboxGpuCalculator? _gpu;

    public MandelboxCalculator(int width, int height) => Resize(width, height);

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

        double scale = FractalParameters.MandelboxScale;
        double fixedR = Math.Max(1e-3, FractalParameters.MandelboxFixedRadius);
        double minR = Math.Max(1e-3, FractalParameters.MandelboxMinRadius);
        double fixedR2 = fixedR * fixedR;
        double minR2 = minR * minR;
        int deIter = Math.Max(2, FractalParameters.MandelboxIterations);
        int maxSteps = Math.Max(16, FractalParameters.MandelboxMaxSteps);
        double omega = SphereRelax.Clamp(FractalParameters.MarchRelaxation);   // #1335 over-relaxed sphere tracing
        double eps = Math.Max(1e-5, FractalParameters.MandelboxEpsilon);
        double bailout2 = Math.Max(16.0, FractalParameters.MandelboxBailout);
        bailout2 = bailout2 * bailout2;

        // Mandelbox set sits inside roughly radius (2·|scale|+2). Keep camera
        // outside that bound regardless of Zoom — at high zoom the user wants
        // the lens to zoom in (smaller FOV), not the camera to plunge into
        // the set. Past plunge produced "solid color" at high zoom because
        // every ray hit DE<eps on step 0.
        double setRadius = 2.0 * Math.Abs(scale) + 2.0;
        double camDistFloor = setRadius + 1.0;
        double rawCamDist = FractalParameters.MandelboxCameraDistance / Math.Max(0.05, Zoom);
        camDistFloor = CameraPoseRig.Floor(FractalParameters, camDistFloor);   // #2077 — a free camera may come close
        double camDist = Math.Max(camDistFloor, rawCamDist);
        double camTheta = FractalParameters.MandelboxCameraTheta;
        double camPhi = FractalParameters.MandelboxCameraPhi;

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
            Math.Sin(FractalParameters.MandelboxLightPhi) * Math.Cos(FractalParameters.MandelboxLightTheta),
            Math.Cos(FractalParameters.MandelboxLightPhi),
            Math.Sin(FractalParameters.MandelboxLightPhi) * Math.Sin(FractalParameters.MandelboxLightTheta));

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
        // P3 — concrete DE struct for inlined Evaluate in Shade<TDe>.
        var deStruct = new De(scale, fixedR2, minR2, bailout2, deIter);
        eps = CameraPoseRig.DetailEps(FractalParameters, eps, in deStruct, camX, camY, camZ);   // #2077 — distance-aware detail
        LastDistanceEstimator = ((IDistanceEstimator)deStruct).Evaluate;   // #2077 — boxed copy for the path probe

        // Scene escape budget — see the CPU comment further below. Hoisted
        // here so both GPU (P7a) and CPU paths share one definition.
        double sceneRadius = CameraPoseRig.Far(FractalParameters, camDist + setRadius * 2.0 + 4.0, camDist, setRadius * 2.0 + 4.0);   // #2077

        // P7a — opt-in GPU raymarch path (colour-map LUT albedo, #1172). See
        // MandelbulbCalculator for what the GPU path shades and the #1172 post stack.
        // #320 — force CPU while an AOV view is active (GPU has no view path).
        // S8 (#404/#486) — the Mandelbox kernel now resolves point/spot lights on
        // the GPU (GpuKernelUtils.ResolveLight), so the !HasPositionalLight gate is
        // lifted. #492 added a per-light area-capped shadow hardness, so area lights render on the GPU now too.
        // #1173-M — the same gate as before, plus the reason when it fails.
        var gpuGate = Gpu3DRoute.Gate(in fx, lowRes);
        LastGpuRoute = gpuGate ?? default;
        if (gpuGate is null)
        {
            // #1070 — Froxel3D on the GPU trace: the kernel also writes per-pixel
            // ray distance, and the CPU froxel pass composites over the GPU frame.
            // #1172 — the post stack's G-buffers, from the kernel, allocated under the CPU
            // path's conditions. Beauty only: a view mode leaves them empty on the CPU too.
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
            var bp = new MandelboxGpuParams
            {
                Scale = scale, FixedR2 = fixedR2, MinR2 = minR2,
                Bailout2 = bailout2, DEIter = deIter,
                SceneRadius = sceneRadius,
            };
            var sp = GpuShadingParams.Build(in fx);
            // #1172 / G2.2 — the CPU trace's colour-map albedo (same smooth coefficients).
            uint[] albedoLut = GpuAlbedoLut.Bake(ColorMap, 192.0, 0.5, sceneRadius, ref sp);
            uint[]? hdriEnv = GpuHdriEnv.Resolve(in fx, ref sp);   // #1173-B / G2.3 — HDRI sky, ambient + reflections
            _gpu ??= new MandelboxGpuCalculator();
            bool gpuOk = _gpu.Render(renderBuffer, rp, sp, bp, fx.VolumePalette, gpuDepth, ct, gpuNormal, gpuHdr, albedoLut, hdriEnv);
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

        // Scene escape budget is path-length from camera. Must cover the gap
        // from camera through the set and out the far side, otherwise low
        // Zoom (camera far away) marches give up before reaching the surface
        // — previous fixed 16 produced "all black" at Zoom<0.5 because the
        // ray exited the budget while still ~100 units from origin.
        // (Definition hoisted above the GPU dispatch; left here as marker.)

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
                    double dist = MandelboxDE(sx, sy, sz, scale, fixedR2, minR2, bailout2, deIter);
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
                double sn0 = MandelboxDE(sx + hn, sy, sz, scale, fixedR2, minR2, bailout2, deIter)
                           - MandelboxDE(sx - hn, sy, sz, scale, fixedR2, minR2, bailout2, deIter);
                double sn1 = MandelboxDE(sx, sy + hn, sz, scale, fixedR2, minR2, bailout2, deIter)
                           - MandelboxDE(sx, sy - hn, sz, scale, fixedR2, minR2, bailout2, deIter);
                double sn2 = MandelboxDE(sx, sy, sz + hn, scale, fixedR2, minR2, bailout2, deIter)
                           - MandelboxDE(sx, sy, sz - hn, scale, fixedR2, minR2, bailout2, deIter);
                var snrm = Normalize3(sn0, sn1, sn2);
                float ssmooth = (float)sStep * (192f / Math.Max(1, maxSteps)) + (float)(tT * 0.5);
                uint sbase = (uint)ColorMap.Map(ssmooth, 0f, 256, (float)snrm[0], (float)snrm[1]);
                var sinputs = new ShadingInputs(sx, sy, sz, snrm[0], snrm[1], snrm[2], dx, dy, dz, tT, 0.0, sStep, eps);
                ScreenSpacePost.ClearHdrBuffer(hdrScratch);
                uint col = ShadingPipeline.Shade<De>(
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
                double n0 = fde.Evaluate(px + h, py, pz)
                          - fde.Evaluate(px - h, py, pz);
                double n1 = fde.Evaluate(px, py + h, pz)
                          - fde.Evaluate(px, py - h, pz);
                double n2 = fde.Evaluate(px, py, pz + h)
                          - fde.Evaluate(px, py, pz - h);
                var nrm = Normalize3(n0, n1, n2);

                // Color driver: scaled step count + small depth contribution.
                // Earlier `tTotal*4` wrapped ColorMap.MaxIterations=256 many
                // times across the surface and produced rainbow noise.
                float smooth = (float)hitStep * (192f / Math.Max(1, maxSteps))
                             + (float)(tTotal * 0.5);
                uint baseColor = (uint)ColorMap.Map(smooth, 0f, 256, (float)nrm[0], (float)nrm[1]);

                // Phase 2 — shading via shared pipeline.
                var inputs = new ShadingInputs(
                    px, py, pz, nrm[0], nrm[1], nrm[2],
                    rdx, rdy, rdz, tTotal, 0.0, hitStep, eps);
                renderBuffer[idx] = ShadingPipeline.Shade<FieldOrDe<De>>(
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

    /// <summary>
    /// Mandelbox distance estimator. z₀ = c = sample point. Per iter:
    ///   box-fold: clamp each component to [-1, 1] via reflection across ±1
    ///   sphere-fold: scale by fixedR²/r² in band r ∈ [minR, fixedR];
    ///                scale by fixedR²/minR² inside r &lt; minR
    ///   z = scale·z + c, dz tracked as scalar magnitude
    /// DE = |z| / |dz|. dz at +1 per iter accounts for the +c term.
    /// </summary>
    /// <summary>P3 — concrete DE struct. Inlines through Shade&lt;De&gt;.</summary>
    public readonly struct De
        : FracturingFog.Rendering.Lighting.IDistanceEstimator,
          FracturingFog.Rendering.Lighting.IOrbitTrapEstimator
    {
        private readonly double _scale, _fixedR2, _minR2, _bailout2;
        private readonly int _iter;
        public De(double scale, double fixedR2, double minR2, double bailout2, int iter)
        { _scale = scale; _fixedR2 = fixedR2; _minR2 = minR2; _bailout2 = bailout2; _iter = iter; }
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public double Evaluate(double x, double y, double z)
            => MandelboxDE(x, y, z, _scale, _fixedR2, _minR2, _bailout2, _iter);

        // Origin orbit trap (roadmap S9, #391): closest the folded orbit passes to
        // the origin, normalized over the bailout radius. View-independent mesh
        // colour driver.
        public double OrbitTrap(double x, double y, double z)
            => MandelboxTrap(x, y, z, _scale, _fixedR2, _minR2, _bailout2, _iter);
    }

    private static double MandelboxTrap(double cx, double cy, double cz,
        double scale, double fixedR2, double minR2, double bailout2, int iter)
    {
        double zx = cx, zy = cy, zz = cz;
        double minR2t = double.MaxValue;
        for (int i = 0; i < iter; i++)
        {
            if (zx > 1.0) zx = 2.0 - zx; else if (zx < -1.0) zx = -2.0 - zx;
            if (zy > 1.0) zy = 2.0 - zy; else if (zy < -1.0) zy = -2.0 - zy;
            if (zz > 1.0) zz = 2.0 - zz; else if (zz < -1.0) zz = -2.0 - zz;
            double r2 = zx * zx + zy * zy + zz * zz;
            if (r2 < minR2) { double f = fixedR2 / minR2; zx *= f; zy *= f; zz *= f; }
            else if (r2 < fixedR2) { double f = fixedR2 / r2; zx *= f; zy *= f; zz *= f; }
            zx = scale * zx + cx; zy = scale * zy + cy; zz = scale * zz + cz;
            double rr = zx * zx + zy * zy + zz * zz;
            if (rr < minR2t) minR2t = rr;
            if (rr > bailout2) break;
        }
        double bail = Math.Sqrt(Math.Max(bailout2, 1e-9));
        return Math.Clamp(Math.Sqrt(minR2t) / bail, 0.0, 1.0);
    }

    private static double MandelboxDE(double cx, double cy, double cz,
        double scale, double fixedR2, double minR2, double bailout2, int iter)
    {
        double zx = cx, zy = cy, zz = cz;
        double dr = 1.0;
        for (int i = 0; i < iter; i++)
        {
            // Box fold — reflection across ±1 planes.
            if (zx > 1.0) zx = 2.0 - zx; else if (zx < -1.0) zx = -2.0 - zx;
            if (zy > 1.0) zy = 2.0 - zy; else if (zy < -1.0) zy = -2.0 - zy;
            if (zz > 1.0) zz = 2.0 - zz; else if (zz < -1.0) zz = -2.0 - zz;

            // Sphere fold. Both branches multiply z and dr by same factor —
            // |z|/|dz| stays a valid linear lower bound.
            double r2 = zx * zx + zy * zy + zz * zz;
            if (r2 < minR2)
            {
                double f = fixedR2 / minR2;
                zx *= f; zy *= f; zz *= f;
                dr *= f;
            }
            else if (r2 < fixedR2)
            {
                double f = fixedR2 / r2;
                zx *= f; zy *= f; zz *= f;
                dr *= f;
            }

            zx = scale * zx + cx;
            zy = scale * zy + cy;
            zz = scale * zz + cz;
            dr = dr * Math.Abs(scale) + 1.0;

            if (zx * zx + zy * zy + zz * zz > bailout2) break;
        }
        double rFinal = Math.Sqrt(zx * zx + zy * zy + zz * zz);
        return rFinal / Math.Max(Math.Abs(dr), 1e-10);
    }

    private static double[] Normalize3(double x, double y, double z)
    {
        double len = Math.Sqrt(x * x + y * y + z * z);
        if (len < 1e-10) return new[] { 0.0, 0.0, 0.0 };
        return new[] { x / len, y / len, z / len };
    }
}
