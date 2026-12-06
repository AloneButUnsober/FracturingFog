// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// MandelbulbCalculator.cs
//
// CPU distance-estimation raymarcher for the Mandelbulb (3D Mandelbrot
// analogue, triplex power-N formula). Parallel-scanline render. Output color
// blended from surface normal + iteration escape count via the active
// IColorMap. Slow vs GPU compute, but interactive at 800×600.

using System;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.Calculators.Gpu;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.Rendering.Lighting;

namespace FracturingFog;

public sealed class MandelbulbCalculator : IFractalCalculator, IStereoEyeCamera, IDepthAovSource, FracturingFog.Rendering.ILowResPreviewCalculator, FracturingFog.Rendering.IAdaptiveAaCalculator, FracturingFog.Render.IGpuRouteSource, FracturingFog.Rendering.IRaymarch3DCameraSource, FracturingFog.Render.IDistanceProbeSource
{
    /// <summary>#1733 — the camera of the last frame (B3: overlays draw with it).</summary>
    public FracturingFog.Rendering.Raymarch3DCamera? LastCamera { get; private set; }
    /// <summary>#2077 — the distance estimator of the last frame (CameraPathProbe).</summary>
    public Func<double, double, double, double>? LastDistanceEstimator { get; private set; }

    public int Width { get; private set; }
    public int Height { get; private set; }
    public uint[] ColorBuffer { get; private set; } = Array.Empty<uint>();

    /// <summary>P2 — when true, render at <c>FractalParameters.LowResPreviewScale</c>
    /// of full resolution then nearest-upscale into ColorBuffer. Host toggles
    /// this during interactive rotate/pan/zoom and clears it for the deferred
    /// full-res render.</summary>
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

    // P7a — lazily constructed GPU calculator. Borrows GpuAcceleratorHost's
    // shared accelerator; Dispose is a no-op for the host so leaving this
    // null-or-set is safe across resize / parameter changes.
    private MandelbulbGpuCalculator? _gpu;

    public MandelbulbCalculator(int width, int height) => Resize(width, height);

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
        // P2 — low-res preview. Render at scaled-down dims, nearest-upscale at end.
        bool lowRes = LowResPreview;
        double lrScale = FracturingFog.Rendering.LowResPreview.EffectiveScale(lowRes, LowResPreviewScaleOverride, FractalParameters.LowResPreviewScale);   // #1373
        var dims = FracturingFog.Rendering.LowResPreview.ComputeDims(fullW, fullH, lrScale);
        int width = dims.Width;
        int height = dims.Height;
        uint[] renderBuffer = lowRes ? new uint[width * height] : ColorBuffer;
        double power = FractalParameters.BulbPower;
        int deIter = Math.Max(2, FractalParameters.BulbIterations);
        int maxSteps = Math.Max(16, FractalParameters.BulbMaxSteps);
        double omega = SphereRelax.Clamp(FractalParameters.MarchRelaxation);   // #1335 over-relaxed sphere tracing
        double eps = Math.Max(1e-5, FractalParameters.BulbEpsilon);

        // Camera: orbit around origin. CenterX/Y act as a 2D screen-space pan
        // on top so MainForm's pan logic still drags the image.
        double camDist = FractalParameters.BulbCameraDistance / Math.Max(0.05, Zoom);
        double camTheta = FractalParameters.BulbCameraTheta;
        double camPhi = FractalParameters.BulbCameraPhi;

        double camX = camDist * Math.Sin(camPhi) * Math.Cos(camTheta);
        double camY = camDist * Math.Cos(camPhi);
        double camZ = camDist * Math.Sin(camPhi) * Math.Sin(camTheta);

        // Camera basis: look at origin.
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

        // Phase 20b — true per-eye stereo. RenderTrueStereo sets the transient
        // EyeOffset to ±IPD/2 before each Calculate; shift camera origin along
        // the right basis. Default 0 = mono (legacy bit-identical).
        double eyeOffset = StereoEyeOffset;
        if (eyeOffset != 0)
        {
            camX += right[0] * eyeOffset;
            camY += right[1] * eyeOffset;
            camZ += right[2] * eyeOffset;
        }

        double aspect = (double)width / height;
        double fovScale = CameraPoseRig.FovScale(FractalParameters, Math.Tan(0.5 * Math.PI / 3.0)); // 60° FOV unless the pose sets one (#2077)
        // #2077 — scene escape radius: 12 at the origin orbit (the bulb fits well inside),
        // further out for a free camera (dive / fly-through / target orbit).
        double farBound = CameraPoseRig.Far(FractalParameters, 12.0, camDist, 7.0);

        // Screen-space pan (CenterX/Y in NDC-ish units). Y is negated so that
        // dragging UP (which makes CenterY positive in Mandelbrot pan logic)
        // shifts content UP rather than down — matches every other calculator.
        double panU = CenterX;
        double panV = -CenterY;
        // #1079 — the froxel volume frames this exact camera (zoom / floor clamp,
        // eye offset, zoom lens, pan).
        var froxelView = ScreenSpacePost.Froxel3DViewOf(camX, camY, camZ, fwd[0], fwd[1], fwd[2],
            right[0], right[1], right[2], up[0], up[1], up[2], fovScale, panU, panV, camDist);
        LastCamera = FracturingFog.Rendering.Raymarch3DCamera.From(froxelView, width, height);   // #1733

        // Phase 1c — Lighting struct is authoritative for Light1/2/3.
        // Legacy BulbLightTheta/Phi defaults match LightingFxData.CreateDefault()
        // so freshly-opened scenes look identical; saved regions that customised
        // the legacy fields will reflect the Lighting struct values they were
        // saved under (Phase 9 region preset captures Lighting too).
        var fx = FractalParameters.Lighting;
        if (DepthRequested) fx.OverlayDepth = true;   // #1734 — the 3D math overlay wants the depth
        // #1068 — froxel volumetrics: shade fog-free + arm the depth G-buffer;
        // the volume is composited after SSAO from the unstripped froxelFx.
        var froxelFx = fx;
        fx = ScreenSpacePost.FogFreeForFroxel3D(in fx);
        // Vol-color slice D (#180) — bake the active theme gradient for the
        // volumetric palette remap (no-op unless VolumePaletteStrength > 0).
        VolumePaletteBaker.Bake(ref fx, ColorMap);

        // P3 — concrete DE struct so Shade<MandelbulbDe> devirtualizes every
        // Evaluate call site (AO inner loop, soft shadow march, reflection
        // march, volumetric in-scatter). ~8–15 % raymarch speedup vs the
        // legacy DistanceEstimator delegate path.
        var deStruct = new MandelbulbDe(power, deIter);
        eps = CameraPoseRig.DetailEps(FractalParameters, eps, in deStruct, camX, camY, camZ);   // #2077 — distance-aware detail
        LastDistanceEstimator = ((IDistanceEstimator)deStruct).Evaluate;   // #2077 — boxed copy for the path probe

        // P7a — opt-in GPU raymarch path. The kernel shades shadow / AO /
        // reflection / volumetrics itself (P7c.1-.4) and takes its albedo from the
        // colour map through a baked LUT (GpuAlbedoLut, #1172 / G2.2). #1172 — the screen-space post stack
        // (SSAO / tonemap / bloom / screen DoF / edge ink) runs on the kernel's
        // depth / normal / HDR G-buffers via ScreenSpacePost.ApplyPost3D, as on
        // the CPU path. Caller toggles via fx.UseGpuRender. Skipped for lowRes
        // since the CPU low-res preview is already fast and runs the full FX stack.
        // #323 — AOV views are encoded in-kernel (EncodeSurfaceAov), no CPU force.
        // S8 (#404) — a non-directional light used to force CPU here. #485 taught
        // the Mandelbulb kernel to resolve point/spot lights on the GPU
        // (GpuKernelUtils.ResolveLight, twin of LightSampler), so the
        // !HasPositionalLight gate is lifted (#485). #492 taught the kernel a
        // per-light area-capped shadow hardness (sp.ShadowK1/2/3), so the area gate
        // is lifted too — punctual lights stay byte-identical.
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
            double lightX = Math.Sin(fx.Light1.Phi) * Math.Cos(fx.Light1.Theta);
            double lightY = Math.Cos(fx.Light1.Phi);
            double lightZ = Math.Sin(fx.Light1.Phi) * Math.Sin(fx.Light1.Theta);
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
                LightX = lightX, LightY = lightY, LightZ = lightZ,
                MaxSteps = maxSteps, Eps = eps, Relaxation = omega,   // #1335
                CullRadiusSq = 0.0,  // No sphere clip — CPU path bails on tTotal>12 instead
                InSetColor = ColorMap.InSetColor,
                // S3 (#567) — thin-lens DOF on the GPU kernel. Inactive (aperture 0 /
                // one sample) → the single centre ray → byte-identical. Focus auto-
                // resolves to the camera distance (fractal centre) when unset.
                DofAperture = ThinLensDof.IsActive(in fx) ? fx.DofAperture : 0.0,
                DofFocus = ThinLensDof.FocusDistance(in fx, camDist),
                DofSamples = ThinLensDof.SampleCount(in fx),
            };
            var bp = new MandelbulbGpuParams
            {
                Power = power, DEIter = deIter, Bailout = 2.0,
                SceneRadius = farBound,
            };
            var sp = GpuShadingParams.Build(in fx);
            // #1172 / G2.2 — the CPU trace's colour-map albedo (same smooth coefficients).
            uint[] albedoLut = GpuAlbedoLut.Bake(ColorMap, 256.0, 4.0, 12.0, ref sp);
            uint[]? hdriEnv = GpuHdriEnv.Resolve(in fx, ref sp);   // #1173-B / G2.3 — HDRI sky, ambient + reflections
            _gpu ??= new MandelbulbGpuCalculator();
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
            // Fall through to CPU on init or kernel failure.
        }

        // Phase 4 — G-buffer for SSAO post-pass. Allocated only when SSAO active
        // so the off case pays no memory cost.
        float[]? depthBuf = null;
        float[]? normalBuf = null;
        if (ScreenSpacePost.WantsGBuffer(in fx))   // #1009 — was SSAO-only
        {
            depthBuf = new float[width * height];
            normalBuf = new float[3 * width * height];
            ScreenSpacePost.ClearGBuffer(depthBuf, normalBuf);
        }

        // Phase 7 — HDR float buffer for tonemap/bloom. NaN sentinel marks sky.
        float[]? hdrBuf = null;
        bool wantPost = fx.ToneMap != ToneMapOperator.None || fx.BloomStrength > 0;
        if (wantPost)
        {
            hdrBuf = new float[3 * width * height];
            ScreenSpacePost.ClearHdrBuffer(hdrBuf);
        }

        // S3 (#389/#400/#567) — physically-based thin-lens DoF for the raymarch
        // camera. When on (and the aperture is open), each pixel averages
        // fx.DofSamples primary rays whose origin is jittered across the aperture
        // disc and re-aimed through the focal point (CameraDof.ThinLensRay), so
        // occluded geometry / silhouettes bleed correctly and the bokeh integrates
        // the real scene — replacing the screen-space depth gather (ApplyHdrDof).
        // Off / aperture 0 → the single-ray path below, untouched (byte-identical).
        bool thinLensDof = fx.DofThinLens && fx.DofAperture > 0.0 && fx.DofSamples > 1;
        int dofN = thinLensDof ? Math.Max(2, fx.DofSamples) : 1;
        double dofAperture = fx.DofAperture;
        double dofFocus = fx.DofFocusDistance > 0.0 ? fx.DofFocusDistance : camDist;

        // Trace + shade one primary ray (dir already normalized). Returns the LDR
        // colour and, via out params, a linear HDR sample for the tap (hit → the
        // shade's HDR from a scratch cell; sky → the backdrop colour as pseudo-
        // linear) so thin-lens taps average correctly with or without tonemap/bloom.
        // Thin-lens skips the depth/normal G-buffer (SSAO / edge-ink / screen-space
        // DoF are superseded by the lens integration), so it passes pixelIndex 0 +
        // null guides and only fills the 3-cell hdr scratch.
        uint ShadeRayDof(double ox, double oy, double oz, double dx, double dy, double dz,
                         float[] hdrScratch, out float hr, out float hg, out float hb)
        {
            double px = ox, py = oy, pz = oz, tTotal = 0; bool hit = false; int hitStep = 0;
            var relax = new SphereRelax(omega);   // #1335 over-relaxed sphere tracing
            for (int step = 0; step < maxSteps; step++)
            {
                double dist = MandelbulbDE(px, py, pz, power, deIter, out _);
                // #1335: the step here overshot (spheres apart): back up, march plainly.
                double back = relax.BackOff(dist);
                if (back > 0) { px -= dx * back; py -= dy * back; pz -= dz * back; tTotal -= back; continue; }
                if (dist < eps) { hit = true; hitStep = step; break; }
                if (tTotal > farBound) break;
                double rs = relax.Step(dist);   // #1335
                px += dx * rs; py += dy * rs; pz += dz * rs; tTotal += rs;
            }
            if (!hit)
            {
                uint sky = ShadingPipeline.MissColor(dx, dy, dz, in fx, ColorMap.InSetColor);
                hr = ((sky >> 16) & 0xFF) / 255f; hg = ((sky >> 8) & 0xFF) / 255f; hb = (sky & 0xFF) / 255f;
                return sky;
            }
            double hstep = eps * 2;
            double n0 = MandelbulbDE(px + hstep, py, pz, power, deIter, out _) - MandelbulbDE(px - hstep, py, pz, power, deIter, out _);
            double n1 = MandelbulbDE(px, py + hstep, pz, power, deIter, out _) - MandelbulbDE(px, py - hstep, pz, power, deIter, out _);
            double n2 = MandelbulbDE(px, py, pz + hstep, power, deIter, out _) - MandelbulbDE(px, py, pz - hstep, power, deIter, out _);
            var nrm = Normalize3(n0, n1, n2);
            float smooth = (float)hitStep * (256f / Math.Max(1, maxSteps)) + (float)(tTotal * 4.0);
            uint baseColor = (uint)ColorMap.Map(smooth, 0f, 256, (float)nrm[0], (float)nrm[1]);
            var inputs = new ShadingInputs(px, py, pz, nrm[0], nrm[1], nrm[2], dx, dy, dz, tTotal, 0.0, hitStep, eps);
            ScreenSpacePost.ClearHdrBuffer(hdrScratch);
            uint col = ShadingPipeline.Shade<MandelbulbDe>(
                in inputs, baseColor, in fx, in deStruct, true, 0, null, null, hdrScratch);
            if (!float.IsNaN(hdrScratch[0])) { hr = hdrScratch[0]; hg = hdrScratch[1]; hb = hdrScratch[2]; }
            else { hr = ((col >> 16) & 0xFF) / 255f; hg = ((col >> 8) & 0xFF) / 255f; hb = (col & 0xFF) / 255f; }
            return col;
        }

        // #1337 — the live view's temporal AO / shadow reuse (no-op without a cache).
        TemporalLighting.BeginFrame(width, height,
            new PinholeCamera(camX, camY, camZ, right[0], right[1], right[2], up[0], up[1], up[2],
                fwd[0], fwd[1], fwd[2], fovScale, aspect, panU, panV),
            TemporalLighting.SceneKey(in fx, eps, in deStruct),
            usable: !thinLensDof && eyeOffset == 0 && fx.DebugAov == AovView.Beauty);

        // #1390 — the live view's distance-field cache (#1336): march the baked field
        // while only the camera moves (no field: the DE itself, the same frame).
        var fde = DistanceFieldCache.For(in deStruct, 2.0, eps, camX, camY, camZ, camDist,
            2.0 * fovScale / height, usable: !thinLensDof);

        // #1382 — adaptive AA: only the marked pixels (a full-size, full-detail frame).
        byte[]? mask = !lowRes && width == fullW && height == fullH
            && PixelMask is { } pmask && pmask.Length == width * height ? pmask : null;
        Parallel.For(0, height, new ParallelOptions { CancellationToken = ct }, y =>
        {
            if (ct.IsCancellationRequested) return;
            double v = (1.0 - 2.0 * (y + 0.5) / height) * fovScale + panV;
            int rowBase = y * width;
            float[]? hdrScratch = thinLensDof ? new float[3] : null;
            for (int x = 0; x < width; x++)
            {
                if (mask != null && mask[rowBase + x] == 0) continue;   // #1382
                double u = (2.0 * (x + 0.5) / width - 1.0) * fovScale * aspect + panU;
                // Ray direction in world coords.
                double rdx = right[0] * u + up[0] * v + fwd[0];
                double rdy = right[1] * u + up[1] * v + fwd[1];
                double rdz = right[2] * u + up[2] * v + fwd[2];
                var dn = Normalize3(rdx, rdy, rdz);
                rdx = dn[0]; rdy = dn[1]; rdz = dn[2];
                int idx = rowBase + x;

                // ── Thin-lens DoF: average DofSamples aperture taps ──
                if (thinLensDof)
                {
                    double aR = 0, aG = 0, aB = 0;   // LDR accum (no-tonemap path)
                    double hR = 0, hG = 0, hB = 0;   // linear HDR accum (tonemap path)
                    for (int s = 0; s < dofN; s++)
                    {
                        double lensX = 0.0, lensY = 0.0;
                        if (s > 0)
                        {
                            var (l1, l2) = ShadingPipeline.HashPair(x, y, s, 13);
                            (lensX, lensY) = CameraDof.ConcentricSampleDisk(l1, l2);
                        }
                        var (ox, oy, oz, ddx, ddy, ddz) = CameraDof.ThinLensRay(
                            camX, camY, camZ, rdx, rdy, rdz,
                            right[0], right[1], right[2], up[0], up[1], up[2],
                            dofFocus, dofAperture, lensX, lensY);
                        uint c = ShadeRayDof(ox, oy, oz, ddx, ddy, ddz, hdrScratch!,
                                             out float hr, out float hg, out float hb);
                        aR += (c >> 16) & 0xFF; aG += (c >> 8) & 0xFF; aB += c & 0xFF;
                        hR += hr; hG += hg; hB += hb;
                    }
                    double inv = 1.0 / dofN;
                    int R = (int)(aR * inv + 0.5), G = (int)(aG * inv + 0.5), B = (int)(aB * inv + 0.5);
                    renderBuffer[idx] = 0xFF000000u | ((uint)Math.Clamp(R, 0, 255) << 16)
                                      | ((uint)Math.Clamp(G, 0, 255) << 8) | (uint)Math.Clamp(B, 0, 255);
                    if (hdrBuf is not null)
                    {
                        hdrBuf[idx * 3] = (float)(hR * inv);
                        hdrBuf[idx * 3 + 1] = (float)(hG * inv);
                        hdrBuf[idx * 3 + 2] = (float)(hB * inv);
                    }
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
                    if (dist < eps)
                    {
                        hit = true;
                        hitStep = step;
                        break;
                    }
                    if (tTotal > farBound) break; // escaped scene
                    double rs = relax.Step(dist);   // #1335
                    px += rdx * rs; py += rdy * rs; pz += rdz * rs;
                    tTotal += rs;
                }

                if (!hit)
                {
                    // Ray-miss → sky backdrop when toggle on; flat
                    // InSetColor when off (lets the user keep IBL surface
                    // lighting without the photographic backdrop competing
                    // with the fractal for focus). SkyColorHdri routes
                    // through HDRI sample when SkyMode=Hdri + HDRI loaded,
                    // gradient otherwise.
                    renderBuffer[idx] = ShadingPipeline.MissColor(rdx, rdy, rdz, in fx, ColorMap.InSetColor);
                    continue;
                }

                // Estimate surface normal via central differences.
                fde.ObserveHit(x, y, tTotal);   // #1390: the next frame's voxel level
                double h = fde.NormalStep(eps * 2);   // #1390: half a voxel on the field
                double n0 = fde.Evaluate(px + h, py, pz) - fde.Evaluate(px - h, py, pz);
                double n1 = fde.Evaluate(px, py + h, pz) - fde.Evaluate(px, py - h, pz);
                double n2 = fde.Evaluate(px, py, pz + h) - fde.Evaluate(px, py, pz - h);
                var nrm = Normalize3(n0, n1, n2);

                // Color driver: raymarch step count + depth. Spans well across
                // surface even when DE iter-escape is constant, so non-3D
                // gradient themes show variation. 3D themes still get nrm.
                float smooth = (float)hitStep * (256f / Math.Max(1, maxSteps))
                             + (float)(tTotal * 4.0);
                uint baseColor = (uint)ColorMap.Map(smooth, 0f, 256, (float)nrm[0], (float)nrm[1]);

                // Phase 2 — shading via shared pipeline.
                var inputs = new ShadingInputs(
                    px, py, pz, nrm[0], nrm[1], nrm[2],
                    rdx, rdy, rdz, tTotal, 0.0, hitStep, eps);
                renderBuffer[idx] = ShadingPipeline.Shade<FieldOrDe<MandelbulbDe>>(
                    in inputs, baseColor, in fx, in fde, true,
                    idx, depthBuf, normalBuf, hdrBuf);
            }
        });

        ScreenSpacePost.BeginGpuFrame(renderBuffer, width, height, in fx);
        // Thin-lens DoF skips the depth/normal G-buffer, so the screen-space passes
        // keyed on it (SSAO, edge-ink) and the screen-space DoF it replaces are all
        // bypassed when thin-lens is active; tonemap/bloom still runs on the averaged
        // HDR the lens taps wrote.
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
    /// Triplex Mandelbulb distance estimator. Returns lower-bound distance to
    /// the surface from (x, y, z). Also reports the escape iteration count
    /// for color modulation.
    /// </summary>
    private static double MandelbulbDE(double x, double y, double z, double power, int iter, out double escape)
    {
        double zx = x, zy = y, zz = z;
        double dr = 1.0;
        double r = 0.0;
        escape = iter;
        for (int i = 0; i < iter; i++)
        {
            r = Math.Sqrt(zx * zx + zy * zy + zz * zz);
            if (r > 2.0) { escape = i; break; }

            double theta = Math.Acos(zz / r);
            double phi = Math.Atan2(zy, zx);
            double rPow = Math.Pow(r, power);
            dr = Math.Pow(r, power - 1.0) * power * dr + 1.0;

            double newTheta = theta * power;
            double newPhi = phi * power;
            double sinT = Math.Sin(newTheta);
            zx = rPow * sinT * Math.Cos(newPhi) + x;
            zy = rPow * sinT * Math.Sin(newPhi) + y;
            zz = rPow * Math.Cos(newTheta) + z;
        }
        return 0.5 * Math.Log(Math.Max(r, 1e-10)) * r / dr;
    }

    private static double[] Normalize3(double x, double y, double z)
    {
        double len = Math.Sqrt(x * x + y * y + z * z);
        if (len < 1e-10) return new[] { 0.0, 0.0, 0.0 };
        return new[] { x / len, y / len, z / len };
    }
}

/// <summary>P3 — concrete DE struct for the Mandelbulb. Passed to
/// <see cref="FracturingFog.Rendering.Lighting.ShadingPipeline.Shade{TDe}"/>
/// so every shadow / AO / reflection / volumetric DE call inlines.</summary>
public readonly struct MandelbulbDe
    : FracturingFog.Rendering.Lighting.IDistanceEstimator,
      FracturingFog.Rendering.Lighting.IOrbitTrapEstimator
{
    public readonly double Power;
    public readonly int Iter;
    public MandelbulbDe(double power, int iter) { Power = power; Iter = iter; }

    /// <summary>Origin orbit trap (roadmap S9, #391): the closest the iteration orbit
    /// passes to the origin, normalized to [0, 1] over the r &lt; 2 escape radius. A
    /// view-independent, fractal-meaningful colour driver for the mesh export.</summary>
    public double OrbitTrap(double x, double y, double z)
    {
        double zx = x, zy = y, zz = z;
        double minR = double.PositiveInfinity;
        int iter = Iter;
        double power = Power;
        for (int i = 0; i < iter; i++)
        {
            double r = System.Math.Sqrt(zx * zx + zy * zy + zz * zz);
            if (r < minR) minR = r;
            if (r > 2.0) break;
            double theta = System.Math.Acos(zz / r);
            double phi = System.Math.Atan2(zy, zx);
            double rPow = System.Math.Pow(r, power);
            double newTheta = theta * power;
            double newPhi = phi * power;
            double sinT = System.Math.Sin(newTheta);
            zx = rPow * sinT * System.Math.Cos(newPhi) + x;
            zy = rPow * sinT * System.Math.Sin(newPhi) + y;
            zz = rPow * System.Math.Cos(newTheta) + z;
        }
        if (double.IsPositiveInfinity(minR)) return 0.0;
        return System.Math.Clamp(minR * 0.5, 0.0, 1.0);   // r in [0,2] → [0,1]
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public double Evaluate(double x, double y, double z)
    {
        double zx = x, zy = y, zz = z;
        double dr = 1.0;
        double r = 0.0;
        int iter = Iter;
        double power = Power;
        for (int i = 0; i < iter; i++)
        {
            r = System.Math.Sqrt(zx * zx + zy * zy + zz * zz);
            if (r > 2.0) break;
            double theta = System.Math.Acos(zz / r);
            double phi = System.Math.Atan2(zy, zx);
            double rPow = System.Math.Pow(r, power);
            dr = System.Math.Pow(r, power - 1.0) * power * dr + 1.0;
            double newTheta = theta * power;
            double newPhi = phi * power;
            double sinT = System.Math.Sin(newTheta);
            zx = rPow * sinT * System.Math.Cos(newPhi) + x;
            zy = rPow * sinT * System.Math.Sin(newPhi) + y;
            zz = rPow * System.Math.Cos(newTheta) + z;
        }
        return 0.5 * System.Math.Log(System.Math.Max(r, 1e-10)) * r / dr;
    }
}
