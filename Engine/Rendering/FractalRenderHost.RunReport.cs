// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// The run report of the frame on screen and the convergence check of the live view (#2235), for the Reliability panel
// and the file beside a saved picture. Only types that integrate trajectories have one.

using System;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.Imaging;
using FracturingFog.Models;
using FracturingFog.Render;

namespace FracturingFog.Rendering
{
    public sealed partial class FractalRenderHost
    {
        private sealed record CheckedView(string Settings, ConvergenceReport Report);

        private readonly object _runLock = new();
        private RunReport? _lastRun;
        private string? _lastRunSettings;
        private CheckedView? _checkedView;

        /// <summary>The report of the frame last shown, or null when its type has none. After a convergence check it carries the
        /// check for as long as the view and its settings stay the same.</summary>
        public RunReport? LastRunReport { get { lock (_runLock) return _lastRun; } }

        // What decides the outcomes: the view and every parameter, not the theme. Null (cannot tell) never equals another.
        private static string? SettingsOf(PosterRequest r) => AnimationLookAheadFrames.Fingerprint(r with { ColorMap = null!, Path = "" });

        /// <summary>A frame was finished: keep its report. Runs on the frame's own thread, while <paramref name="calc"/> still holds it.</summary>
        private void NoteRun(object calc, in RenderFrameInfo f, FractalParameters p)
        {
            RunReport? r = null;
            string? settings = null;
            if (RunReportBuilder.ByDefault(f.FractalType, p))
            {
                try
                {
                    r = RunReportBuilder.Of(calc, f.FractalType, p, f.Width, f.Height, f.CenterX, f.CenterY, f.Zoom, f.ZoomLog10, f.Trust);
                    settings = SettingsOf(RunView(f.FractalType, p, f.Width, f.Height, f.CenterX, f.CenterY, f.Zoom));
                }
                catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentException or InvalidOperationException) { r = null; }   // resized under it
            }
            KeepRun(r, settings);
        }

        private void KeepRun(RunReport? r, string? settings)
        {
            lock (_runLock)
            {
                if (r == null && _lastRun == null) return;   // a type without one, again
                if (_checkedView is { } c)
                {
                    if (r != null && settings == c.Settings) r = r with { Convergence = c.Report };
                    else _checkedView = null;
                }
                _lastRun = r;
                _lastRunSettings = settings;
            }
            RunDiagnostics.Publish(r);
        }

        private static PosterRequest RunView(FractalType type, FractalParameters p, int w, int h, double x, double y, double zoom) => new()
        {
            FractalType = type, Width = w, Height = h, CenterX = x, CenterY = y, Zoom = zoom, MaxIterations = 1, ColorMap = null!,
            FractalParameters = p, Quality = QualityPreset.FromName("Standard"),
        };

        /// <summary>#2235 — check the view on screen, as a saved picture would draw it (its final arithmetic, not a live frame's
        /// cheaper one). Runs in the background on calculators of its own; call it on the UI thread.</summary>
        public async Task<ConvergenceReport> CheckConvergence(IProgress<string> progress, CancellationToken ct)
        {
            var (w, h) = LastPresentedSize;
            if (w <= 0 || h <= 0) return ConvergenceReport.None("There is no frame yet.");
            var live = CreatePosterRequest(w, h, rotate: false, path: "", FracturingFog.Imaging.ImageFileFormat.Png);
            var req = live with { FractalParameters = live.FractalParameters?.Clone(), GpuComputeAllowed = UseGpuCompute };
            string? settings = req.FractalParameters is { } p ? SettingsOf(RunView(req.FractalType, p, w, h, req.CenterX, req.CenterY, req.Zoom)) : null;
            var c = await Task.Run(() => ConvergenceCheck.Run(req, progress: progress, ct: ct), ct).ConfigureAwait(false);
            RunReport? now = null;
            lock (_runLock)
            {
                if (settings != null)
                {
                    _checkedView = new CheckedView(settings, c);
                    if (_lastRun != null && _lastRunSettings == settings) now = _lastRun = _lastRun with { Convergence = c };
                }
            }
            if (now != null) RunDiagnostics.Publish(now);
            return c;
        }
    }
}
