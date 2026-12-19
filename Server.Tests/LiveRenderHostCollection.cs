// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using Xunit;

namespace FracturingFog.Server.Tests;

/// <summary>
/// #2174 — test classes that drive a live <c>FractalRenderHost</c> and wait for its frames run
/// after the parallel phase, one at a time.
/// <para>
/// The host's calc thread is its own, but each frame still needs the shared thread pool: the
/// calculators' <c>Parallel.ForEach</c> row bands run as pool tasks that the calc thread waits
/// for, and the upload is a pool work item. With every pool thread held, a 64×48 Mandelbrot
/// frame never finished (CalcStart, no CalcEnd in 8 s) and completed at once when the pool was
/// freed. In the parallel phase the heavy 3D live-host classes and the rest of the run fill
/// every core and the pool's queue. Sampled on 2026-12-19, with only the 24 live-host classes
/// then in the parallel phase running: 12 cores busy and 13-43 items queued, with about 5
/// completed per 2 s, for the whole minute of a failed wait. That run, like an earlier one,
/// failed a frame wait; the same classes run one at a time passed (352 of 352, 4 min).
/// </para>
/// <para>
/// So frames that take under a second alone missed 60 s and 180 s deadlines in full suites:
/// S1321, S1337, StereoHostWiring, S1269, S1333, DualOrbitProgressive, S1336, S1045 and S1906
/// (#1932). None of the live-host classes already in a serial collection
/// (<see cref="MandelbrotGpuStaticsCollection"/> and others) failed that way.
/// <see cref="S2174LiveHostSerialTests"/> keeps every live-host test class in a serial collection.
/// </para>
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class LiveRenderHostCollection { public const string Name = "LiveRenderHost"; }
