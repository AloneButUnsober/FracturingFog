// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Diagnostics;
using System.Threading;

namespace FracturingFog.Server.Tests;

/// <summary>A clock that stands still until a test moves it, so that a busy machine changes nothing (#2464, #2439).</summary>
internal sealed class HandClock : TimeProvider
{
    private long _ticks = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks;

    public void Pass(TimeSpan time) => Interlocked.Add(ref _ticks, time.Ticks);
    public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _ticks), TimeSpan.Zero);
    public override long TimestampFrequency => Stopwatch.Frequency;
    public override long GetTimestamp() => (long)((Interlocked.Read(ref _ticks) - new DateTime(2025, 1, 1).Ticks) * ((double)Stopwatch.Frequency / TimeSpan.TicksPerSecond));
}
