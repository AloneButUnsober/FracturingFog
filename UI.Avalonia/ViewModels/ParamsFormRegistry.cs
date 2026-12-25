// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2072: one Params form per fractal type. Types that behave alike share one of
// ten family templates (UI redesign board 18); this registry picks the template,
// its label and colour, and the window width the form wants. The form controls
// themselves live in Views/ParamForms (ParamsForms.Create).

using System.Collections.Generic;

using FracturingFog.Models;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>The ten Params family templates (#2072).</summary>
public enum ParamsTemplate
{
    EscapeTime2D,
    ChaosMaps,
    OrbitDensity,
    Raymarch3D,
    Generative,
    Billiards,
    PhysicsBasins,
    GravityOptics,
    PhysicsWaves,
    Special,
}

/// <summary>Maps a <see cref="FractalType"/> to its Params form template (#2072).</summary>
public static class ParamsFormRegistry
{
    /// <summary>The template whose form shows <paramref name="type"/>'s settings.
    /// Types not listed (the 2D escape-time families, generated CalcGen types)
    /// use <see cref="ParamsTemplate.EscapeTime2D"/>.</summary>
    public static ParamsTemplate TemplateFor(FractalType type) => type switch
    {
        FractalType.Logistic or FractalType.Lyapunov => ParamsTemplate.ChaosMaps,

        FractalType.BuddhaBrot or FractalType.Nebulabrot or FractalType.AntiBuddhabrot
            or FractalType.AntiNebulabrot or FractalType.DualBuddhabrot => ParamsTemplate.OrbitDensity,

        FractalType.Mandelbulb or FractalType.Mandelbox or FractalType.Kifs
            or FractalType.QuaternionJulia or FractalType.QuaternionMandelbrot
            or FractalType.BicomplexMandelbrot or FractalType.Coquaternion
            or FractalType.Julibrot or FractalType.MirrorSpheres or FractalType.Kleinian
            or FractalType.AmazingOctahedron
            or FractalType.UserBulb => ParamsTemplate.Raymarch3D,

        FractalType.IFS or FractalType.LSystem or FractalType.StrangeAttractor
            or FractalType.Plasma or FractalType.AcidWarp or FractalType.Flame
            or FractalType.Dla or FractalType.Apollonian or FractalType.RandomTile
            or FractalType.IndrasPearls => ParamsTemplate.Generative,

        FractalType.ChaoticBilliard or FractalType.BilliardRays => ParamsTemplate.Billiards,

        FractalType.HenonHeilesBasins or FractalType.ThreeBodyBasins
            or FractalType.MagnetisedBlackHole or FractalType.SpinningBinaryBasins
            or FractalType.MixmasterBasins or FractalType.BlackHoleRingOrbits
            or FractalType.UserPotentialBasins or FractalType.UserHamiltonianBasins or FractalType.UserSystemBasins
            or FractalType.UserSystemVolume => ParamsTemplate.PhysicsBasins,

        FractalType.BlackHoleShadow or FractalType.MicrolensingMap
            or FractalType.CosmicWeb => ParamsTemplate.GravityOptics,

        FractalType.SlitCascade or FractalType.TalbotCarpet => ParamsTemplate.PhysicsWaves,

        FractalType.JulibrotPair or FractalType.PrecisionField or FractalType.MathPlane
            or FractalType.MathPlane3D or FractalType.UserEquation or FractalType.Sandbox => ParamsTemplate.Special,

        _ => ParamsTemplate.EscapeTime2D,
    };

    /// <summary>The family name shown beside the type name in the form header.</summary>
    public static string LabelOf(ParamsTemplate t) => t switch
    {
        ParamsTemplate.EscapeTime2D => "Escape-time 2D",
        ParamsTemplate.ChaosMaps => "Chaos maps",
        ParamsTemplate.OrbitDensity => "Orbit density",
        ParamsTemplate.Raymarch3D => "3D raymarched",
        ParamsTemplate.Generative => "Generative",
        ParamsTemplate.Billiards => "Billiards",
        ParamsTemplate.PhysicsBasins => "Physics · Basins",
        ParamsTemplate.GravityOptics => "Physics · Gravity optics",
        ParamsTemplate.PhysicsWaves => "Physics · Waves",
        _ => "Special",
    };

    /// <summary>The family colour (header bar and label), as on board 18. Physics
    /// families are yellow; none of the colours carries meaning on its own.</summary>
    public static string ColourOf(ParamsTemplate t) => t switch
    {
        ParamsTemplate.EscapeTime2D => "#6AA8FF",
        ParamsTemplate.ChaosMaps => "#E89AB0",
        ParamsTemplate.OrbitDensity => "#C59BFF",
        ParamsTemplate.Raymarch3D => "#D9D46A",
        ParamsTemplate.Generative => "#F29AC8",
        ParamsTemplate.Billiards => "#F2B26A",
        ParamsTemplate.PhysicsBasins => "#FFCC00",
        ParamsTemplate.GravityOptics => "#FFCC00",
        ParamsTemplate.PhysicsWaves => "#9AD69A",
        _ => "#A8A8A8",
    };

    /// <summary>The window width (DIP) the template's form is laid out for.</summary>
    public static double WidthOf(ParamsTemplate t) => t switch
    {
        ParamsTemplate.ChaosMaps => 480,
        ParamsTemplate.PhysicsBasins or ParamsTemplate.GravityOptics
            or ParamsTemplate.PhysicsWaves or ParamsTemplate.Special => 600,
        _ => 540,
    };

    /// <summary>#2073 — the template's own tabs, in order. Each tab names the
    /// form's page control and the view-model flag that says whether the tab has
    /// rows for the current type. Every template is tabbed since #2076 (null
    /// would keep one Settings page).</summary>
    public static IReadOnlyList<ParamsTabSpec>? TabsOf(ParamsTemplate t) => t switch
    {
        ParamsTemplate.EscapeTime2D => s_escapeTabs,
        ParamsTemplate.ChaosMaps => s_chaosTabs,
        ParamsTemplate.PhysicsBasins => s_basinsTabs,
        ParamsTemplate.GravityOptics => s_opticsTabs,
        ParamsTemplate.PhysicsWaves => s_wavesTabs,
        ParamsTemplate.Raymarch3D => s_raymarchTabs,
        ParamsTemplate.OrbitDensity => s_orbitTabs,
        ParamsTemplate.Generative => s_generativeTabs,
        ParamsTemplate.Billiards => s_billiardTabs,
        ParamsTemplate.Special => s_specialTabs,
        _ => null,
    };

    private static readonly ParamsTabSpec[] s_escapeTabs =
    {
        new("Shape", "ShapePage", nameof(FractalParamsViewModel.EscShapeTab)),
        new("Interior & domain", "InteriorPage", nameof(FractalParamsViewModel.EscInteriorTab)),
        new("Speed & accuracy", "SpeedPage", nameof(FractalParamsViewModel.EscSpeedTab)),
    };

    private static readonly ParamsTabSpec[] s_chaosTabs =
    {
        new("Map", "MapPage", nameof(FractalParamsViewModel.ChaosMapTab)),
        new("Sequence", "SequencePage", nameof(FractalParamsViewModel.ChaosSequenceTab)),
        new("Speed", "SpeedPage", nameof(FractalParamsViewModel.ChaosSpeedTab)),
    };

    // #2074: the physics templates.
    private static readonly ParamsTabSpec[] s_basinsTabs =
    {
        new("System", "SystemPage", nameof(FractalParamsViewModel.BasSystemTab)),
        new("Launch", "LaunchPage", nameof(FractalParamsViewModel.BasLaunchTab)),
        new("View", "ViewPage", nameof(FractalParamsViewModel.BasViewTab)),
        new("Integration", "IntegrationPage", nameof(FractalParamsViewModel.BasIntegrationTab)),
    };

    private static readonly ParamsTabSpec[] s_opticsTabs =
    {
        new("Scene", "ScenePage", nameof(FractalParamsViewModel.GoSceneTab)),
        new("Camera", "CameraPage", nameof(FractalParamsViewModel.GoCameraTab)),
        new("Sky / render", "SkyPage", nameof(FractalParamsViewModel.GoSkyTab)),
        new("Integration", "IntegrationPage", nameof(FractalParamsViewModel.GoIntegrationTab)),
        new("Colour", "ColourPage", nameof(FractalParamsViewModel.GoColourTab)),
    };

    private static readonly ParamsTabSpec[] s_wavesTabs =
    {
        new("Source", "SourcePage", nameof(FractalParamsViewModel.WvSourceTab)),
        new("View", "ViewPage", nameof(FractalParamsViewModel.WvViewTab)),
        new("Detections", "DetectionsPage", nameof(FractalParamsViewModel.WvDetectionsTab)),
    };

    // #2075: the 3D raymarched, orbit density, generative and billiard templates.
    private static readonly ParamsTabSpec[] s_raymarchTabs =
    {
        new("Shape", "ShapePage", nameof(FractalParamsViewModel.RmShapeTab)),
        new("4D slice", "SlicePage", nameof(FractalParamsViewModel.RmSliceTab)),
        new("Quality", "QualityPage", nameof(FractalParamsViewModel.RmQualityTab)),
        new("Mesh export", "MeshPage", nameof(FractalParamsViewModel.RmMeshTab)),
    };

    private static readonly ParamsTabSpec[] s_orbitTabs =
    {
        new("Sampling", "SamplingPage", nameof(FractalParamsViewModel.ObSamplingTab)),
        new("Channels", "ChannelsPage", nameof(FractalParamsViewModel.ObChannelsTab)),
        new("Colour", "ColourPage", nameof(FractalParamsViewModel.ObColourTab)),
    };

    private static readonly ParamsTabSpec[] s_generativeTabs =
    {
        new("Preset", "PresetPage", nameof(FractalParamsViewModel.GnPresetTab)),
        new("Shape", "ShapePage", nameof(FractalParamsViewModel.GnShapeTab)),
        new("Growth / seed", "GrowthPage", nameof(FractalParamsViewModel.GnGrowthTab)),
    };

    private static readonly ParamsTabSpec[] s_billiardTabs =
    {
        new("Table", "TablePage", nameof(FractalParamsViewModel.BiTableTab)),
        new("Launch / sweep", "LaunchPage", nameof(FractalParamsViewModel.BiLaunchTab)),
        new("Colour", "ColourPage", nameof(FractalParamsViewModel.BiColourTab)),
    };

    // #2076: Julibrot Pair's four tabs; the other Special types keep one Settings tab.
    private static readonly ParamsTabSpec[] s_specialTabs =
    {
        new("Field", "FieldPage", nameof(FractalParamsViewModel.SpFieldTab)),
        new("Seeds & map", "SeedsPage", nameof(FractalParamsViewModel.SpSeedsTab)),
        new("Overlays", "OverlaysPage", nameof(FractalParamsViewModel.SpOverlaysTab)),
        new("Quality", "QualityPage", nameof(FractalParamsViewModel.SpQualityTab)),
        new("Settings", "OtherPage", nameof(FractalParamsViewModel.SpSettingsTab)),
    };
}

/// <summary>One tab of a Params template form (#2073): its title, the name of
/// the form's page control, and the bool view-model property that shows the
/// tab (false = no rows for this type, so the tab is hidden).</summary>
public sealed record ParamsTabSpec(string Title, string PageName, string VisibleWhen);
