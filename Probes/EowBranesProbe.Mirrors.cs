// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2191 follow-up: the branes next to real mirror balls. Sweet, Ott & Yorke (Nature 399, 1999) stacked four mirror balls and photographed
// four exit basins with one common boundary. A brane without tension is a mirror too. Both are drawn here from the middle of the stack.
//   Branes  the end point, on the sphere at infinity, of a geodesic of hyperbolic space moves by the reflection in the circle of the brane it
//           meets. This space has no time, so these lines are not paths of light.
//   Balls   a straight ray in ordinary space, equal angles at a ball. A ball of radius sin(t) at distance 1 covers the same cap t.
// Prior art: Rossetto, de Andrade & Muller 2023 for Wada boundaries of geodesics on a hyperbolic pair of pants, the three-hole case;
// Lodge, Lyubich, Merenkov & Mukherjee 2023 for the gasket as the smallest closed set the reflections keep. Report: section 7.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.EowBranes;

namespace FracturingFog;

internal static partial class EowBranesProbe
{
    private readonly record struct Vec(double X, double Y, double Z)
    {
        public static Vec operator +(Vec a, Vec b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Vec operator -(Vec a, Vec b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Vec operator *(double s, Vec a) => new(s * a.X, s * a.Y, s * a.Z);
        public double Dot(Vec b) => X * b.X + Y * b.Y + Z * b.Z;
        public Vec Unit() => 1 / Math.Sqrt(Dot(this)) * this;

        /// <summary>The direction whose stereographic picture, from (0, 0, 1), is z.</summary>
        public static Vec FromPlane(Complex z) { double q = z.Real * z.Real + z.Imaginary * z.Imaginary; return new(2 * z.Real / (q + 1), 2 * z.Imaginary / (q + 1), (q - 1) / (q + 1)); }
        public Complex ToPlane() => new(X / (1 - Z), Y / (1 - Z));
    }

    /// <summary>What a ray did: the mirrors it met (two bits each, the first 30), how many, the first one, and the opening it left through (-1 = never).</summary>
    private readonly record struct Fate(ulong Word, int Steps, int First, int Exit)
    {
        public ulong Prefix(int k) => Word & ((1UL << 2 * k) - 1);
    }

    /// <summary>Three or four equal mirrors round the origin, as branes and as balls.</summary>
    private sealed class MirrorPair(double angle, Vec[] axes)
    {
        private readonly ReflectionGroup _group = ReflectionGroup.Caps(angle, [.. axes.Select(a => (a.X, a.Y, a.Z))]);
        private readonly double _r = Math.Sin(angle), _face = axes[0].Dot(axes[1]);
        public int N => axes.Length;

        // Opening k lies opposite mirror k.
        private int Opposite(Vec n) { int k = 0; for (int i = 1; i < axes.Length; i++) if (n.Dot(axes[i]) < n.Dot(axes[k])) k = i; return k; }

        public Fate Brane(Vec n, int max)
        {
            Complex z = n.ToPlane(); ulong word = 0; int first = -1, last = -1;
            for (int s = 0; s < max; s++)
            {
                int k = -1;
                for (int i = 0; i < axes.Length; i++) if (i != last && _group.Holes[i].Contains(z)) { k = i; break; }
                if (k < 0) return new(word, s, first, Opposite(Vec.FromPlane(z)));
                z = _group.Holes[k].Reflect(z); last = k;
                if (first < 0) first = k;
                if (s < 30) word |= (ulong)k << 2 * s;
            }
            return new(word, max, first, -1);
        }

        /// <summary>faces: the ray ends in the plane through the other balls' centres, as in MirrorSpheresCalculator (#1440), so outer sides do not count.</summary>
        public Fate Ball(Vec p, Vec d, int max, bool faces)
        {
            ulong word = 0; int first = -1, last = -1;
            for (int s = 0; s < max; s++)
            {
                int k = -1; double near = double.PositiveInfinity;
                for (int i = 0; i < axes.Length; i++)
                {
                    if (i == last) continue;
                    Vec m = p - axes[i]; double b = m.Dot(d), q = b * b - m.Dot(m) + _r * _r;
                    if (q <= 0) continue;
                    double t = -b - Math.Sqrt(q);
                    if (t > 1e-12 && t < near) { near = t; k = i; }
                }
                if (faces)
                {
                    int f = -1; double wall = double.PositiveInfinity;
                    for (int i = 0; i < axes.Length; i++)
                    {
                        double v = d.Dot(axes[i]); if (v >= 0) continue;
                        double t = (_face - p.Dot(axes[i])) / v;
                        if (t < wall) { wall = t; f = i; }
                    }
                    if (wall < near) return new(word, s, first, f);
                }
                if (k < 0) return new(word, s, first, Opposite(d));
                p += near * d; Vec n = 1 / _r * (p - axes[k]); d = (d - 2 * d.Dot(n) * n).Unit(); last = k;
                if (first < 0) first = k;
                if (s < 30) word |= (ulong)k << 2 * s;
            }
            return new(word, max, first, -1);
        }
    }

    private static readonly Vec[] ThreeAxes = [.. Enumerable.Range(0, 3).Select(k => new Vec(Math.Cos(2 * Math.PI * k / 3), Math.Sin(2 * Math.PI * k / 3), 0))];
    private static Vec[] FourAxes => [.. Tetrahedron.Select(a => new Vec(a.Item1, a.Item2, -a.Item3).Unit())];   // not a field: Tetrahedron is set in another file
    private static readonly double FourTouch = Math.Acos(1 / Math.Sqrt(3));   // 54.7356 degrees

    private static void Mirrors()
    {
        Console.WriteLine("Branes next to mirror balls (Sweet, Ott & Yorke 1999), seen from the middle");
        const double deg = Math.PI / 180;
        Compare("three, 55 deg", new(55 * deg, ThreeAxes)); Compare("three, touching", new(60 * deg, ThreeAxes));
        Compare("four, 50 deg", new(50 * deg, FourAxes)); Compare("four, 54.6 deg", new(54.6 * deg, FourAxes)); Compare("four, touching", new(FourTouch, FourAxes));
        var four = new MirrorPair(FourTouch, FourAxes); var three = new MirrorPair(55 * deg, ThreeAxes);
        Vec Slice(Random r) { double a = 2 * Math.PI * r.NextDouble(); return new(Math.Cos(a), Math.Sin(a), 0); }
        Vec Sphere(Random r) { while (true) { var v = new Vec(2 * r.NextDouble() - 1, 2 * r.NextDouble() - 1, 2 * r.NextDouble() - 1); double q = v.Dot(v); if (q is > 0.01 and < 1) return v.Unit(); } }
        Wada("four touching, branes", 4, n => four.Brane(n, 4000).Exit, Sphere);
        Wada("four touching, balls", 4, n => four.Ball(default, n, 4000, true).Exit, Sphere);
        Wada("three apart, in the plane of their centres, branes", 3, n => three.Brane(n, 4000).Exit, Slice);
        Wada("three apart, in the plane of their centres, balls", 3, n => three.Ball(default, n, 4000, true).Exit, Slice);
        Wada("control, must fail: first mirror instead of opening", 4, n => four.Brane(n, 1).First, Sphere, false);
    }

    /// <summary>Every order of up to five mirrors occurs in both, the outlines agree, and the shares of the view differ.</summary>
    private static void Compare(string name, MirrorPair m)
    {
        const int rays = 6_000_000, depth = 5;
        var seen = new[] { new ConcurrentDictionary<(int, ulong), byte>(), new ConcurrentDictionary<(int, ulong), byte>() };
        var share = new long[2, depth + 1]; long outline = 0, same = 0, hit = 0;
        Parallel.For(0, rays, i =>
        {
            double z = 1 - 2 * (i + 0.5) / rays, a = i * Math.PI * (3 - Math.Sqrt(5)), r = Math.Sqrt(1 - z * z);   // equal areas
            var n = new Vec(r * Math.Cos(a), r * Math.Sin(a), z);
            Fate b = m.Brane(n, 200), l = m.Ball(default, n, 200, false);
            if (b.First != l.First) Interlocked.Increment(ref outline);
            if (b.Steps > 0) { Interlocked.Increment(ref hit); if (b.Steps == l.Steps && b.Word == l.Word) Interlocked.Increment(ref same); }
            for (int k = 1; k <= depth; k++)
            {
                if (b.Steps >= k) { seen[0].TryAdd((k, b.Prefix(k)), 0); Interlocked.Increment(ref share[0, k]); }
                if (l.Steps >= k) { seen[1].TryAdd((k, l.Prefix(k)), 0); Interlocked.Increment(ref share[1, k]); }
            }
        });
        int all = Enumerable.Range(0, depth).Sum(k => m.N * (int)Math.Pow(m.N - 1, k));
        Expect(seen[0].Count == all && seen[1].Count == all, $"{name}: orders of up to {depth} mirrors, branes {seen[0].Count} and balls {seen[1].Count} of {all}");
        Expect(outline <= 2, $"{name}: first mirror differs at {outline} of {rays} rays");
        Console.WriteLine($"       same whole order at {100.0 * same / hit:f1} % of the rays that meet a mirror; share of the view after 1..{depth} reflections, % (branes / balls): "
            + string.Join(", ", Enumerable.Range(1, depth).Select(k => $"{100.0 * share[0, k] / rays:f1} / {100.0 * share[1, k] / rays:f1}")));
    }

    /// <summary>Halves the way between two rays with different openings 26 times, then looks for every opening within 1e-5 of the point found.</summary>
    private static void Wada(string name, int openings, Func<Vec, int> exit, Func<Random, Vec> direction, bool expected = true)
    {
        const int points = 200; const double window = 1e-5;
        int good = 0;
        Parallel.For(0, points, p =>
        {
            var rnd = new Random(1000 + p); Vec a, b; int ea, eb;
            do { a = direction(rnd); b = (a + 0.02 * direction(rnd)).Unit(); ea = exit(a); eb = exit(b); } while (ea == eb || ea < 0 || eb < 0);
            for (int i = 0; i < 26; i++) { Vec c = (a + b).Unit(); if (exit(c) == ea) a = c; else b = c; }
            var found = new HashSet<int>();
            for (int i = 0; i < 100_000 && found.Count < openings; i++) { int e = exit((a + window * direction(rnd)).Unit()); if (e >= 0) found.Add(e); }
            if (found.Count == openings) Interlocked.Increment(ref good);
        });
        Expect(expected ? good == points : good == 0, $"{name}: all {openings} openings within {window:g} of {good} of {points} boundary points");
    }

    /// <summary>mirror-balls: branes above, balls below. three-balls: three touching branes, then three touching balls from above, whole and close.</summary>
    private static void MirrorViews()
    {
        const int side = 520; const double deg = Math.PI / 180;
        uint Rings(Fate f) => f.Steps == 0 ? Pack(0.04, 0.05, 0.10) : Hue(f.First, ((f.Steps & 1) == 1 ? 1 : 0.75) * (0.35 + 0.65 * (1 - Math.Pow(0.8, f.Steps))));
        uint Openings(Fate f) => f.Exit < 0 ? 0xFFFFFFFFu : Hue(f.Exit, Math.Max(0.4, 1.05 - 0.07 * f.Steps));
        uint[] Branes(MirrorPair m, double half, Func<Fate, uint> c) => Panel(side, half, (x, y) => c(m.Brane(Vec.FromPlane(new(x, y)), 200)));
        uint[] Balls(MirrorPair m, double half, Func<Fate, uint> c, bool faces) => Panel(side, half, (x, y) => c(m.Ball(default, Vec.FromPlane(new(x, y)), 200, faces)));
        var three = new MirrorPair(55 * deg, ThreeAxes); var close = new MirrorPair(54.6 * deg, FourAxes); var touching = new MirrorPair(FourTouch, FourAxes);
        SaveGrid("mirror-balls", side,
            [Branes(three, 2.6, Rings), Branes(close, 2, Rings), Branes(touching, 2.6, Openings)],
            [Balls(three, 2.6, Rings, false), Balls(close, 2, Rings, false), Balls(touching, 2.6, Openings, true)]);
        var table = new MirrorPair(60 * deg, ThreeAxes); var eye = new Vec(0, 0, 6);
        uint[] Above(double half) => Panel(side, half, (x, y) => Rings(table.Ball(eye, (new Vec(x, y, 0) - eye).Unit(), 200, false)));
        SaveRow("three-balls", side, Branes(table, 2.6, Rings), Above(2), Above(0.62));
    }

    private static void SaveGrid(string name, int w, params uint[][][] rows)
    {
        const int gap = 8;
        int width = rows[0].Length * (w + gap) - gap, height = rows.Length * (w + gap) - gap;
        var px = Enumerable.Repeat(0xFFFFFFFFu, width * height).ToArray();
        for (int r = 0; r < rows.Length; r++)
            for (int p = 0; p < rows[r].Length; p++)
                for (int j = 0; j < w; j++) Array.Copy(rows[r][p], j * w, px, (r * (w + gap) + j) * width + p * (w + gap), w);
        string f = OutputFile(name + ".png");
        Imaging.ParallelPngWriter.Write(f, px, width, height);
        Console.WriteLine("  " + f);
    }
}
