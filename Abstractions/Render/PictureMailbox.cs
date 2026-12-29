// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2439: how a finished picture gets from the thread that calculated it to the user interface's
// render thread, which uploads and draws it. Free of any user interface type, so that the rules
// (who may touch which buffer, who waits for what) can be tested by themselves.

using System;
using System.Diagnostics;
using System.Runtime.Intrinsics;
using System.Threading;

namespace FracturingFog.Render;

/// <summary>
/// Three picture buffers between one writer (the render host, under its device lock) and one reader
/// (the user interface's render thread): one held by the reader, one waiting for it, one to write in.
/// A writer that is faster than the screen waits here, as it would in Present.
/// </summary>
public sealed class PictureMailbox
{
    /// <summary>One picture, as the reader sees it. Alpha is 255 everywhere.</summary>
    public sealed class Picture
    {
        /// <summary>Pinned, and at least Width x Height long.</summary>
        public uint[] Pixels { get; internal set; } = [];
        public int Width { get; internal set; }
        public int Height { get; internal set; }
    }

    public enum Turn
    {
        /// <summary>Nothing to draw, ask for the next turn.</summary>
        Idle,
        /// <summary>A new picture waits: draw.</summary>
        Draw,
        /// <summary>Nothing has come for a while: ask for no more turns until woken.</summary>
        Stop,
    }

    /// <summary>Turns go on this long after the last picture, so that a drag never has to wake the reader again.</summary>
    public const double KeepTurningMs = 1000;

    /// <summary>A picture not taken for this long is taken to be off the screen (window minimised or
    /// covered): then nobody waits, as Present does not wait for a hidden window either.</summary>
    public const int GiveUpMs = 150;

    /// <summary>The clock everything here is timed by; tests put one in that they move by hand.</summary>
    public TimeProvider Time { get; init; } = TimeProvider.System;

    private readonly object _lock = new();
    private readonly Picture[] _all = [new(), new(), new()];
    private Picture? _written, _waiting, _held;
    private bool _awake, _wakeSent, _unseen, _drew;
    private long _returned, _lastTurn, _lastTaken;

    /// <summary>Asks the reader to start its turns again. Called on the writer's thread, outside the lock.</summary>
    public Action? WakeRequested { get; set; }

    /// <summary>How fast the screen turns over, and whether drawing keeps up with it.</summary>
    public RedrawMeter Meter { get; } = new();

    /// <summary>The window has another size: what was measured does not hold any more.</summary>
    public void Resized() { lock (_lock) Meter.Reset(); }

    // ── writer ──────────────────────────────────────────────────────────

    /// <summary>Copy a picture in. Its alpha becomes 255: FF's frames can hold less, which the native
    /// window ignores and the user interface would blend with.</summary>
    public void Write(uint[] bgra, int width, int height)
    {
        int n = checked(width * height);
        if (width <= 0 || height <= 0 || bgra.Length < n) return;
        Picture p;
        lock (_lock)
        {
            p = _written ?? Free();
            _written = null;
        }
        // Not kept when far too large: three pictures of a full screen are 60 MB.
        if (p.Pixels.Length < n || p.Pixels.Length > 4L * n + 65536) p.Pixels = GC.AllocateUninitializedArray<uint>(n, pinned: true);
        CopyOpaque(bgra.AsSpan(0, n), p.Pixels);
        p.Width = width;
        p.Height = height;
        lock (_lock) _written = p;
    }

    private Picture Free()
    {
        foreach (var p in _all) if (p != _waiting && p != _held) return p;
        throw new InvalidOperationException();   // three buffers, two of them taken
    }

    /// <summary>
    /// Hand over what was written. With <paramref name="pace"/> this returns when the next picture may
    /// be started: a picture that took less than a turn of the screen waits until it has been taken
    /// (starting the next one sooner would only make it older when it is shown); one that took longer
    /// returns at once, so that waiting for the screen costs it no frames (10 ms of work at 200 Hz: 91
    /// instead of 67 a second). There is never more than one picture waiting.
    /// </summary>
    public void Hand(bool pace)
    {
        bool wake = false;
        lock (_lock)
        {
            if (_written is not { } p) return;
            bool quick = Ms(Time.GetTimestamp() - _returned) < 0.75 * Meter.PeriodMs;
            if (pace) WaitWhileWaiting(null);
            _waiting = p;
            _written = null;
            if (_awake) { if (pace && quick) WaitWhileWaiting(p); }
            else if (!_wakeSent) wake = _wakeSent = true;
            _returned = Time.GetTimestamp();
        }
        if (wake) WakeRequested?.Invoke();
    }

    private void WaitWhileWaiting(Picture? which)
    {
        long end = Time.GetTimestamp() + GiveUpMs * Stopwatch.Frequency / 1000;
        while (_awake && !_unseen && _waiting != null && (which == null || _waiting == which))
        {
            int left = (int)Math.Ceiling(Ms(end - Time.GetTimestamp()));
            if (left <= 0) { _unseen = true; return; }
            Monitor.Wait(_lock, left);
        }
    }

    /// <summary>The colour at a point of the newest picture handed over; the point is given in a view
    /// of <paramref name="viewW"/> x <paramref name="viewH"/> that shows the whole picture.</summary>
    public bool TryPixel(int x, int y, int viewW, int viewH, out uint bgra)
    {
        bgra = 0;
        lock (_lock)
        {
            if ((_waiting ?? _held) is not { Width: > 0 } p || x < 0 || y < 0 || x >= viewW || y >= viewH) return false;
            bgra = p.Pixels[(int)((long)y * p.Height / viewH) * p.Width + (int)((long)x * p.Width / viewW)];
            return true;
        }
    }

    // ── reader ──────────────────────────────────────────────────────────

    /// <summary>The reader takes turns from now on.</summary>
    public void Start()
    {
        lock (_lock)
        {
            _wakeSent = false;
            if (_awake) return;
            _awake = true;
            _lastTurn = 0;
            _lastTaken = Time.GetTimestamp();
        }
    }

    /// <summary>The reader is gone (or no longer the one that shows pictures): nobody waits for it.</summary>
    public void Stop()
    {
        lock (_lock)
        {
            _awake = _wakeSent = false;
            Monitor.PulseAll(_lock);
        }
    }

    /// <summary>One turn of the screen. <paramref name="now"/> is a timestamp of <see cref="Time"/>.</summary>
    public Turn Next(long now)
    {
        lock (_lock)
        {
            if (!_awake) return Turn.Stop;
            if (_lastTurn != 0) Meter.Add(Ms(now - _lastTurn), _drew);
            _lastTurn = now;
            _drew = false;
            if (_waiting != null) return Meter.TakeGap() ? Turn.Idle : Turn.Draw;
            if (Ms(now - _lastTaken) < KeepTurningMs) return Turn.Idle;
            _awake = false;
            return Turn.Stop;
        }
    }

    /// <summary>Take the waiting picture. True when there was one; <see cref="Held"/> is then new.</summary>
    public bool Take()
    {
        lock (_lock)
        {
            if (_waiting is not { } p) return false;
            _held = p;
            _waiting = null;
            _unseen = false;
            _drew = true;
            _lastTaken = Time.GetTimestamp();
            Monitor.PulseAll(_lock);
            return true;
        }
    }

    /// <summary>The picture taken last. It stays as it is until the next <see cref="Take"/>, so it can
    /// be uploaded again after a driver reset.</summary>
    public Picture? Held => _held;

    private static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

    /// <summary>Copy pixels with alpha set to 255.</summary>
    public static void CopyOpaque(ReadOnlySpan<uint> from, Span<uint> to)
    {
        int i = 0;
        ref uint s = ref System.Runtime.InteropServices.MemoryMarshal.GetReference(from);
        ref uint d = ref System.Runtime.InteropServices.MemoryMarshal.GetReference(to[..from.Length]);
        var a = Vector256.Create(0xFF000000u);
        for (; i <= from.Length - 8; i += 8) (Vector256.LoadUnsafe(ref s, (nuint)i) | a).StoreUnsafe(ref d, (nuint)i);
        for (; i < from.Length; i++) to[i] = from[i] | 0xFF000000u;
    }
}

/// <summary>
/// Compares turns of the screen in which a picture was drawn with turns in which nothing was. When the
/// graphics card cannot redraw the window in one turn, the turn after a drawn picture comes late
/// (GT 710 above about 2.8 million pixels: every second refresh is missed, Render-Surface-Spike.md §5).
/// </summary>
public sealed class RedrawMeter
{
    private const int DrawnNeeded = 24, IdleNeeded = 12;
    private readonly double[] _drawn = new double[DrawnNeeded], _idle = new double[IdleNeeded];
    private int _nDrawn, _nIdle, _sinceGap;

    /// <summary>Leave out a picture now and then while none of the turns are idle, to learn what an
    /// idle one takes. Only for `auto`, which decides by it.</summary>
    public bool Judging { get; set; }

    /// <summary>Forget everything (another window size).</summary>
    public void Reset() => _nDrawn = _nIdle = _sinceGap = 0;

    public void Add(double ms, bool drawn)
    {
        if (ms is <= 0 or > 250) return;   // the window was minimised, or the machine slept
        if (drawn) { _drawn[_nDrawn++ % DrawnNeeded] = ms; _sinceGap++; }
        else _idle[_nIdle++ % IdleNeeded] = ms;
    }

    /// <summary>One turn of the screen in ms.</summary>
    public double PeriodMs => _nIdle >= 3 ? Median(_idle, _nIdle) : _nDrawn >= 3 ? Median(_drawn, _nDrawn) : 1000.0 / 60;

    /// <summary>What a turn takes when a picture is drawn, in ms; 0 when not known.</summary>
    public double DrawnMs => _nDrawn >= 3 ? Median(_drawn, _nDrawn) : 0;

    /// <summary>
    /// Pictures come at about half the rate of the screen or less, and at under 55 a second. A fast
    /// screen that misses single refreshes (RTX 5080: 173 of 200) is good enough.
    /// </summary>
    public bool TooSlow => _nDrawn >= DrawnNeeded && _nIdle >= IdleNeeded && DrawnMs > 1.6 * PeriodMs && DrawnMs > 18;

    internal bool TakeGap()
    {
        if (!Judging || _nDrawn < DrawnNeeded || _nIdle >= IdleNeeded || _sinceGap < 4) return false;
        _sinceGap = 0;
        return true;
    }

    private static double Median(double[] ring, int n)
    {
        Span<double> v = stackalloc double[Math.Min(n, ring.Length)];
        ring.AsSpan(0, v.Length).CopyTo(v);
        v.Sort();
        return v[v.Length / 2];
    }
}
