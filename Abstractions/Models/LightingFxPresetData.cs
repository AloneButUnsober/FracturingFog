// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Models/LightingFxPresetData.cs
//
// Phase 9 — JSON-serializable mirror of LightingFxData for theme bundles.
// LightingFxData is a runtime struct with public *fields*, optimal for hot
// per-pixel reads but not picked up by System.Text.Json (which defaults to
// properties only). This class mirrors the struct as properties so a colour
// theme JSON can carry its full lighting + post-FX preset alongside its
// gradient and Phong material.
//
// Pattern: theme author calls FromFx(FractalParameters.Lighting) after dialling
// in a look in the Lighting & FX panel, attaches the result to a ColorThemeData,
// and exports. Loader: theme picker calls preset.ApplyTo(FractalParameters)
// when the theme is selected to overwrite the active lighting block.
//
// Nullable on ColorThemeData: null = "theme has no opinion, leave the user's
// Lighting params alone". Non-null = snap the user's lighting to this preset.
// Matches the same opt-in semantics as Brightness/Contrast/Adaptive elsewhere
// on ColorThemeData.

using FracturingFog.Rendering.Lighting;

namespace FracturingFog.Models;

/// <summary>
/// JSON-friendly property-based mirror of <see cref="LightingFxData"/>.
/// Default values match <see cref="LightingFxData.CreateDefault"/> so a theme
/// with a partial preset (only e.g. fog density) still produces a legible
/// scene when applied.
/// </summary>
public sealed class LightingFxPresetData
{
    // ── Lights ────────────────────────────────────────────────────────

    public double Light1Theta { get; set; } = 0.785398163;   // PI * 0.25
    public double Light1Phi   { get; set; } = 1.413716694;   // PI * 0.45
    public double Light1Intensity { get; set; } = 1.0;
    public uint   Light1Color { get; set; } = 0xFFFFFFFFu;

    public double Light2Theta { get; set; } = 3.926990817;   // PI * 1.25
    public double Light2Phi   { get; set; } = 1.727875960;   // PI * 0.55
    public double Light2Intensity { get; set; } = 0.0;
    public uint   Light2Color { get; set; } = 0xFFB0C8FFu;

    public double Light3Theta { get; set; } = 2.356194490;   // PI * 0.75
    public double Light3Phi   { get; set; } = 0.942477796;   // PI * 0.30
    public double Light3Intensity { get; set; } = 0.0;
    public uint   Light3Color { get; set; } = 0xFFFFC890u;

    // Point / spot light fields (roadmap S8, #389). Default Directional keeps
    // legacy directional presets byte-identical (position / range / cone ignored).
    public LightType Light1Type { get; set; } = LightType.Directional;
    public double Light1PosX { get; set; } public double Light1PosY { get; set; } public double Light1PosZ { get; set; }
    public double Light1Range { get; set; } public double Light1SpotInner { get; set; } = 15.0; public double Light1SpotOuter { get; set; } = 25.0;
    public double Light1Area { get; set; }   // S8 (#404) — area angular radius (deg); 0 = punctual

    public LightType Light2Type { get; set; } = LightType.Directional;
    public double Light2PosX { get; set; } public double Light2PosY { get; set; } public double Light2PosZ { get; set; }
    public double Light2Range { get; set; } public double Light2SpotInner { get; set; } = 15.0; public double Light2SpotOuter { get; set; } = 25.0;
    public double Light2Area { get; set; }

    public LightType Light3Type { get; set; } = LightType.Directional;
    public double Light3PosX { get; set; } public double Light3PosY { get; set; } public double Light3PosZ { get; set; }
    public double Light3Range { get; set; } public double Light3SpotInner { get; set; } = 15.0; public double Light3SpotOuter { get; set; } = 25.0;
    public double Light3Area { get; set; }

    // ── Ambient / AO ──────────────────────────────────────────────────

    public double AmbientStrength { get; set; } = 0.15;
    public int    AoSamples       { get; set; } = 0;
    public double AoStrength      { get; set; } = 0.4;
    public int    SsaoSamples     { get; set; } = 0;
    public double SsaoRadius      { get; set; } = 0.2;
    public double SsaoStrength    { get; set; } = 0.5;

    // ── Shadow ────────────────────────────────────────────────────────

    public int    ShadowSteps     { get; set; } = 0;
    public double ShadowSoftK     { get; set; } = 8.0;
    public int    ShadowLightMask { get; set; } = 0x1;

    // ── Fog / Volume ──────────────────────────────────────────────────

    public double FogDensity        { get; set; } = 0.0;
    public double FogHeightFalloff  { get; set; } = 0.0;
    public int    VolumeSteps       { get; set; } = 0;
    public int    VolumeLightMask   { get; set; } = 0x7;   // S6 (#408) — per-light fog contribution
    public double VolumeNoiseAmount { get; set; } = 0.0;
    public double VolumeNoiseScale  { get; set; } = 0.3;
    public double VolumeNoiseSpeed  { get; set; } = 0.0;
    public int    VolumeNoiseOctaves { get; set; } = 3;
    public double VolumeSelfShadow   { get; set; } = 0.0;
    public int    VolumeSelfShadowSteps { get; set; } = 4;
    public double VolumeAnisotropy   { get; set; } = 0.0;
    public uint   FogColor           { get; set; } = 0xFFFFFFFFu;
    // Slice D palette strength persists; the baked LUT (VolumePalette) is a
    // per-frame runtime array, rebuilt from the theme, never serialized.
    public double VolumePaletteStrength { get; set; } = 0.0;

    // ── Material ──────────────────────────────────────────────────────

    public double Roughness          { get; set; } = 1.0;
    public double Metallic           { get; set; } = 0.0;
    public double SpecularStrength   { get; set; } = 0.0;
    public double SubSurfaceStrength { get; set; } = 0.0;
    // S5 (#389) — refraction / transmission.
    public double Transmission       { get; set; } = 0.0;
    public double Ior                { get; set; } = 1.5;
    public uint   AbsorptionColor    { get; set; } = 0xFFFFFFFFu;
    public double AbsorptionDistance { get; set; } = 1.0;
    public bool   RefractInternalMarch { get; set; } = false;
    public int    RefractInternalBounces { get; set; } = 1;

    // ── Sky / IBL ─────────────────────────────────────────────────────

    public SkyMode SkyMode         { get; set; } = SkyMode.Gradient;
    public uint    BgTopColor      { get; set; } = 0xFF202040u;
    public uint    BgBottomColor   { get; set; } = 0xFF101020u;
    public string? EnvironmentName { get; set; }
    public double  IblStrength     { get; set; } = 0.0;
    public bool    ShowSkyBackdrop { get; set; } = false;
    /// <summary>#1061 — fog the background (ray-miss) pixels.</summary>
    public bool    FogBackground { get; set; } = false;
    public double  FogBackgroundDistance { get; set; } = LightingFxData.DefaultFogBackgroundDistance;
    /// <summary>#1068 — froxel volumetrics on the 3D raymarchers + grid quality.</summary>
    public bool    Froxel3D { get; set; } = false;
    public FroxelQuality Froxel3DQuality { get; set; } = FroxelQuality.Balanced;
    /// <summary>#1069 — DE shadow steps for the 3D froxel volume (0 = none).</summary>
    public int     Froxel3DShadowSteps { get; set; } = 0;

    // ── Post ──────────────────────────────────────────────────────────

    public ToneMapOperator ToneMap { get; set; } = ToneMapOperator.None;
    public double Exposure            { get; set; } = 1.0;
    public double BloomThreshold      { get; set; } = 10.0;
    public double BloomStrength       { get; set; } = 0.0;
    public double ChromaticAberration { get; set; } = 0.0;
    public double LensDistortion      { get; set; } = 0.0;
    public double Vignette            { get; set; } = 0.0;
    public double LensTangentialX     { get; set; } = 0.0;
    public double LensTangentialY     { get; set; } = 0.0;
    public double AnamorphicSqueeze   { get; set; } = 1.0;

    // ── Reflection / Edge / Stereo / DoF / Anim ───────────────────────

    public double ReflectionStrength  { get; set; } = 0.0;
    public int    ReflectionSteps     { get; set; } = 24;   // effective default (runtime maps 0 → 24 for legacy presets)
    public double CausticsStrength    { get; set; } = 0.0;
    public double CausticsFloorY      { get; set; } = 0.0;
    public double CausticsScale       { get; set; } = 3.0;
    public uint   CausticsColor       { get; set; } = 0xFFFFFFFFu;
    public double EdgeStrength        { get; set; } = 0.0;
    public uint   EdgeColor           { get; set; } = 0xFF000000u;
    public double EdgeThreshold       { get; set; } = 0.4;
    public EdgeKernelMode EdgeKernel  { get; set; } = EdgeKernelMode.Sobel;
    // #1488 — coprime moiré post layer (defaults = LightingFxData.CreateDefault).
    public double MoireStrength       { get; set; } = 0.0;
    public double MoireCellSize       { get; set; } = 1.0;
    public double MoireRotation       { get; set; } = 0.0;
    public double MoireOffsetX        { get; set; } = 0.0;
    public double MoireOffsetY        { get; set; } = 0.0;
    public double MoireAspect         { get; set; } = 1.0;
    public MoireCondition MoireCondition { get; set; } = MoireCondition.Coprime;
    public int    MoireConditionK     { get; set; } = 2;
    public MoireBlendMode MoireBlend  { get; set; } = MoireBlendMode.Multiply;
    public bool   MoireInvert         { get; set; }
    public int    MoireSamples        { get; set; } = 1;
    public MoireAnchor MoireAnchor    { get; set; } = MoireAnchor.Screen;   // #1633
    public StereoMode StereoMode      { get; set; } = StereoMode.Off;
    public double StereoEyeSeparation { get; set; } = 0.0;
    public double StereoFovDegrees    { get; set; } = 60.0;
    public double StereoConvergence   { get; set; } = 0.0;
    public double StereoMaxDisparity  { get; set; } = 0.03;
    public StereoLayout StereoLayout  { get; set; } = StereoLayout.FullSbs;
    public bool   StereoSwapEyes      { get; set; }
    // #1011 — autostereogram settings (defaults = LightingFxData.CreateDefault).
    public AutostereoPattern StereoAutoPattern { get; set; } = AutostereoPattern.RandomDots;
    public double StereoAutoEyeSep       { get; set; } = 0.125;
    public double StereoAutoDepthOfField { get; set; } = 1.0 / 3.0;
    public bool   StereoAutoCrossEyed    { get; set; }
    public bool   StereoAutoGuideDots    { get; set; } = true;
    public int    StereoAutoSeed         { get; set; } = 1;
    public int    StereoAutoBlur         { get; set; } = 3;
    public int    StereoAutoLevels       { get; set; } = 6;
    public double StereoAutoTemporal     { get; set; } = 0.5;   // #1013
    public double DofAperture         { get; set; } = 0.0;
    public double DofFocusDistance    { get; set; } = 3.0;
    public int    DofSamples          { get; set; } = 8;
    public bool   DofThinLens         { get; set; } = false;
    public bool   OidnDenoise         { get; set; } = false;   // #1338
    public OidnQuality OidnQuality    { get; set; } = OidnQuality.Default;   // #1470
    public double SceneTime           { get; set; } = 0.0;
    public double LightOrbitSpeed     { get; set; } = 0.0;
    public double CausticsAnimSpeed   { get; set; } = 0.0;
    public int    DebugHudFlags       { get; set; } = 0;
    public AovView DebugAov           { get; set; } = AovView.Beauty; // #317

    // ── Late-added runtime fields (previously dropped on round-trip) ───
    // These were added to LightingFxData after this DTO stopped tracking it,
    // so any non-default value was silently lost through FromFx/ToFx. Defaults
    // MUST match LightingFxData.CreateDefault(). The EveryLightingFxDataField_
    // HasMatchingDtoProperty guard test enforces no further drift.

    // VL adaptive-LOD falloff (VL Guide §5.4 "set via preset").
    public double VolumeStepsFalloff { get; set; } = 0.5;

    // Reflection multi-bounce + GGX sampling.
    public int  MaxBounces     { get; set; } = 1;
    public bool UseGgxSampling { get; set; } = false;

    // GPU path toggles (post-passes vs full render).
    public bool UseGpuPost   { get; set; } = false;
    public bool UseGpuRender { get; set; } = false;

    // Phase-14 triplanar texturing.
    public TriplanarTextureKind TriplanarKind { get; set; } = TriplanarTextureKind.None;
    public double TriplanarScale    { get; set; } = 4.0;
    public double TriplanarStrength { get; set; } = 0.0;
    public uint   TriplanarTint     { get; set; } = 0xFFFFFFFFu;

    // (No StereoEyeOffset: it was a transient per-render value and is no longer
    // part of LightingFxData (#1008). Old presets that carry the key still load;
    // the unknown property is skipped.)

    // ── Clone ─────────────────────────────────────────────────────────

    /// <summary>Deep copy. Every field is a value type except the immutable
    /// <see cref="EnvironmentName"/> string, so a memberwise clone is a full
    /// deep clone — used by the named-preset library (#580) so a stored preset
    /// can never alias a caller's mutable instance.</summary>
    public LightingFxPresetData Clone() => (LightingFxPresetData)MemberwiseClone();

    // ── Conversion ────────────────────────────────────────────────────

    /// <summary>Snapshot a <see cref="LightingFxData"/> into a preset DTO
    /// (e.g. after the user has dialled in a look they want a theme to
    /// remember).</summary>
    public static LightingFxPresetData FromFx(in LightingFxData fx) => new()
    {
        Light1Theta = fx.Light1.Theta, Light1Phi = fx.Light1.Phi,
        Light1Intensity = fx.Light1.Intensity, Light1Color = fx.Light1.Color,
        Light1Type = fx.Light1.Type, Light1PosX = fx.Light1.PosX, Light1PosY = fx.Light1.PosY, Light1PosZ = fx.Light1.PosZ,
        Light1Range = fx.Light1.Range, Light1SpotInner = fx.Light1.SpotInnerDeg, Light1SpotOuter = fx.Light1.SpotOuterDeg,
        Light1Area = fx.Light1.AreaAngularRadius,
        Light2Theta = fx.Light2.Theta, Light2Phi = fx.Light2.Phi,
        Light2Intensity = fx.Light2.Intensity, Light2Color = fx.Light2.Color,
        Light2Type = fx.Light2.Type, Light2PosX = fx.Light2.PosX, Light2PosY = fx.Light2.PosY, Light2PosZ = fx.Light2.PosZ,
        Light2Range = fx.Light2.Range, Light2SpotInner = fx.Light2.SpotInnerDeg, Light2SpotOuter = fx.Light2.SpotOuterDeg,
        Light2Area = fx.Light2.AreaAngularRadius,
        Light3Theta = fx.Light3.Theta, Light3Phi = fx.Light3.Phi,
        Light3Intensity = fx.Light3.Intensity, Light3Color = fx.Light3.Color,
        Light3Type = fx.Light3.Type, Light3PosX = fx.Light3.PosX, Light3PosY = fx.Light3.PosY, Light3PosZ = fx.Light3.PosZ,
        Light3Range = fx.Light3.Range, Light3SpotInner = fx.Light3.SpotInnerDeg, Light3SpotOuter = fx.Light3.SpotOuterDeg,
        Light3Area = fx.Light3.AreaAngularRadius,

        AmbientStrength = fx.AmbientStrength,
        AoSamples = fx.AoSamples, AoStrength = fx.AoStrength,
        SsaoSamples = fx.SsaoSamples, SsaoRadius = fx.SsaoRadius, SsaoStrength = fx.SsaoStrength,

        ShadowSteps = fx.ShadowSteps, ShadowSoftK = fx.ShadowSoftK, ShadowLightMask = fx.ShadowLightMask,

        FogDensity = fx.FogDensity, FogHeightFalloff = fx.FogHeightFalloff,
        VolumeSteps = fx.VolumeSteps, VolumeLightMask = fx.VolumeLightMask,
        VolumeNoiseAmount = fx.VolumeNoiseAmount,
        VolumeNoiseScale = fx.VolumeNoiseScale, VolumeNoiseSpeed = fx.VolumeNoiseSpeed,
        VolumeNoiseOctaves = fx.VolumeNoiseOctaves,
        VolumeSelfShadow = fx.VolumeSelfShadow, VolumeSelfShadowSteps = fx.VolumeSelfShadowSteps,
        VolumeAnisotropy = fx.VolumeAnisotropy, FogColor = fx.FogColor,
        VolumePaletteStrength = fx.VolumePaletteStrength,

        Roughness = fx.Roughness, Metallic = fx.Metallic,
        SpecularStrength = fx.SpecularStrength, SubSurfaceStrength = fx.SubSurfaceStrength,
        Transmission = fx.Transmission, Ior = fx.Ior,
        AbsorptionColor = fx.AbsorptionColor, AbsorptionDistance = fx.AbsorptionDistance,
        RefractInternalMarch = fx.RefractInternalMarch,
        RefractInternalBounces = fx.RefractInternalBounces,

        SkyMode = fx.SkyMode, BgTopColor = fx.BgTopColor, BgBottomColor = fx.BgBottomColor,
        EnvironmentName = fx.EnvironmentName, IblStrength = fx.IblStrength,
        ShowSkyBackdrop = fx.ShowSkyBackdrop,
        FogBackground = fx.FogBackground,
        FogBackgroundDistance = fx.FogBackgroundDistance,
        Froxel3D = fx.Froxel3D,
        Froxel3DQuality = fx.Froxel3DQuality,
        Froxel3DShadowSteps = fx.Froxel3DShadowSteps,

        ToneMap = fx.ToneMap, Exposure = fx.Exposure,
        BloomThreshold = fx.BloomThreshold, BloomStrength = fx.BloomStrength,
        ChromaticAberration = fx.ChromaticAberration, LensDistortion = fx.LensDistortion,
        Vignette = fx.Vignette,
        LensTangentialX = fx.LensTangentialX, LensTangentialY = fx.LensTangentialY,
        AnamorphicSqueeze = fx.AnamorphicSqueeze,

        ReflectionStrength = fx.ReflectionStrength, ReflectionSteps = fx.ReflectionSteps,
        CausticsStrength = fx.CausticsStrength, CausticsFloorY = fx.CausticsFloorY,
        CausticsScale = fx.CausticsScale, CausticsColor = fx.CausticsColor,
        EdgeStrength = fx.EdgeStrength, EdgeColor = fx.EdgeColor,
        EdgeThreshold = fx.EdgeThreshold, EdgeKernel = fx.EdgeKernel,
        MoireStrength = fx.MoireStrength, MoireCellSize = fx.MoireCellSize, MoireRotation = fx.MoireRotation,
        MoireOffsetX = fx.MoireOffsetX, MoireOffsetY = fx.MoireOffsetY, MoireAspect = fx.MoireAspect,
        MoireCondition = fx.MoireCondition, MoireConditionK = fx.MoireConditionK,
        MoireBlend = fx.MoireBlend, MoireInvert = fx.MoireInvert, MoireSamples = fx.MoireSamples,
        MoireAnchor = fx.MoireAnchor,
        StereoMode = fx.StereoMode, StereoLayout = fx.StereoLayout, StereoSwapEyes = fx.StereoSwapEyes,
        StereoAutoPattern = fx.StereoAutoPattern, StereoAutoEyeSep = fx.StereoAutoEyeSep,
        StereoAutoDepthOfField = fx.StereoAutoDepthOfField, StereoAutoCrossEyed = fx.StereoAutoCrossEyed,
        StereoAutoGuideDots = fx.StereoAutoGuideDots, StereoAutoSeed = fx.StereoAutoSeed,
        StereoAutoBlur = fx.StereoAutoBlur, StereoAutoLevels = fx.StereoAutoLevels, StereoAutoTemporal = fx.StereoAutoTemporal,
        StereoEyeSeparation = fx.StereoEyeSeparation, StereoFovDegrees = fx.StereoFovDegrees,
        StereoConvergence = fx.StereoConvergence, StereoMaxDisparity = fx.StereoMaxDisparity,
        DofAperture = fx.DofAperture, DofFocusDistance = fx.DofFocusDistance, DofSamples = fx.DofSamples,
        DofThinLens = fx.DofThinLens,
        OidnDenoise = fx.OidnDenoise, OidnQuality = fx.OidnQuality,
        SceneTime = fx.SceneTime, LightOrbitSpeed = fx.LightOrbitSpeed,
        CausticsAnimSpeed = fx.CausticsAnimSpeed,
        DebugHudFlags = fx.DebugHudFlags,
        DebugAov = fx.DebugAov,

        VolumeStepsFalloff = fx.VolumeStepsFalloff,
        MaxBounces = fx.MaxBounces, UseGgxSampling = fx.UseGgxSampling,
        UseGpuPost = fx.UseGpuPost, UseGpuRender = fx.UseGpuRender,
        TriplanarKind = fx.TriplanarKind, TriplanarScale = fx.TriplanarScale,
        TriplanarStrength = fx.TriplanarStrength, TriplanarTint = fx.TriplanarTint,
    };

    /// <summary>Materialise this preset as a runtime <see cref="LightingFxData"/>
    /// struct ready to assign into <see cref="FractalParameters.Lighting"/>.</summary>
    public LightingFxData ToFx() => new()
    {
        Light1 = new DirectionalLight(Light1Theta, Light1Phi, Light1Intensity, Light1Color)
        {
            Type = Light1Type, PosX = Light1PosX, PosY = Light1PosY, PosZ = Light1PosZ,
            Range = Light1Range, SpotInnerDeg = Light1SpotInner, SpotOuterDeg = Light1SpotOuter,
            AreaAngularRadius = Light1Area,
        },
        Light2 = new DirectionalLight(Light2Theta, Light2Phi, Light2Intensity, Light2Color)
        {
            Type = Light2Type, PosX = Light2PosX, PosY = Light2PosY, PosZ = Light2PosZ,
            Range = Light2Range, SpotInnerDeg = Light2SpotInner, SpotOuterDeg = Light2SpotOuter,
            AreaAngularRadius = Light2Area,
        },
        Light3 = new DirectionalLight(Light3Theta, Light3Phi, Light3Intensity, Light3Color)
        {
            Type = Light3Type, PosX = Light3PosX, PosY = Light3PosY, PosZ = Light3PosZ,
            Range = Light3Range, SpotInnerDeg = Light3SpotInner, SpotOuterDeg = Light3SpotOuter,
            AreaAngularRadius = Light3Area,
        },

        AmbientStrength = AmbientStrength,
        AoSamples = AoSamples, AoStrength = AoStrength,
        SsaoSamples = SsaoSamples, SsaoRadius = SsaoRadius, SsaoStrength = SsaoStrength,

        ShadowSteps = ShadowSteps, ShadowSoftK = ShadowSoftK, ShadowLightMask = ShadowLightMask,

        FogDensity = FogDensity, FogHeightFalloff = FogHeightFalloff,
        VolumeSteps = VolumeSteps, VolumeLightMask = VolumeLightMask,
        VolumeNoiseAmount = VolumeNoiseAmount,
        VolumeNoiseScale = VolumeNoiseScale, VolumeNoiseSpeed = VolumeNoiseSpeed,
        VolumeNoiseOctaves = VolumeNoiseOctaves,
        VolumeSelfShadow = VolumeSelfShadow, VolumeSelfShadowSteps = VolumeSelfShadowSteps,
        VolumeAnisotropy = VolumeAnisotropy, FogColor = FogColor,
        VolumePaletteStrength = VolumePaletteStrength,

        Roughness = Roughness, Metallic = Metallic,
        SpecularStrength = SpecularStrength, SubSurfaceStrength = SubSurfaceStrength,
        Transmission = Transmission, Ior = Ior,
        AbsorptionColor = AbsorptionColor, AbsorptionDistance = AbsorptionDistance,
        RefractInternalMarch = RefractInternalMarch,
        RefractInternalBounces = RefractInternalBounces,

        SkyMode = SkyMode, BgTopColor = BgTopColor, BgBottomColor = BgBottomColor,
        EnvironmentName = EnvironmentName, IblStrength = IblStrength,
        ShowSkyBackdrop = ShowSkyBackdrop,
        FogBackground = FogBackground,
        FogBackgroundDistance = FogBackgroundDistance,
        Froxel3D = Froxel3D,
        Froxel3DQuality = Froxel3DQuality,
        Froxel3DShadowSteps = Froxel3DShadowSteps,

        ToneMap = ToneMap, Exposure = Exposure,
        BloomThreshold = BloomThreshold, BloomStrength = BloomStrength,
        ChromaticAberration = ChromaticAberration, LensDistortion = LensDistortion,
        Vignette = Vignette,
        LensTangentialX = LensTangentialX, LensTangentialY = LensTangentialY,
        AnamorphicSqueeze = AnamorphicSqueeze,

        ReflectionStrength = ReflectionStrength, ReflectionSteps = ReflectionSteps,
        CausticsStrength = CausticsStrength, CausticsFloorY = CausticsFloorY,
        CausticsScale = CausticsScale, CausticsColor = CausticsColor,
        EdgeStrength = EdgeStrength, EdgeColor = EdgeColor,
        EdgeThreshold = EdgeThreshold, EdgeKernel = EdgeKernel,
        MoireStrength = MoireStrength, MoireCellSize = MoireCellSize, MoireRotation = MoireRotation,
        MoireOffsetX = MoireOffsetX, MoireOffsetY = MoireOffsetY, MoireAspect = MoireAspect,
        MoireCondition = MoireCondition, MoireConditionK = MoireConditionK,
        MoireBlend = MoireBlend, MoireInvert = MoireInvert, MoireSamples = MoireSamples,
        MoireAnchor = MoireAnchor,
        StereoMode = StereoMode, StereoLayout = StereoLayout, StereoSwapEyes = StereoSwapEyes,
        StereoAutoPattern = StereoAutoPattern, StereoAutoEyeSep = StereoAutoEyeSep,
        StereoAutoDepthOfField = StereoAutoDepthOfField, StereoAutoCrossEyed = StereoAutoCrossEyed,
        StereoAutoGuideDots = StereoAutoGuideDots, StereoAutoSeed = StereoAutoSeed,
        StereoAutoBlur = StereoAutoBlur, StereoAutoLevels = StereoAutoLevels, StereoAutoTemporal = StereoAutoTemporal,
        StereoEyeSeparation = StereoEyeSeparation, StereoFovDegrees = StereoFovDegrees,
        StereoConvergence = StereoConvergence, StereoMaxDisparity = StereoMaxDisparity,
        DofAperture = DofAperture, DofFocusDistance = DofFocusDistance, DofSamples = DofSamples,
        DofThinLens = DofThinLens,
        OidnDenoise = OidnDenoise, OidnQuality = OidnQuality,
        SceneTime = SceneTime, LightOrbitSpeed = LightOrbitSpeed,
        CausticsAnimSpeed = CausticsAnimSpeed,
        DebugHudFlags = DebugHudFlags,
        DebugAov = DebugAov,

        VolumeStepsFalloff = VolumeStepsFalloff,
        MaxBounces = MaxBounces, UseGgxSampling = UseGgxSampling,
        UseGpuPost = UseGpuPost, UseGpuRender = UseGpuRender,
        TriplanarKind = TriplanarKind, TriplanarScale = TriplanarScale,
        TriplanarStrength = TriplanarStrength, TriplanarTint = TriplanarTint,
    };

    /// <summary>Apply this preset to a fractal parameter set. Overwrites
    /// <see cref="FractalParameters.Lighting"/> wholesale; pair with a
    /// "Lock lighting" UI toggle in the host if the user wants to preserve
    /// their tuned-in lighting across theme changes.</summary>
    public void ApplyTo(FractalParameters parameters)
    {
        if (parameters is null) return;
        var fx = ToFx();
        parameters.Lighting = fx;
        // Wave 4.3 — kick HDRI preload so the next render frame hits a warm
        // cache instead of N pixel threads racing the file parse.
        if (!string.IsNullOrWhiteSpace(fx.EnvironmentName))
            FracturingFog.Rendering.Lighting.HdriProbe.Preload?.Invoke(fx.EnvironmentName);
    }
}
