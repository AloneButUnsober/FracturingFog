// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Server/Cluster/Protocol/LiveFrameDtos.cs
// #2200 (U4 of #2195) — the live cluster calls. A client (the live view) splits one
// heavy frame into tiles, keeps some to render itself and hands the rest to the
// workers; tiles come back as they finish, not as one merged artifact.
//
//   live.submit  client → master   plan the frame, queue the workers' tiles first
//   live.poll    client → master   tiles delivered since the last poll (raw BGRA in
//                                  the binary trailer), plus pending / in-flight ids
//   live.take    client → master   take back tiles no worker has claimed yet
//   live.cancel  client → master   drop the frame: queued tiles go, late tiles are
//                                  refused (a worker never starts a dropped tile)
//
// Both sides plan with the same deterministic planner (TilePlanner, no worker hints),
// so a tile id means the same rectangle on the client and on the master.

using System.Collections.Generic;
using System.Text.Json.Serialization;

using FracturingFog.Server.Protocol;

namespace FracturingFog.Server.Cluster.Protocol;

public sealed class LiveSubmitDto
{
    /// <summary>The client's own frame id (its render sequence). Echoed back on every
    /// tile so a late tile of an older frame can never be drawn.</summary>
    [JsonPropertyName("frameId")] public long FrameId { get; set; }

    /// <summary>The whole frame (image mode, full width and height, decorations off).</summary>
    [JsonPropertyName("request")] public RenderRequestDto Request { get; set; } = new();

    /// <summary>Tile side in pixels, as the client planned it.</summary>
    [JsonPropertyName("tilePixels")] public int TilePixels { get; set; }

    /// <summary>True: exact sub-rect tiles (TilePlanner.PlanImageSubRect); false: the
    /// classic per-tile geometry (TilePlanner.PlanImage).</summary>
    [JsonPropertyName("subRect")] public bool SubRect { get; set; }

    /// <summary>Tile ids the client renders itself; never queued for the workers.</summary>
    [JsonPropertyName("localTiles")] public List<int> LocalTiles { get; set; } = new();
}

public sealed class LiveAckDto
{
    /// <summary>Empty when no frame was queued (no worker is connected).</summary>
    [JsonPropertyName("liveId")] public string LiveId { get; set; } = "";
    [JsonPropertyName("tileCount")] public int TileCount { get; set; }
    /// <summary>Tiles queued for the workers.</summary>
    [JsonPropertyName("workerTiles")] public int WorkerTiles { get; set; }
    /// <summary>Registered, not quiesced workers when the frame was queued.</summary>
    [JsonPropertyName("workers")] public int Workers { get; set; }
}

public sealed class LivePollDto
{
    [JsonPropertyName("liveId")] public string LiveId { get; set; } = "";
    /// <summary>How long the master may hold the call when no tile is ready (capped).</summary>
    [JsonPropertyName("waitMs")] public int WaitMs { get; set; } = 100;
}

public sealed class LiveTileDto
{
    [JsonPropertyName("tileId")] public int TileId { get; set; }
    [JsonPropertyName("offsetX")] public int OffsetX { get; set; }
    [JsonPropertyName("offsetY")] public int OffsetY { get; set; }
    [JsonPropertyName("width")] public int Width { get; set; }
    [JsonPropertyName("height")] public int Height { get; set; }
    [JsonPropertyName("workerId")] public string WorkerId { get; set; } = "";
    [JsonPropertyName("workerName")] public string WorkerName { get; set; } = "";
    [JsonPropertyName("renderMs")] public long RenderMs { get; set; }
    /// <summary>Where this tile's BGRA bytes start in the reply's binary trailer.</summary>
    [JsonPropertyName("byteOffset")] public int ByteOffset { get; set; }
    [JsonPropertyName("byteLength")] public int ByteLength { get; set; }
}

public sealed class LivePollResultDto
{
    [JsonPropertyName("frameId")] public long FrameId { get; set; }
    [JsonPropertyName("tiles")] public List<LiveTileDto> Tiles { get; set; } = new();
    /// <summary>Worker tiles nobody has claimed yet.</summary>
    [JsonPropertyName("pending")] public List<int> Pending { get; set; } = new();
    [JsonPropertyName("inFlight")] public List<int> InFlight { get; set; } = new();
    /// <summary>Tiles a worker failed: the client renders them itself.</summary>
    [JsonPropertyName("failed")] public List<int> Failed { get; set; } = new();
    /// <summary>The frame is unknown (cancelled, expired or never queued).</summary>
    [JsonPropertyName("gone")] public bool Gone { get; set; }
}

public sealed class LiveTakeDto
{
    [JsonPropertyName("liveId")] public string LiveId { get; set; } = "";
    [JsonPropertyName("tileIds")] public List<int> TileIds { get; set; } = new();
}

public sealed class LiveTakeResultDto
{
    /// <summary>The ids that were still pending and are now the client's.</summary>
    [JsonPropertyName("taken")] public List<int> Taken { get; set; } = new();
}

public sealed class LiveCancelDto
{
    [JsonPropertyName("liveId")] public string LiveId { get; set; } = "";
}

public sealed class LiveCancelAckDto
{
    [JsonPropertyName("cancelled")] public bool Cancelled { get; set; }
}
