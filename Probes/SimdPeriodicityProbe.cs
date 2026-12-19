// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2298: --simdperiodicityprobe [W H]. The shallow double-precision CPU path
// (MandelbrotCalculator.ComputeRowSP, SIMD rows, no GPU) on exterior-heavy views and on
// interiors of components of period 3 and up, 960x540 by default: the frame time
// (median of 5 after a warm-up) and a hash of the frame's outputs (iterations, smooth,
// distance, normals, final z / dz/dc, colour). Built on main as well, it gives the
// before / after table: exterior frames must keep their hash (bit-identical) and time;
// the interior views must stop running to the cap. FF_SIMDP_VIEWS (a name substring)
// picks views, FF_SIMDP_REPS the timed frames (default 5).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;

using FracturingFog.Models;

namespace FracturingFog
{
    internal static class SimdPeriodicityProbe
    {
        private sealed record View(string Name, double X, double Y, double Zoom, int Cap);

        private static readonly View[] Views =
        {
            // Exterior-heavy (the cost of the check).
            new("Seahorse valley", -0.743643887037151, 0.13182590420533, 300, 2000),
            new("Elephant valley", 0.2925, 0.0149, 200, 2000),
            new("Whole set", -0.5, 0.0, 1, 10_000),
            new("Spiral 1e10", -0.743643887037151, 0.13182590420533, 1e10, 10_000),
            // Interiors of period-3+ components (what #2298 fixes).
            new("Period-3 bulb", -0.1225611668766536, 0.7448617666197442, 1e5, 100_000),
            new("Period-3 minibrot", -1.7548776662466927, 0.0, 60, 20_000),
            new("Period-4 bulb", -1.3107026413368328, 0.0, 2e4, 100_000),
        };

        public static int Run(string[] args)
        {
            int w = args.Length > 2 && int.TryParse(args[1], out int aw) ? aw : 960;
            int h = args.Length > 2 && int.TryParse(args[2], out int ah) ? ah : 540;
            Console.WriteLine($"simdperiodicityprobe: {w}x{h}, CPU shallow SIMD (Vector<double>.Count = {System.Numerics.Vector<double>.Count})");
            int reps = int.TryParse(Environment.GetEnvironmentVariable("FF_SIMDP_REPS"), out int r) && r > 0 ? r : 5;
            string? only = Environment.GetEnvironmentVariable("FF_SIMDP_VIEWS");
            Console.WriteLine($"view | cap | path | ms (median of {reps}) | in-set px | output hash");
            foreach (var v in Views.Where(v => only == null || v.Name.Contains(only, StringComparison.OrdinalIgnoreCase)))
            {
                var calc = new MandelbrotCalculator(w, h)
                {
                    MaxIterations = v.Cap, CenterX = v.X, CenterY = v.Y, Zoom = v.Zoom,
                    ColorMap = ColorPalette.BuiltIns.First(),
                };
                calc.Calculate(CancellationToken.None);   // warm
                var times = new List<double>();
                for (int i = 0; i < reps; i++)
                {
                    var sw = Stopwatch.StartNew();
                    calc.Calculate(CancellationToken.None);
                    times.Add(sw.Elapsed.TotalMilliseconds);
                }
                times.Sort();
                int inSet = calc.IterationBuffer.Count(it => it >= v.Cap);
                Console.WriteLine($"{v.Name} | {v.Cap} | {calc.LastPrecisionLabel} | {times[times.Count / 2]:F1} | {inSet} ({100.0 * inSet / (w * h):F1}%) | {Hash(calc):X16}");
            }
            return 0;
        }

        private static ulong Hash(MandelbrotCalculator c)
        {
            ulong hsh = 14695981039346656037UL;   // FNV-1a over the outputs' bits
            void Add(uint v) { hsh ^= v; hsh *= 1099511628211UL; }
            for (int i = 0; i < c.IterationBuffer.Length; i++)
            {
                Add((uint)c.IterationBuffer[i]);
                Add(BitConverter.SingleToUInt32Bits(c.SmoothBuffer[i]));
                Add(BitConverter.SingleToUInt32Bits(c.FinalZrBuffer[i]));
                Add(BitConverter.SingleToUInt32Bits(c.FinalZiBuffer[i]));
                Add(c.ColorBuffer[i]);
            }
            return hsh;
        }
    }
}
