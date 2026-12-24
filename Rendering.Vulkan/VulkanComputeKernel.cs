// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// VulkanComputeKernel.cs — V3 (#42)
//
// Cross-platform Vulkan implementation of FracturingFog.Rendering.IGpuKernel,
// the same boundary the Windows-only D3D MandelbrotGpuKernel plugs into. The
// calculator fleet (MandelbrotCalculator / EscapeTimeCalculator) drives Run()
// with per-pixel output buffers; this backend dispatches the SP escape-time
// kernel (and, when a GPU palette is active, the colour pack) on a Vulkan
// compute queue and reads the results back.
//
// Source parity: compiles the identical MandelbrotKernelSource HLSL that FXC
// compiles on Windows, via DXC -> SPIR-V with the V1/V2 -fvk-*-shift binding
// maps (b0->0, t0->100, u0..u3->200..203). See the headless --vulkanrenderprobe
// gate + Docs/Technical/Vulkan-Compute-DevelopmentPlan.md §V3.
//
// Lifecycle: persistent device objects (base pipeline, per-PaletteId colour
// pipelines, HOST_VISIBLE buffers re-allocated only on a dimension change,
// one command pool). Per-Run: a small descriptor pool + set + command buffer,
// created and destroyed each dispatch so a mid-session resize can never leave a
// descriptor pointing at a freed buffer.
//
// Memory (#1228, VulkanBufferPlacement):
//   - Buffers the shader READS many times — the reference orbit, the SA / BLA
//     tables — are DEVICE_LOCAL behind a host-visible staging twin: uploads land
//     in staging and are copied in at the start of the next dispatch's command
//     buffer.
//   - The frame outputs (iter / smooth / finalZD / colour / trap / orbit means)
//     and the Buddhabrot histogram: in host-cached memory (#1173-L) the shader
//     writes them while it computes, across PCIe in the shadow of the compute;
//     staged in VRAM they cost a copy after the dispatch (measured on a GT 710:
//     1080p SP +3.5 ms at 64 iterations and +10 ms at 1024, Buddhabrot 720p
//     +2-4%). #2294: on an RTX 5080 the host writes are not shadowed any more (a
//     ~30-40 ms floor per 7 M-pixel frame), so Auto measures both layouts once
//     per device (VulkanOutputPlacement, EnsureOutputPlacement) and keeps the
//     faster. FF_VULKAN_MEMORY=device-outputs / host-outputs pins one.
//   - Params UBOs and the per-row caps are tiny and stay direct-mapped.
// Where host-visible memory already sits on a device-local heap (integrated
// GPUs, software devices) nothing is staged. FF_VULKAN_MEMORY=host restores the
// pre-#1228 all-host layout (escape hatch / A-B).
//
// Thread-affinity: like the D3D kernel, a single caller drives Run() from the
// calc thread. Not internally synchronised.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Silk.NET.Core.Native;
using Silk.NET.Vulkan;
using Buffer = Silk.NET.Vulkan.Buffer;
using FracturingFog.Interefaces;
using Allocated = FracturingFog.Rendering.Vulkan.VulkanBuffer;
using ReadbackSpan = FracturingFog.Rendering.Vulkan.VulkanReadback;
using Residency = FracturingFog.Rendering.Vulkan.VulkanResidency;

namespace FracturingFog.Rendering.Vulkan;

/// <summary>
/// Vulkan compute <see cref="IGpuKernel"/>. Construct with a live
/// <see cref="VulkanContext"/> (device + compute queue already created); the
/// caller owns the context and disposes it after the kernel. All other Vulkan
/// objects are owned and freed by this kernel.
/// </summary>
public sealed unsafe class VulkanComputeKernel : IGpuKernel, IShallowBandStats
{
    // DXC register-class -> binding shifts (V1/V2). u3 (gColor) = UShift + 3.
    private const int BShift = 0;
    private const int TShift = 100;
    private const int UShift = 200;
    private const int ColorBinding = UShift + 3;
    private const int TrapBinding = UShift + 4;   // #1173-J: u4 (gTrap), orbit variant only
    private const int WorkBinding = UShift + 5;   // #1340: u5 (gWork), the base + colour (#1384: + orbit) entries
    // #1394: t15 (gMask, MandelbrotKernelSource.WaveFetch). BuildProgram adds it to
    // every program whose source declares it; a dispatch binds the active mask or a
    // zero header (Vulkan has no unbound reads).
    private const int MaskBinding = TShift + 15;

    [StructLayout(LayoutKind.Sequential)]
    private struct ParamsBlob
    {
        public int Width, Height, MaxIter;
        public float Bailout2;
        public float CXHi, CXLo, CYHi, CYLo, ScaleHi, ScaleLo;
        public int UsePerRow, FractalKind;
        public float Param0, Param1, DitherStrength;
        public float WarpStrength, WarpK, WarpHalfSpan;   // #1173-I domain warp
        public int Wave;   // #1340: 1 = wavefront schedule
        public int RowBase, BandRows, Band;   // #1481: this dispatch's TDR row band
        public float _pad1, _pad2; // -> 96 bytes
    }

    // V6 perturbation params (64 bytes): 4 doubles FIRST (offsets 0/8/16/24, all
    // 8-byte-aligned, no 16-byte-row straddle) then 8 ints. Matches the HLSL
    // PerturbParams cbuffer (doubles-first layout) byte-for-byte. RowBase is the
    // TDR row-band offset; Pad0..2 round the block to 64 bytes.
    [StructLayout(LayoutKind.Sequential)]
    private struct PerturbParamsBlob
    {
        public double Scale, EscapeR2, OffX0, OffY0;
        public int Width, Height, MaxIter, RefLen, RowBase;
        // #1340: CSPerturb's gWave / gBandRows / gBand.
        public int Pad0, Pad1, Pad2;
    }

    // #607 / #1384: the orbit kernel's params (BuildPerturbOrbit), 80 bytes: the
    // centre as floats where CSPerturb has gWave / gBandRows, then its own schedule.
    [StructLayout(LayoutKind.Sequential)]
    private struct PerturbOrbitParamsBlob
    {
        public double Scale, EscapeR2, OffX0, OffY0;
        public int Width, Height, MaxIter, RefLen, RowBase;
        public float CRe, CIm;
        public int Wave, BandRows, Band, Pad0, Pad1;
    }

    // #88 SA params (80 bytes): 5 doubles FIRST (0/8/16/24/32) then 10 ints.
    // Matches the HLSL PerturbParams cbuffer in BuildPerturbSA byte-for-byte.
    [StructLayout(LayoutKind.Sequential)]
    private struct PerturbSaParamsBlob
    {
        public double Scale, EscapeR2, OffX0, OffY0, SaTol;
        public int Width, Height, MaxIter, RefLen, RowBase, SafeMax, BlaLevels;   // BlaLevels: G4.5b (was Pad0)
        public int Wave, BandRows, Band;   // #1340 (were Pad1..Pad3)
    }

    // #1331 float-exp params (#1384: 64 bytes, no doubles): the HLSL PerturbFxParams cbuffer.
    [StructLayout(LayoutKind.Sequential)]
    private struct PerturbFxParamsBlob
    {
        public float ScaleM; public int ScaleE; public float OffX0, OffY0;
        public int Width, Height, MaxIter, RefLen, RowBase;
        public float EscapeR2;
        public int Wave, BandRows, Band;   // #1384 (Wave / BandRows were Pad0 / Pad1)
        public float ScaleML, OffX0L, OffY0L;   // #2030: the two-float kernels' low words (were Pad0..2)
    }

    // TDR row-band tiling helper lives in MandelbrotKernelSource (shared with the
    // D3D backend). See MandelbrotKernelSource.PerturbBandRows.

    // #1228 / #2274 — the buffers (VulkanBuffer, alias Allocated), their placement
    // (VulkanResidency, alias Residency) and the queued staging copies / fills live in
    // the shared VulkanBuffers, which the other Vulkan kernels use too.
    private readonly VulkanBuffers _mem;

    /// <summary>#1228 — the buffer layout this kernel runs.</summary>
    public VulkanBufferPlacement Placement { get; }

    // #2294 — whether the frame outputs are staged in VRAM (_mem.OutputsStaged): fixed
    // by the placement, or (Auto on a discrete GPU) measured on first use
    // (EnsureOutputPlacement).
    private bool _outputsResolved;

    /// <summary>#2294 — whether the frame outputs and the Buddhabrot histogram live in VRAM
    /// (staged), resolving <see cref="VulkanBufferPlacement.Auto"/>'s choice if it has not
    /// been made yet. False on unified memory, where nothing is staged.</summary>
    public bool OutputsInVram
    {
        get
        {
            using var sync = Sync();
            EnsureOutputPlacement();
            return _mem.OutputsStaged && _canStage;
        }
    }

    // False on unified memory (host-visible memory on a device-local heap) or a device
    // without a device-local type: AllocBuffer maps every buffer directly there.
    private bool _canStage => _mem.CanStage;

    // #1166 — device memory this kernel holds right now (every buffer goes through
    // AllocBuffer / FreeBuffer), and the part on a device-local heap (VRAM on a
    // discrete card; host-visible types can live on either heap).
    /// <summary>#1166 — device memory the kernel's buffers hold now, in bytes.</summary>
    public long ResidentBytes => _mem.ResidentBytes;

    /// <summary>#1166 — the part of <see cref="ResidentBytes"/> on a device-local heap.</summary>
    public long ResidentDeviceLocalBytes => _mem.ResidentDeviceLocalBytes;

    // A compiled compute program: shader module + pipeline + its layout objects.
    private sealed class Program
    {
        public ShaderModule Module;
        public DescriptorSetLayout Dsl;
        public PipelineLayout Layout;
        public Pipeline Pipeline;
        public int BindingCount;      // 5 (base), 6 (colour) or 7 (orbit colour + trap, #1173-J); + gWork (#1340)
        public uint[] Bindings = System.Array.Empty<uint>();   // binding numbers, UBO first
        public bool Has(int binding) => System.Array.IndexOf(Bindings, (uint)binding) >= 0;
        public GpuGroupShape Shape = GpuGroupShape.Default;   // #1339 — what it was compiled with
    }

    private readonly VulkanContext _ctx;
    private readonly bool _ownsContext;
    // #1341 — the driver's compiled pipelines, kept on disk ("compute" cache file).
    private readonly VulkanPipelineCache _pipelineCache;

    /// <summary>#1341 — the pipeline cache's load result (tests / probes).</summary>
    public VulkanPipelineCache PipelineCache => _pipelineCache;

    /// <summary>#1341 — pipelines this kernel created, and the time spent in
    /// vkCreateComputePipelines for them (the driver's SPIR-V → GPU compile).</summary>
    public int PipelinesCreated { get; private set; }
    public double PipelineCreateMs { get; private set; }
    private readonly Vk _vk;
    private readonly Device _device;

    // #1227: every SP variant is specialised for the fractal kind it runs
    // (MandelbrotKernelSource.ForKind) and built on first use.
    private readonly Dictionary<int, Program> _baseByKind = new();          // no-colour variant
    private readonly Dictionary<string, Func<int, Program>> _colorBuilders = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Id, int Kind), Program> _colorByIdKind = new();
    private string? _activePaletteId;

    // V6 (#82): deep-zoom perturbation program + its dedicated buffers (the
    // reference-orbit SSBOs; the params go in the band UBO, #1334). Output iter/smooth/
    // finalZD reuse the shared _buf[2..4].
    private Program? _perturb;
    private Allocated _refZrBuf, _refZiBuf;
    private int _refAlloc;

    // #88 SA spike: iteration-skipping perturbation program + its coefficient
    // SSBOs (A/B/C/D complex = 8 double arrays); the 80-byte SA params go in the band UBO.
    private Program? _perturbSa;
    private Program? _perturbLa;   // #1630
    private Allocated _saAR, _saAI, _saBR, _saBI, _saCR, _saCI, _saDR, _saDI;
    private int _saAlloc;

    // Persistent buffers, indexed: 0=params,1=perRow,2=iter,3=smooth,4=finalZD,5=color,6=trap,
    // 7=work (#1340).
    private readonly Allocated[] _buf = new Allocated[8];
    private int _allocW, _allocH;
    private CommandPool _cmdPool;
    private bool _disposed;

    public double LastDispatchMs { get; private set; }

    /// <summary>#1340 — true when the last frame (shallow or deep) ran the wavefront
    /// schedule (<see cref="GpuWavefront"/>), false for one thread per pixel.</summary>
    public bool LastFrameWavefront { get; private set; }

    /// <summary>#2295 — the wavefront threads of the last shallow frame (0 = one thread
    /// per pixel): the device's tuned count, or the thread's override.</summary>
    public int LastShallowWaveThreads { get; private set; }

    /// <summary>#2295 — the device's tuned shallow schedule (threads, 0 = one thread per
    /// pixel); the built-in count until a frame has resolved it.</summary>
    public int ShallowWaveThreads => _shallowWaveThreads;

    /// <summary>#1481 — the TDR row bands (submits) of the last shallow frame.</summary>
    public int LastShallowBandCount { get; private set; }

    /// <summary>#2296 — the band budget (iteration-pixels per submit) the last shallow
    /// frame was split with.</summary>
    public long LastShallowBandBudget { get; private set; }

    /// <summary>#2296 — the loop steps the last shallow frame ran (the kernel's count,
    /// rounded down per thread).</summary>
    public long LastShallowSteps { get; private set; } = -1;

    /// <summary>#2296 — this device's shallow band budgets, learned from measured throughput.
    /// #2302 — their target comes from the compute preemption granularity of the DXGI adapter
    /// that is this device (<see cref="ShallowBandTargetMs"/>), set the first time the budgets
    /// are asked for.</summary>
    public ShallowBandBudget ShallowBudget
    {
        get
        {
            if (!_bandTargetSet)
            {
                _bandTargetSet = true;
                _shallowBudget.TargetMs = ShallowBandTargetMs;
            }
            return _shallowBudget;
        }
        private set => _shallowBudget = value;
    }
    private ShallowBandBudget _shallowBudget = new();
    private bool _bandTargetSet;

    /// <summary>#2302 — the compute preemption granularity of the DXGI adapter with this
    /// device's LUID (<see cref="ShallowBandBudget.PreemptionForLuid"/>, set by the Windows
    /// build), or <see cref="ShallowBandBudget.PreemptUnknown"/> (no LUID, no hook, no match).</summary>
    public int ComputePreemption => _computePreemption ??=
        _ctx.DeviceLuid is long luid ? ShallowBandBudget.PreemptionOfLuid(luid) : ShallowBandBudget.PreemptUnknown;
    private int? _computePreemption;

    /// <summary>#2302 — this device's shallow band target, ms (<see cref="ShallowBandBudget.TargetFor(int)"/>).</summary>
    public double ShallowBandTargetMs => ShallowBandBudget.TargetFor(ComputePreemption);

    /// <summary>#2302 — the device's LUID (<see cref="VulkanContext.DeviceLuid"/>), or null.</summary>
    public long? DeviceLuid => _ctx.DeviceLuid;

    /// <summary>#2296 — whether the last shallow frame calibrated its shader first.</summary>
    public bool LastShallowCalibrated { get; private set; }

    // #2296 — host-visible copy of the step counter's slots (gWork's first words).
    private Allocated _stepRead;
    public double LastReadbackMs { get; private set; }

    // #1329 — GPU timestamp queries per frame (null result when unsupported).
    private readonly VulkanStageTimer _timer;
    public GpuStageTimes? LastGpuStageTimes { get; private set; }

    /// <summary>#1329 — the compute queue writes timestamps (LastGpuStageTimes is filled).</summary>
    public bool SupportsGpuTimestamps => _timer.Enabled;

    private void BeginFrameTiming() { LastGpuStageTimes = null; _timer.BeginFrame(); LastFrameQueueWaits = 0; }

    /// <summary>#1334 — how many times the last frame waited for the queue to go idle
    /// (a banded frame: once after band 0 when the too-slow abort is armed, once at the end).</summary>
    public int LastFrameQueueWaits { get; private set; }

    private void WaitQueue()
    {
        Check(_vk.QueueWaitIdle(_ctx.ComputeQueue), "vkQueueWaitIdle");
        LastFrameQueueWaits++;
    }
    private void EndFrameTiming() => LastGpuStageTimes = _timer.EndFrame();
    public bool HasGpuPalette => _activePaletteId != null && _colorBuilders.ContainsKey(_activePaletteId);

    private Program BaseProgram(int kind)
    {
        if (_baseByKind.TryGetValue(kind, out var p)) return p;
        p = BuildShapedProgram(GpuGroupShapes.SlotEscape, MandelbrotKernelSource.ForVariant(MandelbrotKernelSource.BuildBase(), kind), MandelbrotKernelSource.EntryPoint,
            0u, (uint)TShift, (uint)UShift, (uint)UShift + 1, (uint)UShift + 2, (uint)WorkBinding);
        _baseByKind[kind] = p;
        return p;
    }

    private Program ColorProgram(string id, int kind)
    {
        if (_colorByIdKind.TryGetValue((id, kind), out var p)) return p;
        p = _colorBuilders[id](kind);
        _colorByIdKind[(id, kind)] = p;
        return p;
    }

    // ── #1339: thread-group shapes ───────────────────────────────────────────
    // Each slot (GpuGroupShapes) runs in one shape, tuned on its first use in the
    // process (or read from the store). Programs record the shape they were built
    // with and dispatch by it; a slot's programs are dropped when its shape changes.
    private readonly Dictionary<string, GpuGroupShape> _shapes = new(StringComparer.Ordinal);
    private readonly HashSet<string> _shapesResolved = new(StringComparer.Ordinal);
    // #2295 — the device's shallow schedule (threads, 0 = one thread per pixel), resolved
    // at the first frame that runs the tuned default.
    private bool _waveResolved;
    private int _shallowWaveThreads = GpuWavefront.BuiltInThreads;

    private GpuGroupShape Shape(string slot) => _shapes.TryGetValue(slot, out var s) ? s : GpuGroupShape.Default;

    /// <summary>#1339 — the thread-group shape <paramref name="slot"/> dispatches in
    /// (the default until the slot's first frame resolves it).</summary>
    public GpuGroupShape GroupShape(string slot) { using var sync = Sync(); return Shape(slot); }

    /// <summary>#1339 — "vulkan|adapter|vendor:device|driver", the store's device key.</summary>
    public string GroupShapeDeviceKey => VulkanGroupShapes.DeviceKey(_ctx);

    /// <summary>#1665 — the deep-route calibration's device key (the group-shape key).</summary>
    public string? DeviceKey => GroupShapeDeviceKey;

    /// <summary>#1339 — the candidates this device can run.</summary>
    private List<GpuGroupShape> ShapeCandidates() => VulkanGroupShapes.Candidates(_ctx);

    private static string SlotSource(string slot) => slot switch
    {
        GpuGroupShapes.SlotEscape => MandelbrotKernelSource.BuildBase(),
        GpuGroupShapes.SlotPerturb => MandelbrotKernelSource.BuildPerturb(),
        _ => MandelbrotKernelSource.BuildPerturbFloatExp(),
    };

    /// <summary>Resolve <paramref name="slot"/>'s shape once per kernel: the
    /// override, the stored winner, or a tuning run (each candidate timed on the
    /// slot's representative frame through this kernel's own entry point).</summary>
    private void EnsureShape(string slot)
    {
        EnsureOutputPlacement();   // #2294 (may measure: before this frame starts)
        if (!_shapesResolved.Add(slot)) return;   // marked first: the tuning frames re-enter here
        // #1394 — the tuning frames time whole frames, even when a masked pass asks first.
        var mask = PixelMask;
        PixelMask = null;
        var shade = DeepShade;   // #2028
        DeepShade = null;
        GpuGroupShape winner;
        try
        {
            winner = GpuGroupShapes.Resolve(GroupShapeDeviceKey, slot,
                GpuGroupShapes.SourceHash("vulkan-spv\n" + SlotSource(slot)), ShapeCandidates(),
                shape => { SetShape(slot, shape); return GpuGroupShapes.Representative(this, slot); });
        }
        finally { PixelMask = mask; DeepShade = shade; }
        SetShape(slot, winner);
    }

    /// <summary>#2295 — resolve the device's shallow schedule once per kernel, at the first
    /// frame that runs the tuned default: the stored winner, or a tuning run (each
    /// candidate timed on GpuWavefront's representative frame through this kernel's own
    /// entry point). The tuning frames run against a scratch band budget, so the frames'
    /// own (#2296) budget and calibration never see them.</summary>
    private void EnsureShallowWave()
    {
        if (_waveResolved || !GpuWavefront.ShallowTuned) return;
        _waveResolved = true;   // marked first: the tuning frames re-enter here (with the schedule set)
        var mask = PixelMask;
        PixelMask = null;
        var shade = DeepShade;   // #2028
        DeepShade = null;
        var budget = ShallowBudget;
        ShallowBudget = new ShallowBandBudget { TargetMs = budget.TargetMs };
        try
        {
            var frame = new GpuWavefront.ShallowTuneFrame();
            _shallowWaveThreads = GpuWavefront.ResolveShallow(GroupShapeDeviceKey,
                GpuGroupShapes.SourceHash("vulkan-spv\n" + SlotSource(GpuGroupShapes.SlotEscape)),
                threads => GpuWavefront.RepresentativeShallow(this, threads, frame));
        }
        finally { PixelMask = mask; DeepShade = shade; ShallowBudget = budget; }
    }

    // #2294 — Auto on a discrete GPU: the outputs' place, from the store or measured
    // now (the escape-time representative frame in both layouts, GPU time including
    // the copy out). Runs once, before the first frame that allocates an output.
    private void EnsureOutputPlacement()
    {
        if (_outputsResolved) return;
        _outputsResolved = true;   // marked first: the measuring frames re-enter here
        if (VulkanOutputPlacement.ProcessOverride is bool forced) { _mem.OutputsStaged = forced; return; }
        string key = VulkanOutputPlacement.Key(GroupShapeDeviceKey);
        if (VulkanOutputPlacement.Stored(key) is bool stored) { _mem.OutputsStaged = stored; return; }

        var mask = PixelMask;
        PixelMask = null;   // whole frames
        var shade = DeepShade;   // #2028
        DeepShade = null;
        try
        {
            // VRAM first, so a shape tuning this triggers times the compute alone, not the bus.
            _mem.OutputsStaged = true;
            double vram = MeasureOutputs();
            FreeFrameBuffers();
            _mem.OutputsStaged = false;
            double host = MeasureOutputs();
            FreeFrameBuffers();
            _mem.OutputsStaged = VulkanOutputPlacement.Choose(host, vram);
            VulkanOutputPlacement.Store(key, _mem.OutputsStaged, host, vram);
            Debug.WriteLine($"[VulkanOutputPlacement] {key}: {(_mem.OutputsStaged ? "VRAM" : "host")} (host {host:F2} ms, VRAM {vram:F2} ms)");
        }
        catch (Exception ex)
        {
            // Keep the #1228 layout and store nothing: the next process measures again.
            FreeFrameBuffers();
            _mem.OutputsStaged = false;
            Debug.WriteLine($"[VulkanOutputPlacement] {key}: measurement failed, host outputs ({ex.Message})");
        }
        finally { PixelMask = mask; DeepShade = shade; }
    }

    // Best of three timed frames after a warm-up (allocation, compile, upload).
    private double MeasureOutputs()
    {
        double best = double.PositiveInfinity;
        for (int i = 0; i < 4; i++)
        {
            GpuGroupShapes.Representative(this, GpuGroupShapes.SlotEscape);
            double ms = LastGpuStageTimes is { DispatchMs: > 0 } g
                ? g.UploadMs + g.DispatchMs + g.CopyOutMs
                : LastDispatchMs + LastReadbackMs;
            if (i > 0) best = Math.Min(best, ms);
        }
        return best;
    }

    // The frame buffers, freed so the next frame allocates them in the current layout.
    private void FreeFrameBuffers()
    {
        for (int i = 0; i < _buf.Length; i++) FreeBuffer(ref _buf[i]);
        _allocW = _allocH = 0;
    }

    private void SetShape(string slot, GpuGroupShape shape)
    {
        if (Shape(slot) == shape) return;
        _shapes[slot] = shape;
        DropPrograms(slot);
    }

    private void DropPrograms(string slot)
    {
        switch (slot)
        {
            case GpuGroupShapes.SlotEscape:
                foreach (var p in _baseByKind.Values) DestroyProgram(p);
                _baseByKind.Clear();
                foreach (var p in _colorByIdKind.Values) DestroyProgram(p);
                _colorByIdKind.Clear();
                break;
            case GpuGroupShapes.SlotPerturb:
                if (_perturb != null) { DestroyProgram(_perturb); _perturb = null; }
                if (_perturbSa != null) { DestroyProgram(_perturbSa); _perturbSa = null; }
                if (_perturbLa != null) { DestroyProgram(_perturbLa); _perturbLa = null; }   // #1630
                foreach (var p in _perturbOrbit.Values) DestroyProgram(p);
                _perturbOrbit.Clear();
                break;
            default:
                if (_perturbFx != null) { DestroyProgram(_perturbFx); _perturbFx = null; }
                if (_perturbF32 != null) { DestroyProgram(_perturbF32); _perturbF32 = null; }
                DropFloat2Programs();   // #2030
                if (_perturbLaFx != null) { DestroyProgram(_perturbLaFx); _perturbLaFx = null; }   // #1664
                break;
        }
    }

    /// <param name="ctx">A context whose logical device is already created.</param>
    /// <param name="ownsContext">When true, <see cref="Dispose"/> also disposes
    /// <paramref name="ctx"/> — used by <see cref="TryCreateWithOwnContext"/> so
    /// the host can hand the calculator a self-contained kernel.</param>
    /// <param name="placement">#1228 — the buffer layout; null reads FF_VULKAN_MEMORY
    /// (see <see cref="VulkanHostMemory.PlacementFromEnvironment"/>).</param>
    public VulkanComputeKernel(VulkanContext ctx, bool ownsContext = false, VulkanBufferPlacement? placement = null)
    {
        _ctx = ctx ?? throw new ArgumentNullException(nameof(ctx));
        if (ctx.Device.Handle == 0)
            throw new ArgumentException("VulkanContext has no logical device — call CreateComputeDevice() first.", nameof(ctx));
        _ownsContext = ownsContext;
        Placement = placement ?? VulkanHostMemory.PlacementFromEnvironment();
        _vk = ctx.Vk;
        _device = ctx.Device;
        _mem = new VulkanBuffers(ctx, Placement);
        // #2294: every layout but Auto fixes the outputs' place; so does a device that can't stage.
        // Auto starts on host outputs until EnsureOutputPlacement measures (not the stored
        // choice VulkanBuffers would read for the other kernels).
        _mem.OutputsStaged = Placement == VulkanBufferPlacement.DeviceOutputs;
        _outputsResolved = Placement != VulkanBufferPlacement.Auto || !_canStage;

        var cpci = new CommandPoolCreateInfo
        {
            SType = StructureType.CommandPoolCreateInfo,
            QueueFamilyIndex = ctx.ComputeQueueFamily,
            Flags = CommandPoolCreateFlags.ResetCommandBufferBit,
        };
        Check(_vk.CreateCommandPool(_device, in cpci, null, out _cmdPool), "vkCreateCommandPool");
        _timer = new VulkanStageTimer(ctx);
        _pipelineCache = new VulkanPipelineCache(ctx, "compute");   // #1341
    }

    /// <summary>Human-readable backend label for the System Info dialog.</summary>
    public string Description => $"Vulkan compute ({_ctx.PickedType}: {_ctx.PickedName})";

    // ── host helpers (V3-GUI #57) ─────────────────────────────────────────────

    /// <summary>Probe the picked Vulkan device's name without keeping any state,
    /// or null when no compute-capable device exists. Used by the host bootstrap
    /// to decide whether to select the Vulkan backend and to build the System
    /// Info probe string. Never throws.</summary>
    public static string? ProbeDeviceName()
    {
        VulkanContext? ctx = null;
        try
        {
            ctx = VulkanContext.CreateInstance();
            if (ctx.EnumerateDevices().Count == 0) return null;
            ctx.CreateComputeDevice();
            return $"{ctx.PickedType}: {ctx.PickedName}";
        }
        catch { return null; }
        finally { ctx?.Dispose(); }
    }

    /// <summary>Probe whether the picked Vulkan device advertises shaderFloat64
    /// — i.e. whether <see cref="RunPerturb"/> (the deep-zoom double perturbation
    /// kernel) can run. Stands up and tears down a throwaway context; never
    /// throws (false on any failure). Used by the host to decide whether to
    /// enable <c>MandelbrotCalculator.UseGpuPerturbation</c>.</summary>
    public static bool ProbeSupportsFloat64()
    {
        VulkanContext? ctx = null;
        try
        {
            ctx = VulkanContext.CreateInstance();
            if (ctx.EnumerateDevices().Count == 0) return false;
            ctx.CreateComputeDevice();
            return ctx.SupportsFloat64;
        }
        catch { return false; }
        finally { ctx?.Dispose(); }
    }

    /// <summary>Create a self-contained kernel that owns a fresh
    /// <see cref="VulkanContext"/> (instance + compute device), or null when no
    /// Vulkan device is available or init fails. The returned kernel disposes its
    /// context on <see cref="Dispose"/>. Suitable as a
    /// <c>FractalRenderHost.GpuKernelFactory</c>. Never throws.</summary>
    public static VulkanComputeKernel? TryCreateWithOwnContext(VulkanBufferPlacement? placement = null)
    {
        VulkanContext? ctx = null;
        try
        {
            ctx = VulkanContext.CreateInstance();
            if (ctx.EnumerateDevices().Count == 0) { ctx.Dispose(); return null; }
            ctx.CreateComputeDevice();
            return new VulkanComputeKernel(ctx, ownsContext: true, placement);
        }
        catch
        {
            ctx?.Dispose();
            return null;
        }
    }

    public void SetPalette(IGpuHlslPalette? palette)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(VulkanComputeKernel));
        if (palette == null) { _activePaletteId = null; return; }
        string id = palette.PaletteId ?? "";
        if (string.IsNullOrEmpty(id)) { _activePaletteId = null; return; }
        if (_colorBuilders.ContainsKey(id)) { _activePaletteId = id; return; }
        try
        {
            // F16 (#603) — orbit palette (non-None mask) → orbit-accumulating
            // kernel; otherwise the plain escape-only colour kernel.
            // #1173-J — the orbit variant also binds the gTrap output (u4 → 204).
            Func<int, Program> build;
            if (palette is IGpuOrbitPalette o && o.OrbitInputs != GpuOrbitInputs.None)
            {
                string hlsl = MandelbrotKernelSource.BuildColorOrbit(palette.HlslPrelude, palette.HlslPaletteBody, (int)o.OrbitInputs);
                build = kind => BuildShapedProgram(GpuGroupShapes.SlotEscape, MandelbrotKernelSource.ForVariant(hlsl, kind), MandelbrotKernelSource.EntryPoint,
                    0u, (uint)TShift, (uint)UShift, (uint)UShift + 1, (uint)UShift + 2, (uint)ColorBinding, (uint)TrapBinding, (uint)WorkBinding);   // #1384
            }
            else
            {
                string hlsl = MandelbrotKernelSource.BuildColor(palette.HlslPrelude, palette.HlslPaletteBody);
                build = kind => BuildShapedProgram(GpuGroupShapes.SlotEscape, MandelbrotKernelSource.ForVariant(hlsl, kind), MandelbrotKernelSource.EntryPoint,
                    0u, (uint)TShift, (uint)UShift, (uint)UShift + 1, (uint)UShift + 2, (uint)ColorBinding, (uint)WorkBinding);
            }
            _colorByIdKind[(id, 0)] = build(0);   // compile now so a bad theme falls back here
            _colorBuilders[id] = build;
            _activePaletteId = id;
        }
        catch (Exception ex)
        {
            // Mirror the D3D kernel: a palette that fails to compile falls back
            // to the CPU palette pass rather than throwing into the calc loop.
            Debug.WriteLine($"[VulkanComputeKernel] palette '{id}' SPIR-V compile failed; staying on CPU palette: {ex.Message}");
            _activePaletteId = null;
        }
    }

    public void Run(
        int width, int height,
        double centerX, double centerY,
        double scale, int maxIter, double bailout2,
        int[] iterDst, float[] smoothDst,
        float[] finalZrDst, float[] finalZiDst,
        float[] finalDrDst, float[] finalDiDst,
        int[]? perRowMaxIter = null,
        FractalKind kind = FractalKind.Mandelbrot,
        float param0 = 0f, float param1 = 0f,
        uint[]? colorDst = null,
        float[]? trapDst = null,
        GpuDomainWarp warp = default)
    {
        using var sync = Sync();
        RunCore(width, height, centerX, centerY, scale, maxIter, bailout2,
            iterDst, smoothDst, finalZrDst, finalZiDst, finalDrDst, finalDiDst,
            perRowMaxIter, kind, param0, param1, colorDst, trapDst, warp, defer: false);
    }

    /// <summary>#1332 — <see cref="Run"/> that leaves the iter / smooth / finalZD copy
    /// into the caller's arrays to <see cref="ReadDeferred"/>. The GPU-side readback
    /// copy (staged placement) still runs in this frame's command buffer, so a
    /// deferred read only maps host memory and never touches the queue.</summary>
    public GpuAuxOutputs RunDeferred(
        int width, int height,
        double centerX, double centerY,
        double scale, int maxIter, double bailout2,
        int[] iterDst, float[] smoothDst,
        float[] finalZrDst, float[] finalZiDst,
        float[] finalDrDst, float[] finalDiDst,
        int[]? perRowMaxIter = null,
        FractalKind kind = FractalKind.Mandelbrot,
        float param0 = 0f, float param1 = 0f,
        uint[]? colorDst = null,
        float[]? trapDst = null,
        GpuDomainWarp warp = default)
    {
        using var sync = Sync();
        bool deferred = RunCore(width, height, centerX, centerY, scale, maxIter, bailout2,
            iterDst, smoothDst, finalZrDst, finalZiDst, finalDrDst, finalDiDst,
            perRowMaxIter, kind, param0, param1, colorDst, trapDst, warp, defer: true);
        return deferred ? GpuAuxOutputs.All : GpuAuxOutputs.None;
    }

    /// <summary>Returns whether the frame's aux outputs were deferred.</summary>
    private bool RunCore(
        int width, int height,
        double centerX, double centerY,
        double scale, int maxIter, double bailout2,
        int[] iterDst, float[] smoothDst,
        float[] finalZrDst, float[] finalZiDst,
        float[] finalDrDst, float[] finalDiDst,
        int[]? perRowMaxIter,
        FractalKind kind,
        float param0, float param1,
        uint[]? colorDst,
        float[]? trapDst,
        GpuDomainWarp warp,
        bool defer)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(VulkanComputeKernel));
        if (width <= 0 || height <= 0) return false;

        EnsureShape(GpuGroupShapes.SlotEscape);   // #1339 (may tune: before this frame starts)
        EnsureShallowWave();                      // #2295 (may tune: before this frame starts)
        // #1394 — a masked frame reads its marked pixels back now (nothing deferred).
        var mask = ActiveMask(width, height);
        if (mask != null) defer = false;
        bool useColor = colorDst != null && HasGpuPalette;
        // #1342: kind + periodicity variant (VariantKey; 0 = plain Mandelbrot).
        int variant = MandelbrotKernelSource.VariantKey((int)kind, GpuPeriodicity.Mode);
        Program prog = useColor ? ColorProgram(_activePaletteId!, variant) : BaseProgram(variant);
        // #1340 — the wavefront schedule (HlslEntry; #1384: the orbit colour entry too).
        // #2295 — at the device's tuned thread count unless this thread set one.
        int waveThreads = prog.Has(WorkBinding) ? GpuWavefront.ShallowThreads(_shallowWaveThreads) : 0;
        bool wave = waveThreads > 0;
        LastFrameWavefront = wave;
        LastShallowWaveThreads = waveThreads;
        bool trapOut = useColor && trapDst != null && prog.Has(TrapBinding);
        long shaderKey = ShallowBandBudget.Key(variant, useColor ? _activePaletteId : null, trapOut, wave,
            kind == FractalKind.Multibrot ? (int)param0 : 0);

        long t0 = Stopwatch.GetTimestamp();
        BeginFrameTiming();   // #1329
        int n = width * height;
        EnsureBuffers(width, height, iterDst);

        bool usePerRow = perRowMaxIter != null && perRowMaxIter.Length >= height;

        // Upload params.
        float cxHi = (float)centerX, cyHi = (float)centerY, scHi = (float)scale;
        var blob = new ParamsBlob
        {
            Width = width, Height = height, MaxIter = maxIter,
            Bailout2 = (float)bailout2,
            CXHi = cxHi, CXLo = (float)(centerX - cxHi),
            CYHi = cyHi, CYLo = (float)(centerY - cyHi),
            ScaleHi = scHi, ScaleLo = (float)(scale - scHi),
            UsePerRow = usePerRow ? 1 : 0,
            FractalKind = (int)kind,
            Param0 = param0, Param1 = param1,
            // Same runtime dither knob as the D3D path so GPU output matches.
            DitherStrength = FracturingFog.Models.GradientColorMap.DitherEnabled
                ? FracturingFog.Models.GradientColorMap.DitherStrength : 0f,
            WarpStrength = warp.Active ? warp.Strength : 0f,
            WarpK = warp.K,
            WarpHalfSpan = warp.HalfSpan,
            Wave = wave ? 1 : 0,
        };
        // #2296 — a frame that needs more bands than one calibrates its shader first (a
        // fast GPU's frames are too latency-bound in bands to show its rate).
        LastShallowCalibrated = mask == null && prog.Has(WorkBinding)
            && ShallowBudget.WantsCalibration(shaderKey, width, height, maxIter, MandelbrotKernelSource.ShallowBandRowsOverride);
        if (LastShallowCalibrated)
        {
            CalibrateShallow(shaderKey, blob, width, height, kind, useColor, waveThreads);
            BeginFrameTiming();   // the calibration used the timer (and waited)
        }
        // #2296 — the TDR band budget learned for this device and shader, and whether this
        // is a sample frame: it runs the step-counting variant (the frame always ends in a
        // wait, so its count is always read).
        long budget = ShallowBudget.For(shaderKey, out bool sample);
        bool countSteps = sample && prog.Has(WorkBinding);
        if (countSteps)
        {
            int counting = variant | MandelbrotKernelSource.CountStepsBit;
            prog = useColor ? ColorProgram(_activePaletteId!, counting) : BaseProgram(counting);
        }
        // #1481 — TDR row bands, each its own submit (GPU packet), as the deep kernels
        // have (DispatchBands): the whole frame in one dispatch ran past the OS watchdog
        // on a GT 710. Every band's params go into their own slice of the params UBO up
        // front, bound through their own descriptor set, so the bands queue back to back
        // and the frame ends in one wait.
        // #2296 — sized from this device's measured throughput for the shader.
        var bands = MandelbrotKernelSource.ShallowBands(width, height, maxIter, prog.Shape.Y, mask?.Words, budget);
        int bandCount = bands.Length;
        LastShallowBandCount = bandCount;
        LastShallowBandBudget = budget;
        ulong align = Math.Max(1UL, _ctx.MinUniformBufferOffsetAlignment);
        ulong stride = ((ulong)sizeof(ParamsBlob) + align - 1) / align * align;
        ulong uboBytes = stride * (ulong)bandCount;
        if (_buf[0].Size < uboBytes)
        {
            FreeBuffer(ref _buf[0]);
            _buf[0] = AllocBuffer(uboBytes, BufferUsageFlags.UniformBufferBit);   // host: written in place
        }
        {
            void* mappedUbo;
            Check(_vk.MapMemory(_device, _buf[0].HostMemory, 0, uboBytes, 0, &mappedUbo), "vkMapMemory");
            for (int band = 0; band < bandCount; band++)
            {
                var b = blob;
                (b.RowBase, b.BandRows, b.Band) = (bands[band].RowBase, bands[band].Rows, band);
                *(ParamsBlob*)((byte*)mappedUbo + (ulong)band * stride) = b;
            }
            _vk.UnmapMemory(_device, _buf[0].HostMemory);
        }
        if (countSteps || wave)
        {
            // One wavefront counter per band (gWork[band]; #2296: past the step counter's
            // ShallowWorkSlots words in a counting frame), all zeroed before band 0.
            ulong workBytes = (ulong)((countSteps ? MandelbrotKernelSource.ShallowWorkSlots : 0) + Math.Max(4, bandCount)) * sizeof(uint);
            if (_buf[7].Size < workBytes)
            {
                FreeBuffer(ref _buf[7]);
                _buf[7] = AllocDeviceLocal(workBytes, BufferUsageFlags.StorageBufferBit | BufferUsageFlags.TransferSrcBit);
            }
            ZeroDevice(_buf[7]);
        }

        // Per-row caps: upload as uint[] (narrow negatives to 0 -> shader falls
        // back to gMaxIter), else zero the (still-bound) buffer.
        if (usePerRow)
        {
            var tmp = new uint[height];
            for (int i = 0; i < height; i++) { int v = perRowMaxIter![i]; tmp[i] = v > 0 ? (uint)v : 0u; }
            fixed (uint* p = tmp) WriteBytes(_buf[1], p, height * sizeof(uint));
        }
        else ZeroBuffer(_buf[1]);

        // Per-Run descriptor pool + one set per band, bound to the active program.
        int bc = prog.BindingCount;
        DescriptorPool pool = default;
        var cmds = new CommandBuffer[bandCount];
        bool idle = true;   // nothing submitted since the last wait
        try
        {
            var poolSizes = stackalloc DescriptorPoolSize[2]
            {
                new DescriptorPoolSize { Type = DescriptorType.UniformBuffer, DescriptorCount = (uint)bandCount },
                new DescriptorPoolSize { Type = DescriptorType.StorageBuffer, DescriptorCount = (uint)((bc - 1) * bandCount) },
            };
            var dpci = new DescriptorPoolCreateInfo
            {
                SType = StructureType.DescriptorPoolCreateInfo,
                MaxSets = (uint)bandCount, PoolSizeCount = 2, PPoolSizes = poolSizes,
            };
            Check(_vk.CreateDescriptorPool(_device, in dpci, null, out pool), "vkCreateDescriptorPool");

            var sets = new DescriptorSet[bandCount];
            for (int band = 0; band < bandCount; band++)
                sets[band] = ShallowSet(prog, pool, mask, (ulong)band * stride);

            var cbai = new CommandBufferAllocateInfo
            {
                SType = StructureType.CommandBufferAllocateInfo,
                CommandPool = _cmdPool, Level = CommandBufferLevel.Primary, CommandBufferCount = (uint)bandCount,
            };
            fixed (CommandBuffer* pc = cmds) Check(_vk.AllocateCommandBuffers(_device, in cbai, pc), "vkAllocateCommandBuffers");

            bool serial = SerialBands;
            for (int band = 0; band < bandCount; band++)
            {
                int rows = bands[band].Rows;
                bool last = band == bandCount - 1;
                var cmd = cmds[band];
                var begin = new CommandBufferBeginInfo
                {
                    SType = StructureType.CommandBufferBeginInfo,
                    Flags = CommandBufferUsageFlags.OneTimeSubmitBit,
                };
                Check(_vk.BeginCommandBuffer(cmd, in begin), "vkBeginCommandBuffer");
                _timer.Begin(cmd);   // #1329
                FlushPending(cmd);   // the uploads land before band 0 (nothing left after it)
                _vk.CmdBindPipeline(cmd, PipelineBindPoint.Compute, prog.Pipeline);
                var set = sets[band];
                _vk.CmdBindDescriptorSets(cmd, PipelineBindPoint.Compute, prog.Layout, 0, 1, &set, 0, null);
                if (wave) _vk.CmdDispatch(cmd, GpuWavefront.Groups((long)rows * width, prog.Shape.Threads, waveThreads), 1, 1);
                else _vk.CmdDispatch(cmd, prog.Shape.GroupsX(width), prog.Shape.GroupsY(rows), 1);
                _timer.Mark(cmd, GpuStage.Dispatch);
                if (last && countSteps) RecordStepRead(cmd);   // #2296
                if (last)
                    RecordReadback(cmd, Out(_buf[2], n * sizeof(uint)), Out(_buf[3], n * sizeof(float)), Out(_buf[4], n * 4 * sizeof(float)),
                        useColor ? Out(_buf[5], n * sizeof(uint)) : default, trapOut ? Out(_buf[6], n * sizeof(float)) : default);
                Check(_vk.EndCommandBuffer(cmd), "vkEndCommandBuffer");

                var submit = new SubmitInfo
                {
                    SType = StructureType.SubmitInfo,
                    CommandBufferCount = 1, PCommandBuffers = &cmd,
                };
                idle = false;
                Check(_vk.QueueSubmit(_ctx.ComputeQueue, 1, &submit, default), "vkQueueSubmit");
                if (!last && !serial) continue;
                WaitQueue();
                idle = true;
            }
        }
        finally
        {
            // Never free a command buffer the GPU may still be running.
            if (!idle) _vk.QueueWaitIdle(_ctx.ComputeQueue);
            if (cmds[0].Handle != 0)
                fixed (CommandBuffer* pc = cmds) _vk.FreeCommandBuffers(_device, _cmdPool, (uint)bandCount, pc);
            if (pool.Handle != 0) _vk.DestroyDescriptorPool(_device, pool, null);
        }

        long tDispatch = Stopwatch.GetTimestamp();

        // Readback + scatter into the caller's CPU arrays (#1332: or later).
        if (!defer) ReadAux(GpuAuxOutputs.All, n, iterDst, smoothDst, finalZrDst, finalZiDst, finalDrDst, finalDiDst, mask);
        else
        {
            _defIter = iterDst; _defSmooth = smoothDst;
            _defZr = finalZrDst; _defZi = finalZiDst; _defDr = finalDrDst; _defDi = finalDiDst;
            _defN = n;
            _defPending = GpuAuxOutputs.All;
        }
        if (useColor) ReadUints(_buf[5], colorDst!, n, mask);
        if (useColor && trapDst != null && prog.Has(TrapBinding)) ReadFloats(_buf[6], trapDst, n, mask);   // #1173-J

        long tEnd = Stopwatch.GetTimestamp();
        EndFrameTiming();   // #1329
        // #2296 — the frame's steps and GPU dispatch time feed the band budget.
        LastShallowSteps = countSteps ? ReadStepSlots() : -1;
        if (LastShallowSteps >= 0) ShallowBudget.Observe(shaderKey, LastShallowSteps, LastGpuStageTimes?.DispatchMs);
        double freq = Stopwatch.Frequency;
        LastDispatchMs = (tDispatch - t0) * 1000.0 / freq;
        LastReadbackMs = (tEnd - tDispatch) * 1000.0 / freq;
        return defer;
    }

    /// <summary>A shallow frame's descriptor set from <paramref name="pool"/>, bound to
    /// <paramref name="prog"/>'s buffers. Bindings: UBO@0, perRow@100, iter@200,
    /// smooth@201, finalZD@202, [color@203], [trap@204], [work@205] — _buf[0..7] in that
    /// order (binding - UShift + 2 past t0); #1394: the mask@115. The UBO binding takes
    /// the slice at <paramref name="uboOffset"/> (#1481: the band's).</summary>
    private DescriptorSet ShallowSet(Program prog, DescriptorPool pool, GpuPixelMask? mask, ulong uboOffset)
    {
        int bc = prog.BindingCount;
        var dslLocal = prog.Dsl;
        var dsai = new DescriptorSetAllocateInfo
        {
            SType = StructureType.DescriptorSetAllocateInfo,
            DescriptorPool = pool, DescriptorSetCount = 1, PSetLayouts = &dslLocal,
        };
        Check(_vk.AllocateDescriptorSets(_device, in dsai, out DescriptorSet set), "vkAllocateDescriptorSets");
        var infos = stackalloc DescriptorBufferInfo[9];
        var writes = stackalloc WriteDescriptorSet[9];
        for (int i = 0; i < bc; i++)
        {
            uint b = prog.Bindings[i];
            int bufIndex = b == 0 ? 0 : b == TShift ? 1 : (int)b - UShift + 2;
            var buffer = b == MaskBinding ? MaskBuffer(mask) : _buf[bufIndex].Buffer;
            infos[i] = b == 0
                ? new DescriptorBufferInfo { Buffer = buffer, Offset = uboOffset, Range = (ulong)sizeof(ParamsBlob) }
                : new DescriptorBufferInfo { Buffer = buffer, Offset = 0, Range = Vk.WholeSize };
            writes[i] = new WriteDescriptorSet
            {
                SType = StructureType.WriteDescriptorSet,
                DstSet = set, DstBinding = b, DescriptorCount = 1,
                DescriptorType = b == 0 ? DescriptorType.UniformBuffer : DescriptorType.StorageBuffer,
                PBufferInfo = &infos[i],
            };
        }
        _vk.UpdateDescriptorSets(_device, (uint)bc, writes, 0, null);
        return set;
    }

    // #2296 — calibration (ShallowBandBudget.Calibrate): synthetic frames of the frame's
    // shader with the periodicity check off and the step counter on, over the frame's
    // first rows, every pixel interior (CalibrationView), so every pixel runs to the cap.
    // Each is one submit, timed alone and waited for; the frame's own bands rewrite the
    // params and overwrite every output after it (a masked frame never calibrates).
    private void CalibrateShallow(long shaderKey, ParamsBlob frame, int width, int height, FractalKind kind,
        bool useColor, int waveThreads)
    {
        bool wave = waveThreads > 0;
        var view = ShallowBandBudget.CalibrationView((int)kind, frame.Param0);
        int variant = MandelbrotKernelSource.VariantKey((int)kind, GpuPeriodicity.Off) | MandelbrotKernelSource.CountStepsBit;
        Program prog = useColor ? ColorProgram(_activePaletteId!, variant) : BaseProgram(variant);
        var b = frame;
        float cxHi = (float)view.CenterX, cyHi = (float)view.CenterY, scHi = (float)view.Scale;
        (b.CXHi, b.CXLo) = (cxHi, (float)(view.CenterX - cxHi));
        (b.CYHi, b.CYLo) = (cyHi, (float)(view.CenterY - cyHi));
        (b.ScaleHi, b.ScaleLo) = (scHi, (float)(view.Scale - scHi));
        (b.Param0, b.Param1) = (view.Param0, view.Param1);
        b.UsePerRow = 0;
        b.WarpStrength = 0f;
        (b.RowBase, b.Band) = (0, 0);
        if (_buf[0].Size < (ulong)sizeof(ParamsBlob))
        {
            FreeBuffer(ref _buf[0]);
            _buf[0] = AllocBuffer((ulong)sizeof(ParamsBlob), BufferUsageFlags.UniformBufferBit);
        }

        DescriptorPool pool = default;
        try
        {
            var poolSizes = stackalloc DescriptorPoolSize[2]
            {
                new DescriptorPoolSize { Type = DescriptorType.UniformBuffer, DescriptorCount = 1 },
                new DescriptorPoolSize { Type = DescriptorType.StorageBuffer, DescriptorCount = (uint)(prog.BindingCount - 1) },
            };
            var dpci = new DescriptorPoolCreateInfo
            {
                SType = StructureType.DescriptorPoolCreateInfo,
                MaxSets = 1, PoolSizeCount = 2, PPoolSizes = poolSizes,
            };
            Check(_vk.CreateDescriptorPool(_device, in dpci, null, out pool), "vkCreateDescriptorPool");
            var set = ShallowSet(prog, pool, null, 0);

            ShallowBudget.Calibrate(shaderKey, width, ShallowBandBudget.CalibrationRows(width, height), (rows, cap) =>
            {
                b.MaxIter = cap;
                b.BandRows = rows;
                void* mappedUbo;
                Check(_vk.MapMemory(_device, _buf[0].HostMemory, 0, (ulong)sizeof(ParamsBlob), 0, &mappedUbo), "vkMapMemory");
                *(ParamsBlob*)mappedUbo = b;
                _vk.UnmapMemory(_device, _buf[0].HostMemory);
                ZeroDevice(_buf[7]);   // the step counter (and band 0's wavefront counter)

                var cbai = new CommandBufferAllocateInfo
                {
                    SType = StructureType.CommandBufferAllocateInfo,
                    CommandPool = _cmdPool, Level = CommandBufferLevel.Primary, CommandBufferCount = 1,
                };
                Check(_vk.AllocateCommandBuffers(_device, in cbai, out CommandBuffer cmd), "vkAllocateCommandBuffers");
                bool submitted = false;
                try
                {
                    var begin = new CommandBufferBeginInfo
                    {
                        SType = StructureType.CommandBufferBeginInfo,
                        Flags = CommandBufferUsageFlags.OneTimeSubmitBit,
                    };
                    Check(_vk.BeginCommandBuffer(cmd, in begin), "vkBeginCommandBuffer");
                    _timer.BeginFrame();
                    _timer.Begin(cmd);
                    FlushPending(cmd);
                    _vk.CmdBindPipeline(cmd, PipelineBindPoint.Compute, prog.Pipeline);
                    var s = set;
                    _vk.CmdBindDescriptorSets(cmd, PipelineBindPoint.Compute, prog.Layout, 0, 1, &s, 0, null);
                    if (wave) _vk.CmdDispatch(cmd, GpuWavefront.Groups((long)rows * width, prog.Shape.Threads, waveThreads), 1, 1);
                    else _vk.CmdDispatch(cmd, prog.Shape.GroupsX(width), prog.Shape.GroupsY(rows), 1);
                    _timer.Mark(cmd, GpuStage.Dispatch);
                    RecordStepRead(cmd);
                    Check(_vk.EndCommandBuffer(cmd), "vkEndCommandBuffer");
                    var submit = new SubmitInfo
                    {
                        SType = StructureType.SubmitInfo,
                        CommandBufferCount = 1, PCommandBuffers = &cmd,
                    };
                    long t0 = Stopwatch.GetTimestamp();
                    submitted = true;
                    Check(_vk.QueueSubmit(_ctx.ComputeQueue, 1, &submit, default), "vkQueueSubmit");
                    WaitQueue();
                    submitted = false;
                    long steps = ReadStepSlots();
                    double wallMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
                    var times = _timer.EndFrame();
                    return new ShallowBandBudget.CalibrationSample(steps, times?.DispatchMs, wallMs);
                }
                finally
                {
                    if (submitted) _vk.QueueWaitIdle(_ctx.ComputeQueue);   // never free a running command buffer
                    _vk.FreeCommandBuffers(_device, _cmdPool, 1, &cmd);
                }
            });
        }
        finally
        {
            if (pool.Handle != 0) _vk.DestroyDescriptorPool(_device, pool, null);
        }
    }

    // #2296 — after the last band: copy the step counter's slots to a host-visible
    // buffer (read after the frame's wait).
    private void RecordStepRead(CommandBuffer cmd)
    {
        const ulong bytes = MandelbrotKernelSource.ShallowWorkSlots * sizeof(uint);
        if (_stepRead.Buffer.Handle == 0)
            _stepRead = AllocBuffer(bytes, BufferUsageFlags.TransferDstBit, Residency.Host);
        var before = new MemoryBarrier
        {
            SType = StructureType.MemoryBarrier,
            SrcAccessMask = AccessFlags.ShaderWriteBit, DstAccessMask = AccessFlags.TransferReadBit,
        };
        _vk.CmdPipelineBarrier(cmd, PipelineStageFlags.ComputeShaderBit, PipelineStageFlags.TransferBit,
            0, 1, &before, 0, null, 0, null);
        var region = new BufferCopy { SrcOffset = 0, DstOffset = 0, Size = bytes };
        _vk.CmdCopyBuffer(cmd, _buf[7].Buffer, _stepRead.Buffer, 1, &region);
        var after = new MemoryBarrier
        {
            SType = StructureType.MemoryBarrier,
            SrcAccessMask = AccessFlags.TransferWriteBit, DstAccessMask = AccessFlags.HostReadBit,
        };
        _vk.CmdPipelineBarrier(cmd, PipelineStageFlags.TransferBit, PipelineStageFlags.HostBit,
            0, 1, &after, 0, null, 0, null);
    }

    private long ReadStepSlots()
    {
        if (_stepRead.Buffer.Handle == 0) return -1;
        void* mapped;
        Check(_vk.MapMemory(_device, _stepRead.HostMemory, 0, MandelbrotKernelSource.ShallowWorkSlots * sizeof(uint), 0, &mapped), "vkMapMemory");
        try
        {
            long units = 0;
            uint* w = (uint*)mapped;
            for (int i = 0; i < MandelbrotKernelSource.ShallowWorkSlots; i++) units += w[i];
            return units << MandelbrotKernelSource.ShallowWorkUnitShift;
        }
        finally { _vk.UnmapMemory(_device, _stepRead.HostMemory); }
    }

    // ── #1394: pixel mask ──────────────────────────────────────────────────────

    /// <summary>#1394 — masked dispatches (see <see cref="IGpuKernel.PixelMask"/>).</summary>
    public bool SupportsPixelMask => true;

    /// <summary>#1394 — the mask of the following dispatches; null = every pixel.</summary>
    public GpuPixelMask? PixelMask { get; set; }

    private GpuPixelMask? ActiveMask(int width, int height)
        => PixelMask is { } m && m.Fits(width, height) ? m : null;

    // The mask SSBO (binding 115) and whether it holds a zero header now.
    private Allocated _maskBuf;
    private int _maskAllocWords;
    private bool _maskZero;
    // The mask of the next banded dispatch: set by a masked Run* right before it,
    // consumed (and cleared) by DispatchBands, which binds it.
    private GpuPixelMask? _dispatchMask;

    /// <summary>The buffer for binding 115: <paramref name="mask"/>'s words, or a
    /// zero header (no mask). Uploads land with the dispatch's FlushPending.</summary>
    private Buffer MaskBuffer(GpuPixelMask? mask)
    {
        int words = Math.Max(mask?.Words.Length ?? 0, 2);
        if (_maskBuf.Buffer.Handle == 0 || _maskAllocWords < words)
        {
            FreeBuffer(ref _maskBuf);
            _maskBuf = AllocBuffer((ulong)words * sizeof(uint), BufferUsageFlags.StorageBufferBit, Residency.Upload);
            _maskAllocWords = words;
            _maskZero = false;
        }
        if (mask != null)
        {
            fixed (uint* w = mask.Words) WriteBytes(_maskBuf, w, mask.Words.Length * sizeof(uint));
            _maskZero = false;
        }
        else if (!_maskZero)
        {
            uint zero = 0;
            WriteBytes(_maskBuf, &zero, sizeof(uint));
            _maskZero = true;
        }
        return _maskBuf.Buffer;
    }

    // ── V6 (#82) deep-zoom perturbation ────────────────────────────────────────

    public bool SupportsPerturbation => _ctx.SupportsFloat64;

    public string BackendLabel => "Vulkan";

    /// <summary>#1457 — the physical device the context picked.</summary>
    public string? DeviceName => _ctx.PickedName;

    public void RunPerturb(
        int width, int height,
        double scale, int maxIter, double escapeRadius2,
        double offsetX0, double offsetY0,
        double[] refZr, double[] refZi, int refLen,
        int[] iterDst, float[] smoothDst,
        float[] finalZrDst, float[] finalZiDst,
        float[] finalDrDst, float[] finalDiDst)
    {
        using var sync = Sync();   // #1332 — ReadDeferred may run on another thread
        if (_disposed) throw new ObjectDisposedException(nameof(VulkanComputeKernel));
        if (!_ctx.SupportsFloat64)
            throw new NotSupportedException("Vulkan device has no shaderFloat64 — cannot run the perturbation kernel.");
        if (width <= 0 || height <= 0) return;
        if (refLen < 1) throw new ArgumentException("reference orbit is empty", nameof(refLen));
        if (refZr.Length < refLen || refZi.Length < refLen)
            throw new ArgumentException("reference-orbit arrays shorter than refLen");

        EnsureShape(GpuGroupShapes.SlotPerturb);   // #1339
        long t0 = Stopwatch.GetTimestamp();
        BeginFrameTiming();   // #1329
        int n = width * height;
        EnsureBuffers(width, height, iterDst);          // shares iter/smooth/finalZD at _buf[2..4]
        EnsurePerturbBuffers(refLen);
        EnsurePerturbPeriodicity();   // #1805
        _perturb ??= BuildBandProgram(GpuGroupShapes.SlotPerturb, MandelbrotKernelSource.BuildPerturb(_perturbPeriodicity), MandelbrotKernelSource.PerturbEntryPoint,
            0u, (uint)TShift, (uint)TShift + 1, (uint)UShift, (uint)UShift + 1, (uint)UShift + 2, (uint)UShift + 3);   // u3: gWork (#1340)

        var blob = new PerturbParamsBlob
        {
            Width = width, Height = height, MaxIter = maxIter, RefLen = refLen,
            Scale = scale, EscapeR2 = escapeRadius2, OffX0 = offsetX0, OffY0 = offsetY0,
            RowBase = 0,
        };
        _dispatchMask = ActiveMask(width, height);   // #1394 (DispatchBands binds it; the reads take it)
        DispatchPerturbPlain(_perturb, blob, width, height, maxIter, refZr, refZi, refLen, "",
            PerturbOuts(n));

        ReadPerturbOutputs(n, t0, iterDst, smoothDst, finalZrDst, finalZiDst, finalDrDst, finalDiDst, ActiveMask(width, height));
    }

    // What the last band of a deep dispatch copies out: the three outputs, or nothing when
    // the colour pass (#2028) follows and the iterations and final z / dz stay pending.
    private ReadbackSpan[] PerturbOuts(int n)
        => ShadeProgram(n) != null ? []
            : [Out(_buf[2], (long)n * sizeof(uint)), Out(_buf[3], (long)n * sizeof(float)), Out(_buf[4], (long)n * 4 * sizeof(float))];

    /// <summary>After a deep dispatch: its outputs into the caller's arrays (#1394: a masked
    /// frame's marked pixels), or its colours (#2028), and the frame's times.</summary>
    private void ReadPerturbOutputs(int n, long t0, int[] iterDst, float[] smoothDst,
        float[] finalZrDst, float[] finalZiDst, float[] finalDrDst, float[] finalDiDst, GpuPixelMask? mask)
    {
        var shader = ShadeProgram(n);
        if (shader != null) ShadePerturbOutputs(DeepShade!, shader, n);
        long tDispatch = Stopwatch.GetTimestamp();
        if (shader != null)
        {
            ReadUints(_buf[5], DeepShade!.ColorDst, n);
            var stats = stackalloc uint[GpuDeepShade.StatWords];
            var words = new Span<uint>(stats, GpuDeepShade.StatWords);
            _mem.Read(_shadeStats, MemoryMarshal.AsBytes(words));
            DeepShade.Complete(words);
            _defIter = iterDst; _defSmooth = smoothDst;
            _defZr = finalZrDst; _defZi = finalZiDst; _defDr = finalDrDst; _defDi = finalDiDst;
            _defN = n;
            _defPending = GpuAuxOutputs.Iterations | GpuAuxOutputs.FinalZ;
            _defUncopied = true;
        }
        else
        {
            ReadIter(_buf[2], iterDst, n, mask);
            ReadFloats(_buf[3], smoothDst, n, mask);
            ReadFinalZD(_buf[4], finalZrDst, finalZiDst, finalDrDst, finalDiDst, n, mask);
        }
        long tEnd = Stopwatch.GetTimestamp();
        EndFrameTiming();   // #1329
        double freq = Stopwatch.Frequency;
        LastDispatchMs = (tDispatch - t0) * 1000.0 / freq;
        LastReadbackMs = (tEnd - tDispatch) * 1000.0 / freq;
    }

    // ── #2028: the deep frame's colours on the GPU (GpuDeepShade) ────────────────

    // By PaletteId; null = it didn't compile (the CPU colours that theme's deep frames).
    private readonly Dictionary<string, Program?> _shadeByPalette = new(StringComparer.Ordinal);
    private Allocated _shadeParams, _shadeStats;

    public bool SupportsDeepShade => true;

    /// <summary>#2028 — see <see cref="IGpuKernel.DeepShade"/>.</summary>
    public GpuDeepShade? DeepShade { get; set; }

    public bool PrepareDeepShade(IGpuHlslPalette palette)
    {
        string id = palette.PaletteId ?? "";
        if (id.Length == 0) return false;
        using var sync = Sync();
        if (_disposed) return false;
        if (_shadeByPalette.TryGetValue(id, out var known)) return known != null;
        Program? prog = null;
        try
        {
            if (DeepShadeKernelSource.Build(palette.HlslPrelude, palette.HlslPaletteBody) is { } hlsl)
                prog = BuildProgram(hlsl, DeepShadeKernelSource.EntryPoint,
                    0u, (uint)TShift, (uint)TShift + 1, (uint)UShift, (uint)ColorBinding);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[VulkanComputeKernel] palette '{id}' deep colour pass compile failed; staying on the CPU: {ex.Message}");
        }
        _shadeByPalette[id] = prog;
        return prog != null;
    }

    // The program of the active request, when it asks for this dispatch.
    private Program? ShadeProgram(int n)
        => DeepShade is { } s && PixelMask == null && s.Matches(n) ? _shadeByPalette.GetValueOrDefault(s.Palette.PaletteId) : null;

    /// <summary>The colour pass over the frame's iterations and final z / dz (_buf[2],
    /// _buf[4]) in one submit, with the copy out of the colours and the counters.</summary>
    private void ShadePerturbOutputs(GpuDeepShade s, Program prog, int n)
    {
        const int statBytes = GpuDeepShade.StatWords * sizeof(uint);
        if (_shadeParams.Buffer.Handle == 0)
        {
            _shadeParams = AllocBuffer(GpuDeepShade.ConstantBytes, BufferUsageFlags.UniformBufferBit);
            _shadeStats = AllocBuffer(statBytes, BufferUsageFlags.StorageBufferBit | BufferUsageFlags.TransferDstBit, Residency.Output);
        }
        var constants = s.ToConstants();
        WriteBytes(_shadeParams, &constants, GpuDeepShade.ConstantBytes);
        ZeroDevice(_shadeStats);

        DescriptorPool pool = default;
        CommandBuffer cmd = default;
        bool submitted = false;
        try
        {
            var poolSizes = stackalloc DescriptorPoolSize[2]
            {
                new DescriptorPoolSize { Type = DescriptorType.UniformBuffer, DescriptorCount = 1 },
                new DescriptorPoolSize { Type = DescriptorType.StorageBuffer, DescriptorCount = 4 },
            };
            var dpci = new DescriptorPoolCreateInfo
            {
                SType = StructureType.DescriptorPoolCreateInfo,
                MaxSets = 1, PoolSizeCount = 2, PPoolSizes = poolSizes,
            };
            Check(_vk.CreateDescriptorPool(_device, in dpci, null, out pool), "vkCreateDescriptorPool");
            var dslLocal = prog.Dsl;
            var dsai = new DescriptorSetAllocateInfo
            {
                SType = StructureType.DescriptorSetAllocateInfo,
                DescriptorPool = pool, DescriptorSetCount = 1, PSetLayouts = &dslLocal,
            };
            Check(_vk.AllocateDescriptorSets(_device, in dsai, out DescriptorSet set), "vkAllocateDescriptorSets");
            ReadOnlySpan<Buffer> bufs = [_shadeParams.Buffer, _buf[2].Buffer, _buf[4].Buffer, _shadeStats.Buffer, _buf[5].Buffer];
            var infos = stackalloc DescriptorBufferInfo[5];
            var writes = stackalloc WriteDescriptorSet[5];
            for (int i = 0; i < 5; i++)
            {
                infos[i] = new DescriptorBufferInfo { Buffer = bufs[i], Offset = 0, Range = Vk.WholeSize };
                writes[i] = new WriteDescriptorSet
                {
                    SType = StructureType.WriteDescriptorSet,
                    DstSet = set, DstBinding = prog.Bindings[i], DescriptorCount = 1,
                    DescriptorType = i == 0 ? DescriptorType.UniformBuffer : DescriptorType.StorageBuffer,
                    PBufferInfo = &infos[i],
                };
            }
            _vk.UpdateDescriptorSets(_device, 5, writes, 0, null);

            var cbai = new CommandBufferAllocateInfo
            {
                SType = StructureType.CommandBufferAllocateInfo,
                CommandPool = _cmdPool, Level = CommandBufferLevel.Primary, CommandBufferCount = 1,
            };
            Check(_vk.AllocateCommandBuffers(_device, in cbai, out cmd), "vkAllocateCommandBuffers");
            var begin = new CommandBufferBeginInfo
            {
                SType = StructureType.CommandBufferBeginInfo, Flags = CommandBufferUsageFlags.OneTimeSubmitBit,
            };
            Check(_vk.BeginCommandBuffer(cmd, in begin), "vkBeginCommandBuffer");
            _timer.Begin(cmd);
            FlushPending(cmd);   // the zeroed counters
            var barrier = new MemoryBarrier
            {
                SType = StructureType.MemoryBarrier,
                SrcAccessMask = AccessFlags.ShaderWriteBit, DstAccessMask = AccessFlags.ShaderReadBit,
            };
            _vk.CmdPipelineBarrier(cmd, PipelineStageFlags.ComputeShaderBit, PipelineStageFlags.ComputeShaderBit,
                0, 1, &barrier, 0, null, 0, null);   // the bands' outputs, from their own submits
            _vk.CmdBindPipeline(cmd, PipelineBindPoint.Compute, prog.Pipeline);
            _vk.CmdBindDescriptorSets(cmd, PipelineBindPoint.Compute, prog.Layout, 0, 1, &set, 0, null);
            _vk.CmdDispatch(cmd, s.GroupsX, s.GroupsY, 1);
            _timer.Mark(cmd, GpuStage.Dispatch);
            RecordReadback(cmd, Out(_buf[5], (long)n * sizeof(uint)), Out(_shadeStats, statBytes));
            Check(_vk.EndCommandBuffer(cmd), "vkEndCommandBuffer");
            var submit = new SubmitInfo { SType = StructureType.SubmitInfo, CommandBufferCount = 1, PCommandBuffers = &cmd };
            submitted = true;
            Check(_vk.QueueSubmit(_ctx.ComputeQueue, 1, &submit, default), "vkQueueSubmit");
            WaitQueue();
            submitted = false;
        }
        finally
        {
            if (submitted) _vk.QueueWaitIdle(_ctx.ComputeQueue);   // never free a running command buffer
            if (cmd.Handle != 0) _vk.FreeCommandBuffers(_device, _cmdPool, 1, in cmd);
            if (pool.Handle != 0) _vk.DestroyDescriptorPool(_device, pool, null);
        }
    }

    /// <summary>#607 / G4.6 — the orbit kernel's double work is the plain kernel's.</summary>
    public bool SupportsPerturbationOrbit => SupportsPerturbation;

    /// <summary>#607 / G4.6 — deep-zoom perturbation with orbit accumulation
    /// (MandelbrotKernelSource.BuildPerturbOrbit, one program per mask): the plain
    /// rebased loop's dispatch plus the gOrbit means at binding 203 (u3).</summary>
    public void RunPerturbOrbit(
        int width, int height,
        double scale, int maxIter, double escapeRadius2,
        double offsetX0, double offsetY0,
        double[] refZr, double[] refZi, int refLen,
        int orbitMask, double centerRe, double centerIm,
        int[] iterDst, float[] smoothDst,
        float[] finalZrDst, float[] finalZiDst,
        float[] finalDrDst, float[] finalDiDst,
        float[] orbitDst)
    {
        using var sync = Sync();   // #1332 — ReadDeferred may run on another thread
        if (_disposed) throw new ObjectDisposedException(nameof(VulkanComputeKernel));
        if (!_ctx.SupportsFloat64)
            throw new NotSupportedException("Vulkan device has no shaderFloat64 — cannot run the orbit perturbation kernel.");
        orbitMask &= MandelbrotKernelSource.OrbAll;
        int stride = MandelbrotKernelSource.PerturbOrbitStride(orbitMask);
        if (stride == 0) throw new ArgumentException("no orbit inputs in the mask", nameof(orbitMask));
        if (width <= 0 || height <= 0) return;
        if (refLen < 1) throw new ArgumentException("reference orbit is empty", nameof(refLen));
        if (refZr.Length < refLen || refZi.Length < refLen)
            throw new ArgumentException("reference-orbit arrays shorter than refLen");
        int n = width * height;
        if (orbitDst.Length < n * stride) throw new ArgumentException("orbitDst shorter than width * height * stride", nameof(orbitDst));

        EnsureShape(GpuGroupShapes.SlotPerturb);   // #1339
        long t0 = Stopwatch.GetTimestamp();
        BeginFrameTiming();   // #1329
        EnsureBuffers(width, height, iterDst);
        EnsurePerturbBuffers(refLen);
        if (_orbitOut.Buffer.Handle == 0 || _orbitOut.Size < (ulong)(n * stride * sizeof(float)))
        {
            FreeBuffer(ref _orbitOut);
            _orbitOut = AllocBuffer((ulong)(n * stride * sizeof(float)), BufferUsageFlags.StorageBufferBit, Residency.Output);
        }
        int per = GpuPeriodicity.Mode;   // #1368: the periodicity variant
        int key = orbitMask | (per << 24);
        if (!_perturbOrbit.TryGetValue(key, out var prog))
        {
            prog = BuildBandProgram(GpuGroupShapes.SlotPerturb, MandelbrotKernelSource.BuildPerturbOrbit(orbitMask, per), MandelbrotKernelSource.PerturbOrbitEntryPoint,
                0u, (uint)TShift, (uint)TShift + 1, (uint)UShift, (uint)UShift + 1, (uint)UShift + 2, (uint)UShift + 3, (uint)UShift + 4);   // u4: gWork (#1384)
            _perturbOrbit[key] = prog;
        }

        fixed (double* pr = refZr) WriteBytes(_refZrBuf, pr, refLen * sizeof(double));
        fixed (double* pi = refZi) WriteBytes(_refZiBuf, pi, refLen * sizeof(double));
        bool wave = GpuWavefront.UsePerturb;   // #1384
        LastFrameWavefront = wave;
        var blob = new PerturbOrbitParamsBlob
        {
            Width = width, Height = height, MaxIter = maxIter, RefLen = refLen,
            Scale = scale, EscapeR2 = escapeRadius2, OffX0 = offsetX0, OffY0 = offsetY0,
            RowBase = 0, CRe = (float)centerRe, CIm = (float)centerIm, Wave = wave ? 1 : 0,
        };
        // Bindings: b0 params, t0/t1 the reference orbit, u0..u2 iter / smooth / finalZD,
        // u3 (203) the orbit means, u4 (204) the wavefront counters.
        DispatchBands(prog, width, height, maxIter, " (orbit)", sizeof(PerturbOrbitParamsBlob),
            (rowBase, rows, band, dst) =>
            {
                var b = blob;
                b.RowBase = rowBase; b.BandRows = rows; b.Band = band;
                *(PerturbOrbitParamsBlob*)dst = b;
            },
            stackalloc Buffer[] { _refZrBuf.Buffer, _refZiBuf.Buffer, _buf[2].Buffer, _buf[3].Buffer, _buf[4].Buffer,
                _orbitOut.Buffer, BandWork(BandCount(width, height, maxIter, prog.Shape)) },
            stackalloc uint[] { (uint)TShift, (uint)TShift + 1, (uint)UShift, (uint)UShift + 1, (uint)UShift + 2, (uint)UShift + 3, (uint)UShift + 4 },
            wave,
            Out(_buf[2], n * sizeof(uint)), Out(_buf[3], n * sizeof(float)), Out(_buf[4], n * 4 * sizeof(float)),
            Out(_orbitOut, (long)n * stride * sizeof(float)));

        long tDispatch = Stopwatch.GetTimestamp();
        ReadIter(_buf[2], iterDst, n);
        ReadFloats(_buf[3], smoothDst, n);
        ReadFinalZD(_buf[4], finalZrDst, finalZiDst, finalDrDst, finalDiDst, n);
        ReadFloats(_orbitOut, orbitDst, n * stride);
        long tEnd = Stopwatch.GetTimestamp();
        EndFrameTiming();   // #1329
        double freq = Stopwatch.Frequency;
        LastDispatchMs = (tDispatch - t0) * 1000.0 / freq;
        LastReadbackMs = (tEnd - tDispatch) * 1000.0 / freq;
    }

    // ── #1331 float-exp perturbation ────────────────────────────────────────────

    private Program? _perturbFx, _perturbF32;
    private Program? _perturbFx2, _perturbF32x2, _float2Check;   // #2030: two-float

    // #1805 — the GpuPeriodicity mode the deep programs were built for; a change rebuilds them.
    private int _perturbPeriodicity = -1;

    private void EnsurePerturbPeriodicity()
    {
        int mode = GpuPeriodicity.Mode;
        if (mode == _perturbPeriodicity) return;
        if (_perturb != null) { DestroyProgram(_perturb); _perturb = null; }
        if (_perturbSa != null) { DestroyProgram(_perturbSa); _perturbSa = null; }
        if (_perturbFx != null) { DestroyProgram(_perturbFx); _perturbFx = null; }
        if (_perturbF32 != null) { DestroyProgram(_perturbF32); _perturbF32 = null; }
        DropFloat2Programs();   // #2030
        _perturbPeriodicity = mode;
    }

    private void DropFloat2Programs()
    {
        if (_perturbFx2 != null) { DestroyProgram(_perturbFx2); _perturbFx2 = null; }
        if (_perturbF32x2 != null) { DestroyProgram(_perturbF32x2); _perturbF32x2 = null; }
        if (_float2Check != null) { DestroyProgram(_float2Check); _float2Check = null; }
    }

    /// <summary>#1331 — the last float-exp frame ran the scaled-fp32 entry (not float-exp).</summary>
    public bool LastPerturbFloatExpWasScaledF32 { get; private set; }
    private Allocated _fxRefZ;
    private int _fxRefAlloc;

    /// <summary>#1331 — the float-exp perturbation kernel needs no fp64: every
    /// Vulkan compute device can run it.</summary>
    public bool SupportsPerturbationFloatExp => true;

    /// <summary>#1331 — test hook: always the float-exp entry, never scaled fp32.</summary>
    [ThreadStatic] public static bool ForceFloatExpEntry;

    /// <summary>#2030 — test hook: <see cref="RunPerturbFloat2"/> runs the arithmetic check
    /// (GpuFloat2Check) instead of a frame.</summary>
    [ThreadStatic] public static bool RunFloat2CheckEntry;

    /// <summary>#1331 — <see cref="RunPerturb"/> on the float-exp kernel
    /// (MandelbrotKernelSource.BuildPerturbFloatExp): δ and dz/dc as a float
    /// mantissa + int exponent, the reference orbit as float. Same outputs, bands
    /// and too-slow abort.</summary>
    public void RunPerturbFloatExp(
        int width, int height,
        double scale, int maxIter, double escapeRadius2,
        double offsetX0, double offsetY0,
        double[] refZr, double[] refZi, int refLen,
        int[] iterDst, float[] smoothDst,
        float[] finalZrDst, float[] finalZiDst,
        float[] finalDrDst, float[] finalDiDst)
        => RunPerturbFp32(false, width, height, scale, maxIter, escapeRadius2, offsetX0, offsetY0, refZr, refZi, refLen,
            iterDst, smoothDst, finalZrDst, finalZiDst, finalDrDst, finalDiDst);

    /// <summary>#2030 — the two-float kernels need no double shader ops either.</summary>
    public bool SupportsPerturbationFloat2 => true;

    /// <summary>#2030 — <see cref="RunPerturbFloatExp"/> in two-float arithmetic
    /// (Float2KernelSource.BuildPerturb).</summary>
    public void RunPerturbFloat2(
        int width, int height,
        double scale, int maxIter, double escapeRadius2,
        double offsetX0, double offsetY0,
        double[] refZr, double[] refZi, int refLen,
        int[] iterDst, float[] smoothDst,
        float[] finalZrDst, float[] finalZiDst,
        float[] finalDrDst, float[] finalDiDst)
        => RunPerturbFp32(true, width, height, scale, maxIter, escapeRadius2, offsetX0, offsetY0, refZr, refZi, refLen,
            iterDst, smoothDst, finalZrDst, finalZiDst, finalDrDst, finalDiDst);

    // #1331 / #2030 — the fp32 kernels, one float (f2 = false) or two per number.
    private void RunPerturbFp32(bool f2,
        int width, int height,
        double scale, int maxIter, double escapeRadius2,
        double offsetX0, double offsetY0,
        double[] refZr, double[] refZi, int refLen,
        int[] iterDst, float[] smoothDst,
        float[] finalZrDst, float[] finalZiDst,
        float[] finalDrDst, float[] finalDiDst)
    {
        using var sync = Sync();   // #1332 — ReadDeferred may run on another thread
        if (_disposed) throw new ObjectDisposedException(nameof(VulkanComputeKernel));
        if (width <= 0 || height <= 0) return;
        if (refLen < 1) throw new ArgumentException("reference orbit is empty", nameof(refLen));
        if (refZr.Length < refLen || refZi.Length < refLen)
            throw new ArgumentException("reference-orbit arrays shorter than refLen");
        if (!(scale > 0) || !double.IsFinite(scale)) throw new ArgumentOutOfRangeException(nameof(scale));

        EnsureShape(GpuGroupShapes.SlotPerturbFp32);   // #1339
        long t0 = Stopwatch.GetTimestamp();
        BeginFrameTiming();   // #1329
        int n = width * height;
        EnsureBuffers(width, height, iterDst);
        int zw = f2 ? 4 : 2;   // #2030: high and low words
        if (_fxRefZ.Buffer.Handle == 0 || _fxRefAlloc < refLen * zw)
        {
            FreeBuffer(ref _fxRefZ);
            _fxRefZ = AllocBuffer((ulong)(refLen * zw * sizeof(float)), BufferUsageFlags.StorageBufferBit, Residency.Upload);
            _fxRefAlloc = refLen * zw;   // (floats)
        }
        // scale = m · 2^e, m in [1, 2); the scaled-fp32 entry while 2^e is in float range.
        int e = Math.ILogB(scale);
        float m = (float)Math.ScaleB(scale, -e);
        bool f32 = e >= MandelbrotKernelSource.PerturbF32MinScaleExponent && !ForceFloatExpEntry;
        LastPerturbFloatExpWasScaledF32 = f32;
        EnsurePerturbPeriodicity();   // #1805
        Program prog = f2 && RunFloat2CheckEntry
            ? _float2Check ??= BuildBandProgram(GpuGroupShapes.SlotPerturbFp32, Float2KernelSource.BuildPerturb(), Float2KernelSource.CheckEntryPoint,
                0u, (uint)TShift, (uint)UShift, (uint)UShift + 1, (uint)UShift + 2, (uint)UShift + 3)
            : f2
            ? f32
                ? _perturbF32x2 ??= BuildBandProgram(GpuGroupShapes.SlotPerturbFp32, Float2KernelSource.BuildPerturb(_perturbPeriodicity), MandelbrotKernelSource.PerturbF32EntryPoint,
                    0u, (uint)TShift, (uint)UShift, (uint)UShift + 1, (uint)UShift + 2, (uint)UShift + 3)
                : _perturbFx2 ??= BuildBandProgram(GpuGroupShapes.SlotPerturbFp32, Float2KernelSource.BuildPerturb(_perturbPeriodicity), MandelbrotKernelSource.PerturbFxEntryPoint,
                    0u, (uint)TShift, (uint)UShift, (uint)UShift + 1, (uint)UShift + 2, (uint)UShift + 3)
            : f32
            ? _perturbF32 ??= BuildBandProgram(GpuGroupShapes.SlotPerturbFp32, MandelbrotKernelSource.BuildPerturbFloatExp(_perturbPeriodicity), MandelbrotKernelSource.PerturbF32EntryPoint,
                0u, (uint)TShift, (uint)UShift, (uint)UShift + 1, (uint)UShift + 2, (uint)UShift + 3)   // u3: gWork (#1384)
            : _perturbFx ??= BuildBandProgram(GpuGroupShapes.SlotPerturbFp32, MandelbrotKernelSource.BuildPerturbFloatExp(_perturbPeriodicity), MandelbrotKernelSource.PerturbFxEntryPoint,
                0u, (uint)TShift, (uint)UShift, (uint)UShift + 1, (uint)UShift + 2, (uint)UShift + 3);

        var z = new float[refLen * zw];
        if (f2)
            for (int i = 0; i < refLen; i++)
            {
                (z[4 * i], z[4 * i + 2]) = GpuFloat2.Split(refZr[i]);
                (z[4 * i + 1], z[4 * i + 3]) = GpuFloat2.Split(refZi[i]);
            }
        else
            for (int i = 0; i < refLen; i++) { z[2 * i] = (float)refZr[i]; z[2 * i + 1] = (float)refZi[i]; }
        fixed (float* pz = z) WriteBytes(_fxRefZ, pz, z.Length * sizeof(float));

        bool wave = GpuWavefront.UsePerturb;   // #1384
        LastFrameWavefront = wave;
        var blob = new PerturbFxParamsBlob
        {
            ScaleM = m, ScaleE = e, OffX0 = (float)offsetX0, OffY0 = (float)offsetY0,
            Width = width, Height = height, MaxIter = maxIter, RefLen = refLen,
            EscapeR2 = (float)escapeRadius2, Wave = wave ? 1 : 0,
        };
        if (f2)
        {
            (blob.ScaleM, blob.ScaleML) = GpuFloat2.Split(Math.ScaleB(scale, -e));
            (blob.OffX0, blob.OffX0L) = GpuFloat2.Split(offsetX0);
            (blob.OffY0, blob.OffY0L) = GpuFloat2.Split(offsetY0);
        }
        _dispatchMask = ActiveMask(width, height);   // #1394
        DispatchBands(prog, width, height, maxIter, (f32 ? " (scaled fp32" : " (float-exp") + (f2 ? "x2)" : ")"), sizeof(PerturbFxParamsBlob),
            (rowBase, rows, band, dst) => { var b = blob; b.RowBase = rowBase; b.BandRows = rows; b.Band = band; *(PerturbFxParamsBlob*)dst = b; },
            stackalloc Buffer[] { _fxRefZ.Buffer, _buf[2].Buffer, _buf[3].Buffer, _buf[4].Buffer, BandWork(BandCount(width, height, maxIter, prog.Shape)) },
            stackalloc uint[] { (uint)TShift, (uint)UShift, (uint)UShift + 1, (uint)UShift + 2, (uint)UShift + 3 },
            wave,
            PerturbOuts(n));

        ReadPerturbOutputs(n, t0, iterDst, smoothDst, finalZrDst, finalZiDst, finalDrDst, finalDiDst, ActiveMask(width, height));
    }

    /// <summary>#1334 — test hook (per thread): wait for the queue to go idle after
    /// every band, as before #1334. FF_VULKAN_SERIAL_BANDS=1 does the same for the
    /// process.</summary>
    [ThreadStatic] public static bool ForceSerialBands;
    private static readonly bool s_serialBandsEnv = Environment.GetEnvironmentVariable("FF_VULKAN_SERIAL_BANDS") == "1";
    private static bool SerialBands => ForceSerialBands || s_serialBandsEnv;

    /// <summary>Writes the params blob of the band starting at <c>rowBase</c> to <c>dst</c>.</summary>
    private delegate void BandParams(int rowBase, int rows, int band, byte* dst);

    // #1340 — the wavefront schedule's per-band pixel counters (u3 → binding 203 of
    // CSPerturb / CSPerturbSA), device-local, zeroed by a fill before band 0.
    private Allocated _bandWork;

    private static int BandCount(int width, int height, int maxIter, GpuGroupShape shape)
    {
        int rows = MandelbrotKernelSource.PerturbBandRows(width, height, maxIter, shape.Y);
        return (height + rows - 1) / rows;
    }

    private Buffer BandWork(int bands)
    {
        ulong bytes = (ulong)Math.Max(4, bands) * sizeof(uint);
        if (_bandWork.Buffer.Handle == 0 || _bandWork.Size < bytes)
        {
            FreeBuffer(ref _bandWork);
            _bandWork = AllocDeviceLocal(bytes, BufferUsageFlags.StorageBufferBit);
        }
        return _bandWork.Buffer;
    }

    // #1334 — the banded programs' UBO: one slice per band, bound by dynamic offset.
    private Allocated _bandUbo;

    /// <summary>Run <paramref name="prog"/> (a <see cref="BuildBandProgram"/>) over the
    /// frame in TDR row bands, one submit each, with the first-band too-slow abort,
    /// then copy <paramref name="outs"/> back. Binding 0 is the UBO; the SSBOs follow
    /// at <paramref name="ssboBindings"/>.
    ///
    /// #1334 — the bands don't wait for each other. Every band's params are written
    /// up front, each into its own UBO slice, so no band has to finish reading the UBO
    /// before the next one's params can go in. Only band 0 is waited on: its wall time
    /// feeds the too-slow abort, and an abort must not leave the rest of a slow frame
    /// queued. Bands 1.. queue back to back, the last one also records the readback,
    /// and the frame ends in one wait. Submission order alone keeps this correct: band
    /// 0's upload barrier (FlushPending) and the last band's readback barrier cover
    /// every command submitted after / before them, and the bands write disjoint rows.</summary>
    private void DispatchBands(Program prog, int width, int height, int maxIter, string label,
        int blobBytes, BandParams writeParams, ReadOnlySpan<Buffer> ssbos, ReadOnlySpan<uint> ssboBindings,
        params ReadOnlySpan<ReadbackSpan> outs)
        => DispatchBands(prog, width, height, maxIter, label, blobBytes, writeParams, ssbos, ssboBindings, false, outs);

    /// <summary><paramref name="wave"/> (#1340): the program's gWork (binding 203, the
    /// <see cref="BandCount"/>-long <see cref="BandWork"/> buffer, which the caller
    /// passes in <paramref name="ssbos"/>) is zeroed first, and each band dispatches
    /// <see cref="GpuWavefront.PerturbGroups"/> groups in a 1D grid.</summary>
    private void DispatchBands(Program prog, int width, int height, int maxIter, string label,
        int blobBytes, BandParams writeParams, ReadOnlySpan<Buffer> ssbos, ReadOnlySpan<uint> ssboBindings,
        bool wave, params ReadOnlySpan<ReadbackSpan> outs)
    {
        // #1394 — with a mask, a band's budget counts only its marked pixels (never more
        // bands than without one, so BandWork's BandCount sizing still holds).
        var dispatchMask = _dispatchMask;
        _dispatchMask = null;   // consumed: a later dispatch never sees a stale mask
        var bands = MandelbrotKernelSource.PerturbBands(width, height, maxIter, prog.Shape.Y, dispatchMask?.Words);
        int bandCount = bands.Length;
        if (wave) ZeroDevice(_bandWork);   // the counters (BandWork sized them to bandCount)
        ulong align = _ctx.MinUniformBufferOffsetAlignment;
        ulong stride = ((ulong)blobBytes + align - 1) / align * align;
        ulong uboBytes = stride * (ulong)bandCount;
        if (_bandUbo.Buffer.Handle == 0 || _bandUbo.Size < uboBytes)
        {
            FreeBuffer(ref _bandUbo);
            _bandUbo = AllocBuffer(uboBytes, BufferUsageFlags.UniformBufferBit);   // host: written in place
        }
        void* mapped;
        Check(_vk.MapMemory(_device, _bandUbo.HostMemory, 0, uboBytes, 0, &mapped), "vkMapMemory");
        for (int band = 0; band < bandCount; band++)
            writeParams(bands[band].RowBase, bands[band].Rows, band, (byte*)mapped + (ulong)band * stride);
        _vk.UnmapMemory(_device, _bandUbo.HostMemory);

        // #1394 — the mask (or a zero header) after the caller's SSBOs.
        bool hasMask = prog.Has(MaskBinding);
        int nb = ssbos.Length + 1 + (hasMask ? 1 : 0);
        Buffer maskBuffer = hasMask ? MaskBuffer(dispatchMask) : default;
        DescriptorPool pool = default;
        var cmds = new CommandBuffer[bandCount];
        bool idle = true;   // nothing submitted since the last wait
        try
        {
            var poolSizes = stackalloc DescriptorPoolSize[2]
            {
                new DescriptorPoolSize { Type = DescriptorType.UniformBufferDynamic, DescriptorCount = 1 },
                new DescriptorPoolSize { Type = DescriptorType.StorageBuffer, DescriptorCount = (uint)(nb - 1) },
            };
            var dpci = new DescriptorPoolCreateInfo
            {
                SType = StructureType.DescriptorPoolCreateInfo,
                MaxSets = 1, PoolSizeCount = 2, PPoolSizes = poolSizes,
            };
            Check(_vk.CreateDescriptorPool(_device, in dpci, null, out pool), "vkCreateDescriptorPool");
            var dslLocal = prog.Dsl;
            var dsai = new DescriptorSetAllocateInfo
            {
                SType = StructureType.DescriptorSetAllocateInfo,
                DescriptorPool = pool, DescriptorSetCount = 1, PSetLayouts = &dslLocal,
            };
            Check(_vk.AllocateDescriptorSets(_device, in dsai, out DescriptorSet set), "vkAllocateDescriptorSets");
            var infos = stackalloc DescriptorBufferInfo[nb];
            var writes = stackalloc WriteDescriptorSet[nb];
            for (int i = 0; i < nb; i++)
            {
                bool maskSlot = hasMask && i == nb - 1;
                infos[i] = i == 0
                    ? new DescriptorBufferInfo { Buffer = _bandUbo.Buffer, Offset = 0, Range = (ulong)blobBytes }
                    : new DescriptorBufferInfo { Buffer = maskSlot ? maskBuffer : ssbos[i - 1], Offset = 0, Range = Vk.WholeSize };
                writes[i] = new WriteDescriptorSet
                {
                    SType = StructureType.WriteDescriptorSet,
                    DstSet = set, DstBinding = i == 0 ? 0u : maskSlot ? (uint)MaskBinding : ssboBindings[i - 1], DescriptorCount = 1,
                    DescriptorType = i == 0 ? DescriptorType.UniformBufferDynamic : DescriptorType.StorageBuffer,
                    PBufferInfo = &infos[i],
                };
            }
            _vk.UpdateDescriptorSets(_device, (uint)nb, writes, 0, null);

            var cbai = new CommandBufferAllocateInfo
            {
                SType = StructureType.CommandBufferAllocateInfo,
                CommandPool = _cmdPool, Level = CommandBufferLevel.Primary, CommandBufferCount = (uint)bandCount,
            };
            fixed (CommandBuffer* pc = cmds) Check(_vk.AllocateCommandBuffers(_device, in cbai, pc), "vkAllocateCommandBuffers");

            bool guard = bandCount > 1 && MandelbrotKernelSource.PerturbBudgetMs > 0;
            // #2012 — the guard times bands 0 and 1 (where one follows), not band 0 alone.
            int timed = guard ? MandelbrotKernelSource.PerturbTimedBands(bandCount) : 0;
            long tStart = 0;
            double band0Ms = 0, band1Ms = 0;
            bool serial = SerialBands;
            for (int band = 0; band < bandCount; band++)
            {
                var (rowBase, rows) = bands[band];
                bool last = band == bandCount - 1;
                var cmd = cmds[band];
                var begin = new CommandBufferBeginInfo
                {
                    SType = StructureType.CommandBufferBeginInfo, Flags = CommandBufferUsageFlags.OneTimeSubmitBit,
                };
                Check(_vk.BeginCommandBuffer(cmd, in begin), "vkBeginCommandBuffer");
                _timer.Begin(cmd);   // #1329
                FlushPending(cmd);   // #1228: the uploads land before band 0 (nothing left after it)
                _vk.CmdBindPipeline(cmd, PipelineBindPoint.Compute, prog.Pipeline);
                uint offset = (uint)((ulong)band * stride);
                _vk.CmdBindDescriptorSets(cmd, PipelineBindPoint.Compute, prog.Layout, 0, 1, &set, 1, &offset);
                if (wave) _vk.CmdDispatch(cmd, GpuWavefront.PerturbGroups((long)rows * width, prog.Shape.Threads), 1, 1);
                else _vk.CmdDispatch(cmd, prog.Shape.GroupsX(width), prog.Shape.GroupsY(rows), 1);
                _timer.Mark(cmd, GpuStage.Dispatch);
                if (last) RecordReadback(cmd, outs);
                Check(_vk.EndCommandBuffer(cmd), "vkEndCommandBuffer");
                var submit = new SubmitInfo { SType = StructureType.SubmitInfo, CommandBufferCount = 1, PCommandBuffers = &cmd };
                long tBand = Stopwatch.GetTimestamp();
                idle = false;
                Check(_vk.QueueSubmit(_ctx.ComputeQueue, 1, &submit, default), "vkQueueSubmit");
                if (band == 0) tStart = tBand;
                bool first = band < timed;
                if (!last && !first && !serial) continue;
                WaitQueue();
                idle = true;
                if (first)
                {
                    long now = Stopwatch.GetTimestamp();
                    double ms = (now - tBand) * 1000.0 / Stopwatch.Frequency;
                    double elapsed = (now - tStart) * 1000.0 / Stopwatch.Frequency;
                    if (band == 0) band0Ms = ms; else band1Ms = ms;
                    if (MandelbrotKernelSource.PerturbTooSlowAfter(band, band0Ms, band1Ms, elapsed, bandCount))
                        throw new TimeoutException(MandelbrotKernelSource.PerturbTooSlowMessage(band0Ms, band1Ms, timed, bandCount, label));
                }
            }
        }
        finally
        {
            // Never free a command buffer the GPU may still be running.
            if (!idle) _vk.QueueWaitIdle(_ctx.ComputeQueue);
            if (cmds[0].Handle != 0)
                fixed (CommandBuffer* pc = cmds) _vk.FreeCommandBuffers(_device, _cmdPool, (uint)bandCount, pc);
            if (pool.Handle != 0) _vk.DestroyDescriptorPool(_device, pool, null);
        }
    }

    // ── #838 / G4.7 Buddhabrot sample pass ───────────────────────────────────────

    // 64 bytes: 11 ints, 3 floats, 1 int, 1 float — the HLSL BuddhaParams cbuffer byte-for-byte.
    [StructLayout(LayoutKind.Sequential)]
    private struct BuddhaParamsBlob
    {
        public int Width, Height, MaxOrbit, InSet, Low, Mid, Hd;
        public uint Seed, Batch, ThreadBase, ThreadCount;
        public float Scale, MidX, MidY;
        public int MinIter;      // #1218
        public float Pad1;
    }

    private Program? _buddha;
    private Allocated _buddhaParams, _buddhaHits;

    public bool SupportsBuddhabrot => true;

    /// <summary>#838 / G4.7 — one Buddhabrot uniform sample batch (BuddhaKernelSource):
    /// the device histogram is cleared, the samples run in adaptive TDR-sized
    /// dispatches (one submit each, BuddhaKernelSource.Plan), and the three bands are
    /// added into the caller's arrays.</summary>
    public void RunBuddhaBatch(in GpuBuddhaBatch b, uint[] hitsR, uint[] hitsG, uint[] hitsB)
    {
        using var sync = Sync();   // #1332 — ReadDeferred may run on another thread
        if (_disposed) throw new ObjectDisposedException(nameof(VulkanComputeKernel));
        int n = b.Width * b.Height;
        if (n <= 0 || b.Samples <= 0) return;
        if (hitsR.Length < n || hitsG.Length < n || hitsB.Length < n)
            throw new ArgumentException("hit arrays shorter than width * height");

        EnsureOutputPlacement();   // #2294 (may measure: before this frame starts)
        long t0 = Stopwatch.GetTimestamp();
        BeginFrameTiming();   // #1329
        _buddha ??= BuildProgram(BuddhaKernelSource.Build(), BuddhaKernelSource.EntryPoint, 0u, (uint)UShift);
        if (_buddhaParams.Buffer.Handle == 0) _buddhaParams = AllocBuffer(64, BufferUsageFlags.UniformBufferBit);
        ulong hitBytes = (ulong)n * 3 * sizeof(uint);
        if (_buddhaHits.Buffer.Handle == 0 || _buddhaHits.Size < hitBytes)
        {
            FreeBuffer(ref _buddhaHits);
            _buddhaHits = AllocBuffer(hitBytes, BufferUsageFlags.StorageBufferBit, Residency.Output);
        }
        ZeroBuffer(_buddhaHits);

        var blob = new BuddhaParamsBlob
        {
            Width = b.Width, Height = b.Height, MaxOrbit = b.MaxOrbit, InSet = b.InSet ? 1 : 0,
            Low = b.Low, Mid = b.Mid, Hd = b.HighDefinition ? 1 : 0,
            Seed = b.Seed, Batch = (uint)b.Batch, ThreadCount = (uint)b.Samples,
            Scale = (float)b.Scale, MidX = (float)b.MidX, MidY = (float)b.MidY,
            MinIter = b.MinIter,
        };

        DescriptorPool pool = default;
        try
        {
            var poolSizes = stackalloc DescriptorPoolSize[2]
            {
                new DescriptorPoolSize { Type = DescriptorType.UniformBuffer, DescriptorCount = 1 },
                new DescriptorPoolSize { Type = DescriptorType.StorageBuffer, DescriptorCount = 1 },
            };
            var dpci = new DescriptorPoolCreateInfo
            {
                SType = StructureType.DescriptorPoolCreateInfo,
                MaxSets = 1, PoolSizeCount = 2, PPoolSizes = poolSizes,
            };
            Check(_vk.CreateDescriptorPool(_device, in dpci, null, out pool), "vkCreateDescriptorPool");
            var dslLocal = _buddha.Dsl;
            var dsai = new DescriptorSetAllocateInfo
            {
                SType = StructureType.DescriptorSetAllocateInfo,
                DescriptorPool = pool, DescriptorSetCount = 1, PSetLayouts = &dslLocal,
            };
            Check(_vk.AllocateDescriptorSets(_device, in dsai, out DescriptorSet set), "vkAllocateDescriptorSets");
            var infos = stackalloc DescriptorBufferInfo[2]
            {
                new DescriptorBufferInfo { Buffer = _buddhaParams.Buffer, Offset = 0, Range = Vk.WholeSize },
                new DescriptorBufferInfo { Buffer = _buddhaHits.Buffer, Offset = 0, Range = Vk.WholeSize },
            };
            var writes = stackalloc WriteDescriptorSet[2]
            {
                new WriteDescriptorSet
                {
                    SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = 0, DescriptorCount = 1,
                    DescriptorType = DescriptorType.UniformBuffer, PBufferInfo = &infos[0],
                },
                new WriteDescriptorSet
                {
                    SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = (uint)UShift, DescriptorCount = 1,
                    DescriptorType = DescriptorType.StorageBuffer, PBufferInfo = &infos[1],
                },
            };
            _vk.UpdateDescriptorSets(_device, 2, writes, 0, null);

            var cbai = new CommandBufferAllocateInfo
            {
                SType = StructureType.CommandBufferAllocateInfo,
                CommandPool = _cmdPool, Level = CommandBufferLevel.Primary, CommandBufferCount = 1,
            };
            BuddhaKernelSource.Plan(b.Samples, b.MaxOrbit, (baseT, count) =>
            {
                long tChunk = Stopwatch.GetTimestamp();
                var blobLocal = blob;
                blobLocal.ThreadBase = (uint)baseT;
                WriteBytes(_buddhaParams, &blobLocal, sizeof(BuddhaParamsBlob));
                var setForCmd = set;
                Check(_vk.AllocateCommandBuffers(_device, in cbai, out CommandBuffer cmd), "vkAllocateCommandBuffers");
                try
                {
                    var begin = new CommandBufferBeginInfo
                    {
                        SType = StructureType.CommandBufferBeginInfo, Flags = CommandBufferUsageFlags.OneTimeSubmitBit,
                    };
                    Check(_vk.BeginCommandBuffer(cmd, in begin), "vkBeginCommandBuffer");
                    _timer.Begin(cmd);   // #1329
                    FlushPending(cmd);   // #1228: the histogram clear lands before the first chunk
                    _vk.CmdBindPipeline(cmd, PipelineBindPoint.Compute, _buddha.Pipeline);
                    _vk.CmdBindDescriptorSets(cmd, PipelineBindPoint.Compute, _buddha.Layout, 0, 1, &setForCmd, 0, null);
                    _vk.CmdDispatch(cmd, (uint)((count + BuddhaKernelSource.GroupSize - 1) / BuddhaKernelSource.GroupSize), 1, 1);
                    _timer.Mark(cmd, GpuStage.Dispatch);
                    Check(_vk.EndCommandBuffer(cmd), "vkEndCommandBuffer");
                    var submit = new SubmitInfo { SType = StructureType.SubmitInfo, CommandBufferCount = 1, PCommandBuffers = &cmd };
                    Check(_vk.QueueSubmit(_ctx.ComputeQueue, 1, &submit, default), "vkQueueSubmit");
                    // One packet per dispatch (TDR); the UBO is rewritten for the next.
                    WaitQueue();
                }
                finally { _vk.FreeCommandBuffers(_device, _cmdPool, 1, in cmd); }
                return (Stopwatch.GetTimestamp() - tChunk) * 1000.0 / Stopwatch.Frequency;
            });
        }
        finally
        {
            if (pool.Handle != 0) _vk.DestroyDescriptorPool(_device, pool, null);
        }

        SubmitReadback(Out(_buddhaHits, (long)hitBytes));
        long tDispatch = Stopwatch.GetTimestamp();
        void* mapped;
        Check(_vk.MapMemory(_device, _buddhaHits.HostMemory, 0, hitBytes, 0, &mapped), "vkMapMemory");
        var src = (uint*)mapped;
        for (int i = 0; i < n; i++)
        {
            hitsR[i] += src[i];
            hitsG[i] += src[n + i];
            hitsB[i] += src[2 * n + i];
        }
        _vk.UnmapMemory(_device, _buddhaHits.HostMemory);
        long tEnd = Stopwatch.GetTimestamp();
        EndFrameTiming();   // #1329
        double freq = Stopwatch.Frequency;
        LastDispatchMs = (tDispatch - t0) * 1000.0 / freq;
        LastReadbackMs = (tEnd - tDispatch) * 1000.0 / freq;
    }

    // #607 / G4.6 — orbit perturbation programs (one per mask) + the gOrbit output.
    private readonly Dictionary<int, Program> _perturbOrbit = new();
    private Allocated _orbitOut;

    /// <summary>Upload the reference orbit and run CSPerturb over the frame in TDR
    /// row bands (<see cref="DispatchBands"/>), then read <paramref name="outs"/> back.
    /// (#1384: the orbit variant, with its own 80-byte params, dispatches in
    /// <see cref="RunPerturbOrbit"/>.)</summary>
    private void DispatchPerturbPlain(Program prog, PerturbParamsBlob blob, int width, int height, int maxIter,
        double[] refZr, double[] refZi, int refLen, string label,
        params ReadOnlySpan<ReadbackSpan> outs)
    {
        fixed (double* pr = refZr) WriteBytes(_refZrBuf, pr, refLen * sizeof(double));
        fixed (double* pi = refZi) WriteBytes(_refZiBuf, pi, refLen * sizeof(double));

        // Binding order matches BuildBandProgram's bindingNums: b0=params (the band UBO),
        //   t0=refZr(100), t1=refZi(101), u0=iter(200), u1=smooth(201), u2=finalZD(202),
        //   u3(203) = gWork (CSPerturb, #1340).
        bool wave = GpuWavefront.UsePerturb;   // #1340
        LastFrameWavefront = wave;
        Buffer u3 = BandWork(BandCount(width, height, maxIter, prog.Shape));
        Span<Buffer> ssbos = stackalloc Buffer[6]
        {
            _refZrBuf.Buffer, _refZiBuf.Buffer,
            _buf[2].Buffer, _buf[3].Buffer, _buf[4].Buffer, u3,
        };
        Span<uint> bindNums = stackalloc uint[6] { (uint)TShift, (uint)TShift + 1, (uint)UShift, (uint)UShift + 1, (uint)UShift + 2, (uint)UShift + 3 };
        DispatchBands(prog, width, height, maxIter, label, sizeof(PerturbParamsBlob),
            (rowBase, rows, band, dst) =>
            {
                var b = blob;
                b.RowBase = rowBase;
                // #1340: CSPerturb's gWave / gBandRows / gBand.
                b.Pad0 = wave ? 1 : 0; b.Pad1 = rows; b.Pad2 = band;
                *(PerturbParamsBlob*)dst = b;
            },
            ssbos, bindNums, wave, outs);
    }

    /// <summary>#88 / G4.5 — the SA kernel runs wherever the plain double one does.</summary>
    public bool SupportsPerturbationSA => SupportsPerturbation;

    /// <summary>#88 SA spike — deep-zoom perturbation with a Series-Approximation
    /// prelude. Same rebased δ loop as <see cref="RunPerturb"/>, but each pixel
    /// first analytically skips to iteration k via the uploaded SA coefficients
    /// (A/B/C/D, length refLen+1). Correctness is speed-independent; validates on
    /// weak-FP64 hardware. Perf sign-off is deferred to strong-FP64 HW. G4.5 —
    /// carries the same first-band too-slow abort as <see cref="RunPerturb"/>.</summary>
    public void RunPerturbSA(
        int width, int height,
        double scale, int maxIter, double escapeRadius2,
        double offsetX0, double offsetY0,
        double[] refZr, double[] refZi, int refLen,
        double saTolerance, int safeMax,
        double[] aR, double[] aI, double[] bR, double[] bI,
        double[] cR, double[] cI, double[] dR, double[] dI,
        int[] iterDst, float[] smoothDst,
        float[] finalZrDst, float[] finalZiDst,
        float[] finalDrDst, float[] finalDiDst,
        double[]? blaCoeffs = null, int blaLevels = 0)
    {
        using var sync = Sync();   // #1332 — ReadDeferred may run on another thread
        if (_disposed) throw new ObjectDisposedException(nameof(VulkanComputeKernel));
        if (!_ctx.SupportsFloat64)
            throw new NotSupportedException("Vulkan device has no shaderFloat64 — cannot run the SA perturbation kernel.");
        if (blaCoeffs == null || blaCoeffs.Length < 5) blaLevels = 0;   // #88 / G4.5b
        if (width <= 0 || height <= 0) return;
        if (refLen < 1) throw new ArgumentException("reference orbit is empty", nameof(refLen));

        int coeffLen = aR.Length;   // SA arrays are refLen+1 long
        if (coeffLen < refLen + 1)
            throw new ArgumentException("SA coefficient arrays shorter than refLen+1");

        EnsureShape(GpuGroupShapes.SlotPerturb);   // #1339
        long t0 = Stopwatch.GetTimestamp();
        BeginFrameTiming();   // #1329
        int n = width * height;
        EnsureBuffers(width, height, iterDst);
        EnsurePerturbBuffers(refLen);
        EnsurePerturbSaBuffers(coeffLen);
        EnsureBlaBuffer(blaLevels > 0 ? blaCoeffs!.Length : 5);
        EnsurePerturbPeriodicity();   // #1805
        _perturbSa ??= BuildBandProgram(GpuGroupShapes.SlotPerturb, MandelbrotKernelSource.BuildPerturbSA(_perturbPeriodicity), MandelbrotKernelSource.PerturbSaEntryPoint,
            0u, (uint)TShift, (uint)TShift + 1,
            (uint)TShift + 2, (uint)TShift + 3, (uint)TShift + 4, (uint)TShift + 5,
            (uint)TShift + 6, (uint)TShift + 7, (uint)TShift + 8, (uint)TShift + 9,
            (uint)TShift + 10,
            (uint)UShift, (uint)UShift + 1, (uint)UShift + 2, (uint)UShift + 3);   // u3: gWork (#1340)

        bool wave = GpuWavefront.UsePerturb;   // #1340
        LastFrameWavefront = wave;
        Buffer work = BandWork(BandCount(width, height, maxIter, _perturbSa.Shape));
        var blob = new PerturbSaParamsBlob
        {
            Width = width, Height = height, MaxIter = maxIter, RefLen = refLen,
            Scale = scale, EscapeR2 = escapeRadius2, OffX0 = offsetX0, OffY0 = offsetY0,
            SaTol = saTolerance, SafeMax = safeMax, RowBase = 0,
            BlaLevels = blaLevels,
        };
        fixed (double* pr = refZr) WriteBytes(_refZrBuf, pr, refLen * sizeof(double));
        fixed (double* pi = refZi) WriteBytes(_refZiBuf, pi, refLen * sizeof(double));
        fixed (double* p = aR) WriteBytes(_saAR, p, coeffLen * sizeof(double));
        fixed (double* p = aI) WriteBytes(_saAI, p, coeffLen * sizeof(double));
        fixed (double* p = bR) WriteBytes(_saBR, p, coeffLen * sizeof(double));
        fixed (double* p = bI) WriteBytes(_saBI, p, coeffLen * sizeof(double));
        fixed (double* p = cR) WriteBytes(_saCR, p, coeffLen * sizeof(double));
        fixed (double* p = cI) WriteBytes(_saCI, p, coeffLen * sizeof(double));
        fixed (double* p = dR) WriteBytes(_saDR, p, coeffLen * sizeof(double));
        fixed (double* p = dI) WriteBytes(_saDI, p, coeffLen * sizeof(double));
        if (blaLevels > 0)
            fixed (double* p = blaCoeffs) WriteBytes(_blaBuf, p, blaCoeffs!.Length * sizeof(double));

        // Binding order matches BuildBandProgram above: b0 (the band UBO), t0,t1, t2..t9, t10 (BLA), u0,u1,u2, u3 (gWork).
        _dispatchMask = ActiveMask(width, height);   // #1394
        DispatchBands(_perturbSa, width, height, maxIter, " (SA)", sizeof(PerturbSaParamsBlob),
            (rowBase, rows, band, dst) =>
            {
                var b = blob;
                b.RowBase = rowBase; b.Wave = wave ? 1 : 0; b.BandRows = rows; b.Band = band;   // #1340
                *(PerturbSaParamsBlob*)dst = b;
            },
            stackalloc Buffer[]
            {
                _refZrBuf.Buffer, _refZiBuf.Buffer,
                _saAR.Buffer, _saAI.Buffer, _saBR.Buffer, _saBI.Buffer,
                _saCR.Buffer, _saCI.Buffer, _saDR.Buffer, _saDI.Buffer,
                _blaBuf.Buffer,
                _buf[2].Buffer, _buf[3].Buffer, _buf[4].Buffer, work,
            },
            stackalloc uint[]
            {
                (uint)TShift, (uint)TShift + 1,
                (uint)TShift + 2, (uint)TShift + 3, (uint)TShift + 4, (uint)TShift + 5,
                (uint)TShift + 6, (uint)TShift + 7, (uint)TShift + 8, (uint)TShift + 9,
                (uint)TShift + 10,
                (uint)UShift, (uint)UShift + 1, (uint)UShift + 2, (uint)UShift + 3,
            },
            wave,
            PerturbOuts(n));

        ReadPerturbOutputs(n, t0, iterDst, smoothDst, finalZrDst, finalZiDst, finalDrDst, finalDiDst, ActiveMask(width, height));
    }

    // ── #1630 (epic #1623, S7) — the LA stage perturbation kernel ─────────────────

    public bool SupportsPerturbationLa => SupportsPerturbation;

    // 12 doubles then 12 ints: LaKernelSource's PerturbParams cbuffer, 144 bytes.
    [StructLayout(LayoutKind.Sequential, Size = 144)]
    private struct LaParamsBlob
    {
        public double Scale, EscapeR2, OffX0, OffY0, AtThrC, AtEsc2, AtRefCR, AtRefCI, AtCR, AtCI, AtInvZR, AtInvZI;
        public int Width, Height, MaxIter, RefLen, RowBase, Stages, AtLen, MaxLen, Wave, BandRows, Band, Periodicity;
    }

    private Allocated _laStepBuf, _laIntBuf;
    private int _laStepAlloc, _laIntAlloc;

    // ── #1664 — the LA stages on the float-exp kernel ────────────────────────────

    private Program? _perturbLaFx;
    private Allocated _laFxStepBuf;
    private Allocated _laFxRef, _laFxRefExp;   // #1887: the LA-fx kernel's reference; #1819: mantissas (two-float), exponents
    private int _laFxRefAlloc;
    private int _laFxStepAlloc;

    /// <summary>#1664 — needs no shaderFloat64.</summary>
    public bool SupportsPerturbationLaFloatExp => true;

    public void RunPerturbLaFloatExp(
        int width, int height,
        double scale, int maxIter, double escapeRadius2,
        double offsetX0, double offsetY0,
        double[] refZr, double[] refZi, int refLen,
        uint[] laStepsFx, uint[] laInts, int stages, GpuLaAt at,
        int[] iterDst, float[] smoothDst,
        float[] finalZrDst, float[] finalZiDst,
        float[] finalDrDst, float[] finalDiDst,
        int scaleExp2 = 0)   // #1882: scale · 2^scaleExp2
    {
        using var sync = Sync();
        if (_disposed) throw new ObjectDisposedException(nameof(VulkanComputeKernel));
        if (width <= 0 || height <= 0) return;
        if (refLen < 1) throw new ArgumentException("reference orbit is empty", nameof(refLen));
        if (refZr.Length < refLen || refZi.Length < refLen)
            throw new ArgumentException("reference-orbit arrays shorter than refLen");
        if (stages < 1 || laInts.Length < 2 * stages || laStepsFx.Length < LaKernelSource.StepWordsFloatExp)
            throw new ArgumentException("empty LA table");
        var blob = GpuLaFxParams.Make(width, height, scale, maxIter, escapeRadius2, offsetX0, offsetY0, refLen, stages, at, scaleExp2);
        blob.MaxLen = GpuLaInts.MaxLen(laInts, stages);
        blob.Periodicity = GpuPeriodicity.Mode;   // #1809

        EnsureShape(GpuGroupShapes.SlotPerturbFp32);
        long t0 = Stopwatch.GetTimestamp();
        BeginFrameTiming();
        int n = width * height;
        EnsureBuffers(width, height, iterDst);
        // #1887 — the reference with an exponent per entry (its own buffers: the plain fp32
        // kernels keep the float ones). #1819 — two-float mantissas.
        var (refM, refE) = LaKernelSource.PackRefFloatExp(refZr, refZi, refLen);
        if (_laFxRef.Buffer.Handle == 0 || _laFxRefAlloc < refLen)
        {
            FreeBuffer(ref _laFxRef);
            FreeBuffer(ref _laFxRefExp);
            _laFxRef = AllocBuffer((ulong)refM.Length * sizeof(uint), BufferUsageFlags.StorageBufferBit, Residency.Upload);
            _laFxRefExp = AllocBuffer((ulong)refE.Length * sizeof(uint), BufferUsageFlags.StorageBufferBit, Residency.Upload);
            _laFxRefAlloc = refLen;
        }
        if (_laFxStepBuf.Buffer.Handle == 0 || _laFxStepAlloc < laStepsFx.Length)
        {
            FreeBuffer(ref _laFxStepBuf);
            _laFxStepBuf = AllocBuffer((ulong)(laStepsFx.Length * sizeof(uint)), BufferUsageFlags.StorageBufferBit, Residency.Upload);
            _laFxStepAlloc = laStepsFx.Length;
        }
        if (_laIntBuf.Buffer.Handle == 0 || _laIntAlloc < laInts.Length)
        {
            FreeBuffer(ref _laIntBuf);
            _laIntBuf = AllocBuffer((ulong)(laInts.Length * sizeof(uint)), BufferUsageFlags.StorageBufferBit, Residency.Upload);
            _laIntAlloc = laInts.Length;
        }
        _perturbLaFx ??= BuildBandProgram(GpuGroupShapes.SlotPerturbFp32, LaKernelSource.BuildFloatExp(), LaKernelSource.FloatExpEntryPoint,
            0u, (uint)TShift, (uint)TShift + 1, (uint)TShift + 2, (uint)TShift + 3,
            (uint)UShift, (uint)UShift + 1, (uint)UShift + 2, (uint)UShift + 3);

        fixed (uint* pr = refM) WriteBytes(_laFxRef, pr, refM.Length * sizeof(uint));
        fixed (uint* pe = refE) WriteBytes(_laFxRefExp, pe, refE.Length * sizeof(uint));
        fixed (uint* p = laStepsFx) WriteBytes(_laFxStepBuf, p, laStepsFx.Length * sizeof(uint));
        fixed (uint* p = laInts) WriteBytes(_laIntBuf, p, laInts.Length * sizeof(uint));

        bool wave = GpuWavefront.UsePerturb;
        LastFrameWavefront = wave;
        Buffer work = BandWork(BandCount(width, height, maxIter, _perturbLaFx.Shape));
        _dispatchMask = ActiveMask(width, height);   // #1394
        DispatchBands(_perturbLaFx, width, height, maxIter, " (LA, float-exp)", GpuLaFxParams.Bytes,
            (rowBase, rows, band, dst) =>
            {
                var b = blob;
                b.RowBase = rowBase; b.Wave = wave ? 1 : 0; b.BandRows = rows; b.Band = band;
                *(GpuLaFxParams*)dst = b;
            },
            stackalloc Buffer[]
            {
                _laFxRef.Buffer, _laFxRefExp.Buffer, _laFxStepBuf.Buffer, _laIntBuf.Buffer,
                _buf[2].Buffer, _buf[3].Buffer, _buf[4].Buffer, work,
            },
            stackalloc uint[]
            {
                (uint)TShift, (uint)TShift + 1, (uint)TShift + 2, (uint)TShift + 3,
                (uint)UShift, (uint)UShift + 1, (uint)UShift + 2, (uint)UShift + 3,
            },
            wave,
            PerturbOuts(n));

        ReadPerturbOutputs(n, t0, iterDst, smoothDst, finalZrDst, finalZiDst, finalDrDst, finalDiDst, ActiveMask(width, height));
    }

    public void RunPerturbLa(
        int width, int height,
        double scale, int maxIter, double escapeRadius2,
        double offsetX0, double offsetY0,
        double[] refZr, double[] refZi, int refLen,
        double[] laSteps, uint[] laInts, int stages, GpuLaAt at,
        int[] iterDst, float[] smoothDst,
        float[] finalZrDst, float[] finalZiDst,
        float[] finalDrDst, float[] finalDiDst)
    {
        using var sync = Sync();
        if (_disposed) throw new ObjectDisposedException(nameof(VulkanComputeKernel));
        if (!_ctx.SupportsFloat64)
            throw new NotSupportedException("Vulkan device has no shaderFloat64 — cannot run the LA perturbation kernel.");
        if (width <= 0 || height <= 0) return;
        if (refLen < 1) throw new ArgumentException("reference orbit is empty", nameof(refLen));
        if (stages < 1 || laInts.Length < 2 * stages || laSteps.Length < 8) throw new ArgumentException("empty LA table");

        EnsureShape(GpuGroupShapes.SlotPerturb);
        long t0 = Stopwatch.GetTimestamp();
        BeginFrameTiming();
        int n = width * height;
        EnsureBuffers(width, height, iterDst);
        EnsurePerturbBuffers(refLen);
        if (_laStepBuf.Buffer.Handle == 0 || _laStepAlloc < laSteps.Length)
        {
            FreeBuffer(ref _laStepBuf);
            _laStepBuf = AllocBuffer((ulong)(laSteps.Length * sizeof(double)), BufferUsageFlags.StorageBufferBit, Residency.Upload);
            _laStepAlloc = laSteps.Length;
        }
        if (_laIntBuf.Buffer.Handle == 0 || _laIntAlloc < laInts.Length)
        {
            FreeBuffer(ref _laIntBuf);
            _laIntBuf = AllocBuffer((ulong)(laInts.Length * sizeof(uint)), BufferUsageFlags.StorageBufferBit, Residency.Upload);
            _laIntAlloc = laInts.Length;
        }
        _perturbLa ??= BuildBandProgram(GpuGroupShapes.SlotPerturb, LaKernelSource.Build(), LaKernelSource.EntryPoint,
            0u, (uint)TShift, (uint)TShift + 1, (uint)TShift + 2, (uint)TShift + 3,
            (uint)UShift, (uint)UShift + 1, (uint)UShift + 2, (uint)UShift + 3);

        bool wave = GpuWavefront.UsePerturb;
        LastFrameWavefront = wave;
        Buffer work = BandWork(BandCount(width, height, maxIter, _perturbLa.Shape));
        var blob = new LaParamsBlob
        {
            Scale = scale, EscapeR2 = escapeRadius2, OffX0 = offsetX0, OffY0 = offsetY0,
            AtThrC = at.ThrC, AtEsc2 = at.Esc2, AtRefCR = at.RefCRe, AtRefCI = at.RefCIm,
            AtCR = at.CRe, AtCI = at.CIm, AtInvZR = at.InvZRe, AtInvZI = at.InvZIm,
            Width = width, Height = height, MaxIter = maxIter, RefLen = refLen, RowBase = 0,
            Stages = stages, AtLen = at.Len, MaxLen = GpuLaInts.MaxLen(laInts, stages), Periodicity = GpuPeriodicity.Mode,
        };
        fixed (double* pr = refZr) WriteBytes(_refZrBuf, pr, refLen * sizeof(double));
        fixed (double* pi = refZi) WriteBytes(_refZiBuf, pi, refLen * sizeof(double));
        fixed (double* p = laSteps) WriteBytes(_laStepBuf, p, laSteps.Length * sizeof(double));
        fixed (uint* p = laInts) WriteBytes(_laIntBuf, p, laInts.Length * sizeof(uint));

        _dispatchMask = ActiveMask(width, height);   // #1394
        DispatchBands(_perturbLa, width, height, maxIter, " (LA)", sizeof(LaParamsBlob),
            (rowBase, rows, band, dst) =>
            {
                var b = blob;
                b.RowBase = rowBase; b.Wave = wave ? 1 : 0; b.BandRows = rows; b.Band = band;
                *(LaParamsBlob*)dst = b;
            },
            stackalloc Buffer[]
            {
                _refZrBuf.Buffer, _refZiBuf.Buffer, _laStepBuf.Buffer, _laIntBuf.Buffer,
                _buf[2].Buffer, _buf[3].Buffer, _buf[4].Buffer, work,
            },
            stackalloc uint[]
            {
                (uint)TShift, (uint)TShift + 1, (uint)TShift + 2, (uint)TShift + 3,
                (uint)UShift, (uint)UShift + 1, (uint)UShift + 2, (uint)UShift + 3,
            },
            wave,
            PerturbOuts(n));

        ReadPerturbOutputs(n, t0, iterDst, smoothDst, finalZrDst, finalZiDst, finalDrDst, finalDiDst, ActiveMask(width, height));
    }

    // #88 / G4.5b — the flattened BLA table (t10). Always bound; a 5-double
    // placeholder when the frame runs without BLA (gBlaLevels = 0).
    private Allocated _blaBuf;
    private int _blaAlloc;

    private void EnsureBlaBuffer(int doubles)
    {
        if (_blaBuf.Buffer.Handle != 0 && _blaAlloc >= doubles) return;
        FreeBuffer(ref _blaBuf);
        _blaBuf = AllocBuffer((ulong)(doubles * sizeof(double)), BufferUsageFlags.StorageBufferBit, Residency.Upload);
        _blaAlloc = doubles;
    }

    private void EnsurePerturbSaBuffers(int coeffLen)
    {
        if (_saAR.Buffer.Handle == 0 || _saAlloc < coeffLen)
        {
            FreeBuffer(ref _saAR); FreeBuffer(ref _saAI);
            FreeBuffer(ref _saBR); FreeBuffer(ref _saBI);
            FreeBuffer(ref _saCR); FreeBuffer(ref _saCI);
            FreeBuffer(ref _saDR); FreeBuffer(ref _saDI);
            ulong sz = (ulong)(coeffLen * sizeof(double));
            _saAR = AllocBuffer(sz, BufferUsageFlags.StorageBufferBit, Residency.Upload);
            _saAI = AllocBuffer(sz, BufferUsageFlags.StorageBufferBit, Residency.Upload);
            _saBR = AllocBuffer(sz, BufferUsageFlags.StorageBufferBit, Residency.Upload);
            _saBI = AllocBuffer(sz, BufferUsageFlags.StorageBufferBit, Residency.Upload);
            _saCR = AllocBuffer(sz, BufferUsageFlags.StorageBufferBit, Residency.Upload);
            _saCI = AllocBuffer(sz, BufferUsageFlags.StorageBufferBit, Residency.Upload);
            _saDR = AllocBuffer(sz, BufferUsageFlags.StorageBufferBit, Residency.Upload);
            _saDI = AllocBuffer(sz, BufferUsageFlags.StorageBufferBit, Residency.Upload);
            _saAlloc = coeffLen;
        }
    }

    private void EnsurePerturbBuffers(int refLen)
    {
        if (_refZrBuf.Buffer.Handle == 0 || _refAlloc < refLen)
        {
            FreeBuffer(ref _refZrBuf);
            FreeBuffer(ref _refZiBuf);
            ulong sz = (ulong)(refLen * sizeof(double));
            _refZrBuf = AllocBuffer(sz, BufferUsageFlags.StorageBufferBit, Residency.Upload);
            _refZiBuf = AllocBuffer(sz, BufferUsageFlags.StorageBufferBit, Residency.Upload);
            _refAlloc = refLen;
        }
    }

    // ── pipeline build ────────────────────────────────────────────────────────
    // Compile + stand up a compute program. bindingNums[0] is the UBO (b0); the
    // rest are SSBOs, in the order the caller's descriptor writes use. entry
    // selects the HLSL entry point (CSMain for base/colour, CSPerturb for the
    // perturbation variant).
    private Program BuildProgram(string hlsl, string entry, params uint[] bindingNums)
        => BuildProgram(hlsl, entry, false, bindingNums, GpuGroupShape.Default);

    /// <summary>#1339 — a 2D kernel in <paramref name="slot"/>'s current group shape.</summary>
    private Program BuildShapedProgram(string slot, string hlsl, string entry, params uint[] bindingNums)
        => BuildProgram(hlsl, entry, false, bindingNums, Shape(slot));

    /// <summary>#1334 — a banded program (<see cref="DispatchBands"/>): its UBO at
    /// binding 0 is UNIFORM_BUFFER_DYNAMIC, one slice per band. #1339: in
    /// <paramref name="slot"/>'s current group shape.</summary>
    private Program BuildBandProgram(string slot, string hlsl, string entry, params uint[] bindingNums)
        => BuildProgram(hlsl, entry, true, bindingNums, Shape(slot));

    private Program BuildProgram(string hlsl, string entry, bool dynamicUbo, uint[] bindingNums, GpuGroupShape shape)
    {
        if (shape != GpuGroupShape.Default) hlsl = shape.Apply(hlsl);   // #1339
        // #1394 — the kernels that fetch pixels declare the mask (t15).
        if (hlsl.Contains("gMask", StringComparison.Ordinal) && System.Array.IndexOf(bindingNums, (uint)MaskBinding) < 0)
            bindingNums = [.. bindingNums, (uint)MaskBinding];
        byte[] spirv = DxcCompiler.CompileToSpirv(
            hlsl, entry, "cs_6_0",
            "-fvk-b-shift", BShift.ToString(), "0",
            "-fvk-t-shift", TShift.ToString(), "0",
            "-fvk-u-shift", UShift.ToString(), "0");

        var prog = new Program { BindingCount = bindingNums.Length, Bindings = bindingNums, Shape = shape };
        fixed (byte* code = spirv)
        {
            var smci = new ShaderModuleCreateInfo
            {
                SType = StructureType.ShaderModuleCreateInfo,
                CodeSize = (nuint)spirv.Length, PCode = (uint*)code,
            };
            Check(_vk.CreateShaderModule(_device, in smci, null, out prog.Module), "vkCreateShaderModule");
        }

        var bindings = stackalloc DescriptorSetLayoutBinding[bindingNums.Length];
        for (int i = 0; i < bindingNums.Length; i++)
            bindings[i] = LayoutBinding(bindingNums[i],
                i > 0 ? DescriptorType.StorageBuffer
                : dynamicUbo ? DescriptorType.UniformBufferDynamic : DescriptorType.UniformBuffer);
        var dslci = new DescriptorSetLayoutCreateInfo
        {
            SType = StructureType.DescriptorSetLayoutCreateInfo,
            BindingCount = (uint)bindingNums.Length, PBindings = bindings,
        };
        Check(_vk.CreateDescriptorSetLayout(_device, in dslci, null, out prog.Dsl), "vkCreateDescriptorSetLayout");

        var dslLocal = prog.Dsl;
        var plci = new PipelineLayoutCreateInfo
        {
            SType = StructureType.PipelineLayoutCreateInfo,
            SetLayoutCount = 1, PSetLayouts = &dslLocal,
        };
        Check(_vk.CreatePipelineLayout(_device, in plci, null, out prog.Layout), "vkCreatePipelineLayout");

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
                    Module = prog.Module, PName = (byte*)entryPtr,
                },
                Layout = prog.Layout,
            };
            Pipeline created;
            long tPipe = System.Diagnostics.Stopwatch.GetTimestamp();
            Check(_vk.CreateComputePipelines(_device, _pipelineCache.Handle, 1, &cpci, null, &created), "vkCreateComputePipelines");
            PipelineCreateMs += System.Diagnostics.Stopwatch.GetElapsedTime(tPipe).TotalMilliseconds;   // #1341
            PipelinesCreated++;
            _pipelineCache.Save();   // #1341 — write-through: a process can end without disposing the kernel
            prog.Pipeline = created;
        }
        finally { SilkMarshal.Free(entryPtr); }

        return prog;
    }

    private void DestroyProgram(Program p)
    {
        if (p.Pipeline.Handle != 0) _vk.DestroyPipeline(_device, p.Pipeline, null);
        if (p.Layout.Handle != 0) _vk.DestroyPipelineLayout(_device, p.Layout, null);
        if (p.Dsl.Handle != 0) _vk.DestroyDescriptorSetLayout(_device, p.Dsl, null);
        if (p.Module.Handle != 0) _vk.DestroyShaderModule(_device, p.Module, null);
    }

    // ── buffers ───────────────────────────────────────────────────────────────
    private void EnsureBuffers(int width, int height, int[]? iterDst)
    {
        FlushDeferred(iterDst);   // #1332 — before anything reuses the output buffers
        if (_buf[2].Buffer.Handle != 0 && _allocW == width && _allocH == height) return;

        for (int i = 0; i < _buf.Length; i++) FreeBuffer(ref _buf[i]);

        int n = width * height;
        _buf[0] = AllocBuffer(96, BufferUsageFlags.UniformBufferBit);                       // params (#1481: 96 B; grown per band)
        _buf[1] = AllocBuffer((ulong)(Math.Max(height, 1) * sizeof(uint)), BufferUsageFlags.StorageBufferBit); // perRow
        _buf[2] = AllocBuffer((ulong)(n * sizeof(uint)),  BufferUsageFlags.StorageBufferBit, Residency.Output);  // iter
        _buf[3] = AllocBuffer((ulong)(n * sizeof(float)), BufferUsageFlags.StorageBufferBit, Residency.Output);  // smooth
        _buf[4] = AllocBuffer((ulong)(n * 4 * sizeof(float)), BufferUsageFlags.StorageBufferBit, Residency.Output); // finalZD
        _buf[5] = AllocBuffer((ulong)(n * sizeof(uint)),  BufferUsageFlags.StorageBufferBit, Residency.Output);  // color
        _buf[6] = AllocBuffer((ulong)(n * sizeof(float)), BufferUsageFlags.StorageBufferBit, Residency.Output);  // trap (#1173-J)
        _buf[7] = AllocDeviceLocal((ulong)(MandelbrotKernelSource.ShallowWorkSlots + 4) * sizeof(uint),
            BufferUsageFlags.StorageBufferBit | BufferUsageFlags.TransferSrcBit);                // work counter (#1340; #2296 step slots)
        _allocW = width; _allocH = height;
    }

    /// <summary>#1228 — allocate a buffer for <paramref name="residency"/> (VulkanBuffers.Alloc:
    /// staged in VRAM, or direct-mapped on unified memory or under HostOnly).</summary>
    private Allocated AllocBuffer(ulong size, BufferUsageFlags usage, Residency residency = Residency.Host)
        => _mem.Alloc(size, usage, residency);

    /// <summary>#1340 — a buffer only the GPU touches (the wavefront counter: its
    /// atomics must not cross the bus), zeroed with <see cref="ZeroDevice"/>. Host
    /// memory when the device has no device-local type for it, or under
    /// <see cref="VulkanBufferPlacement.HostOnly"/> (every buffer host-visible, #1228).</summary>
    private Allocated AllocDeviceLocal(ulong size, BufferUsageFlags usage)
        => _mem.Alloc(size, usage, Residency.Device);

    /// <summary>#1340 — zero an <see cref="AllocDeviceLocal"/> buffer with a fill at
    /// the start of the next command buffer (FlushPending).</summary>
    private void ZeroDevice(Allocated a) => _mem.QueueFill(a);

    private void FreeBuffer(ref Allocated a) => _mem.Free(ref a);

    /// <summary>Write <paramref name="bytes"/> into the buffer: straight into its
    /// memory, or (#1228) into the staging twin with a copy queued for the next
    /// command buffer.</summary>
    private void WriteBytes(Allocated a, void* src, int bytes) => _mem.Write(a, src, bytes);

    private void ZeroBuffer(Allocated a) => _mem.Zero(a);

    /// <summary>#1228 — record the queued staging copies and fills at the start of a
    /// command buffer, then make them visible to the compute shader.</summary>
    private void FlushPending(CommandBuffer cmd)
    {
        if (_mem.FlushPending(cmd)) _timer.Mark(cmd, GpuStage.Upload);   // #1329
    }

    // A readback request: the first Bytes of a buffer (default = none).
    private static ReadbackSpan Out(Allocated a, long bytes) => new(a, (ulong)bytes);

    /// <summary>#1228 — after the dispatch in <paramref name="cmd"/>: copy each staged
    /// output's first bytes to its host-cached staging twin and make them visible
    /// to the host. Direct-mapped outputs need nothing.</summary>
    private void RecordReadback(CommandBuffer cmd, params ReadOnlySpan<ReadbackSpan> outs)
    {
        if (_mem.RecordReadback(cmd, outs)) _timer.Mark(cmd, GpuStage.CopyOut);   // #1329
    }

    private static bool AnyStaged(ReadOnlySpan<ReadbackSpan> outs) => VulkanBuffers.AnyStaged(outs);

    /// <summary>#1228 — <see cref="RecordReadback"/> in its own submit, for the
    /// banded paths whose dispatches span several command buffers.</summary>
    private void SubmitReadback(params ReadOnlySpan<ReadbackSpan> outs)
    {
        if (!AnyStaged(outs)) return;
        var cbai = new CommandBufferAllocateInfo
        {
            SType = StructureType.CommandBufferAllocateInfo,
            CommandPool = _cmdPool, Level = CommandBufferLevel.Primary, CommandBufferCount = 1,
        };
        Check(_vk.AllocateCommandBuffers(_device, in cbai, out CommandBuffer cmd), "vkAllocateCommandBuffers");
        try
        {
            var begin = new CommandBufferBeginInfo
            {
                SType = StructureType.CommandBufferBeginInfo, Flags = CommandBufferUsageFlags.OneTimeSubmitBit,
            };
            Check(_vk.BeginCommandBuffer(cmd, in begin), "vkBeginCommandBuffer");
            _timer.Begin(cmd);   // #1329
            RecordReadback(cmd, outs);
            Check(_vk.EndCommandBuffer(cmd), "vkEndCommandBuffer");
            var submit = new SubmitInfo { SType = StructureType.SubmitInfo, CommandBufferCount = 1, PCommandBuffers = &cmd };
            Check(_vk.QueueSubmit(_ctx.ComputeQueue, 1, &submit, default), "vkQueueSubmit");
            WaitQueue();
        }
        finally { _vk.FreeCommandBuffers(_device, _cmdPool, 1, in cmd); }
    }

    // ── #1332: deferred readback ────────────────────────────────────────────
    //
    // RunDeferred leaves the host copy of iter / smooth / finalZD to ReadDeferred.
    // The next dispatch into the shared output buffers (EnsureBuffers) copies a
    // still-pending frame into its arrays first, or drops it when it targets those
    // same arrays. _sync orders ReadDeferred (any thread) against the dispatches.
    private readonly object _sync = new();
    private GpuAuxOutputs _defPending;
    private int[]? _defIter;
    private float[]? _defSmooth, _defZr, _defZi, _defDr, _defDi;
    private int _defN;
    private bool _defUncopied;   // #2028: the frame recorded no copy out of its pending outputs

    private readonly struct SyncScope : IDisposable
    {
        private readonly object _o;
        public SyncScope(object o) { _o = o; System.Threading.Monitor.Enter(o); }
        public void Dispose() => System.Threading.Monitor.Exit(_o);
    }

    private SyncScope Sync() => new(_sync);

    public bool SupportsDeferredReadback => true;

    public void ReadDeferred(int[] iterDst, GpuAuxOutputs outputs)
    {
        using var sync = Sync();
        if (_disposed || !ReferenceEquals(iterDst, _defIter)) return;
        var parts = outputs & _defPending;
        if (parts == GpuAuxOutputs.None) return;
        ReadPending(parts);
        _defPending &= ~parts;
        if (_defPending == GpuAuxOutputs.None) ClearDeferred();
    }

    public void DropDeferred(int[] iterDst)
    {
        using var sync = Sync();
        if (ReferenceEquals(iterDst, _defIter)) ClearDeferred();
    }

    private void ReadPending(GpuAuxOutputs parts)
    {
        if (_defUncopied)   // #2028
            SubmitReadback(
                (parts & GpuAuxOutputs.Iterations) != 0 ? Out(_buf[2], (long)_defN * sizeof(uint)) : default,
                (parts & GpuAuxOutputs.FinalZ) != 0 ? Out(_buf[4], (long)_defN * 4 * sizeof(float)) : default);
        ReadAux(parts, _defN, _defIter!, _defSmooth!, _defZr!, _defZi!, _defDr!, _defDi!);
    }

    private void FlushDeferred(int[]? nextIterDst)
    {
        if (_defPending == GpuAuxOutputs.None) return;
        if (!ReferenceEquals(nextIterDst, _defIter))
            ReadPending(_defPending);
        ClearDeferred();
    }

    private void ClearDeferred()
    {
        _defPending = GpuAuxOutputs.None;
        _defUncopied = false;
        _defIter = null;
        _defSmooth = _defZr = _defZi = _defDr = _defDi = null;
        _defN = 0;
    }

    // #1394 — with a mask, the reads copy only its marked pixels.
    private void ReadAux(GpuAuxOutputs parts, int n, int[] iterDst, float[] smoothDst,
        float[] finalZrDst, float[] finalZiDst, float[] finalDrDst, float[] finalDiDst, GpuPixelMask? mask = null)
    {
        if ((parts & GpuAuxOutputs.Iterations) != 0) ReadIter(_buf[2], iterDst, n, mask);
        if ((parts & GpuAuxOutputs.Smooth) != 0) ReadFloats(_buf[3], smoothDst, n, mask);
        if ((parts & GpuAuxOutputs.FinalZ) != 0) ReadFinalZD(_buf[4], finalZrDst, finalZiDst, finalDrDst, finalDiDst, n, mask);
    }

    private void ReadIter(Allocated a, int[] dst, int n, GpuPixelMask? mask = null)
    {
        void* mapped;
        Check(_vk.MapMemory(_device, a.HostMemory, 0, (ulong)(n * sizeof(uint)), 0, &mapped), "vkMapMemory");
        var src = (uint*)mapped;
        if (mask != null) mask.CopyMarked((int*)src, dst, n);
        else fixed (int* d = dst) System.Buffer.MemoryCopy(src, d, (long)n * sizeof(int), (long)n * sizeof(int));   // #2013: same bits
        _vk.UnmapMemory(_device, a.HostMemory);
    }

    private void ReadFloats(Allocated a, float[] dst, int n, GpuPixelMask? mask = null)
    {
        void* mapped;
        Check(_vk.MapMemory(_device, a.HostMemory, 0, (ulong)(n * sizeof(float)), 0, &mapped), "vkMapMemory");
        if (mask != null) mask.CopyMarked((float*)mapped, dst, n);
        else new Span<float>(mapped, n).CopyTo(dst.AsSpan(0, n));
        _vk.UnmapMemory(_device, a.HostMemory);
    }

    private void ReadUints(Allocated a, uint[] dst, int n, GpuPixelMask? mask = null)
    {
        void* mapped;
        Check(_vk.MapMemory(_device, a.HostMemory, 0, (ulong)(n * sizeof(uint)), 0, &mapped), "vkMapMemory");
        if (mask != null) mask.CopyMarked((uint*)mapped, dst, n);
        else new Span<uint>(mapped, n).CopyTo(dst.AsSpan(0, n));
        _vk.UnmapMemory(_device, a.HostMemory);
    }

    private void ReadFinalZD(Allocated a, float[] zr, float[] zi, float[] dr, float[] di, int n, GpuPixelMask? mask = null)
    {
        void* mapped;
        Check(_vk.MapMemory(_device, a.HostMemory, 0, (ulong)(n * 4 * sizeof(float)), 0, &mapped), "vkMapMemory");
        var src = (float*)mapped;
        if (mask != null) mask.ScatterMarkedFinalZD(src, zr, zi, dr, di, n);
        else
            fixed (float* pr = zr) fixed (float* pi = zi) fixed (float* pd = dr) fixed (float* pe = di)
                GpuReadback.ScatterFinalZD(src, pr, pi, pd, pe, n);   // #2013: in parallel
        _vk.UnmapMemory(_device, a.HostMemory);
    }

    private static DescriptorSetLayoutBinding LayoutBinding(uint binding, DescriptorType type) => new()
    {
        Binding = binding, DescriptorType = type, DescriptorCount = 1, StageFlags = ShaderStageFlags.ComputeBit,
    };

    private static void Check(Result r, string what)
    {
        if (r != Result.Success) throw new InvalidOperationException($"{what} failed: {r}");
    }

    public void Dispose()
    {
        using var sync = Sync();   // #1332
        if (_disposed) return;
        _disposed = true;
        ClearDeferred();
        try { if (_device.Handle != 0) _vk.DeviceWaitIdle(_device); } catch { }
        foreach (var p in _baseByKind.Values) DestroyProgram(p);
        _baseByKind.Clear();
        if (_perturb != null) { DestroyProgram(_perturb); _perturb = null; }
        if (_perturbSa != null) { DestroyProgram(_perturbSa); _perturbSa = null; }
        if (_perturbLa != null) { DestroyProgram(_perturbLa); _perturbLa = null; }   // #1630
        FreeBuffer(ref _laStepBuf); FreeBuffer(ref _laIntBuf);
        foreach (var p in _perturbOrbit.Values) DestroyProgram(p);   // #607
        if (_buddha != null) { DestroyProgram(_buddha); _buddha = null; }   // #838
        if (_perturbFx != null) { DestroyProgram(_perturbFx); _perturbFx = null; }   // #1331
        DropFloat2Programs();   // #2030
        if (_perturbLaFx != null) { DestroyProgram(_perturbLaFx); _perturbLaFx = null; }   // #1664
        FreeBuffer(ref _laFxStepBuf);
        foreach (var p in _shadeByPalette.Values) if (p != null) DestroyProgram(p);   // #2028
        _shadeByPalette.Clear();
        FreeBuffer(ref _shadeParams); FreeBuffer(ref _shadeStats);
        if (_perturbF32 != null) { DestroyProgram(_perturbF32); _perturbF32 = null; }
        FreeBuffer(ref _fxRefZ);
        FreeBuffer(ref _laFxRef);   // #1887
        FreeBuffer(ref _laFxRefExp);   // #1819
        _perturbOrbit.Clear();
        foreach (var p in _colorByIdKind.Values) DestroyProgram(p);
        _colorByIdKind.Clear();
        _colorBuilders.Clear();
        for (int i = 0; i < _buf.Length; i++) FreeBuffer(ref _buf[i]);
        FreeBuffer(ref _bandUbo);   // #1334
        FreeBuffer(ref _bandWork);  // #1340
        FreeBuffer(ref _stepRead);  // #2296
        FreeBuffer(ref _refZrBuf);
        FreeBuffer(ref _refZiBuf);
        FreeBuffer(ref _saAR); FreeBuffer(ref _saAI);
        FreeBuffer(ref _saBR); FreeBuffer(ref _saBI);
        FreeBuffer(ref _saCR); FreeBuffer(ref _saCI);
        FreeBuffer(ref _saDR); FreeBuffer(ref _saDI);
        FreeBuffer(ref _blaBuf);   // #88 / G4.5b
        FreeBuffer(ref _orbitOut); // #607
        FreeBuffer(ref _maskBuf);  // #1394
        FreeBuffer(ref _buddhaParams); FreeBuffer(ref _buddhaHits);   // #838
        if (_cmdPool.Handle != 0) { _vk.DestroyCommandPool(_device, _cmdPool, null); _cmdPool = default; }
        _pipelineCache.Dispose();   // #1341 — saves
        _timer.Dispose();   // #1329
        if (_ownsContext) { try { _ctx.Dispose(); } catch { } }
    }
}
