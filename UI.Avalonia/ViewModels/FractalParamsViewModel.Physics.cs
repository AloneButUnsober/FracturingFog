// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2074: tab flags of the three physics Params templates (ParamsFormRegistry.TabsOf)
// and the data their pictures draw: the three-body geometry (Lagrange points,
// Jacobi thresholds, Omega) and the Talbot grating profile. Both come from the
// engine through static providers set by the shell bootstrap (UI.Avalonia does not
// reference Engine), so the diagrams use the same numbers as the render.

using System;

using FracturingFog.Models;
using FracturingFog.UI.Avalonia.Controls;

using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

public sealed partial class FractalParamsViewModel
{
    // ── Physics · Basins: System · Launch · View · Integration ─────────────

    /// <summary>System: the physics and the energy level (mass ratio, field, formulas, E / C).</summary>
    public bool BasSystemTab => IsHenonHeilesBasins || IsThreeBodyBasins || IsMagnetisedBlackHole
        || IsSpinningBinaryBasins || IsUserSystemBasins || IsUserHamiltonianBasins || IsUserPotentialBasins
        || IsBlackHoleRingOrbits || IsUserSystemVolume;

    /// <summary>Launch: how a pixel becomes an initial state (direction, angle, axes, speeds).</summary>
    public bool BasLaunchTab => (IsHenonHeilesBasins && HhIsPlane) || (IsThreeBodyBasins && TbIsFates)
        || IsMagnetisedBlackHole || IsSpinningBinaryBasins || IsMixmasterBasins || IsUserHamiltonianBasins
        || IsUserPotentialBasins || IsBlackHoleRingOrbits || UserSysThirdLaunchRow || IsUserSystemVolume;

    /// <summary>View: what the pixel shows and how it is coloured.</summary>
    public bool BasViewTab => IsHenonHeilesBasins || IsThreeBodyBasins || IsMagnetisedBlackHole
        || IsSpinningBinaryBasins || IsMixmasterBasins || IsBlackHoleRingOrbits || IsUserSystemVolume
        || IsUserPotentialBasins || IsUserHamiltonianBasins;   // #2262: their Colour by rows

    /// <summary>Integration: tolerance, time / step limits, radii, GPU precision, AA. #2257: not for the User
    /// System types, whose integrator settings are the shared sections' Integrator card (System tab).</summary>
    public bool BasIntegrationTab => Template == ParamsTemplate.PhysicsBasins && !IsUserSystemFamily;

    // ── Physics · Gravity optics: Scene · Camera · Sky / render · Integration · Colour ─

    public bool GoSceneTab => IsBlackHoleShadow || IsMicrolensingMap || IsCosmicWeb;
    public bool GoCameraTab => IsBlackHoleShadow || IsCosmicWeb;
    public bool GoSkyTab => IsBlackHoleShadow || IsMicrolensingMap || IsCosmicWeb;
    public bool GoIntegrationTab => IsBlackHoleShadow || IsMicrolensingMap;
    public bool GoColourTab => IsBlackHoleShadow || IsMicrolensingMap || IsCosmicWeb;

    // ── Physics · Waves: Source · View · Detections ────────────────────────

    public bool WvSourceTab => IsTalbotCarpet || IsSlitCascade;
    public bool WvViewTab => IsTalbotCarpet || IsSlitCascade;
    /// <summary>Detections: every row is the detection build-up of the Detections view,
    /// so the tab shows only while that view is picked on the View tab.</summary>
    public bool WvDetectionsTab => TalbotDetectionsRows || SlitCascadeDetectionsRows;

    /// <summary>Gates of the Detections page's per-type groups (type and view together).</summary>
    public bool TalbotDetectionsRows => IsTalbotCarpet && IsTalbotDetections;
    public bool SlitCascadeDetectionsRows => IsSlitCascade && IsSlitCascadeDetections;

    private static readonly string[] s_physicsTabFlags =
    {
        nameof(TalbotDetectionsRows), nameof(SlitCascadeDetectionsRows),
        nameof(BasSystemTab), nameof(BasLaunchTab), nameof(BasViewTab), nameof(BasIntegrationTab),
        nameof(GoSceneTab), nameof(GoCameraTab), nameof(GoSkyTab), nameof(GoIntegrationTab), nameof(GoColourTab),
        nameof(WvSourceTab), nameof(WvViewTab), nameof(WvDetectionsTab),
    };

    /// <summary>Re-evaluate the tab flags and pictures after any change (a view switch can
    /// empty or fill a tab, e.g. Three-Body's Launch tab is Fates-only).</summary>
    private void RaisePhysicsDerived()
    {
        if (Template is not (ParamsTemplate.PhysicsBasins or ParamsTemplate.GravityOptics or ParamsTemplate.PhysicsWaves))
            return;
        foreach (var n in s_physicsTabFlags) this.RaisePropertyChanged(n);
        if (IsThreeBodyBasins) this.RaisePropertyChanged(nameof(ThreeBodyGeometry));
        if (IsTalbotCarpet) this.RaisePropertyChanged(nameof(TalbotProfileSamples));
    }

    // ── Three-body geometry (provider: Engine ThreeBodySystem) ─────────────

    /// <summary>Lagrange points L1..L5 for a mass ratio (set by the bootstrap).</summary>
    public static Func<double, (double X, double Y)[]>? LagrangePointsProvider { get; set; }

    /// <summary>The effective potential Omega(mu, x, y) (set by the bootstrap).</summary>
    public static Func<double, double, double, double>? ThreeBodyOmegaProvider { get; set; }

    private ThreeBodyGeometry? _tbGeometry;

    /// <summary>The diagram's geometry for the current mass ratio; null without providers.</summary>
    public ThreeBodyGeometry? ThreeBodyGeometry
    {
        get
        {
            double mu = _p.ThreeBodyMassRatio;
            if (_tbGeometry is { } g && g.Mu == mu) return g;
            if (LagrangePointsProvider is not { } lp || ThreeBodyOmegaProvider is not { } om) return null;
            var pts = lp(mu);
            var c = new double[pts.Length];
            for (int i = 0; i < pts.Length; i++) c[i] = 2 * om(mu, pts[i].X, pts[i].Y);   // C = 2 Omega at rest
            return _tbGeometry = new ThreeBodyGeometry(mu, pts, c, (x, y) => om(mu, x, y));
        }
    }

    // ── Talbot grating profile (provider: Engine TalbotCarpetCalculator) ───

    /// <summary>|psi(xi, 0)| sampled over two periods for the given parameters (set by the bootstrap).</summary>
    public static Func<FractalParameters, int, double[]>? TalbotProfileProvider { get; set; }

    /// <summary>The grating profile the carpet propagates, for the Source tab's plot.</summary>
    public double[]? TalbotProfileSamples => IsTalbotCarpet ? TalbotProfileProvider?.Invoke(_p, 240) : null;
}
