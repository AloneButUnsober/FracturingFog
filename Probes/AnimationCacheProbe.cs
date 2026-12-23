// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2198 (U2 of #2195): --animcacheprobe [W H] [fps]. The animation look-ahead cache on a heavy
// physics animation (Henon-Heiles basins, the energy swept 0.12..0.16 at 0.5 Hz: a 2 s loop):
//   - parity: cached frames (AnimationLookAheadFrames, the poster renderer) against the batch
//     video's own frame render (BatchRenderer.RenderOneFrame with the pose ApplyAt(fp, k / fps),
//     as `--batch --animation` renders each frame) at several frame times; pixels that differ;
//   - frame cost: one frame rendered as the live view plays it (Live: live precision, the GPU
//     allowed, as the host's Ctrl+G switch) and as the batch video renders it (Final);
//   - warm-up: the time until the whole loop is cached, with the frames shown meanwhile (Wait
//     mode), in the quality FF_ANIMCACHE_QUALITY names (live, the default, or final);
//   - playback: frames shown a second once the loop is cached, against the frame rate.
// FF_ANIMCACHE_TYPE picks another family by name; it then plays that family's first built-in
// animation (AnimationLibrary), usually a 25 s loop of 750 frames, whose frames are cached at
// the size that fits the loop in the automatic budget (as the app does) and timed to the
// first coarse pass. Exit 0 = parity holds and the cached loop plays at 90 %
// of the frame rate or better.
//
// Run from a Release build:  FracturingFog.com --animcacheprobe 640 360 30

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using FracturingFog.Abstractions.Animation;
using FracturingFog.Batch;
using FracturingFog.Imaging;
using FracturingFog.Models;
using FracturingFog.Rendering;

namespace FracturingFog
{
    internal static class AnimationCacheProbe
    {
        public static int Run(string[] args)
        {
            int w = args.Length > 2 && int.TryParse(args[1], out var pw) ? pw : 640;
            int h = args.Length > 2 && int.TryParse(args[2], out var ph) ? ph : 360;
            int fps = args.Length > 3 && int.TryParse(args[3], out var pf) ? pf : 30;
            var type = Enum.TryParse<FractalType>(Environment.GetEnvironmentVariable("FF_ANIMCACHE_TYPE"), true, out var t)
                ? t : FractalType.HenonHeilesBasins;

            static FractalParameters BaseParams() => new() { HenonHeilesEnergy = 0.14 };
            var anim = new AnimationData
            {
                Name = "probe energy sweep",
                Tracks = { new AnimationTrack { ParamName = "HenonHeilesEnergy", Mode = AnimationMode.Sine, FrequencyHz = 0.5, Min = 0.12, Max = 0.16 } },
            };
            if (type != FractalType.HenonHeilesBasins
                && AnimationLibrary.BuiltInPresets().FirstOrDefault(x => x.TargetFractalTypes?.Contains(type) == true) is { } builtIn)
                anim = builtIn;
            const double cx = 0, cy = -0.1, zoom = 0.9;
            const int iter = 256;
            var theme = ColorPalette.BuiltIns[0];
            var quality = QualityPreset.Standard;
            PosterRequest Req(FractalParameters p) => new()
            {
                FractalType = type, Width = w, Height = h, CenterX = cx, CenterY = cy, Zoom = zoom,
                MaxIterations = iter, ColorMap = theme, Quality = quality, FractalParameters = p,
                Path = string.Empty, Format = ImageFileFormat.Png,
            };

            // The GPU trace backends the live app installs at start-up (WindowsBootstrap): without
            // them a Live frame could only trace on the CPU and the comparison would mean nothing.
            FracturingFog.Calculators.Gpu.OdeTraceBackends.D3D11Factory ??= () => OdeD3D11Kernel.TryCreateWithOwnDevice();
            FracturingFog.Calculators.Gpu.BlackHoleTraceBackends.D3D11Factory ??= () => BlackHoleD3D11Kernel.TryCreateWithOwnDevice();

            Console.WriteLine($"animcacheprobe: {type} {w}x{h}, \"{anim.Name}\" at {fps} frames/s");
            int loop = AnimationLoop.LoopFrames(anim, fps);
            Console.WriteLine($"  loop          : {loop} frames ({AnimationLoop.LoopSeconds(anim):0.###} s)");
            if (anim.ApplyAt(BaseParams(), 0.1) == 0)
            {
                Console.WriteLine("  no track applies to this family's parameters");
                return 1;
            }

            // ── Parity with the batch video's frame render ───────────────────
            int worstDiff = 0;
            var sw = Stopwatch.StartNew();
            foreach (int k in new[] { 0, 1, loop / 3, loop - 1 }.Distinct())
            {
                var cached = AnimationLookAheadFrames.Render(Req(BaseParams()), anim, k, fps, CancellationToken.None);
                var fp = BaseParams();
                anim.ApplyAt(fp, k / (double)fps);
                var batch = BatchRenderer.RenderOneFrame(type, w, h, cx, cy, zoom, iter, theme, quality, 0, fp);
                int diff = 0;
                for (int i = 0; i < w * h; i++) if (cached[i] != batch[i]) diff++;
                worstDiff = Math.Max(worstDiff, diff);
                Console.WriteLine($"  parity frame {k,4}: {diff} of {w * h} pixels differ from the batch video frame");
            }
            Console.WriteLine($"  parity        : {(worstDiff == 0 ? "exact" : "DIFFERS")} ({sw.Elapsed.TotalSeconds:F1} s)");

            // ── One frame's cost in each quality (the host's FractalRenderHost.LookAheadRequest) ──
            PosterRequest LiveReq(FractalParameters p) => Req(p) with
            {
                LiveFrame = true, LivePrecision = LivePrecision.Auto, GpuComputeAllowed = true,
            };
            double FrameMs(Func<FractalParameters, PosterRequest> make)
            {
                AnimationLookAheadFrames.Render(make(BaseParams()), anim, 1, fps, CancellationToken.None);   // warm (GPU device, JIT)
                var c = Stopwatch.StartNew();
                for (int k = 2; k < 5; k++) AnimationLookAheadFrames.Render(make(BaseParams()), anim, k, fps, CancellationToken.None);
                return c.Elapsed.TotalMilliseconds / 3;
            }
            double finalMs = FrameMs(Req), liveMs = FrameMs(LiveReq);
            static string Route(PosterRequest r)
            {
                var c = PosterRenderer.BuildCaptureCalculator(r);
                if (c == null) return "Mandelbrot path";
                c.Calculate(CancellationToken.None);
                return c is FracturingFog.Render.IGpuRouteSource g ? $"{g.LastGpuRoute.State}: {g.LastGpuRoute.Reason}" : "no GPU route";
            }
            Console.WriteLine($"  frame cost    : Live {liveMs:F0} ms ({Route(LiveReq(BaseParams()))}), "
                + $"Final {finalMs:F0} ms ({Route(Req(BaseParams()))}); {finalMs / Math.Max(0.001, liveMs):F1}x");
            bool useFinal = string.Equals(Environment.GetEnvironmentVariable("FF_ANIMCACHE_QUALITY"), "final", StringComparison.OrdinalIgnoreCase);
            Func<FractalParameters, PosterRequest> warmReq = useFinal ? Req : LiveReq;
            Console.WriteLine($"  warm-up in    : {(useFinal ? "Final" : "Live")} quality");

            // ── Warm-up and playback ─────────────────────────────────────────
            var presents = new List<double>();
            var clock = Stopwatch.StartNew();
            var settings = new AnimationSettings
            {
                LookAheadEnabled = true, LookAheadFps = fps, LookAheadMode = AnimationLookAheadMode.Wait,
            };
            long budget = AnimationLookAheadPlayer.BudgetBytes(settings);
            var (cw, ch) = AnimationFrameCache.FitFrameSize(w, h, loop, budget);
            Console.WriteLine($"  budget        : {budget >> 20} MB (automatic); frames cached at {cw}x{ch}"
                + (cw != w ? $" ({100.0 * cw / w:F0}% of {w}x{h}) to fit the loop" : ""));
            PosterRequest Sized(FractalParameters p) => warmReq(p) with { Width = cw, Height = ch };
            using var player = new AnimationLookAheadPlayer(
                () => new AnimationLookAheadPlayer.Source(cw, ch, "probe",
                    (k, ct) => AnimationLookAheadFrames.Render(Sized(BaseParams()), anim, k, fps, ct), w, h),
                (_, _, _) => { lock (presents) presents.Add(clock.Elapsed.TotalSeconds); },
                anim, settings);

            double limit = double.TryParse(Environment.GetEnvironmentVariable("FF_ANIMCACHE_LIMIT"), out var lim) ? lim : 600;
            double firstPass = -1;
            while (!player.Stats.LoopComplete && clock.Elapsed.TotalSeconds < limit && player.LastError == null)
            {
                if (firstPass < 0 && player.Stats.Stride > 0)
                {
                    firstPass = clock.Elapsed.TotalSeconds;
                    int shownFp; lock (presents) shownFp = presents.Count;
                    Console.WriteLine($"  first pass    : 1 frame in {player.Stats.Stride} cached in {firstPass:F1} s "
                        + $"({player.Stats.Cached} frames); {shownFp} shown, playing at real time from here");
                }
                Thread.Sleep(20);
            }
            double warm = clock.Elapsed.TotalSeconds;
            if (player.LastError != null) { Console.WriteLine($"  render failed: {player.LastError.Message}"); return 1; }
            if (!player.Stats.LoopComplete)
            {
                var st = player.Stats;
                Console.WriteLine($"  the loop was not cached within {limit} s ({st.Cached}/{st.LoopFrames}, 1 frame in {st.Stride} done, "
                    + $"{player.Stats.Rendered} renders, {1000 * limit / Math.Max(1, st.Rendered):F0} ms a frame)");
                return 1;
            }
            int shownWarm;
            lock (presents) shownWarm = presents.Count;
            var s = player.Stats;
            double perFrame = warm / Math.Max(1, s.Rendered);
            Console.WriteLine($"  warm-up       : loop cached in {warm:F1} s ({s.Rendered} renders, {perFrame * 1000:F0} ms a frame); "
                + $"{shownWarm} frames shown meanwhile ({shownWarm / warm:F1} a second)");
            Console.WriteLine($"  memory        : {s.Bytes / (1024.0 * 1024.0):F0} MB of {s.BudgetBytes / (1024 * 1024)} MB");

            int p0 = player.Presented;
            double t0 = clock.Elapsed.TotalSeconds;
            Thread.Sleep(3000);
            double secs = clock.Elapsed.TotalSeconds - t0;
            double rate = (player.Presented - p0) / secs;
            Console.WriteLine($"  playback      : {rate:F1} frames a second from the cache (frame rate {fps}); "
                + $"live would show about {1 / perFrame:F2} a second");
            bool ok = worstDiff == 0 && rate >= 0.9 * fps;
            Console.WriteLine(ok ? "PASS" : "FAIL");
            return ok ? 0 : 1;
        }
    }
}
