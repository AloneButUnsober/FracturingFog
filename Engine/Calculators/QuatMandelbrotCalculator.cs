// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// QuatMandelbrotCalculator.cs
//
// Quaternion Mandelbrot distance-estimation raymarcher. Iteration q := q² + c
// with q, c ∈ ℍ; for the Mandelbrot variant c varies per pixel — pixel
// (x, y, z) ↦ c = (x, y, z, sliceW). The orbit q starts at the origin and the
// derivative dq is taken wrt c. Chain rule (since q_{n+1} = q_n² + c):
//
//   dq_{n+1} = 2 · q_n · dq_n + 1     (1 = identity quaternion)
//   dq_0     = 0                       (q_0 = 0, so dq_0 / dc = 0)
//
// DE estimator is the same Hubbard–Douady form as QuatJulia:
//
//   DE = 0.5 · |q| · ln|q| / |dq|
//
// Camera / lighting plumbing mirrors QuatJuliaCalculator so the orbit-camera,
// theta/phi rotation, minimap suppression and field-of-view zoom-narrowing
// path all match.

using System;
using System.Threading;
using FracturingFog.Rendering.Lighting;
using System.Threading.Tasks;

using FracturingFog.Calculators.Gpu;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Rendering;

namespace FracturingFog;

public sealed class QuatMandelbrotCalculator : IFractalCalculator, IStereoEyeCamera, IDepthAovSource, FracturingFog.Rendering.ILowResPreviewCalculator, FracturingFog.Rendering.IAdaptiveAaCalculator, FracturingFog.Render.IGpuRouteSource, FracturingFog.Rendering.IRaymarch3DCameraSource, FracturingFog.Render.IDistanceProbeSource
{
    /// <summary>#1733 — the camera of the last frame (B3: overlays draw with it).</summary>
    public FracturingFog.Rendering.Raymarch3DCamera? LastCamera { get; private set; }
    /// <summary>#2077 — the distance estimator of the last frame (CameraPathProbe).</summary>
    public Func<double, double, double, double>? LastDistanceEstimator { get; private set; }

    public int Width { get; private set; }
    public int Height { get; private set; }
    public uint[] ColorBuffer { get; private set; } = Array.Empty<uint>();

    // P7b — lazily-constructed GPU calculator. See MandelbulbCalculator for contract.
    private QMandelGpuCalculator? _gpu;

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

    public QuatMandelbrotCalculator(int width, int height) => Resize(width, height);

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
        bool lowRes = LowResPreview;
        double lrScale = FracturingFog.Rendering.LowResPreview.EffectiveScale(lowRes, LowResPreviewScaleOverride, FractalParameters.LowResPreviewScale);   // #1373
        var dims = FracturingFog.Rendering.LowResPreview.ComputeDims(fullW, fullH, lrScale);
        int width = dims.Width;
        int height = dims.Height;
        uint[] renderBuffer = lowRes ? new uint[width * height] : ColorBuffer;

        double sliceZ = FractalParameters.QMandelSliceZ;
        double sliceW = FractalParameters.QMandelSliceW;
        int deIter = Math.Max(2, FractalParameters.QMandelIterations);
        double bailout2 = Math.Max(4.0, FractalParameters.QMandelBailout);
        int maxSteps = Math.Max(16, FractalParameters.QMandelMaxSteps);
        double omega = SphereRelax.Clamp(FractalParameters.MarchRelaxation);   // #1335 over-relaxed sphere tracing
        double eps = Math.Max(1e-5, FractalParameters.QMandelEpsilon);

        // #909 — dual-orbit surface colouring (CPU-only; no GPU kernel path).
        bool dualColor = FractalParameters.QMandelDualOrbitColor;
        double dSeedX = FractalParameters.QMandelDualSeedX;
        double dSeedY = FractalParameters.QMandelDualSeedY;
        double dSeedZ = FractalParameters.QMandelDualSeedZ;

        // The quaternion Mandelbrot lives inside roughly the same |c| ≤ 2 ball
        // as the complex Mandelbrot — set radius 2 + ½ buffer matches QuatJulia.
        double setRadius = 2.0;
        double camDistFloor = setRadius + 0.5;
        double rawCamDist = FractalParameters.QMandelCameraDistance / Math.Max(0.05, Zoom);
        camDistFloor = CameraPoseRig.Floor(FractalParameters, camDistFloor);   // #2077 — a free camera may come close
        double camDist = Math.Max(camDistFloor, rawCamDist);
        double camTheta = FractalParameters.QMandelCameraTheta;
        double camPhi = FractalParameters.QMandelCameraPhi;

        double camPX = camDist * Math.Sin(camPhi) * Math.Cos(camTheta);
        double camPY = camDist * Math.Cos(camPhi);
        double camPZ = camDist * Math.Sin(camPhi) * Math.Sin(camTheta);

        double[] fwd = Normalize3(-camPX, -camPY, -camPZ);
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
        CameraPoseRig.Place(FractalParameters, ref camPX, ref camPY, ref camPZ, right, up);   // #2077 — pose target + roll

        // Phase 20b — true per-eye camera offset along the right basis.
        double eyeOffset = StereoEyeOffset;
        if (eyeOffset != 0)
        {
            camPX += right[0] * eyeOffset;
            camPY += right[1] * eyeOffset;
            camPZ += right[2] * eyeOffset;
        }

        double aspect = (double)width / height;
        double fovBase = CameraPoseRig.FovScale(FractalParameters, Math.Tan(0.5 * Math.PI / 3.0)); // 60° FOV
        double zoomLensFactor = rawCamDist >= camDistFloor
            ? 1.0
            : Math.Max(0.05, rawCamDist / camDistFloor);
        double fovScale = fovBase * zoomLensFactor;

        double panU = CenterX;
        double panV = -CenterY;
        // #1079 — the froxel volume frames this exact camera (zoom / floor clamp,
        // eye offset, zoom lens, pan).
        var froxelView = ScreenSpacePost.Froxel3DViewOf(camPX, camPY, camPZ, fwd[0], fwd[1], fwd[2],
            right[0], right[1], right[2], up[0], up[1], up[2], fovScale, panU, panV, camDist);
        LastCamera = FracturingFog.Rendering.Raymarch3DCamera.From(froxelView, width, height);   // #1733

        double[] light = Normalize3(
            Math.Sin(FractalParameters.QMandelLightPhi) * Math.Cos(FractalParameters.QMandelLightTheta),
            Math.Cos(FractalParameters.QMandelLightPhi),
            Math.Sin(FractalParameters.QMandelLightPhi) * Math.Sin(FractalParameters.QMandelLightTheta));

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
        var deStruct = new De(sliceZ, sliceW, bailout2, deIter);
        eps = CameraPoseRig.DetailEps(FractalParameters, eps, in deStruct, camPX, camPY, camPZ);   // #2077 — distance-aware detail
        LastDistanceEstimator = ((IDistanceEstimator)deStruct).Evaluate;   // #2077 — boxed copy for the path probe

        // Hoisted for shared use by GPU dispatch + CPU path.
        double sceneRadius = CameraPoseRig.Far(FractalParameters, camDist + setRadius * 2.0 + 4.0, camDist, setRadius * 2.0 + 4.0);   // #2077

        // P7b — opt-in GPU raymarch path (colour-map LUT albedo, #1172). See
        // MandelbulbCalculator for what the GPU path shades and the #1172 post stack.
        // #320 — force CPU while an AOV view is active (GPU has no view path).
        // S8 (#404/#487) — this kernel now resolves point/spot lights on the GPU
        // (GpuKernelUtils.ResolveLight); the !HasPositionalLight gate is lifted.
        // #492 added a per-light area-capped shadow hardness (sp.ShadowK1/2/3),
        // so area lights also render on the GPU now (punctual = byte-identical).
        // #1173-F — dual-orbit colouring runs in the kernel too (QMandelGpuParams.DualColor).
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
                CamX = camPX, CamY = camPY, CamZ = camPZ,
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
            var qp = new QMandelGpuParams
            {
                SliceZ = sliceZ, SliceW = sliceW,
                Bailout2 = bailout2, DEIter = deIter,
                SceneRadius = sceneRadius,
                // #1173-F — dual-orbit colour, with DualOrbitSurfaceScalar's log constants.
                DualColor = dualColor ? 1 : 0,
                DualSeedX = dSeedX, DualSeedY = dSeedY, DualSeedZ = dSeedZ,
                DualLogR = Math.Log(Math.Sqrt(Math.Max(bailout2, 1.0001))),
                DualLn2 = Math.Log(2.0),
            };
            var sp = GpuShadingParams.Build(in fx);
            // #1172 / G2.2 — the CPU trace's colour-map albedo (same smooth coefficients);
            // #1173-F — dual-orbit colour reaches smooth 255, so the LUT spans that too.
            uint[] albedoLut = GpuAlbedoLut.Bake(ColorMap, 192.0, 0.5, sceneRadius, ref sp, dualColor ? 256.0 : 0.0);
            uint[]? hdriEnv = GpuHdriEnv.Resolve(in fx, ref sp);   // #1173-B / G2.3 — HDRI sky, ambient + reflections
            _gpu ??= new QMandelGpuCalculator();
            bool gpuOk = _gpu.Render(renderBuffer, rp, sp, qp, fx.VolumePalette, gpuDepth, ct, gpuNormal, gpuHdr, albedoLut, hdriEnv);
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

        // S3 (#389/#567) — physically-based thin-lens DoF (shared accumulator).
        // Off / aperture 0 → the single-ray path below, untouched (byte-identical).
        bool thinLensDof = ThinLensDof.IsActive(in fx);
        int dofN = ThinLensDof.SampleCount(in fx);
        double dofFocus = ThinLensDof.FocusDistance(in fx, camDist);
        double dofAperture = fx.DofAperture;

        // #1337 — the live view's temporal AO / shadow reuse (no-op without a cache).
        TemporalLighting.BeginFrame(width, height,
            new PinholeCamera(camPX, camPY, camPZ, right[0], right[1], right[2], up[0], up[1], up[2],
                fwd[0], fwd[1], fwd[2], fovScale, aspect, panU, panV),
            TemporalLighting.SceneKey(in fx, eps, in deStruct),
            usable: !thinLensDof && eyeOffset == 0 && fx.DebugAov == AovView.Beauty);

        // #1382 — adaptive AA: only the marked pixels (a full-size, full-detail frame).
        byte[]? mask = !lowRes && width == fullW && height == fullH
            && PixelMask is { } pmask && pmask.Length == width * height ? pmask : null;
        Parallel.For(0, height, new ParallelOptions { CancellationToken = ct }, y =>
        {
            if (ct.IsCancellationRequested) return;
            double v = (1.0 - 2.0 * (y + 0.5) / height) * fovScale + panV;
            int rowBase = y * width;
            float[] hdrScratch = thinLensDof ? new float[3] : null!;

            uint ShadeRay(double ox, double oy, double oz, double dx, double dy, double dz,
                          out float hr, out float hg, out float hb)
            {
                double sx = ox, sy = oy, sz = oz, tT = 0; bool sHit = false; int sStep = 0;
                var relax = new SphereRelax(omega);   // #1335 over-relaxed sphere tracing
                for (int step = 0; step < maxSteps; step++)
                {
                    double dist = QuatMandelDE(sx, sy, sz, sliceZ, sliceW, bailout2, deIter);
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
                double sn0 = QuatMandelDE(sx + hn, sy, sz, sliceZ, sliceW, bailout2, deIter)
                           - QuatMandelDE(sx - hn, sy, sz, sliceZ, sliceW, bailout2, deIter);
                double sn1 = QuatMandelDE(sx, sy + hn, sz, sliceZ, sliceW, bailout2, deIter)
                           - QuatMandelDE(sx, sy - hn, sz, sliceZ, sliceW, bailout2, deIter);
                double sn2 = QuatMandelDE(sx, sy, sz + hn, sliceZ, sliceW, bailout2, deIter)
                           - QuatMandelDE(sx, sy, sz - hn, sliceZ, sliceW, bailout2, deIter);
                var snrm = Normalize3(sn0, sn1, sn2);
                float ssmooth = dualColor
                    ? (float)DualOrbitSurfaceScalar(sx, sy, sz, sliceW, dSeedX, dSeedY, dSeedZ, deIter, bailout2)
                    : (float)sStep * (192f / Math.Max(1, maxSteps)) + (float)(tT * 0.5);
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
                        camPX, camPY, camPZ, rdx, rdy, rdz,
                        right[0], right[1], right[2], up[0], up[1], up[2],
                        dofFocus, dofAperture, renderBuffer, hdrBuf, ShadeRay);
                    continue;
                }

                double px = camPX, py = camPY, pz = camPZ;
                double tTotal = 0;
                bool hit = false;
                int hitStep = 0;

                var relax = new SphereRelax(omega);   // #1335 over-relaxed sphere tracing
                for (int step = 0; step < maxSteps; step++)
                {
                    double dist = QuatMandelDE(px, py, pz, sliceZ, sliceW,
                        bailout2, deIter);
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

                double h = eps * 2;
                double n0 = QuatMandelDE(px + h, py, pz, sliceZ, sliceW, bailout2, deIter)
                          - QuatMandelDE(px - h, py, pz, sliceZ, sliceW, bailout2, deIter);
                double n1 = QuatMandelDE(px, py + h, pz, sliceZ, sliceW, bailout2, deIter)
                          - QuatMandelDE(px, py - h, pz, sliceZ, sliceW, bailout2, deIter);
                double n2 = QuatMandelDE(px, py, pz + h, sliceZ, sliceW, bailout2, deIter)
                          - QuatMandelDE(px, py, pz - h, sliceZ, sliceW, bailout2, deIter);
                var nrm = Normalize3(n0, n1, n2);

                float smooth = dualColor
                    ? (float)DualOrbitSurfaceScalar(px, py, pz, sliceW, dSeedX, dSeedY, dSeedZ, deIter, bailout2)
                    : (float)hitStep * (192f / Math.Max(1, maxSteps)) + (float)(tTotal * 0.5);
                uint baseColor = (uint)ColorMap.Map(smooth, 0f, 256, (float)nrm[0], (float)nrm[1]);

                // Phase 2 — shading via shared pipeline.
                var inputs = new ShadingInputs(
                    px, py, pz, nrm[0], nrm[1], nrm[2],
                    rdx, rdy, rdz, tTotal, 0.0, hitStep, eps);
                renderBuffer[idx] = ShadingPipeline.Shade<De>(
                    in inputs, baseColor, in fx, in deStruct, true,
                    idx, depthBuf, normalBuf, hdrBuf);
            }
        });

        // Thin-lens DoF integrates the lens + skips the G-buffer → bypass the
        // screen-space passes keyed on it; tonemap/bloom still consume the HDR.
        ScreenSpacePost.BeginGpuFrame(renderBuffer, width, height, in fx);
        if (depthBuf is not null && normalBuf is not null && !thinLensDof)
            ScreenSpacePost.ApplySsao(renderBuffer, depthBuf, normalBuf, width, height, in fx);
        ScreenSpacePost.ApplyFroxel3D(renderBuffer, hdrBuf, depthBuf, width, height,
            in froxelView, in froxelFx, in deStruct);   // #1068 / #1069 shadowed by the DE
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
    /// Hubbard–Douady DE for the quaternion Mandelbrot squaring map. Per iter:
    ///   dq := 2 · q · dq + 1   (Hamilton product; 1 = identity quaternion)
    ///   q  := q² + c
    /// Quaternion components are packed (X, Y, Z, W) — same convention as
    /// QuatJuliaCalculator. The "real" slot for q² is X.
    /// </summary>
    /// <summary>P3 — concrete DE struct.</summary>
    public readonly struct De
        : FracturingFog.Rendering.Lighting.IDistanceEstimator,
          FracturingFog.Rendering.Lighting.IOrbitTrapEstimator
    {
        private readonly double _sliceZ, _sliceW, _bailout2;
        private readonly int _iter;
        public De(double sliceZ, double sliceW, double bailout2, int iter)
        { _sliceZ = sliceZ; _sliceW = sliceW; _bailout2 = bailout2; _iter = iter; }
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public double Evaluate(double x, double y, double z)
            => QuatMandelDE(x, y, z, _sliceZ, _sliceW, _bailout2, _iter);

        // Origin orbit trap (roadmap S9, #391): closest the orbit passes to the
        // origin, normalized over the bailout radius.
        public double OrbitTrap(double x, double y, double z)
            => QuatMandelTrap(x, y, z, _sliceW, _bailout2, _iter);
    }

    // #909 — dual-orbit surface colour. At a surface point c = (cx,cy,cz,cw)
    // (where the seed-0 membership orbit is bounded), iterate a SECOND orbit from
    // the decoupled seed (sX,sY,sZ,0) under q²+c and return its smooth escape
    // count scaled to [0, 256]. The second orbit is a Julia-style probe at that
    // parameter, so it textures the quaternion Mandelbrot solid with the
    // dual-orbit escape geometry. Bounded second orbits return 0 (flat).
    public static double DualOrbitSurfaceScalar(
        double cx, double cy, double cz, double cw,
        double sX, double sY, double sZ, int iter, double bailout2)
    {
        double qx = sX, qy = sY, qz = sZ, qw = 0.0;
        double logR = Math.Log(Math.Sqrt(Math.Max(bailout2, 1.0001)));
        for (int i = 0; i < iter; i++)
        {
            double nqx = qx * qx - qy * qy - qz * qz - qw * qw;
            double nqy = 2.0 * qx * qy;
            double nqz = 2.0 * qx * qz;
            double nqw = 2.0 * qx * qw;
            qx = nqx + cx; qy = nqy + cy; qz = nqz + cz; qw = nqw + cw;
            double r2 = qx * qx + qy * qy + qz * qz + qw * qw;
            if (r2 > bailout2)
            {
                double logZn = Math.Log(r2) * 0.5;
                double nu = Math.Log(logZn / logR) / Math.Log(2.0);
                double mu = (i + 1) - nu;                      // continuous count
                return Math.Clamp(mu / iter, 0.0, 1.0) * 255.0;
            }
        }
        return 0.0;   // second orbit bounded → flat (in the c-orbit's Julia set)
    }

    private static double QuatMandelTrap(
        double sx, double sy, double sz, double sliceW, double bailout2, int iter)
    {
        double cx = sx, cy = sy, cz = sz, cw = sliceW;
        double qx = 0.0, qy = 0.0, qz = 0.0, qw = 0.0;
        double minR2 = double.MaxValue;
        for (int i = 0; i < iter; i++)
        {
            double nqx = qx * qx - qy * qy - qz * qz - qw * qw;
            double nqy = 2.0 * qx * qy;
            double nqz = 2.0 * qx * qz;
            double nqw = 2.0 * qx * qw;
            qx = nqx + cx; qy = nqy + cy; qz = nqz + cz; qw = nqw + cw;
            double r2 = qx * qx + qy * qy + qz * qz + qw * qw;
            if (r2 < minR2) minR2 = r2;
            if (r2 > bailout2) break;
        }
        double bail = Math.Sqrt(Math.Max(bailout2, 1e-9));
        return Math.Clamp(Math.Sqrt(minR2) / bail, 0.0, 1.0);
    }

    private static double QuatMandelDE(
        double sx, double sy, double sz, double sliceZ, double sliceW,
        double bailout2, int iter)
    {
        // Pack pixel as c: (X, Y, Z, W) = (sx, sy, sliceZ, sliceW).
        // Wait — the raymarcher gives us (sx, sy, sz) as the 3D slice axes;
        // the 4th (W) is the fixed slice constant. The QMandelSliceZ field is
        // unused for the standard 3D-slice convention but kept reserved for
        // alternate slice planes. For now route the raymarched z into c.Z and
        // keep sliceZ as a future-use placeholder (suppress unused-warn).
        _ = sliceZ;
        double cx = sx, cy = sy, cz = sz, cw = sliceW;

        // q starts at the origin (Mandelbrot membership test).
        double qx = 0.0, qy = 0.0, qz = 0.0, qw = 0.0;
        // dq/dc starts at zero because q_0 = 0 has no c-dependence yet.
        double dx = 0.0, dy = 0.0, dz = 0.0, dw = 0.0;

        for (int i = 0; i < iter; i++)
        {
            // dq := 2 · q · dq + 1. Hamilton product q·dq under the
            // (X, Y, Z, W) packing — X plays the "real" slot.
            double ndx = qx * dx - qy * dy - qz * dz - qw * dw;
            double ndy = qx * dy + qy * dx + qz * dw - qw * dz;
            double ndz = qx * dz - qy * dw + qz * dx + qw * dy;
            double ndw = qx * dw + qy * dz - qz * dy + qw * dx;
            dx = 2.0 * ndx + 1.0;  // identity quaternion = (1, 0, 0, 0)
            dy = 2.0 * ndy;
            dz = 2.0 * ndz;
            dw = 2.0 * ndw;

            // q := q² + c.
            double nqx = qx * qx - qy * qy - qz * qz - qw * qw;
            double nqy = 2.0 * qx * qy;
            double nqz = 2.0 * qx * qz;
            double nqw = 2.0 * qx * qw;
            qx = nqx + cx;
            qy = nqy + cy;
            qz = nqz + cz;
            qw = nqw + cw;

            double r2 = qx * qx + qy * qy + qz * qz + qw * qw;
            if (r2 > bailout2) break;
        }

        double q2 = qx * qx + qy * qy + qz * qz + qw * qw;
        double d2 = dx * dx + dy * dy + dz * dz + dw * dw;
        if (d2 < 1e-30) return 0.0;
        if (q2 < 1.0) return 0.0; // inside the set — surface hit.
        double qMag = Math.Sqrt(q2);
        double dMag = Math.Sqrt(d2);
        return 0.5 * qMag * Math.Log(qMag) / dMag;
    }

    private static double[] Normalize3(double x, double y, double z)
    {
        double len = Math.Sqrt(x * x + y * y + z * z);
        if (len < 1e-10) return new[] { 0.0, 0.0, 0.0 };
        return new[] { x / len, y / len, z / len };
    }
}
