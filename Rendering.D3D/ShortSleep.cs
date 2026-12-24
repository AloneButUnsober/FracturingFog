// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2206 — a sleep of about half a millisecond. Thread.Sleep(1) lasts until a system clock
// tick, up to ~15.6 ms at Windows' default resolution (measured: --deephostprobe), and a
// waitable timer made with CREATE_WAITABLE_TIMER_HIGH_RESOLUTION doesn't wait for one.
// Unlike timeBeginPeriod it changes nothing outside the timer. The flag needs Windows 10
// version 1803; Create() returns null before that.
// Source: Microsoft Learn, "CreateWaitableTimerExW function (synchapi.h)"
// (Docs/Resources-Bibliography.md#windows-high-resolution-timer).

using System;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace FracturingFog.Rendering;

internal sealed class ShortSleep : IDisposable
{
    private const uint HighResolution = 0x00000002;          // CREATE_WAITABLE_TIMER_HIGH_RESOLUTION
    private const uint ModifyStateAndSynchronize = 0x00100002; // SYNCHRONIZE | TIMER_MODIFY_STATE
    private const uint TimeoutMs = 100;                      // never hang on a timer that doesn't fire

    // A SafeHandle: a wait in flight on another thread keeps the timer open through Dispose.
    private readonly SafeWaitHandle _timer;

    private ShortSleep(SafeWaitHandle timer) => _timer = timer;

    /// <summary>The timer, or null where the OS has no high-resolution one.</summary>
    public static ShortSleep? Create()
    {
        try
        {
            var t = CreateWaitableTimerExW(IntPtr.Zero, null, HighResolution, ModifyStateAndSynchronize);
            if (!t.IsInvalid) return new ShortSleep(t);
            t.Dispose();
            return null;
        }
        catch (EntryPointNotFoundException) { return null; }
    }

    /// <summary>Block for about <paramref name="ms"/>. False (at once) when the timer is
    /// disposed or couldn't be set or waited on: the caller must then wait another way.</summary>
    public bool Sleep(double ms)
    {
        long due = -Math.Max(1, (long)(ms * 10_000));        // relative, in 100 ns units
        try
        {
            return SetWaitableTimer(_timer, in due, 0, IntPtr.Zero, IntPtr.Zero, false)
                && WaitForSingleObject(_timer, TimeoutMs) == 0;
        }
        catch (ObjectDisposedException) { return false; }
    }

    public void Dispose() => _timer.Dispose();

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern SafeWaitHandle CreateWaitableTimerExW(IntPtr attributes, string? name, uint flags, uint access);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWaitableTimer(SafeWaitHandle timer, in long dueTime, int period, IntPtr completion, IntPtr arg, [MarshalAs(UnmanagedType.Bool)] bool resume);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(SafeWaitHandle handle, uint ms);
}
