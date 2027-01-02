// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Client/LiveCluster/LiveClusterTransports.cs
//
// #2200 (U4 of #2195) — the live calls over a client TLS connection, and the local
// tile renderer: this machine renders a tile exactly as a worker does (the engine's
// PNG, decoded to BGRA by the cluster codec — FFWorkerAgent.ExecuteAndDeliverAsync), so
// its tiles and the workers' are the same pixels.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.Server;
using FracturingFog.Server.Cluster;
using FracturingFog.Server.Cluster.Protocol;

namespace FracturingFog.Client.LiveCluster;

/// <summary>The live calls over one <see cref="FFClientConnection"/>. Calls are serialised
/// (the poll loop and the take-backs share the TLS stream); a call that times out or
/// fails leaves the stream unusable, so the service drops this transport and connects
/// again.</summary>
public sealed class ConnectionLiveTransport : ILiveClusterTransport, IAsyncDisposable
{
    private readonly FFClientConnection _conn;
    private readonly SemaphoreSlim _one = new(1, 1);

    public ConnectionLiveTransport(FFClientConnection conn) => _conn = conn;

    public static async Task<ILiveClusterTransport> ConnectAsync(FFClientConnection.ConnectOptions opts, CancellationToken ct)
        => new ConnectionLiveTransport(await FFClientConnection.ConnectAsync(opts, ct).ConfigureAwait(false));

    private async Task<T> One<T>(Func<Task<T>> call, CancellationToken ct)
    {
        await _one.WaitAsync(ct).ConfigureAwait(false);
        try { return await call().ConfigureAwait(false); }
        finally { _one.Release(); }
    }

    public Task<LiveAckDto> SubmitAsync(LiveSubmitDto submit, CancellationToken ct)
        => One(() => _conn.LiveSubmitAsync(submit, ct), ct);

    public Task<(LivePollResultDto Result, byte[] Pixels)> PollAsync(string liveId, int waitMs, CancellationToken ct)
        => One(() => _conn.LivePollAsync(liveId, waitMs, ct), ct);

    public Task<IReadOnlyList<int>> TakeAsync(string liveId, IReadOnlyList<int> tileIds, CancellationToken ct)
        => One<IReadOnlyList<int>>(async () => (await _conn.LiveTakeAsync(liveId, tileIds, ct).ConfigureAwait(false)).Taken, ct);

    public Task CancelAsync(string liveId, CancellationToken ct)
        => One(() => _conn.LiveCancelAsync(liveId, ct), ct);

    public ValueTask DisposeAsync() => _conn.DisposeAsync();
}

/// <summary>Renders one tile on this machine the way a worker does.</summary>
public sealed class EngineLiveTileRenderer
{
    private readonly IFractalRenderEngine _engine;
    private readonly IClusterImageCodec _codec;
    private readonly string _workRoot;

    public EngineLiveTileRenderer(IFractalRenderEngine engine, IClusterImageCodec codec, string? workRoot = null)
    {
        _engine = engine;
        _codec = codec;
        _workRoot = workRoot ?? global::FracturingFog.Abstractions.FileLocations.Work("ff-live-cluster");
    }

    public async Task<byte[]> RenderAsync(TileJobDto tile, CancellationToken ct)
    {
        string dir = Path.Combine(_workRoot, $"t{tile.TileId}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var art = await _engine.RenderAsync(tile.Render, dir, QuietLog.Instance, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            byte[] png = await File.ReadAllBytesAsync(art.FilePath, ct).ConfigureAwait(false);
            byte[] bgra = _codec.DecodePngToBgra(png, out int w, out int h);
            if (w != tile.Render.Width || h != tile.Render.Height)
                throw new InvalidDataException($"tile decoded {w}x{h}, expected {tile.Render.Width}x{tile.Render.Height}");
            return bgra;
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    private sealed class QuietLog : ISessionLog
    {
        public static readonly QuietLog Instance = new();
        public void Info(string line) { }
        public void Warn(string line) { }
        public void Err(string line) => System.Diagnostics.Debug.WriteLine("[live-cluster] " + line);
    }
}
