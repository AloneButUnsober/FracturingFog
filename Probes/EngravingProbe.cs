// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2381 (spike): --engravingprobe [ink|thin|sampling|beats|zoom|near|deep|language|images]... An engraving theme in FF's own Mandelbrot calculator (Engraving.cs):
// printed ink against the tone asked for, line spacing against aliasing, pops in a zoom, the band next to the set, deep zoom.
// Default: every check, under a minute. `images` writes pictures to %TEMP%/ff-engraving. Report: Docs/Technical/Engraving-Spike.md.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using FracturingFog.Engraving;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Rendering;

namespace FracturingFog;

internal static class EngravingProbe
{
    private static readonly string[] AllChecks = ["ink", "thin", "sampling", "beats", "zoom", "near", "deep", "language"];
    private static readonly string[] Regions =
        ["Classic Full View", "Seahorse Valley", "Elephant Valley", "Double Spiral", "Lightning Storm", "Galaxy Spiral", "Mini Mandelbrot", "Feigenbaum Point", "Star Cluster", "Triple Spiral"];
    private static bool s_failed;

    public static int Run(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var words = args.Skip(1).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (words.Count == 0) words = [.. AllChecks];
        foreach (var (word, run) in new (string, Action)[] { ("ink", InkCheck), ("thin", Thin), ("sampling", Sampling), ("beats", Beats), ("zoom", Zoom), ("near", Near), ("deep", Deep), ("language", Language), ("images", Images) })
            if (words.Contains(word)) { var sw = Stopwatch.StartNew(); run(); Console.WriteLine($"  ({sw.ElapsedMilliseconds} ms)"); }
        return s_failed ? 1 : 0;
    }

    private static void Expect(bool ok, string what) { Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}"); s_failed |= !ok; }

    private static FractalRegion Region(string name) => FractalRegionLibrary.Instance.BuiltIns.First(r => r.Name == name);

    private static MandelbrotCalculator Render(FractalRegion r, int w, int h, IColorMap map)
    {
        var c = new MandelbrotCalculator(w, h)
        {
            CenterX = r.CenterX, CenterXLo = r.CenterXLo, CenterX2 = r.CenterX2, CenterX3 = r.CenterX3, CenterY = r.CenterY, CenterYLo = r.CenterYLo, CenterY2 = r.CenterY2, CenterY3 = r.CenterY3,
            Zoom = r.Zoom, MaxIterations = Math.Max(r.Iterations, 256), ColorMap = map,
        };
        c.Calculate(default);
        return c;
    }

    private static float[] Values(FractalRegion r, int w, int h, Style s, EngravingMap.Output what)
    {
        var c = Render(r, w, h, new EngravingMap(s) { Write = what }); var v = new float[w * h];
        for (int i = 0; i < v.Length; i++) v[i] = c.IterationBuffer[i] >= c.MaxIterations ? float.NaN : c.ColorBuffer[i] / (float)(1 << 24);
        return v;
    }

    /// <summary>Ink over tone for the whole view, and how far it strays under a smooth window 64 pixels wide (32 between half heights): that is what a beat between lines
    /// and pixels would show as. A square window would only count cut-off lines. The band next to the set, where the field lines have run out, is left out: there the ink is the outline of the set.</summary>
    private static (double All, double Typical, double Worst) Ratio(FractalRegion r, int w, int h, Style s)
    {
        float[] ink = Values(r, w, h, s, EngravingMap.Output.Coverage), tone = Values(r, w, h, s, EngravingMap.Output.Tone); double si = 0, st = 0;
        for (int i = 0; i < ink.Length; i++) if (!float.IsNaN(ink[i]) && tone[i] < 1) { si += ink[i]; st += tone[i]; }
        const int b = 64; var win = Enumerable.Range(0, b).Select(i => Math.Pow(Math.Sin(Math.PI * (i + 0.5) / b), 2)).ToArray(); var off = new System.Collections.Concurrent.ConcurrentBag<double>();
        Parallel.For(0, (h - b) / 16 + 1, row =>
        {
            for (int x = 0; x + b <= w; x += 16)
            {
                double a = 0, t = 0; bool use = true;
                for (int j = 0; j < b && use; j++) for (int i = 0; i < b; i++) { int at = (row * 16 + j) * w + x + i; if (float.IsNaN(ink[at]) || tone[at] >= 1) { use = false; break; } double g = win[i] * win[j]; a += g * ink[at]; t += g * tone[at]; }
                if (use) off.Add(Math.Abs(a / t - 1));
            }
        });
        var sorted = off.Order().ToArray();
        return (si / st, sorted.Length == 0 ? double.NaN : sorted[sorted.Length / 2], sorted.Length == 0 ? double.NaN : sorted[sorted.Length * 99 / 100]);
    }

    private static void InkCheck()
    {
        Console.WriteLine("Printed ink over tone asked for, ten built-in regions at 1920 x 1080, line spacing 5 to 10 px");
        foreach (var rule in new[] { ToneRule.Flat, ToneRule.Relief })
        {
            double worst = 0;
            foreach (string name in Regions)
            {
                var (all, typical, bad) = Ratio(Region(name), 1920, 1080, new Style { Rule = rule }); worst = Math.Max(worst, Math.Abs(all - 1));
                Console.WriteLine($"  {rule,-6} {name,-18} {all:f4}; " + (double.IsNaN(bad) ? "no window clear of the set" : $"under a 64 px window typically off by {100 * typical:f1}%, 99 in 100 within {100 * bad:f1}%"));
            }
            Expect(worst <= 0.03, $"{rule}: ink over tone is 1 within {100 * worst:f2}% in every view");
        }
    }

    private static void Thin()
    {
        Console.WriteLine("Light tones: the same check with and without the correction for lines thinner than a pixel (Seahorse Valley)");
        foreach (double tone in new[] { 0.05, 0.1, 0.2, 0.4, 0.7 })
        {
            var s = new Style { Rule = ToneRule.Flat, Tone = tone }; double exact = Ratio(Region("Seahorse Valley"), 960, 540, s).All, naive = Ratio(Region("Seahorse Valley"), 960, 540, s with { Naive = true }).All;
            Expect(Math.Abs(exact - 1) <= 0.03, $"tone {tone:f2}: {exact:f4}, without the correction {naive:f4}");
        }
    }

    private static void Beats()
    {
        Console.WriteLine("Beats between lines and pixels: ink over tone under a 64 px window, against line spacing (960 x 540, one sample per pixel)");
        foreach (string name in new[] { "Classic Full View", "Seahorse Valley" })
            foreach (double spacing in new[] { 1.5, 2, 3, 4, 5, 7.5 })
            {
                var s = new Style { Rule = ToneRule.Flat, Spacing = spacing }; var (all, typical, bad) = Ratio(Region(name), 960, 540, s); var (_, _, naive) = Ratio(Region(name), 960, 540, s with { Naive = true });
                Console.WriteLine($"  {name,-18} spacing {spacing,4}: {all:f4}, typically off by {100 * typical:f2}%, 99 in 100 within {100 * bad:f1}% (plain antialiasing {100 * naive:f1}%)");
            }
    }

    private static void Language()
    {
        Console.WriteLine("The same theme as text in the colour language, against the C# one (Seahorse Valley and c = i at 1e40, 960 x 540)");
        var map = ColorGenThemeLoader.Create(EngravingSource.Text, ColorGenThemeLoader.Options("Engraving", "", null, null), out string? error);
        Expect(map != null, "it parses" + (error == null ? "" : ": " + error)); if (map == null) return;
        var deep = new FractalRegion { CenterX = 0, CenterY = 1, Zoom = 1e40, Iterations = 4000 };
        foreach (var (name, r) in new[] { ("Seahorse Valley", Region("Seahorse Valley")), ("c = i, 1e40", deep) })
        {
            Render(r, 960, 540, new HsvPalette()); var sw = Stopwatch.StartNew(); Render(r, 960, 540, new HsvPalette()); double hsv = sw.Elapsed.TotalMilliseconds;
            sw.Restart(); var one = Render(r, 960, 540, new EngravingMap(new Style())); double cs = sw.Elapsed.TotalMilliseconds; sw.Restart(); var two = Render(r, 960, 540, map); double text = sw.Elapsed.TotalMilliseconds;
            Expect(Compare(one.ColorBuffer, two.ColorBuffer, out string what), $"{name}: {what}; frame {hsv:f0} ms with HSV, {cs:f0} ms C#, {text:f0} ms from text");
        }
        var hr = Vortice.Direct3D11.D3D11.D3D11CreateDevice(null, Vortice.Direct3D.DriverType.Hardware, Vortice.Direct3D11.DeviceCreationFlags.None, [Vortice.Direct3D.FeatureLevel.Level_11_1, Vortice.Direct3D.FeatureLevel.Level_11_0],
            out Vortice.Direct3D11.ID3D11Device? device, out _, out Vortice.Direct3D11.ID3D11DeviceContext? context);
        if (hr.Failure || device == null || context == null) { Console.WriteLine("  GPU skipped: no hardware device"); return; }
        using (device) using (context) using (var kernel = new MandelbrotGpuKernel(device, context, new object()))
        {
            // The shallow GPU kernel hands a theme 0 for nx, ny and pxScale: written out here, the text needs none of them (the normal is z conj(dz) over its length).
            var r = Region("Classic Full View"); var cpu = Render(r, 960, 540, map); double scale = 3.5 / 960 / r.Zoom;
            string own = "let len = max(hypot(zr, zi) * hypot(dzr, dzi), 1e-30);\nlet ux = (zr * dzr + zi * dzi) / len;\nlet uy = (zi * dzr - zr * dzi) / len;\n" + EngravingSource.Text.Replace("pxScale", scale.ToString("0.0###############")).Replace("nx *", "ux *").Replace("ny *", "uy *");
            foreach (var (label, theme) in new[] { ("as written", map), ("with its own normals and pixel size", ColorGenThemeLoader.Create(own, ColorGenThemeLoader.Options("Engraving 2", "", null, null), out error)!) })
            {
            var gpu = new MandelbrotCalculator(960, 540) { CenterX = r.CenterX, CenterY = r.CenterY, Zoom = r.Zoom, MaxIterations = Math.Max(r.Iterations, 256), ColorMap = theme, GpuKernel = kernel, UseGpuCompute = true }; gpu.Calculate(default);
            if (!gpu.LastFrameUsedGpuCompute) { Console.WriteLine("  GPU did not take the frame"); return; }
            bool same = Compare(cpu.ColorBuffer, gpu.ColorBuffer, out string what);
            if (theme == map) Console.WriteLine($"  GPU, Classic Full View, {label}: {what}"); else Expect(same, $"GPU, Classic Full View, {label}: {what}");
            }
        }
    }

    /// <summary>Passes when at most one pixel in 200 differs by more than 8 of 255.</summary>
    private static bool Compare(uint[] a, uint[] b, out string what)
    {
        int off = 0, most = 0;
        for (int i = 0; i < a.Length; i++) { int d = 0; for (int k = 0; k < 24; k += 8) d = Math.Max(d, Math.Abs((int)(a[i] >> k & 255) - (int)(b[i] >> k & 255))); most = Math.Max(most, d); if (d > 8) off++; }
        what = $"{100.0 * off / a.Length:f3}% of pixels off by more than 8 of 255 (largest {most})"; return off * 200 <= a.Length;
    }

    private static void Sampling()
    {
        Console.WriteLine("One sample per pixel against 6 x 6 (root mean square difference in coverage; share of pixels off by more than a quarter)");
        foreach (string name in new[] { "Seahorse Valley", "Double Spiral", "Lightning Storm" })
            foreach (double spacing in new[] { 2.0, 3, 4, 5, 7.5 })
            {
                const int w = 480, h = 270, k = 6; var r = Region(name); var s = new Style { Spacing = spacing, Rule = ToneRule.Flat };
                float[] one = Values(r, w, h, s, EngravingMap.Output.Coverage), tone = Values(r, w, h, s, EngravingMap.Output.Tone), many = Values(r, w * k, h * k, s with { Spacing = spacing * k }, EngravingMap.Output.Coverage); double sum = 0; int n = 0, off = 0;
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        // Sample x of the fine frame lies at (x - w k / 2) / k: the pixel's own box is k samples centred on it.
                        double a = 0; int c = 0;
                        for (int j = -k / 2; j < k / 2; j++) for (int i = -k / 2; i < k / 2; i++) { int u = x * k + i, v = y * k + j; if (u < 0 || v < 0) continue; float q = many[v * w * k + u]; if (float.IsNaN(q)) { c = -1000; } else { a += q; c++; } }
                        if (c <= 0 || float.IsNaN(one[y * w + x]) || tone[y * w + x] >= 1) continue;
                        double d = one[y * w + x] - a / c; sum += d * d; n++; if (Math.Abs(d) > 0.25) off++;
                    }
                Console.WriteLine($"  {name,-16} spacing {spacing,4}: {Math.Sqrt(sum / n):f3}, {100.0 * off / n:f1}% off");
            }
    }

    private static void Zoom()
    {
        Console.WriteLine("Pops: the same points of the plane while the zoom goes through two octaves in 4096 steps (largest change of a point's ink in one step)");
        foreach (string name in new[] { "Seahorse Valley", "Double Spiral" })
        {
            const int w = 160, h = 90; var c = Render(Region(name), w, h, new EngravingMap(new Style())); double pitch = 3.5 / w / c.Zoom;
            foreach (bool hard in new[] { false, true })
                foreach (int steps in hard ? new[] { 4096 } : [1024, 4096])
                {
                    var s = new Style { Hard = hard }; var worst = new double[w * h];
                    Parallel.For(0, w * h, i =>
                    {
                        if (c.IterationBuffer[i] >= c.MaxIterations) return;
                        double zr = c.FinalZrBuffer[i], zi = c.FinalZiBuffer[i], dz = Math.Sqrt((double)c.FinalDrBuffer[i] * c.FinalDrBuffer[i] + (double)c.FinalDiBuffer[i] * c.FinalDiBuffer[i]), last = double.NaN;
                        for (int k = 0; k <= steps; k++)
                        {
                            var ink = Engraver.At(zr, zi, dz * pitch * Math.Pow(2, -2.0 * k / steps), c.NormalXBuffer[i], c.NormalYBuffer[i], s); if (ink.Tone >= 1) { last = double.NaN; continue; }
                            if (!double.IsNaN(last)) worst[i] = Math.Max(worst[i], Math.Abs(ink.Coverage - last)); last = ink.Coverage;
                        }
                    });
                    double most = worst.Max(); Console.WriteLine($"  {name,-16} {(hard ? "octave switched at once" : "lines grown in"),-24} {steps} steps: {most:f4}");
                    if (!hard) Expect(most < 200.0 / steps, "no pop"); else Expect(most > 0.3, "the control pops");
                }
        }
        // Across an edge between iteration counts the two sides see z and z^2 + c: the lines must meet.
        double gap = 0, slope = 0; int edges = 0; var rnd = new Random(1);
        while (edges < 20000)
        {
            double cr = -2.2 + 3 * rnd.NextDouble(), ci = -1.3 + 2.6 * rnd.NextDouble(); double x = 0, y = 0, dx = 0, dy = 0; int n = 0;
            for (; n < 400 && x * x + y * y < 512.0 * 512; n++) (x, y, dx, dy) = (x * x - y * y + cr, 2 * x * y + ci, 2 * (x * dx - y * dy) + 1, 2 * (x * dy + y * dx));
            if (n == 400) continue;
            double pitch = 1 / (Math.Sqrt((dx * dx + dy * dy) / (x * x + y * y)) * Math.Pow(2, 3 * rnd.NextDouble())), d0 = Math.Sqrt(dx * dx + dy * dy); var s = new Style { Rule = ToneRule.Flat, Spacing = 5 };
            pitch /= 40; var one = Engraver.At(x, y, d0 * pitch, 0, 0, s); var (x2, y2, ex, ey) = (x * x - y * y + cr, 2 * x * y + ci, 2 * (x * dx - y * dy) + 1, 2 * (x * dy + y * dx));
            var two = Engraver.At(x2, y2, Math.Sqrt(ex * ex + ey * ey) * pitch, 0, 0, s); if (one.Tone >= 1 || two.Tone >= 1) continue;
            edges++; gap = Math.Max(gap, Math.Abs(one.Coverage - two.Coverage)); if (one.Octave != two.Octave + 1) slope++;
        }
        Expect(gap < 0.02, $"edges between iteration counts, {edges} points: largest jump of ink {gap:e1}");
    }

    private static void Near()
    {
        Console.WriteLine("The band next to the set: where the last z has no line left (line spacing 7.5 px), and what the orbit's earlier z add");
        const int w = 960, h = 540;
        foreach (string name in new[] { "Classic Full View", "Seahorse Valley", "Lightning Storm" })
        {
            var c = Render(Region(name), w, h, new EngravingMap(new Style())); double pitch = 3.5 / w / c.Zoom; var at = new List<double>(); int outside = 0;
            foreach (double spacing in new[] { 5.0, 7.5 })
            {
                at.Clear(); outside = 0; var deepest = new int[8];
                for (int i = 0; i < w * h; i++)
                {
                    if (c.IterationBuffer[i] >= c.MaxIterations) continue; outside++;
                    double zr = c.FinalZrBuffer[i], zi = c.FinalZiBuffer[i], dz = Math.Sqrt((double)c.FinalDrBuffer[i] * c.FinalDrBuffer[i] + (double)c.FinalDiBuffer[i] * c.FinalDiBuffer[i]), mag = Math.Sqrt(zr * zr + zi * zi);
                    var ink = Engraver.At(zr, zi, dz * pitch, 0, 0, new Style { Spacing = spacing, Rule = ToneRule.Flat }); if (ink.Octave >= 0) continue;
                    at.Add(2 * mag * Math.Log(mag) / (dz * pitch)); deepest[Math.Min(-ink.Octave, 7)]++;
                }
                at.Sort(); if (at.Count == 0) continue;
                Console.WriteLine($"  {name,-18} spacing {spacing}: {100.0 * at.Count / outside:f1}% of the outside; reaches {at[^1] / 2:f1} px (2|z|ln|z|/|dz| = {at[^1]:f1}); steps back needed 1: {100.0 * deepest[1] / at.Count:f0}%, 2: {100.0 * deepest[2] / at.Count:f0}%, 3: {100.0 * deepest[3] / at.Count:f0}%, more: {100.0 * deepest[4..].Sum() / at.Count:f0}%");
            }
        }
        // History: do lines drawn from z one to three steps back meet the lines drawn from the last z?
        for (int k = 1; k <= 4; k++)
        {
            var off = new List<double>(); var rnd = new Random(2);
            while (off.Count < 20000)
            {
                double cr = -2.2 + 3 * rnd.NextDouble(), ci = -1.3 + 2.6 * rnd.NextDouble(), x = 0, y = 0; var o = new List<(double X, double Y)>();
                for (int n = 0; n < 400 && x * x + y * y < 512.0 * 512; n++) { (x, y) = (x * x - y * y + cr, 2 * x * y + ci); o.Add((x, y)); }
                if (o.Count == 400 || o.Count <= k + 1) continue;
                double a = Math.Atan2(y, x) / (2 * Math.PI), b = Math.Atan2(o[^(k + 1)].Y, o[^(k + 1)].X) / (2 * Math.PI) * (1 << k); off.Add(Math.Abs(a - b - Math.Round(a - b)) / (1 << k));
            }
            off.Sort(); Console.WriteLine($"  angle from {k} step(s) back: median error {off[off.Count / 2]:e1}, 99% below {off[off.Count * 99 / 100]:e1} of a turn of that z");
        }
    }

    private static void Deep()
    {
        Console.WriteLine("Deep zoom into c = i, a point that is exact at every depth");
        foreach (double zoom in new[] { 1e10, 1e20, 1e40, 1e80 })
        {
            const int w = 480, h = 270; var ink = new double[2]; var c = new MandelbrotCalculator[2];
            for (int k = 0; k < 2; k++)
            {
                c[k] = new MandelbrotCalculator(w, h) { CenterX = 0, CenterY = 1, Zoom = zoom, MaxIterations = 4000, Quality = QualityPreset.Extreme, ColorMap = new EngravingMap(new Style { Rule = ToneRule.Flat }) { Write = k == 0 ? EngravingMap.Output.Coverage : EngravingMap.Output.Tone } };
                c[k].Calculate(default);
            }
            double si = 0, st = 0; int n = 0; for (int i = 0; i < w * h; i++) { if (c[0].IterationBuffer[i] >= c[0].MaxIterations) continue; double t = c[1].ColorBuffer[i] / (double)(1 << 24); if (t >= 1) continue; n++; si += c[0].ColorBuffer[i] / (double)(1 << 24); st += t; }
            Expect(n > 1000 && Math.Abs(si / st - 1) < 0.03, $"zoom {zoom:e1}: ink over tone {si / st:f4} on {n} of {w * h} pixels");
        }
    }

    // ── Pictures ──

    private static string OutputFile(string name) => Path.Combine(Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ff-engraving")).FullName, name + ".png");

    private static void Save(string name, uint[] px, int w, int h) { Imaging.ParallelPngWriter.Write(OutputFile(name), px, w, h); Console.WriteLine("  " + OutputFile(name)); }

    /// <summary>One pixel from k x k, averaged in linear light.</summary>
    private static uint[] Shrink(uint[] a, int w, int h, int k)
    {
        var px = new uint[w * h];
        Parallel.For(0, h, y =>
        {
            for (int x = 0; x < w; x++)
            {
                double r = 0, g = 0, b = 0;
                for (int j = 0; j < k; j++) for (int i = 0; i < k; i++) { uint c = a[(y * k + j) * w * k + x * k + i]; r += EngravingMap.Linear((c >> 16 & 255) / 255.0); g += EngravingMap.Linear((c >> 8 & 255) / 255.0); b += EngravingMap.Linear((c & 255) / 255.0); }
                static uint E(double v) => (uint)(255 * (v <= 0.0031308 ? 12.92 * v : 1.055 * Math.Pow(v, 1 / 2.4) - 0.055) + 0.5);
                px[y * w + x] = 0xFF000000u | E(r / k / k) << 16 | E(g / k / k) << 8 | E(b / k / k);
            }
        });
        return px;
    }

    private static void Images()
    {
        const int w = 960, h = 540; int n = 0;
        foreach (string name in Regions)
        {
            var r = Region(name); n++; var old = Render(r, w, h, new FieldLinesDiscreteMap()).ColorBuffer; var grid = Render(r, w, h, new FieldLinesBinaryComboMap()).ColorBuffer; var eng = Render(r, w, h, new EngravingMap(new Style())).ColorBuffer;
            var px = Enumerable.Repeat(0xFFFFFFFFu, (3 * w + 16) * h).ToArray();
            foreach (var (src, at) in new[] { (old, 0), (grid, w + 8), (eng, 2 * w + 16) }) for (int y = 0; y < h; y++) Array.Copy(src, y * w, px, y * (3 * w + 16) + at, w);
            Save($"compare{n:d2}", px, 3 * w + 16, h);
        }
        foreach (string name in new[] { "Seahorse Valley", "Double Spiral", "Classic Full View" })
        {
            var r = Region(name); string id = name.Split(' ')[0].ToLowerInvariant();
            Save(id + "-1080", Render(r, 1920, 1080, new EngravingMap(new Style())).ColorBuffer, 1920, 1080);
            Save(id + "-1080-aa", Shrink(Render(r, 1920 * 3, 1080 * 3, new EngravingMap(new Style { Spacing = 15 })).ColorBuffer, 1920, 1080, 3), 1920, 1080);
            Save(id + "-2160", Render(r, 3840, 2160, new EngravingMap(new Style())).ColorBuffer, 3840, 2160);
            Save(id + "-solid", Render(r, 1920, 1080, new EngravingMap(new Style { Near = NearSet.Solid })).ColorBuffer, 1920, 1080);
        }
        // With z from up to three steps back: iterated here, the calculator does not keep them.
        {
            var r = Region("Seahorse Valley"); const int hw = 1920, hh = 1080; var c = Render(r, hw, hh, new EngravingMap(new Style())); double pitch = 3.5 / hw / r.Zoom; var px = new uint[hw * hh];
            Parallel.For(0, hh, y =>
            {
                Span<(double, double)> back = stackalloc (double, double)[3];
                for (int x = 0; x < hw; x++)
                {
                    int i = y * hw + x; if (c.IterationBuffer[i] >= c.MaxIterations) { px[i] = EngravingMap.Colour(1); continue; }
                    double cr = r.CenterX + (x - hw / 2.0) * pitch, ci = r.CenterY + (y - hh / 2.0) * pitch, zr = 0, zi = 0, dr = 0, di = 0; back.Clear();
                    for (int n = 0; n < r.Iterations && zr * zr + zi * zi < 512.0 * 512; n++) { back[2] = back[1]; back[1] = back[0]; back[0] = (zr, zi); (zr, zi, dr, di) = (zr * zr - zi * zi + cr, 2 * zr * zi + ci, 2 * (zr * dr - zi * di) + 1, 2 * (zr * di + zi * dr)); }
                    px[i] = EngravingMap.Colour(Engraver.At(zr, zi, Math.Sqrt(dr * dr + di * di) * pitch, c.NormalXBuffer[i], c.NormalYBuffer[i], new Style(), back).Coverage);
                }
            });
            Save("seahorse-history", px, hw, hh);
        }
        Save("deep", Render(Region("Seahorse Julia Morph"), 1280, 720, new EngravingMap(new Style())).ColorBuffer, 1280, 720);
    }
}
