// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using FracturingFog.Abstractions.Animation;
using FracturingFog.Imaging;
using FracturingFog.Models;

namespace FracturingFog.Rendering
{
    /// <summary>
    /// #2198 (U2 of #2195) — one frame of a procedural animation, rendered the way the
    /// batch video poses it: the base parameters with the animation applied at
    /// <see cref="AnimationLoop.FrameTime"/> (<see cref="AnimationDataExtensions.ApplyAt"/>;
    /// frame 0 = the base parameters untouched), rendered offline by
    /// <see cref="PosterRenderer.RenderToPixels(PosterRequest, CancellationToken, out int, out int)"/>
    /// at the request's size.
    /// </summary>
    public static class AnimationLookAheadFrames
    {
        public static uint[] Render(PosterRequest baseRequest, AnimationData data, int frame, double fps, CancellationToken ct)
        {
            ArgumentNullException.ThrowIfNull(baseRequest);
            ArgumentNullException.ThrowIfNull(data);
            var p = (baseRequest.FractalParameters ?? new FractalParameters()).Clone();
            data.ApplyAt(p, AnimationLoop.FrameTime(frame, fps));
            ct.ThrowIfCancellationRequested();
            return PosterRenderer.RenderToPixels(baseRequest with { FractalParameters = p }, ct, out _, out _);
        }

        private static readonly JsonSerializerOptions s_fingerprintJson = new()
        {
            IncludeFields = true,
            ReferenceHandler = ReferenceHandler.IgnoreCycles,
            NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
            MaxDepth = 64,
        };

        /// <summary>A string that changes whenever something that shapes the frames changes:
        /// the request (view, size, quality, grade, every parameter) as JSON, plus the colour
        /// map's identity (a theme change installs a new map). Null when the request cannot
        /// be serialised — the caller then treats every change notice as a change.</summary>
        public static string? Fingerprint(PosterRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            try
            {
                var map = request.ColorMap;
                string json = JsonSerializer.Serialize(request with { ColorMap = null! }, s_fingerprintJson);
                return map == null ? json
                    : json + "|" + map.GetType().FullName + "#" + RuntimeHelpers.GetHashCode(map);
            }
            catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or JsonException or ArgumentException)
            {
                return null;
            }
        }
    }

    /// <summary>
    /// #2198 (U2 of #2195) — plays an animation from an <see cref="AnimationFrameCache"/>.
    /// A background loop runs the animation clock: frame k = <c>floor(t × fps)</c> (wrapped
    /// into the loop), moves the cache's playhead there and presents the frame when it is
    /// cached. A loop that fits the budget fills coarse to fine and plays in real time,
    /// showing the nearest cached frame at or before the clock, so the animation runs at its
    /// own speed from the first pass and gets smoother. A loop that does not fit (or no loop)
    /// plays straight: <see cref="AnimationLookAheadMode.Wait"/> holds the clock at a frame
    /// not cached yet (smooth), <see cref="AnimationLookAheadMode.Drop"/> keeps real time and
    /// skips it. Frames cached smaller than the window (<see cref="Source.DisplayWidth"/>) are
    /// scaled up to it when presented.
    /// <para>
    /// Changes: the host calls <see cref="NotifyChanged"/> on every render request. From
    /// that call on nothing is presented until the source has been rebuilt (after a short
    /// debounce, so a slider drag rebuilds once): an unchanged fingerprint keeps the cache,
    /// a changed one resets it (new generation). Presenting happens under the same lock as
    /// <see cref="NotifyChanged"/>, so once it returns no frame of the old settings reaches
    /// the screen.
    /// </para>
    /// </summary>
    public sealed class AnimationLookAheadPlayer : IDisposable
    {
        /// <summary>What the frames are rendered from: their size, the settings' fingerprint
        /// (null: unknown, always counts as changed), the frame renderer, and the size they
        /// are shown at (0: their own).</summary>
        public sealed record Source(int Width, int Height, string? Fingerprint, AnimationFrameCache.FrameRenderer Render,
            int DisplayWidth = 0, int DisplayHeight = 0)
        {
            public int ShownWidth => DisplayWidth > 0 ? DisplayWidth : Width;
            public int ShownHeight => DisplayHeight > 0 ? DisplayHeight : Height;
        }

        /// <summary>The cache budget in bytes for <paramref name="settings"/> on this computer
        /// (the automatic budget is a quarter of its memory).</summary>
        public static long BudgetBytes(AnimationSettings settings)
        {
            ArgumentNullException.ThrowIfNull(settings);
            long total = 0;
            try { total = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes; } catch { }
            return (long)AnimationSettings.ResolveLookAheadBudgetMb(settings.LookAheadBudgetMb, total) * 1024 * 1024;
        }

        /// <summary>Quiet time after the last change notice before the source is rebuilt.</summary>
        public static readonly TimeSpan RebuildDebounce = TimeSpan.FromMilliseconds(150);

        private readonly Func<Source> _build;
        private readonly Action<uint[], int, int> _present;
        private readonly Action<string>? _status;
        private readonly AnimationFrameCache _cache;
        private readonly object _presentGate = new();
        private readonly ManualResetEventSlim _stop = new(false);
        private readonly Task _loop;
        private readonly double _fps;
        private readonly AnimationLookAheadMode _mode;
        private readonly int _loopFrames;
        private Source _source;
        private long _generation;
        private bool _dirty;
        private long _dirtyStamp;
        private long _dirtyAtTicks;
        private uint[]? _presentA, _presentB;
        private bool _flip;
        private volatile int _shown = -1;
        private int _presented;
        private volatile bool _disposed;
        private volatile string? _paused;

        /// <param name="build">Builds the current source (called on the player's thread).</param>
        /// <param name="present">Shows a w × h BGRA buffer (a copy the player owns; it alternates
        /// two buffers, so the one passed stays intact until the next-but-one present).</param>
        public AnimationLookAheadPlayer(Func<Source> build, Action<uint[], int, int> present,
            AnimationData data, AnimationSettings settings, Action<string>? status = null)
        {
            _build = build ?? throw new ArgumentNullException(nameof(build));
            _present = present ?? throw new ArgumentNullException(nameof(present));
            ArgumentNullException.ThrowIfNull(data);
            ArgumentNullException.ThrowIfNull(settings);
            _status = status;
            _fps = Math.Clamp(settings.LookAheadFps, AnimationSettings.MinLookAheadFps, AnimationSettings.MaxLookAheadFps);
            _mode = settings.LookAheadMode;
            _loopFrames = AnimationLoop.LoopFrames(data, _fps);
            long budget = BudgetBytes(settings);
            _source = _build();
            _cache = new AnimationFrameCache(_source.Render, _source.Width, _source.Height, _loopFrames, budget);
            _generation = _cache.Generation;
            _loop = Task.Factory.StartNew(Run, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }

        public double Fps => _fps;
        public int LoopFrames => _loopFrames;
        public AnimationCacheStats Stats => _cache.Stats;

        /// <summary>The frame on screen (-1 before the first).</summary>
        public int ShownFrame => _shown;

        /// <summary>Frames presented so far.</summary>
        public int Presented => Volatile.Read(ref _presented);

        /// <summary>The cache's generation the player presents from.</summary>
        public long Generation { get { lock (_presentGate) return _generation; } }

        /// <summary>Why playback is paused (the source could not be built), or null.</summary>
        public string? PausedReason => _paused;

        /// <summary>#1245 — the user's pause: the clock stands still, the frame stays.</summary>
        public bool Held { get => _held; set => _held = value; }
        private volatile bool _held;

        /// <summary>The last render error, if the cache stopped on one.</summary>
        public Exception? LastError => _cache.LastError;

        /// <summary>Settings may have changed: present nothing until the source is rebuilt.</summary>
        public void NotifyChanged()
        {
            lock (_presentGate)
            {
                _dirty = true;
                _dirtyStamp++;
                _dirtyAtTicks = Stopwatch.GetTimestamp();
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _stop.Set();
            try { _loop.Wait(2000); } catch { }
            _cache.Dispose();
        }

        private void Run()
        {
            var clock = Stopwatch.StartNew();
            double t = 0;                       // animation seconds
            double last = 0;
            double nextStatus = 0;
            double loopSeconds = _loopFrames > 0 ? _loopFrames / _fps : 0;
            while (!_stop.IsSet)
            {
                double now = clock.Elapsed.TotalSeconds;
                double dt = now - last;
                last = now;

                TryRebuild();

                int k = (int)Math.Floor(t * _fps + 1e-9);
                if (_loopFrames > 0) k %= _loopFrames;
                // A loop that fits plays in real time while it fills coarse to fine.
                bool coarse = _loopFrames > 0 && _cache.Capacity >= _loopFrames;
                bool realTime = coarse || _mode == AnimationLookAheadMode.Drop;
                // Real time: fill from where the playhead will be when a render is done.
                if (realTime)
                    _cache.Lead = (int)Math.Ceiling(_cache.AverageRenderSeconds * _fps);
                _cache.SetPlayhead(k);

                bool ready = false;
                lock (_presentGate)
                {
                    if (!_dirty && _cache.TryGet(k, _generation, out var px))
                    {
                        ready = true;
                        if (k != _shown) PresentCopy(px, k);
                    }
                    else if (!_dirty && coarse)
                    {
                        // Not cached yet: the nearest cached frame before it (an earlier pass's).
                        for (int d = 1; d < _loopFrames; d++)
                        {
                            int j = ((k - d) % _loopFrames + _loopFrames) % _loopFrames;
                            if (!_cache.TryGet(j, _generation, out var pj)) continue;
                            if (j != _shown) PresentCopy(pj, j);
                            break;
                        }
                    }
                }

                if (!_held && (ready || realTime))
                {
                    double tn = t + Math.Min(dt, 0.25);    // a stall does not jump the clock far
                    // Wait: a late tick (the renders keep every core busy) must not carry the
                    // clock into frames that are not cached yet. It lands on the last cached
                    // frame before the first missing one (shown next), or, already there, holds
                    // at the missing one until it is cached.
                    if (!realTime)
                    {
                        int from = (int)Math.Floor(t * _fps + 1e-9), to = (int)Math.Floor(tn * _fps + 1e-9);
                        for (int j = from + 1; j <= to; j++)
                        {
                            int jj = _loopFrames > 0 ? j % _loopFrames : j;
                            if (_cache.TryGet(jj, _generation, out _)) continue;
                            tn = (j - 1 > from ? j - 1 : j) / _fps;
                            break;
                        }
                    }
                    t = tn;
                    if (loopSeconds > 0 && t >= loopSeconds) t %= loopSeconds;
                }

                if (_status != null && now >= nextStatus)
                {
                    nextStatus = now + 0.5;
                    try { _status(StatusText()); } catch { }
                }

                // Sleep to the next frame boundary when this one is up, else poll.
                double toNext = ready || coarse ? (Math.Floor(t * _fps + 1e-9) + 1) / _fps - t : 0.005;
                int ms = (int)Math.Clamp(Math.Ceiling(toNext * 1000), 1, 50);
                _stop.Wait(ms);
            }
        }

        private void TryRebuild()
        {
            long stamp;
            lock (_presentGate)
            {
                if (!_dirty) return;
                double quiet = (Stopwatch.GetTimestamp() - _dirtyAtTicks) / (double)Stopwatch.Frequency;
                if (quiet < RebuildDebounce.TotalSeconds) return;
                stamp = _dirtyStamp;
            }

            Source next;
            try { next = _build(); }
            catch (Exception ex)
            {
                // Nothing is presented while paused (live frames show); retry in half a second.
                _paused = ex.Message;
                lock (_presentGate)
                    _dirtyAtTicks = Stopwatch.GetTimestamp() + (long)(0.35 * Stopwatch.Frequency);
                return;
            }
            _paused = null;

            lock (_presentGate)
            {
                if (stamp != _dirtyStamp) return;   // changed again while building: wait for quiet
                bool same = next.Fingerprint != null && next.Fingerprint == _source.Fingerprint
                    && next.Width == _source.Width && next.Height == _source.Height;
                if (!same)
                {
                    _generation = _cache.Reset(next.Render, next.Width, next.Height, _loopFrames);
                    _source = next;
                    _shown = -1;
                }
                _dirty = false;
            }
        }

        // Under _presentGate.
        private void PresentCopy(uint[] px, int frame)
        {
            int sw = _source.Width, sh = _source.Height;
            int w = _source.ShownWidth, h = _source.ShownHeight;
            int n = w * h;
            ref uint[]? buf = ref (_flip ? ref _presentB : ref _presentA);
            if (buf == null || buf.Length != n) buf = new uint[n];
            if (w == sw && h == sh) Array.Copy(px, buf, n);
            else FracturingFog.Abstractions.Imaging.ImageResampler.ResizeBilinear(px, sw, sh, buf, w, h);
            _flip = !_flip;
            try { _present(buf, w, h); }
            catch { /* a present failure (window closing) must not stop playback */ }
            _shown = frame;
            Interlocked.Increment(ref _presented);
        }

        private string StatusText()
        {
            var s = _cache.Stats;
            if (_paused is { } why)
                return $"Animation cache paused: {why}";
            if (_cache.LastError is { } err)
                return $"Animation cache stopped: {err.Message}";
            double mb = s.Bytes / (1024.0 * 1024.0);
            long budgetMb = s.BudgetBytes / (1024 * 1024);
            var src = _source;
            string size = src.Width != src.ShownWidth || src.Height != src.ShownHeight
                ? $"; frames {src.Width}x{src.Height} ({100.0 * src.Width / Math.Max(1, src.ShownWidth):F0}% of the window) to fit {budgetMb} MB"
                : string.Empty;
            if (s.LoopComplete)
                return $"Animation cache: loop of {s.LoopFrames} frames cached, playing at {_fps:0} frames/s{size}";
            double avg = _cache.AverageRenderSeconds;
            string per = avg > 0 ? $", {avg:0.00} s a frame" : string.Empty;
            if (s.LoopFits)
            {
                string pass = s.Stride > 1 ? $"every {Ordinal(s.Stride)} frame ready" : "filling the first pass";
                string eta = avg > 0 ? $"; full speed in about {Duration((s.LoopFrames - s.Cached) * avg)}" : string.Empty;
                return $"Animation cache: {pass} ({s.Cached}/{s.LoopFrames}){eta}{per}{size}";
            }
            if (s.LoopFrames > 0)
                return $"Animation cache: the {s.LoopFrames}-frame loop does not fit {budgetMb} MB even at {AnimationFrameCache.MinFitScale * 100:0}% size: "
                    + $"playing straight, {s.Ahead} ahead{per}{size}";
            return $"Animation cache: {s.Cached} cached (no loop), {s.Ahead} ahead, {mb:F0} of {budgetMb} MB{per}{size}";
        }

        private static string Ordinal(int n) => n + ((n % 100) is 11 or 12 or 13 ? "th" : (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" });

        /// <summary>A rough duration: "40 s", "3 min", "1 h 5 min".</summary>
        public static string Duration(double seconds)
        {
            if (seconds < 60) return $"{Math.Max(1, Math.Round(seconds)):0} s";
            double min = Math.Round(seconds / 60);
            if (min < 60) return $"{min:0} min";
            int h = (int)(min / 60);
            return $"{h} h {min - h * 60:0} min";
        }
    }
}
