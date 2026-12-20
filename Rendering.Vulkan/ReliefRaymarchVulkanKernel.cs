// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// ReliefRaymarchVulkanKernel.cs — Relief 3D Slice 3c (#161).
//
// Cross-platform Vulkan compute dispatch of the Relief 3D sphere-trace
// (ReliefRaymarchKernelSource, entry CSRelief) — the Vulkan twin of the
// Windows-only D3D ReliefRaymarchGpuKernel (#160 / 3b). Both compile the SAME
// dependency-free HLSL: FXC → cs_5_0 on D3D, DXC → cs_6_0 -spirv here. The HLSL
// carries no [[vk::binding]] attributes (they break FXC); bindings are pinned
// with the DXC -fvk-*-shift maps used by the rest of the Vulkan backend
// (b0→0, t0..t2→100..102, u0→200).
//
// Correctness is proven against the CPU parity twin
// ReliefRaymarchGpu.RenderCpuMirror by the --vulkanrelief smoke gate (runs on
// Mesa lavapipe in CI); the two share the ReliefUniforms cbuffer twin. Scope is
// the Slice-3 shader subset (flat three-light Lambert + ambient + gradient sky);
// full ShadingPipeline FX is Slice 4.
//
// Buffers — b0 = ReliefParams UBO (256 B, 16 float4 rows); t0 = height
// (StructuredBuffer<float>, one/cell); t1 = albedo (StructuredBuffer<uint>,
// packed ARGB, one/pixel); t2 = cull mask (StructuredBuffer<uint>, one/cell,
// 0 = culled — always bound; gHasKeep gates the read); u0 = packed-ARGB output.
//
// Memory (#1327, VulkanBuffers): the inputs the rays sample many times (height,
// cull mask, coarse max-height grid, HDRI, palette) are uploaded through staging
// into VRAM; the albedo (read once per pixel) and the colour and AOV outputs are in
// host memory or staged as VulkanBuffers.OutputsStaged says (#1228 / #2294);
// FF_VULKAN_MEMORY=host keeps every buffer host-visible. Thread-affine: a single caller drives Run from the
// calc thread. Not internally synchronised.
//
// #1377 — the thread-group shape is tuned per device (GpuGroupShapes slot
// "relief", on RaymarchGroupShapes' representative frame) on the first Run;
// the pipelines are built in that shape and the dispatch counts its groups.
// GPU timestamps (VulkanStageTimer) time the dispatch.

using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Silk.NET.Core.Native;
using Silk.NET.Vulkan;
using Buffer = Silk.NET.Vulkan.Buffer;
using Allocated = FracturingFog.Rendering.Vulkan.VulkanBuffer;

using FracturingFog.Rendering.Lighting;   // ReliefUniforms

namespace FracturingFog.Rendering.Vulkan;

/// <summary>Vulkan compute dispatch of the Relief 3D raymarch kernel (#161).
/// See the file header for the buffer bindings and the parity contract.</summary>
public sealed unsafe class ReliefRaymarchVulkanKernel : IDisposable, IReliefRaymarchKernel
{
    // DXC register-class → binding shifts (same maps as VulkanComputeKernel).
    private const int BShift = 0;
    private const int TShift = 100;
    private const int UShift = 200;

    // ReliefParams UBO twin — 16 float4 rows (256 B). Every HLSL float3 is
    // followed by a scalar that fills its row and every float3 starts a fresh
    // row, so a flat sequential struct of 64 4-byte fields matches the cbuffer
    // byte-for-byte. Field order MUST track ReliefRaymarchKernelSource.Hlsl and
    // the D3D ReliefRaymarchGpuKernel.ReliefParamsBlob.
    [StructLayout(LayoutKind.Sequential)]
    private struct ReliefParamsBlob
    {
        public int W, H, Hw, Hh;
        public float Sy, Aspect, InvLip; public int Ortho;
        public float CamX, CamY, CamZ, TanHalf;
        public float FwdX, FwdY, FwdZ, OrthoHalfV;
        public float RightX, RightY, RightZ, Eps0;
        public float UpX, UpY, UpZ, PixelAngle;
        public float Bx, By, Bz; public int MaxSteps;
        public int GroundPlane, ShowSky, Isolate, HasKeep;
        // #492 — Pad0/1/2 repurposed as per-light area-capped soft-shadow hardness.
        public float L0x, L0y, L0z, I0; public float C0r, C0g, C0b, ShadowK0;
        public float L1x, L1y, L1z, I1; public float C1r, C1g, C1b, ShadowK1;
        public float L2x, L2y, L2z, I2; public float C2r, C2g, C2b, ShadowK2;
        public float Ambient, FloorBx, FloorBz, ConeCapT;   // #1027 — was Pad3
        public uint BgTop, BgBottom, FloorAlbedo, DropColor;
        public float SpecStrength, Roughness, Metallic, TrueHeight;   // 4a; #1027 TrueHeight was PadS
        public int ShadowSteps; public float ShadowSoftK; public int ShadowMask; public int RowBase;   // 4b; #1044 row base (0 = whole frame)
        public int AoSamples; public float AoStrength; public int ColBase; public float PadA1;   // 4c; #1044 tile column base
        public float IblStrength; public int SkyMode; public float TriplanarStrength, TriplanarScale;   // 4d
        public int TriplanarKind; public uint TriplanarTint; public float PadT0, PadT1;   // 4d
        public float FogDensity, FogHeightFalloff; public int VolumeSteps; public float VolumeStepsFalloff;   // 4e
        public int EmptySkip, MipW, MipH, MipBlk;   // 4f
        public int HasHdri, AovMode, PadH1, PadH2;   // 4d-ii; #1178 — AovMode was PadH0
        public float ReflStrength; public int ReflSteps, MaxBounces, UseGgx;   // 4e-ii reflections
        public float VolNoiseAmount, VolNoiseScale, VolNoiseSpeed; public int VolNoiseOctaves;   // 4e-ii FBM
        public float VolSelfShadow; public int VolSelfShadowSteps; public float SceneTime, VolAnisotropy;   // 4e-ii + #184 Slice 3 (B)
        public uint FogColor; public float VolPaletteStrength; public int HasPalette, PaletteLen;   // #184 Slice 3 (C) + #185 slice D
        public float DofAperture, DofFocus; public int DofSamples; public int EmitAov;   // S3 (#389) DOF + S4 (#402) AOV emit
        public float Transmission, Ior, AbsorptionDist; public uint AbsorptionColor;   // S5 (#389/#406) glass
        public int LType0, LType1, LType2, RefrIntBounces;   // S8 (#389/#408) light kinds; RefrIntBounces = S5 (#406) glass internal-march budget (repurposed pad)
        public float LPos0x, LPos0y, LPos0z, LRange0;
        public float LPos1x, LPos1y, LPos1z, LRange1;
        public float LPos2x, LPos2y, LPos2z, LRange2;
        public float LInner0, LInner1, LInner2; public int VolumeMask;   // S6 (#408) — fog light mask (repurposed S8 pad)
        public float LOuter0, LOuter1, LOuter2, PadLO;
    }

    private const int ParamBytes = 576;

    // #1327 — every buffer comes from the shared VulkanBuffers (the #1228 placement).
    private readonly VulkanBuffers _mem;

    /// <summary>#1327 — the buffer layout this kernel runs.</summary>
    public VulkanBufferPlacement Placement => _mem.Placement;

    /// <summary>#1327 — the most VRAM this kernel's buffers have held (tests).</summary>
    public long PeakDeviceLocalBytes => _mem.PeakDeviceLocalBytes;

    private readonly VulkanContext _ctx;
    private readonly bool _ownsContext;
    // #1341 — the driver's compiled pipelines, kept on disk ("relief" cache file).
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

    private ShaderModule _module;         // pinhole (aperture 0) — eager
    private Pipeline _pipeline;
    private ShaderModule _moduleDof;      // DOF variant — compiled lazily
    private Pipeline _pipelineDof;
    private DescriptorSetLayout _dsl;
    private PipelineLayout _layout;

    private Allocated _params;
    private Allocated _height, _keep;       // field-sized (hn)
    private Allocated _mip;                 // t3 — 4f coarse max-height grid
    private Allocated _hdri;                // t4 — 4d-ii flattened HDRI env
    private Allocated _palette;             // t5 — #185 theme ramp LUT
    private Allocated _albedo, _color;      // output-sized (n)
    private Allocated _aov;                 // u1 — S4 (#402) normal.xyz + depth (4 floats/px)
    private int _fieldCells, _mipCells, _hdriFloats, _paletteLen, _outPixels, _aovPixels;
    private bool _disposed;

    public double LastDispatchMs { get; private set; }
    public double LastReadbackMs { get; private set; }

    // #1377 — GPU timestamps of the last Run (null without timestamp support).
    private readonly VulkanStageTimer _timer;
    public GpuStageTimes? LastGpuStageTimes { get; private set; }

    /// <summary>Human-readable backend label.</summary>
    public string Description => $"Vulkan relief ({_ctx.PickedType}: {_ctx.PickedName})";

    /// <param name="ctx">A context whose logical device is already created.</param>
    /// <param name="ownsContext">When true, <see cref="Dispose"/> also disposes
    /// <paramref name="ctx"/> (see <see cref="TryCreateWithOwnContext"/>).</param>
    /// <param name="placement">#1327 — the buffer layout; null reads FF_VULKAN_MEMORY
    /// (<see cref="VulkanHostMemory.PlacementFromEnvironment"/>).</param>
    public ReliefRaymarchVulkanKernel(VulkanContext ctx, bool ownsContext = false, VulkanBufferPlacement? placement = null)
    {
        _ctx = ctx ?? throw new ArgumentNullException(nameof(ctx));
        if (ctx.Device.Handle == 0)
            throw new ArgumentException("VulkanContext has no logical device — call CreateComputeDevice() first.", nameof(ctx));
        _ownsContext = ownsContext;
        _vk = ctx.Vk;
        _device = ctx.Device;
        _mem = new VulkanBuffers(ctx, placement ?? VulkanHostMemory.PlacementFromEnvironment());
        _pipelineCache = new VulkanPipelineCache(ctx, "relief");   // #1341, before the pipelines are built
        _timer = new VulkanStageTimer(ctx);   // #1377

        var cpci = new CommandPoolCreateInfo
        {
            SType = StructureType.CommandPoolCreateInfo,
            QueueFamilyIndex = ctx.ComputeQueueFamily,
            Flags = CommandPoolCreateFlags.ResetCommandBufferBit,
        };
        Check(_vk.CreateCommandPool(_device, in cpci, null, out _cmdPool), "vkCreateCommandPool");

        BuildPipeline();
        _params = AllocBuffer(ParamBytes, BufferUsageFlags.UniformBufferBit);
        // t3 / t4 / t5 must always be bound (no partially-bound flag); start with
        // 1-cell stubs — the shader reads them only when gEmptySkip / gHasHdri /
        // gHasPalette != 0.
        EnsureMipBuffer(1);
        EnsureHdriBuffer(1);
        EnsurePaletteBuffer(1);
        EnsureAovBuffer(1);
    }

    /// <summary>Create a self-contained kernel that owns a fresh
    /// <see cref="VulkanContext"/> (instance + compute device), or null when no
    /// Vulkan device is available or init fails. Never throws.</summary>
    public static ReliefRaymarchVulkanKernel? TryCreateWithOwnContext(VulkanBufferPlacement? placement = null)
    {
        VulkanContext? ctx = null;
        try
        {
            ctx = VulkanContext.CreateInstance();
            if (ctx.EnumerateDevices().Count == 0) { ctx.Dispose(); return null; }
            ctx.CreateComputeDevice();
            return new ReliefRaymarchVulkanKernel(ctx, ownsContext: true, placement);
        }
        catch
        {
            ctx?.Dispose();
            return null;
        }
    }

    /// <summary>Dispatch the relief raymarch for <paramref name="u"/> and read the
    /// packed-ARGB result into <paramref name="dst"/> (length ≥ W·H). Height field
    /// (<paramref name="hbuf"/>, W·H = Hw·Hh cells), optional cull mask
    /// (<paramref name="keep"/>) and albedo are uploaded each call. The Vulkan twin
    /// of <see cref="ReliefRaymarchGpu.RenderCpuMirror"/>.</summary>
    public void Run(in ReliefUniforms u, float[] hbuf, byte[]? keep, uint[] albedo, uint[] dst,
        float[]? aovNormalXyz = null, float[]? aovDepth = null)
    {
        // #1479 — a lost device (a GPU watchdog reset, Windows TDR or a Linux GPU hang
        // timeout) surfaces as the typed exception the relief render catches, as on
        // D3D11 (#1044): it falls back to the CPU trace instead of crashing.
        try { RunCore(in u, hbuf, keep, albedo, dst, aovNormalXyz, aovDepth); }
        catch (Exception ex) when (IsDeviceLost(ex))
        {
            throw new GpuDeviceLostException("relief Vulkan dispatch: " + ex.Message, ex);
        }
    }

    /// <summary>#1479 — whether <paramref name="ex"/> is a Vulkan call that failed with
    /// VK_ERROR_DEVICE_LOST (what <see cref="Run"/> turns into a
    /// <see cref="GpuDeviceLostException"/>).</summary>
    public static bool IsDeviceLost(Exception ex) => ex is VulkanResultException { Result: Result.ErrorDeviceLost };

    // #1479 — tiled dispatch (ReliefGpuTiling, #1044): the GPU's speed in ns per cost
    // unit, learned from each frame's measured time, starting pessimistic.
    private double _nsPerUnit = ReliefGpuTiling.InitialNsPerUnit;

    /// <summary>#1479 — test hook: tile size (rows, cols) used instead of the learned
    /// one when both are &gt; 0 (rounded to whole groups of the tuned shape).</summary>
    [ThreadStatic] public static (int Rows, int Cols) ForceTileSize;

    /// <summary>#1479 — dispatches (tiles, one submit each) the last <see cref="Run"/> used.</summary>
    public int LastBandCount { get; private set; }

    /// <summary>#1479 — queue waits of the last <see cref="Run"/> (the tiles queue back
    /// to back: one wait per frame).</summary>
    public int LastFrameQueueWaits { get; private set; }

    private void RunCore(in ReliefUniforms u, float[] hbuf, byte[]? keep, uint[] albedo, uint[] dst,
        float[]? aovNormalXyz, float[]? aovDepth)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(ReliefRaymarchVulkanKernel));
        int w = u.W, h = u.H, hn = u.Hw * u.Hh, n = w * h;
        if (w <= 0 || h <= 0) return;
        if (hbuf.Length < hn || albedo.Length < n || dst.Length < n)
            throw new ArgumentException("relief GPU input buffer too small for the uniforms");
        EnsureShape();   // #1377 (may tune: before this frame starts)
        LastGpuStageTimes = null;

        // S4 (#402) — emit the primary-hit normal/depth AOVs when both guides are
        // supplied and large enough; else colour only (a 1-px u1 stub stays bound).
        bool emitAov = aovNormalXyz != null && aovDepth != null
                       && aovNormalXyz.Length >= (long)n * 3 && aovDepth.Length >= n;

        long t0 = Stopwatch.GetTimestamp();
        EnsureFieldBuffers(hn);
        EnsureOutputBuffers(n);
        if (emitAov) EnsureAovBuffer(n);

        // Uploads.
        fixed (float* p = hbuf) WriteBytes(_height, p, hn * sizeof(float));
        fixed (uint* p = albedo) WriteBytes(_albedo, p, n * sizeof(uint));
        UploadKeep(_keep, keep, hn);

        // 4f — build + upload the coarse max-height grid when the skip is on.
        if (u.EmptySkip != 0)
        {
            var mip = ReliefHeightMip.BuildMaxGrid(hbuf, u.Hw, u.Hh, u.MipBlk, out _, out _);
            EnsureMipBuffer(mip.Length);
            fixed (float* p = mip) WriteBytes(_mip, p, mip.Length * sizeof(float));
        }

        // 4d-ii — upload the flattened HDRI env when SkyMode == Hdri resolved.
        if (u.HdriBuf != null)
        {
            EnsureHdriBuffer(u.HdriBuf.Length);
            fixed (uint* p = u.HdriBuf) WriteBytes(_hdri, p, u.HdriBuf.Length * sizeof(uint));
        }

        // #185 — upload the theme ramp when the palette map is active.
        if (u.VolPaletteStrength > 0.0 && u.VolPalette != null && u.VolPalette.Length >= 2)
        {
            EnsurePaletteBuffer(u.VolPalette.Length);
            fixed (uint* p = u.VolPalette) WriteBytes(_palette, p, u.VolPalette.Length * sizeof(uint));
        }

        var blob = BuildBlob(in u, keep != null, emitAov);

        // #1479 — tiles (#1044 sizing, #1377 whole groups of the tuned shape), each in
        // its own command buffer and submit so the watchdog sees short packets, as the
        // D3D11 kernel's Dispatch + Flush per tile. One frame-wide dispatch ran for
        // seconds with fog on a GT 710. Every tile's params go into their own slice of
        // the params UBO up front, bound through their own descriptor set, so the tiles
        // queue back to back and the frame ends in one wait.
        var shape = _shape;
        double cost = ReliefGpuTiling.CostPerPixel(in u);
        var (tileRows, tileCols) = ReliefGpuTiling.TileSize(w, h, cost, _nsPerUnit, shape);
        if (ForceTileSize.Rows > 0 && ForceTileSize.Cols > 0)
            (tileRows, tileCols) = ((ForceTileSize.Rows + shape.Y - 1) / shape.Y * shape.Y,
                                    (ForceTileSize.Cols + shape.X - 1) / shape.X * shape.X);
        var tiles = new System.Collections.Generic.List<(int RowBase, int ColBase, int Rows, int Cols)>();
        for (int rowBase = 0; rowBase < h; rowBase += tileRows)
            for (int colBase = 0; colBase < w; colBase += tileCols)
                tiles.Add((rowBase, colBase, Math.Min(tileRows, h - rowBase), Math.Min(tileCols, w - colBase)));
        int tileCount = tiles.Count;
        LastBandCount = tileCount;
        ulong align = Math.Max(1UL, _ctx.MinUniformBufferOffsetAlignment);
        ulong stride = ((ulong)ParamBytes + align - 1) / align * align;
        ulong uboBytes = stride * (ulong)tileCount;
        if (_params.Size < uboBytes)
        {
            FreeBuffer(ref _params);
            _params = AllocBuffer(uboBytes, BufferUsageFlags.UniformBufferBit);
        }
        {
            void* mappedUbo;
            Check(_vk.MapMemory(_device, _params.Memory, 0, uboBytes, 0, &mappedUbo), "vkMapMemory");
            for (int t = 0; t < tileCount; t++)
            {
                var b = blob;
                b.RowBase = tiles[t].RowBase;
                b.ColBase = tiles[t].ColBase;
                *(ReliefParamsBlob*)((byte*)mappedUbo + (ulong)t * stride) = b;
            }
            _vk.UnmapMemory(_device, _params.Memory);
        }

        // Per-Run descriptor pool + set (a resize reallocates buffers, so a stale
        // set could dangle — build fresh each dispatch, like VulkanComputeKernel).
        Buffer* srcBufs = stackalloc Buffer[9] { _params.Buffer, _height.Buffer, _albedo.Buffer, _keep.Buffer, _mip.Buffer, _hdri.Buffer, _palette.Buffer, _color.Buffer, _aov.Buffer };
        uint* bindNums = stackalloc uint[9] { 0, (uint)TShift, (uint)TShift + 1, (uint)TShift + 2, (uint)TShift + 3, (uint)TShift + 4, (uint)TShift + 5, (uint)UShift, (uint)UShift + 1 };
        var types = stackalloc DescriptorType[9]
        {
            DescriptorType.UniformBuffer, DescriptorType.StorageBuffer, DescriptorType.StorageBuffer,
            DescriptorType.StorageBuffer, DescriptorType.StorageBuffer, DescriptorType.StorageBuffer,
            DescriptorType.StorageBuffer, DescriptorType.StorageBuffer, DescriptorType.StorageBuffer,
        };

        srcBufs[0] = _params.Buffer;   // (re)allocated above
        DescriptorPool pool = default;
        var cmds = new CommandBuffer[tileCount];
        bool idle = true;   // nothing submitted since the last wait
        long tGpu0 = 0;
        LastFrameQueueWaits = 0;
        try
        {
            var poolSizes = stackalloc DescriptorPoolSize[2]
            {
                new DescriptorPoolSize { Type = DescriptorType.UniformBuffer, DescriptorCount = (uint)tileCount },
                new DescriptorPoolSize { Type = DescriptorType.StorageBuffer, DescriptorCount = (uint)(8 * tileCount) },
            };
            var dpci = new DescriptorPoolCreateInfo
            {
                SType = StructureType.DescriptorPoolCreateInfo,
                MaxSets = (uint)tileCount, PoolSizeCount = 2, PPoolSizes = poolSizes,
            };
            Check(_vk.CreateDescriptorPool(_device, in dpci, null, out pool), "vkCreateDescriptorPool");

            var sets = new DescriptorSet[tileCount];
            var dslLocal = _dsl;
            var infos = stackalloc DescriptorBufferInfo[9];
            var writes = stackalloc WriteDescriptorSet[9];
            for (int t = 0; t < tileCount; t++)
            {
                var dsai = new DescriptorSetAllocateInfo
                {
                    SType = StructureType.DescriptorSetAllocateInfo,
                    DescriptorPool = pool, DescriptorSetCount = 1, PSetLayouts = &dslLocal,
                };
                Check(_vk.AllocateDescriptorSets(_device, in dsai, out sets[t]), "vkAllocateDescriptorSets");
                for (int i = 0; i < 9; i++)
                {
                    infos[i] = i == 0
                        ? new DescriptorBufferInfo { Buffer = srcBufs[i], Offset = (ulong)t * stride, Range = (ulong)ParamBytes }   // this tile's params
                        : new DescriptorBufferInfo { Buffer = srcBufs[i], Offset = 0, Range = Vk.WholeSize };
                    writes[i] = new WriteDescriptorSet
                    {
                        SType = StructureType.WriteDescriptorSet,
                        DstSet = sets[t], DstBinding = bindNums[i], DescriptorCount = 1,
                        DescriptorType = types[i], PBufferInfo = &infos[i],
                    };
                }
                _vk.UpdateDescriptorSets(_device, 9, writes, 0, null);
            }

            var cbai = new CommandBufferAllocateInfo
            {
                SType = StructureType.CommandBufferAllocateInfo,
                CommandPool = _cmdPool, Level = CommandBufferLevel.Primary, CommandBufferCount = (uint)tileCount,
            };
            fixed (CommandBuffer* pc = cmds) Check(_vk.AllocateCommandBuffers(_device, in cbai, pc), "vkAllocateCommandBuffers");

            // Pick the variant: DOF averages lens taps (compiled on first use), else
            // the pinhole single-ray pipeline.
            bool dof = u.DofAperture > 0.0;
            if (dof) EnsureDofPipeline();
            else EnsurePinholePipeline();
            _timer.BeginFrame();
            tGpu0 = Stopwatch.GetTimestamp();
            for (int t = 0; t < tileCount; t++)
            {
                var cmd = cmds[t];
                var begin = new CommandBufferBeginInfo
                {
                    SType = StructureType.CommandBufferBeginInfo,
                    Flags = CommandBufferUsageFlags.OneTimeSubmitBit,
                };
                Check(_vk.BeginCommandBuffer(cmd, in begin), "vkBeginCommandBuffer");
                _timer.Begin(cmd);
                // #1327 — the staged inputs land in the first tile's command buffer.
                if (t == 0 && _mem.FlushPending(cmd)) _timer.Mark(cmd, GpuStage.Upload);
                _vk.CmdBindPipeline(cmd, PipelineBindPoint.Compute, dof ? _pipelineDof : _pipeline);
                var set = sets[t];
                _vk.CmdBindDescriptorSets(cmd, PipelineBindPoint.Compute, _layout, 0, 1, &set, 0, null);
                _vk.CmdDispatch(cmd, shape.GroupsX(tiles[t].Cols), shape.GroupsY(tiles[t].Rows), 1);   // #1377 — the tuned shape
                _timer.Mark(cmd, GpuStage.Dispatch);
                // #1327 — the last tile copies the staged outputs to their host-cached twins.
                if (t == tileCount - 1
                    && _mem.RecordReadback(cmd, new VulkanReadback(_color, (ulong)n * sizeof(uint)),
                                           new VulkanReadback(_aov, emitAov ? (ulong)n * 4 * sizeof(float) : 0)))
                    _timer.Mark(cmd, GpuStage.CopyOut);
                Check(_vk.EndCommandBuffer(cmd), "vkEndCommandBuffer");

                var submit = new SubmitInfo
                {
                    SType = StructureType.SubmitInfo,
                    CommandBufferCount = 1, PCommandBuffers = &cmd,
                };
                idle = false;
                Check(_vk.QueueSubmit(_ctx.ComputeQueue, 1, &submit, default), "vkQueueSubmit");
            }
            Check(_vk.QueueWaitIdle(_ctx.ComputeQueue), "vkQueueWaitIdle");
            idle = true;
            LastFrameQueueWaits++;
            LastGpuStageTimes = _timer.EndFrame();   // #1377
        }
        finally
        {
            // Never free a command buffer the GPU may still be running.
            if (!idle) { try { _vk.QueueWaitIdle(_ctx.ComputeQueue); } catch { } }
            if (cmds.Length > 0 && cmds[0].Handle != 0)
                fixed (CommandBuffer* pc = cmds) _vk.FreeCommandBuffers(_device, _cmdPool, (uint)tileCount, pc);
            if (pool.Handle != 0) _vk.DestroyDescriptorPool(_device, pool, null);
        }

        long tDispatch = Stopwatch.GetTimestamp();
        ReadUints(_color, dst, n);
        if (emitAov) ReadAov(_aov, aovNormalXyz!, aovDepth!, n);
        long tEnd = Stopwatch.GetTimestamp();
        double freq = Stopwatch.Frequency;
        // #1479 — learn the GPU's speed from this frame (dispatch -> readback), as the
        // D3D11 kernel does (#1044): rise at once when slower, relax slowly when faster.
        double units = cost * n;
        if (units > 0)
        {
            double measured = (tEnd - tGpu0) * 1e9 / freq / units;
            _nsPerUnit = measured > _nsPerUnit ? measured : 0.8 * _nsPerUnit + 0.2 * measured;
            _nsPerUnit = Math.Clamp(_nsPerUnit, 0.01, 1000.0);
        }
        LastDispatchMs = (tDispatch - t0) * 1000.0 / freq;
        LastReadbackMs = (tEnd - tDispatch) * 1000.0 / freq;
    }

    private static ReliefParamsBlob BuildBlob(in ReliefUniforms u, bool hasKeep, bool emitAov)
    {
        var c = u.Cam;
        return new ReliefParamsBlob
        {
            W = u.W, H = u.H, Hw = u.Hw, Hh = u.Hh,
            Sy = (float)u.Sy, Aspect = (float)u.Aspect, InvLip = (float)u.InvLip,
            Ortho = c.Ortho ? 1 : 0,
            CamX = (float)c.CamX, CamY = (float)c.CamY, CamZ = (float)c.CamZ, TanHalf = (float)c.TanHalf,
            FwdX = (float)c.FX, FwdY = (float)c.FY, FwdZ = (float)c.FZ, OrthoHalfV = (float)c.OrthoHalfV,
            RightX = (float)c.RX, RightY = (float)c.RY, RightZ = (float)c.RZ, Eps0 = (float)c.Eps0,
            UpX = (float)c.UX, UpY = (float)c.UY, UpZ = (float)c.UZ, PixelAngle = (float)c.PixelAngle,
            Bx = (float)c.Bx, By = (float)c.By, Bz = (float)c.Bz, MaxSteps = c.MaxSteps,
            GroundPlane = c.GroundPlane ? 1 : 0,
            ShowSky = u.ShowSky ? 1 : 0, Isolate = u.Isolate ? 1 : 0, HasKeep = hasKeep ? 1 : 0,
            L0x = (float)u.L0x, L0y = (float)u.L0y, L0z = (float)u.L0z, I0 = (float)u.I0,
            C0r = (float)u.C0r, C0g = (float)u.C0g, C0b = (float)u.C0b, ShadowK0 = (float)u.ShadowK0,
            L1x = (float)u.L1x, L1y = (float)u.L1y, L1z = (float)u.L1z, I1 = (float)u.I1,
            C1r = (float)u.C1r, C1g = (float)u.C1g, C1b = (float)u.C1b, ShadowK1 = (float)u.ShadowK1,
            L2x = (float)u.L2x, L2y = (float)u.L2y, L2z = (float)u.L2z, I2 = (float)u.I2,
            C2r = (float)u.C2r, C2g = (float)u.C2g, C2b = (float)u.C2b, ShadowK2 = (float)u.ShadowK2,
            Ambient = (float)u.Ambient, FloorBx = (float)c.FloorBx, FloorBz = (float)c.FloorBz, ConeCapT = (float)c.ConeCapT,
            BgTop = u.BgTop, BgBottom = u.BgBottom, FloorAlbedo = u.FloorAlbedo, DropColor = u.DropColor,
            SpecStrength = (float)u.SpecStrength, Roughness = (float)u.Roughness, Metallic = (float)u.Metallic, TrueHeight = u.TrueHeight ? 1f : 0f,
            ShadowSteps = u.ShadowSteps, ShadowSoftK = (float)u.ShadowSoftK, ShadowMask = u.ShadowLightMask, RowBase = 0,
            AoSamples = u.AoSamples, AoStrength = (float)u.AoStrength, ColBase = 0, PadA1 = 0f,
            IblStrength = (float)u.IblStrength, SkyMode = u.SkyMode,
            TriplanarStrength = (float)u.TriplanarStrength, TriplanarScale = (float)u.TriplanarScale,
            TriplanarKind = u.TriplanarKind, TriplanarTint = u.TriplanarTint, PadT0 = 0f, PadT1 = 0f,
            FogDensity = (float)u.FogDensity, FogHeightFalloff = (float)u.FogHeightFalloff,
            VolumeSteps = u.VolumeSteps, VolumeStepsFalloff = (float)u.VolumeStepsFalloff,
            EmptySkip = u.EmptySkip, MipW = u.MipW, MipH = u.MipH, MipBlk = u.MipBlk,
            HasHdri = u.HdriBuf != null ? 1 : 0,
            AovMode = u.AovMode,   // #1178
            ReflStrength = (float)u.ReflectionStrength, ReflSteps = u.ReflectionSteps,
            MaxBounces = u.MaxBounces, UseGgx = u.UseGgxSampling ? 1 : 0,
            VolNoiseAmount = (float)u.VolumeNoiseAmount, VolNoiseScale = (float)u.VolumeNoiseScale,
            VolNoiseSpeed = (float)u.VolumeNoiseSpeed, VolNoiseOctaves = u.VolumeNoiseOctaves,
            VolSelfShadow = (float)u.VolumeSelfShadow, VolSelfShadowSteps = u.VolumeSelfShadowSteps,
            SceneTime = (float)u.SceneTime, VolAnisotropy = (float)u.VolAnisotropy,
            FogColor = u.FogColor,
            VolPaletteStrength = (float)u.VolPaletteStrength,
            HasPalette = (u.VolPaletteStrength > 0.0 && u.VolPalette != null && u.VolPalette.Length >= 2) ? 1 : 0,
            PaletteLen = u.VolPalette?.Length ?? 0,
            DofAperture = (float)u.DofAperture, DofFocus = (float)u.DofFocus, DofSamples = u.DofSamples,
            EmitAov = emitAov ? 1 : 0,
            Transmission = (float)u.Transmission, Ior = (float)u.Ior,
            AbsorptionDist = (float)u.AbsorptionDistance, AbsorptionColor = u.AbsorptionColor,
            LType0 = u.LType0, LType1 = u.LType1, LType2 = u.LType2, RefrIntBounces = u.RefractInternalBounces,
            LPos0x = (float)u.LPos0x, LPos0y = (float)u.LPos0y, LPos0z = (float)u.LPos0z, LRange0 = (float)u.LRange0,
            LPos1x = (float)u.LPos1x, LPos1y = (float)u.LPos1y, LPos1z = (float)u.LPos1z, LRange1 = (float)u.LRange1,
            LPos2x = (float)u.LPos2x, LPos2y = (float)u.LPos2y, LPos2z = (float)u.LPos2z, LRange2 = (float)u.LRange2,
            LInner0 = (float)u.LInner0, LInner1 = (float)u.LInner1, LInner2 = (float)u.LInner2, VolumeMask = u.VolumeLightMask,
            LOuter0 = (float)u.LOuter0, LOuter1 = (float)u.LOuter1, LOuter2 = (float)u.LOuter2, PadLO = 0f,
        };
    }

    // ── pipeline ────────────────────────────────────────────────────────────────
    private void BuildPipeline()
    {
        // b0 UBO + t0/t1/t2/t3/t4/t5 + u0/u1 SSBOs (t3 = 4f mip grid, t4 = 4d-ii HDRI
        // env, t5 = #185 theme ramp, u1 = S4 AOV). Layout is variant-independent.
        uint* bindNums = stackalloc uint[9] { 0, (uint)TShift, (uint)TShift + 1, (uint)TShift + 2, (uint)TShift + 3, (uint)TShift + 4, (uint)TShift + 5, (uint)UShift, (uint)UShift + 1 };
        var bindings = stackalloc DescriptorSetLayoutBinding[9];
        for (int i = 0; i < 9; i++)
            bindings[i] = new DescriptorSetLayoutBinding
            {
                Binding = bindNums[i],
                DescriptorType = i == 0 ? DescriptorType.UniformBuffer : DescriptorType.StorageBuffer,
                DescriptorCount = 1, StageFlags = ShaderStageFlags.ComputeBit,
            };
        var dslci = new DescriptorSetLayoutCreateInfo
        {
            SType = StructureType.DescriptorSetLayoutCreateInfo,
            BindingCount = 9, PBindings = bindings,
        };
        Check(_vk.CreateDescriptorSetLayout(_device, in dslci, null, out _dsl), "vkCreateDescriptorSetLayout");

        var dslLocal = _dsl;
        var plci = new PipelineLayoutCreateInfo
        {
            SType = StructureType.PipelineLayoutCreateInfo,
            SetLayoutCount = 1, PSetLayouts = &dslLocal,
        };
        Check(_vk.CreatePipelineLayout(_device, in plci, null, out _layout), "vkCreatePipelineLayout");

        // Compile the pinhole variant eagerly; the DOF variant is compiled lazily on
        // the first aperture-open dispatch (its lens loop makes SPIR-V codegen slow).
        (_module, _pipeline) = CreateVariant(dof: false);
    }

    // Compile one CSRelief variant → (shader module, compute pipeline), reusing the
    // shared _layout. Kept separate so the DOF variant's slow compile only happens
    // when a render actually opens the aperture.
    private (ShaderModule, Pipeline) CreateVariant(bool dof)
    {
        byte[] spirv = DxcCompiler.CompileToSpirv(
            _shape.Apply(ReliefRaymarchKernelSource.Build(dof)), ReliefRaymarchKernelSource.EntryPoint, "cs_6_0",   // #1377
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

        nint entryPtr = SilkMarshal.StringToPtr(ReliefRaymarchKernelSource.EntryPoint);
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

    // Lazily compile + cache the DOF pipeline on first aperture-open dispatch.
    private void EnsureDofPipeline()
    {
        if (_pipelineDof.Handle != 0) return;
        (_moduleDof, _pipelineDof) = CreateVariant(dof: true);
    }

    // #1377 — the pinhole pipeline again after a shape change dropped it.
    private void EnsurePinholePipeline()
    {
        if (_pipeline.Handle != 0) return;
        (_module, _pipeline) = CreateVariant(dof: false);
    }

    // ── #1377: thread-group shape ─────────────────────────────────────────────
    // One slot (GpuGroupShapes.SlotRelief) for both variants, resolved on the
    // first Run: the override, the stored winner, or a tuning run (each candidate
    // timed on the representative frame through this kernel). The pipelines are
    // always in the current shape: dropped whenever it changes.
    private GpuGroupShape _shape = GpuGroupShape.Default;
    private bool _shapeResolved;

    /// <summary>#1377 — the shape the relief kernel dispatches in (the default
    /// until the first Run resolves it).</summary>
    public GpuGroupShape GroupShape => _shape;

    /// <summary>#1377 — the store's device key (see <see cref="VulkanGroupShapes.DeviceKey"/>).</summary>
    public string GroupShapeDeviceKey => VulkanGroupShapes.DeviceKey(_ctx);

    private void EnsureShape()
    {
        if (_shapeResolved) return;
        _shapeResolved = true;   // first: the tuning frames re-enter Run
        var winner = GpuGroupShapes.Resolve(GroupShapeDeviceKey, GpuGroupShapes.SlotRelief,
            GpuGroupShapes.SourceHash("vulkan-spv\n" + ReliefRaymarchKernelSource.Build()), VulkanGroupShapes.Candidates(_ctx),
            shape => { SetShape(shape); return RaymarchGroupShapes.TimeRelief(this); });
        SetShape(winner);
    }

    private void SetShape(GpuGroupShape shape)
    {
        if (_shape == shape) return;
        _shape = shape;
        // Every Run waits for its queue, so no pipeline is in flight here.
        if (_pipeline.Handle != 0) { _vk.DestroyPipeline(_device, _pipeline, null); _pipeline = default; }
        if (_pipelineDof.Handle != 0) { _vk.DestroyPipeline(_device, _pipelineDof, null); _pipelineDof = default; }
        if (_module.Handle != 0) { _vk.DestroyShaderModule(_device, _module, null); _module = default; }
        if (_moduleDof.Handle != 0) { _vk.DestroyShaderModule(_device, _moduleDof, null); _moduleDof = default; }
    }

    // ── buffers ───────────────────────────────────────────────────────────────
    private void EnsureFieldBuffers(int cells)
    {
        if (_height.Buffer.Handle != 0 && _fieldCells == cells) return;
        FreeBuffer(ref _height);
        FreeBuffer(ref _keep);
        _height = AllocBuffer((ulong)(cells * sizeof(float)), BufferUsageFlags.StorageBufferBit, VulkanResidency.Upload);
        _keep = AllocBuffer((ulong)(cells * sizeof(uint)), BufferUsageFlags.StorageBufferBit, VulkanResidency.Upload);
        _fieldCells = cells;
    }

    // 4f — (re)allocate the coarse max-height grid buffer (t3) to `cells` floats.
    private void EnsureMipBuffer(int cells)
    {
        if (cells < 1) cells = 1;
        if (_mip.Buffer.Handle != 0 && _mipCells == cells) return;
        FreeBuffer(ref _mip);
        _mip = AllocBuffer((ulong)(cells * sizeof(float)), BufferUsageFlags.StorageBufferBit, VulkanResidency.Upload);
        _mipCells = cells;
    }

    // 4d-ii — (re)allocate the flattened-HDRI buffer (t4) to `count` uints.
    private void EnsureHdriBuffer(int count)
    {
        if (count < 1) count = 1;
        if (_hdri.Buffer.Handle != 0 && _hdriFloats == count) return;
        FreeBuffer(ref _hdri);
        _hdri = AllocBuffer((ulong)(count * sizeof(uint)), BufferUsageFlags.StorageBufferBit, VulkanResidency.Upload);
        _hdriFloats = count;
    }

    // #185 — (re)allocate the theme-ramp buffer (t5) to `count` packed-ARGB uints.
    private void EnsurePaletteBuffer(int count)
    {
        if (count < 1) count = 1;
        if (_palette.Buffer.Handle != 0 && _paletteLen == count) return;
        FreeBuffer(ref _palette);
        _palette = AllocBuffer((ulong)(count * sizeof(uint)), BufferUsageFlags.StorageBufferBit, VulkanResidency.Upload);
        _paletteLen = count;
    }

    private void EnsureOutputBuffers(int n)
    {
        if (_color.Buffer.Handle != 0 && _outPixels == n) return;
        FreeBuffer(ref _albedo);
        FreeBuffer(ref _color);
        _albedo = AllocBuffer((ulong)(n * sizeof(uint)), BufferUsageFlags.StorageBufferBit, VulkanResidency.Stream);   // #1327: read once per pixel
        _color = AllocBuffer((ulong)(n * sizeof(uint)), BufferUsageFlags.StorageBufferBit, VulkanResidency.Output);
        _outPixels = n;
    }

    // S4 (#402) — (re)allocate the AOV SSBO (u1): 4 floats/pixel (normal.xyz + depth).
    // A 1-pixel stub is bound when not emitting so u1 is never dangling (gEmitAov
    // gates the shader write).
    private void EnsureAovBuffer(int pixels)
    {
        if (pixels < 1) pixels = 1;
        if (_aov.Buffer.Handle != 0 && _aovPixels == pixels) return;
        FreeBuffer(ref _aov);
        _aov = AllocBuffer((ulong)(pixels * 4 * sizeof(float)), BufferUsageFlags.StorageBufferBit, VulkanResidency.Output);
        _aovPixels = pixels;
    }

    // #1327 — VulkanBuffers places each buffer by what it is for (VulkanResidency).
    private Allocated AllocBuffer(ulong size, BufferUsageFlags usage, VulkanResidency residency = VulkanResidency.Host)
        => _mem.Alloc(size, usage, residency);

    private void FreeBuffer(ref Allocated a) => _mem.Free(ref a);

    private void WriteBytes(Allocated a, void* src, int bytes) => _mem.Write(a, src, bytes);

    // keep byte[] (0/1) → uint per cell. Null → all 1 (gHasKeep gates the read
    // anyway; a valid buffer stays bound so t2 is never dangling).
    private void UploadKeep(Allocated a, byte[]? keep, int count)
    {
        uint* dst = (uint*)_mem.BeginWrite(a, (ulong)(count * sizeof(uint)));   // #1327: maybe the staging twin
        if (keep != null) { for (int i = 0; i < count; i++) dst[i] = keep[i]; }
        else { for (int i = 0; i < count; i++) dst[i] = 1u; }
        _mem.EndWrite(a, (ulong)(count * sizeof(uint)));
    }

    // #1327 — the host-visible copy: the buffer itself, or its staging twin.
    private void ReadUints(Allocated a, uint[] dst, int n) => _mem.Read(a, MemoryMarshal.AsBytes(dst.AsSpan(0, n)));

    // S4 (#402) — read the AOV SSBO (4 floats/pixel) back into the normal.xyz + depth
    // guide arrays.
    private void ReadAov(Allocated a, float[] aovNormalXyz, float[] aovDepth, int n)
    {
        void* mapped;
        Check(_vk.MapMemory(_device, a.HostMemory, 0, (ulong)(n * 4 * sizeof(float)), 0, &mapped), "vkMapMemory");   // #1327: maybe the staging twin
        var src = new Span<float>(mapped, n * 4);
        for (int i = 0; i < n; i++)
        {
            aovNormalXyz[i * 3] = src[i * 4];
            aovNormalXyz[i * 3 + 1] = src[i * 4 + 1];
            aovNormalXyz[i * 3 + 2] = src[i * 4 + 2];
            aovDepth[i] = src[i * 4 + 3];
        }
        _vk.UnmapMemory(_device, a.HostMemory);
    }

    private static void Check(Result r, string what)
    {
        if (r != Result.Success) throw new VulkanResultException(r, $"{what} failed: {r}");
    }

    /// <summary>#1479 — a failed Vulkan call, with its result (so a lost device can be
    /// told apart). Still an <see cref="InvalidOperationException"/>, as before.</summary>
    public sealed class VulkanResultException(Result result, string message) : InvalidOperationException(message)
    {
        public Result Result { get; } = result;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { if (_device.Handle != 0) _vk.DeviceWaitIdle(_device); } catch { }
        if (_pipeline.Handle != 0) _vk.DestroyPipeline(_device, _pipeline, null);
        if (_pipelineDof.Handle != 0) _vk.DestroyPipeline(_device, _pipelineDof, null);
        if (_layout.Handle != 0) _vk.DestroyPipelineLayout(_device, _layout, null);
        if (_dsl.Handle != 0) _vk.DestroyDescriptorSetLayout(_device, _dsl, null);
        if (_module.Handle != 0) _vk.DestroyShaderModule(_device, _module, null);
        if (_moduleDof.Handle != 0) _vk.DestroyShaderModule(_device, _moduleDof, null);
        FreeBuffer(ref _params);
        FreeBuffer(ref _height);
        FreeBuffer(ref _keep);
        FreeBuffer(ref _mip);
        FreeBuffer(ref _hdri);
        FreeBuffer(ref _palette);
        FreeBuffer(ref _albedo);
        FreeBuffer(ref _color);
        FreeBuffer(ref _aov);
        _timer.Dispose();   // #1377
        if (_cmdPool.Handle != 0) { _vk.DestroyCommandPool(_device, _cmdPool, null); _cmdPool = default; }
        _pipelineCache.Dispose();   // #1341 — saves
        if (_ownsContext) { try { _ctx.Dispose(); } catch { } }
    }
}
