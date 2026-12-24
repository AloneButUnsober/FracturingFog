// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Rendering.Vulkan/OdeVulkanKernel.cs (#2049, physics epic #2048)
//
// Vulkan compute backend of the ODE template: the same HLSL as the D3D11 kernel
// (OdeKernelSource + a family's equations, linked from Rendering.D3D) compiled by DXC to
// SPIR-V (cs_6_0), on a context this kernel owns. The double kernel needs the device's
// shaderFloat64 (VulkanContext.SupportsFloat64).
//
// Bindings (DXC shifts as the other Vulkan kernels): b0 -> 0 (integer UBO), t0 -> 100 (launch
// states), t1 -> 101 (parameters), u0 -> 200 (outcomes), u1 -> 201 (resumable state), u2 -> 202
// (running counter). Chunks of OdeTraceBackends.ChunkItems items (at most 4,096 groups, #2045);
// in each chunk, resumable passes (OdeKernelSource), one submit and wait per pass, until no item
// is still running, the step budget steered toward ~100 ms per pass (watchdog safety, as #1972,
// by time per thread).

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

using FracturingFog.Calculators.Gpu;
using Silk.NET.Core.Native;
using Silk.NET.Vulkan;
using Buffer = Silk.NET.Vulkan.Buffer;
using Allocated = FracturingFog.Rendering.Vulkan.VulkanBuffer;

namespace FracturingFog.Rendering.Vulkan;

public sealed unsafe class OdeVulkanKernel : IOdeTraceKernel
{
    private const int TShift = 100, UShift = 200;
    private const int Bindings = 6;
    private static readonly uint[] s_binds = { 0, TShift, TShift + 1, UShift, UShift + 1, UShift + 2 };

    [StructLayout(LayoutKind.Sequential)]
    // FiniteZero must stay 0: the kernel's Finite reads it as an operand the compiler cannot fold (GpuFiniteSource, #2280).
    private struct Ints { public uint Count, FirstPass, StepBudget, MaxSteps, Stride, StateStride, FiniteZero, Pad1; }

    // #2274 — every buffer comes from the shared VulkanBuffers (the #1228 placement).
    private readonly VulkanBuffers _mem;

    private readonly VulkanContext _ctx;
    private readonly bool _ownsContext;
    private readonly Vk _vk;
    private readonly Device _device;
    private readonly object _gate = new();
    private CommandPool _cmdPool;
    private DescriptorSetLayout _dsl;
    private PipelineLayout _layout;
    private readonly Dictionary<(string, bool), (ShaderModule Mod, Pipeline Pipe)> _pipes = new();
    /// <summary>#2162 — live pipelines kept before the set is dropped and rebuilt from the blob cache.</summary>
    public const int MaxPipelines = 48;
    private Allocated _ints;
    private readonly OdePassBudget _budget = new(BandTargetMs);   // #2215: per family / precision, busy passes only
    public const int MaxStepBudget = OdePassBudget.Max;
    /// <summary>A pass count no finite job reaches; past it the trace fails instead of hanging.</summary>
    public const long MaxPasses = 10_000_000;
    private bool _disposed;

    public string Backend => "Vulkan";
    public string DeviceName => _ctx.PickedName;
    /// <summary>#2274 — the buffer layout this kernel runs.</summary>
    public VulkanBufferPlacement Placement => _mem.Placement;
    /// <summary>#2274 — the most VRAM this kernel's buffers have held (tests).</summary>
    public long PeakDeviceLocalBytes => _mem.PeakDeviceLocalBytes;
    public string LastError { get; private set; } = "";
    public bool SupportsDouble => _ctx.SupportsFloat64;
    public const double BandTargetMs = 100;
    /// <summary>#2215 — the longest pass of the last trace.</summary>
    public double LongestPassMs { get; private set; }

    /// <param name="placement">#2274 — the buffer layout; null reads FF_VULKAN_MEMORY
    /// (<see cref="VulkanHostMemory.PlacementFromEnvironment"/>).</param>
    public OdeVulkanKernel(VulkanContext ctx, bool ownsContext = false, VulkanBufferPlacement? placement = null)
    {
        _ctx = ctx ?? throw new ArgumentNullException(nameof(ctx));
        _ownsContext = ownsContext;
        _vk = ctx.Vk;
        _device = ctx.Device;
        _mem = new VulkanBuffers(ctx, placement ?? VulkanHostMemory.PlacementFromEnvironment());
        var cpci = new CommandPoolCreateInfo
        {
            SType = StructureType.CommandPoolCreateInfo, QueueFamilyIndex = ctx.ComputeQueueFamily,
            Flags = CommandPoolCreateFlags.ResetCommandBufferBit,
        };
        Check(_vk.CreateCommandPool(_device, in cpci, null, out _cmdPool), "vkCreateCommandPool");
        var bindings = stackalloc DescriptorSetLayoutBinding[Bindings];
        for (int i = 0; i < Bindings; i++)
            bindings[i] = new DescriptorSetLayoutBinding
            {
                Binding = s_binds[i], DescriptorType = i == 0 ? DescriptorType.UniformBuffer : DescriptorType.StorageBuffer,
                DescriptorCount = 1, StageFlags = ShaderStageFlags.ComputeBit,
            };
        var dslci = new DescriptorSetLayoutCreateInfo { SType = StructureType.DescriptorSetLayoutCreateInfo, BindingCount = Bindings, PBindings = bindings };
        Check(_vk.CreateDescriptorSetLayout(_device, in dslci, null, out _dsl), "vkCreateDescriptorSetLayout");
        var dsl = _dsl;
        var plci = new PipelineLayoutCreateInfo { SType = StructureType.PipelineLayoutCreateInfo, SetLayoutCount = 1, PSetLayouts = &dsl };
        Check(_vk.CreatePipelineLayout(_device, in plci, null, out _layout), "vkCreatePipelineLayout");
        _ints = Alloc((ulong)sizeof(Ints), BufferUsageFlags.UniformBufferBit);
    }

    /// <summary>A kernel on its own Vulkan context, or null when there is no Vulkan device. Never throws.</summary>
    public static OdeVulkanKernel? TryCreateWithOwnContext(VulkanBufferPlacement? placement = null)
    {
        VulkanContext? ctx = null;
        try
        {
            ctx = VulkanContext.CreateInstance();
            if (ctx.EnumerateDevices().Count == 0) { ctx.Dispose(); return null; }
            ctx.CreateComputeDevice();
            return new OdeVulkanKernel(ctx, ownsContext: true, placement);
        }
        catch { ctx?.Dispose(); return null; }
    }

    private Pipeline PipelineFor(OdeFamily fam, bool dbl)
    {
        if (_pipes.TryGetValue((fam.Key, dbl), out var have)) return have.Pipe;
        if (_pipes.Count >= MaxPipelines)
        {
            // #2162 — every User System text is its own shader: bound the live set (the SPIR-V stays
            // in the blob cache, so a dropped built-in comes back without DXC).
            try { _vk.DeviceWaitIdle(_device); } catch { }
            foreach (var (m, pp) in _pipes.Values)
            {
                if (pp.Handle != 0) _vk.DestroyPipeline(_device, pp, null);
                if (m.Handle != 0) _vk.DestroyShaderModule(_device, m, null);
            }
            _pipes.Clear();
        }
        byte[] spirv = DxcCompiler.CompileToSpirv(OdeKernelSource.Build(fam.Hlsl, fam.Dimension, fam.Channels, dbl), OdeKernelSource.Entry, "cs_6_0",
            "-fvk-b-shift", "0", "0", "-fvk-t-shift", TShift.ToString(), "0", "-fvk-u-shift", UShift.ToString(), "0");
        ShaderModule mod;
        fixed (byte* code = spirv)
        {
            var smci = new ShaderModuleCreateInfo { SType = StructureType.ShaderModuleCreateInfo, CodeSize = (nuint)spirv.Length, PCode = (uint*)code };
            Check(_vk.CreateShaderModule(_device, in smci, null, out mod), "vkCreateShaderModule");
        }
        nint entry = SilkMarshal.StringToPtr(OdeKernelSource.Entry);
        try
        {
            var cpci = new ComputePipelineCreateInfo
            {
                SType = StructureType.ComputePipelineCreateInfo,
                Stage = new PipelineShaderStageCreateInfo
                {
                    SType = StructureType.PipelineShaderStageCreateInfo, Stage = ShaderStageFlags.ComputeBit, Module = mod, PName = (byte*)entry,
                },
                Layout = _layout,
            };
            Pipeline pipe;
            Check(_vk.CreateComputePipelines(_device, default, 1, &cpci, null, &pipe), "vkCreateComputePipelines");
            _pipes[(fam.Key, dbl)] = (mod, pipe);
            return pipe;
        }
        finally { SilkMarshal.Free(entry); }
    }

    /// <summary>#2348 — build the family's pipeline ahead of a timed trace; a failure shows in the trace.</summary>
    public void Prepare(OdeFamily family, bool single)
    {
        if (!single && !_ctx.SupportsFloat64) return;
        lock (_gate)
            try { PipelineFor(family, !single); } catch (Exception) { }
    }

    public OdeResult? Trace(OdeJob job, CancellationToken ct = default)
    {
        bool dbl = !job.Single;
        if (dbl && !_ctx.SupportsFloat64) { LastError = $"{DeviceName}: no Vulkan shaderFloat64 (use single precision)"; return null; }
        var fam = job.Family;
        int dim = fam.Dimension, stride = OdeKernelSource.Stride(dim, fam.Channels, dbl, fam.Tangent, fam.Descriptor);
        var result = new OdeResult(job.Count, fam);
        if (job.Count == 0) return result;
        lock (_gate)
        {
            LongestPassMs = 0;
            Allocated par = default, lbuf = default, obuf = default, sbuf = default, cbuf = default;
            DescriptorPool pool = default;
            try
            {
                var pipe = PipelineFor(fam, dbl);
                var p = OdeTraceBackends.Params(job);
                int es = dbl ? sizeof(double) : sizeof(float);
                par = Alloc((ulong)(p.Length * es), BufferUsageFlags.StorageBufferBit, VulkanResidency.Upload);
                WriteReals(par, p, dbl);
                int chunk = Math.Min(OdeTraceBackends.ChunkItems, job.Count);
                lbuf = Alloc((ulong)(chunk * dim * es), BufferUsageFlags.StorageBufferBit, VulkanResidency.Upload);
                obuf = Alloc((ulong)chunk * (ulong)stride * sizeof(uint), BufferUsageFlags.StorageBufferBit, VulkanResidency.Output);
                int stateStride = OdeKernelSource.StateStride(dim, fam.Channels, dbl, fam.Tangent, fam.Descriptor);
                sbuf = Alloc((ulong)chunk * (ulong)stateStride * sizeof(uint), BufferUsageFlags.StorageBufferBit, VulkanResidency.Device);   // #2274: read and written every pass, GPU only
                cbuf = Alloc(sizeof(uint), BufferUsageFlags.StorageBufferBit, VulkanResidency.Readback);   // #2274: atomics stay off the bus

                var poolSizes = stackalloc DescriptorPoolSize[2]
                {
                    new DescriptorPoolSize { Type = DescriptorType.UniformBuffer, DescriptorCount = 1 },
                    new DescriptorPoolSize { Type = DescriptorType.StorageBuffer, DescriptorCount = Bindings - 1 },
                };
                var dpci = new DescriptorPoolCreateInfo { SType = StructureType.DescriptorPoolCreateInfo, MaxSets = 1, PoolSizeCount = 2, PPoolSizes = poolSizes };
                Check(_vk.CreateDescriptorPool(_device, in dpci, null, out pool), "vkCreateDescriptorPool");
                var dsl = _dsl;
                var dsai = new DescriptorSetAllocateInfo { SType = StructureType.DescriptorSetAllocateInfo, DescriptorPool = pool, DescriptorSetCount = 1, PSetLayouts = &dsl };
                DescriptorSet set;
                Check(_vk.AllocateDescriptorSets(_device, in dsai, &set), "vkAllocateDescriptorSets");
                Buffer* bufs = stackalloc Buffer[Bindings] { _ints.Buffer, lbuf.Buffer, par.Buffer, obuf.Buffer, sbuf.Buffer, cbuf.Buffer };
                var infos = stackalloc DescriptorBufferInfo[Bindings];
                var writes = stackalloc WriteDescriptorSet[Bindings];
                for (int i = 0; i < Bindings; i++)
                {
                    infos[i] = new DescriptorBufferInfo { Buffer = bufs[i], Offset = 0, Range = Vk.WholeSize };
                    writes[i] = new WriteDescriptorSet
                    {
                        SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = s_binds[i], DescriptorCount = 1,
                        DescriptorType = i == 0 ? DescriptorType.UniformBuffer : DescriptorType.StorageBuffer, PBufferInfo = &infos[i],
                    };
                }
                _vk.UpdateDescriptorSets(_device, Bindings, writes, 0, null);

                var countOut = new[] { new VulkanReadback(cbuf, sizeof(uint)) };
                var launch = new double[chunk * dim];
                var words = new uint[chunk * stride];
                for (int first = 0, n; first < job.Count; first += n)
                {
                    if (ct.IsCancellationRequested) return null;
                    n = _budget.Items(fam.Key, dbl, Math.Min(chunk, job.Count - first));   // #2348: no pass past the target
                    job.Launches(first, n, launch);
                    WriteReals(lbuf, launch.AsSpan(0, n * dim), dbl);
                    uint groups = (uint)((n + OdeKernelSource.GroupSize - 1) / OdeKernelSource.GroupSize);
                    bool firstPass = true;
                    long passes = 0;
                    int budget = job.FixedPassBudget > 0 ? job.FixedPassBudget : _budget.Start(fam.Key, dbl, n);
                    long runningBefore = n;
                    while (true)
                    {
                        if (ct.IsCancellationRequested) return null;
                        if (++passes > MaxPasses) throw new InvalidOperationException($"ODE kernel still running after {MaxPasses} passes");
                        _mem.Zero(cbuf);   // #2274: a fill when it lives in VRAM
                        var ints = new Ints
                        {
                            Count = (uint)n, FirstPass = firstPass ? 1u : 0u, StepBudget = (uint)budget,
                            MaxSteps = (uint)Math.Max(1, job.MaxSteps), Stride = (uint)stride, StateStride = (uint)stateStride,
                        };
                        Write(_ints, &ints, sizeof(Ints));
                        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                        Submit(pipe, set, groups, countOut);
                        double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                        LongestPassMs = Math.Max(LongestPassMs, ms);
                        firstPass = false;
                        uint running = 0;
                        Read(cbuf, new Span<byte>(&running, sizeof(uint)));
                        if (running == 0) { if (job.FixedPassBudget <= 0) _budget.Finished(fam.Key, dbl, budget, ms, runningBefore, n); break; }
                        if (job.FixedPassBudget <= 0) budget = _budget.Next(fam.Key, dbl, budget, ms, runningBefore, n);
                        runningBefore = running;
                    }
                    // #2274 — staged outcomes: copy them out once the chunk's last pass ran.
                    if (obuf.Staged) Submit(pipe, set, 0, new[] { new VulkanReadback(obuf, (ulong)n * (ulong)stride * sizeof(uint)) });
                    Read(obuf, MemoryMarshal.AsBytes(words.AsSpan(0, n * stride)));
                    OdeTraceBackends.Decode(words, first, n, fam, !dbl, result);
                }
                LastError = "";
                return result;
            }
            catch (Exception ex)
            {
                LastError = $"ODE Vulkan trace failed: {ex.Message}";
                return null;
            }
            finally
            {
                if (pool.Handle != 0) _vk.DestroyDescriptorPool(_device, pool, null);
                Free(ref par); Free(ref lbuf); Free(ref obuf); Free(ref sbuf); Free(ref cbuf);
            }
        }
    }

    private void WriteReals(Allocated a, ReadOnlySpan<double> v, bool dbl)
    {
        if (dbl) { fixed (double* src = v) Write(a, src, v.Length * sizeof(double)); return; }
        var f = new float[v.Length];
        for (int i = 0; i < f.Length; i++) f[i] = (float)v[i];
        fixed (float* src = f) Write(a, src, f.Length * sizeof(float));
    }

    // #2274 — the queued uploads land first (FlushPending); the staged outputs in
    // outs are copied to their host-visible twins last. groups 0: no dispatch.
    private void Submit(Pipeline pipe, DescriptorSet set, uint groups, ReadOnlySpan<VulkanReadback> outs = default)
    {
        var cbai = new CommandBufferAllocateInfo
        {
            SType = StructureType.CommandBufferAllocateInfo, CommandPool = _cmdPool, Level = CommandBufferLevel.Primary, CommandBufferCount = 1,
        };
        Check(_vk.AllocateCommandBuffers(_device, in cbai, out CommandBuffer cmd), "vkAllocateCommandBuffers");
        try
        {
            var begin = new CommandBufferBeginInfo { SType = StructureType.CommandBufferBeginInfo, Flags = CommandBufferUsageFlags.OneTimeSubmitBit };
            Check(_vk.BeginCommandBuffer(cmd, in begin), "vkBeginCommandBuffer");
            // #2274 — the last pass's writes (the state it leaves for this one, the running
            // count this pass's fill clears) come before this pass: a barrier, not the queue
            // wait, orders device memory.
            var carry = new MemoryBarrier
            {
                SType = StructureType.MemoryBarrier, SrcAccessMask = AccessFlags.ShaderWriteBit,
                DstAccessMask = AccessFlags.ShaderReadBit | AccessFlags.ShaderWriteBit | AccessFlags.TransferWriteBit,
            };
            _vk.CmdPipelineBarrier(cmd, PipelineStageFlags.ComputeShaderBit, PipelineStageFlags.ComputeShaderBit | PipelineStageFlags.TransferBit,
                0, 1, &carry, 0, null, 0, null);
            _mem.FlushPending(cmd);
            if (groups > 0)
            {
                _vk.CmdBindPipeline(cmd, PipelineBindPoint.Compute, pipe);
                var s = set;
                _vk.CmdBindDescriptorSets(cmd, PipelineBindPoint.Compute, _layout, 0, 1, &s, 0, null);
                _vk.CmdDispatch(cmd, groups, 1, 1);
            }
            var barrier = new MemoryBarrier { SType = StructureType.MemoryBarrier, SrcAccessMask = AccessFlags.ShaderWriteBit, DstAccessMask = AccessFlags.HostReadBit };
            _vk.CmdPipelineBarrier(cmd, PipelineStageFlags.ComputeShaderBit, PipelineStageFlags.HostBit, 0, 1, &barrier, 0, null, 0, null);
            _mem.RecordReadback(cmd, outs);
            Check(_vk.EndCommandBuffer(cmd), "vkEndCommandBuffer");
            var c = cmd;
            var submit = new SubmitInfo { SType = StructureType.SubmitInfo, CommandBufferCount = 1, PCommandBuffers = &c };
            Check(_vk.QueueSubmit(_ctx.ComputeQueue, 1, &submit, default), "vkQueueSubmit");
            Check(_vk.QueueWaitIdle(_ctx.ComputeQueue), "vkQueueWaitIdle");
        }
        finally { _vk.FreeCommandBuffers(_device, _cmdPool, 1, in cmd); }
    }

    // #2274 — VulkanBuffers places each buffer by what it is for (VulkanResidency).
    private Allocated Alloc(ulong size, BufferUsageFlags usage, VulkanResidency residency = VulkanResidency.Host)
        => _mem.Alloc(size, usage, residency);

    private void Free(ref Allocated a) => _mem.Free(ref a);

    private void Write(Allocated a, void* src, int bytes) => _mem.Write(a, src, bytes);

    private void Read(Allocated a, Span<byte> dst) => _mem.Read(a, dst);

    private static void Check(Result r, string what)
    {
        if (r != Result.Success) throw new InvalidOperationException($"{what} failed: {r}");
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            try { _vk.DeviceWaitIdle(_device); } catch { }
            foreach (var (mod, pipe) in _pipes.Values)
            {
                if (pipe.Handle != 0) _vk.DestroyPipeline(_device, pipe, null);
                if (mod.Handle != 0) _vk.DestroyShaderModule(_device, mod, null);
            }
            _pipes.Clear();
            if (_layout.Handle != 0) _vk.DestroyPipelineLayout(_device, _layout, null);
            if (_dsl.Handle != 0) _vk.DestroyDescriptorSetLayout(_device, _dsl, null);
            Free(ref _ints);
            if (_cmdPool.Handle != 0) _vk.DestroyCommandPool(_device, _cmdPool, null);
            if (_ownsContext) { try { _ctx.Dispose(); } catch { } }
        }
    }
}
