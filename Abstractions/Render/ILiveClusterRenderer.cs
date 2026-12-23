// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// ILiveClusterRenderer.cs
//
// #2200 (U4 of #2195) — the live view's hook into the render cluster. The render host
// asks before each full-size frame whether the cluster wants it (live cluster mode on,
// workers connected, the frame's estimated cost over the threshold, the family tiles,
// the cluster not measured slower than this machine); when it does, the frame's tiles
// are rendered by this machine and the workers and handed to the host as they land.
// The implementation (FracturingFog.Client.LiveCluster.LiveClusterService) sits behind
// this interface so the Engine stays free of the Server / Client projects.

using System;
using System.Threading;
using FracturingFog.ViewState;

namespace FracturingFog.Render
{
    /// <summary>One frame the host offers to the cluster.</summary>
    /// <param name="FrameId">The host's present sequence for the frame: tiles of an older
    /// frame are never drawn.</param>
    /// <param name="State">The view to render (a snapshot; the host does not change it).</param>
    /// <param name="Width">Frame width in pixels.</param>
    /// <param name="Height">Frame height in pixels.</param>
    /// <param name="EstimatedLocalMs">What the host measured for the last full frame of the
    /// same view settings on this machine alone (0: unknown).</param>
    /// <param name="LocalFrameOnGpu">The last local full frame ran on the GPU.</param>
    public readonly record struct LiveClusterQuery(
        long FrameId, FractalViewState State, int Width, int Height,
        double EstimatedLocalMs, bool LocalFrameOnGpu);

    /// <summary>Receives one tile of BGRA pixels (rows of <paramref name="width"/> x 4 bytes)
    /// to draw at (<paramref name="x"/>, <paramref name="y"/>). Called from more than one
    /// thread; never after the frame's token was cancelled.</summary>
    public delegate void LiveClusterTileSink(int x, int y, int width, int height, byte[] bgra, string source);

    public enum LiveClusterOutcome
    {
        /// <summary>The cluster did not take the frame (render it locally).</summary>
        Declined,
        /// <summary>Every tile of the frame went to the sink.</summary>
        Completed,
        /// <summary>The frame's token was cancelled (a newer frame superseded it).</summary>
        Cancelled,
        /// <summary>The frame could not be finished (render it locally).</summary>
        Failed,
    }

    public interface ILiveClusterRenderer
    {
        /// <summary>Cheap test on the render thread: would the cluster take this frame?</summary>
        bool Wants(in LiveClusterQuery query);

        /// <summary>Render the frame through the cluster (blocking the render thread),
        /// handing tiles to <paramref name="sink"/> as they land.</summary>
        LiveClusterOutcome Render(in LiveClusterQuery query, LiveClusterTileSink sink, CancellationToken ct);

        /// <summary>Raised (any thread) when the status text changes: workers in use and
        /// their tile times, or why the cluster is not being used.</summary>
        event EventHandler<string>? StatusChanged;
    }
}
