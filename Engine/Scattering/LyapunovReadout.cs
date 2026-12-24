// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// LyapunovReadout.cs (#2234): one launch of a physics family, traced as its pixel is, with every column of
// LyapunovSpectrum.cs beside it. The launch is the point under the centre of the view.

using System;
using System.Collections.Generic;
using System.Linq;

using FracturingFog.Models;

namespace FracturingFog.Scattering;

public static class LyapunovReadout
{
    /// <summary>Measure the launch at the centre of a view (view coordinates, y down); null for a type or view
    /// without launches (<see cref="LyapunovReport.Has"/>).</summary>
    public static LyapunovReport? AtViewCentre(FractalType type, FractalParameters p, double centerX, double centerY)
    {
        ArgumentNullException.ThrowIfNull(p);
        if (!LyapunovReport.Has(type, p)) return null;
        double a = centerX, b = -centerY;
        var chaos = ChaosTrace.ForThread.Clear().Want(ScatteringIntegrator.MaxDimension, launchPlane: true);
        var s = new double[ScatteringIntegrator.MaxDimension];
        switch (type)
        {
            case FractalType.HenonHeilesBasins: { var o = HenonHeilesScene.Build(p).Trace(a, b, s, chaos); return Of(o.Valid, o.Exit, o.Steps); }
            case FractalType.ThreeBodyBasins: { var o = ThreeBodyScene.Build(p).Trace(a, b, s, chaos); return Of(o.Valid, o.Gate, o.Steps); }
            case FractalType.SpinningBinaryBasins: { var o = SpinningBinaryScene.Build(p).Trace(a, b, s, chaos); return Of(true, o.Gate, o.Steps); }
            case FractalType.MagnetisedBlackHole: { var o = MagnetisedBhScene.Build(p).Trace(a, b, s, chaos); return Of(o.Valid, o.Gate, o.Steps); }
            case FractalType.MixmasterBasins: { var o = MixmasterScene.Build(p).Trace(a, b, s, chaos); return Of(o.Valid, o.Gate, o.Steps); }
            case FractalType.BlackHoleRingOrbits:
            {
                var scene = BhRingScene.Build(p);
                b /= scene.VelocityScale;
                if (!scene.LaunchState(a, b, s)) return Of(false, -1, 0);
                chaos.Begin(scene.Tangent, s);
                chaos.BeginPlane(scene, a, b);
                var sys = scene.System(scene.FateTime);
                var settings = scene.Settings;
                var o = ChaosIntegrator.Trace(ref sys, s, in settings, chaos);
                return Of(true, sys.Gate, o.Steps);
            }
            case FractalType.UserPotentialBasins:
            {
                var scene = UserPotentialScene.Build(p);
                if (scene.Model.Error is { } error) return Failed(error);
                var o = scene.Trace(a, b, s, chaos); return Of(o.Valid, o.Gate, o.Steps);
            }
            case FractalType.UserHamiltonianBasins:
            {
                var scene = UserHamiltonianScene.Build(p);
                if (scene.Model.Error is { } error) return Failed(error);
                var o = scene.Trace(a, b, s, chaos); return Of(o.Valid, o.Gate, o.Steps);
            }
            case FractalType.UserSystemBasins:
            {
                var scene = UserSystemScene.Build(p);
                if (scene.Model.Error is { } error) return Failed(error);
                bool tangent = scene.Tangent != null;   // too large to differentiate: the drifts only
                scene.Model.TangentOrNull(out string? why);
                var o = scene.Trace(a, b, s, tangent ? chaos : null);
                var drifts = new List<LyapunovDrift>();
                if (o.HasDrift) drifts.Add(new("energy", o.EnergyDrift));
                for (int k = 0; o.HasInvariants && k < scene.Model.InvariantCount; k++) drifts.Add(new(scene.Model.System!.Invariants[k].Name, o.InvariantDrifts[k]));
                return Of(o.Valid, o.Gate, o.Steps, scene.Model.IsMap, drifts) with { Why = tangent ? "" : why ?? "" };
            }
            default: return null;
        }

        LyapunovReport Failed(string error) => new(a, b, false, error, -1, 0, 0, false, Array.Empty<double>(), double.NaN, double.NaN, double.NaN, Array.Empty<LyapunovDrift>());

        LyapunovReport Of(bool valid, int fate, int steps, bool map = false, IReadOnlyList<LyapunovDrift>? drifts = null)
        {
            if (!valid) return Failed("not a launch.");
            var v = chaos.Values;
            return new(a, b, true, chaos.Time > 0 ? "" : "its outcome is decided at the launch, so there is no orbit to measure.", fate, chaos.Time, steps, map,
                Enumerable.Range(1, chaos.ExponentCount).Select(chaos.Exponent).ToArray(), v.Megno, v.Fli, v.FtlePlane, drifts ?? Array.Empty<LyapunovDrift>());
        }
    }
}
