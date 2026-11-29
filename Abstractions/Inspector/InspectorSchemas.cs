// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Inspector/InspectorSchemas.cs
//
// #2060 / #2061 — every Lighting & FX and Relief 3D setting described once:
// label, FractalParamsViewModel property, range, format, tooltip, section,
// Basic / Advanced, and the conditions that show or enable it. The inspector
// view builds its rows, search, reset-to-default and modified markers from
// these tables. Labels, ranges and tooltips were carried over from the old
// LightingFxDialog / Relief3DDialog XAML; sections follow the UI-redesign
// pack (Docs/Design/UI-Redesign-2026-11/02-...).

namespace FracturingFog.Inspector
{
    public static partial class InspectorSchemas
    {
        /// <summary>Lighting &amp; FX inspector (#2060).</summary>
        public static readonly InspectorSection[] LightingFx =
        {
            new InspectorSection("lights", "Lights", "Light", new InspectorRow[]
            {
                new InspectorRow(RowKind.Dial, "Direction", "Light1Theta", Prop2: "Light1Phi", DialDegrees: false, Min: -10, Max: 10, Min2: 0.01, Max2: 3.13, Tip: "Drag to aim the light: angle around the dial = azimuth (θ), distance from the centre = elevation (φ). The numbers below stay typeable.", Card: "Light 1"),
                new InspectorRow(RowKind.Slider, "Azimuth θ", "Light1Theta", Min: -180.0, Max: 180.0, Step: 1.0, Format: "0.#", Scale: 57.29577951308232, Unit: "°", Tip: "Direction around the scene. Drag the dial or type degrees.", Card: "Light 1"),
                new InspectorRow(RowKind.Slider, "Elevation φ", "Light1Phi", Min: 0.6, Max: 179.3, Step: 1.0, Format: "0.#", Scale: 57.29577951308232, Unit: "°", Tip: "Angle from straight overhead (0°) toward the horizon (90°) and below.", Card: "Light 1"),
                new InspectorRow(RowKind.Slider, "Intensity", "Light1Intensity", Min: 0.0, Max: 4.0, Card: "Light 1"),
                new InspectorRow(RowKind.Color, "Colour", "Light1Color", Tip: "Light colour (multiplies its intensity).", Card: "Light 1"),
                new InspectorRow(RowKind.Choice, "Type", "Light1Type", Items: "LightTypes", Card: "Light 1"),
                new InspectorRow(RowKind.Number, "Position X", "Light1PosX", Min: -100.0, Max: 100.0, Step: 0.1, Format: "F2", VisibleWhen: "Light1ShowPositional", Card: "Light 1"),
                new InspectorRow(RowKind.Number, "Position Y", "Light1PosY", Min: -100.0, Max: 100.0, Step: 0.1, Format: "F2", VisibleWhen: "Light1ShowPositional", Card: "Light 1"),
                new InspectorRow(RowKind.Number, "Position Z", "Light1PosZ", Min: -100.0, Max: 100.0, Step: 0.1, Format: "F2", VisibleWhen: "Light1ShowPositional", Card: "Light 1"),
                new InspectorRow(RowKind.Number, "Range", "Light1Range", Min: 0.0, Max: 100.0, Step: 0.1, Format: "F2", Tip: "Soft cutoff distance in world units. 0 = pure inverse-square (no range window).", VisibleWhen: "Light1ShowPositional", Card: "Light 1"),
                new InspectorRow(RowKind.Number, "Cone inner (°)", "Light1SpotInnerDeg", Min: 0.0, Max: 89.0, Step: 1.0, Format: "F1", Tip: "Full intensity inside this half-angle.", VisibleWhen: "Light1ShowSpot", Card: "Light 1"),
                new InspectorRow(RowKind.Number, "Cone outer (°)", "Light1SpotOuterDeg", Min: 0.0, Max: 90.0, Step: 1.0, Format: "F1", Tip: "Zero intensity beyond this half-angle. Inner→outer is the soft penumbra.", VisibleWhen: "Light1ShowSpot", Card: "Light 1"),
                new InspectorRow(RowKind.Number, "Area softness", "Light1Area", Unit: "°", Min: 0.0, Max: 90.0, Step: 0.5, Format: "F1", Tip: "Emitter angular radius. 0 = punctual/sharp shadow; larger softens the shadow penumbra (area light). Needs shadows on; forces the CPU relief trace.", Card: "Light 1"),
                new InspectorRow(RowKind.Toggle, "Colours the fog", "Light1FogsVolume", Tip: "Which lights contribute to the fog in-scatter. Unchecking a light removes it from the fog only — it still lights surfaces. Applies to both the per-pixel march and the froxel volume.", Card: "Light 1"),
                new InspectorRow(RowKind.Dial, "Direction", "Light2Theta", Prop2: "Light2Phi", DialDegrees: false, Min: -10, Max: 10, Min2: 0.01, Max2: 3.13, Tip: "Drag to aim the light: angle around the dial = azimuth (θ), distance from the centre = elevation (φ). The numbers below stay typeable.", Card: "Light 2"),
                new InspectorRow(RowKind.Slider, "Azimuth θ", "Light2Theta", Min: -180.0, Max: 180.0, Step: 1.0, Format: "0.#", Scale: 57.29577951308232, Unit: "°", Tip: "Direction around the scene. Drag the dial or type degrees.", Card: "Light 2"),
                new InspectorRow(RowKind.Slider, "Elevation φ", "Light2Phi", Min: 0.6, Max: 179.3, Step: 1.0, Format: "0.#", Scale: 57.29577951308232, Unit: "°", Tip: "Angle from straight overhead (0°) toward the horizon (90°) and below.", Card: "Light 2"),
                new InspectorRow(RowKind.Slider, "Intensity", "Light2Intensity", Min: 0.0, Max: 4.0, Tip: "0 = light off. Fill light. Default off so legacy single-light look stays unchanged.", Card: "Light 2"),
                new InspectorRow(RowKind.Color, "Colour", "Light2Color", Tip: "Light colour (multiplies its intensity).", Card: "Light 2"),
                new InspectorRow(RowKind.Choice, "Type", "Light2Type", Items: "LightTypes", Card: "Light 2"),
                new InspectorRow(RowKind.Number, "Position X", "Light2PosX", Min: -100.0, Max: 100.0, Step: 0.1, Format: "F2", VisibleWhen: "Light2ShowPositional", Card: "Light 2"),
                new InspectorRow(RowKind.Number, "Position Y", "Light2PosY", Min: -100.0, Max: 100.0, Step: 0.1, Format: "F2", VisibleWhen: "Light2ShowPositional", Card: "Light 2"),
                new InspectorRow(RowKind.Number, "Position Z", "Light2PosZ", Min: -100.0, Max: 100.0, Step: 0.1, Format: "F2", VisibleWhen: "Light2ShowPositional", Card: "Light 2"),
                new InspectorRow(RowKind.Number, "Range", "Light2Range", Min: 0.0, Max: 100.0, Step: 0.1, Format: "F2", Tip: "Soft cutoff distance in world units. 0 = pure inverse-square (no range window).", VisibleWhen: "Light2ShowPositional", Card: "Light 2"),
                new InspectorRow(RowKind.Number, "Cone inner (°)", "Light2SpotInnerDeg", Min: 0.0, Max: 89.0, Step: 1.0, Format: "F1", Tip: "Full intensity inside this half-angle.", VisibleWhen: "Light2ShowSpot", Card: "Light 2"),
                new InspectorRow(RowKind.Number, "Cone outer (°)", "Light2SpotOuterDeg", Min: 0.0, Max: 90.0, Step: 1.0, Format: "F1", Tip: "Zero intensity beyond this half-angle. Inner→outer is the soft penumbra.", VisibleWhen: "Light2ShowSpot", Card: "Light 2"),
                new InspectorRow(RowKind.Number, "Area softness", "Light2Area", Unit: "°", Min: 0.0, Max: 90.0, Step: 0.5, Format: "F1", Tip: "Emitter angular radius. 0 = punctual/sharp shadow; larger softens the shadow penumbra (area light). Needs shadows on; forces the CPU relief trace.", Card: "Light 2"),
                new InspectorRow(RowKind.Toggle, "Colours the fog", "Light2FogsVolume", Card: "Light 2"),
                new InspectorRow(RowKind.Dial, "Direction", "Light3Theta", Prop2: "Light3Phi", DialDegrees: false, Min: -10, Max: 10, Min2: 0.01, Max2: 3.13, Tip: "Drag to aim the light: angle around the dial = azimuth (θ), distance from the centre = elevation (φ). The numbers below stay typeable.", Card: "Light 3"),
                new InspectorRow(RowKind.Slider, "Azimuth θ", "Light3Theta", Min: -180.0, Max: 180.0, Step: 1.0, Format: "0.#", Scale: 57.29577951308232, Unit: "°", Tip: "Direction around the scene. Drag the dial or type degrees.", Card: "Light 3"),
                new InspectorRow(RowKind.Slider, "Elevation φ", "Light3Phi", Min: 0.6, Max: 179.3, Step: 1.0, Format: "0.#", Scale: 57.29577951308232, Unit: "°", Tip: "Angle from straight overhead (0°) toward the horizon (90°) and below.", Card: "Light 3"),
                new InspectorRow(RowKind.Slider, "Intensity", "Light3Intensity", Min: 0.0, Max: 4.0, Tip: "0 = light off. Rim/back light.", Card: "Light 3"),
                new InspectorRow(RowKind.Color, "Colour", "Light3Color", Tip: "Light colour (multiplies its intensity).", Card: "Light 3"),
                new InspectorRow(RowKind.Choice, "Type", "Light3Type", Items: "LightTypes", Card: "Light 3"),
                new InspectorRow(RowKind.Number, "Position X", "Light3PosX", Min: -100.0, Max: 100.0, Step: 0.1, Format: "F2", VisibleWhen: "Light3ShowPositional", Card: "Light 3"),
                new InspectorRow(RowKind.Number, "Position Y", "Light3PosY", Min: -100.0, Max: 100.0, Step: 0.1, Format: "F2", VisibleWhen: "Light3ShowPositional", Card: "Light 3"),
                new InspectorRow(RowKind.Number, "Position Z", "Light3PosZ", Min: -100.0, Max: 100.0, Step: 0.1, Format: "F2", VisibleWhen: "Light3ShowPositional", Card: "Light 3"),
                new InspectorRow(RowKind.Number, "Range", "Light3Range", Min: 0.0, Max: 100.0, Step: 0.1, Format: "F2", Tip: "Soft cutoff distance in world units. 0 = pure inverse-square (no range window).", VisibleWhen: "Light3ShowPositional", Card: "Light 3"),
                new InspectorRow(RowKind.Number, "Cone inner (°)", "Light3SpotInnerDeg", Min: 0.0, Max: 89.0, Step: 1.0, Format: "F1", Tip: "Full intensity inside this half-angle.", VisibleWhen: "Light3ShowSpot", Card: "Light 3"),
                new InspectorRow(RowKind.Number, "Cone outer (°)", "Light3SpotOuterDeg", Min: 0.0, Max: 90.0, Step: 1.0, Format: "F1", Tip: "Zero intensity beyond this half-angle. Inner→outer is the soft penumbra.", VisibleWhen: "Light3ShowSpot", Card: "Light 3"),
                new InspectorRow(RowKind.Number, "Area softness", "Light3Area", Unit: "°", Min: 0.0, Max: 90.0, Step: 0.5, Format: "F1", Tip: "Emitter angular radius. 0 = punctual/sharp shadow; larger softens the shadow penumbra (area light). Needs shadows on; forces the CPU relief trace.", Card: "Light 3"),
                new InspectorRow(RowKind.Toggle, "Colours the fog", "Light3FogsVolume", Card: "Light 3"),
                new InspectorRow(RowKind.Command, "▶ Orbit lights", "ToggleLightOrbitCommand", Strip: "Animate", LabelProp: "LightOrbitToggleLabel"),
                new InspectorRow(RowKind.Number, "speed", "LightOrbitSpeed", Strip: "Animate", Min: -10.0, Max: 10.0, Step: 0.05, Format: "F3", Tip: "Animates L1 around world Y. 0 = static. Start/Stop pauses without losing the rate."),
                new InspectorRow(RowKind.Command, "▶ Caustics", "ToggleCausticsCommand", Strip: "Animate", LabelProp: "CausticsToggleLabel"),
                new InspectorRow(RowKind.Number, "speed", "CausticsAnimSpeed", Strip: "Animate", Min: -10.0, Max: 10.0, Step: 0.05, Format: "F3", Tip: "Caustic-pattern phase rate. 0 = static. Start/Stop pauses without losing the rate."),
                new InspectorRow(RowKind.Slider, "Ambient", "AmbientStrength", Min: 0.0, Max: 1.0, Tip: "Flat floor brightness. Legacy 0.15. Higher = brighter shadows / less contrast."),
            }, Note: "3 lights, one card each", CardSubtitles: new System.Collections.Generic.Dictionary<string, string> { ["Light 1"] = "Light1Type", ["Light 2"] = "Light2Type", ["Light 3"] = "Light3Type" }, CardColors: new System.Collections.Generic.Dictionary<string, string> { ["Light 1"] = "#FFD27A", ["Light 2"] = "#7FB8FF", ["Light 3"] = "#FF9EC4" }),
            new InspectorSection("shadows", "Shadows & AO", "Light", new InspectorRow[]
            {
                new InspectorRow(RowKind.Slider, "Shadow steps", "ShadowSteps", Min: 0.0, Max: 64.0, Tip: "Soft-shadow DE-march count per light. 0 = no shadows. 24–32 typical."),
                new InspectorRow(RowKind.Slider, "Shadow softness k", "ShadowSoftK", Min: 0.0, Max: 64.0, Tip: "IQ soft-shadow sharpness. Higher = harder edge. 0 = pure hard shadow."),
                new InspectorRow(RowKind.Slider, "DE-AO samples", "AoSamples", Min: 0.0, Max: 16.0, Tip: "DE-cone AO (micro-crease detail). 0 = off. 4–8 typical; each sample = one DE eval."),
                new InspectorRow(RowKind.Slider, "DE-AO strength", "AoStrength", Min: 0.0, Max: 1.0),
                new InspectorRow(RowKind.Slider, "SSAO samples", "SsaoSamples", Min: 0.0, Max: 64.0, Tip: "Screen-space AO (macro neighbor occlusion). Hemisphere sample count. 0 = off. 8–16 typical.", Advanced: true),
                new InspectorRow(RowKind.Slider, "SSAO radius", "SsaoRadius", Min: 0.001, Max: 4.0, Tip: "Hemisphere radius in world units. Smaller = crevice detail; larger = soft global shadow.", Advanced: true),
                new InspectorRow(RowKind.Slider, "SSAO strength", "SsaoStrength", Min: 0.0, Max: 1.0),
            }),
            new InspectorSection("material", "Material", "Surface", new InspectorRow[]
            {
                new InspectorRow(RowKind.Slider, "Roughness", "Roughness", Min: 0.0, Max: 1.0, Tip: "GGX roughness. 0 = mirror, 1 = lambert. With GGX sampling on it also frosts glass (Transmission > 0): rougher = more scattered see-through."),
                new InspectorRow(RowKind.Slider, "Metallic", "Metallic", Min: 0.0, Max: 1.0, Tip: "0 = dielectric (white spec), 1 = metal (albedo-tinted, no diffuse)."),
                new InspectorRow(RowKind.Slider, "Specular", "SpecularStrength", Min: 0.0, Max: 4.0),
                new InspectorRow(RowKind.Slider, "Sub-surface", "SubSurfaceStrength", Min: 0.0, Max: 1.0, Tip: "Translucency. Back-lit lobe via dot(-L,V) * exp(-distInside * k)."),
                new InspectorRow(RowKind.Slider, "Transmission", "Transmission", Min: 0.0, Max: 1.0, Tip: "Glass transparency. 0 = opaque; 1 = fully see-through (refracts the environment). Forces the CPU relief trace when > 0. Tip: turn on GGX sampling (Reflections) with a rough surface to FROST the glass — the transmitted view scatters (noisy; pair with the denoise)."),
                new InspectorRow(RowKind.Slider, "IOR", "Ior", Min: 1.0, Max: 3.0, Tip: "Index of refraction. 1.5 = glass, 1.33 = water, 2.4 = diamond. Bends the refracted background."),
                new InspectorRow(RowKind.Slider, "Absorption distance", "AbsorptionDistance", Min: 0.01, Max: 10.0, Tip: "Beer-Lambert reference distance for the glass tint (Absorption color). Smaller = stronger tint."),
                new InspectorRow(RowKind.Color, "Absorption colour", "AbsorptionColorHex", Tip: "Glass tint as it thickens (Beer-Lambert). Hex #AARRGGBB (or #RRGGBB). White = clear glass; e.g. #FF66CCFF = pale blue. The transmitted colour is what SURVIVES one absorption distance, so the tint the glass shows is the inverse.", EnabledWhen: "GlassEnabled"),
                new InspectorRow(RowKind.Toggle, "March through the solid", "RefractInternalMarch", Tip: "Full two-surface glass: march through the solid to the back surface so the tint (Absorption) builds over the REAL thickness — thick parts go darker / more saturated — and the see-through view is refracted a second time on exit. Off = the cheap single-interface approximation (a fixed one-unit slab). Only used when Transmission > 0; forces the CPU trace.", Advanced: true, EnabledWhen: "GlassEnabled"),
                new InspectorRow(RowKind.Slider, "Internal bounces", "RefractInternalBounces", Min: 1.0, Max: 6.0, Tip: "Internal-reflection bounces for the full internal march. 1 = single front-to-back attempt (a back-face total-internal-reflection keeps the internal direction). Higher lets a ray that can't leave the back surface reflect inside and seek another exit — brighter, more faceted glass (e.g. gem-like caustic corners), at extra cost. Range 1-6. Only used with Internal march on.", Advanced: true),
            }),
            new InspectorSection("triplanar", "Triplanar", "Surface", new InspectorRow[]
            {
                new InspectorRow(RowKind.Choice, "Pattern", "TriplanarKind", Items: "TriplanarKinds", Tip: "World-space projected pattern blended with the calculator's albedo. None = off."),
                new InspectorRow(RowKind.Number, "Scale", "TriplanarScale", Min: 0.01, Max: 100.0, Step: 0.1, Format: "F2", Tip: "Pattern frequency. Higher = finer detail."),
                new InspectorRow(RowKind.Slider, "Strength", "TriplanarStrength", Min: 0.0, Max: 1.0, Tip: "Blend weight against base albedo. 0 = bypass, 1 = full pattern."),
                new InspectorRow(RowKind.Color, "Tint", "TriplanarTintHex", Tip: "AARRGGBB tint hex multiplied with the pattern. FFFFFFFF = no tint. Examples: FFFFCC00 = colorblind-safe yellow."),
            }),
            new InspectorSection("sky", "Sky & Environment", "Atmosphere", new InspectorRow[]
            {
                new InspectorRow(RowKind.Choice, "Sky mode", "SkyMode", Items: "SkyModes"),
                new InspectorRow(RowKind.Text, "HDRI preset / file", "EnvironmentName", Tip: "Built-in preset name (Studio/Sunset/Overcast/Void) OR absolute path to a .hdr / .pic / .exr file. Browse… picks a file."),
                new InspectorRow(RowKind.Action, "Browse HDRI…", "OnBrowseHdriClick", Tip: "Pick a .hdr / .pic / .exr file. Eagerly loads + caches so missing files surface a status message immediately."),
                new InspectorRow(RowKind.Slider, "IBL strength", "IblStrength", Min: 0.0, Max: 1.0),
                new InspectorRow(RowKind.Toggle, "Show backdrop", "ShowSkyBackdrop", Tip: "On: HDRI / gradient sky renders behind the fractal. Off: ray-miss pixels stay at the colormap's InSetColor — IBL still contributes to surface lighting but the photographic backdrop is hidden."),
            }),
            new InspectorSection("fog", "Fog & Volumetrics", "Atmosphere", new InspectorRow[]
            {
                new InspectorRow(RowKind.Choice, "Volumetric preset", "SelectedVolumetricPreset", Items: "VolumetricPresetNames", Tip: "Curated fog / god-ray / cloud starting points, applied over the current lighting — then tune the Fog / Volumetric sliders below. '—' = no change. A region save snapshots whatever you land on."),
                new InspectorRow(RowKind.Number, "Fog density", "FogDensity", Min: 0.0, Max: 2.0, Step: 0.005, Format: "F4", Tip: "Beer–Lambert exponential. 0 = no fog. Scales by ray distance."),
                new InspectorRow(RowKind.Slider, "Height falloff", "FogHeightFalloff", Min: 0.0, Max: 4.0, Tip: "Density scaled by exp(-coef * y). 0 = uniform; higher = fog hugs ground."),
                new InspectorRow(RowKind.Color, "Fog colour", "FogColorHex", Tip: "Medium / scattering-albedo tint in AARRGGBB hex, independent of the light colors. FFFFFFFF = no tint (white). Examples: FFFFCC00 = amber haze, FF66CCFF = teal mist."),
                new InspectorRow(RowKind.Toggle, "Fog the background", "FogBackground", Tip: "Also fog the empty space around a 3D fractal, as if its rays travelled the depth set here, so the object sits in lit haze instead of a black void. Uses Fog density, the sky gradient and the fog colour. 3D fractals only."),
                new InspectorRow(RowKind.Slider, "Background depth", "FogBackgroundDistance", Min: 0.5, Max: 40.0),
                new InspectorRow(RowKind.Note, "Fog is a uniform glow — raise Shadow steps (Shadows & AO) above 0 for god-ray shafts.", null, VisibleWhen: "ShowVolumeShaftHint", Highlight: true),
                new InspectorRow(RowKind.Slider, "Volume steps", "VolumeSteps", Min: 0.0, Max: 64.0, Tip: "In-scatter raymarch step count (light shafts). 0 = exp fog only. Cost = steps × shadow per sample. NOTE: god-ray SHAFTS also need Shadow steps > 0 (Shadow expander) plus a directional key light with terrain to occlude it. With Shadow steps = 0 the fog is a uniform glow, not shafts."),
                new InspectorRow(RowKind.Slider, "Anisotropy", "VolumeAnisotropy", Min: -1.0, Max: 1.0, Tip: "Henyey-Greenstein phase [-1..1]. 0 = isotropic (even glow). >0 = forward god-ray halo toward the light; <0 = back-scatter halo away from it."),
                new InspectorRow(RowKind.Slider, "Palette map", "VolumePaletteStrength", Min: 0.0, Max: 1.0, Tip: "Slice D — cross-fade the fog in-scatter toward the active 3D color theme's gradient, keyed by fog optical depth. 0 = off (physically-based fog); 1 = full theme palette. Stylised / non-PBR; the fog picks up the same palette as the fractal surface."),
                new InspectorRow(RowKind.Slider, "Volume noise", "VolumeNoiseAmount", Min: 0.0, Max: 1.0, Tip: "FBM cloud modulation [0,1]. 0 = uniform medium; 1 = cloud-like."),
                new InspectorRow(RowKind.Number, "Noise scale", "VolumeNoiseScale", Min: 0.01, Max: 100.0, Step: 0.1, Format: "F2", Tip: "FBM frequency. Higher = finer cloud detail. Default 1.0."),
                new InspectorRow(RowKind.Number, "Noise speed", "VolumeNoiseSpeed", Min: -10.0, Max: 10.0, Step: 0.05, Format: "F3", Tip: "Cloud drift along (1, 0.3, 0.7). 0 = static. Start/Stop pauses without losing the rate."),
                new InspectorRow(RowKind.Command, "Noise drift", "ToggleVolumeNoiseCommand", LabelProp: "VolumeNoiseToggleLabel"),
                new InspectorRow(RowKind.Slider, "Noise octaves", "VolumeNoiseOctaves", Min: 1.0, Max: 6.0, Tip: "FBM octaves [1..6]. More = finer cloud detail. Default 3 matches Phase 22.", Advanced: true),
                new InspectorRow(RowKind.Slider, "Self-shadow", "VolumeSelfShadow", Min: 0.0, Max: 4.0, Tip: "Cloud self-shadow strength [0..4]. 0 = off. Produces god-ray banding inside dense clouds.", Advanced: true),
                new InspectorRow(RowKind.Slider, "Self-shadow steps", "VolumeSelfShadowSteps", Min: 0.0, Max: 16.0, Tip: "FBM samples per volume step along light direction [0..16]. Higher = smoother, costlier.", Advanced: true),
                new InspectorRow(RowKind.Toggle, "Froxel volumetrics (3D)", "Froxel3D", Tip: "Fill the scene with a camera-frustum fog volume composited by depth — haze around the object too, lit by the lights with their colour and phase. Replaces the per-surface fog / volume steps / background fog. Needs Fog density > 0. Uses the CPU trace.", VisibleWhen: "Stage2PostFxApplies"),
                new InspectorRow(RowKind.Choice, "Froxel quality", "Froxel3DQuality", Items: "Froxel3DQualities", Tip: "Froxel grid: Low (16x16x32), Balanced (24x24x48), High (32x32x96).", VisibleWhen: "Stage2PostFxApplies"),
                new InspectorRow(RowKind.Slider, "Froxel shadow steps (shafts)", "Froxel3DShadowSteps", Min: 0.0, Max: 64.0, Tip: "Shadow the fog by the fractal so light shafts form around it: distance-estimator steps per froxel per light. 0 = uniform haze; 16–32 typical. Cost grows with steps × lights; UserBulb (numerical distance estimate) adds seconds per frame.", Advanced: true, VisibleWhen: "Stage2PostFxApplies"),
            }),
            new InspectorSection("tonemap", "Tone map & exposure", "Camera", new InspectorRow[]
            {
                new InspectorRow(RowKind.Choice, "Tone map", "ToneMap", Items: "ToneMapOperators"),
                new InspectorRow(RowKind.Number, "Exposure", "Exposure", Min: 0.0625, Max: 16.0, Step: 0.05, Format: "F2"),
                new InspectorRow(RowKind.Slider, "Bloom threshold", "BloomThreshold", Min: 0.0, Max: 20.0),
                new InspectorRow(RowKind.Slider, "Bloom strength", "BloomStrength", Min: 0.0, Max: 1.0),
            }),
            new InspectorSection("lens", "Lens", "Camera", new InspectorRow[]
            {
                new InspectorRow(RowKind.Slider, "Chromatic aberration", "ChromaticAberration", Min: 0.0, Max: 16.0, Tip: "Radial RGB channel offset (pixels). 0 = off.", EnabledWhen: "ReliefStage2Applies"),
                new InspectorRow(RowKind.Slider, "Lens distortion", "LensDistortion", Min: -0.5, Max: 0.5, Tip: "Barrel (positive) / pincushion (negative). 0 = none.", EnabledWhen: "ReliefStage2Applies"),
                new InspectorRow(RowKind.Slider, "Vignette", "Vignette", Min: 0.0, Max: 1.0, Tip: "Corner falloff [0..1]. 0 = uniform. Applied after lens warp.", EnabledWhen: "ReliefStage2Applies"),
                new InspectorRow(RowKind.Number, "Tangential p1", "LensTangentialX", Min: -0.1, Max: 0.1, Step: 0.005, Format: "F4", Tip: "Brown decentring p1 (X coefficient). Simulates lens shift.", Advanced: true, EnabledWhen: "ReliefStage2Applies"),
                new InspectorRow(RowKind.Number, "Tangential p2", "LensTangentialY", Min: -0.1, Max: 0.1, Step: 0.005, Format: "F4", Tip: "Brown decentring p2 (Y coefficient). Simulates lens shift.", Advanced: true, EnabledWhen: "ReliefStage2Applies"),
                new InspectorRow(RowKind.Slider, "Anamorphic squeeze", "AnamorphicSqueeze", Min: 0.25, Max: 4.0, Tip: "Vertical-to-horizontal aspect ratio [0.25..4]. 1 = isotropic. >1 = scope/wide look.", Advanced: true, EnabledWhen: "ReliefStage2Applies"),
            }),
            new InspectorSection("dof", "Depth of field", "Camera", new InspectorRow[]
            {
                new InspectorRow(RowKind.Slider, "Aperture", "DofAperture", Min: 0.0, Max: 0.5, Tip: "Hex bokeh radius (world units). 0 = pinhole. 3D-fractal only — Relief 3D has its own DoF on the Relief 3D dialog (aperture / focus)."),
                new InspectorRow(RowKind.Number, "Focus distance", "DofFocusDistance", Min: 0.1, Max: 100.0, Step: 0.1, Format: "F2", EnabledWhen: "Stage2PostFxApplies"),
                new InspectorRow(RowKind.Slider, "Samples", "DofSamples", Min: 1.0, Max: 32.0, Advanced: true),
                new InspectorRow(RowKind.Toggle, "Physically-based lens", "DofThinLens", Tip: "Physically-based depth of field for the 3D-fractal raymarch camera: averages 'DoF samples' primary rays across the aperture disc, re-aimed through the focal point, so occluded geometry and silhouettes blur correctly (real bokeh) — instead of the screen-space depth gather. Uses the same aperture / focus / samples above. Off keeps the screen-space blur; aperture 0 is pinhole either way. (SSAO / edge-ink are bypassed while thin-lens is on.)", Advanced: true, EnabledWhen: "Stage2PostFxApplies"),
            }),
            new InspectorSection("reflections", "Reflections", "Effects", new InspectorRow[]
            {
                new InspectorRow(RowKind.Slider, "Reflection", "ReflectionStrength", Min: 0.0, Max: 1.0, Tip: "N-bounce DE-march along reflect(V,N). 0 = off."),
                new InspectorRow(RowKind.Slider, "Reflection steps", "ReflectionSteps", Min: 0.0, Max: 64.0, Advanced: true),
                new InspectorRow(RowKind.Slider, "Bounces", "MaxBounces", Min: 1.0, Max: 6.0, Tip: "Recursive reflection chain depth (Phase 16b). 1 = single bounce (legacy). Up to 6 for chrome / hall-of-mirrors. Linear cost per bounce."),
            }),
            new InspectorSection("edges", "Edges", "Effects", new InspectorRow[]
            {
                new InspectorRow(RowKind.Slider, "Edge contour", "EdgeStrength", Min: 0.0, Max: 1.0, Tip: "Sobel-on-normal ink overlay. 0 = off."),
                new InspectorRow(RowKind.Slider, "Edge threshold", "EdgeThreshold", Min: 0.0, Max: 2.83, Tip: "Sobel magnitude below which no ink is drawn (0..2.83). Default 0.4."),
                new InspectorRow(RowKind.Choice, "Edge kernel", "EdgeKernel", Items: "EdgeKernels", Tip: "Sobel = fast, isotropic-ish. FreiChen = 9-tap edge subspace, more uniform on diagonals.", Advanced: true, EnabledWhen: "ReliefStage2Applies"),
                new InspectorRow(RowKind.Color, "Edge colour", "EdgeColorHex", Tip: "Ink color in AARRGGBB hex (FF000000 = opaque black, FFFFCC00 = colorblind-safe yellow).", EnabledWhen: "ReliefStage2Applies"),
            }),
            new InspectorSection("stereo", "Stereo", "Effects", new InspectorRow[]
            {
                new InspectorRow(RowKind.Status, "Stereo hint", "StereoHint", VisibleWhen: "HasStereoHint", Highlight: true),
                new InspectorRow(RowKind.Choice, "Stereo mode", "StereoMode", Items: "StereoModes", Tip: "Off = mono. Fake = single render + depth-parallax warp (cheap). True = two real per-eye renders (3D fractals only — 2x cost, real parallax on close objects). On Relief 3D both Fake and True use the depth-parallax warp (Relief has one oblique camera, no per-eye render). Autostereogram = a single Magic-Eye image (settings below); the side-by-side settings above do not apply to it.", EnabledWhen: "ReliefStage2Applies"),
                new InspectorRow(RowKind.Choice, "Layout", "StereoLayout", Items: "StereoLayouts", Tip: "FullSbs = each eye full width (2W x H); the live window letterboxes it so each eye keeps its proportions. HalfSbs = each eye squeezed to W/2 (W x H, anamorphic) — mono dimensions, smaller files; the 3D TV / VR player un-squeezes per eye. In a VR player pick the matching projection (SBS / Half SBS). Used only when Stereo mode is on.", VisibleWhen: "!IsAutostereo", EnabledWhen: "ReliefStage2Applies"),
                new InspectorRow(RowKind.Number, "Eye separation", "StereoEyeSeparation", Min: 0.0, Max: 0.25, Step: 0.005, Format: "F4", Tip: "Side-by-side stereo IPD in world units. 0 = mono. Doubles output width.", VisibleWhen: "!IsAutostereo", EnabledWhen: "ReliefStage2Applies"),
                new InspectorRow(RowKind.Slider, "FOV (°)", "StereoFovDegrees", Min: 20.0, Max: 120.0, Tip: "Per-eye horizontal field-of-view in degrees. Default 60°. Used only when eye-sep > 0.", VisibleWhen: "!IsAutostereo"),
                new InspectorRow(RowKind.Slider, "Convergence", "StereoConvergence", Min: -0.2, Max: 0.2, Tip: "Zero-parallax plane via horizontal image translation, as a fraction of eye width. 0 = parallel eyes: the whole scene floats in front of the screen. Positive = push the scene back so the subject sits at the screen plane (nearer detail in front, the rest behind). Typical 0.02 to 0.08.", VisibleWhen: "!IsAutostereo"),
                new InspectorRow(RowKind.Slider, "Max disparity", "StereoMaxDisparity", Min: 0.0, Max: 0.15, Tip: "Parallax comfort guard — largest on-screen eye-to-eye disparity, as a fraction of width. Caps the Fake-warp shift so near hits stay fusable (no divergence / eye strain). Default 0.03 (1/30 rule). 0 = off.", Advanced: true, VisibleWhen: "!IsAutostereo"),
                new InspectorRow(RowKind.Toggle, "Swap eyes (cross-view)", "StereoSwapEyes", Tip: "Off = parallel layout (left eye on the left): VR players and wall-eyed free-viewing. On = cross-view (right eye on the left): free-view cross-eyed on a monitor at any size.", VisibleWhen: "!IsAutostereo", EnabledWhen: "ReliefStage2Applies"),
                new InspectorRow(RowKind.Choice, "Pattern", "StereoAutoPattern", Items: "StereoAutoPatterns", Tip: "RandomDots = black and white dots (highest contrast, easiest to see). ThemeDots = dots in colours taken from the render. FractalTexture = a strip of the render tiled as the pattern (Magic-Eye look).", VisibleWhen: "IsAutostereo"),
                new InspectorRow(RowKind.Slider, "Eye separation", "StereoAutoEyeSep", Min: 0.03, Max: 0.4, Tip: "As a fraction of the image width; the background repeats every half of it. About 0.12 suits a screen viewed at arm's length.", VisibleWhen: "IsAutostereo"),
                new InspectorRow(RowKind.Slider, "Depth amount", "StereoAutoDepthOfField", Min: 0.05, Max: 0.75, Tip: "Depth of field: how much of the viewing distance the depth spans. More = deeper, but harder to fuse. Default 0.33.", VisibleWhen: "IsAutostereo"),
                new InspectorRow(RowKind.Slider, "Depth smoothing", "StereoAutoBlur", Min: 0.0, Max: 16.0, Tip: "Blur radius (pixels) on the depth. Fractal surfaces are rough; smoothing makes the picture much easier to see. 0 = off.", Advanced: true, VisibleWhen: "IsAutostereo"),
                new InspectorRow(RowKind.Slider, "Depth levels", "StereoAutoLevels", Min: 0.0, Max: 16.0, Tip: "Step the depth into this many layers (0 = continuous). A few layers fuse more easily.", Advanced: true, VisibleWhen: "IsAutostereo"),
                new InspectorRow(RowKind.Toggle, "Cross-eyed", "StereoAutoCrossEyed", Tip: "Off = wall-eyed (look through the screen). On = cross-eyed (cross your eyes in front of the screen).", VisibleWhen: "IsAutostereo"),
                new InspectorRow(RowKind.Toggle, "Show guide dots", "StereoAutoGuideDots", Tip: "Two dots near the top. Relax your eyes until they become three; the picture then comes into focus.", VisibleWhen: "IsAutostereo"),
                new InspectorRow(RowKind.Number, "Dot seed", "StereoAutoSeed", Min: 0.0, Max: 999999.0, Step: 1.0, Format: "0", Tip: "Change for a different random-dot pattern. Same seed and view = same image.", Advanced: true, VisibleWhen: "IsAutostereo"),
                new InspectorRow(RowKind.Slider, "Video smoothing", "StereoAutoTemporal", Min: 0.0, Max: 0.9, Tip: "In a video or slideshow, how much of the previous frames' depth each frame keeps. Higher = steadier (less shimmer), slightly laggier. 0 = each frame stands alone. Stills are unaffected.", Advanced: true, VisibleWhen: "IsAutostereo"),
            }),
            new InspectorSection("moire", "Coprime moiré", "Effects", new InspectorRow[]
            {
                new InspectorRow(RowKind.Slider, "Moiré strength", "MoireStrength", Min: 0.0, Max: 1.0, Tip: "Lights the lattice points (i, j) with gcd(|i|, |j|) = 1 (the visible lattice points) and blends that mask over the frame. The fine moiré is aliasing between the pattern and the pixel grid. Anchor (below) sets whether it stays put on the screen or moves with the fractal. 0 = off."),
                new InspectorRow(RowKind.Slider, "Cell size (px)", "MoireCellSize", Min: 0.25, Max: 16.0, Tip: "Lattice spacing in pixels. Fractional values beat against the pixel grid and change the moiré most."),
                new InspectorRow(RowKind.Slider, "Rotation (°)", "MoireRotation", Min: -180.0, Max: 180.0, Tip: "Rotates the lattice against the pixel grid."),
                new InspectorRow(RowKind.Slider, "Aspect (y/x)", "MoireAspect", Min: 0.25, Max: 4.0, Tip: "Vertical / horizontal spacing ratio. Values other than 1 give directional moiré."),
                new InspectorRow(RowKind.Choice, "Condition", "MoireCondition", Items: "MoireConditions", Tip: "Which lattice points light, by g = gcd(|i|, |j|): Coprime (g = 1), GcdEquals (g = K), GcdAtMost (1 ≤ g ≤ K), GcdIntensity (brightness 1/g, a smooth version)."),
                new InspectorRow(RowKind.Number, "K", "MoireConditionK", Min: 1.0, Max: 64.0, Step: 1.0, Format: "F0", Tip: "The gcd value for GcdEquals / GcdAtMost.", Advanced: true),
                new InspectorRow(RowKind.Choice, "Blend", "MoireBlend", Items: "MoireBlends", Tip: "Multiply darkens unlit points, Screen lightens lit ones, Overlay adds contrast."),
                new InspectorRow(RowKind.Toggle, "Invert", "MoireInvert"),
                new InspectorRow(RowKind.Number, "Offset X (px)", "MoireOffsetX", Min: -4096.0, Max: 4096.0, Step: 0.25, Format: "F2", Tip: "Moves the lattice origin from the frame centre.", Advanced: true),
                new InspectorRow(RowKind.Number, "Offset Y (px)", "MoireOffsetY", Min: -4096.0, Max: 4096.0, Step: 0.25, Format: "F2", Advanced: true),
                new InspectorRow(RowKind.Slider, "Samples", "MoireSamples", Min: 1.0, Max: 4.0, Tip: "Subsamples per axis. 1 = raw aliasing (strongest moiré); higher values average the pattern and fade the moiré.", Advanced: true),
                new InspectorRow(RowKind.Choice, "Anchor", "MoireAnchor", Items: "MoireAnchors", Tip: "Screen = the pattern stays put on the screen (default). Pan = it moves with the fractal when you pan; zooming reshuffles it. Zoom = it moves and grows with the fractal, re-fining at each doubling of zoom with a cross-fade (no jump). Pan and Zoom hold to about 1e12 zoom; deeper the lattice jitters. Offset is in lattice pixels for these.", Advanced: true),
            }),
            new InspectorSection("denoise", "Denoise (Intel OIDN)", "Output", new InspectorRow[]
            {
                new InspectorRow(RowKind.Toggle, "Intel Open Image Denoise", "OidnDenoise", Tip: "Run Intel Open Image Denoise (a learned denoiser) over the finished 3D or relief-raymarch frame. It changes only what it recognises as sample noise (grain, speckle, jagged low-sample edges), so an already-clean view — for example a relief raymarch at supersample 2 — looks the same with it on. It works best on sample noise — thin-lens depth of field with few lens samples comes out close to many — and smooths low-sample edges. It also reads fine, high-contrast fractal colour detail as noise and softens it, so compare with it off. Replaces the relief A-Trous denoise (its Denoise passes are greyed out while this is on). Needs the OIDN runtime: Control Center → Advanced → Denoiser (Intel OIDN)…; without it frames render as with this off. Not applied to low-res drag previews. A 1080p frame takes about a second on the CPU, so the live view shows the frame at once and swaps the denoised one in when it is ready (saves wait for it); batch and export always denoise before writing."),
            }, SwitchProp: "OidnDenoise"),
            new InspectorSection("debug", "Debug HUD", "Output", new InspectorRow[]
            {
                new InspectorRow(RowKind.Choice, "View (AOV)", "DebugAov", Items: "AovViews", Tip: "Isolate a render buffer instead of the beauty pass: Normals, Depth, StepCount (raymarch cost heat), AmbientOcclusion, Diffuse, Specular, Shadow. Beauty = normal output. CPU raymarchers + Relief 3D (forces the CPU path); sky pixels keep the background."),
                new InspectorRow(RowKind.Toggle, "Light-direction compass", "DebugHudCompass", Tip: "Top-right compass showing L1/L2/L3 azimuth + elevation. Pure visual, no text."),
                new InspectorRow(RowKind.Toggle, "Parameter bars", "DebugHudBars", Tip: "Bottom-left bars: Ambient / AO / Fog / Reflection / Caustics."),
                new InspectorRow(RowKind.Toggle, "Scene-time clock", "DebugHudClock", Tip: "Top-left rotating dial that visualises SceneTime advance."),
                new InspectorRow(RowKind.Toggle, "Composition guides", "DebugHudGuides", Tip: "Rule-of-thirds grid + center cross + title-safe frame. Framing aid for stills / posters."),
                new InspectorRow(RowKind.Toggle, "Clipping zebra", "DebugHudZebra", Tip: "Diagonal stripes on blown highlights (yellow) and crushed shadows (blue) — a quick over/under-exposure check for the tone-map / exposure / bloom knobs."),
                new InspectorRow(RowKind.Toggle, "Light gauge + shaft readiness", "DebugHudLightGauge", Tip: "Bottom-right: side-on elevation of each light (overhead=top, horizon=middle). The lamp turns yellow when the key light is raking AND fog + volume steps + shadow steps are on — i.e. god-ray shafts will actually render (not a flat glow)."),
                new InspectorRow(RowKind.Toggle, "Lookdev reference balls", "DebugHudReferenceBalls", Tip: "Left edge: an 18%-grey matte ball and a chrome ball, lit by your current lights + IBL/sky. Read light direction, colour and reflections at a glance (the classic lookdev reference spheres)."),
                new InspectorRow(RowKind.Toggle, "Exposure false-colour", "DebugHudFalseColor", Tip: "Full-frame exposure zones: blue = crushed shadows, cyan/grey = midtones (grey band ≈ 18%), yellow = near clip, white = blown. Colorblind-safe (blue↔yellow, no red/green)."),
                new InspectorRow(RowKind.Toggle, "Luma histogram", "DebugHudHistogram", Tip: "Bottom-center luma distribution (log-scaled). Yellow edge bars flag energy piled at pure black / pure white (clipping)."),
                new InspectorRow(RowKind.Toggle, "Numeric telemetry", "DebugHudTelemetry", Tip: "Top-left text panel: resolution, active-light count, fog optical depth, supersample, active AOV view, and frame-time/FPS. Uses a bitmap font baked into the frame, so it survives PNG / video export (unlike the on-screen perf HUD)."),
            }),
        };

        /// <summary>Relief 3D inspector (#2061).</summary>
        public static readonly InspectorSection[] Relief3D =
        {
            new InspectorSection("relief", "Relief & light", "Surface", new InspectorRow[]
            {
                new InspectorRow(RowKind.Dial, "Light direction", "Relief2DLightAzimuthDeg", Prop2: "Relief2DLightElevationDeg", DialDegrees: true, Min: 0, Max: 360, Min2: 1, Max2: 89, Tip: "Drag to aim the relief light: angle around the dial = azimuth, distance from the rim = elevation."),
                new InspectorRow(RowKind.Number, "Light azimuth", "Relief2DLightAzimuthDeg", Min: 0.0, Max: 360.0, Step: 5.0, Format: "F0", Tip: "Compass direction of the light. 0 = right, 90 = up.", Unit: "°"),
                new InspectorRow(RowKind.Number, "Light elevation", "Relief2DLightElevationDeg", Min: 1.0, Max: 89.0, Step: 1.0, Format: "F0", Tip: "Light height above the plane. Lower = longer, more dramatic cast shadows.", Unit: "°"),
                new InspectorRow(RowKind.Number, "Height scale", "Relief2DHeightScale", Min: 0.0, Max: 6.0, Step: 0.1, Format: "F1", Tip: "Vertical exaggeration. Higher = deeper carving and longer shadows."),
                new InspectorRow(RowKind.Slider, "Relief strength", "Relief2DStrength", Min: 0.0, Max: 1.0, Tip: "Blend of relief lighting vs the flat themed colour. 1 = full relief."),
                new InspectorRow(RowKind.Slider, "Shadow strength", "Relief2DShadowStrength", Min: 0.0, Max: 1.0, Tip: "How dark cast shadows go. 0 = no shadows; 1 = fully black."),
                new InspectorRow(RowKind.Toggle, "Absolute height (shade whole surface)", "Relief2DAbsolute", Tip: "Shade the entire surface by its orientation to the light instead of only real slopes. Restores a strong overall 3D read on shallow / whole-set views, where the near-flat exterior otherwise nets to neutral and only inner detail changes. No effect with Oblique 3D raymarch (already an absolute surface)."),
            }, SwitchProp: "Relief2DEnabled"),
            new InspectorSection("height", "Height source", "Height", new InspectorRow[]
            {
                new InspectorRow(RowKind.Choice, "Height from", "Relief2DHeightSource", Items: "Relief2DHeightSources", Tip: "Smooth = iteration count. Trap = orbit-trap min-distance (needs an orbit-trap theme). Blend = mix of the two. Distance = distance to the set (a raised plateau with ridge filaments). PrimeTerrace = steps at each prime escape count, tilted toward the set."),
                new InspectorRow(RowKind.Slider, "Blend (smooth ↔ trap)", "Relief2DHeightBlend", Min: 0.0, Max: 1.0, Tip: "Blend weight for the Blend source: 0 = all smooth, 1 = all trap.", EnabledWhen: "Relief2DHeightBlendApplies"),
                new InspectorRow(RowKind.Slider, "Distance falloff (%)", "Relief2DDistanceFalloffPercent", Min: 0.2, Max: 20.0, Tip: "Distance source: how far from the set (as a percentage of the view) the height drops to about a third. Small = narrow ridges hugging the set; large = broad hills.", EnabledWhen: "Relief2DDistanceFalloffApplies"),
                new InspectorRow(RowKind.Slider, "Terrace ramp", "Relief2DTerraceRamp", Min: 0.0, Max: 8.0, Tip: "PrimeTerrace source: how much each tread tilts toward the set, in terrace steps. 0 = a flat staircase; 1 = a ramp as tall as one step. Its reach is the Distance falloff above. To see the steps, use Real height and lower Terrain smoothing (the default blurs them into slopes).", EnabledWhen: "Relief2DTerraceRampApplies"),
            }),
            new InspectorSection("filament", "Filament detail", "Height", new InspectorRow[]
            {
                new InspectorRow(RowKind.Slider, "Detail exaggeration", "Relief2DDetailGain", Min: 1.0, Max: 6.0, Tip: "Raises and sharpens the fractal filament structure RELATIVE to the base slab it sits on (a local high-pass / unsharp on the height field). Unlike Height scale — which scales the whole slab and its detail together — this makes the ridges grow OUT of the slab. 1 = off."),
                new InspectorRow(RowKind.Number, "Feature size (px)", "Relief2DDetailRadius", Min: 0.0, Max: 256.0, Step: 1.0, Format: "F0", Tip: "Blur radius that defines the 'slab' base for Detail exaggeration. 0 = auto (~1.5% of the field). Larger = a coarser base, so broader features count as raise-able detail."),
                new InspectorRow(RowKind.Slider, "Height gamma", "Relief2DHeightGamma", Min: 0.2, Max: 4.0, Tip: "Top-end contrast on the height field (h' = peak·(h/peak)^gamma). Above 1 pushes the high filament band up away from the base and preserves the peak; below 1 flattens it. 1 = off."),
            }),
            new InspectorSection("consistency", "Height consistency", "Height", new InspectorRow[]
            {
                new InspectorRow(RowKind.Choice, "Height mode", "Relief2DHeightMode", Items: "Relief2DHeightModes", Tip: "Peak = the tallest point in view is always drawn at full height, re-measured every frame, so panning a tall needle into view flattens everything else. Robust = a high percentile sets full height instead, so lone needles no longer flatten the rest; anything above it is softly capped just above full height. Fixed = the height locked with Lock current height, so the same fractal detail keeps the same height across pans, zooms and window sizes."),
                new InspectorRow(RowKind.Command, "Lock current height", "LockReliefHeightCommand", Tip: "Freeze the height as it looks right now: stores the current reference and baseline and switches to Fixed. The frame stays the same; later pans, zooms and window changes keep this height."),
                new InspectorRow(RowKind.Status, "Lock status", "ReliefHeightLockStatus", VisibleWhen: "!ReliefHeightLockFailed"),
                new InspectorRow(RowKind.Status, "Lock status", "ReliefHeightLockStatus", VisibleWhen: "ReliefHeightLockFailed", Highlight: true),
                new InspectorRow(RowKind.Status, "Locked height", "ReliefHeightLockSummary", VisibleWhen: "Relief2DHeightModeIsFixed"),
                new InspectorRow(RowKind.Note, "A lock is tied to the height curve and roughly to the zoom depth: after changing the curve, or zooming much deeper, lock again.", null),
            }),
            new InspectorSection("camera", "Camera", "3D View", new InspectorRow[]
            {
                new InspectorRow(RowKind.Dial, "Camera direction", "Relief2DCameraAzimuthDeg", Prop2: "Relief2DCameraElevationDeg", DialDegrees: true, Min: -180, Max: 180, Min2: 5, Max2: 89, Tip: "Drag to orbit the oblique camera: angle = azimuth, distance from the rim = elevation.", EnabledWhen: "Relief2DRaymarch"),
                new InspectorRow(RowKind.Number, "Camera azimuth", "Relief2DCameraAzimuthDeg", Min: -180.0, Max: 180.0, Step: 5.0, Format: "F0", Tip: "Orbit the terrain around the up axis. 0 = looking straight at the scene.", EnabledWhen: "Relief2DRaymarch", Unit: "°"),
                new InspectorRow(RowKind.Number, "Camera elevation", "Relief2DCameraElevationDeg", Min: 5.0, Max: 89.0, Step: 1.0, Format: "F0", Tip: "Camera height above the ground plane. 90 = top-down (flat-looking); low = raking, dramatic silhouette.", EnabledWhen: "Relief2DRaymarch", Unit: "°"),
                new InspectorRow(RowKind.Number, "Field of view", "Relief2DCameraFovDeg", Min: 15.0, Max: 100.0, Step: 1.0, Format: "F0", Tip: "Vertical field of view. Wider = more perspective distortion.", EnabledWhen: "Relief2DRaymarch", Unit: "°"),
                new InspectorRow(RowKind.Number, "Frame-fill zoom", "Relief2DCameraZoom", Min: 0.2, Max: 5.0, Step: 0.1, Format: "F2", Tip: "How much of the window the terrain fills. 1.0 = auto-fit that fills the frame; >1 pulls the camera in (terrain larger, edges may clip); <1 pulls back for more margin.", EnabledWhen: "Relief2DRaymarch"),
                new InspectorRow(RowKind.Toggle, "Orthographic camera", "Relief2DCameraOrthographic", Tip: "Parallel projection instead of perspective — a clean relief-map look with no perspective distortion (which grows with frame-fill / FOV).", EnabledWhen: "Relief2DRaymarch"),
                new InspectorRow(RowKind.Toggle, "Base ground plane", "Relief2DGroundPlane", Tip: "Render a floor around the terrain so the fractal sits on the ground and cast shadows land on it, instead of a slab floating against the sky.", EnabledWhen: "Relief2DRaymarch"),
                new InspectorRow(RowKind.Choice, "Height curve", "Relief2DHeightCurve", Items: "Relief2DHeightCurves", Tip: "Tone curve on the height field. Log (default) tames boundary spikes into terrain; Sqrt is gentler; Linear is the un-tamed raw smooth-count (spiky).", EnabledWhen: "Relief2DRaymarch"),
                new InspectorRow(RowKind.Slider, "Edge fade", "Relief2DEdgeFade", Min: 0.0, Max: 0.5, Tip: "Ramp the height field to the base plane near each image edge so fractal structure that runs off the frame tapers out instead of forming streaky 'arms' at the border (seen when panned/zoomed). 0 = off.", EnabledWhen: "Relief2DRaymarch"),
                new InspectorRow(RowKind.Toggle, "Real height (experimental)", "Relief2DTrueHeight", Tip: "Off (default): the established Relief 3D look. On most windows the raymarch settles on the top of the terrain box, so the fractal reads as a shaded plate. On: trace the height field's real surface, so the terrain has true height and small and large windows show the same shape. Terrain smoothing (below) turns the needle walls an iteration-count field forms around the set into cliffs and mounds.", Advanced: true, EnabledWhen: "Relief2DRaymarch"),
                new InspectorRow(RowKind.Slider, "Terrain smoothing (%)", "Relief2DTerrainSmoothingPercent", Min: 0.0, Max: 5.0, Tip: "Real height only. Smooths the terrain over this percentage of the view, so the thin needle walls around the set become cliffs and mounds. Colour stays sharp. 0 = the raw field (spiky). Higher = softer, rounder terrain. Looks the same at any window size.", Advanced: true, EnabledWhen: "Relief2DRaymarch"),
                new InspectorRow(RowKind.Toggle, "Same height at any window size", "Relief2DCanonicalField", Tip: "Real height only. On (default): the terrain is shaped on one fixed grid (the field floor), so a small and a large window show the same heights and only the sharpness differs. Off: the terrain is shaped at the window size, so its height shifts a little as the window is resized.", Advanced: true, EnabledWhen: "Relief2DTrueHeight"),
            }, SwitchProp: "Relief2DRaymarch", SwitchEnabledWhen: "Relief2DEnabled"),
            new InspectorSection("quality", "Quality & detail", "3D View", new InspectorRow[]
            {
                new InspectorRow(RowKind.Ladder, "Quality", null, Tip: "One click sets anti-alias, far detail, hi-res field, bicubic sampling and settle together. Custom = your own mix.", EnabledWhen: "Relief2DRaymarch"),
                new InspectorRow(RowKind.Number, "Anti-alias (N×N)", "Relief2DSupersample", Min: 1.0, Max: 4.0, Step: 1.0, Format: "F0", Tip: "Supersampling: N×N rays per pixel, averaged. 1 = off (fastest), 2–4 = progressively smoother edges/silhouette at N² render cost.", EnabledWhen: "Relief2DRaymarch"),
                new InspectorRow(RowKind.Slider, "Far detail", "Relief2DFarDetail", Min: 0.15, Max: 1.0, Tip: "Resolving power for DISTANT filament structure. On screen the raymarch keeps detail tall near the camera but lets it fall toward the floor with distance (a wider distance-cone at low resolution); the poster keeps it tall throughout. Drag LEFT (toward 0.15) to tighten the far cone so distant filaments stay tall on screen too — the poster look, live. Lower = more far detail and slower; 1.00 = off.", EnabledWhen: "Relief2DRaymarch"),
                new InspectorRow(RowKind.Choice, "Detail measured from", "Relief2DDetailAnchor", Items: "Relief2DDetailAnchors", Tip: "The raymarch counts a ray as touching the surface within about one pixel's width at that distance, so far away it gets looser and thin distant filaments sink into the floor. Camera = measured from the camera (the original), so it loosens with distance. Uniform = measured once at the nearest terrain and held there, so far terrain resolves detail as finely as the near edge. Slower on far terrain. Combines with Far detail.", Advanced: true, EnabledWhen: "Relief2DRaymarch"),
                new InspectorRow(RowKind.Toggle, "Settle to full detail when the view stops", "Relief2DSettleDetail", Tip: "Render fast while you pan / zoom / orbit, then a moment after the view stops, automatically re-render the relief at full far-detail (distant filaments resolve like the poster) — no fractal recompute. The next move drops back to the fast render. Gives predictable poster-like detail live; the extra render happens only while the view is idle.", EnabledWhen: "Relief2DRaymarch"),
                new InspectorRow(RowKind.Toggle, "Hi-res height field (window-independent)", "Relief2DHiResField", Tip: "Compute the relief height field at the 'Field floor' resolution instead of the display size (#143), so shrinking the window no longer turns the terrain into a spiky needle-forest — every size matches the maximized look. Costs an extra escape-time field render on the base frame when the window is below the floor. No effect at or above the floor (e.g. maximized / Span).", EnabledWhen: "Relief2DRaymarch"),
                new InspectorRow(RowKind.Number, "Field floor (px)", "Relief2DFieldFloor", Min: 480.0, Max: 2160.0, Step: 120.0, Format: "F0", Tip: "Short-axis pixel resolution the height field is computed at, independent of the window size (#143). At small windows the display-resolution field undersamples the fractal boundary into spiky needles; a higher floor makes every window match the maximized look, at extra escape-time compute on the base frame. Only applies when 'Hi-res height field' is on and the window is smaller than this.", Advanced: true, EnabledWhen: "Relief2DHiResField"),
                new InspectorRow(RowKind.Toggle, "Bicubic height sampling", "Relief2DBicubicHeight", Tip: "Catmull-Rom height interpolation instead of bilinear — smoother terrain when zoomed in, at extra sample cost.", EnabledWhen: "Relief2DRaymarch"),
                new InspectorRow(RowKind.Toggle, "Auto lighting defaults (AO / shadows)", "Relief2DAutoShade", Tip: "Fills sensible ambient-occlusion, soft-shadow and specular defaults for the 3D view whenever those Lighting FX knobs are still at zero. Any value you set explicitly in the Lighting FX dialog always wins.", Advanced: true, EnabledWhen: "Relief2DRaymarch"),
            }),
            new InspectorSection("denoise", "Denoise & temporal", "3D View", new InspectorRow[]
            {
                new InspectorRow(RowKind.Note, "Intel Open Image Denoise (OIDN) is the denoiser for relief renders: Lighting & FX ▸ Denoise. The bilateral passes below are the legacy denoiser.", null),
                new InspectorRow(RowKind.Action, "Open Lighting & FX…", "OnOpenLightingFxClick", EnabledWhen: "Relief2DRaymarch"),
                new InspectorRow(RowKind.Number, "Legacy denoise passes", "Relief2DDenoiseIterations", Min: 0.0, Max: 8.0, Step: 1.0, Format: "F0", Tip: "Edge-avoiding À-Trous wavelet denoise over the relief image, guided by the render's own normal + depth passes. Pays down Monte-Carlo noise (AO / soft shadow / reflections) so you need fewer anti-alias samples for the same quality, while geometric edges stay crisp. 0 = off (byte-identical); each pass widens the filter footprint. Forces the CPU relief trace (the GPU kernel emits no guides yet). Not used while Lighting & FX → Denoise (Intel OIDN) is on: OIDN replaces this pass.", Advanced: true, EnabledWhen: "AtrousDenoiseApplies"),
                new InspectorRow(RowKind.Number, "Legacy colour σ", "Relief2DDenoiseColorSigma", Min: 0.001, Max: 4.0, Step: 0.02, Format: "F3", Tip: "Colour edge-stop. Smaller keeps fainter colour edges sharp (less smoothing); larger blurs more. Only used when Denoise passes > 0.", Advanced: true, EnabledWhen: "DenoiseEnabled"),
                new InspectorRow(RowKind.Number, "Legacy normal σ", "Relief2DDenoiseNormalSigma", Min: 0.001, Max: 4.0, Step: 0.02, Format: "F3", Tip: "Normal edge-stop — smaller keeps geometric creases crisp. Uses the captured normal pass. Only used when Denoise passes > 0.", Advanced: true, EnabledWhen: "DenoiseEnabled"),
                new InspectorRow(RowKind.Number, "Legacy depth σ", "Relief2DDenoiseDepthSigma", Min: 0.001, Max: 4.0, Step: 0.02, Format: "F3", Tip: "Depth edge-stop — smaller keeps silhouettes crisp. Uses the captured depth pass. Only used when Denoise passes > 0.", Advanced: true, EnabledWhen: "DenoiseEnabled"),
                new InspectorRow(RowKind.Toggle, "Fewer rays while denoising", "Relief2DDenoiseAdaptiveSupersample", Tip: "Trade Monte-Carlo samples for the denoiser: while denoising, halve the anti-alias supersample (4→2, 2→1) so the render casts far fewer primary rays for a comparable look — the whole point of the denoiser. Only bites when Denoise passes > 0; off = the full authored supersample.", Advanced: true, EnabledWhen: "DenoiseEnabled"),
                new InspectorRow(RowKind.Toggle, "SIMD denoise (faster, not byte-identical)", "Relief2DDenoiseSimd", Tip: "Run the denoiser several pixels at a time (#1285), which speeds up the denoise stage (about 10–20 % off a whole 1280×800 render with 3 passes). Works in float32 with reordered sums, so the result differs slightly from the default path (off = the exact reference). Falls back automatically when the CPU has no SIMD. Only used when Denoise passes > 0.", Advanced: true, EnabledWhen: "DenoiseEnabled"),
                new InspectorRow(RowKind.Toggle, "Temporal accumulation (SVGF)", "Relief2DDenoiseTemporal", Tip: "Spatiotemporal denoise: accumulate the noisy signal across frames — reproject the previous denoised frame along the motion-vector AOV and blend — then drive the À-Trous colour edge-stop by the per-pixel variance, so noise averages down over time and unconverged pixels filter wider. Only visible in a sequence render where the camera moves between frames (a still frame denoises spatially). Off = the plain single-frame À-Trous. Needs Denoise passes > 0.", Advanced: true, EnabledWhen: "DenoiseEnabled"),
                new InspectorRow(RowKind.Number, "Temporal feedback", "Relief2DDenoiseTemporalFeedback", Min: 0.0, Max: 0.98, Step: 0.02, Format: "F2", Tip: "How much of the reprojected previous frame to retain each frame — higher = a longer, smoother trail (more temporal lag). Only used when Temporal (SVGF) is on.", Advanced: true, EnabledWhen: "DenoiseTemporalEnabled"),
                new InspectorRow(RowKind.Number, "Variance strength", "Relief2DDenoiseVarianceScale", Min: 0.0, Max: 16.0, Step: 0.5, Format: "F1", Tip: "How hard the per-pixel variance loosens the colour edge-stop where the signal is still noisy (0 = variance ignored). Only used when Temporal (SVGF) is on.", Advanced: true, EnabledWhen: "DenoiseTemporalEnabled"),
            }),
            new InspectorSection("motion", "Motion blur & DOF", "3D View", new InspectorRow[]
            {
                new InspectorRow(RowKind.Number, "Motion blur", "Relief2DMotionBlurStrength", Min: 0.0, Max: 4.0, Step: 0.1, Format: "F2", Tip: "Per-pixel motion blur that smears the relief along each pixel's screen motion vector — a fast alternative to rendering extra sub-frames. Only visible in a sequence render where the camera moves between frames (a still frame has no motion and stays crisp); 0 = off. Scales the inter-frame displacement (1 = the full move). Forces the CPU relief trace when on.", EnabledWhen: "Relief2DRaymarch"),
                new InspectorRow(RowKind.Number, "Motion blur samples", "Relief2DMotionBlurSamples", Min: 2.0, Max: 64.0, Step: 1.0, Format: "F0", Tip: "Taps averaged along each pixel's motion vector — more = a smoother streak, at a little more cost. Only used when Motion blur > 0.", Advanced: true, EnabledWhen: "MotionBlurEnabled"),
                new InspectorRow(RowKind.Number, "DOF aperture", "Relief2DDofApertureRadius", Min: 0.0, Max: 1.0, Step: 0.01, Format: "F2", Tip: "Thin-lens depth of field: lens radius. 0 = pinhole (everything sharp, byte-identical). Larger = shallower focus / stronger bokeh. Integrated over the anti-alias taps, so raise Anti-alias (N×N) for smoother blur. Perspective camera only.", EnabledWhen: "Relief2DRaymarch"),
                new InspectorRow(RowKind.Number, "DOF focus distance", "Relief2DDofFocusDistance", Min: 0.0, Max: 100.0, Step: 0.1, Format: "F2", Tip: "World-space distance to the plane kept sharp. 0 = auto-focus on the fractal centre (the world origin). Only used when DOF aperture > 0. Tip: Alt+double-click the render to set this to whatever surface is under the cursor (opens the aperture if it was shut).", EnabledWhen: "DofEnabled"),
            }),
            new InspectorSection("froxel", "Volumetric fog", "3D View", new InspectorRow[]
            {
                new InspectorRow(RowKind.Toggle, "Froxel volumetrics", "Relief2DFroxelVolumetrics", Tip: "Composite fog from a camera-frustum froxel volume built once, sampled per pixel by depth — instead of the per-pixel in-scatter march. Only affects a scene with fog (set Fog density in Lighting FX). Renders on the CPU.", EnabledWhen: "Relief2DRaymarch"),
                new InspectorRow(RowKind.Choice, "Quality", "Relief2DFroxelQuality", Items: "Relief2DFroxelQualities", Tip: "Froxel grid resolution: Low (16x16x32), Balanced (24x24x48, default), High (32x32x96). Higher = finer fog + smoother depth transitions at more cost. Drives both the CPU post-pass and the GPU froxel kernel.", EnabledWhen: "Relief2DFroxelVolumetrics"),
                new InspectorRow(RowKind.Toggle, "Temporal reprojection", "Relief2DFroxelTemporal", Tip: "Blend each frame's froxel volume with the previous one so drifting-noise / pulsing / moving-light fog reads as a stable volume across an animation instead of flickering. Only matters across a sequence (live animation / scene playback). Forces the CPU froxel post-pass.", EnabledWhen: "Relief2DFroxelVolumetrics"),
                new InspectorRow(RowKind.Slider, "Feedback", "Relief2DFroxelTemporalFeedback", Min: 0.0, Max: 0.99, Tip: "Fraction of the previous frame kept each frame (higher = smoother but slower to react). Default 0.9.", Advanced: true, EnabledWhen: "Relief2DFroxelTemporal"),
                new InspectorRow(RowKind.Toggle, "Sub-cell reprojection", "Relief2DFroxelReproject", Tip: "Resample the previous frame's fog in WORLD space so it stays anchored as the camera pans / orbits / dollies, instead of reusing the same froxel cell (which ghosts under motion and re-seeds on a depth change). Only matters with temporal on and a moving camera.", Advanced: true, EnabledWhen: "Relief2DFroxelTemporal"),
            }, SwitchProp: "Relief2DFroxelVolumetrics", SwitchEnabledWhen: "Relief2DRaymarch"),
            new InspectorSection("exposure", "Exposure & view", "Output", new InspectorRow[]
            {
                new InspectorRow(RowKind.Choice, "View transform", "ViewTransform", Items: "ViewTransformOptions", Tip: "Output view transform / tonemap applied at display encode. None = unchanged. AgX / ACES / Filmic roll off relief highlights with real HDR headroom."),
                new InspectorRow(RowKind.Slider, "View exposure (EV)", "ViewExposure", Min: -16.0, Max: 16.0, Tip: "Exposure in stops applied before the view transform (-16..16). Only active once a transform is selected.", EnabledWhen: "ViewExposureEnabled"),
                new InspectorRow(RowKind.Slider, "Camera exposure (EV)", "Relief2DCameraExposureEv", Min: -16.0, Max: 16.0, Tip: "In-camera exposure in stops. Brightens (+) or darkens (-) the relief image in linear light as the camera exposes the scene — separate from the output View transform's exposure, and part of the camera so it saves + animates with it. 0 = unchanged. Raymarch only.", EnabledWhen: "Relief2DRaymarch"),
            }),
            new InspectorSection("relight", "Relight (post)", "Output", new InspectorRow[]
            {
                new InspectorRow(RowKind.Toggle, "Relight from lighting passes", "Relief2DRelight", Tip: "Rebuild the beauty by recombining the per-pixel diffuse / specular / AO the raymarch already resolves with the surface albedo, under the gains below — retune the lighting look without re-tracing the geometry. Recombines the DIRECT lighting only (subsurface / reflections are not included); fog still layers over the relit surface. Forces the CPU relief trace.", EnabledWhen: "Relief2DRaymarch"),
                new InspectorRow(RowKind.Slider, "Diffuse", "Relief2DRelightDiffuseGain", Min: 0.0, Max: 8.0, EnabledWhen: "Relief2DRelight"),
                new InspectorRow(RowKind.Slider, "Specular", "Relief2DRelightSpecularGain", Min: 0.0, Max: 8.0, EnabledWhen: "Relief2DRelight"),
                new InspectorRow(RowKind.Slider, "AO", "Relief2DRelightAoStrength", Min: 0.0, Max: 4.0, EnabledWhen: "Relief2DRelight"),
                new InspectorRow(RowKind.Slider, "Ambient", "Relief2DRelightAmbient", Min: 0.0, Max: 4.0, EnabledWhen: "Relief2DRelight"),
            }, SwitchProp: "Relief2DRelight", SwitchEnabledWhen: "Relief2DRaymarch"),
            new InspectorSection("isolate", "Isolate object", "Output", new InspectorRow[]
            {
                new InspectorRow(RowKind.Toggle, "Isolate object (drop background)", "Relief2DIsolate", Tip: "Keep only the selected fractal structure as a standalone 3D object over a transparent background (exports as a cutout). Best paired with Show-sky-backdrop OFF (Lighting FX) and the base ground plane OFF.", EnabledWhen: "Relief2DRaymarch"),
                new InspectorRow(RowKind.Toggle, "Drop low-detail (keep filaments)", "Relief2DIsolateByDetail", Tip: "Cull cells whose local surface detail (height gradient) is below the threshold — removes the flat background and smooth plateau, leaving the fine filaments.", EnabledWhen: "Relief2DIsolate"),
                new InspectorRow(RowKind.Slider, "Drop amount", "Relief2DDetailThreshold", Min: 0.0, Max: 1.0, Tip: "Fraction of the flattest cells to remove (a quantile). Higher = drop more background, keeping only the sharpest filaments.", EnabledWhen: "Relief2DIsolateByDetail"),
                new InspectorRow(RowKind.Toggle, "Drop colours", "Relief2DIsolateByColor", Tip: "Also cull cells whose themed colour matches the listed colours within the tolerance.", EnabledWhen: "Relief2DIsolate"),
                new InspectorRow(RowKind.Text, "Drop colours (hex)", "Relief2DDropColorsCsv", Tip: "Comma-separated RGB or ARGB hex, e.g. FF102030, 405060. These colours are removed. Use Pick to eyedrop a colour from the screen.", EnabledWhen: "Relief2DIsolateByColor"),
                new InspectorRow(RowKind.Command, "Pick colour", "PickDropColorCommand", Tip: "Eyedrop a colour from anywhere on screen and add it to the drop list.", EnabledWhen: "Relief2DIsolate"),
                new InspectorRow(RowKind.Slider, "Colour tolerance", "Relief2DColorTolerance", Min: 0.0, Max: 1.0, Tip: "How close a cell colour must be to a drop colour to be removed. Higher = drops a wider range.", EnabledWhen: "Relief2DIsolateByColor"),
            }, SwitchProp: "Relief2DIsolate", SwitchEnabledWhen: "Relief2DRaymarch"),
            new InspectorSection("mesh", "Mesh export", "Export", new InspectorRow[]
            {
                new InspectorRow(RowKind.Slider, "Height", "Relief2DMeshHeight", Min: 0.02, Max: 0.6, Tip: "Relief (emboss) height of the exported mesh. Lower reads as a clean bas-relief from any angle; higher is more dramatic but spikier when viewed from the side. Independent of the on-screen 3D height.", EnabledWhen: "Relief2DRaymarch"),
                new InspectorRow(RowKind.Slider, "Smoothing", "Relief2DMeshSmoothing", Min: 0.0, Max: 1.0, Tip: "0 = raw detail (spiky), 1 = heavy smoothing (despike + merge dendrites into a clean ridge). 0.5 is the tuned default.", EnabledWhen: "Relief2DRaymarch"),
                new InspectorRow(RowKind.Slider, "Detail (grid)", "Relief2DMeshGrid", Min: 128.0, Max: 1536.0, Tip: "Grid resolution on the longer axis. Higher = finer fractal detail AND a bigger file.", EnabledWhen: "Relief2DRaymarch"),
                new InspectorRow(RowKind.Slider, "File size cap (MB)", "Relief2DMeshMaxMB", Min: 0.0, Max: 50.0, Tip: "Upper bound on the exported file. When above 0, the grid is clamped down so the estimate stays under this size. 0 = unlimited.", EnabledWhen: "Relief2DRaymarch"),
                new InspectorRow(RowKind.Slider, "Underside", "Relief2DMeshUnderside", Min: 0.0, Max: 1.0, Tip: "Contour the back of the mesh with the same (smoothed) relief instead of a flat base. 0 = flat back, 1 = the back bulges as deep as the top rises. No spikiness — it reuses the smoothed height field.", EnabledWhen: "Relief2DRaymarch"),
                new InspectorRow(RowKind.Status, "Estimated size", "Relief2DMeshSizeEstimate"),
                new InspectorRow(RowKind.Status, "Print check", "ReliefMeshPrintStatus", Tip: "Print-readiness of the last relief mesh export: watertight / 2-manifold check from the mesh validator, plus size, volume and triangle count."),
                new InspectorRow(RowKind.Command, "Export mesh (OBJ / PLY / glTF / 3MF)…", "ExportReliefMeshCommand", Tip: "Export the current Oblique 3D object as a watertight mesh (OBJ with vertex colour + smooth normals, or binary STL). Honours the mesh height / smoothing / detail knobs and the isolation cull.", EnabledWhen: "Relief2DRaymarch"),
            }),
        };
    }
}
