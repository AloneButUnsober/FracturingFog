// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Export/RaymarchMeshSampler.cs
//
// Builds a CPU distance-estimator for any 3D distance-estimation raymarcher so
// UserBulbMeshExporter's marching-cubes / voxel export works for the whole
// family, not just the User Bulb (#101). The exporter core is already DE-
// agnostic (it takes a SampleDistance delegate); the only thing that was
// UserBulb-specific was *obtaining* the DE. This factory closes that gap.
//
// Each arm mirrors the DE-parameter derivation the matching calculator does at
// the top of its Calculate(): the raymarch scenes live in object space centred
// on the origin, so the DE here is in that same space — sample a cube of side
// 2*range about (0, 0, 0). If a calculator changes how it derives its DE
// params, update the matching arm (kept in one place so a new fractal is one
// switch arm, not a scatter of edits).
//
// UserBulb is intentionally excluded: its DE needs the compiled user kernel,
// which only the render host holds. The host supplies that sampler directly
// (FractalRenderHost.SampleUserBulbDE) — see AvaloniaShellBootstrap.

using System;

using FracturingFog.Models;
using FracturingFog.Rendering.Lighting;

namespace FracturingFog.Export;

/// <summary>
/// Object-space DE factory for the 3D raymarcher family. See file header.
/// </summary>
public static class RaymarchMeshSampler
{
    /// <summary>True when <see cref="For"/> can build a mesh sampler for this
    /// type. UserBulb is excluded (compiled-kernel DE — host supplies it).</summary>
    public static bool IsMeshExportable(FractalType type)
        => FracturingFog.Models.MeshExportCapabilities.IsMeshExportable(type);

    /// <summary>
    /// Builds the object-space distance estimator for <paramref name="type"/>,
    /// or <c>null</c> if it isn't a supported raymarcher. The estimate is
    /// centred on the origin — pass this to <see cref="UserBulbMeshExporter"/>
    /// with centre (0, 0, 0) and a range from <see cref="SuggestedRange"/>.
    /// </summary>
    public static IDistanceEstimator? For(FractalType type, FractalParameters p)
    {
        switch (type)
        {
            case FractalType.Mandelbulb:
                return new MandelbulbDe(p.BulbPower, Math.Max(2, p.BulbIterations));

            case FractalType.Mandelbox:
            {
                double fixedR = Math.Max(1e-3, p.MandelboxFixedRadius);
                double minR   = Math.Max(1e-3, p.MandelboxMinRadius);
                double bail   = Math.Max(16.0, p.MandelboxBailout);
                return new MandelboxCalculator.De(
                    p.MandelboxScale, fixedR * fixedR, minR * minR, bail * bail,
                    Math.Max(2, p.MandelboxIterations));
            }

            case FractalType.AmazingOctahedron:   // #2229: the struct the picture marches
                return AmazingOctahedronDe.From(p);

            case FractalType.QuaternionJulia:
                return new QuatJuliaCalculator.De(
                    p.QJuliaSliceW, p.QJuliaCX, p.QJuliaCY, p.QJuliaCZ, p.QJuliaCW,
                    Math.Max(4.0, p.QJuliaBailout), Math.Max(2, p.QJuliaIterations));

            case FractalType.QuaternionMandelbrot:
                return new QuatMandelbrotCalculator.De(
                    p.QMandelSliceZ, p.QMandelSliceW,
                    Math.Max(4.0, p.QMandelBailout), Math.Max(2, p.QMandelIterations));

            case FractalType.BicomplexMandelbrot:
                return new BicomplexMandelbrotCalculator.De(
                    p.BicomplexSliceW, p.BicomplexSliceAxis,
                    Math.Max(4.0, p.BicomplexBailout), Math.Max(2, p.BicomplexIterations));

            case FractalType.Coquaternion:
                // Same arguments as CoquaternionMandelbrotCalculator.Calculate
                // (CoquaternionBailout is already |t|²), so print = picture.
                return new CoquaternionMandelbrotCalculator.De(
                    p.CoquaternionSliceW,
                    Math.Max(4.0, p.CoquaternionBailout), Math.Max(2, p.CoquaternionIterations));

            case FractalType.Kleinian:
            {
                // #874 (S1) — build the group via the shared factory (byte-identical
                // tetrahedral preset) so the mesh DE and the render DE cannot drift.
                double scaleK = Math.Max(0.25, p.KleinianSphereScale);
                int deIter = Math.Max(2, p.KleinianIterations);
                var group = p.KleinianPreset == KleinianPreset.Custom
                    ? KleinianGroup.FromSpheres(p.KleinianCustomSpheres, deIter)
                    : KleinianGroup.FromPreset(p.KleinianPreset, scaleK, p.KleinianNecklaceCount, deIter);
                group = group.WithRotation(new KleinianRotation(
                    p.KleinianRotationAngle * (Math.PI / 180.0),
                    p.KleinianRotationAxisX, p.KleinianRotationAxisY, p.KleinianRotationAxisZ));
                return new KleinianCalculator.De(group.ToArray(), deIter, group.Rotation);
            }

            case FractalType.Kifs:
            {
                var fold = p.KifsFold;
                double scale = KifsCalculator.ResolveScale(fold, p.KifsScale);   // #1197
                double ox = p.KifsOffsetX, oy = p.KifsOffsetY, oz = p.KifsOffsetZ;
                int iter = Math.Max(2, p.KifsIterations);
                return new DelegateDeAdapter((x, y, z) =>
                    KifsCalculator.ProbeDE(fold, x, y, z, scale, ox, oy, oz, iter));
            }

            case FractalType.Julibrot:
            {
                // #972 — same DE as the render (slab-clipped), so print = picture.
                double bail = Math.Max(4.0, p.DualOrbitVolumeBailout);
                return new DualOrbitVolumeCalculator.De(
                    p.DualOrbitVolumeSXCenter, p.DualOrbitVolumeSY, bail * bail,
                    Math.Max(4, p.DualOrbitVolumeIterations), Math.Max(0.05, p.DualOrbitVolumeHalfHeight));
            }

            default:
                return null;
        }
    }

    /// <summary>
    /// Object-space half-extent that bounds the fractal for the export cube.
    /// Mirrors each Calculate()'s setRadius so marching cubes doesn't clip the
    /// surface. Types whose set fits in the unit-2 ball return 2.0.
    /// </summary>
    public static double SuggestedRange(FractalType type, FractalParameters p) => type switch
    {
        FractalType.Mandelbox => 2.0 * Math.Abs(p.MandelboxScale) + 2.0,
        FractalType.AmazingOctahedron => AmazingOctahedronDe.MeshRange(p),   // #2229
        FractalType.Kleinian  => Math.Max(0.25, p.KleinianSphereScale)
                                 * (Math.Sqrt(3.0) + Math.Sqrt(2.0)),
        // #972 — c-plane layers fit |c| <= 2; the slab spans +/- half-height in Y.
        FractalType.Julibrot => Math.Max(2.2, p.DualOrbitVolumeHalfHeight + 0.1),
        _ => 2.0,
    };
}
