// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// UserSystemCloud.cs (#2268, epic #2159 C8 — the Math Plane `cloud` statement)
//
// The points of many launches of one User System: every iteration of a map, or the section samples of
// differential equations (`section every`, or the statement's every=T key, which is that rule). Each launch
// is the User System's own trace (UserSystemScene), so its points, exits and fate are the ones the basin
// render computes for that launch.
//
// Launches: one at (A, B), or `launches` of them at the cell centres of a grid over the box from (A, B) to
// (A2, B2), row by row.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.Models;

namespace FracturingFog.Scattering;

/// <summary>#2268 — the points of a <c>cloud</c> object, per launch, before any map or view.</summary>
public sealed class UserSystemCloudPoints
{
    /// <summary>Per launch: x, y pairs in the drawn plane.</summary>
    public double[][] Launches { get; init; } = Array.Empty<double[]>();
    /// <summary>Per launch: its fate, or -1.</summary>
    public int[] Fates { get; init; } = Array.Empty<int>();
    public long Points { get; init; }
    /// <summary>A launch stopped at the point limit instead of its own end.</summary>
    public bool Cut { get; init; }
    /// <summary>The system's error when it does not build (no points then).</summary>
    public string? Error { get; init; }
}

/// <summary>#2268 — builds the points of a <c>cloud</c> object (see file header).</summary>
public static class UserSystemCloud
{
    /// <summary>The launch point of launch <paramref name="k"/> of <paramref name="n"/> over the box.</summary>
    public static (double A, double B) LaunchAt(MathPlaneObject o, int k, int n)
    {
        double a = o.Coords[0], b = o.Coords[1];
        if (o.Coords.Count < 4) return (a, b);
        double w = o.Coords[2] - a, h = o.Coords[3] - b;
        int nx = w == 0 ? 1 : h == 0 ? n : Math.Clamp((int)Math.Round(Math.Sqrt(n * Math.Abs(w / h))), 1, n);
        int ny = (n + nx - 1) / nx;
        return (a + (k % nx + 0.5) * w / nx, b + (k / nx + 0.5) * h / ny);
    }

    public static UserSystemCloudPoints Build(MathPlaneObject o, CancellationToken ct = default)
    {
        var p = new FractalParameters();
        MathPlaneUserSystem.Apply(o, 0, p);
        var keys = MathPlaneUserSystem.CloudOf(o);
        if (keys.Every > 0) p.UserSysText += FormattableString.Invariant($"\nsection every {keys.Every:R}");
        var scene = UserSystemScene.Build(p);
        if (scene.Model.Error is { } err) return new UserSystemCloudPoints { Error = err };

        int n = keys.Launches, limit = Math.Max(1, MathPlaneUserSystem.MaxCloudPoints / n);
        var axes = MathPlaneUserSystem.PlotIndices(o, 0, 2);
        var points = new double[n][];
        var fates = new int[n];
        long total = 0;
        int cut = 0;
        Parallel.For(0, n, new ParallelOptions { CancellationToken = ct }, k =>
        {
            var (a, b) = LaunchAt(o, k, n);
            var rec = new Recorder { Xy = new List<double>(), X = axes[0], Y = axes[1], Skip = keys.Skip, Limit = limit };
            UserSystemOutcome end;
            if (scene.Model.IsMap)
            {
                Span<double> s = stackalloc double[ScatteringIntegrator.MaxDimension];
                end = scene.Trace(a, b, s, ref rec);
            }
            else
            {
                // One sample past the limit tells a cut launch from one that just fits.
                foreach (var q in scene.SectionTrace(a, b, (int)Math.Min(int.MaxValue, (long)limit + keys.Skip + 1), out end))
                    rec.Add(q.AsSpan(1), q[0]);
            }
            if (rec.Full) Interlocked.Exchange(ref cut, 1);
            points[k] = rec.Xy.ToArray();
            fates[k] = end.Valid ? end.Gate : -1;
            Interlocked.Add(ref total, rec.Xy.Count / 2);
        });
        return new UserSystemCloudPoints { Launches = points, Fates = fates, Points = total, Cut = cut != 0 };
    }

    private struct Recorder : IPathRecorder
    {
        public List<double> Xy;
        public int X, Y, Skip, Limit;
        public bool Full;
        private int _n;

        /// <summary>A map's states come in order from iteration 0.</summary>
        public void Record(ReadOnlySpan<double> state) => Add(state, _n);

        public void Add(ReadOnlySpan<double> state, double t)
        {
            if (_n++ < Skip) return;
            double x = X < 0 ? t : state[X], y = Y < 0 ? t : state[Y];
            if (!double.IsFinite(x) || !double.IsFinite(y)) return;
            if (Xy.Count >= 2L * Limit) { Full = true; return; }
            Xy.Add(x); Xy.Add(y);
        }
    }
}
