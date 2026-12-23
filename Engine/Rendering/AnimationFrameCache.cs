// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace FracturingFog.Rendering
{
    /// <summary>#2198 — what the look-ahead cache holds right now.</summary>
    public readonly record struct AnimationCacheStats(
        int Cached, int Ahead, int LoopFrames, int Capacity, long Bytes, long BudgetBytes,
        int Rendered, int Evicted, long Generation, int Stride = 0)
    {
        /// <summary>Every frame of the loop is cached: playback no longer renders.</summary>
        public bool LoopComplete => LoopFrames > 0 && Cached >= LoopFrames;

        /// <summary>The whole loop fits the budget, so it fills coarse to fine.</summary>
        public bool LoopFits => LoopFrames > 0 && Capacity >= LoopFrames;
    }

    /// <summary>
    /// #2198 (U2 of #2195) — a frame cache filled ahead of a playhead by one background
    /// worker. Frames are indexed by frame number (the animation's pose at
    /// <c>k / fps</c>); with a loop of <c>L</c> frames, frame <c>k</c> and <c>k + L</c> are one
    /// entry and the playhead wraps. The worker renders the first missing frame in the
    /// window ahead of the playhead (the whole loop when it fits the budget, else as many
    /// frames as fit), so a loop that fits plays from memory for ever. A loop that fits
    /// fills coarse to fine: every <see cref="CoarseStride"/>-th frame first, then the
    /// frames halfway between, and so on, so real-time playback shows the whole animation
    /// (in steps) after the first pass and gets smoother with each.
    /// <para>
    /// Budget: at most <see cref="Capacity"/> = budget / (w × h × 4) frames are held; to
    /// make room the frame furthest behind the playhead goes first. The frame being
    /// rendered and the renderer's own buffers are outside the budget.
    /// </para>
    /// <para>
    /// Never stale: <see cref="Reset"/> (new settings) bumps <see cref="Generation"/>,
    /// cancels the frame in flight and empties the cache; a frame finished under an older
    /// generation is dropped, and <see cref="TryGet(int, long, out uint[])"/> serves only
    /// the caller's generation.
    /// </para>
    /// </summary>
    public sealed class AnimationFrameCache : IDisposable
    {
        /// <summary>Renders frame <c>frame</c>; returns a w × h BGRA buffer the cache keeps.</summary>
        public delegate uint[] FrameRenderer(int frame, CancellationToken ct);

        private readonly object _gate = new();
        private readonly Dictionary<int, uint[]> _frames = new();
        private readonly AutoResetEvent _wake = new(false);
        private readonly long _budget;
        private readonly Task _worker;
        private FrameRenderer _render;
        private int _width, _height, _loop, _capacity, _playhead;
        private long _generation;
        private CancellationTokenSource _genCts = new();
        private volatile bool _disposed;
        private bool _faulted;
        private int _rendered, _evicted;
        private int _lead;
        private double _avgRenderSeconds;

        /// <param name="loopFrames">Frames in one loop (frame k + loopFrames = frame k), or 0
        /// to play straight with no loop.</param>
        public AnimationFrameCache(FrameRenderer render, int width, int height, int loopFrames, long budgetBytes)
        {
            _render = render ?? throw new ArgumentNullException(nameof(render));
            if (budgetBytes <= 0) throw new ArgumentOutOfRangeException(nameof(budgetBytes));
            _budget = budgetBytes;
            SetShape(width, height, loopFrames);
            _worker = Task.Factory.StartNew(Run, CancellationToken.None,
                TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }

        /// <summary>Bytes one w × h BGRA frame takes.</summary>
        public static long FrameBytes(int width, int height) => (long)width * height * 4;

        /// <summary>The first pass of a coarse-to-fine fill caches every n-th frame: the
        /// largest power of two up to 32 that leaves at least four frames in the pass.</summary>
        public static int CoarseStride(int loopFrames)
        {
            int s = 1;
            while (s < 32 && s * 2 * 4 <= loopFrames) s *= 2;
            return s;
        }

        /// <summary>Smallest frame scale the cache renders at to fit a loop in its budget.</summary>
        public const double MinFitScale = 0.25;

        /// <summary>The frame size the cache renders at: the window's when the loop fits the
        /// budget there (or there is no loop), else the largest size with the window's aspect
        /// at which all <paramref name="loopFrames"/> frames fit, down to
        /// <see cref="MinFitScale"/> of the window (a loop that does not fit even then plays
        /// straight at that size).</summary>
        public static (int Width, int Height) FitFrameSize(int width, int height, int loopFrames, long budgetBytes)
        {
            if (width <= 0 || height <= 0) return (width, height);
            if (loopFrames <= 0 || CapacityFor(width, height, budgetBytes) >= loopFrames) return (width, height);
            double s = Math.Sqrt(budgetBytes / ((double)loopFrames * FrameBytes(width, height)));
            s = Math.Max(MinFitScale, Math.Min(1.0, s));
            int w = Math.Max(1, (int)(width * s)), h = Math.Max(1, (int)(height * s));
            while (CapacityFor(w, h, budgetBytes) < loopFrames && s > MinFitScale)
            {
                s = Math.Max(MinFitScale, s * 0.99);
                w = Math.Max(1, (int)(width * s)); h = Math.Max(1, (int)(height * s));
            }
            return (w, h);
        }

        /// <summary>Frames that fit in <paramref name="budgetBytes"/> at w × h.</summary>
        public static int CapacityFor(int width, int height, long budgetBytes)
            => width <= 0 || height <= 0 ? 0 : (int)Math.Min(int.MaxValue, budgetBytes / FrameBytes(width, height));

        public int Width { get { lock (_gate) return _width; } }
        public int Height { get { lock (_gate) return _height; } }
        public int LoopFrames { get { lock (_gate) return _loop; } }
        public int Capacity { get { lock (_gate) return _capacity; } }
        public long Generation { get { lock (_gate) return _generation; } }

        /// <summary>The last exception a render threw (the worker stops until
        /// <see cref="Reset"/> after one, rather than retry a failing frame for ever).</summary>
        public Exception? LastError { get; private set; }

        /// <summary>Frames ahead of the playhead the worker starts filling at (the rest of
        /// the window follows): real-time playback sets the frames one render takes, so a
        /// frame is done by the time the playhead reaches it instead of just after.</summary>
        public int Lead
        {
            get { lock (_gate) return _lead; }
            set
            {
                lock (_gate)
                {
                    int v = Math.Max(0, value);
                    if (v == _lead) return;
                    _lead = v;
                }
                Wake();
            }
        }

        /// <summary>Running average of one frame's render time, in seconds (0 before the first).</summary>
        public double AverageRenderSeconds { get { lock (_gate) return _avgRenderSeconds; } }

        /// <summary>Frames kept ahead of the playhead, the playhead's own included.</summary>
        private int Window => _loop > 0 ? Math.Min(_loop, _capacity) : _capacity;

        /// <summary>Move the playhead; the worker fills ahead of it.</summary>
        public void SetPlayhead(int frame)
        {
            lock (_gate)
            {
                int f = Normalize(frame);
                if (f == _playhead) return;
                _playhead = f;
            }
            Wake();
        }

        /// <summary>Frame <paramref name="frame"/> when it is cached under
        /// <paramref name="generation"/> (the caller's settings).</summary>
        public bool TryGet(int frame, long generation, out uint[] pixels)
        {
            lock (_gate)
            {
                if (generation == _generation && _frames.TryGetValue(Normalize(frame), out var px))
                {
                    pixels = px;
                    return true;
                }
            }
            pixels = Array.Empty<uint>();
            return false;
        }

        /// <summary>Frame <paramref name="frame"/> under the current generation.</summary>
        public bool TryGet(int frame, out uint[] pixels)
        {
            long gen;
            lock (_gate) gen = _generation;
            return TryGet(frame, gen, out pixels);
        }

        /// <summary>New settings: drop every frame, cancel the one in flight, and fill again
        /// with <paramref name="render"/> at the given shape. Returns the new generation.</summary>
        public long Reset(FrameRenderer render, int width, int height, int loopFrames)
        {
            ArgumentNullException.ThrowIfNull(render);
            long gen;
            lock (_gate)
            {
                _genCts.Cancel();   // not disposed: the worker may still hold its token
                _genCts = new CancellationTokenSource();
                _generation++;
                _frames.Clear();
                _render = render;
                _faulted = false;
                LastError = null;
                SetShape(width, height, loopFrames);
                gen = _generation;
            }
            Wake();
            return gen;
        }

        public AnimationCacheStats Stats
        {
            get
            {
                lock (_gate)
                {
                    int ahead = 0, window = Window;
                    for (int d = 0; d < window; d++)
                    {
                        if (!_frames.ContainsKey(Normalize(_playhead + d))) break;
                        ahead++;
                    }
                    return new AnimationCacheStats(_frames.Count, ahead, _loop, _capacity,
                        _frames.Count * FrameBytes(_width, _height), _budget, _rendered, _evicted, _generation,
                        FilledStride());
                }
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            lock (_gate) _genCts.Cancel();
            Wake();
            // A render in flight was cancelled; do not hold the caller (a region jump on the
            // UI thread) for long while it winds down: the worker drops its frame and exits.
            try { _worker.Wait(200); } catch { }
            lock (_gate) _frames.Clear();
        }

        private void SetShape(int width, int height, int loopFrames)
        {
            if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width));
            int cap = CapacityFor(width, height, _budget);
            if (cap < 1) throw new ArgumentException($"A {width}x{height} frame does not fit the cache budget.", nameof(width));
            _width = width;
            _height = height;
            _loop = Math.Max(0, loopFrames);
            _capacity = cap;
            _playhead = Normalize(_playhead);
        }

        private void Wake()
        {
            try { _wake.Set(); } catch (ObjectDisposedException) { }
        }

        private int Normalize(int f) => _loop > 0 ? ((f % _loop) + _loop) % _loop : Math.Max(0, f);

        /// <summary>Playback steps from the playhead to <paramref name="f"/>: 0..L-1 in a loop;
        /// negative = behind the playhead (straight playback).</summary>
        private int Ahead(int f) => _loop > 0 ? ((f - _playhead) % _loop + _loop) % _loop : f - _playhead;

        /// <summary>A loop that fits: the finest stride whose frames are all cached (1 = the
        /// whole loop), or 0 before the first pass is done. Otherwise 0.</summary>
        private int FilledStride()
        {
            if (_loop <= 0 || _capacity < _loop) return 0;
            int best = 0;
            for (int s = CoarseStride(_loop); s >= 1; s >>= 1)
            {
                for (int f = 0; f < _loop; f += s)
                    if (!_frames.ContainsKey(f)) return best;
                best = s;
            }
            return best;
        }

        private int NextMissing()
        {
            if (_faulted) return -1;
            if (_loop > 0 && _capacity >= _loop)
            {
                // Coarse to fine: each pass starts where the playhead will be when the
                // render is done (Lead) and goes once round the loop.
                int from = _playhead + Math.Min(_lead, _loop - 1);
                for (int s = CoarseStride(_loop); s >= 1; s >>= 1)
                    for (int d = 0; d < _loop; d++)
                    {
                        int f = Normalize(from + d);
                        if (f % s == 0 && !_frames.ContainsKey(f)) return f;
                    }
                return -1;
            }
            int window = Window;
            int lead = Math.Min(_lead, window - 1);
            for (int d = 0; d < window; d++)
            {
                int f = Normalize(_playhead + (lead + d) % window);
                if (!_frames.ContainsKey(f)) return f;
            }
            return -1;
        }

        // Called under _gate, before a frame inside the window is added: evict outside it.
        // Frames are only added inside the window and the window is at most the capacity,
        // so a full cache always holds a frame outside the window to evict.
        private void MakeRoom()
        {
            int window = Window;
            while (_frames.Count >= _capacity && _frames.Count > 0)
            {
                int worst = -1, worstScore = int.MinValue;
                foreach (int f in _frames.Keys)
                {
                    int a = Ahead(f);
                    // Behind the playhead first (most behind wins), then furthest ahead.
                    int score = a < 0 ? int.MaxValue / 2 - a : a;
                    if (a >= 0 && a < window) continue;   // the window is never evicted
                    if (score > worstScore) { worstScore = score; worst = f; }
                }
                if (worst < 0) break;
                _frames.Remove(worst);
                _evicted++;
            }
        }

        private void Run()
        {
            while (!_disposed)
            {
                int target;
                long gen;
                FrameRenderer render;
                CancellationToken token;
                int w, h;
                lock (_gate)
                {
                    target = NextMissing();
                    gen = _generation;
                    render = _render;
                    token = _genCts.Token;
                    w = _width;
                    h = _height;
                }
                if (target < 0)
                {
                    _wake.WaitOne(250);
                    continue;
                }

                uint[]? px = null;
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                try
                {
                    px = render(target, token);
                }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    lock (_gate)
                    {
                        if (gen == _generation)
                        {
                            LastError = ex;
                            _faulted = true;
                        }
                    }
                }
                if (px == null || px.Length < w * h) continue;

                lock (_gate)
                {
                    // A frame of superseded settings, or one the playhead has left behind.
                    if (_disposed || gen != _generation) continue;
                    // The render time counts even for a frame dropped below: real-time playback
                    // sizes its lead from it, and a lead of 0 would leave every frame behind.
                    double secs = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) / (double)System.Diagnostics.Stopwatch.Frequency;
                    _avgRenderSeconds = _avgRenderSeconds == 0 ? secs : 0.8 * _avgRenderSeconds + 0.2 * secs;
                    int a = Ahead(target);
                    if (a < 0 || a >= Window) continue;
                    MakeRoom();
                    if (_frames.Count >= _capacity) continue;
                    _frames[target] = px;
                    _rendered++;
                }
            }
        }
    }
}
