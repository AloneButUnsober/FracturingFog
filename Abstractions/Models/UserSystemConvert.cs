// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// UserSystemConvert.cs (#2161, Physics DSL P1 — epic #2159)
//
// "Open as user system": User Potential (#1994) and User Hamiltonian (#1997) written as system text
// (Equations/RealSystem.cs) for the User System family (Engine/Scattering/UserSystem.cs). Lives in
// Abstractions so the params panel (UI.Avalonia, no Engine reference) can run it.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace FracturingFog.Models;

/// <summary>#2161 — "Open as user system": the sources of User Potential (#1994) and User Hamiltonian
/// (#1997) written as system text with the same launch, exits and integrator settings. What the system
/// language cannot say yet is listed in <c>notes</c> and as a comment in the text.</summary>
public static class UserSystemConvert
{
    // User Hamiltonian's variable names (Engine UserHamiltonianModel.Coordinates / Momenta).
    private static readonly string[] Coordinates = { "x", "y", "z", "w" };
    private static readonly string[] Momenta = { "px", "py", "pz", "pw" };

    private static string N(double v) => v.ToString("R", CultureInfo.InvariantCulture);

    /// <summary>The sector exit of User Potential / User Hamiltonian as an exit rule.</summary>
    private static string SectorExit(string radiusSquared, double exitRadius, int sectors, double offsetDeg, string x, string y)
    {
        string cond = $"{radiusSquared} > {N(exitRadius * exitRadius)}";
        if (sectors <= 1) return $"exit 0 if {cond}";
        return $"exit mod(round((atan2({y}, {x}) - {N(offsetDeg)}*pi/180)/(2*pi/{sectors})), {sectors}) if {cond}";
    }

    /// <summary>User Potential → system text; the integrator settings are copied to <paramref name="target"/>.</summary>
    public static string FromUserPotential(FractalParameters p, FractalParameters target, out IReadOnlyList<string> notes)
    {
        var list = new List<string>();
        var sb = new StringBuilder();
        sb.AppendLine("// Converted from User Potential (#1994)");
        sb.AppendLine("state x y vx vy");
        double e = double.IsFinite(p.UserPotentialEnergy) ? Math.Clamp(p.UserPotentialEnergy, -1e6, 1e6) : 0.25;
        sb.AppendLine($"param E = {N(e)}");
        sb.AppendLine($"potential V = {OneLine(p.UserPotentialSource)}");
        if (p.UserPotentialRotating)
        {
            sb.AppendLine("vx' += 2*vy      // rotating frame: Coriolis");
            sb.AppendLine("vy' += -2*vx");
        }
        if (p.UserPotentialView == UserPotentialView.Section)
        {
            sb.AppendLine("launch y vy       // the section x = 0");
            sb.AppendLine("init vx = sqrt(2*(E - V - 0.5*vy*vy))");
        }
        else
        {
            sb.AppendLine("launch x y");
            sb.AppendLine("let speed = sqrt(2*(E - V))");
            switch (p.UserPotentialLaunch)
            {
                case HenonHeilesLaunch.Radial:
                    sb.AppendLine("let r = sqrt(x*x + y*y)");
                    sb.AppendLine("init vx = r > 0 ? speed*(x/r) : speed");
                    sb.AppendLine("init vy = r > 0 ? speed*(y/r) : 0");
                    break;
                case HenonHeilesLaunch.FixedAngle:
                    double a = (double.IsFinite(p.UserPotentialLaunchAngle) ? p.UserPotentialLaunchAngle : 0.0) * Math.PI / 180.0;
                    sb.AppendLine($"init vx = speed*{N(Math.Cos(a))}");
                    sb.AppendLine($"init vy = speed*{N(Math.Sin(a))}");
                    break;
                default:
                    sb.AppendLine("let r = sqrt(x*x + y*y)");
                    sb.AppendLine("init vx = r > 0 ? speed*(-y/r) : speed");
                    sb.AppendLine("init vy = r > 0 ? speed*(x/r) : 0");
                    break;
            }
        }
        sb.AppendLine("energy = (vx^2 + vy^2)/2 + V");
        if (!string.IsNullOrWhiteSpace(p.UserPotentialExitIf))
        {
            sb.AppendLine($"let exitrule = {OneLine(p.UserPotentialExitIf)}");
            sb.AppendLine("exit exitrule if exitrule >= 0");
        }
        double radius = double.IsFinite(p.UserPotentialExitRadius) ? Math.Clamp(p.UserPotentialExitRadius, 1e-3, 1e6) : 2.0;
        double offset = double.IsFinite(p.UserPotentialSectorOffset) ? p.UserPotentialSectorOffset : 90.0;
        sb.Append(SectorExit("x*x + y*y", radius, Math.Clamp(p.UserPotentialSectors, 1, 16), offset, "x", "y"));
        CopySettings(target, p.UserPotentialMaxTime, p.UserPotentialTolerance, p.UserPotentialMaxStep);
        notes = list;
        return sb.ToString();
    }

    /// <summary>User Hamiltonian → system text; the integrator settings are copied to <paramref name="target"/>.</summary>
    public static string FromUserHamiltonian(FractalParameters p, FractalParameters target, out IReadOnlyList<string> notes)
    {
        var list = new List<string>();
        var sb = new StringBuilder();
        int n = Math.Clamp(p.UserHamDimension, 1, 4);
        var q = Coordinates.Take(n).ToArray();
        var pm = Momenta.Take(n).ToArray();
        sb.AppendLine("// Converted from User Hamiltonian (#1997)");
        sb.AppendLine("state " + string.Join(" ", q.Concat(pm)));
        bool solve = !string.IsNullOrWhiteSpace(p.UserHamSolveFor);
        if (solve) sb.AppendLine($"param h0 = {N(double.IsFinite(p.UserHamEnergy) ? p.UserHamEnergy : 0.0)}");
        sb.AppendLine($"hamiltonian H = {OneLine(p.UserHamSource)}");
        sb.AppendLine($"launch {p.UserHamAxisA?.Trim()} {p.UserHamAxisB?.Trim()}");
        foreach (var part in (p.UserHamFixed ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int eq = part.IndexOf('=');
            if (eq <= 0) { list.Add($"Fixed '{part}' is not name=expression; left out."); continue; }
            sb.AppendLine($"init {part[..eq].Trim()} = {part[(eq + 1)..].Trim()}");
        }
        if (solve)
            sb.AppendLine($"init {p.UserHamSolveFor.Trim()} {(p.UserHamSolveSign < 0 ? "<=" : ">=")} 0 where H = h0");
        if (!string.IsNullOrWhiteSpace(p.UserHamExitIf))
        {
            sb.AppendLine($"let exitrule = {OneLine(p.UserHamExitIf)}");
            sb.AppendLine("exit exitrule if exitrule >= 0");
        }
        if (p.UserHamProjectEvery > 0)
        {
            string note = $"Constraint projection every {p.UserHamProjectEvery} steps has no system-text form yet; the converted system runs without it.";
            list.Add(note);
            sb.AppendLine("// " + note);
        }
        double radius = double.IsFinite(p.UserHamExitRadius) ? Math.Clamp(p.UserHamExitRadius, 1e-3, 1e6) : 2.0;
        double offset = double.IsFinite(p.UserHamSectorOffset) ? p.UserHamSectorOffset : 90.0;
        string r2 = string.Join(" + ", q.Select(c => $"{c}*{c}"));
        sb.Append(SectorExit(r2, radius, Math.Clamp(p.UserHamSectors, 1, 16), offset, "x", n > 1 ? "y" : "0"));
        CopySettings(target, p.UserHamMaxTime, p.UserHamTolerance, p.UserHamMaxStep);
        notes = list;
        return sb.ToString();
    }

    private static void CopySettings(FractalParameters t, double maxTime, double tol, double maxStep)
    {
        double cap = double.IsFinite(maxTime) ? Math.Clamp(maxTime, 1.0, 100000.0) : 200.0;
        t.UserSysMaxTime = cap;
        t.UserSysTolerance = double.IsFinite(tol) ? Math.Clamp(tol, 1e-13, 1e-3) : 1e-8;
        t.UserSysMaxStep = double.IsFinite(maxStep) ? Math.Clamp(maxStep, 1e-4, 10.0) : 0.25;
        t.UserSysInitialStep = 0.05;
        t.UserSysStepBudget = (int)Math.Min(100_000_000, Math.Max(1000, cap / 1e-3));
    }

    /// <summary>A source as one statement: line breaks become spaces (a statement ends at a line
    /// break) and line comments become block comments, so the rest of the source is not swallowed.</summary>
    private static string OneLine(string? s)
    {
        var lines = (string.IsNullOrWhiteSpace(s) ? "0" : s).Split('\n').Select(l => l.TrimEnd('\r'));
        return string.Join(" ", lines.Select(l =>
        {
            int c = l.IndexOf("//", StringComparison.Ordinal);
            if (c < 0) return l;
            string note = l[(c + 2)..].Replace("*/", "* /", StringComparison.Ordinal).Trim();
            return l[..c] + (note.Length > 0 ? "/* " + note + " */" : "");
        })).Trim();
    }
}
