// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Rendering/Lighting/ReliefRaymarchGpu.cs
//
// #159 (Relief 3D Slice 3a) — GPU relief-raymarch parity twin + uniform block.
//
// Slice 3 ports the HeightfieldRaymarch2D sphere-trace to a compute shader on
// two backends (D3D #160, Vulkan #161). Neither backend can be run end-to-end
// on a headless box here, so this file captures the algorithm the shader runs
// as an EXACT scalar CPU twin — the parity oracle. The device gate (3b/3c)
// feeds identical inputs to the GPU and to this twin and diffs the two images;
// this file is the single source of truth for what "correct" means.
//
// The twin deliberately mirrors the SHADER'S scope, not the full CPU render:
//   • flat directional Lambert (three lights) + scalar ambient — NO soft
//     shadow / AO / PBR spec / IBL / reflections / triplanar / fog. Those are
//     Slice 4 (shader-side ShadingPipeline).
//   • a simple two-colour vertical gradient sky (BgBottom→BgTop by ray.y) —
//     NOT the full HDRI SkyColorHdri (also Slice 4).
//   • the #141 footprint-edge dissolve is now PORTED (#455) — SamplePixel fades
//     the terrain footprint edge toward the behind-surface (floor / sky / drop),
//     byte-locked to the HLSL TracePixel #455 block.
// Everything geometric IS faithful: perspective + ortho ray-gen, the AABB
// slab, the sphere trace over the bilinear/bicubic height field + cull mask,
// cone-epsilon growth, the 5-step bisection refine, the analytic bilinear-patch
// normal, bilinear albedo, the bounded ground plane and the isolate cutout.
//
// Inputs are the POST-pre-pass field the shader receives as an R32F texture
// (the Slice-1 cached compressed `hbuf`) plus the ReliefUniforms cbuffer twin —
// so no fractal pre-pass is re-run here. Build the uniforms with
// ReliefUniforms.Build, which routes the camera through the same
// HeightfieldRaymarch2D.BuildObliqueCamera the CPU render uses.

using System;

using FracturingFog.Models;

namespace FracturingFog.Rendering.Lighting;

/// <summary>CPU mirror of the GPU relief cbuffer (<c>ReliefParams</c> in
/// <c>ReliefRaymarchKernelSource</c>). Doubles here for the oracle; the GPU
/// backends pack a float blob from the same values. Lights are pre-resolved to
/// world-space direction vectors (LightDir(theta,phi)) with the light-orbit at
/// t=0 — the twin is static (orbit animation is a host/Slice-4 concern).</summary>
public readonly struct ReliefUniforms
{
    public readonly int W, H;          // output grid
    public readonly int Hw, Hh;        // height-field grid
    public readonly double Sy;         // world height per height unit
    public readonly double Aspect;     // W / H
    public readonly double InvLip;     // Lipschitz normalisation
    public readonly bool Bicubic;

    public readonly HeightfieldRaymarch2D.ReliefCamera Cam;

    // Three directional lights (world dir, already normalised), 0–255 colours.
    public readonly double L0x, L0y, L0z, I0; public readonly double C0r, C0g, C0b;
    public readonly double L1x, L1y, L1z, I1; public readonly double C1r, C1g, C1b;
    public readonly double L2x, L2y, L2z, I2; public readonly double C2r, C2g, C2b;
    public readonly double Ambient;

    // 4a — Cook-Torrance GGX material. SpecStrength == 0 → flat Lambert.
    public readonly double SpecStrength, Roughness, Metallic;

    // 4b — per-light soft shadow (IQ penumbra DE-march). ShadowSteps == 0 → off.
    public readonly int ShadowSteps, ShadowLightMask;
    public readonly double ShadowSoftK;

    // 4c — DE-cone ambient occlusion. AoSamples == 0 → off.
    public readonly int AoSamples;
    public readonly double AoStrength;

    // 4d — IBL-modulated ambient (gradient/solid env) + triplanar procedural
    // texture. IblStrength == 0 → scalar ambient; TriplanarStrength == 0 → off.
    public readonly double IblStrength;
    public readonly int SkyMode;
    public readonly int TriplanarKind;
    public readonly double TriplanarStrength, TriplanarScale;
    public readonly uint TriplanarTint;

    // 4e — Beer-Lambert fog + single-scatter volumetric in-scatter. FogDensity
    // == 0 → no fog. VolumeSteps == 0 (with FogDensity > 0) → legacy exp fog;
    // VolumeSteps > 0 → in-scatter walk (key light only). FBM cloud-noise +
    // cloud self-shadow + reflections are deferred to 4e-ii.
    public readonly double FogDensity, FogHeightFalloff;
    public readonly int VolumeSteps;
    public readonly double VolumeStepsFalloff;

    // S6 (#408) — bit n = light n lights the fog in-scatter. Default 0x7 = all three
    // (byte-identical). Independent of surface lighting + shadow mask.
    public readonly int VolumeLightMask;

    // #184 Slice 3 — volumetric-color parity with the CPU ShadingPipeline:
    // (B) Henyey-Greenstein phase anisotropy — 0 → isotropic (no phase);
    // (C) medium fog color (scattering albedo) — white (0xFFFFFFFF) → ×1.
    // Both default to pass-through so the pre-Slice-3 GPU render is unchanged.
    public readonly double VolAnisotropy;
    public readonly uint FogColor;

    // #185 (slice D) — volumetric palette-map. VolPaletteStrength == 0 or a null
    // VolPalette LUT → the in-scatter is untouched (bit-identical to slice C).
    // VolPalette is the active 3D theme's ramp, baked host-side by
    // VolumePaletteBaker.Bake (packed ARGB, one entry per ramp step); the kernels
    // upload it as the t5 SRV. Keyed by optical depth (1 − T) at composite time.
    public readonly double VolPaletteStrength;
    public readonly uint[]? VolPalette;

    // S3 (#389) — thin-lens depth of field. DofAperture == 0 → pinhole (the
    // byte-identical single-ray default). DofFocus is the RESOLVED focus distance
    // (auto = |camera| when the caller left it ≤ 0). DofSamples lens taps are
    // averaged when the aperture is open. Ortho carries aperture 0 (no lens).
    public readonly double DofAperture, DofFocus;
    public readonly int DofSamples;

    // S5 (#389/#406) — refractive (glass) material. Transmission == 0 → opaque (the
    // byte-identical default). Environment-refraction approximation: refract the view
    // ray, sample the env along it, Beer-Lambert-tint, Fresnel-mix with the reflected
    // env, blend into the surface by Transmission. Mirrors the CPU ShadingPipeline.
    public readonly double Transmission, Ior, AbsorptionDistance;
    public readonly uint AbsorptionColor;
    // S5 (#406) — full internal glass march + back-face TIR bounce budget, encoded as
    // ONE int: 0 = env-refraction approximation (single interface, nominal 1-unit slab,
    // the byte-identical default); N ≥ 1 = march the DE through the solid to the back
    // surface (real thickness for Beer-Lambert + a second refraction on exit), allowing
    // up to N internal-reflection segments on back-face TIR (clamped [1,6] at build).
    public readonly int RefractInternalBounces;

    // S8 (#389/#408) — positional lights. LType n: 0 Directional (byte-identical to
    // the pre-S8 direction-only path), 1 Point (inverse-square + soft range window),
    // 2 Spot (+ smooth cone). Resolved per surface point in ShadeFlat via
    // LightSampler.Sample (the same math the CPU ShadingPipeline uses), so the twin
    // matches both the HLSL ResolveLight and production CPU shading. Directional
    // keeps the pre-resolved L{n}x/y/z direction + attenuation 1.
    public readonly int LType0, LType1, LType2;
    public readonly double LPos0x, LPos0y, LPos0z, LRange0, LInner0, LOuter0;
    public readonly double LPos1x, LPos1y, LPos1z, LRange1, LInner1, LOuter1;
    public readonly double LPos2x, LPos2y, LPos2z, LRange2, LInner2, LOuter2;

    // S8 (#389/#404/#492) — per-light effective soft-shadow hardness, already
    // capped by each light's AreaAngularRadius via ShadingPipeline.EffectiveShadowK
    // (softer of ShadowSoftK and cot(radius)). Punctual lights (radius 0) → k ==
    // ShadowSoftK → byte-identical. Precomputed CPU-side (constant per light per
    // frame) and threaded into every SoftShadow call, so the kernel/twin need no
    // cot/tan and the area penumbra no longer forces the CPU trace.
    public readonly double ShadowK0, ShadowK1, ShadowK2;

    // 4f — empty-space-skip max-height grid. EmptySkip == 0 → no skip (the
    // byte-identical slow march). MipW/MipH/MipBlk describe the coarse grid the
    // twin and both kernels build from hbuf via ReliefHeightMip.
    public readonly int EmptySkip, MipW, MipH, MipBlk;

    // #1027 — true-height hit test (vertical gap) vs the default plate test.
    public readonly bool TrueHeight;

    // #1178 — the DebugAov view (AovView as int; 0 = Beauty). The kernel / twin encode
    // it in ShadeFlat (ShadingPipeline.EncodeAov), so a view no longer forces the CPU.
    public readonly int AovMode;

    // 4d-ii — flattened HDRI equirect environment (ReliefHdriBuffer.Flatten of the
    // resolved HdriImage) uploaded as the t4 SRV. Null when SkyMode != Hdri or the
    // environment name doesn't resolve → the twin/kernels fall back to the #168
    // gradient/solid env (byte-identical). HasHdri (in the blob) gates the read.
    public readonly uint[]? HdriBuf;

    // 4e-ii — N-bounce reflection probe. ReflectionStrength == 0 → off (no-op).
    // ReflectionSteps <= 0 → 24. MaxBounces clamped [1,6]. UseGgxSampling routes
    // the bounce dir through GGX VNDF (HashPair + SampleGgxReflect) — a
    // hash+trig float-vs-double landmine, so it is left OFF in the parity gate.
    public readonly double ReflectionStrength;   // Roughness/Metallic reuse the 4a fields.
    public readonly int ReflectionSteps, MaxBounces;
    public readonly bool UseGgxSampling;

    // 4e-ii — FBM cloud-noise volumetrics. VolumeNoiseAmount == 0 → density mul 1
    // (byte-identical to #169). VolumeSelfShadow/Steps gate the cloud self-shadow.
    // SceneTime × VolumeNoiseSpeed drives the drift (kept at speed 0 in the gate).
    public readonly double VolumeNoiseAmount, VolumeNoiseScale, VolumeNoiseSpeed;
    public readonly int VolumeNoiseOctaves;
    public readonly double VolumeSelfShadow;
    public readonly int VolumeSelfShadowSteps;
    public readonly double SceneTime;

    public readonly bool ShowSky, Isolate;
    public readonly uint BgTop, BgBottom, FloorAlbedo, DropColor;

    public ReliefUniforms(int w, int h, int hw, int hh, double sy, double aspect,
        double invLip, bool bicubic, HeightfieldRaymarch2D.ReliefCamera cam,
        double l0x, double l0y, double l0z, double i0, double c0r, double c0g, double c0b,
        double l1x, double l1y, double l1z, double i1, double c1r, double c1g, double c1b,
        double l2x, double l2y, double l2z, double i2, double c2r, double c2g, double c2b,
        double ambient, bool showSky, bool isolate,
        uint bgTop, uint bgBottom, uint floorAlbedo, uint dropColor,
        double specStrength, double roughness, double metallic,
        int shadowSteps, double shadowSoftK, int shadowLightMask,
        int aoSamples, double aoStrength,
        double iblStrength, int skyMode,
        int triplanarKind, double triplanarStrength, double triplanarScale, uint triplanarTint,
        double fogDensity, double fogHeightFalloff, int volumeSteps, double volumeStepsFalloff,
        int emptySkip, int mipW, int mipH, int mipBlk,
        uint[]? hdriBuf,
        double reflectionStrength, int reflectionSteps, int maxBounces, bool useGgxSampling,
        double volumeNoiseAmount, double volumeNoiseScale, double volumeNoiseSpeed, int volumeNoiseOctaves,
        double volumeSelfShadow, int volumeSelfShadowSteps, double sceneTime,
        double volAnisotropy, uint fogColor,
        double volPaletteStrength, uint[]? volPalette,
        double dofAperture = 0.0, double dofFocus = 0.0, int dofSamples = 0,
        double transmission = 0.0, double ior = 1.5, uint absorptionColor = 0xFFFFFFFFu,
        double absorptionDistance = 1.0, int refractInternalBounces = 0,
        int lType0 = 0, double lPos0x = 0, double lPos0y = 0, double lPos0z = 0, double lRange0 = 0, double lInner0 = 1, double lOuter0 = 1,
        int lType1 = 0, double lPos1x = 0, double lPos1y = 0, double lPos1z = 0, double lRange1 = 0, double lInner1 = 1, double lOuter1 = 1,
        int lType2 = 0, double lPos2x = 0, double lPos2y = 0, double lPos2z = 0, double lRange2 = 0, double lInner2 = 1, double lOuter2 = 1,
        int volumeLightMask = 0x7,
        double shadowK0 = double.NaN, double shadowK1 = double.NaN, double shadowK2 = double.NaN,
        bool trueHeight = false, int aovMode = 0)
    {
        TrueHeight = trueHeight;
        AovMode = aovMode;
        W = w; H = h; Hw = hw; Hh = hh; Sy = sy; Aspect = aspect;
        InvLip = invLip; Bicubic = bicubic; Cam = cam;
        L0x = l0x; L0y = l0y; L0z = l0z; I0 = i0; C0r = c0r; C0g = c0g; C0b = c0b;
        L1x = l1x; L1y = l1y; L1z = l1z; I1 = i1; C1r = c1r; C1g = c1g; C1b = c1b;
        L2x = l2x; L2y = l2y; L2z = l2z; I2 = i2; C2r = c2r; C2g = c2g; C2b = c2b;
        Ambient = ambient; ShowSky = showSky; Isolate = isolate;
        BgTop = bgTop; BgBottom = bgBottom; FloorAlbedo = floorAlbedo; DropColor = dropColor;
        SpecStrength = specStrength; Roughness = roughness; Metallic = metallic;
        ShadowSteps = shadowSteps; ShadowSoftK = shadowSoftK; ShadowLightMask = shadowLightMask;
        AoSamples = aoSamples; AoStrength = aoStrength;
        IblStrength = iblStrength; SkyMode = skyMode;
        TriplanarKind = triplanarKind; TriplanarStrength = triplanarStrength;
        TriplanarScale = triplanarScale; TriplanarTint = triplanarTint;
        FogDensity = fogDensity; FogHeightFalloff = fogHeightFalloff;
        VolumeSteps = volumeSteps; VolumeStepsFalloff = volumeStepsFalloff;
        EmptySkip = emptySkip; MipW = mipW; MipH = mipH; MipBlk = mipBlk;
        HdriBuf = hdriBuf;
        ReflectionStrength = reflectionStrength; ReflectionSteps = reflectionSteps;
        MaxBounces = maxBounces; UseGgxSampling = useGgxSampling;
        VolumeNoiseAmount = volumeNoiseAmount; VolumeNoiseScale = volumeNoiseScale;
        VolumeNoiseSpeed = volumeNoiseSpeed; VolumeNoiseOctaves = volumeNoiseOctaves;
        VolumeSelfShadow = volumeSelfShadow; VolumeSelfShadowSteps = volumeSelfShadowSteps;
        SceneTime = sceneTime;
        VolAnisotropy = volAnisotropy; FogColor = fogColor;
        VolPaletteStrength = volPaletteStrength; VolPalette = volPalette;
        DofAperture = dofAperture; DofFocus = dofFocus; DofSamples = dofSamples;
        Transmission = transmission; Ior = ior; AbsorptionColor = absorptionColor;
        AbsorptionDistance = absorptionDistance; RefractInternalBounces = refractInternalBounces;
        LType0 = lType0; LPos0x = lPos0x; LPos0y = lPos0y; LPos0z = lPos0z; LRange0 = lRange0; LInner0 = lInner0; LOuter0 = lOuter0;
        LType1 = lType1; LPos1x = lPos1x; LPos1y = lPos1y; LPos1z = lPos1z; LRange1 = lRange1; LInner1 = lInner1; LOuter1 = lOuter1;
        LType2 = lType2; LPos2x = lPos2x; LPos2y = lPos2y; LPos2z = lPos2z; LRange2 = lRange2; LInner2 = lInner2; LOuter2 = lOuter2;
        VolumeLightMask = volumeLightMask;
        // #492 — NaN sentinel = "no area cap" → fall back to the global k, keeping
        // any non-Build caller byte-identical.
        ShadowK0 = double.IsNaN(shadowK0) ? shadowSoftK : shadowK0;
        ShadowK1 = double.IsNaN(shadowK1) ? shadowSoftK : shadowK1;
        ShadowK2 = double.IsNaN(shadowK2) ? shadowSoftK : shadowK2;
    }

    /// <summary>World-space direction of a directional light, matching
    /// <c>ShadingPipeline.LightDir</c> (θ around +Y, φ from +Y).</summary>
    private static (double x, double y, double z) LightDir(double theta, double phi)
    {
        double sinPhi = Math.Sin(phi);
        double x = sinPhi * Math.Cos(theta), y = Math.Cos(phi), z = sinPhi * Math.Sin(theta);
        double l = Math.Sqrt(x * x + y * y + z * z);
        if (l < 1e-12) l = 1.0;
        return (x / l, y / l, z / l);
    }

    /// <summary>Assemble the uniform block for a relief render. Routes the
    /// camera through <see cref="HeightfieldRaymarch2D.BuildObliqueCamera"/> so
    /// the twin, the GPU kernel and the CPU render all frame identically. Lights
    /// come from <paramref name="fx"/> (three directional lights + ambient), sky
    /// colours from BgTop/BgBottom. Field descriptors (<paramref name="sy"/>,
    /// <paramref name="invLip"/>, <paramref name="maxH"/>) come from the caller's
    /// pre-pass so this never re-runs the fractal filter chain. #1026 —
    /// <paramref name="aimH"/> is the camera's aim reference (NaN = maxH).</summary>
    public static ReliefUniforms Build(int w, int h, int hw, int hh,
        double sy, double aspect, double invLip, double maxH,
        FractalParameters p, in LightingFxData fx, double aimH = double.NaN)
    {
        var cam = HeightfieldRaymarch2D.BuildObliqueCamera(w, h, aspect, sy, maxH, p, aimH);

        // 4d-ii — resolve + flatten the HDRI env once when SkyMode == Hdri. Both
        // kernels upload this exact buffer (no per-device rebuild), so the twin
        // stays the oracle. Unresolved name → null → gradient/solid fallback.
        uint[]? hdriBuf = null;
        if (fx.SkyMode == global::FracturingFog.Rendering.Lighting.SkyMode.Hdri
            && ShadingPipeline.TryResolveHdri(fx.EnvironmentName, out var hdri) && hdri is not null)
            hdriBuf = ReliefHdriBuffer.Flatten(hdri);

        var d0 = LightDir(fx.Light1.Theta, fx.Light1.Phi);
        var d1 = LightDir(fx.Light2.Theta, fx.Light2.Phi);
        var d2 = LightDir(fx.Light3.Theta, fx.Light3.Phi);

        // S3 (#389) — resolve thin-lens DOF for the kernel/twin. Perspective only
        // (ortho has no lens). Focus auto-resolves to the camera distance from the
        // world origin (the fractal centre) when the caller leaves it unset — the
        // same rule the CPU render's SamplePixel uses. Fixed GPU tap budget (the
        // 1-spp kernel integrates the lens over its own taps; the CPU render instead
        // spreads them over its supersample grid).
        double dofAperture = cam.Ortho ? 0.0 : Math.Max(0.0, p.Relief2DDofApertureRadius);
        double dofFocus = p.Relief2DDofFocusDistance;
        if (dofAperture > 0.0 && dofFocus <= 0.0)
            dofFocus = Math.Sqrt(cam.CamX * cam.CamX + cam.CamY * cam.CamY + cam.CamZ * cam.CamZ);
        int dofSamples = dofAperture > 0.0 ? DofGpuSamples : 0;

        // S8 (#389/#408) — resolve per-light kind / world position / range window /
        // spot cone cosines from the three scene lights. Directional (default) leaves
        // type 0 → the kernel + twin use the pre-resolved direction with attenuation 1
        // (byte-identical to the pre-S8 render). Cosine of the half-angle in degrees.
        static double Cos(double deg) => Math.Cos(deg * Math.PI / 180.0);

        return new ReliefUniforms(w, h, hw, hh, sy, aspect, invLip, p.Relief2DBicubicHeight, cam,
            d0.x, d0.y, d0.z, fx.Light1.Intensity, (fx.Light1.Color >> 16) & 0xFF, (fx.Light1.Color >> 8) & 0xFF, fx.Light1.Color & 0xFF,
            d1.x, d1.y, d1.z, fx.Light2.Intensity, (fx.Light2.Color >> 16) & 0xFF, (fx.Light2.Color >> 8) & 0xFF, fx.Light2.Color & 0xFF,
            d2.x, d2.y, d2.z, fx.Light3.Intensity, (fx.Light3.Color >> 16) & 0xFF, (fx.Light3.Color >> 8) & 0xFF, fx.Light3.Color & 0xFF,
            fx.AmbientStrength, fx.ShowSkyBackdrop, p.Relief2DIsolate,
            fx.BgTopColor, fx.BgBottomColor, HeightfieldRaymarch2D.FloorAlbedoArgb, HeightfieldRaymarch2D.DropColorArgb,
            fx.SpecularStrength, fx.Roughness, fx.Metallic,
            fx.ShadowSteps, fx.ShadowSoftK, fx.ShadowLightMask,
            fx.AoSamples, fx.AoStrength,
            fx.IblStrength, (int)fx.SkyMode,
            (int)fx.TriplanarKind, fx.TriplanarStrength, fx.TriplanarScale, fx.TriplanarTint,
            fx.FogDensity, fx.FogHeightFalloff, fx.VolumeSteps, fx.VolumeStepsFalloff,
            p.Relief2DEmptySkip || p.Relief2DTrueHeight ? 1 : 0,   // #1027 — always on under true height
            ReliefHeightMip.GridDim(hw, ReliefHeightMip.Blk),
            ReliefHeightMip.GridDim(hh, ReliefHeightMip.Blk), ReliefHeightMip.Blk,
            hdriBuf,
            fx.ReflectionStrength, fx.ReflectionSteps, fx.MaxBounces, fx.UseGgxSampling,
            fx.VolumeNoiseAmount, fx.VolumeNoiseScale, fx.VolumeNoiseSpeed, fx.VolumeNoiseOctaves,
            fx.VolumeSelfShadow, fx.VolumeSelfShadowSteps, fx.SceneTime,
            fx.VolumeAnisotropy, fx.FogColor,
            fx.VolumePaletteStrength, fx.VolumePalette,
            dofAperture, dofFocus, dofSamples,
            fx.Transmission, fx.Ior, fx.AbsorptionColor, fx.AbsorptionDistance,
            fx.RefractInternalMarch ? (fx.RefractInternalBounces < 1 ? 1 : (fx.RefractInternalBounces > 6 ? 6 : fx.RefractInternalBounces)) : 0,
            (int)fx.Light1.Type, fx.Light1.PosX, fx.Light1.PosY, fx.Light1.PosZ, fx.Light1.Range, Cos(fx.Light1.SpotInnerDeg), Cos(fx.Light1.SpotOuterDeg),
            (int)fx.Light2.Type, fx.Light2.PosX, fx.Light2.PosY, fx.Light2.PosZ, fx.Light2.Range, Cos(fx.Light2.SpotInnerDeg), Cos(fx.Light2.SpotOuterDeg),
            (int)fx.Light3.Type, fx.Light3.PosX, fx.Light3.PosY, fx.Light3.PosZ, fx.Light3.Range, Cos(fx.Light3.SpotInnerDeg), Cos(fx.Light3.SpotOuterDeg),
            fx.VolumeLightMask,
            // S8 (#492) — per-light soft-shadow hardness capped by the area radius.
            // Punctual (radius 0) → EffectiveShadowK returns ShadowSoftK → byte-identical.
            ShadingPipeline.EffectiveShadowK(fx.ShadowSoftK, fx.Light1.AreaAngularRadius),
            ShadingPipeline.EffectiveShadowK(fx.ShadowSoftK, fx.Light2.AreaAngularRadius),
            ShadingPipeline.EffectiveShadowK(fx.ShadowSoftK, fx.Light3.AreaAngularRadius),
            trueHeight: p.Relief2DTrueHeight,
            aovMode: (int)fx.DebugAov);
    }

    /// <summary>S3 (#389) — lens taps the GPU kernel + twin average when DOF is on.
    /// The 1-spp relief kernel integrates the aperture over these taps (the CPU
    /// render instead spreads the lens over its supersample grid).</summary>
    public const int DofGpuSamples = 16;
}

/// <summary>#159 (Slice 3a) — scalar CPU twin of the GPU relief-raymarch
/// compute shader. See the file header for scope. Feed it the same compressed
/// height field, cull mask, albedo and <see cref="ReliefUniforms"/> the shader
/// gets; the device gate (3b/3c) diffs GPU output against this.</summary>
public static class ReliefRaymarchGpu
{
    /// <summary>Render the relief field into <paramref name="dst"/> (packed
    /// ARGB), reporting the fraction of pixels that hit the terrain. The twin of
    /// the shader entry point: one primary ray per pixel, flat Lambert shading.</summary>
    public static void RenderCpuMirror(in ReliefUniforms u, float[] hbuf, byte[]? keep,
                                       uint[] albedo, uint[] dst, out double hitFraction)
        => RenderCpuMirror(in u, hbuf, keep, albedo, dst, out hitFraction, out _);

    /// <summary>As <see cref="RenderCpuMirror(in ReliefUniforms,float[],byte[],uint[],uint[],out double)"/>,
    /// also reporting the total primary sphere-trace step count (one DE evaluation
    /// per march iteration) so the 4f empty-space-skip win is measurable headlessly:
    /// render with EmptySkip off and on and compare <paramref name="marchSteps"/>.</summary>
    public static void RenderCpuMirror(in ReliefUniforms u, float[] hbuf, byte[]? keep,
                                       uint[] albedo, uint[] dst, out double hitFraction, out long marchSteps,
                                       float[]? aovNormalXyz = null, float[]? aovDepth = null)
    {
        hitFraction = 0.0;
        marchSteps = 0;
        int w = u.W, h = u.H;
        int n = w * h;
        if (w <= 2 || h <= 2 || u.Hw <= 2 || u.Hh <= 2
            || hbuf.Length < u.Hw * u.Hh || albedo.Length < n || dst.Length < n)
        {
            if (!ReferenceEquals(albedo, dst)) Array.Copy(albedo, dst, n);
            return;
        }

        // S4 (#402) — twin of the GPU AOV emit: fill the primary-hit normal/depth
        // guides when supplied (the oracle for the --reliefgpuraymarch AOV diff).
        bool emitAov = aovNormalXyz != null && aovDepth != null
                       && aovNormalXyz.Length >= (long)n * 3 && aovDepth.Length >= n;

        var de = new HeightfieldRaymarch2D.HeightDe(
            hbuf, u.Hw, u.Hh, u.Sy, u.Aspect, u.InvLip, u.Bicubic, keep);
        var cam = u.Cam;
        double aspect = u.Aspect;

        // 4f — build the coarse max-height grid once (only when the skip is on).
        // Same pure function the GPU kernels upload as the t3 SRV.
        float[]? mip = u.EmptySkip != 0
            ? ReliefHeightMip.BuildMaxGrid(hbuf, u.Hw, u.Hh, u.MipBlk, out _, out _)
            : null;

        long hitCount = 0, steps = 0;
        for (int py = 0; py < h; py++)
        for (int px = 0; px < w; px++)
        {
            uint col; bool hit;
            double anx, any, anz, adep;
            if (u.DofAperture > 0.0)
            {
                // S3 (#389) — average gDofSamples lens taps, the exact loop the HLSL
                // CSRelief runs: HashPair(px,py,tap) → concentric disc → ThinLensRay.
                int taps = u.DofSamples > 0 ? u.DofSamples : 1;
                double aR = 0, aG = 0, aB = 0, aA = 0;
                bool centreHit = false;
                anx = 0.0; any = 0.0; anz = 0.0; adep = 1e6;
                for (int k = 0; k < taps; k++)
                {
                    var (u1, u2) = ShadingPipeline.HashPair(px, py, k, 9);
                    var (dx, dy) = CameraDof.ConcentricSampleDisk(u1, u2);
                    var (c, h2) = SamplePixel(px + 0.5, py + 0.5, in u, in cam, in de, albedo, mip, ref steps,
                                              out double knx, out double kny, out double knz, out double kdep, dx, dy);
                    aR += (c >> 16) & 0xFF; aG += (c >> 8) & 0xFF; aB += c & 0xFF; aA += (c >> 24) & 0xFF;
                    // S4 — emit the first tap's geometry (matches the HLSL DOF entry).
                    if (k == 0) { centreHit = h2; anx = knx; any = kny; anz = knz; adep = kdep; }
                }
                double inv = 1.0 / taps;
                uint R = (uint)(aR * inv + 0.5), G = (uint)(aG * inv + 0.5), B = (uint)(aB * inv + 0.5), A = (uint)(aA * inv + 0.5);
                col = (A << 24) | (R << 16) | (G << 8) | B;
                hit = centreHit;
            }
            else
            {
                (col, hit) = SamplePixel(px + 0.5, py + 0.5, in u, in cam, in de, albedo, mip, ref steps,
                                         out anx, out any, out anz, out adep);
            }
            dst[py * w + px] = col;
            if (hit) hitCount++;
            if (emitAov)
            {
                int pi = py * w + px;
                aovNormalXyz![pi * 3] = (float)anx;
                aovNormalXyz[pi * 3 + 1] = (float)any;
                aovNormalXyz[pi * 3 + 2] = (float)anz;
                aovDepth![pi] = (float)adep;
            }
        }
        hitFraction = (double)hitCount / n;
        marchSteps = steps;
    }

    /// <summary>One primary ray → shaded colour + terrain-hit flag. Line-for-line
    /// twin of the HLSL CSMain body (see ReliefRaymarchKernelSource).</summary>
    private static (uint col, bool terrainHit) SamplePixel(
        double sxpix, double sypix, in ReliefUniforms u,
        in HeightfieldRaymarch2D.ReliefCamera cam,
        in HeightfieldRaymarch2D.HeightDe de, uint[] albedo,
        float[]? mip, ref long marchSteps,
        out double onx, out double ony, out double onz, out double odep,
        double lensX = 0.0, double lensY = 0.0)
    {
        // #1033 — the shading marches' DE (same Evaluate; a shading probe under true height).
        var sde = new HeightfieldRaymarch2D.HeightShadeDe(in de, mip, u.MipW, u.MipH, u.Cam.By);
        // S4 (#402) — primary-hit geometry, same convention as the HLSL TracePixel:
        // terrain → (surface normal, tf), ground → ((0,1,0), tp), miss → ((0,0,0), 1e6).
        onx = 0.0; ony = 0.0; onz = 0.0; odep = 1e6;
        int w = u.W, h = u.H;
        double aspect = u.Aspect;
        double ndcx = 2.0 * sxpix / w - 1.0;
        double ndcy = 1.0 - 2.0 * sypix / h;

        double ox, oy, oz, rdx, rdy, rdz;
        if (cam.Ortho)
        {
            double sxo = ndcx * aspect * cam.OrthoHalfV, syo = ndcy * cam.OrthoHalfV;
            ox = cam.CamX + cam.RX * sxo + cam.UX * syo;
            oy = cam.CamY + cam.RY * sxo + cam.UY * syo;   // RY 0 unless rolled (#2187)
            oz = cam.CamZ + cam.RZ * sxo + cam.UZ * syo;
            rdx = cam.FX; rdy = cam.FY; rdz = cam.FZ;
        }
        else
        {
            ox = cam.CamX; oy = cam.CamY; oz = cam.CamZ;
            double a = ndcx * aspect * cam.TanHalf, b = ndcy * cam.TanHalf;
            rdx = cam.FX + cam.RX * a + cam.UX * b;
            rdy = cam.FY + cam.RY * a + cam.UY * b;
            rdz = cam.FZ + cam.RZ * a + cam.UZ * b;
            double il = 1.0 / Math.Sqrt(rdx * rdx + rdy * rdy + rdz * rdz);
            rdx *= il; rdy *= il; rdz *= il;

            // S3 (#389) — thin-lens DOF: displace the origin onto the aperture disc
            // (camera right/up) and re-aim through the focal point. Twin of the HLSL
            // CSRelief lens loop + the CPU render's ThinLensRay call. No-op when the
            // aperture is 0 (pinhole).
            if (u.DofAperture > 0.0)
            {
                var (nox, noy, noz, nrx, nry, nrz) = CameraDof.ThinLensRay(
                    cam.CamX, cam.CamY, cam.CamZ, rdx, rdy, rdz,
                    cam.RX, cam.RY, cam.RZ, cam.UX, cam.UY, cam.UZ,
                    u.DofFocus, u.DofAperture, lensX, lensY);
                ox = nox; oy = noy; oz = noz; rdx = nrx; rdy = nry; rdz = nrz;
            }
        }

        // Ray-slab against the terrain AABB.
        double t0 = 0.0, t1 = double.MaxValue;
        bool inside = HeightfieldRaymarch2D.SlabHit(ox, rdx, -cam.Bx, cam.Bx, ref t0, ref t1)
                   && HeightfieldRaymarch2D.SlabHit(oy, rdy, 0.0, cam.By, ref t0, ref t1)
                   && HeightfieldRaymarch2D.SlabHit(oz, rdz, -cam.Bz, cam.Bz, ref t0, ref t1);
        if (inside)
        {
            double t = Math.Max(t0, 0.0) + cam.Eps0;
            double tPrev = t, d = 0.0;
            bool hit = false;
            int hitStep = 0;   // #1178 — Step-count view
            for (int s = 0; s < cam.MaxSteps && t < t1 + cam.By; s++)
            {
                marchSteps++;
                d = de.Evaluate(ox + rdx * t, oy + rdy * t, oz + rdz * t);
                double epsT = cam.Tolerance(t);
                // #1027 — hit when the VERTICAL gap (d / invLip, world units) is
                // within the tolerance. Comparing the Lipschitz-scaled d stopped every
                // ray at the box top on fine fields (tiny invLip) — a flat plate.
                if (d < (u.TrueHeight ? epsT * u.InvLip : epsT)) { hit = true; hitStep = s; break; }
                tPrev = t;
                double adv = Math.Max(d, epsT * 0.5);
                // 4f — empty-space skip. When the ray point is safely above the
                // coarse block max, leap to the block-max plane / cell exit instead
                // of the slope-limited point DE. Conservative (never overshoots the
                // first hit); only ever enlarges the advance.
                if (mip is not null)
                {
                    double skip = EmptySkipDist(ox + rdx * t, oy + rdy * t, oz + rdz * t,
                                                rdx, rdy, rdz, epsT, in u, mip);
                    if (skip > adv) adv = skip;
                }
                t += adv;
            }

            if (hit)
            {
                double tLo = tPrev, tHi = t;
                for (int b2 = 0; b2 < 5; b2++)
                {
                    double tm = 0.5 * (tLo + tHi);
                    if (de.Evaluate(ox + rdx * tm, oy + rdy * tm, oz + rdz * tm) > 0.0)
                        tLo = tm; else tHi = tm;
                }
                double tf = tHi;
                double hx = ox + rdx * tf, hy = oy + rdy * tf, hz = oz + rdz * tf;

                var (dHx, dHz) = de.SampleGrad(hx, hz);
                double nx = -dHx, ny = 1.0, nz = -dHz;
                double nl = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                nx /= nl; ny /= nl; nz /= nl;

                double uu = hx / aspect + 0.5, vv = hz + 0.5;
                uint alb = HeightfieldRaymarch2D.SampleAlbedoBilinear(albedo, w, h, uu, vv);
                if (u.TriplanarStrength > 0 && u.TriplanarKind != 0)
                    alb = ApplyTriplanar(alb, hx, hy, hz, nx, ny, nz, in u);
                uint shaded = ShadeFlat(nx, ny, nz, -rdx, -rdy, -rdz, hx, hy, hz, alb, in sde, in u, tf, hitStep);
                if (u.AovMode == 0) shaded = ApplyFogVolume(shaded, ox, oy, oz, rdx, rdy, rdz, tf, in sde, in u);   // #1178 — a view is fog-free

                // #455 — dissolve the terrain FOOTPRINT edge into what is behind
                // it (floor when the ground plane is on, else sky / drop). Twin of
                // the HLSL TracePixel #455 block + HeightfieldRaymarch2D's #141
                // dissolve; keep byte-locked to the kernel (the parity moat).
                double edgeT = Math.Max(Math.Abs(hx) / cam.Bx, Math.Abs(hz) / cam.Bz);
                if (edgeT > 0.72)
                {
                    double fade = Smoothstep((edgeT - 0.72) / 0.28);
                    uint behind;
                    if (cam.GroundPlane)
                    {
                        behind = ShadeFlat(0.0, 1.0, 0.0, -rdx, -rdy, -rdz, hx, 0.0, hz, u.FloorAlbedo, in sde, in u, tf, 0);
                        // #310 — twin of the HLSL fix: fog the dissolve's floor at the terrain
                        // distance, as the CPU Shade does (was a fog-free floor → dark edge band).
                        if (u.AovMode == 0) behind = ApplyFogVolume(behind, ox, oy, oz, rdx, rdy, rdz, tf, in sde, in u);
                    }
                    else
                    {
                        behind = u.ShowSky
                            ? (u.HdriBuf is not null ? HdriSky(rdx, rdy, rdz, in u) : GradientSky(rdy, in u))
                            : u.DropColor;
                        if (u.Isolate) behind &= 0x00FFFFFFu;
                    }
                    shaded = BlendArgb(shaded, behind, fade);
                }
                onx = nx; ony = ny; onz = nz; odep = tf;
                return (shaded, true);
            }
        }

        // Terrain miss → bounded ground plane, else sky / drop.
        if (cam.GroundPlane && rdy < -1e-9)
        {
            double tp = (0.0 - oy) / rdy;
            if (tp > 0.0)
            {
                double gx = ox + rdx * tp, gz = oz + rdz * tp;
                if (Math.Abs(gx) <= cam.FloorBx && Math.Abs(gz) <= cam.FloorBz)
                {
                    uint fShaded = ShadeFlat(0.0, 1.0, 0.0, -rdx, -rdy, -rdz, gx, 0.0, gz, u.FloorAlbedo, in sde, in u, tp, 0);
                    if (u.AovMode == 0) fShaded = ApplyFogVolume(fShaded, ox, oy, oz, rdx, rdy, rdz, tp, in sde, in u);
                    onx = 0.0; ony = 1.0; onz = 0.0; odep = tp;
                    return (fShaded, false);
                }
            }
        }
        uint bg = u.ShowSky
            ? (u.HdriBuf is not null ? HdriSky(rdx, rdy, rdz, in u) : GradientSky(rdy, in u))
            : u.DropColor;
        if (u.Isolate) bg &= 0x00FFFFFFu;
        // #184 — sky/miss god-ray in-scatter over the fog slab air path [t0,t1].
        else if (inside)
            bg = ApplyFogVolumeMiss(bg, ox, oy, oz, rdx, rdy, rdz, t0, t1, in sde, in u);
        return (bg, false);
    }

    /// <summary>Flat three-light Lambert + scalar ambient over a packed ARGB
    /// albedo. The diffuse-only subset of ShadingPipeline's lit combine
    /// (spec/AO/IBL off): <c>s = amb + (Σ Iᵢ·max(0,N·Lᵢ)·Colᵢ / 255)·(1−amb)</c>,
    /// then <c>out = albedo · s</c>. Preserves the albedo's alpha.</summary>
    private static uint ShadeFlat(double nx, double ny, double nz,
                                  double vx, double vy, double vz,
                                  double px, double py, double pz, uint albedo,
                                  in HeightfieldRaymarch2D.HeightShadeDe de, in ReliefUniforms u,
                                  double aovT = 0.0, int aovStep = 0)
    {
        // 4b — per-light soft shadow. IQ penumbra DE-march toward each light,
        // gating DIRECT lighting (diffuse + spec) only; ambient is left alone.
        // Origin pushed eps·4 along the normal so the first sample doesn't hit
        // the surface itself. Reuses ShadingPipeline.SoftShadow so the twin is
        // exact vs the CPU render; the HLSL SoftShadow mirrors it.
        // S8 (#389/#408) — resolve each light to (dir-to-light, attenuation) at the
        // surface point via LightSampler.Sample (twin of the HLSL ResolveLight; the
        // same math the CPU ShadingPipeline uses). Directional → (dir, 1), so an
        // all-directional scene is byte-identical. Point/Spot fold inverse-square ×
        // range window (× cone) into the per-light intensity. The shadow-enable + spec
        // gates stay keyed on the BASE intensity u.I{n} (range falloff must not disable
        // a lit light's shadow).
        var (l0x, l0y, l0z, at0) = LightSampler.Sample((LightType)u.LType0, u.L0x, u.L0y, u.L0z, u.LPos0x, u.LPos0y, u.LPos0z, u.LRange0, u.LInner0, u.LOuter0, px, py, pz);
        var (l1x, l1y, l1z, at1) = LightSampler.Sample((LightType)u.LType1, u.L1x, u.L1y, u.L1z, u.LPos1x, u.LPos1y, u.LPos1z, u.LRange1, u.LInner1, u.LOuter1, px, py, pz);
        var (l2x, l2y, l2z, at2) = LightSampler.Sample((LightType)u.LType2, u.L2x, u.L2y, u.L2z, u.LPos2x, u.LPos2y, u.LPos2z, u.LRange2, u.LInner2, u.LOuter2, px, py, pz);
        double i0 = u.I0 * at0, i1 = u.I1 * at1, i2 = u.I2 * at2;

        double sh0 = 1.0, sh1 = 1.0, sh2 = 1.0;
        if (u.ShadowSteps > 0)
        {
            double eps = u.Cam.Eps0;
            double bias = eps * 4.0;
            double ox = px + nx * bias, oy = py + ny * bias, oz = pz + nz * bias;
            // #492 — per-light hardness (area-capped in Build); punctual → ShadowSoftK.
            if ((u.ShadowLightMask & 0x1) != 0 && u.I0 > 0)
                sh0 = ReliefSoftShadow(in de, u.TrueHeight, ox, oy, oz, l0x, l0y, l0z, eps, 12.0, u.ShadowK0, u.ShadowSteps);
            if ((u.ShadowLightMask & 0x2) != 0 && u.I1 > 0)
                sh1 = ReliefSoftShadow(in de, u.TrueHeight, ox, oy, oz, l1x, l1y, l1z, eps, 12.0, u.ShadowK1, u.ShadowSteps);
            if ((u.ShadowLightMask & 0x4) != 0 && u.I2 > 0)
                sh2 = ReliefSoftShadow(in de, u.TrueHeight, ox, oy, oz, l2x, l2y, l2z, eps, 12.0, u.ShadowK2, u.ShadowSteps);
        }

        double sR = 0, sG = 0, sB = 0;
        Accum(i0 * sh0, u.C0r, u.C0g, u.C0b, l0x, l0y, l0z, nx, ny, nz, ref sR, ref sG, ref sB);
        Accum(i1 * sh1, u.C1r, u.C1g, u.C1b, l1x, l1y, l1z, nx, ny, nz, ref sR, ref sG, ref sB);
        Accum(i2 * sh2, u.C2r, u.C2g, u.C2b, l2x, l2y, l2z, nx, ny, nz, ref sR, ref sG, ref sB);

        double aR = (albedo >> 16) & 0xFF, aG = (albedo >> 8) & 0xFF, aB = albedo & 0xFF;

        // 4a — Cook-Torrance GGX spec + metallic diffuse suppression. Diffuse-only
        // (byte-identical to the flat-Lambert twin) when SpecStrength == 0.
        double specR = 0, specG = 0, specB = 0, diffSuppress = 1.0;
        if (u.SpecStrength > 0)
        {
            double rough = Math.Max(0.05, u.Roughness);
            double a = rough * rough, a2 = a * a;
            double kg = (rough + 1.0) * (rough + 1.0) / 8.0;
            double F0r = 0.04 + (aR / 255.0 - 0.04) * u.Metallic;
            double F0g = 0.04 + (aG / 255.0 - 0.04) * u.Metallic;
            double F0b = 0.04 + (aB / 255.0 - 0.04) * u.Metallic;
            double NdotV = Math.Max(0.0, nx * vx + ny * vy + nz * vz);
            SpecAccum(i0 * sh0, u.C0r, u.C0g, u.C0b, l0x, l0y, l0z, nx, ny, nz, vx, vy, vz, NdotV, a2, kg, F0r, F0g, F0b, u.SpecStrength, ref specR, ref specG, ref specB);
            SpecAccum(i1 * sh1, u.C1r, u.C1g, u.C1b, l1x, l1y, l1z, nx, ny, nz, vx, vy, vz, NdotV, a2, kg, F0r, F0g, F0b, u.SpecStrength, ref specR, ref specG, ref specB);
            SpecAccum(i2 * sh2, u.C2r, u.C2g, u.C2b, l2x, l2y, l2z, nx, ny, nz, vx, vy, vz, NdotV, a2, kg, F0r, F0g, F0b, u.SpecStrength, ref specR, ref specG, ref specB);
            diffSuppress = 1.0 - u.Metallic;
        }

        // 4c — DE-cone AO. Cone-march the height DE along the normal; each ring's
        // occlusion is max(0, d - de(P + N*d)) / d. Darkens the diffuse+ambient
        // term only (spec left alone), a line-for-line twin of ShadingPipeline's
        // AO. AoSamples == 0 → ao = 1 (byte-identical to the no-AO twin).
        double ao = 1.0;
        if (u.AoSamples > 0)
        {
            double eps = u.Cam.Eps0;
            double occl = 0.0, wsum = 0.0;
            for (int k = 1; k <= u.AoSamples; k++)
            {
                double d = eps * (double)(1L << k);
                // #1033 — true height: the shading probe's distance estimate.
                double sampleD = u.TrueHeight
                    ? de.ShadeProbe(px + nx * d, py + ny * d, pz + nz * d, nx, ny, nz, 0.0, out _, out _)
                    : de.Evaluate(px + nx * d, py + ny * d, pz + nz * d);
                occl += Math.Max(0.0, d - sampleD) / d;
                wsum += 1.0;
            }
            ao = Math.Clamp(1.0 - u.AoStrength * (occl / Math.Max(wsum, 1.0)), 0, 1);
        }

        // #1178 — a DebugAov view returns the chosen component here, through the CPU
        // Shade's own encoder (the twin of the HLSL EncodeAov).
        if (u.AovMode != 0)
            return ShadingPipeline.EncodeAov((AovView)u.AovMode,
                new ShadingInputs(px, py, pz, nx, ny, nz, -vx, -vy, -vz, totalT: aovT, hitDist: 0.0, hitStep: aovStep, epsilon: u.Cam.Eps0),
                sR, sG, sB, specR, specG, specB, ao, sh0);

        // 4d — IBL-modulated ambient. IblStrength>0 blends the env colour sampled
        // at the surface normal into the scalar ambient per channel; twin of
        // ShadingPipeline.SampleEnvAmbient (non-HDRI: Solid → BgTop, else
        // BgBottom→BgTop gradient by ny). IblStrength==0 → flat ambient (no-op).
        double ambR = u.Ambient, ambG = u.Ambient, ambB = u.Ambient;
        if (u.IblStrength > 0)
        {
            double eR, eG, eB;
            if (u.HdriBuf is not null) // 4d-ii — HDRI env, sampled at the normal (mip 0,
            {                          // twin of the no-roughness SampleEnvAmbientHdri).
                (eR, eG, eB) = ReliefHdriBuffer.Sample(u.HdriBuf, nx, ny, nz, 0.0);
            }
            else if (u.SkyMode == 1) // Solid
            {
                eR = ((u.BgTop >> 16) & 0xFF) / 255.0;
                eG = ((u.BgTop >> 8) & 0xFF) / 255.0;
                eB = (u.BgTop & 0xFF) / 255.0;
            }
            else                // Gradient
            {
                double t = Math.Clamp(0.5 * (ny + 1.0), 0, 1);
                eR = ((1 - t) * ((u.BgBottom >> 16) & 0xFF) + t * ((u.BgTop >> 16) & 0xFF)) / 255.0;
                eG = ((1 - t) * ((u.BgBottom >> 8) & 0xFF) + t * ((u.BgTop >> 8) & 0xFF)) / 255.0;
                eB = ((1 - t) * (u.BgBottom & 0xFF) + t * (u.BgTop & 0xFF)) / 255.0;
            }
            double wv = u.IblStrength;
            ambR = ambR * (1 - wv) + eR * wv;
            ambG = ambG * (1 - wv) + eG * wv;
            ambB = ambB * (1 - wv) + eB * wv;
        }
        sR = ambR + (sR / 255.0) * (1.0 - ambR) * diffSuppress;
        sG = ambG + (sG / 255.0) * (1.0 - ambG) * diffSuppress;
        sB = ambB + (sB / 255.0) * (1.0 - ambB) * diffSuppress;
        sR *= ao; sG *= ao; sB *= ao;
        double r = aR * sR + specR;
        double g = aG * sG + specG;
        double b = aB * sB + specB;

        // 4e-ii — N-bounce reflection probe. Sphere-trace reflect(rd,N) along the
        // height DE and add the Fresnel-weighted env-tinted contribution. rd is the
        // primary view ray = -v. No-op when ReflectionStrength == 0.
        Reflections(nx, ny, nz, -vx, -vy, -vz, px, py, pz, in de, in u, ref r, ref g, ref b);

        // S5 (#389/#406) — refractive (glass) transmission. Environment-refraction
        // approximation, twin of ShadingPipeline.Shade's refraction block: refract the
        // view ray about N, sample the env along it (Beer-Lambert-tinted), Fresnel-mix
        // with the reflected env, blend into the surface by Transmission. rd = -v.
        // Transmission == 0 → skipped → byte-identical.
        if (u.Transmission > 0.0)
        {
            double ior = u.Ior > 1.0 ? u.Ior : 1.0;
            double rdx = -vx, rdy = -vy, rdz = -vz;
            // S5 (#406) — rough refraction (frosted glass): GGX-VNDF-perturb the transmit
            // normal when GGX sampling is on + the surface is rough (twin of the HLSL
            // kernel / ShadingPipeline). Fresnel stays on the geometric normal. GGX off
            // or roughness 0 → refractN = N → sharp, byte-identical.
            double rnx = nx, rny = ny, rnz = nz;
            if (u.UseGgxSampling && u.Roughness > 1e-4)
            {
                var (ru1, ru2) = ShadingPipeline.HashPair(px, py, pz, 5);
                var h = ShadingPipeline.SampleGgxHalfVector(vx, vy, vz, nx, ny, nz, u.Roughness, ru1, ru2);
                var hn = ShadingPipeline.Normalize3(h.X, h.Y, h.Z);
                if (hn.X * vx + hn.Y * vy + hn.Z * vz > 0.0) { rnx = hn.X; rny = hn.Y; rnz = hn.Z; }
            }
            var (tx, ty, tz, tir) = DielectricOps.Refract(rdx, rdy, rdz, rnx, rny, rnz, 1.0 / ior);
            double f0 = DielectricOps.F0(1.0, ior);
            double NdotVr = Math.Max(0.0, nx * vx + ny * vy + nz * vz);
            double Fr = tir ? 1.0 : DielectricOps.FresnelSchlick(NdotVr, f0);

            // S5 (#406) — full internal glass march + back-face TIR bounce. Twin of
            // the HLSL kernel + ShadingPipeline.Shade: when the budget is on and the
            // front interface transmits, march the DE through the solid to the back
            // surface (real thickness for Beer-Lambert + a second refraction on exit),
            // reflecting internally on a back-face TIR up to the budget. 0 (env-approx)
            // → exDir = the first refracted dir, thickness = a nominal 1-unit slab.
            double exDirX = tx, exDirY = ty, exDirZ = tz;
            double thickness = 1.0;
            if (u.RefractInternalBounces > 0 && !tir)
            {
                const int refrSteps = 64;
                double eps = u.Cam.Eps0;
                int bounceBudget = u.RefractInternalBounces > 6 ? 6 : u.RefractInternalBounces;
                double idx = tx, idy = ty, idz = tz;
                double curX = px, curY = py, curZ = pz;
                double accumThick = 0.0;
                for (int bnc = 0; bnc < bounceBudget; bnc++)
                {
                    exDirX = idx; exDirY = idy; exDirZ = idz;
                    double biasR = eps * 4.0;
                    double ox = curX + idx * biasR, oy = curY + idy * biasR, oz = curZ + idz * biasR;
                    double tInside = eps; bool exited = false; double ex = 0, ey = 0, ez = 0;
                    for (int s = 0; s < refrSteps; s++)
                    {
                        double ipx = ox + idx * tInside, ipy = oy + idy * tInside, ipz = oz + idz * tInside;
                        double d = Math.Abs(de.Evaluate(ipx, ipy, ipz));
                        if (d < eps * 2.0) { exited = true; ex = ipx; ey = ipy; ez = ipz; break; }
                        tInside += Math.Max(d, eps);
                        if (tInside > 12.0) break;
                    }
                    accumThick += tInside;
                    if (!exited) break;
                    double hN = eps * 2.0;
                    double enx = de.Evaluate(ex + hN, ey, ez) - de.Evaluate(ex - hN, ey, ez);
                    double eny = de.Evaluate(ex, ey + hN, ez) - de.Evaluate(ex, ey - hN, ez);
                    double enz = de.Evaluate(ex, ey, ez + hN) - de.Evaluate(ex, ey, ez - hN);
                    var en = ShadingPipeline.Normalize3(enx, eny, enz);
                    var (ex2, ey2, ez2, tir2) = DielectricOps.Refract(idx, idy, idz, -en.X, -en.Y, -en.Z, ior);
                    if (!tir2) { exDirX = ex2; exDirY = ey2; exDirZ = ez2; break; }
                    var (bx2, by2, bz2) = DielectricOps.Reflect(idx, idy, idz, -en.X, -en.Y, -en.Z);
                    idx = bx2; idy = by2; idz = bz2;
                    curX = ex; curY = ey; curZ = ez;
                }
                thickness = accumThick;
            }

            uint tSky = SkyDirPacked(exDirX, exDirY, exDirZ, u.Roughness, in u);
            double trR = (tSky >> 16) & 0xFF, trG = (tSky >> 8) & 0xFF, trB = tSky & 0xFF;
            var (absR, absG, absB) = DielectricOps.BeerLambert(u.AbsorptionColor, u.AbsorptionDistance, thickness);
            trR *= absR; trG *= absG; trB *= absB;

            var (rx, ry, rz) = DielectricOps.Reflect(rdx, rdy, rdz, nx, ny, nz);
            uint rSky = SkyDirPacked(rx, ry, rz, u.Roughness, in u);
            double reR = (rSky >> 16) & 0xFF, reG = (rSky >> 8) & 0xFF, reB = rSky & 0xFF;

            double gR = reR * Fr + trR * (1.0 - Fr);
            double gG = reG * Fr + trG * (1.0 - Fr);
            double gB = reB * Fr + trB * (1.0 - Fr);
            double t = u.Transmission > 1.0 ? 1.0 : u.Transmission;
            r = r * (1.0 - t) + gR * t;
            g = g * (1.0 - t) + gG * t;
            b = b * (1.0 - t) + gB * t;
        }

        uint A = (albedo >> 24) & 0xFFu;
        return (A << 24)
             | ((uint)Math.Clamp(r + 0.5, 0, 255) << 16)
             | ((uint)Math.Clamp(g + 0.5, 0, 255) << 8)
             | (uint)Math.Clamp(b + 0.5, 0, 255);
    }

    /// <summary>One directional light's Cook-Torrance GGX specular — scalar twin
    /// of the HLSL <c>SpecAccum</c> and of <see cref="ShadingPipeline.AccumulateSpec"/>
    /// (Schlick F per channel, Smith joint G, GGX D). Accumulates in 0–255 space.</summary>
    private static void SpecAccum(double intensity, double cr, double cg, double cb,
        double lx, double ly, double lz, double nx, double ny, double nz,
        double vx, double vy, double vz, double NdotV, double a2, double kg,
        double F0r, double F0g, double F0b, double specStrength,
        ref double specR, ref double specG, ref double specB)
    {
        if (intensity <= 0) return;
        double NdotL = nx * lx + ny * ly + nz * lz;
        if (NdotL <= 0) return;
        double hx = lx + vx, hy = ly + vy, hz = lz + vz;
        double hl2 = hx * hx + hy * hy + hz * hz;
        if (hl2 < 1e-12) return;
        double invH = 1.0 / Math.Sqrt(hl2);
        hx *= invH; hy *= invH; hz *= invH;
        double NdotH = Math.Max(0.0, nx * hx + ny * hy + nz * hz);
        double VdotH = Math.Max(0.0, vx * hx + vy * hy + vz * hz);
        double denom = NdotH * NdotH * (a2 - 1.0) + 1.0;
        double D = a2 / (Math.PI * denom * denom);
        double G1V = NdotV / (NdotV * (1.0 - kg) + kg);
        double G1L = NdotL / (NdotL * (1.0 - kg) + kg);
        double G = G1V * G1L;
        double omv = 1.0 - VdotH;
        double Fc = omv * omv * omv * omv * omv;
        double specBase = (D * G / Math.Max(4.0 * NdotV, 1e-4)) * specStrength * intensity;
        specR += specBase * (F0r + (1.0 - F0r) * Fc) * cr;
        specG += specBase * (F0g + (1.0 - F0g) * Fc) * cg;
        specB += specBase * (F0b + (1.0 - F0b) * Fc) * cb;
    }

    /// <summary>4e-ii — N-bounce reflection probe. Sphere-traces reflect(rd,N)
    /// along the height DE; per bounce accumulates a Schlick-Fresnel-weighted,
    /// env-tinted hit (distance-attenuated) or sky-tinted miss, fading the chain
    /// by (ReflectionStrength·F)^bounce. Optional GGX VNDF sample of the bounce
    /// dir (UseGgxSampling) — a HashPair+SampleGgxReflect hash/trig float-vs-double
    /// landmine, left OFF in the gate. Line-for-line twin of ShadingPipeline.Shade
    /// Phase 16/16b, marching the HeightDe instead of the fractal DE. Adds into
    /// r/g/b (0–255 space). ReflectionStrength == 0 → no-op.</summary>
    private static void Reflections(
        double nx, double ny, double nz, double rdx, double rdy, double rdz,
        double px, double py, double pz,
        in HeightfieldRaymarch2D.HeightShadeDe de, in ReliefUniforms u,
        ref double outR, ref double outG, ref double outB)
    {
        if (u.ReflectionStrength <= 0) return;
        double eps = u.Cam.Eps0;
        int reflSteps = u.ReflectionSteps > 0 ? u.ReflectionSteps : 24;
        int maxBounces = u.MaxBounces > 0 ? u.MaxBounces : 1;
        if (maxBounces > 6) maxBounces = 6;
        double tMaxR = 12.0;
        double bias = eps * 4.0;

        double bOx = px + nx * bias, bOy = py + ny * bias, bOz = pz + nz * bias;
        double rdN0 = rdx * nx + rdy * ny + rdz * nz;
        double brx = rdx - 2.0 * rdN0 * nx;
        double bry = rdy - 2.0 * rdN0 * ny;
        double brz = rdz - 2.0 * rdN0 * nz;
        if (u.UseGgxSampling)
        {
            var (u1, u2) = ShadingPipeline.HashPair(px, py, pz, 0);
            var g = ShadingPipeline.SampleGgxReflect(-rdx, -rdy, -rdz, nx, ny, nz, u.Roughness, u1, u2);
            if (g.X * nx + g.Y * ny + g.Z * nz > 0) { brx = g.X; bry = g.Y; brz = g.Z; }
        }
        double NdotV = Math.Max(0.0, nx * -rdx + ny * -rdy + nz * -rdz);

        double accR = 0, accG = 0, accB = 0;
        double chainW = u.ReflectionStrength;
        for (int b = 0; b < maxBounces; b++)
        {
            double f0 = 0.04 + 0.96 * u.Metallic;
            double omv = 1.0 - NdotV;
            double Fc = omv * omv * omv * omv * omv;
            double F = f0 + (1.0 - f0) * Fc;
            double w = chainW * F;
            if (w < 1e-4) break;

            double tR = eps;
            bool hitR = false;
            double hitTR = 0.0, hpx = 0, hpy = 0, hpz = 0;
            for (int s = 0; s < reflSteps; s++)
            {
                hpx = bOx + brx * tR; hpy = bOy + bry * tR; hpz = bOz + brz * tR;
                if (u.TrueHeight)
                {
                    // #1033 — hit on the probe's distance, probe step.
                    de.ShadeProbe(hpx, hpy, hpz, brx, bry, brz, eps * 2.0, out double stepR, out bool hitP);
                    if (hitP) { hitR = true; hitTR = tR; break; }
                    tR += stepR;
                    if (tR > tMaxR) break;
                    continue;
                }
                double hR = de.Evaluate(hpx, hpy, hpz);
                if (hR < eps * 2.0) { hitR = true; hitTR = tR; break; }
                tR += hR;
                if (tR > tMaxR) break;
            }

            if (!hitR)
            {
                uint skyR = SkyDirPacked(brx, bry, brz, u.Roughness, in u);
                accR += ((skyR >> 16) & 0xFF) * w;
                accG += ((skyR >>  8) & 0xFF) * w;
                accB += ( skyR        & 0xFF) * w;
                break;
            }

            var (eR, eG, eB) = EnvAmbientDir(brx, bry, brz, u.Roughness, in u);
            double atten = Math.Exp(-hitTR * 0.15);
            accR += eR * 255.0 * atten * w;
            accG += eG * 255.0 * atten * w;
            accB += eB * 255.0 * atten * w;

            if (b + 1 >= maxBounces) break;

            double h = eps * 2.0;
            double nbx = de.Evaluate(hpx + h, hpy, hpz) - de.Evaluate(hpx - h, hpy, hpz);
            double nby = de.Evaluate(hpx, hpy + h, hpz) - de.Evaluate(hpx, hpy - h, hpz);
            double nbz = de.Evaluate(hpx, hpy, hpz + h) - de.Evaluate(hpx, hpy, hpz - h);
            var n2 = ShadingPipeline.Normalize3(nbx, nby, nbz);
            double rdN = brx * n2.X + bry * n2.Y + brz * n2.Z;
            double bnx = brx - 2.0 * rdN * n2.X;
            double bny = bry - 2.0 * rdN * n2.Y;
            double bnz = brz - 2.0 * rdN * n2.Z;
            if (u.UseGgxSampling)
            {
                var (u1, u2) = ShadingPipeline.HashPair(hpx, hpy, hpz, b + 1);
                var g = ShadingPipeline.SampleGgxReflect(-brx, -bry, -brz, n2.X, n2.Y, n2.Z, u.Roughness, u1, u2);
                if (g.X * n2.X + g.Y * n2.Y + g.Z * n2.Z > 0) { bnx = g.X; bny = g.Y; bnz = g.Z; }
            }
            NdotV = Math.Max(0.0, n2.X * -brx + n2.Y * -bry + n2.Z * -brz);
            bOx = hpx + n2.X * bias; bOy = hpy + n2.Y * bias; bOz = hpz + n2.Z * bias;
            brx = bnx; bry = bny; brz = bnz;
            chainW = w;
        }

        outR += accR; outG += accG; outB += accB;
    }

    /// <summary>4e-ii — env ambient [0,1] along an arbitrary bounce direction.
    /// Twin of ShadingPipeline.SampleEnvAmbientHdri(dir,roughness): HDRI when
    /// loaded (roughness → mip), else the #168 gradient/solid env by dir.y.</summary>
    private static (double R, double G, double B) EnvAmbientDir(
        double dx, double dy, double dz, double roughness, in ReliefUniforms u)
    {
        if (u.HdriBuf is not null) return ReliefHdriBuffer.Sample(u.HdriBuf, dx, dy, dz, roughness);
        if (u.SkyMode == 1)
            return (((u.BgTop >> 16) & 0xFF) / 255.0, ((u.BgTop >> 8) & 0xFF) / 255.0, (u.BgTop & 0xFF) / 255.0);
        double t = Math.Clamp(0.5 * (dy + 1.0), 0, 1);
        double R = ((1 - t) * ((u.BgBottom >> 16) & 0xFF) + t * ((u.BgTop >> 16) & 0xFF)) / 255.0;
        double G = ((1 - t) * ((u.BgBottom >> 8) & 0xFF) + t * ((u.BgTop >> 8) & 0xFF)) / 255.0;
        double B = ((1 - t) * (u.BgBottom & 0xFF) + t * (u.BgTop & 0xFF)) / 255.0;
        return (R, G, B);
    }

    /// <summary>4e-ii — packed sky along an arbitrary bounce direction. Twin of
    /// ShadingPipeline.SkyColorHdri(dir,roughness): HDRI (clamped bytes) when
    /// loaded, else the gradient sky by dir.y.</summary>
    private static uint SkyDirPacked(double dx, double dy, double dz, double roughness, in ReliefUniforms u)
    {
        if (u.HdriBuf is not null)
        {
            var (r, g, b) = ReliefHdriBuffer.Sample(u.HdriBuf, dx, dy, dz, roughness);
            uint R = (uint)Math.Clamp(r * 255.0, 0, 255);
            uint G = (uint)Math.Clamp(g * 255.0, 0, 255);
            uint B = (uint)Math.Clamp(b * 255.0, 0, 255);
            return 0xFF000000u | (R << 16) | (G << 8) | B;
        }
        return GradientSky(dy, in u);
    }

    /// <summary>4e-ii — FBM cloud density multiplier for the in-scatter walk.
    /// Twin of ShadingPipeline.VolumetricDensityMul (reuses the same FbmCloud3D
    /// core). 1.0 when VolumeNoiseAmount == 0 (byte-identical to #169).</summary>
    private static double VolumetricDensityMul(double sx, double sy, double sz, in ReliefUniforms u)
    {
        if (u.VolumeNoiseAmount <= 0) return 1.0;
        double t = u.SceneTime * u.VolumeNoiseSpeed;
        double scale = u.VolumeNoiseScale;
        int oct = u.VolumeNoiseOctaves <= 0 ? 3 : u.VolumeNoiseOctaves;
        double n = ShadingPipeline.FbmCloud3D(sx * scale + t, sy * scale + t * 0.3, sz * scale + t * 0.7, oct);
        double mul = 1.0 + u.VolumeNoiseAmount * (2.0 * n - 1.0);
        return Math.Max(0.0, mul);
    }

    /// <summary>4e-ii — cloud self-shadow transmittance toward the key light.
    /// Twin of ShadingPipeline.CloudSelfShadow. 1.0 (no attenuation) when the
    /// self-shadow / noise knobs are off.</summary>
    private static double CloudSelfShadow(double sx, double sy, double sz,
        double lx, double ly, double lz, in ReliefUniforms u)
    {
        if (u.VolumeSelfShadow <= 0 || u.VolumeSelfShadowSteps <= 0 || u.VolumeNoiseAmount <= 0) return 1.0;
        int steps = Math.Min(u.VolumeSelfShadowSteps, 16);
        const double marchLen = 2.0;
        double stepSz = marchLen / steps;
        double t = u.SceneTime * u.VolumeNoiseSpeed;
        double scale = u.VolumeNoiseScale;
        int oct = u.VolumeNoiseOctaves <= 0 ? 3 : u.VolumeNoiseOctaves;
        double accum = 0;
        for (int k = 1; k <= steps; k++)
        {
            double px = sx + lx * stepSz * k, py = sy + ly * stepSz * k, pz = sz + lz * stepSz * k;
            double n = ShadingPipeline.FbmCloud3D(px * scale + t, py * scale + t * 0.3, pz * scale + t * 0.7, oct);
            double d = Math.Max(0.0, 1.0 + u.VolumeNoiseAmount * (2.0 * n - 1.0));
            accum += d * stepSz;
        }
        return Math.Exp(-u.VolumeSelfShadow * accum);
    }

    /// <summary>4d — triplanar procedural texture. Twin of
    /// <see cref="ShadingPipeline.ApplyTriplanar"/>: project the hit point onto
    /// YZ/XZ/XY, sample the 2D fn per plane, blend by squared-normal weights,
    /// modulate albedo by grey × tint × strength. Preserves the albedo alpha (the
    /// relief cutout) rather than forcing 0xFF — ShadeFlat re-reads it.</summary>
    private static uint ApplyTriplanar(uint albedo, double px, double py, double pz,
                                       double nx, double ny, double nz, in ReliefUniforms u)
    {
        double wx = nx * nx, wy = ny * ny, wz = nz * nz;
        double sum = wx + wy + wz;
        if (sum < 1e-8) return albedo;
        double inv = 1.0 / sum; wx *= inv; wy *= inv; wz *= inv;
        double s = u.TriplanarScale;
        int kind = u.TriplanarKind;
        double txY = SampleProc2D(kind, py * s, pz * s);
        double txX = SampleProc2D(kind, px * s, pz * s);
        double txZ = SampleProc2D(kind, px * s, py * s);
        double v = Math.Clamp(wx * txY + wy * txX + wz * txZ, 0, 1);
        double Tr = ((u.TriplanarTint >> 16) & 0xFF) / 255.0;
        double Tg = ((u.TriplanarTint >> 8) & 0xFF) / 255.0;
        double Tb = (u.TriplanarTint & 0xFF) / 255.0;
        double Ar = (albedo >> 16) & 0xFF, Ag = (albedo >> 8) & 0xFF, Ab = albedo & 0xFF;
        double mix = u.TriplanarStrength;
        double R = Ar * (1 - mix) + Ar * Tr * v * mix;
        double G = Ag * (1 - mix) + Ag * Tg * v * mix;
        double B = Ab * (1 - mix) + Ab * Tb * v * mix;
        uint Rb = (uint)Math.Clamp(R, 0, 255);
        uint Gb = (uint)Math.Clamp(G, 0, 255);
        uint Bb = (uint)Math.Clamp(B, 0, 255);
        return (albedo & 0xFF000000u) | (Rb << 16) | (Gb << 8) | Bb;
    }

    /// <summary>4d — procedural 2D sampler (greyscale [0,1]). Line-for-line twin
    /// of ShadingPipeline.SampleProc2D. kind: 1 Wood, 2 Marble, 3 Rock, 4 Checker.</summary>
    private static double SampleProc2D(int kind, double u, double v)
    {
        switch (kind)
        {
            case 1: // Wood
            {
                double r = Math.Sqrt(u * u + v * v);
                double wobble = 0.1 * Math.Sin(u * 0.3) * Math.Cos(v * 0.3);
                return 0.5 + 0.5 * Math.Sin((r + wobble) * 6.0);
            }
            case 2: // Marble
            {
                double turb = Math.Sin(v * 2.0 + Math.Sin(u * 4.0) * 1.5);
                return 0.5 + 0.5 * Math.Sin(u * 3.0 + turb * 2.0);
            }
            case 3: // Rock
            {
                double a = Math.Sin(u * 12.9898 + v * 78.233) * 43758.5453;
                double n = a - Math.Floor(a);
                return Math.Clamp(0.3 + 0.7 * n, 0, 1);
            }
            case 4: // Checker
            {
                int cu = (int)Math.Floor(u) & 1;
                int cv = (int)Math.Floor(v) & 1;
                return (cu ^ cv) == 0 ? 0.2 : 1.0;
            }
            default:
                return 1.0;
        }
    }

    private static void Accum(double intensity, double cr, double cg, double cb,
        double lx, double ly, double lz, double nx, double ny, double nz,
        ref double sR, ref double sG, ref double sB)
    {
        if (intensity <= 0) return;
        double diffuse = Math.Max(0.0, nx * lx + ny * ly + nz * lz) * intensity;
        sR += cr * diffuse; sG += cg * diffuse; sB += cb * diffuse;
    }

    /// <summary>4e — Beer-Lambert fog + single-scatter volumetric in-scatter,
    /// applied to a shaded terrain/floor pixel. Twin of ShadingPipeline's fog
    /// block: VolumeSteps &gt; 0 (with FogDensity &gt; 0 and key light I0 &gt; 0)
    /// runs the in-scatter walk — per-step density (optionally ground-hugging
    /// via FogHeightFalloff) × key-light SoftShadow, Beer-Lambert transmittance
    /// via the Padé exp; else FogDensity &gt; 0 blends toward the gradient sky by
    /// 1 − exp(−tHit·FogDensity). FogDensity == 0 → no-op (byte-identical). FBM
    /// cloud-noise (VolumeNoiseAmount) + cloud self-shadow are deferred to 4e-ii,
    /// so the density multiplier is 1 here. <paramref name="ox"/> is the primary
    /// ray origin (== camera for perspective); the walk samples o + rd·t.</summary>
    private static uint ApplyFogVolume(uint shaded, double ox, double oy, double oz,
        double rdx, double rdy, double rdz, double tHit,
        in HeightfieldRaymarch2D.HeightShadeDe de, in ReliefUniforms u)
    {
        if (u.FogDensity <= 0) return shaded;
        double br = (shaded >> 16) & 0xFF, bg = (shaded >> 8) & 0xFF, bb = shaded & 0xFF;

        if (u.VolumeSteps > 0 && (u.I0 > 0 || u.I1 > 0 || u.I2 > 0))   // #388 — any light lights the fog
            InScatterWalk(ref br, ref bg, ref bb, ox, oy, oz, rdx, rdy, rdz,
                          0.0, tHit, in de, in u);
        else
        {
            double fogF = 1.0 - Math.Exp(-tHit * u.FogDensity);
            uint sky = GradientSky(rdy, in u);
            br = br * (1 - fogF) + ((sky >> 16) & 0xFF) * fogF;
            bg = bg * (1 - fogF) + ((sky >> 8) & 0xFF) * fogF;
            bb = bb * (1 - fogF) + (sky & 0xFF) * fogF;
        }

        uint A = (shaded >> 24) & 0xFFu;
        return (A << 24)
             | ((uint)Math.Clamp(br + 0.5, 0, 255) << 16)
             | ((uint)Math.Clamp(bg + 0.5, 0, 255) << 8)
             | (uint)Math.Clamp(bb + 0.5, 0, 255);
    }

    /// <summary>#184 — single-scatter in-scatter walk over an explicit air
    /// segment [tStart,tEnd] from o + rd·t, compositing over the incoming
    /// (br,bg,bb) as <c>bg·T + inScatter</c>. Twin of
    /// <see cref="ShadingPipeline.VolumetricInScatterSegment"/> — full three-light
    /// in-scatter (#388), matching the CPU path. Shared by the surface-hit fog ([0,tHit]) and
    /// the sky/miss god-ray walk ([t0,t1]) so shafts form against the sky.
    /// Adaptive LOD keys off the far end of the segment.</summary>
    private static void InScatterWalk(ref double br, ref double bg, ref double bb,
        double ox, double oy, double oz, double rdx, double rdy, double rdz,
        double tStart, double tEnd,
        in HeightfieldRaymarch2D.HeightShadeDe de, in ReliefUniforms u)
    {
        double span = tEnd - tStart;
        if (span <= 0) return;
        int vs = u.VolumeSteps;
        // Adaptive volumetric LOD (VolumeStepsFalloff > 0). Off in the gate →
        // no float-vs-double step-count divergence.
        if (u.VolumeStepsFalloff > 0 && tEnd > 4.0)
            vs = Math.Max(4, (int)(vs / (1.0 + (tEnd - 4.0) * u.VolumeStepsFalloff)));
        double stepSize = span / vs;
        // #388 — multi-light in-scatter. Loop all three lights (intensity-gated),
        // each with its own direction / color / ShadowLightMask bit, mirroring the
        // CPU ShadingPipeline.VolumetricInScatterSegment three-light loop. Extinction
        // T is per-step, shared across lights (identical to the CPU path). A light at
        // intensity 0 contributes nothing, so the single-light default stays
        // bit-identical (key light = L0, mask & 0x1).
        // S6 (#408) — VolumeLightMask gates which lights light the fog (twin of the
        // HLSL InScatterWalk gate). Off bit → 0 intensity in the walk. Default 0x7.
        double L0i = (u.VolumeLightMask & 0x1) != 0 ? u.I0 : 0.0;
        double L1i = (u.VolumeLightMask & 0x2) != 0 ? u.I1 : 0.0;
        double L2i = (u.VolumeLightMask & 0x4) != 0 ? u.I2 : 0.0;
        bool ss = u.ShadowSteps > 0;
        bool sh0On = ss && (u.ShadowLightMask & 0x1) != 0;
        bool sh1On = ss && (u.ShadowLightMask & 0x2) != 0;
        bool sh2On = ss && (u.ShadowLightMask & 0x4) != 0;
        double T = 1.0, inR = 0, inG = 0, inB = 0;
        for (int s = 0; s < vs; s++)
        {
            double t = tStart + (s + 0.5) * stepSize;
            double sx = ox + rdx * t, sy = oy + rdy * t, sz = oz + rdz * t;
            double density = u.FogDensity;
            if (u.FogHeightFalloff > 0)
                density *= Math.Exp(-u.FogHeightFalloff * sy);
            // 4e-ii — FBM cloud-noise density modulation (1.0 when off).
            density *= VolumetricDensityMul(sx, sy, sz, in u);

            if (L0i > 0)
                AddReliefScatter(ref inR, ref inG, ref inB, in de, in u, sx, sy, sz,
                    u.L0x, u.L0y, u.L0z, rdx, rdy, rdz, u.C0r, u.C0g, u.C0b, L0i, sh0On,
                    (LightType)u.LType0, u.LPos0x, u.LPos0y, u.LPos0z, u.LRange0, u.LInner0, u.LOuter0,
                    T, density, stepSize, u.ShadowK0);
            if (L1i > 0)
                AddReliefScatter(ref inR, ref inG, ref inB, in de, in u, sx, sy, sz,
                    u.L1x, u.L1y, u.L1z, rdx, rdy, rdz, u.C1r, u.C1g, u.C1b, L1i, sh1On,
                    (LightType)u.LType1, u.LPos1x, u.LPos1y, u.LPos1z, u.LRange1, u.LInner1, u.LOuter1,
                    T, density, stepSize, u.ShadowK1);
            if (L2i > 0)
                AddReliefScatter(ref inR, ref inG, ref inB, in de, in u, sx, sy, sz,
                    u.L2x, u.L2y, u.L2z, rdx, rdy, rdz, u.C2r, u.C2g, u.C2b, L2i, sh2On,
                    (LightType)u.LType2, u.LPos2x, u.LPos2y, u.LPos2z, u.LRange2, u.LInner2, u.LOuter2,
                    T, density, stepSize, u.ShadowK2);

            double aT = density * stepSize;
            T *= aT < 1.0 ? ExpNegSmall(aT) : Math.Exp(-aT);
        }
        // #184 Slice 3 (C) — tint the accumulated in-scatter by the medium's own
        // scattering albedo (FogColor). White → ×1 → bit-identical.
        double fcr = ((u.FogColor >> 16) & 0xFF) / 255.0;
        double fcg = ((u.FogColor >>  8) & 0xFF) / 255.0;
        double fcb = ( u.FogColor        & 0xFF) / 255.0;
        double fInR = inR * fcr, fInG = inG * fcg, fInB = inB * fcb;

        // #185 (slice D) — palette-map the in-scatter through the active 3D theme
        // gradient, keyed by optical depth (1 − T: thicker fog → deeper into the
        // ramp). Energy-preserving hue remap (redistribute the in-scatter's own
        // brightness across the palette hue), then cross-fade by VolPaletteStrength.
        // Line-for-line twin of ShadingPipeline's slice-D block. Strength 0 / null
        // LUT → unchanged, so the pre-slice-D relief render stays bit-identical.
        double ps = u.VolPaletteStrength;
        uint[]? lut = u.VolPalette;
        if (ps > 0.0 && lut != null && lut.Length >= 2)
        {
            double energy = fInR + fInG + fInB;
            if (energy > 0.0)
            {
                var (pr, pg, pb) = SamplePalette(lut, 1.0 - T);
                double pSum = pr + pg + pb;
                if (pSum > 1e-6)
                {
                    if (ps > 1.0) ps = 1.0;
                    double k = energy / pSum;
                    double omp = 1.0 - ps;
                    fInR = fInR * omp + (pr * k) * ps;
                    fInG = fInG * omp + (pg * k) * ps;
                    fInB = fInB * omp + (pb * k) * ps;
                }
            }
        }

        br = br * T + fInR; bg = bg * T + fInG; bb = bb * T + fInB;
    }

    /// <summary>#388 — single-light contribution to the volumetric in-scatter
    /// accumulators. Exact twin of <see cref="ShadingPipeline.AddVolumeScatter"/>:
    /// density · shadow · intensity · stepSize, HG-phased toward this light, weighted
    /// by transmittance × light color. Called once per light per volume step so the
    /// GPU relief fog matches the CPU multi-light path.</summary>
    private static void AddReliefScatter(ref double inR, ref double inG, ref double inB,
        in HeightfieldRaymarch2D.HeightShadeDe de, in ReliefUniforms u,
        double sx, double sy, double sz,
        double lx, double ly, double lz,
        double rdx, double rdy, double rdz,
        double Lr, double Lg, double Lb, double li, bool shOn,
        LightType ltype, double lpx, double lpy, double lpz,
        double lrange, double linner, double louter,
        double T, double density, double stepSize, double areaK)
    {
        // S8 (#404) — positional lights attenuate the fog in-scatter per sample and
        // relight it from the sample's direction-to-light. Twin of the HLSL
        // ReliefScatter + ShadingPipeline.AddVolumeScatter. Directional → dir
        // unchanged, atten 1 (× 1.0 no-op) → byte-identical.
        double atten = 1.0;
        if (ltype != LightType.Directional)
        {
            var sm = LightSampler.Sample(ltype, lx, ly, lz, lpx, lpy, lpz,
                                         lrange, linner, louter, sx, sy, sz);
            lx = sm.lx; ly = sm.ly; lz = sm.lz; atten = sm.atten;
        }

        double sh = 1.0;
        if (shOn)
            sh = ReliefSoftShadow(in de, u.TrueHeight, sx, sy, sz, lx, ly, lz,
                                            u.Cam.Eps0, 12.0, areaK, u.ShadowSteps);
        // 4e-ii — cloud self-shadow toward this light (1.0 when off).
        sh *= CloudSelfShadow(sx, sy, sz, lx, ly, lz, in u);
        double scatter = density * sh * li * atten * stepSize;
        // #184 Slice 3 (B) — Henyey-Greenstein phase, normalized so g=0 → 1
        // (bit-identical). View dir = the ray dir (rd); forward-scatters toward
        // this light for g>0.
        double g = u.VolAnisotropy;
        if (g != 0.0)
        {
            g = Math.Clamp(g, -0.99, 0.99);
            double cosT = rdx * lx + rdy * ly + rdz * lz;
            double denom = 1.0 + g * g - 2.0 * g * cosT;
            scatter *= (1.0 - g * g) / (denom * Math.Sqrt(denom));
        }
        inR += T * scatter * Lr; inG += T * scatter * Lg; inB += T * scatter * Lb;
    }

    /// <summary>#185 (slice D) — sample a packed-ARGB gradient LUT at
    /// <paramref name="u"/> ∈ [0, 1] with linear interpolation between adjacent
    /// entries; returns the RGB channels as doubles in [0, 255]. Exact twin of
    /// <c>ShadingPipeline.SamplePalette</c> and of the HLSL <c>SamplePalette</c>.</summary>
    private static (double r, double g, double b) SamplePalette(uint[] lut, double u)
    {
        if (u < 0.0) u = 0.0; else if (u > 1.0) u = 1.0;
        int n = lut.Length;
        double f = u * (n - 1);
        int i0 = (int)f;
        if (i0 >= n - 1)
        {
            uint cl = lut[n - 1];
            return ((cl >> 16) & 0xFF, (cl >> 8) & 0xFF, cl & 0xFF);
        }
        double t = f - i0;
        uint c0 = lut[i0], c1 = lut[i0 + 1];
        double r0 = (c0 >> 16) & 0xFF, g0 = (c0 >> 8) & 0xFF, b0 = c0 & 0xFF;
        double r1 = (c1 >> 16) & 0xFF, g1 = (c1 >> 8) & 0xFF, b1 = c1 & 0xFF;
        return (r0 + (r1 - r0) * t, g0 + (g1 - g0) * t, b0 + (b1 - b0) * t);
    }

    /// <summary>#184 — sky/miss god-ray composite. When the ray traversed the fog
    /// slab ([t0,t1]) but hit no terrain and no ground, march the air segment and
    /// composite the shadow-carved in-scatter over the backdrop so shafts form
    /// against the sky. No-op for isolate cutouts / when the volumetric gate is
    /// off. Twin of the CPU relief render's #184 miss path.</summary>
    private static uint ApplyFogVolumeMiss(uint bg, double ox, double oy, double oz,
        double rdx, double rdy, double rdz, double tStart, double tEnd,
        in HeightfieldRaymarch2D.HeightShadeDe de, in ReliefUniforms u)
    {
        if (u.Isolate || u.FogDensity <= 0 || u.VolumeSteps <= 0
            || (u.I0 <= 0 && u.I1 <= 0 && u.I2 <= 0)) return bg;   // #388 — any light lights the fog
        double ts = Math.Max(tStart, 0.0);
        if (tEnd <= ts) return bg;
        double br = (bg >> 16) & 0xFF, bgc = (bg >> 8) & 0xFF, bb = bg & 0xFF;
        InScatterWalk(ref br, ref bgc, ref bb, ox, oy, oz, rdx, rdy, rdz,
                      ts, tEnd, in de, in u);
        uint A = (bg >> 24) & 0xFFu;
        return (A << 24)
             | ((uint)Math.Clamp(br + 0.5, 0, 255) << 16)
             | ((uint)Math.Clamp(bgc + 0.5, 0, 255) << 8)
             | (uint)Math.Clamp(bb + 0.5, 0, 255);
    }

    /// <summary>Padé(2,2) approximation of exp(−x) on [0,1] — twin of
    /// ShadingPipeline.ExpNegSmall (the volumetric transmittance step).</summary>
    private static double ExpNegSmall(double x)
    {
        double num = 12.0 - 6.0 * x + x * x;
        double den = 12.0 + 6.0 * x + x * x;
        return num / den;
    }

    /// <summary>#455 — smoothstep on [0,1] (3t²−2t³). Twin of the HLSL
    /// <c>smoothstep(0.72,1,edgeT)</c> and HeightfieldRaymarch2D.Smoothstep, used
    /// by the footprint-edge dissolve.</summary>
    private static double Smoothstep(double t)
    {
        t = Math.Clamp(t, 0.0, 1.0);
        return t * t * (3.0 - 2.0 * t);
    }

    /// <summary>#455 — per-channel lerp of two packed ARGB colours by t (0 = a,
    /// 1 = b), alpha included. Twin of the HLSL <c>BlendArgb</c> and
    /// HeightfieldRaymarch2D.BlendArgb (round on +0.5).</summary>
    private static uint BlendArgb(uint a, uint b, double t)
    {
        double it = 1.0 - t;
        uint A = (uint)(((a >> 24) & 0xFF) * it + ((b >> 24) & 0xFF) * t + 0.5);
        uint R = (uint)(((a >> 16) & 0xFF) * it + ((b >> 16) & 0xFF) * t + 0.5);
        uint G = (uint)(((a >> 8) & 0xFF) * it + ((b >> 8) & 0xFF) * t + 0.5);
        uint B = (uint)((a & 0xFF) * it + (b & 0xFF) * t + 0.5);
        return (A << 24) | (R << 16) | (G << 8) | B;
    }

    /// <summary>Two-colour vertical gradient sky (BgBottom at the horizon, BgTop
    /// overhead) by ray elevation. The flat-Lambert twin's stand-in for the full
    /// HDRI sky (Slice 4).</summary>
    private static uint GradientSky(double rdy, in ReliefUniforms u)
    {
        double t = Math.Clamp(0.5 * rdy + 0.5, 0.0, 1.0);
        uint a = u.BgBottom, b = u.BgTop;
        uint R = (uint)((((a >> 16) & 0xFF) * (1 - t) + ((b >> 16) & 0xFF) * t) + 0.5);
        uint G = (uint)((((a >> 8) & 0xFF) * (1 - t) + ((b >> 8) & 0xFF) * t) + 0.5);
        uint B = (uint)(((a & 0xFF) * (1 - t) + (b & 0xFF) * t) + 0.5);
        return 0xFF000000u | (R << 16) | (G << 8) | B;
    }

    /// <summary>4d-ii — HDRI equirect sky along the view ray (mip 0, no roughness).
    /// Twin of the no-roughness <c>ShadingPipeline.SkyColorHdri</c>: linear RGB from
    /// the packed HDRI, clamped to bytes. Only called when <c>u.HdriBuf</c> resolves.</summary>
    private static uint HdriSky(double rdx, double rdy, double rdz, in ReliefUniforms u)
    {
        var (r, g, b) = ReliefHdriBuffer.Sample(u.HdriBuf!, rdx, rdy, rdz, 0.0);
        uint R = (uint)Math.Clamp(r * 255.0, 0, 255);
        uint G = (uint)Math.Clamp(g * 255.0, 0, 255);
        uint B = (uint)Math.Clamp(b * 255.0, 0, 255);
        return 0xFF000000u | (R << 16) | (G << 8) | B;
    }

    /// <summary>4f — conservative empty-space-skip distance. Looks up the coarse
    /// block max height at (px,pz); if the ray point is above it by more than the
    /// hit epsilon, returns the min of the distance to descend to the block-max
    /// plane and the distance to exit the block's XZ cell — no terrain can be hit
    /// within that span. Returns 0 (fall back to the point DE) otherwise. Twin of
    /// the HLSL <c>EmptySkipDist</c>.</summary>
    /// <summary>#1033 — the twin's soft shadow: the shading probe under true height
    /// (twin of the HLSL <c>SoftShadow</c>'s gTrueHeight branch), else the plate
    /// look's plain height-DE march.</summary>
    private static double ReliefSoftShadow(in HeightfieldRaymarch2D.HeightShadeDe de, bool trueHeight,
        double ox, double oy, double oz, double lx, double ly, double lz,
        double tMin, double tMax, double k, int steps)
    {
        if (trueHeight) return ShadingPipeline.SoftShadow(in de, ox, oy, oz, lx, ly, lz, tMin, tMax, k, steps);
        var plain = de.Inner;
        return ShadingPipeline.SoftShadow(in plain, ox, oy, oz, lx, ly, lz, tMin, tMax, k, steps);
    }

    private static double EmptySkipDist(double px, double py, double pz,
        double rdx, double rdy, double rdz, double epsT, in ReliefUniforms u, float[] mip)
        => ReliefHeightMip.EmptySkipDist(px, py, pz, rdx, rdy, rdz, epsT, u.Aspect, u.Sy, mip, u.MipW, u.MipH);
}
