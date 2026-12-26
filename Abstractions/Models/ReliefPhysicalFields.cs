// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Models/ReliefPhysicalFields.cs (#2282)
//
// Which physics families can give Relief 3D a physical field as its height, and what that field
// is. One table for the inspector's status row, the batch warning and the calculators, so what
// the panel says and what the frame does cannot differ. The fields themselves are computed by
// the calculators (Engine, IPhysicalFieldSource).

namespace FracturingFog.Models;

/// <summary>#2282 — the physical height fields of the physics families.</summary>
public static class ReliefPhysicalFields
{
    /// <summary>What the field is for this view, or null when the view has none
    /// (<see cref="Refusal"/> says why; Relief 3D then uses the smooth height).</summary>
    public static string? Describe(FractalType type, FractalParameters p, PhysicalHeightField field)
        => field == PhysicalHeightField.Time ? DescribeTime(type, p) : DescribePotential(type, p);

    private static string? DescribePotential(FractalType type, FractalParameters p) => type switch
    {
        FractalType.ThreeBodyBasins => "effective potential -Omega(x, y): hills at L4 and L5, passes at L1 to L3, wells at the two bodies",
        FractalType.HenonHeilesBasins => p.HenonHeilesView == HenonHeilesView.Section
            ? "energy V(0, y) + py^2/2 on the section" : "potential V(x, y): a bowl with three passes at 1/6",
        FractalType.UserPotentialBasins => p.UserPotentialView == UserPotentialView.Section
            ? "energy V(0, y) + py^2/2 on the section" : "your potential V(x, y)",
        FractalType.MagnetisedBlackHole when p.MagBhView == MagnetisedBhView.Meridional
            => "effective potential U(R, z) at the launch angular momentum",
        FractalType.UserEquation when HasRealPotential(p) => "your potential Phi(x, y)",
        _ => null,
    };

    private static string? DescribeTime(FractalType type, FractalParameters p) => type switch
    {
        FractalType.ThreeBodyBasins => p.ThreeBodyView == ThreeBodyView.LagrangeBasins ? "Newton iterations" : "time to the fate",
        FractalType.HenonHeilesBasins or FractalType.UserPotentialBasins => "escape time",
        FractalType.UserHamiltonianBasins or FractalType.UserSystemBasins or FractalType.MagnetisedBlackHole => "time to the outcome",
        FractalType.SpinningBinaryBasins => "orbits to the outcome",
        FractalType.MixmasterBasins => "time to the exit",
        FractalType.BlackHoleRingOrbits when p.BhRingView == BlackHoleRingView.Fates => "time to the fate",
        FractalType.BlackHoleShadow when p.BlackHoleChannel is BlackHoleChannel.Fate or BlackHoleChannel.Delay => "delay of the escaping light",
        FractalType.UserEquation when HasRealPotential(p) => "Newton iterations",
        _ => null,
    };

    /// <summary>Why this view has no such field, or null when it has one.</summary>
    public static string? Refusal(FractalType type, FractalParameters p, PhysicalHeightField field)
    {
        if (Describe(type, p, field) != null) return null;
        bool other = Describe(type, p, field == PhysicalHeightField.Time ? PhysicalHeightField.Potential : PhysicalHeightField.Time) != null;
        string hint = !other ? "" : field == PhysicalHeightField.Time ? " (Potential works here)" : " (Time works here)";
        return $"this view has no {(field == PhysicalHeightField.Time ? "time" : "potential")} field{hint}";
    }

    private static bool HasRealPotential(FractalParameters p) => !string.IsNullOrWhiteSpace(p.UserEquationPotential);

    /// <summary>The limits the live frame last drew its physical height between, for the switch from automatic
    /// to fixed limits. Null when the live frame has not drawn one.</summary>
    public sealed record LiveLimits(FractalType Type, PhysicalHeightField Field, double Min, double Max);

    /// <summary>Set by the render host after a live frame's height is built.</summary>
    public static LiveLimits? Live { get => System.Threading.Volatile.Read(ref s_live); set => System.Threading.Volatile.Write(ref s_live, value); }
    private static LiveLimits? s_live;
}
