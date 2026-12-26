// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// GpuQueryWait.cs - #2394: the wait for a GPU pass to finish, shared by the D3D11 kernels.
//
// A D3D11 event query answers S_FALSE (1) while the GPU works, S_OK (0) when it is done
// and a failing HRESULT (negative) once the device is lost (a driver reset, a TDR, an
// adapter change). Five kernels polled "until it is S_OK", so on a lost device they
// polled for ever: one busy core and a frame that never ended, unless the caller
// cancelled it. The wait now ends on an error too, and the caller throws it, as the
// readback's Map does.

using System;
using System.Threading;

namespace FracturingFog.Calculators.Gpu;

/// <summary>Waits for a GPU pass by polling its query.</summary>
public static class GpuQueryWait
{
    /// <summary>Poll <paramref name="poll"/> (an HRESULT) until it is S_OK or an error, or until
    /// <paramref name="ct"/> is cancelled. Returns the last HRESULT: 0 = done, negative = the
    /// device failed, positive = cancelled while the GPU was still working.</summary>
    public static int Until(Func<int> poll, CancellationToken ct = default)
    {
        while (true)
        {
            int hr = poll();
            if (hr <= 0 || ct.IsCancellationRequested) return hr;
            Thread.Yield();
        }
    }
}
