// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2040 — a frame keeps its own pixel scale while other frames run.
//
// MandelbrotCalculator.LastPixelScale and EscapeTimeCalculator.LastPixelScale are process-wide
// statics that every frame writes at its start. Both calculators used to read the static back:
// Mandelbrot for its #1783 distance unit (right after writing it), the escape-time families for
// their colouring pixel scale (after the whole frame). A frame on another thread (a thumbnail, a
// poster, a parallel test) writing in between put this frame's distance buffer in that frame's
// unit: S1628's SIMD-vs-scalar check saw "exp2 194/180" and every escaped pixel's distance and
// dz differ. These tests write the static from a second thread throughout the frames and check
// each frame against its own geometry; before the fix they failed on most frames.
//
// Serial collection: the tests write the process-wide statics.

using System;
using System.Numerics;
using System.Reflection;
using System.Threading;
using FracturingFog.Models;
using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(MandelbrotGpuStaticsCollection.Name)]
public sealed class S2040PixelScaleRaceTests
{
    // Writes the static through its private setter, as fast as it can, until disposed.
    private sealed class Hammer : IDisposable
    {
        private readonly Action<double> _set;
        private readonly double _saved;
        private readonly Func<double> _get;
        private readonly Thread _thread;
        private volatile bool _stop;

        public Hammer(Type owner, double value)
        {
            var p = owner.GetProperty("LastPixelScale", BindingFlags.Public | BindingFlags.Static)!;
            _set = p.GetSetMethod(nonPublic: true)!.CreateDelegate<Action<double>>();
            _get = p.GetGetMethod()!.CreateDelegate<Func<double>>();
            _saved = _get();
            _thread = new Thread(() => { while (!_stop) _set(value); }) { IsBackground = true, Name = "S2040 hammer" };
            _thread.Start();
        }

        public void Dispose()
        {
            _stop = true;
            _thread.Join();
            _set(_saved);
        }
    }

    [Fact]
    public void Mandelbrot_Deep_Frame_Takes_Its_Distance_Unit_From_Its_Own_Pixel()
    {
        const int W = 48, H = 32;
        const double zoom = 1e40;   // pixel 7e-42 < 2^-100: the frame takes a scaled distance unit
        double px = 3.5 / W / zoom;
        int wrong = 0;
        string first = "";
        using (new Hammer(typeof(MandelbrotCalculator), 1.0))
        {
            for (int k = 0; k < 40; k++)
            {
                var c = new MandelbrotCalculator(W, H)
                {
                    CenterX = -0.75, CenterY = 0.1, Zoom = zoom, MaxIterations = 300, ColorMap = new HsvPalette(),
                };
                c.Calculate(CancellationToken.None);
                // Independent of DistanceUnit: the unit is the power of two that puts this
                // frame's pixel in [1, 2), and the scale is that pixel in the unit.
                if (c.DistanceUnitExp2 != -Math.ILogB(px) || Math.ScaleB(c.DistancePixelScale, -c.DistanceUnitExp2) != px)
                {
                    if (wrong++ == 0) first = $"frame {k}: exp2 {c.DistanceUnitExp2} (want {-Math.ILogB(px)}), scale {c.DistancePixelScale:R}";
                }
            }
        }
        Assert.True(wrong == 0, $"{wrong}/40 frames took another frame's pixel scale; first {first}");
    }

    [Fact]
    public void EscapeTime_Distance_Colouring_Uses_Its_Own_Pixel_Scale()
    {
        const int W = 64, H = 48;
        EscapeTimeCalculator Make() => new(W, H)
        {
            CenterX = 0, CenterY = 0, Zoom = 1, MaxIterations = 200, Quality = QualityPreset.Standard,
            FractalType = FractalType.Julia,
            FractalParameters = new FractalParameters { JuliaC = new Complex(-0.8, 0.156) },
            ColorMap = new DistanceFieldChromaticMap(),
        };
        var reference = Make();
        reference.Calculate(CancellationToken.None);
        var want = (uint[])reference.ColorBuffer.Clone();
        Assert.True(Array.FindAll(want, v => v != want[0]).Length > W * H / 10, "precondition: the distance theme draws a varied frame");

        int wrong = 0;
        using (new Hammer(typeof(EscapeTimeCalculator), 1e-9))   // ~1e7 times smaller than the real pixel
        {
            for (int k = 0; k < 10; k++)
            {
                var c = Make();
                c.Calculate(CancellationToken.None);
                int bad = 0;
                for (int i = 0; i < want.Length; i++) if (c.ColorBuffer[i] != want[i]) bad++;
                if (bad != 0) wrong++;
            }
        }
        Assert.True(wrong == 0, $"{wrong}/10 frames coloured with another frame's pixel scale");
    }
}
