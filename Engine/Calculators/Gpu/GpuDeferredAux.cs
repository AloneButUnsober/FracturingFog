// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// GpuDeferredAux.cs
//
// #1332 — lazy readback of a GPU-coloured frame's per-pixel outputs. A frame the
// GPU coloured end to end (a GPU palette) needs only its colour on the CPU to be
// shown; the iteration count, smooth count and final z / dz (24 of the 28 bytes a
// pixel used to cost in the GPU → CPU copy) are read by optional consumers only:
// histogram equalisation, relief, the HUD probe, the solid-frame rescue, region
// tools. The calculator runs IGpuKernel.RunDeferred and records the frame here;
// each buffer's getter calls Need, which copies that output from the GPU the first
// time anything reads it. The distance buffer (filled on the CPU from the final
// z / dz) is deferred the same way. Readers see the same bytes the eager path wrote.
//
// Ordering. The kernel keeps one pending frame and flushes it into its arrays
// before any other dispatch reuses its GPU buffers, so a frame can't be lost to a
// later dispatch, and a frame superseded by its own calculator's next dispatch is
// dropped (those arrays are about to be overwritten). A CPU writer reaching a
// buffer through its getter first materialises the pending output, then
// overwrites it: correct, and paid once on a GPU → CPU path change.
//
// #2028 — a deep frame coloured on the GPU (GpuDeepShade) defers more: its smooth,
// distance, normal and final z / dz buffers all come from one CPU pass (the "fill") over
// the iterations and the raw final z / dz, so they are pending together. The final z
// arrays then hold the raw values between the readback and the fill, both under the
// lock; FinalZ stays pending until the fill is done.

using System;
using System.Runtime.CompilerServices;
using System.Threading;
using FracturingFog.Rendering;

namespace FracturingFog.Calculators.Gpu;

internal sealed class GpuDeferredAux
{
    public const int Iterations = (int)GpuAuxOutputs.Iterations;
    public const int Smooth = (int)GpuAuxOutputs.Smooth;
    public const int FinalZ = (int)GpuAuxOutputs.FinalZ;
    /// <summary>The CPU-derived distance buffer (needs Iterations + FinalZ).</summary>
    public const int Distance = 8;
    /// <summary>#2028 — the CPU-derived normal buffers (a deep frame's).</summary>
    public const int Normals = 16;
    /// <summary>Every buffer a frame may leave pending.</summary>
    public const int Everything = Iterations | Smooth | FinalZ | Distance | Normals;

    private readonly object _gate = new();
    private int _pending;
    private int _unread;    // the kernel's outputs not yet read back
    private int _derived;   // the pending buffers the fill writes
    private IGpuKernel? _kernel;
    private int[]? _token;
    private Action? _fill;

    /// <summary>The outputs not yet on the CPU (diagnostics / tests).</summary>
    public int Pending => Volatile.Read(ref _pending);

    /// <summary>Make <paramref name="part"/> current on the CPU (no-op when it is).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Need(int part)
    {
        if ((Volatile.Read(ref _pending) & part) != 0) Materialize(part);
    }

    /// <summary>Record a deferred frame: <paramref name="pending"/> from the kernel
    /// (whose frame is named by <paramref name="iterDst"/>), plus the
    /// <paramref name="derived"/> buffers when <paramref name="fill"/> is given: it writes
    /// them from the iterations and final z / dz, on the backing arrays, not the
    /// getters (which would wait for it).</summary>
    public void Defer(IGpuKernel kernel, int[] iterDst, GpuAuxOutputs pending, Action? fill, int derived = Distance)
    {
        lock (_gate)
        {
            _kernel = kernel;
            _token = iterDst;
            _fill = fill;
            _unread = (int)pending;
            _derived = fill != null ? derived : 0;
            Volatile.Write(ref _pending, _unread | _derived);
        }
    }

    /// <summary>Forget a deferred frame: the caller is about to overwrite every
    /// deferred buffer (a new dispatch) or reallocated them.</summary>
    public void Discard()
    {
        if (Volatile.Read(ref _pending) == 0) return;
        lock (_gate)
        {
            Volatile.Write(ref _pending, 0);
            Clear();
        }
    }

    /// <summary>#2028 — <see cref="Discard"/>, and the kernel forgets it too: its next
    /// dispatch would otherwise first copy the frame into its arrays, unless that dispatch
    /// writes the same ones (the wavefront seed's doesn't).</summary>
    public void Drop()
    {
        if (Volatile.Read(ref _pending) == 0) return;
        lock (_gate)
        {
            if (_unread != 0)
            {
                try { _kernel!.DropDeferred(_token!); }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[GpuDeferredAux] drop failed: {ex.Message}"); }
            }
            Volatile.Write(ref _pending, 0);
            Clear();
        }
    }

    private void Clear()
    {
        _unread = _derived = 0;
        _kernel = null;
        _token = null;
        _fill = null;
    }

    private void Materialize(int part)
    {
        lock (_gate)
        {
            int need = _pending & part;
            if (need == 0) return;   // another thread got here first
            bool derive = (need & _derived) != 0;
            int gpu = need & (int)GpuAuxOutputs.All;
            if (derive) gpu |= Iterations | FinalZ;   // the fill reads them
            gpu &= _unread;
            if (gpu != 0)
            {
                try { _kernel!.ReadDeferred(_token!, (GpuAuxOutputs)gpu); }
                catch (Exception ex)
                {
                    // Device loss or a disposed kernel: the arrays keep what they held.
                    System.Diagnostics.Debug.WriteLine($"[GpuDeferredAux] deferred readback failed: {ex.Message}");
                }
                _unread &= ~gpu;
                Volatile.Write(ref _pending, _pending & ~(gpu & ~_derived));   // (a derived one waits for the fill)
            }
            if (derive)
            {
                _fill!();
                Volatile.Write(ref _pending, _pending & ~_derived);
                _derived = 0;
            }
            if (_pending == 0) Clear();
        }
    }
}
