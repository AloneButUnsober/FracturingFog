// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// VulkanBuffers.cs — #2274 / #1327: the #1228 buffer placement, shared by every
// Vulkan compute kernel.
//
// #1228 moved VulkanComputeKernel's re-read inputs (reference orbit, SA / BLA
// tables) to VRAM behind a host-visible staging twin. The other Vulkan kernels
// (black hole, Cosmic Web volume, froxel volume, ODE, relief raymarch, User System
// volume) kept every buffer in host-visible memory, so on a discrete card the
// shader read its inputs, and an ODE pass read and wrote its whole integrator
// state, across PCIe: 10-20x slower than the same HLSL on D3D11 (#2274, RTX 5080).
// This class is that #1228 machinery lifted out of VulkanComputeKernel so every
// kernel allocates through one rule:
//
//   - Host:     host-visible, direct map. Params UBOs and other small per-dispatch
//               buffers.
//   - Upload:   a shader input read many times (volume grids, height fields, launch
//               parameters). VRAM behind a write-combined staging twin: Write fills
//               the twin and queues a copy that FlushPending records at the start of
//               the next command buffer.
//   - Stream:   a shader input read once per pixel (the froxel beauty and depth, the
//               relief albedo). Placed as Output is: a staging copy moves the same
//               bytes across the bus as the shader's direct reads, without their
//               overlap with the compute (#1228's output trade; measured on a GT 710:
//               staging the froxel beauty and depth at 1080p cost a 5 ms copy and
//               saved nothing in the dispatch). Write-combined host memory, or VRAM
//               behind a staging twin when OutputsStaged.
//   - Output:   written by the shader, read back. Host-cached and direct (the
//               shader writes across the bus while it computes, #1228), or VRAM
//               behind a host-cached twin that RecordReadback fills after the
//               dispatch, when OutputsStaged (#2294).
//   - Readback: a small buffer the shader updates with atomics and the host reads
//               after every pass (the ODE kernel's running count). VRAM behind a
//               host-cached twin whatever OutputsStaged says: atomics must not cross
//               the bus (#1340, the wavefront counter).
//   - Device:   GPU only (froxel volume and history, the ODE state). VRAM, no twin;
//               cleared with QueueFill.
//
// Where host-visible memory already sits on a device-local heap (integrated GPUs,
// software devices) nothing is staged: every buffer is mapped directly, as #1228
// does. VulkanBufferPlacement.HostOnly (FF_VULKAN_MEMORY=host) puts every buffer
// in host-visible memory: the layout these kernels had before #2274.
//
// Where Auto keeps a kernel's outputs: VulkanComputeKernel measures that once per
// device (#2294, VulkanOutputPlacement) and sets OutputsStaged itself. The other
// kernels take that stored choice (AutoOutputsInVram); a device the escape-time
// kernel has not measured keeps the #1228 layout (host-cached outputs).
//
// Thread-affinity: owned by one kernel and driven under that kernel's lock.

using System;
using System.Collections.Generic;
using Silk.NET.Vulkan;
using Buffer = Silk.NET.Vulkan.Buffer;

namespace FracturingFog.Rendering.Vulkan;

/// <summary>#1228 / #2274 — what a buffer is for, which decides where it lives
/// (see <see cref="VulkanBuffers"/>).</summary>
public enum VulkanResidency
{
    /// <summary>Host-visible, direct map (params UBOs, small per-dispatch buffers).</summary>
    Host,
    /// <summary>Shader input read many times: VRAM behind a staging twin the CPU writes.</summary>
    Upload,
    /// <summary>#2274 — shader input read once per pixel: placed as <see cref="Output"/> is
    /// (write-combined host memory, or VRAM behind a staging twin when
    /// <see cref="VulkanBuffers.OutputsStaged"/>).</summary>
    Stream,
    /// <summary>Written by the shader and read back: host-cached and direct, or VRAM behind
    /// a host-cached twin when <see cref="VulkanBuffers.OutputsStaged"/>.</summary>
    Output,
    /// <summary>Small, atomically updated by the shader, read back every pass: VRAM behind a
    /// host-cached twin.</summary>
    Readback,
    /// <summary>GPU only: VRAM, never mapped.</summary>
    Device,
}

/// <summary>A buffer from <see cref="VulkanBuffers"/>: the buffer the shader binds, and
/// (#1228) the host-visible staging twin the CPU maps instead when it has one.</summary>
public struct VulkanBuffer
{
    public Buffer Buffer; public DeviceMemory Memory; public ulong Size;
    public ulong AllocSize; public bool DeviceLocal;   // #1166 — resident accounting
    /// <summary>The CPU can map <see cref="HostMemory"/> (false for a device-only buffer).</summary>
    public bool HostVisible;
    // #1228 — the host-visible twin of a device-local buffer (0 = direct-mapped).
    public Buffer Staging; public DeviceMemory StagingMemory; public ulong StagingAllocSize;
    public readonly bool Staged => Staging.Handle != 0;
    /// <summary>The memory the CPU maps: the staging twin, or the buffer itself.</summary>
    public readonly DeviceMemory HostMemory => Staged ? StagingMemory : Memory;
}

/// <summary>A readback request: the first <see cref="Bytes"/> of a buffer.</summary>
public readonly record struct VulkanReadback(VulkanBuffer Buf, ulong Bytes);

/// <summary>#2274 — allocation, uploads and readbacks of one Vulkan kernel's buffers under
/// a <see cref="VulkanBufferPlacement"/>. See the file header for the residency rule.</summary>
internal sealed unsafe class VulkanBuffers
{
    private readonly VulkanContext _ctx;
    private readonly Vk _vk;
    private readonly Device _device;

    // #1228 — staging → device copies and device fills waiting for the next
    // command buffer (FlushPending), recorded in call order.
    private readonly List<(Buffer Src, Buffer Dst, ulong Bytes)> _pendingCopies = new();
    private readonly List<(Buffer Dst, ulong Bytes)> _pendingFills = new();

    private bool? _outputsStaged;
    private long _residentBytes, _residentDeviceLocalBytes, _peakDeviceLocalBytes;

    /// <summary>The layout this kernel runs.</summary>
    public VulkanBufferPlacement Placement { get; }

    /// <summary>False on unified memory (host-visible memory on a device-local heap) or a
    /// device without a device-local type: every buffer is mapped directly there.</summary>
    public bool CanStage { get; }

    /// <summary>Whether <see cref="VulkanResidency.Output"/> (and <see cref="VulkanResidency.Stream"/>)
    /// buffers are staged in VRAM. Fixed
    /// by the placement; under <see cref="VulkanBufferPlacement.Auto"/> resolved on first use
    /// from the device's stored choice (<see cref="AutoOutputsInVram"/>) unless the owner sets
    /// it (VulkanComputeKernel measures its own, #2294).</summary>
    public bool OutputsStaged
    {
        get => _outputsStaged ??= AutoOutputsInVram(_ctx);
        set => _outputsStaged = value;
    }

    /// <summary>#1166 — bytes of every live allocation, staging twins included.</summary>
    public long ResidentBytes => System.Threading.Interlocked.Read(ref _residentBytes);

    /// <summary>#1166 — the part of <see cref="ResidentBytes"/> on a device-local heap.</summary>
    public long ResidentDeviceLocalBytes => System.Threading.Interlocked.Read(ref _residentDeviceLocalBytes);

    /// <summary>#2274 — the most <see cref="ResidentDeviceLocalBytes"/> ever held (tests: a
    /// kernel that frees its frame buffers after each frame).</summary>
    public long PeakDeviceLocalBytes => System.Threading.Interlocked.Read(ref _peakDeviceLocalBytes);

    public VulkanBuffers(VulkanContext ctx, VulkanBufferPlacement placement)
    {
        _ctx = ctx ?? throw new ArgumentNullException(nameof(ctx));
        _vk = ctx.Vk;
        _device = ctx.Device;
        Placement = placement;
        uint all = uint.MaxValue;
        uint hostType = VulkanHostMemory.FindType(_vk, ctx.PhysicalDevice, all, readback: true);
        CanStage = VulkanHostMemory.FindDeviceLocalType(_vk, ctx.PhysicalDevice, all) != null
                   && !VulkanHostMemory.IsOnDeviceLocalHeap(_vk, ctx.PhysicalDevice, hostType);
        _outputsStaged = placement switch
        {
            VulkanBufferPlacement.DeviceOutputs => true,
            VulkanBufferPlacement.Auto when CanStage => null,
            _ => false,
        };
    }

    /// <summary>#2274 — where <see cref="VulkanBufferPlacement.Auto"/> keeps a kernel's
    /// outputs on this device: the escape-time kernel's measured choice (#2294,
    /// <see cref="VulkanOutputPlacement"/>), else host-cached memory (#1228).</summary>
    public static bool AutoOutputsInVram(VulkanContext ctx)
    {
        if (VulkanOutputPlacement.ProcessOverride is bool forced) return forced;
        return VulkanOutputPlacement.Stored(VulkanOutputPlacement.Key(VulkanGroupShapes.DeviceKey(ctx))) ?? false;
    }

    /// <summary>Allocate a buffer for <paramref name="residency"/> (see the file header).
    /// A staged buffer is device-local with a host-visible twin (host-cached for readback,
    /// #1173-L); it is direct-mapped instead on unified memory or under
    /// <see cref="VulkanBufferPlacement.HostOnly"/>.</summary>
    public VulkanBuffer Alloc(ulong size, BufferUsageFlags usage, VulkanResidency residency = VulkanResidency.Host)
    {
        if (residency == VulkanResidency.Device) return AllocDeviceOnly(size, usage);
        bool readback = residency is VulkanResidency.Output or VulkanResidency.Readback;
        bool staged = Placement != VulkanBufferPlacement.HostOnly
                      && (residency is VulkanResidency.Upload or VulkanResidency.Readback
                          || ((residency is VulkanResidency.Output or VulkanResidency.Stream) && OutputsStaged));   // #2294
        if (staged)
        {
            Buffer dev = CreateBufferFor(size, usage | BufferUsageFlags.TransferSrcBit | BufferUsageFlags.TransferDstBit, out MemoryRequirements dreq);
            uint hostType = VulkanHostMemory.FindType(_vk, _ctx.PhysicalDevice, dreq.MemoryTypeBits, readback);
            uint? devType = VulkanHostMemory.FindDeviceLocalType(_vk, _ctx.PhysicalDevice, dreq.MemoryTypeBits);
            if (devType is uint dt && !VulkanHostMemory.IsOnDeviceLocalHeap(_vk, _ctx.PhysicalDevice, hostType))
            {
                var a = new VulkanBuffer { Buffer = dev, Size = size, DeviceLocal = true, HostVisible = true };
                (a.Memory, a.AllocSize) = AllocAndBind(dev, dreq, dt);
                AddDeviceLocal((long)a.AllocSize);
                a.Staging = CreateBufferFor(size, readback ? BufferUsageFlags.TransferDstBit : BufferUsageFlags.TransferSrcBit,
                    out MemoryRequirements sreq);
                (a.StagingMemory, a.StagingAllocSize) = AllocAndBind(a.Staging, sreq,
                    VulkanHostMemory.FindType(_vk, _ctx.PhysicalDevice, sreq.MemoryTypeBits, readback));
                return a;
            }
            _vk.DestroyBuffer(_device, dev, null);   // unified memory: direct map below
        }
        return AllocHost(size, usage, readback);
    }

    private VulkanBuffer AllocHost(ulong size, BufferUsageFlags usage, bool readback)
    {
        Buffer buffer = CreateBufferFor(size, usage, out MemoryRequirements req);
        uint memType = VulkanHostMemory.FindType(_vk, _ctx.PhysicalDevice, req.MemoryTypeBits, readback);
        var (mem, allocSize) = AllocAndBind(buffer, req, memType);
        bool local = VulkanHostMemory.IsOnDeviceLocalHeap(_vk, _ctx.PhysicalDevice, memType);
        if (local) AddDeviceLocal((long)allocSize);
        return new VulkanBuffer { Buffer = buffer, Memory = mem, Size = size, AllocSize = allocSize, DeviceLocal = local, HostVisible = true };
    }

    /// <summary>#1340 — a buffer only the GPU touches. Host memory when the device has no
    /// device-local type for it, or under <see cref="VulkanBufferPlacement.HostOnly"/>
    /// (every buffer host-visible, #1228). Usable as a copy source and a fill / copy target.</summary>
    private VulkanBuffer AllocDeviceOnly(ulong size, BufferUsageFlags usage)
    {
        usage |= BufferUsageFlags.TransferDstBit;
        if (Placement == VulkanBufferPlacement.HostOnly) return AllocHost(size, usage, readback: false);
        Buffer buffer = CreateBufferFor(size, usage, out MemoryRequirements req);
        if (VulkanHostMemory.FindDeviceLocalType(_vk, _ctx.PhysicalDevice, req.MemoryTypeBits) is not uint dt)
        {
            _vk.DestroyBuffer(_device, buffer, null);
            return AllocHost(size, usage, readback: false);
        }
        var a = new VulkanBuffer { Buffer = buffer, Size = size, DeviceLocal = true };
        (a.Memory, a.AllocSize) = AllocAndBind(buffer, req, dt);
        AddDeviceLocal((long)a.AllocSize);
        return a;
    }

    private void AddDeviceLocal(long bytes)
    {
        long now = System.Threading.Interlocked.Add(ref _residentDeviceLocalBytes, bytes);
        long peak;
        while (now > (peak = System.Threading.Interlocked.Read(ref _peakDeviceLocalBytes))
               && System.Threading.Interlocked.CompareExchange(ref _peakDeviceLocalBytes, now, peak) != peak) { }
    }

    private Buffer CreateBufferFor(ulong size, BufferUsageFlags usage, out MemoryRequirements req)
    {
        var bci = new BufferCreateInfo
        {
            SType = StructureType.BufferCreateInfo, Size = size, Usage = usage, SharingMode = SharingMode.Exclusive,
        };
        Check(_vk.CreateBuffer(_device, in bci, null, out Buffer buffer), "vkCreateBuffer");
        _vk.GetBufferMemoryRequirements(_device, buffer, out req);
        return buffer;
    }

    // Allocate + bind; counts the allocation as resident (#1166).
    private (DeviceMemory, ulong) AllocAndBind(Buffer buffer, MemoryRequirements req, uint memType)
    {
        var mai = new MemoryAllocateInfo
        {
            SType = StructureType.MemoryAllocateInfo, AllocationSize = req.Size, MemoryTypeIndex = memType,
        };
        Check(_vk.AllocateMemory(_device, in mai, null, out DeviceMemory mem), "vkAllocateMemory");
        Check(_vk.BindBufferMemory(_device, buffer, mem, 0), "vkBindBufferMemory");
        System.Threading.Interlocked.Add(ref _residentBytes, (long)req.Size);
        return (mem, req.Size);
    }

    public void Free(ref VulkanBuffer a)
    {
        if (a.Buffer.Handle != 0)   // #1228: drop queued copies / fills a failed dispatch left behind (#1340: any buffer)
        {
            Buffer buf = a.Buffer;
            _pendingCopies.RemoveAll(c => c.Dst.Handle == buf.Handle);
            _pendingFills.RemoveAll(f => f.Dst.Handle == buf.Handle);
            _vk.DestroyBuffer(_device, a.Buffer, null);
        }
        if (a.Memory.Handle != 0)
        {
            _vk.FreeMemory(_device, a.Memory, null);
            System.Threading.Interlocked.Add(ref _residentBytes, -(long)a.AllocSize);
            if (a.DeviceLocal) System.Threading.Interlocked.Add(ref _residentDeviceLocalBytes, -(long)a.AllocSize);
        }
        if (a.Staging.Handle != 0) _vk.DestroyBuffer(_device, a.Staging, null);
        if (a.StagingMemory.Handle != 0)
        {
            _vk.FreeMemory(_device, a.StagingMemory, null);
            System.Threading.Interlocked.Add(ref _residentBytes, -(long)a.StagingAllocSize);
        }
        a = default;
    }

    /// <summary>Map the first <paramref name="bytes"/> the CPU writes: the buffer itself or
    /// its staging twin. Close with <see cref="EndWrite"/>.</summary>
    public void* BeginWrite(in VulkanBuffer a, ulong bytes)
    {
        if (!a.HostVisible) throw new InvalidOperationException("a device-only Vulkan buffer can't be mapped");
        void* mapped;
        Check(_vk.MapMemory(_device, a.HostMemory, 0, bytes, 0, &mapped), "vkMapMemory");
        return mapped;
    }

    /// <summary>Unmap after <see cref="BeginWrite"/>; a staged buffer queues the copy of its
    /// first <paramref name="bytes"/> into VRAM for the next command buffer (#1228).</summary>
    public void EndWrite(in VulkanBuffer a, ulong bytes)
    {
        _vk.UnmapMemory(_device, a.HostMemory);
        if (a.Staged && bytes > 0) _pendingCopies.Add((a.Staging, a.Buffer, bytes));
    }

    /// <summary>Write <paramref name="bytes"/> into the buffer: straight into its memory,
    /// or (#1228) into the staging twin with a copy queued for the next command buffer.</summary>
    public void Write(in VulkanBuffer a, void* src, int bytes)
    {
        void* mapped = BeginWrite(in a, (ulong)bytes);
        System.Buffer.MemoryCopy(src, mapped, bytes, bytes);
        EndWrite(in a, (ulong)bytes);
    }

    /// <summary>Clear the buffer: a fill at the start of the next command buffer when it is
    /// staged or device-only, else a host memset.</summary>
    public void Zero(in VulkanBuffer a)
    {
        if (a.Staged || !a.HostVisible) { QueueFill(a); return; }   // #1228: vkCmdFillBuffer
        void* mapped;
        Check(_vk.MapMemory(_device, a.Memory, 0, a.Size, 0, &mapped), "vkMapMemory");
        new Span<byte>(mapped, checked((int)a.Size)).Clear();
        _vk.UnmapMemory(_device, a.Memory);
    }

    /// <summary>#1340 — zero the buffer with a fill at the start of the next command buffer
    /// (FlushPending), wherever it lives.</summary>
    public void QueueFill(in VulkanBuffer a) => _pendingFills.Add((a.Buffer, a.Size));

    /// <summary>Copies or fills are waiting for <see cref="FlushPending"/>.</summary>
    public bool HasPending => _pendingCopies.Count > 0 || _pendingFills.Count > 0;

    /// <summary>#1228 — record the queued staging copies and fills at the start of a
    /// command buffer, then make them visible to the compute shader. False when nothing
    /// was queued (no commands recorded).</summary>
    public bool FlushPending(CommandBuffer cmd)
    {
        if (!HasPending) return false;
        foreach (var (src, dst, bytes) in _pendingCopies)
        {
            var region = new BufferCopy { SrcOffset = 0, DstOffset = 0, Size = bytes };
            _vk.CmdCopyBuffer(cmd, src, dst, 1, &region);
        }
        foreach (var (dst, _) in _pendingFills)
            _vk.CmdFillBuffer(cmd, dst, 0, Vk.WholeSize, 0);
        _pendingCopies.Clear();
        _pendingFills.Clear();
        var barrier = new MemoryBarrier
        {
            SType = StructureType.MemoryBarrier,
            SrcAccessMask = AccessFlags.TransferWriteBit,
            DstAccessMask = AccessFlags.ShaderReadBit | AccessFlags.ShaderWriteBit,
        };
        _vk.CmdPipelineBarrier(cmd, PipelineStageFlags.TransferBit, PipelineStageFlags.ComputeShaderBit,
            0, 1, &barrier, 0, null, 0, null);
        return true;
    }

    /// <summary>A staged buffer among <paramref name="outs"/> needs a copy out.</summary>
    public static bool AnyStaged(ReadOnlySpan<VulkanReadback> outs)
    {
        foreach (var o in outs) if (o.Bytes > 0 && o.Buf.Staged) return true;
        return false;
    }

    /// <summary>#1228 — after the dispatch in <paramref name="cmd"/>: copy each staged
    /// output's first bytes to its host-cached staging twin and make them visible to the
    /// host. Direct-mapped outputs need nothing. False when nothing was recorded.</summary>
    public bool RecordReadback(CommandBuffer cmd, params ReadOnlySpan<VulkanReadback> outs)
    {
        if (!AnyStaged(outs)) return false;
        var before = new MemoryBarrier
        {
            SType = StructureType.MemoryBarrier,
            SrcAccessMask = AccessFlags.ShaderWriteBit, DstAccessMask = AccessFlags.TransferReadBit,
        };
        _vk.CmdPipelineBarrier(cmd, PipelineStageFlags.ComputeShaderBit, PipelineStageFlags.TransferBit,
            0, 1, &before, 0, null, 0, null);
        foreach (var o in outs)
        {
            if (o.Bytes == 0 || !o.Buf.Staged) continue;
            var region = new BufferCopy { SrcOffset = 0, DstOffset = 0, Size = Math.Min(o.Bytes, o.Buf.Size) };
            _vk.CmdCopyBuffer(cmd, o.Buf.Buffer, o.Buf.Staging, 1, &region);
        }
        var after = new MemoryBarrier
        {
            SType = StructureType.MemoryBarrier,
            SrcAccessMask = AccessFlags.TransferWriteBit, DstAccessMask = AccessFlags.HostReadBit,
        };
        _vk.CmdPipelineBarrier(cmd, PipelineStageFlags.TransferBit, PipelineStageFlags.HostBit,
            0, 1, &after, 0, null, 0, null);
        return true;
    }

    /// <summary>Copy the first <c>dst.Length</c> bytes the host can see (the buffer itself, or
    /// its staging twin after <see cref="RecordReadback"/>) into <paramref name="dst"/>.</summary>
    public void Read(in VulkanBuffer a, Span<byte> dst)
    {
        if (!a.HostVisible) throw new InvalidOperationException("a device-only Vulkan buffer can't be mapped");
        void* mapped;
        Check(_vk.MapMemory(_device, a.HostMemory, 0, (ulong)dst.Length, 0, &mapped), "vkMapMemory");
        new ReadOnlySpan<byte>(mapped, dst.Length).CopyTo(dst);
        _vk.UnmapMemory(_device, a.HostMemory);
    }

    private static void Check(Result r, string what)
    {
        if (r != Result.Success) throw new InvalidOperationException($"{what} failed: {r}");
    }
}
