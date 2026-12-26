// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Threading;
using FracturingFog.Calculators.Gpu;
using SharpGen.Runtime;
using Vortice.Direct3D11;

namespace FracturingFog.Rendering;

/// <summary>The D3D11 side of <see cref="GpuQueryWait"/>.</summary>
internal static class D3D11QueryWait
{
    /// <summary>Wait until the GPU reaches the ended event query <paramref name="done"/>, or until
    /// <paramref name="ct"/> is cancelled. A lost device throws, as the readback's Map does.</summary>
    public static void WaitFor(this ID3D11DeviceContext ctx, ID3D11Query done, CancellationToken ct = default)
    {
        int hr = GpuQueryWait.Until(() => ctx.GetData(done, IntPtr.Zero, 0, AsyncGetDataFlags.None).Code, ct);
        if (hr < 0) throw new SharpGenException(new Result(hr));
    }
}
