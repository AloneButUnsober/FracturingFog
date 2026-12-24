// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2235 — a check of the fixed-step methods of a system text (FAM_FIXED, OdeKernelSource) on a GPU backend, against the
// CPU integrator (FixedStepIntegrator): fate, step count, time and final state of each launch. A fixed step has no error
// estimate that could hide a difference, so fp64 must take exactly the same steps. A kernel never measured starts at 16
// steps per pass, so every trace is also saved and resumed. Used by Server.Tests (Vulkan) and --odegpuprobe fixed (every
// backend).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.Scattering;

namespace FracturingFog.Calculators.Gpu;

/// <summary>#2235 — see the file header.</summary>
public static class FixedStepGpuCheck
{
    /// <summary>Name, text, time limit. Regular motion mostly: on a chaotic orbit fp32 and fp64 part whatever the method.</summary>
    public static readonly IReadOnlyList<(string Name, string Text, double MaxTime)> Systems = new[]
    {
        ("pendulum", "state q p\nq' = p\np' = -sin(q)\nmethod verlet step 0.05\nexit 0 if abs(q) > 4\nclassify p > 0 ? 1 : 2", 20.0),
        ("two halves in 4D", "state x y u v\nlaunch x y\ninit u = 0.3\ninit v = 0.8\nx' = u\ny' = v\nu' = -x/(x^2 + y^2 + 0.3)\nv' = -y/(x^2 + y^2 + 0.3)\nmethod symplectic4 step 0.1\nexit 0 if x > 2\nexit 1 if x < -2\nclassify y > 0 ? 2 : 3", 15),
        ("pushed by t", "state q p\nq' = p\np' = -q + 0.5*cos(1.3*t)\nmethod symplectic4 step 0.07\nclassify q > 0 ? 1 : 0", 20),
        ("drift reads t", "state q p\nq' = p*(1 + 0.2*sin(t))\np' = -q\nmethod verlet step 0.03\nclassify q > 0 ? 1 : 0", 20),
        ("mixed energy", "state q p\nhamiltonian H = (1 + q^2)*(1 + p^2)/2\nmethod midpoint step 0.02\nexit 0 if abs(q) > 2.5\nclassify p > 0 ? 1 : 2", 5),
        ("midpoint with t", "state q p\nq' = p\np' = -sin(q) - 0.1*p + 0.4*cos(t)\nmethod midpoint step 0.05\nclassify q > 0 ? 1 : 0", 20),
        ("sections", "state q p\nparam w = 0.7 [0.1, 5]\nq' = p\np' = -q + 0.3*cos(w*t)\nmethod verlet step 0.1\nsection every 2*pi/w\nattractor A at 0 0 radius 0.6 for 2*pi/w\nclassify q > 0 ? 1 : 2", 40),
        ("step from a parameter", "state q p\nparam h = 0.04 [0.001, 1]\nlet s = h/2\nq' = p\np' = -q^3\nmethod verlet step s\nclassify q > 0 ? 1 : 0", 10),
    };

    /// <summary>The scene of a text, with its parameters at the text's own defaults.</summary>
    public static UserSystemScene Scene(string text, double maxTime)
    {
        var m = UserSystemModel.For(text);
        if (m.Error != null) throw new ArgumentException(m.Error, nameof(text));
        double At(int i) => i < m.System!.Params.Count ? m.System.Params[i].Value : 0;
        return UserSystemScene.Build(new FractalParameters
        {
            UserSysText = text, UserSysMaxTime = maxTime, UserSysMaxStep = 1.0, UserSysStepBudget = 1_000_000,
            UserSysP0 = At(0), UserSysP1 = At(1), UserSysP2 = At(2),
        });
    }

    /// <summary>A side x side grid of launches over most of the unit box, those that need a trace.</summary>
    public static List<(double A, double B)> Launches(UserSystemScene scene, int side)
    {
        var s = new double[ScatteringIntegrator.MaxDimension];
        return Enumerable.Range(0, side * side).Select(i => (-1.45 + 2.95 * (i % side) / side, -1.45 + 2.95 * (i / side) / side))
            .Where(l => scene.NeedsIntegration(l.Item1, l.Item2, s)).ToList();
    }

    /// <summary>The job of these launches; throws when the system has no GPU form.</summary>
    public static OdeJob JobOf(UserSystemScene scene, bool single, IReadOnlyList<(double A, double B)> launches)
    {
        var job = UserSystemGpu.Job(scene, single, out var refusal) ?? throw new InvalidOperationException(refusal);
        int dim = job.Family.Dimension;
        return new OdeJob
        {
            Family = job.Family, FamilyParams = job.FamilyParams, RelTol = job.RelTol, AbsTol = job.AbsTol,
            InitialStep = job.InitialStep, MaxSteps = job.MaxSteps, Count = launches.Count, Single = single,
            Launches = (first, n, dst) =>
            {
                var s = new double[ScatteringIntegrator.MaxDimension];
                for (int i = 0; i < n; i++) { scene.LaunchState(launches[first + i].A, launches[first + i].B, s); Array.Copy(s, 0, dst, i * dim, dim); }
            },
        };
    }

    /// <summary>Every system on <paramref name="k"/> against the CPU: one line each, and how many failed. In fp32 one launch
    /// in 50 may differ (an orbit that grazes an exit line or a ball); in fp64 none.</summary>
    public static (List<string> Lines, int Failures) Check(IOdeTraceKernel k, bool single, CancellationToken ct = default)
    {
        var lines = new List<string>();
        int failures = 0;
        foreach (var (name, text, maxTime) in Systems)
        {
            var scene = Scene(text, maxTime);
            var launches = Launches(scene, 14);
            var clock = Stopwatch.StartNew();
            var r = k.Trace(JobOf(scene, single, launches), ct);
            double ms = clock.Elapsed.TotalMilliseconds;
            string head = $"{(single ? "fp32" : "fp64")} {name} ({ms:0} ms)";
            if (r == null) { lines.Add($"{head}: FAIL: {k.LastError}"); failures++; continue; }
            var s = new double[ScatteringIntegrator.MaxDimension];
            int fates = 0, steps = 0, off = 0;
            double worstT = 0, worstY = 0;
            var seen = new HashSet<int>();
            for (int i = 0; i < launches.Count; i++)
            {
                var c = scene.Trace(launches[i].A, launches[i].B, s);
                var g = UserSystemGpu.OutcomeOf(scene, r, i);
                seen.Add(c.Gate);
                if (g.Gate != c.Gate) fates++;
                if (g.Steps != c.Steps) steps++;
                if (g.Gate != c.Gate || g.Steps != c.Steps) continue;
                worstT = Math.Max(worstT, Math.Abs(g.Time - c.Time));
                double y = 0;
                for (int q = 0; q < scene.Model.N; q++) y = Math.Max(y, Math.Abs(r.Final[i * scene.Model.Dimension + q] - s[q]) / Math.Max(1, Math.Abs(s[q])));
                worstY = Math.Max(worstY, y);
                if (!(y <= (single ? 2e-3 : 1e-9))) off++;
            }
            int allowed = single ? launches.Count / 50 : 0;
            bool bad = launches.Count < 100 || seen.Count < 2 || fates > allowed || steps > allowed || off > allowed || !(worstT <= (single ? 2e-5 : 1e-11));
            if (bad) failures++;
            lines.Add($"{head}: {launches.Count} launches, fates {string.Join(' ', seen.Order())}; off: {fates} fates, {steps} step counts, {off} states; worst time {worstT:E1}, state {worstY:E1}{(bad ? " FAIL" : "")}");
        }
        return (lines, failures);
    }
}
