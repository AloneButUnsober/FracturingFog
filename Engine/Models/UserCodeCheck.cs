// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Engine/Models/UserCodeCheck.cs (#2388)
//
// Does the user's own text (equation, potential, Hamiltonian, system) compile? The calculators
// draw a flat frame when it does not and keep the reason to themselves, which is right for the
// live view and wrong for a file: a render to disk asks here first.

using System;
using FracturingFog.Calculators;
using FracturingFog.Scattering;

namespace FracturingFog.Models
{
    public static class UserCodeCheck
    {
        /// <summary>True when the family draws from a text the user wrote.</summary>
        public static bool Applies(FractalType t)
            => UserCodeSource.IsUserCode(t) || t is FractalType.UserPotentialBasins or FractalType.UserHamiltonianBasins
                or FractalType.UserSystemBasins or FractalType.UserSystemVolume;

        /// <summary>True when there is no equation text at all (the frame is blank, but nothing is wrong
        /// with the text). A User Bulb with a chain, and a User Equation in potential mode, have one.</summary>
        public static bool IsMissing(FractalType t, FractalParameters p)
            => UserCodeSource.IsUserCode(t)
                && string.IsNullOrWhiteSpace(UserCodeSource.SourceOf(t, p))
                && !(t == FractalType.UserBulb && p.UserBulbChain is { Count: > 0 })
                && !(t == FractalType.UserEquation && !string.IsNullOrWhiteSpace(p.UserEquationPotential));

        /// <summary>Why this view can't be drawn, or null when its text compiles (or is missing, see
        /// <see cref="IsMissing"/>). <paramref name="ignored"/>: a side expression (z0 seed, bailout
        /// condition, DE or distance body) that does not compile; the frame is drawn without it.</summary>
        public static string? Error(FractalType t, FractalParameters p, out string? ignored)
        {
            ignored = null;
            if (!Applies(t) || IsMissing(t, p)) return null;
            try
            {
                switch (t)
                {
                    case FractalType.UserEquation:
                        if (p.UserEquationPotential?.Trim() is { Length: > 0 } phi)
                        {
                            string? why = RealNewtonModel.For(phi).Error;
                            if (why == null) RealNewtonModel.TryParseRoots(p.UserEquationNewtonRoots, out _, out why);
                            return why;
                        }
                        var ue = new UserEquationCalculator(1, 1) { FractalParameters = p };
                        ue.Compile(p.UserEquationSource!);
                        if (!ue.IsCompiled) return Reason(ue.LastError);
                        ignored = Side("z0 seed", p.UserEquationSeed) ?? Side("bailout condition", p.UserEquationBailoutCondition);
                        return null;
                    case FractalType.Sandbox:
                        var sb = new SandboxCalculator(1, 1) { FractalParameters = p };
                        sb.Compile(p.SandboxSource!);
                        if (!sb.IsCompiled) return Reason(sb.LastError);
                        ignored = Side("bailout condition", p.UserEquationBailoutCondition);
                        return null;
                    case FractalType.UserBulb:
                        var ub = new UserBulbCalculator(1, 1) { FractalParameters = p };
                        ub.Compile(p.UserBulbSource ?? string.Empty);
                        if (!ub.IsCompiled) return Reason(ub.LastError);
                        if (!string.IsNullOrEmpty(ub.LastError)) ignored = ub.LastError;
                        return null;
                    case FractalType.UserPotentialBasins: return UserPotentialScene.Build(p).Model.Error;
                    case FractalType.UserHamiltonianBasins: return UserHamiltonianScene.Build(p).Model.Error;
                    default: return UserSystemScene.Build(p).Model.Error;
                }
            }
            catch (Exception ex)
            {
                return Reason(ex.Message);
            }
        }

        public static string? Error(FractalType t, FractalParameters p) => Error(t, p, out _);

        /// <summary>The same for a saved region, with its own parameters.</summary>
        public static string? Error(FractalRegion region)
        {
            if (!Applies(region.FractalType)) return null;
            var p = new FractalParameters();
            region.ApplyHeadlessParams(p);
            region.ApplyFamilyParams(p);
            return Error(region.FractalType, p);
        }

        private static string Reason(string? s) => string.IsNullOrWhiteSpace(s) ? "the text does not compile" : s;

        private static string? Side(string what, string? source)
        {
            if (string.IsNullOrWhiteSpace(source)) return null;
            try { SandboxExpression.Parse(source.Trim()); return null; }
            catch (Exception ex) { return $"{what}: {ex.Message}"; }
        }
    }
}
