// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// FroxelVolumeVulkanKernel.cs — GPU froxel volume compute pass (roadmap S6,
// #389 / #408), Vulkan twin of the Windows-only D3D FroxelGpuKernel.
//
// Both compile the SAME dependency-free HLSL (FroxelKernelSource): FXC → cs_5_0
// on D3D, DXC → cs_6_0 -spirv here. The HLSL carries no [[vk::binding]]
// attributes (they break FXC); bindings are pinned with the DXC -fvk-*-shift
// maps used by the rest of the Vulkan backend (b0→0, t0..t2→100..102, u0→200).
//
// Two passes in one command buffer:
//   * CSFroxelIntegrate — one thread per froxel COLUMN, populates + integrates
//     the volume into a float4/cell storage buffer (u0 → binding 200).
//   * CSFroxelComposite — one thread per PIXEL, composites the volume over the
//     fog-free beauty by per-pixel world depth (t0=beauty 100, t1=depth 101,
//     t2=volume 102, u0=output 200).
// A shader-write→shader-read memory barrier between the two dispatches makes the
// composite see the integrate's volume writes.
//
// The GPU twin of FroxelCameraVolume.Apply (FroxelVolumePass.Populate +
// CompositeWorldDepth); the D3D --froxelgpu gate proves the shared HLSL against
// that CPU pass. Memory (#1327, VulkanBuffers): the volume and the two history
// buffers are GPU only (VRAM); beauty and depth, read once per pixel, and the
// output are in host memory or staged in VRAM as VulkanBuffers.OutputsStaged says
// (#1228 / #2294); FF_VULKAN_MEMORY=host keeps every buffer host-visible. Thread-affine: a
// single caller drives Composite. Not internally synchronised.
//
// #1377 — each pass has its own thread-group shape slot (GpuGroupShapes
// "froxel-integrate" / "froxel-composite"), tuned per device on the first
// Composite against RaymarchGroupShapes' representative frame; GPU timestamps
// (VulkanStageTimer) time each pass (LastPassTimes).

using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Silk.NET.Core.Native;
using Silk.NET.Vulkan;
using Buffer = Silk.NET.Vulkan.Buffer;
using Allocated = FracturingFog.Rendering.Vulkan.VulkanBuffer;

using FracturingFog.Rendering.Lighting;   // FroxelGpuUniforms / FroxelLight / FroxelMedium

namespace FracturingFog.Rendering.Vulkan;

/// <summary>Vulkan compute dispatch of the froxel volume pass (#408). See the file
/// header for the two-pass structure, buffer bindings and the parity contract.</summary>
public sealed unsafe class FroxelVolumeVulkanKernel : IDisposable, IFroxelVolumeKernel
{
    // DXC register-class → binding shifts (same maps as VulkanComputeKernel).
    private const int BShift = 0;
    private const int TShift = 100;
    private const int UShift = 200;

    // FroxelParams UBO twin — 14 float4 rows (224 B). Field order MUST track
    // FroxelKernelSource.Hlsl's cbuffer and the D3D FroxelGpuKernel.FroxelParamsBlob.
    [StructLayout(LayoutKind.Sequential)]
    private struct FroxelParamsBlob
    {
        public int Nx, Ny, Nz, W;
        public int H; public float Near, Far, Extent;
        public float BaseDensity, Extinction, Anisotropy, NoiseAmount;
        public float NoiseScale; public int NoiseOctaves; public float ViewX, ViewY;
        public float ViewZ; public int NumLights; public float Feedback; public int HistoryValid;
        public int Type0; public uint Color0; public float I0, Range0;
        public float Dir0x, Dir0y, Dir0z, Inner0;
        public float Pos0x, Pos0y, Pos0z, Outer0;
        public int Type1; public uint Color1; public float I1, Range1;
        public float Dir1x, Dir1y, Dir1z, Inner1;
        public float Pos1x, Pos1y, Pos1z, Outer1;
        public int Type2; public uint Color2; public float I2, Range2;
        public float Dir2x, Dir2y, Dir2z, Inner2;
        public float Pos2x, Pos2y, Pos2z, Outer2;
        // S6 #408 sub-cell reprojection (7 float4 rows).
        public int Reproject; public float CamPx, CamPy, CamPz;
        public float CamRx, CamRy, CamRz, CamUx;
        public float CamUy, CamUz, PrevPx, PrevPy;
        public float PrevPz, PrevRx, PrevRy, PrevRz;
        public float PrevUx, PrevUy, PrevUz, PrevFx;
        public float PrevFy, PrevFz, PrevNear, PrevFar;
        public float PrevExtent, RPad0, RPad1, RPad2;
    }

    private const int ParamBytes = 336;

    // #1327 — every buffer comes from the shared VulkanBuffers (the #1228 placement).
    private readonly VulkanBuffers _mem;

    /// <summary>#1327 — the buffer layout this kernel runs.</summary>
    public VulkanBufferPlacement Placement => _mem.Placement;

    /// <summary>#1327 — the most VRAM this kernel's buffers have held (tests).</summary>
    public long PeakDeviceLocalBytes => _mem.PeakDeviceLocalBytes;

    private readonly VulkanContext _ctx;
    private readonly bool _ownsContext;
    // #1341 — the driver's compiled pipelines, kept on disk ("froxel" cache file).
    private readonly VulkanPipelineCache _pipelineCache;

    /// <summary>#1341 — the pipeline cache's load result (tests / probes).</summary>
    public VulkanPipelineCache PipelineCache => _pipelineCache;

    /// <summary>#1341 — pipelines this kernel created, and the time spent in
    /// vkCreateComputePipelines for them (the driver's SPIR-V → GPU compile).</summary>
    public int PipelinesCreated { get; private set; }
    public double PipelineCreateMs { get; private set; }
    private readonly Vk _vk;
    private readonly Device _device;
    private CommandPool _cmdPool;

    private ShaderModule _integrateModule, _compositeModule;
    private Pipeline _integratePipeline, _compositePipeline;
    private DescriptorSetLayout _dsl;
    private PipelineLayout _layout;

    private Allocated _params;
    private Allocated _volume;               // float4/cell (u0 integrate / t2 composite)
    private Allocated _history;              // float4/cell (u1 integrate) — S6 #408 temporal
    private Allocated _historyPrev;          // float4/cell (t3 integrate) — S6 #408 reproject snapshot
    private Allocated _beauty, _depth, _out;  // output-sized (n)
    private int _volumeCells, _historyCells, _historyPrevCells, _outPixels;
    // S6 #408 sub-cell reprojection — previous frame's camera basis + grid bracket, so
    // the world reprojection maps back into the frame the history was stored from.
    private FroxelHistory.CamBasis _prevCam;
    private double _prevNear, _prevFar, _prevExtent;
    private bool _hasPrevCam;
    // S6 #408 temporal — persistent previous-frame PRE-integration scatter+ext grid
    // (the Vulkan twin of the D3D kernel's device history + the CPU FroxelHistory).
    // Survives across Composite calls; keyed by grid identity so a camera move that
    // changes the slab re-seeds cleanly.
    private long _historyKey;
    private bool _historyValid;
    private bool _disposed;

    public double LastDispatchMs { get; private set; }
    public double LastReadbackMs { get; private set; }

    // #1377 — GPU timestamps of the last Composite (null without timestamp support).
    private readonly VulkanStageTimer _timer;
    private readonly System.Collections.Generic.List<double> _segments = new();
    public GpuStageTimes? LastGpuStageTimes { get; private set; }
    public FroxelPassTimes? LastPassTimes { get; private set; }

    /// <summary>Human-readable backend label.</summary>
    public string Description => $"Vulkan froxel ({_ctx.PickedType}: {_ctx.PickedName})";

    /// <param name="ctx">A context whose logical device is already created.</param>
    /// <param name="ownsContext">When true, <see cref="Dispose"/> also disposes
    /// <paramref name="ctx"/> (see <see cref="TryCreateWithOwnContext"/>).</param>
    /// <param name="placement">#1327 — the buffer layout; null reads FF_VULKAN_MEMORY
    /// (<see cref="VulkanHostMemory.PlacementFromEnvironment"/>).</param>
    public FroxelVolumeVulkanKernel(VulkanContext ctx, bool ownsContext = false, VulkanBufferPlacement? placement = null)
    {
        _ctx = ctx ?? throw new ArgumentNullException(nameof(ctx));
        if (ctx.Device.Handle == 0)
            throw new ArgumentException("VulkanContext has no logical device — call CreateComputeDevice() first.", nameof(ctx));
        _ownsContext = ownsContext;
        _vk = ctx.Vk;
        _device = ctx.Device;
        _mem = new VulkanBuffers(ctx, placement ?? VulkanHostMemory.PlacementFromEnvironment());
        _pipelineCache = new VulkanPipelineCache(ctx, "froxel");   // #1341, before the pipelines are built
        _timer = new VulkanStageTimer(ctx);   // #1377

        var cpci = new CommandPoolCreateInfo
        {
            SType = StructureType.CommandPoolCreateInfo,
            QueueFamilyIndex = ctx.ComputeQueueFamily,
            Flags = CommandPoolCreateFlags.ResetCommandBufferBit,
        };
        Check(_vk.CreateCommandPool(_device, in cpci, null, out _cmdPool), "vkCreateCommandPool");

        BuildPipelines();
        _params = AllocBuffer(ParamBytes, BufferUsageFlags.UniformBufferBit);
        // 1-cell / 1-px stubs so a resize-before-first-dispatch path never binds a
        // zero-handle descriptor (Run reallocates to the real sizes anyway).
        EnsureVolumeBuffer(1);
        EnsureHistoryBuffer(1);
        EnsureHistoryPrevBuffer(1);
        EnsureOutputBuffers(1);
    }

    /// <summary>Create a self-contained kernel that owns a fresh
    /// <see cref="VulkanContext"/> (instance + compute device), or null when no
    /// Vulkan device is available or init fails. Never throws.</summary>
    public static FroxelVolumeVulkanKernel? TryCreateWithOwnContext(VulkanBufferPlacement? placement = null)
    {
        VulkanContext? ctx = null;
        try
        {
            ctx = VulkanContext.CreateInstance();
            if (ctx.EnumerateDevices().Count == 0) { ctx.Dispose(); return null; }
            ctx.CreateComputeDevice();
            return new FroxelVolumeVulkanKernel(ctx, ownsContext: true, placement);
        }
        catch
        {
            ctx?.Dispose();
            return null;
        }
    }

    /// <summary>Populate + integrate the froxel volume for <paramref name="u"/> and
    /// composite it over <paramref name="beauty"/> by <paramref name="worldDepth"/>,
    /// writing the packed-ARGB result into <paramref name="dst"/>. The Vulkan twin of
    /// <see cref="FroxelCameraVolume.Apply"/>.</summary>
    public void Composite(in FroxelGpuUniforms u, uint[] beauty, float[] worldDepth, int w, int h, uint[] dst)
        => Composite(in u, beauty, worldDepth, w, h, dst, feedback: 0.0);

    /// <summary>Temporal overload (roadmap S6, #408). When <paramref name="feedback"/>
    /// &gt; 0 the pre-integration froxel volume is exponentially blended with this
    /// kernel's persistent device-side history for the same grid identity, then stored
    /// back — the Vulkan twin of the D3D <c>FroxelGpuKernel</c> temporal path and the
    /// CPU <see cref="FroxelHistory"/>. A grid change (camera move) re-seeds cleanly.
    /// <paramref name="feedback"/> &lt;= 0 is byte-identical to the single-frame
    /// composite (the history buffer is bound but never read/written by the shader).</summary>
    public void Composite(in FroxelGpuUniforms u, uint[] beauty, float[] worldDepth, int w, int h, uint[] dst,
        double feedback)
        => Composite(in u, beauty, worldDepth, w, h, dst, feedback, reproject: false);

    /// <summary>Sub-cell reprojection overload (roadmap S6, #408). When
    /// <paramref name="reproject"/> is on (with a valid previous frame + camera basis)
    /// the device history is resampled in world space through the current + previous
    /// camera bases instead of blended same-cell — the Vulkan twin of the D3D
    /// <c>FroxelGpuKernel</c> reproject path and <see cref="FroxelHistory.BlendAndStoreReproject"/>.</summary>
    public void Composite(in FroxelGpuUniforms u, uint[] beauty, float[] worldDepth, int w, int h, uint[] dst,
        double feedback, bool reproject)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(FroxelVolumeVulkanKernel));
        if (beauty == null) throw new ArgumentNullException(nameof(beauty));
        if (worldDepth == null) throw new ArgumentNullException(nameof(worldDepth));
        if (dst == null) throw new ArgumentNullException(nameof(dst));
        int n = w * h;
        if (w <= 0 || h <= 0) return;
        if (beauty.Length < n || worldDepth.Length < n || dst.Length < n)
            throw new ArgumentException("froxel GPU buffer too small for w*h");

        var g = u.Grid;
        int cells = g.DimX * g.DimY * g.DimZ;

        EnsureShapes();   // #1377 (may tune: before this frame starts)
        LastGpuStageTimes = null;
        LastPassTimes = null;
        EnsurePipelines();

        // Clamp to match FroxelHistory.BlendAndStore / the D3D kernel.
        double fb = feedback;
        if (fb < 0.0) fb = 0.0; else if (fb > 0.999) fb = 0.999;
        bool temporal = fb > 0.0;
        long key = temporal ? FroxelHistory.GridKey(g) : 0;

        long t0 = Stopwatch.GetTimestamp();
        EnsureVolumeBuffer(cells);
        EnsureHistoryBuffer(cells);   // persists across calls; realloc (size change) drops validity
        EnsureHistoryPrevBuffer(cells);
        EnsureOutputBuffers(n);

        // History validity: only reuse when temporal is on AND the buffer already holds
        // the previous frame for THIS grid. A key change invalidates here; a size change
        // was invalidated by EnsureHistoryBuffer.
        bool historyValid = temporal && _historyValid && _historyKey == key && _historyCells >= cells;
        // S6 #408 sub-cell reprojection: only with a valid previous frame + camera basis
        // + the current camera in the uniforms.
        bool reprojectNow = reproject && historyValid && _hasPrevCam && u.HasCamera;

        // Uploads.
        fixed (uint* p = beauty) WriteBytes(_beauty, p, n * sizeof(uint));
        fixed (float* p = worldDepth) WriteBytes(_depth, p, n * sizeof(float));
        var blob = BuildBlob(in u, w, h, (float)fb, historyValid ? 1 : 0, reprojectNow);
        WriteBytes(_params, &blob, sizeof(FroxelParamsBlob));

        // Two descriptor sets from the shared layout {b0, t0, t1, t2, u0}: the
        // integrate set binds the volume at u0 (200); the composite set binds the
        // volume at t2 (102) + the output at u0 (200). t0/t1/t2 are filled in both
        // sets with valid buffers so no bound descriptor is ever dangling.
        DescriptorPool pool = default;
        CommandBuffer cmd = default;
        try
        {
            var poolSizes = stackalloc DescriptorPoolSize[2]
            {
                new DescriptorPoolSize { Type = DescriptorType.UniformBuffer, DescriptorCount = 2 },
                // 6 SSBO/set (t0,t1,t2,t3,u0,u1) × 2 sets = 12.
                new DescriptorPoolSize { Type = DescriptorType.StorageBuffer, DescriptorCount = 12 },
            };
            var dpci = new DescriptorPoolCreateInfo
            {
                SType = StructureType.DescriptorPoolCreateInfo,
                MaxSets = 2, PoolSizeCount = 2, PPoolSizes = poolSizes,
            };
            Check(_vk.CreateDescriptorPool(_device, in dpci, null, out pool), "vkCreateDescriptorPool");

            var layouts = stackalloc DescriptorSetLayout[2] { _dsl, _dsl };
            var dsai = new DescriptorSetAllocateInfo
            {
                SType = StructureType.DescriptorSetAllocateInfo,
                DescriptorPool = pool, DescriptorSetCount = 2, PSetLayouts = layouts,
            };
            var sets = stackalloc DescriptorSet[2];
            Check(_vk.AllocateDescriptorSets(_device, in dsai, sets), "vkAllocateDescriptorSets");
            DescriptorSet integrateSet = sets[0], compositeSet = sets[1];

            // Bindings per set: {0:params, 100:beauty, 101:depth, 102:volume, 200:<rw>,
            // 201:history}. Integrate's u0 (200) = volume + u1 (201) = history (temporal
            // read/write); composite's u0 (200) = output (it never touches u1, but the
            // shared layout requires a valid buffer there → bind history harmlessly).
            WriteSet(integrateSet, _params.Buffer, _beauty.Buffer, _depth.Buffer, _volume.Buffer, _historyPrev.Buffer, _volume.Buffer, _history.Buffer);
            WriteSet(compositeSet, _params.Buffer, _beauty.Buffer, _depth.Buffer, _volume.Buffer, _historyPrev.Buffer, _out.Buffer, _history.Buffer);

            var cbai = new CommandBufferAllocateInfo
            {
                SType = StructureType.CommandBufferAllocateInfo,
                CommandPool = _cmdPool, Level = CommandBufferLevel.Primary, CommandBufferCount = 1,
            };
            Check(_vk.AllocateCommandBuffers(_device, in cbai, out cmd), "vkAllocateCommandBuffers");

            var begin = new CommandBufferBeginInfo
            {
                SType = StructureType.CommandBufferBeginInfo,
                Flags = CommandBufferUsageFlags.OneTimeSubmitBit,
            };
            Check(_vk.BeginCommandBuffer(cmd, in begin), "vkBeginCommandBuffer");

            // S6 #408 reproject: snapshot the live history into the read-only copy the
            // integrate pass resamples, so neighbour reads don't race the in-place
            // history writes. Barrier: transfer-write → shader-read.
            if (reprojectNow)
            {
                var region = new BufferCopy { SrcOffset = 0, DstOffset = 0, Size = (ulong)(cells * 4 * sizeof(float)) };
                _vk.CmdCopyBuffer(cmd, _history.Buffer, _historyPrev.Buffer, 1, &region);
                var copyBarrier = new MemoryBarrier
                {
                    SType = StructureType.MemoryBarrier,
                    SrcAccessMask = AccessFlags.TransferWriteBit,
                    DstAccessMask = AccessFlags.ShaderReadBit,
                };
                _vk.CmdPipelineBarrier(cmd,
                    PipelineStageFlags.TransferBit, PipelineStageFlags.ComputeShaderBit,
                    0, 1, &copyBarrier, 0, null, 0, null);
            }

            // Pass 1 — populate + integrate every column into the volume.
            // #1377 — timestamps: Begin, after the integrate pass, after the composite pass.
            _timer.BeginFrame();
            _timer.Begin(cmd);
            // #1327 — the staged beauty / depth land before the integrate pass.
            bool uploaded = _mem.FlushPending(cmd);
            if (uploaded) _timer.Mark(cmd, GpuStage.Upload);
            var iSet = integrateSet;
            _vk.CmdBindPipeline(cmd, PipelineBindPoint.Compute, _integratePipeline);
            _vk.CmdBindDescriptorSets(cmd, PipelineBindPoint.Compute, _layout, 0, 1, &iSet, 0, null);
            _vk.CmdDispatch(cmd, _integrateShape.GroupsX(g.DimX), _integrateShape.GroupsY(g.DimY), 1);
            _timer.Mark(cmd, GpuStage.Dispatch);

            // Barrier: integrate's shader writes to the volume must be visible to the
            // composite's shader reads.
            var barrier = new MemoryBarrier
            {
                SType = StructureType.MemoryBarrier,
                SrcAccessMask = AccessFlags.ShaderWriteBit,
                DstAccessMask = AccessFlags.ShaderReadBit,
            };
            _vk.CmdPipelineBarrier(cmd,
                PipelineStageFlags.ComputeShaderBit, PipelineStageFlags.ComputeShaderBit,
                0, 1, &barrier, 0, null, 0, null);

            // Pass 2 — composite over the beauty by per-pixel depth.
            var cSet = compositeSet;
            _vk.CmdBindPipeline(cmd, PipelineBindPoint.Compute, _compositePipeline);
            _vk.CmdBindDescriptorSets(cmd, PipelineBindPoint.Compute, _layout, 0, 1, &cSet, 0, null);
            _vk.CmdDispatch(cmd, _compositeShape.GroupsX(w), _compositeShape.GroupsY(h), 1);
            _timer.Mark(cmd, GpuStage.Dispatch);
            // #1327 — a staged output is copied to its host-cached twin.
            if (_mem.RecordReadback(cmd, new VulkanReadback(_out, (ulong)n * sizeof(uint)))) _timer.Mark(cmd, GpuStage.CopyOut);

            Check(_vk.EndCommandBuffer(cmd), "vkEndCommandBuffer");

            var cmdLocal = cmd;
            var submit = new SubmitInfo
            {
                SType = StructureType.SubmitInfo,
                CommandBufferCount = 1, PCommandBuffers = &cmdLocal,
            };
            Check(_vk.QueueSubmit(_ctx.ComputeQueue, 1, &submit, default), "vkQueueSubmit");
            Check(_vk.QueueWaitIdle(_ctx.ComputeQueue), "vkQueueWaitIdle");
            _segments.Clear();
            LastGpuStageTimes = _timer.EndFrame(_segments);   // #1377 — segments: integrate, composite
            int s0 = uploaded ? 1 : 0;   // #1327: the upload segment comes first
            if (LastGpuStageTimes != null && _segments.Count >= s0 + 2)
                LastPassTimes = new FroxelPassTimes(_segments[s0], _segments[s0 + 1]);

            // The integrate pass wrote the blended scatter+ext into the history buffer;
            // it is now the previous frame for the next Composite with this grid.
            if (temporal)
            {
                _historyKey = key; _historyValid = true;
                _prevCam = u.Camera;
                _prevNear = g.Near; _prevFar = g.Far; _prevExtent = u.Medium.WorldExtent;
                _hasPrevCam = u.HasCamera;
            }
        }
        finally
        {
            if (cmd.Handle != 0) _vk.FreeCommandBuffers(_device, _cmdPool, 1, in cmd);
            if (pool.Handle != 0) _vk.DestroyDescriptorPool(_device, pool, null);
        }

        long tDispatch = Stopwatch.GetTimestamp();
        ReadUints(_out, dst, n);
        long tEnd = Stopwatch.GetTimestamp();
        double freq = Stopwatch.Frequency;
        LastDispatchMs = (tDispatch - t0) * 1000.0 / freq;
        LastReadbackMs = (tEnd - tDispatch) * 1000.0 / freq;
    }

    // Update one descriptor set's six bindings {0, 100, 101, 102, 200, 201}.
    // u1 (201) = the temporal history buffer (S6 #408).
    private void WriteSet(DescriptorSet set, Buffer b0, Buffer t0, Buffer t1, Buffer t2, Buffer t3, Buffer u0, Buffer u1)
    {
        Buffer* bufs = stackalloc Buffer[7] { b0, t0, t1, t2, t3, u0, u1 };
        uint* binds = stackalloc uint[7] { 0, (uint)TShift, (uint)TShift + 1, (uint)TShift + 2, (uint)TShift + 3, (uint)UShift, (uint)UShift + 1 };
        var types = stackalloc DescriptorType[7]
        {
            DescriptorType.UniformBuffer, DescriptorType.StorageBuffer, DescriptorType.StorageBuffer,
            DescriptorType.StorageBuffer, DescriptorType.StorageBuffer, DescriptorType.StorageBuffer,
            DescriptorType.StorageBuffer,
        };
        var infos = stackalloc DescriptorBufferInfo[7];
        var writes = stackalloc WriteDescriptorSet[7];
        for (int i = 0; i < 7; i++)
        {
            infos[i] = new DescriptorBufferInfo { Buffer = bufs[i], Offset = 0, Range = Vk.WholeSize };
            writes[i] = new WriteDescriptorSet
            {
                SType = StructureType.WriteDescriptorSet,
                DstSet = set, DstBinding = binds[i], DescriptorCount = 1,
                DescriptorType = types[i], PBufferInfo = &infos[i],
            };
        }
        _vk.UpdateDescriptorSets(_device, 7, writes, 0, null);
    }

    private FroxelParamsBlob BuildBlob(in FroxelGpuUniforms u, int w, int h, float feedback, int historyValid, bool reproject)
    {
        var g = u.Grid;
        var m = u.Medium;
        var lights = m.Lights;
        int nl = lights?.Length ?? 0;

        FroxelLight L0 = nl > 0 ? lights![0] : default;
        FroxelLight L1 = nl > 1 ? lights![1] : default;
        FroxelLight L2 = nl > 2 ? lights![2] : default;

        return new FroxelParamsBlob
        {
            Nx = g.DimX, Ny = g.DimY, Nz = g.DimZ, W = w,
            H = h, Near = (float)g.Near, Far = (float)g.Far, Extent = (float)m.WorldExtent,
            BaseDensity = (float)m.BaseDensity, Extinction = (float)m.Extinction,
            Anisotropy = (float)m.Anisotropy, NoiseAmount = (float)m.NoiseAmount,
            NoiseScale = (float)m.NoiseScale, NoiseOctaves = m.NoiseOctaves,
            ViewX = (float)m.ViewDx, ViewY = (float)m.ViewDy,
            ViewZ = (float)m.ViewDz, NumLights = nl, Feedback = feedback, HistoryValid = historyValid,
            Type0 = L0.Type, Color0 = L0.Color, I0 = (float)L0.Intensity, Range0 = (float)L0.Range,
            Dir0x = (float)L0.Lx, Dir0y = (float)L0.Ly, Dir0z = (float)L0.Lz, Inner0 = (float)L0.InnerCos,
            Pos0x = (float)L0.PosX, Pos0y = (float)L0.PosY, Pos0z = (float)L0.PosZ, Outer0 = (float)L0.OuterCos,
            Type1 = L1.Type, Color1 = L1.Color, I1 = (float)L1.Intensity, Range1 = (float)L1.Range,
            Dir1x = (float)L1.Lx, Dir1y = (float)L1.Ly, Dir1z = (float)L1.Lz, Inner1 = (float)L1.InnerCos,
            Pos1x = (float)L1.PosX, Pos1y = (float)L1.PosY, Pos1z = (float)L1.PosZ, Outer1 = (float)L1.OuterCos,
            Type2 = L2.Type, Color2 = L2.Color, I2 = (float)L2.Intensity, Range2 = (float)L2.Range,
            Dir2x = (float)L2.Lx, Dir2y = (float)L2.Ly, Dir2z = (float)L2.Lz, Inner2 = (float)L2.InnerCos,
            Pos2x = (float)L2.PosX, Pos2y = (float)L2.PosY, Pos2z = (float)L2.PosZ, Outer2 = (float)L2.OuterCos,

            // S6 #408 sub-cell reprojection — current cam basis + stored previous frame.
            Reproject = reproject ? 1 : 0,
            CamPx = (float)u.Camera.PosX, CamPy = (float)u.Camera.PosY, CamPz = (float)u.Camera.PosZ,
            CamRx = (float)u.Camera.Rx, CamRy = (float)u.Camera.Ry, CamRz = (float)u.Camera.Rz,
            CamUx = (float)u.Camera.Ux, CamUy = (float)u.Camera.Uy, CamUz = (float)u.Camera.Uz,
            PrevPx = (float)_prevCam.PosX, PrevPy = (float)_prevCam.PosY, PrevPz = (float)_prevCam.PosZ,
            PrevRx = (float)_prevCam.Rx, PrevRy = (float)_prevCam.Ry, PrevRz = (float)_prevCam.Rz,
            PrevUx = (float)_prevCam.Ux, PrevUy = (float)_prevCam.Uy, PrevUz = (float)_prevCam.Uz,
            PrevFx = (float)_prevCam.Fx, PrevFy = (float)_prevCam.Fy, PrevFz = (float)_prevCam.Fz,
            PrevNear = (float)_prevNear, PrevFar = (float)_prevFar, PrevExtent = (float)_prevExtent,
        };
    }

    // ── pipelines ───────────────────────────────────────────────────────────────
    private void BuildPipelines()
    {
        // Shared layout {b0 UBO, t0/t1/t2 SSBO, u0 SSBO, u1 SSBO}. The integrate pipeline
        // uses {b0, u0, u1(temporal)}; the composite pipeline uses {b0, t0, t1, t2, u0}.
        // A superset layout is fine — each pipeline only touches the bindings it declares.
        // u1 (201) is the S6 #408 temporal history, statically referenced by
        // CSFroxelIntegrate so it MUST be in the layout even when feedback is 0.
        // {b0, t0, t1, t2, t3(reproject history snapshot), u0, u1(temporal history)}.
        // t3 (103) is statically referenced by CSFroxelIntegrate so it MUST be in the
        // layout even when not reprojecting.
        uint* binds = stackalloc uint[7] { 0, (uint)TShift, (uint)TShift + 1, (uint)TShift + 2, (uint)TShift + 3, (uint)UShift, (uint)UShift + 1 };
        var bindings = stackalloc DescriptorSetLayoutBinding[7];
        for (int i = 0; i < 7; i++)
            bindings[i] = new DescriptorSetLayoutBinding
            {
                Binding = binds[i],
                DescriptorType = i == 0 ? DescriptorType.UniformBuffer : DescriptorType.StorageBuffer,
                DescriptorCount = 1, StageFlags = ShaderStageFlags.ComputeBit,
            };
        var dslci = new DescriptorSetLayoutCreateInfo
        {
            SType = StructureType.DescriptorSetLayoutCreateInfo,
            BindingCount = 7, PBindings = bindings,
        };
        Check(_vk.CreateDescriptorSetLayout(_device, in dslci, null, out _dsl), "vkCreateDescriptorSetLayout");

        var dslLocal = _dsl;
        var plci = new PipelineLayoutCreateInfo
        {
            SType = StructureType.PipelineLayoutCreateInfo,
            SetLayoutCount = 1, PSetLayouts = &dslLocal,
        };
        Check(_vk.CreatePipelineLayout(_device, in plci, null, out _layout), "vkCreatePipelineLayout");

        (_integrateModule, _integratePipeline) = CreatePipeline(FroxelKernelSource.IntegrateEntry);
        (_compositeModule, _compositePipeline) = CreatePipeline(FroxelKernelSource.CompositeEntry);
    }

    // Compile one froxel entry point → (shader module, compute pipeline), reusing
    // the shared _layout. #1377 — in the pass's current group shape (the rewrite
    // reaches both entry points' attributes; only the compiled entry's counts).
    private (ShaderModule, Pipeline) CreatePipeline(string entry)
    {
        var shape = entry == FroxelKernelSource.IntegrateEntry ? _integrateShape : _compositeShape;
        byte[] spirv = DxcCompiler.CompileToSpirv(
            shape.Apply(FroxelKernelSource.Build()), entry, "cs_6_0",
            "-fvk-b-shift", BShift.ToString(), "0",
            "-fvk-t-shift", TShift.ToString(), "0",
            "-fvk-u-shift", UShift.ToString(), "0");

        ShaderModule mod;
        fixed (byte* code = spirv)
        {
            var smci = new ShaderModuleCreateInfo
            {
                SType = StructureType.ShaderModuleCreateInfo,
                CodeSize = (nuint)spirv.Length, PCode = (uint*)code,
            };
            Check(_vk.CreateShaderModule(_device, in smci, null, out mod), "vkCreateShaderModule");
        }

        nint entryPtr = SilkMarshal.StringToPtr(entry);
        try
        {
            var cpci = new ComputePipelineCreateInfo
            {
                SType = StructureType.ComputePipelineCreateInfo,
                Stage = new PipelineShaderStageCreateInfo
                {
                    SType = StructureType.PipelineShaderStageCreateInfo,
                    Stage = ShaderStageFlags.ComputeBit,
                    Module = mod, PName = (byte*)entryPtr,
                },
                Layout = _layout,
            };
            Pipeline created;
            long tPipe = System.Diagnostics.Stopwatch.GetTimestamp();
            Check(_vk.CreateComputePipelines(_device, _pipelineCache.Handle, 1, &cpci, null, &created), "vkCreateComputePipelines");
            PipelineCreateMs += System.Diagnostics.Stopwatch.GetElapsedTime(tPipe).TotalMilliseconds;   // #1341
            PipelinesCreated++;
            _pipelineCache.Save();   // #1341 — write-through: a process can end without disposing the kernel
            return (mod, created);
        }
        finally { SilkMarshal.Free(entryPtr); }
    }

    // ── #1377: thread-group shapes ─────────────────────────────────────────────
    // A slot per pass, both resolved on the first Composite (the integrate pass
    // first, with the composite pass at 8×8; then the composite pass, with the
    // integrate pass at its winner): the override, the stored winner, or a tuning
    // run. A pass's pipeline is dropped whenever its shape changes.
    private GpuGroupShape _integrateShape = GpuGroupShape.Default, _compositeShape = GpuGroupShape.Default;
    private bool _shapesResolved;

    /// <summary>#1377 — the shape <paramref name="slot"/> (froxel-integrate or
    /// froxel-composite) dispatches in (the default until the first Composite).</summary>
    public GpuGroupShape GroupShape(string slot) =>
        slot == GpuGroupShapes.SlotFroxelIntegrate ? _integrateShape : _compositeShape;

    /// <summary>#1377 — the store's device key (see <see cref="VulkanGroupShapes.DeviceKey"/>).</summary>
    public string GroupShapeDeviceKey => VulkanGroupShapes.DeviceKey(_ctx);

    private void EnsureShapes()
    {
        if (_shapesResolved) return;
        _shapesResolved = true;   // first: the tuning frames re-enter Composite
        string hash = GpuGroupShapes.SourceHash("vulkan-spv\n" + FroxelKernelSource.Build());
        var candidates = VulkanGroupShapes.Candidates(_ctx);
        foreach (string slot in new[] { GpuGroupShapes.SlotFroxelIntegrate, GpuGroupShapes.SlotFroxelComposite })
        {
            var winner = GpuGroupShapes.Resolve(GroupShapeDeviceKey, slot, hash, candidates,
                shape => { SetShape(slot, shape); return RaymarchGroupShapes.TimeFroxel(this, slot); });
            SetShape(slot, winner);
        }
    }

    // Every Composite waits for its queue, so no pipeline is in flight here.
    private void SetShape(string slot, GpuGroupShape shape)
    {
        if (slot == GpuGroupShapes.SlotFroxelIntegrate)
        {
            if (_integrateShape == shape) return;
            _integrateShape = shape;
            if (_integratePipeline.Handle != 0) { _vk.DestroyPipeline(_device, _integratePipeline, null); _integratePipeline = default; }
            if (_integrateModule.Handle != 0) { _vk.DestroyShaderModule(_device, _integrateModule, null); _integrateModule = default; }
        }
        else
        {
            if (_compositeShape == shape) return;
            _compositeShape = shape;
            if (_compositePipeline.Handle != 0) { _vk.DestroyPipeline(_device, _compositePipeline, null); _compositePipeline = default; }
            if (_compositeModule.Handle != 0) { _vk.DestroyShaderModule(_device, _compositeModule, null); _compositeModule = default; }
        }
    }

    // The pipelines a shape change dropped, rebuilt in the new shape.
    private void EnsurePipelines()
    {
        if (_integratePipeline.Handle == 0) (_integrateModule, _integratePipeline) = CreatePipeline(FroxelKernelSource.IntegrateEntry);
        if (_compositePipeline.Handle == 0) (_compositeModule, _compositePipeline) = CreatePipeline(FroxelKernelSource.CompositeEntry);
    }

    // ── buffers ───────────────────────────────────────────────────────────────
    private void EnsureVolumeBuffer(int cells)
    {
        if (cells < 1) cells = 1;
        if (_volume.Buffer.Handle != 0 && _volumeCells == cells) return;
        FreeBuffer(ref _volume);
        _volume = AllocBuffer((ulong)(cells * 4 * sizeof(float)), BufferUsageFlags.StorageBufferBit, VulkanResidency.Device);   // #1327: GPU only
        _volumeCells = cells;
    }

    // S6 #408 — persistent temporal history (float4/cell). A size change reallocates
    // and drops validity so the next frame re-seeds; otherwise the buffer (and its
    // previous-frame contents) survives across Composite calls.
    private void EnsureHistoryBuffer(int cells)
    {
        if (cells < 1) cells = 1;
        if (_history.Buffer.Handle != 0 && _historyCells == cells) return;
        FreeBuffer(ref _history);
        // TransferSrcBit so the reproject snapshot can vkCmdCopyBuffer from it.
        _history = AllocBuffer((ulong)(cells * 4 * sizeof(float)),
            BufferUsageFlags.StorageBufferBit | BufferUsageFlags.TransferSrcBit, VulkanResidency.Device);   // #1327: GPU only
        _historyCells = cells;
        _historyValid = false;   // fresh buffer → re-seed
    }

    // S6 #408 — read-only snapshot of the previous frame's history (t3), copied from
    // _history before the integrate dispatch so a thread can trilinearly resample
    // neighbour columns without racing the in-place history writes.
    private void EnsureHistoryPrevBuffer(int cells)
    {
        if (cells < 1) cells = 1;
        if (_historyPrev.Buffer.Handle != 0 && _historyPrevCells == cells) return;
        FreeBuffer(ref _historyPrev);
        _historyPrev = AllocBuffer((ulong)(cells * 4 * sizeof(float)),
            BufferUsageFlags.StorageBufferBit | BufferUsageFlags.TransferDstBit, VulkanResidency.Device);   // #1327: GPU only
        _historyPrevCells = cells;
    }

    private void EnsureOutputBuffers(int n)
    {
        if (n < 1) n = 1;
        if (_out.Buffer.Handle != 0 && _outPixels == n) return;
        FreeBuffer(ref _beauty);
        FreeBuffer(ref _depth);
        FreeBuffer(ref _out);
        // #1327 — read once per pixel by the composite: placed as the output is.
        _beauty = AllocBuffer((ulong)(n * sizeof(uint)), BufferUsageFlags.StorageBufferBit, VulkanResidency.Stream);
        _depth = AllocBuffer((ulong)(n * sizeof(float)), BufferUsageFlags.StorageBufferBit, VulkanResidency.Stream);
        _out = AllocBuffer((ulong)(n * sizeof(uint)), BufferUsageFlags.StorageBufferBit, VulkanResidency.Output);
        _outPixels = n;
    }

    // #1327 — VulkanBuffers places each buffer by what it is for (VulkanResidency).
    private Allocated AllocBuffer(ulong size, BufferUsageFlags usage, VulkanResidency residency = VulkanResidency.Host)
        => _mem.Alloc(size, usage, residency);

    private void FreeBuffer(ref Allocated a) => _mem.Free(ref a);

    private void WriteBytes(Allocated a, void* src, int bytes) => _mem.Write(a, src, bytes);

    // #1327 — the host-visible copy: the buffer itself, or its staging twin.
    private void ReadUints(Allocated a, uint[] dst, int n) => _mem.Read(a, MemoryMarshal.AsBytes(dst.AsSpan(0, n)));

    private static void Check(Result r, string what)
    {
        if (r != Result.Success) throw new InvalidOperationException($"{what} failed: {r}");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { if (_device.Handle != 0) _vk.DeviceWaitIdle(_device); } catch { }
        if (_integratePipeline.Handle != 0) _vk.DestroyPipeline(_device, _integratePipeline, null);
        if (_compositePipeline.Handle != 0) _vk.DestroyPipeline(_device, _compositePipeline, null);
        if (_layout.Handle != 0) _vk.DestroyPipelineLayout(_device, _layout, null);
        if (_dsl.Handle != 0) _vk.DestroyDescriptorSetLayout(_device, _dsl, null);
        if (_integrateModule.Handle != 0) _vk.DestroyShaderModule(_device, _integrateModule, null);
        if (_compositeModule.Handle != 0) _vk.DestroyShaderModule(_device, _compositeModule, null);
        FreeBuffer(ref _params);
        FreeBuffer(ref _volume);
        FreeBuffer(ref _history);
        FreeBuffer(ref _historyPrev);
        FreeBuffer(ref _beauty);
        FreeBuffer(ref _depth);
        FreeBuffer(ref _out);
        _timer.Dispose();   // #1377
        if (_cmdPool.Handle != 0) { _vk.DestroyCommandPool(_device, _cmdPool, null); _cmdPool = default; }
        _pipelineCache.Dispose();   // #1341 — saves
        if (_ownsContext) { try { _ctx.Dispose(); } catch { } }
    }
}
