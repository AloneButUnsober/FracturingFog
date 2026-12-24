// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// MandelbrotGpuKernel.cs — T3.1 phase 1+2+4
//
// HLSL compute shader for the SP (double-precision) Mandelbrot escape-time
// inner loop. Writes back per-pixel buffers — iter, smooth, finalZD, and
// (T3.1 phase 4) packed BGRA color when a GPU palette is active.
//
// Two compiled shader variants kept:
//   • _csBaseByKind — iter + smooth + finalZD only (palette done on CPU).
//   • _csColor  — same plus emitted EvalPalette and a gColor UAV write.
//                 Compiled on demand and cached per-theme by PaletteId
//                 (IGpuHlslPalette opt-in).
//
// Phase 1 scope (matches Performance-DevelopmentPlan.md):
//   • SP path only (zoom < ~1e15). HP DD/QD stays CPU.
//
// Phase 2 (this revision):
//   • IColorMap impls that also implement IGpuHlslPalette ship a HLSL Map
//     body. SetPalette splices it into the compute shader and caches the
//     compiled CS by PaletteId. Run(... colorDst) fills colorDst direct
//     from the GPU, letting the calculator skip its CPU palette pass.
//
// Phase 4 (this revision):
//   • New RWStructuredBuffer<uint> gColor : register(u3) — packed BGRA
//     output. Allocated only when a palette is active. Calculator's
//     ColorBuffer is filled in-place via Map+memcpy from a staging buffer.
//   • No FP64 lanes assumed — HLSL `double` works on most consumer GPUs but
//     isn't accelerated. SP `float` lanes for the iteration math; CenterX/Y
//     are passed split into hi+lo floats so we can run a "doubledouble-lite"
//     centre at the cost of a small per-pixel overhead, lifting the FP32
//     zoom floor by ~6 decimal digits over plain float centres.
//
// Design choices:
//   • One thread per pixel (8×8 thread group). Simplest dispatch; GPU
//     occupancy plenty high at any non-trivial resolution.
//   • Iteration loop has an internal early-exit `if (mag2 >= bailout) break;`.
//     No bucket-dispatch yet for long shaders (TDR concern documented in plan
//     doc) — most consumer drivers tolerate ~2 s shaders, well above the
//     practical maxIter range Phase 1 targets.
//   • Output goes to StructuredBuffer<uint> + StructuredBuffer<float> over
//     RWTexture2D so the host can `Map` them straight into pinned CPU
//     IterationBuffer/SmoothBuffer without a per-frame texture copy.
//   • Staging buffers reused frame-to-frame; resized on Resize().
//
// Integration outline (not wired in this commit — see Phase 1.b):
//   • DirectXRenderer exposes its ID3D11Device + immediate context via a
//     new optional accessor (or a service-locator method) so the host can
//     hand it to this kernel.
//   • FractalRenderHost owns one MandelbrotGpuKernel instance per session.
//     A toggle (MandelbrotCalculator.UseGpuCompute) gates the dispatch.
//   • CalculateDoublePrecision branches: if UseGpuCompute && _gpuKernel
//     != null && !needsHighPrecision → kernel.Run(...); then palette pass
//     on CPU. Else current Parallel.ForEach path.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;

namespace FracturingFog.Rendering;

/// <summary>
/// Wraps a D3D11 compute shader that runs the SP Mandelbrot escape-time
/// inner loop on the GPU. Phase 1 leaves palette evaluation on CPU — caller
/// runs the existing IColorMap pass after Run() returns. Thread-affine: a
/// single immediate context, single-threaded use from the calc thread.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class MandelbrotGpuKernel : IGpuKernel, IShallowBandStats
{
    // ── HLSL builder ──────────────────────────────────────────────────────
    //
    // Per-pixel kernel: classic z² + c escape-time with a cheap whole-
    // cardioid/period-2 bulb early-out (same predicate the CPU SIMD path
    // uses) and a smooth-iter log-log writeback for palette continuity.
    //
    // Centre passed split: cxHi + cxLo, cyHi + cyLo. Reconstruction:
    //     cx = cxHi + (px - 0.5*W) * scale + cxLo
    // keeps a few extra digits past the FP32 mantissa relative to a single
    // float centre. Not full DD — just enough to lift the FP32 zoom floor.
    //
    // Two emit modes:
    //   • emitColor = false → base shader, writes iter/smooth/finalZD only.
    //   • emitColor = true  → also invokes EvalPalette(…) with the
    //     IGpuHlslPalette body spliced in + helpers prepended.
    //     gColor : register(u3) gets packed BGRA.
    //
    // The palette body assumes the canonical 15-input EvalPalette signature
    // (see GpuPaletteInputOrder in IGpuHlslPalette.cs) — the kernel composes
    // the function head/tail so the IGpuHlslPalette implementation only
    // ships the body.
    private static string BuildHlsl(string? paletteBody, string? paletteHelpers, bool emitColor)
    {
        // Both variants now come from the shared, dependency-free
        // MandelbrotKernelSource so the exact same HLSL feeds FXC (here) and DXC
        // (the V2 Vulkan colour probe). The gColor UAV + ordered-dither pack +
        // EvalPalette signature + branch splices live there; this class only
        // supplies the theme's IGpuHlslPalette body + helpers.
        return emitColor
            ? MandelbrotKernelSource.BuildColor(paletteHelpers, paletteBody)
            : MandelbrotKernelSource.BuildBase();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Params
    {
        public int Width;
        public int Height;
        public int MaxIter;
        public float Bailout2;
        public float CXHi, CXLo, CYHi, CYLo;
        public float ScaleHi, ScaleLo;
        public int UsePerRow;
        public int FractalKind;
        public float Param0;
        public float Param1;
        // F11b: GPU ordered-dither amp (0 = off). Was _pad0.
        public float DitherStrength;
        // #1173-I: domain warp (Strength 0 = off). 72 bytes; the cbuffer is 80.
        public float WarpStrength, WarpK, WarpHalfSpan;
        // #1340: the wavefront schedule (1) or one thread per pixel (0). 76 bytes.
        public int Wave;
        // #1481: this dispatch's TDR row band (gRowBase / gBandRows / gBand). 88 bytes;
        // the cbuffer is 96.
        public int RowBase, BandRows, Band;
    }

    // V6 (#82): deep-zoom perturbation params. Mirrors the HLSL PerturbParams
    // cbuffer (register b0) in MandelbrotKernelSource.BuildPerturb and the
    // Vulkan PerturbParamsBlob: 4 ints (16 B) then 4 doubles (32 B) = 48 B, a
    // multiple of 16 with no scalar straddling a 16-byte cbuffer row.
    [StructLayout(LayoutKind.Sequential)]
    private struct PerturbParams
    {
        public double Scale, EscapeR2, OffX0, OffY0;
        public int Width, Height, MaxIter, RefLen, RowBase;
        // #1340: CSPerturb's gWave / gBandRows / gBand.
        public int Pad0, Pad1, Pad2;
    }

    // #607 / #1384: the orbit kernel's cbuffer (BuildPerturbOrbit), 80 bytes: the
    // centre as floats where CSPerturb has gWave / gBandRows, then its own schedule.
    [StructLayout(LayoutKind.Sequential)]
    private struct PerturbOrbitParams
    {
        public double Scale, EscapeR2, OffX0, OffY0;
        public int Width, Height, MaxIter, RefLen, RowBase;
        public float CRe, CIm;
        public int Wave, BandRows, Band, Pad0, Pad1;
    }

    /// <summary>Phase 3 fractal selector. Matches the shader's
    /// <c>gFractalKind</c> switch order. Mandelbrot is the default; other
    /// kinds pass appropriate per-pixel <c>cIter</c> + <c>z_0</c> init.</summary>
    // FractalKind enum moved to FracturingFog.Rendering.IGpuKernel (top-level)
    // in Phase X.0 / Slice 0.1b so the interface boundary can name it without
    // referencing this D3D-bound class. Existing in-file references compile
    // unchanged because the enum is in the same namespace.

    private readonly ID3D11Device _device;
    private readonly ID3D11DeviceContext _ctx;
    // Shared D3D gate — same lock the FractalRenderHost takes around every
    // renderer.Render / renderer.UpdateTexture so kernel.Run never overlaps
    // the immediate-context's swap-chain present path. ID3D11DeviceContext
    // (immediate) is not thread-safe; the calc thread (which calls Run)
    // and the threadpool upload (which calls Render) must serialise.
    private readonly object _d3dGate;
    // Phase 4: shader cache. _csBaseByKind = no-color variant (palette on CPU).
    // _hlslByPaletteId[paletteId] = the theme's color-emitting source; compiled
    // per fractal kind into _csByPaletteKind. #1227: every variant is specialised
    // for the kind it runs (MandelbrotKernelSource.ForKind), compiled on first use.
    private readonly Dictionary<int, ID3D11ComputeShader> _csBaseByKind = new();
    private readonly Dictionary<string, string> _hlslByPaletteId = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Id, int Kind), ID3D11ComputeShader> _csByPaletteKind = new();
    private ID3D11Buffer _paramsBuf = null!;
    private ID3D11Buffer _iterBuf = null!;
    private ID3D11Buffer _smoothBuf = null!;
    private ID3D11Buffer _finalZDBuf = null!;
    private ID3D11Buffer _iterStaging = null!;
    private ID3D11Buffer _smoothStaging = null!;
    private ID3D11Buffer _finalZDStaging = null!;
    private ID3D11UnorderedAccessView _iterUav = null!;
    private ID3D11UnorderedAccessView _smoothUav = null!;
    private ID3D11UnorderedAccessView _finalZDUav = null!;
    private int _allocPixels;
    // Phase 1.b: per-row maxIter SRV. Sized to Height; re-alloc on Height
    // change. Null until first PerTile run.
    private ID3D11Buffer? _perRowBuf;
    private ID3D11ShaderResourceView? _perRowSrv;
    private int _perRowAllocRows;
    // #1394: the pixel mask SRV (t15, GpuPixelMask.Words). Bound only while a mask
    // applies; unbound, t15 reads 0 (no mask: every pixel).
    private ID3D11Buffer? _maskBuf;
    private ID3D11ShaderResourceView? _maskSrv;
    private int _maskAllocWords;
    // Phase 4: GPU-resident color buffer + staging. Allocated only when a
    // palette is active. Output is packed BGRA, matching the CPU
    // ColorBuffer layout (alpha = 0xFF, then RGB).
    private ID3D11Buffer? _colorBuf;
    private ID3D11Buffer? _colorStaging;
    private ID3D11UnorderedAccessView? _colorUav;
    private int _colorAllocPixels;
    // #1173-J: orbit-trap output (u4) of the F16 orbit variant + staging. Allocated
    // on the first orbit Run that asks for it. _orbitPaletteIds = the cached
    // palette ids built with BuildColorOrbit (the only shaders that declare u4).
    private ID3D11Buffer? _trapBuf;
    private ID3D11Buffer? _trapStaging;
    private ID3D11UnorderedAccessView? _trapUav;
    private int _trapAllocPixels;
    private readonly HashSet<string> _orbitPaletteIds = new(StringComparer.Ordinal);
    // Phase 2: currently active palette state. When non-null, Run() with a
    // colorDst argument uses the color-emitting variant.
    private string? _activePaletteId;
    // V6 (#82): deep-zoom perturbation shader + its dedicated buffers. The
    // reference-orbit Hi-limb doubles (t0/t1) + 48-byte double param cbuffer
    // (b0); iter/smooth/finalZD outputs reuse the shared EnsureOutputBuffers
    // UAVs (u0/u1/u2). Compiled lazily on first RunPerturb so devices that
    // never deep-zoom on GPU pay nothing. Null until then.
    private ID3D11ComputeShader? _csPerturb;
    private ID3D11Buffer? _perturbParamsBuf;
    private ID3D11Buffer? _refZrBuf;
    private ID3D11Buffer? _refZiBuf;
    private ID3D11ShaderResourceView? _refZrSrv;
    private ID3D11ShaderResourceView? _refZiSrv;
    private int _refAllocLen;
    // FeatureDataDoubles cached once — DoublePrecisionFloatShaderOps gates
    // SupportsPerturbation. -1 = unqueried, 0 = no, 1 = yes.
    private int _fp64 = -1;
    private bool _disposed;

    // #1329 — GPU timestamp queries per frame.
    private readonly D3D11StageTimer _timer;
    public GpuStageTimes? LastGpuStageTimes { get; private set; }

    private void BeginFrameTiming() { LastGpuStageTimes = null; _timer.BeginFrame(); }

    // #1611 — the device / context a TryCreateWithOwnDevice kernel owns (null when
    // the host lent them, as the live renderer does).
    private ID3D11Device? _ownedDevice;
    private ID3D11DeviceContext? _ownedContext;

    /// <summary>#1611 — a kernel on a D3D11 device of its own (#2196: on the chosen
    /// adapter, D3DAdapters), for headless renders (--batch), which have no renderer to borrow a
    /// device from. Disposing the kernel releases the device. Null when there is no
    /// D3D11 hardware device or the kernel cannot be built on it.</summary>
    public static MandelbrotGpuKernel? TryCreateWithOwnDevice()
    {
        var hr = D3DAdapters.CreateDevice(DriverType.Hardware, DeviceCreationFlags.None,
            new[] { FeatureLevel.Level_11_1, FeatureLevel.Level_11_0 },
            out ID3D11Device? device, out _, out ID3D11DeviceContext? context);
        if (hr.Failure || device == null || context == null)
        {
            context?.Dispose();
            device?.Dispose();
            return null;
        }
        try
        {
            var k = new MandelbrotGpuKernel(device, context, new object());
            k._ownedDevice = device;
            k._ownedContext = context;
            return k;
        }
        catch
        {
            context.Dispose();
            device.Dispose();
            return null;
        }
    }

    /// <summary>#1620 — the device, immediate context and gate this kernel dispatches
    /// on, so a headless render can build the relief / froxel kernels over the same
    /// handles (as the live renderer shares its own). Still owned by this kernel.</summary>
    public (ID3D11Device Device, ID3D11DeviceContext Context, object Gate) SharedDevice
        => (_device, _ctx, _d3dGate);

    public MandelbrotGpuKernel(ID3D11Device device, ID3D11DeviceContext context, object d3dGate)
    {
        _device = device ?? throw new ArgumentNullException(nameof(device));
        _ctx = context ?? throw new ArgumentNullException(nameof(context));
        _d3dGate = d3dGate ?? throw new ArgumentNullException(nameof(d3dGate));
        _timer = new D3D11StageTimer(device, context);
        BaseShader(0);   // compile the Mandelbrot variant up front, as before
        AllocParamsBuffer();
    }

    /// <summary>#1227 — the base (no-colour) variant specialised for <paramref name="kind"/>.</summary>
    private ID3D11ComputeShader BaseShader(int kind)
    {
        if (_csBaseByKind.TryGetValue(kind, out var cs)) return cs;
        cs = CompileShaped(GpuGroupShapes.SlotEscape, MandelbrotKernelSource.ForVariant(BuildHlsl(null, null, emitColor: false), kind), label: $"base.k{kind}");
        _csBaseByKind[kind] = cs;
        return cs;
    }

    /// <summary>#1227 — the active palette's variant specialised for <paramref name="kind"/>.</summary>
    private ID3D11ComputeShader PaletteShader(string id, int kind)
    {
        if (_csByPaletteKind.TryGetValue((id, kind), out var cs)) return cs;
        cs = CompileShaped(GpuGroupShapes.SlotEscape, MandelbrotKernelSource.ForVariant(_hlslByPaletteId[id], kind), label: $"{id}.k{kind}");
        _csByPaletteKind[(id, kind)] = cs;
        return cs;
    }

    /// <summary>Compile a CS variant from a fully composed HLSL string.
    /// Caller is responsible for caching the returned shader.</summary>
    private ID3D11ComputeShader CompileShader(string hlsl, string label, string entryPoint = "CSMain")
        => D3DShaderCache.CompileOrLoad(       // #456 — machine-cached FXC bytecode
            _device,
            hlsl,
            entryPoint: entryPoint,
            profile: "cs_5_0",
            sourceName: $"MandelbrotGpuKernel.{label}.hlsl",
            errorLabel: $"MandelbrotGpuKernel ({label})");

    // ── #1339: thread-group shapes ───────────────────────────────────────────
    // Each slot (GpuGroupShapes) runs in one shape, tuned on its first use in the
    // process (or read from the store). The cached shaders of a slot are always in
    // its current shape: they are dropped whenever the shape changes.
    private readonly Dictionary<string, GpuGroupShape> _shapes = new(StringComparer.Ordinal);
    private readonly HashSet<string> _shapesResolved = new(StringComparer.Ordinal);
    // #2295 — the device's shallow schedule (threads, 0 = one thread per pixel), resolved
    // at the first frame that runs the tuned default.
    private bool _waveResolved;
    private int _shallowWaveThreads = GpuWavefront.BuiltInThreads;
    private string? _shapeDeviceKey;

    private GpuGroupShape Shape(string slot) => _shapes.TryGetValue(slot, out var s) ? s : GpuGroupShape.Default;

    /// <summary>#1339 — the thread-group shape <paramref name="slot"/> dispatches in
    /// (the default until the slot's first frame resolves it).</summary>
    public GpuGroupShape GroupShape(string slot) { lock (_d3dGate) return Shape(slot); }

    /// <summary>A 2D kernel compiled in <paramref name="slot"/>'s current shape.</summary>
    private ID3D11ComputeShader CompileShaped(string slot, string hlsl, string label, string entryPoint = "CSMain")
    {
        var shape = Shape(slot);
        return shape == GpuGroupShape.Default
            ? CompileShader(hlsl, label, entryPoint)
            : CompileShader(shape.Apply(hlsl), $"{label}.g{shape}", entryPoint);
    }

    /// <summary>#1339 — "d3d11|adapter|vendor:device:revision|driver", the store's device key.</summary>
    public string GroupShapeDeviceKey => _shapeDeviceKey ??= D3DGroupShapes.DeviceKey(_device);

    /// <summary>#1665 — the deep-route calibration's device key (the group-shape key).</summary>
    public string? DeviceKey => GroupShapeDeviceKey;

    private static string SlotSource(string slot) => slot switch
    {
        GpuGroupShapes.SlotEscape => BuildHlsl(null, null, emitColor: false),
        GpuGroupShapes.SlotPerturb => MandelbrotKernelSource.BuildPerturb(),
        _ => MandelbrotKernelSource.BuildPerturbFloatExp(),
    };

    /// <summary>Resolve <paramref name="slot"/>'s shape once per kernel: the
    /// override, the stored winner, or a tuning run (each candidate timed on the
    /// slot's representative frame through this kernel's own entry point).
    /// Called with the D3D gate held.</summary>
    private void EnsureShape(string slot)
    {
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
                GpuGroupShapes.SourceHash("fxc-cs_5_0\n" + SlotSource(slot)), GpuGroupShapes.Candidates,
                shape => { SetShape(slot, shape); return GpuGroupShapes.Representative(this, slot); });
        }
        finally { PixelMask = mask; DeepShade = shade; }
        SetShape(slot, winner);
    }

    /// <summary>#2295 — resolve the device's shallow schedule once per kernel, at the first
    /// frame that runs the tuned default: the stored winner, or a tuning run (each
    /// candidate timed on GpuWavefront's representative frame through this kernel's own
    /// entry point). The tuning frames run against a scratch band budget, so the frames'
    /// own (#2296) budget and calibration never see them. Called with the D3D gate held.</summary>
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
                GpuGroupShapes.SourceHash("fxc-cs_5_0\n" + SlotSource(GpuGroupShapes.SlotEscape)),
                threads => GpuWavefront.RepresentativeShallow(this, threads, frame));
        }
        finally { PixelMask = mask; DeepShade = shade; ShallowBudget = budget; }
    }

    private void SetShape(string slot, GpuGroupShape shape)
    {
        if (Shape(slot) == shape) return;
        _shapes[slot] = shape;
        DropShaders(slot);
    }

    private void DropShaders(string slot)
    {
        switch (slot)
        {
            case GpuGroupShapes.SlotEscape:
                foreach (var cs in _csBaseByKind.Values) { try { cs.Dispose(); } catch { } }
                _csBaseByKind.Clear();
                foreach (var cs in _csByPaletteKind.Values) { try { cs.Dispose(); } catch { } }
                _csByPaletteKind.Clear();
                break;
            case GpuGroupShapes.SlotPerturb:
                try { _csPerturb?.Dispose(); } catch { }
                _csPerturb = null;
                try { _csPerturbSa?.Dispose(); } catch { }
                _csPerturbSa = null;
                try { _csPerturbLa?.Dispose(); } catch { }   // #1630
                _csPerturbLa = null;
                foreach (var cs in _csPerturbOrbit.Values) { try { cs.Dispose(); } catch { } }
                _csPerturbOrbit.Clear();
                break;
            default:
                try { _csPerturbFx?.Dispose(); } catch { }
                _csPerturbFx = null;
                try { _csPerturbF32?.Dispose(); } catch { }
                _csPerturbF32 = null;
                try { _csPerturbFx2?.Dispose(); } catch { }   // #2030
                try { _csPerturbF32x2?.Dispose(); } catch { }
                try { _csFloat2Check?.Dispose(); } catch { }
                _csPerturbFx2 = _csPerturbF32x2 = _csFloat2Check = null;
                try { _csPerturbLaFx?.Dispose(); } catch { }   // #1664
                _csPerturbLaFx = null;
                break;
        }
    }

    /// <summary>Phase 2: switch active GPU palette. Pass null to clear; the
    /// next Run-with-color call will use the base shader (CPU palette path).
    /// Compiles + caches the per-theme shader on first set. PaletteId is
    /// the cache key — same id → same compiled shader reused.</summary>
    public void SetPalette(FracturingFog.Interefaces.IGpuHlslPalette? palette)
    {
        if (palette == null) { _activePaletteId = null; return; }
        string id = palette.PaletteId ?? "";
        if (string.IsNullOrEmpty(id)) { _activePaletteId = null; return; }
        if (_hlslByPaletteId.ContainsKey(id))
        {
            _activePaletteId = id;
            return;
        }
        try
        {
            // F16 (#603) — an orbit palette with a non-None mask builds the
            // orbit-accumulating kernel; every other palette uses the plain
            // escape-only colour kernel.
            bool orbit = palette is FracturingFog.Interefaces.IGpuOrbitPalette o
                         && o.OrbitInputs != FracturingFog.Interefaces.GpuOrbitInputs.None;
            string hlsl = orbit
                ? MandelbrotKernelSource.BuildColorOrbit(palette.HlslPrelude, palette.HlslPaletteBody,
                    (int)((FracturingFog.Interefaces.IGpuOrbitPalette)palette).OrbitInputs)
                : BuildHlsl(palette.HlslPaletteBody, palette.HlslPrelude, emitColor: true);
            _hlslByPaletteId[id] = hlsl;
            try { PaletteShader(id, 0); }   // compile now so a bad theme falls back here
            catch { _hlslByPaletteId.Remove(id); throw; }
            if (orbit) _orbitPaletteIds.Add(id);
            _activePaletteId = id;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(
                $"[MandelbrotGpuKernel] palette '{id}' HLSL compile failed; staying on CPU palette: {ex.Message}");
            _activePaletteId = null;
        }
    }

    /// <summary>Whether the kernel currently has an active GPU palette
    /// loaded. Read by the calculator to decide between Run-with-color and
    /// Run-without-color.</summary>
    public bool HasGpuPalette => _activePaletteId != null && _hlslByPaletteId.ContainsKey(_activePaletteId);

    private void EnsureColorBuffers(int n)
    {
        if (_colorBuf != null && _colorAllocPixels == n) return;
        AllocColorBuffer(n);
    }

    private void AllocColorBuffer(int n)
    {
        _colorUav?.Dispose();
        _colorBuf?.Dispose();
        _colorStaging?.Dispose();

        var desc = new BufferDescription
        {
            ByteWidth = (uint)(n * sizeof(uint)),
            BindFlags = BindFlags.UnorderedAccess | BindFlags.ShaderResource,
            Usage = ResourceUsage.Default,
            CPUAccessFlags = CpuAccessFlags.None,
            MiscFlags = ResourceOptionFlags.BufferStructured,
            StructureByteStride = sizeof(uint),
        };
        _colorBuf = _device.CreateBuffer(desc);

        var stage = new BufferDescription
        {
            ByteWidth = (uint)(n * sizeof(uint)),
            Usage = ResourceUsage.Staging,
            CPUAccessFlags = CpuAccessFlags.Read,
            BindFlags = BindFlags.None,
            MiscFlags = ResourceOptionFlags.None,
            StructureByteStride = 0,
        };
        _colorStaging = _device.CreateBuffer(stage);

        var uavDesc = new UnorderedAccessViewDescription
        {
            Format = Vortice.DXGI.Format.Unknown,
            ViewDimension = UnorderedAccessViewDimension.Buffer,
            Buffer = new BufferUnorderedAccessView { FirstElement = 0, NumElements = (uint)n, Flags = 0 },
        };
        _colorUav = _device.CreateUnorderedAccessView(_colorBuf, uavDesc);
        _colorAllocPixels = n;
    }

    // #1173-J — the orbit variant's float trap UAV (u4) + its staging copy.
    private void EnsureTrapBuffers(int n)
    {
        if (_trapBuf != null && _trapAllocPixels == n) return;
        _trapUav?.Dispose();
        _trapBuf?.Dispose();
        _trapStaging?.Dispose();
        _trapBuf = _device.CreateBuffer(new BufferDescription
        {
            ByteWidth = (uint)(n * sizeof(float)),
            BindFlags = BindFlags.UnorderedAccess | BindFlags.ShaderResource,
            Usage = ResourceUsage.Default,
            CPUAccessFlags = CpuAccessFlags.None,
            MiscFlags = ResourceOptionFlags.BufferStructured,
            StructureByteStride = sizeof(float),
        });
        _trapStaging = _device.CreateBuffer(new BufferDescription
        {
            ByteWidth = (uint)(n * sizeof(float)),
            Usage = ResourceUsage.Staging,
            CPUAccessFlags = CpuAccessFlags.Read,
            BindFlags = BindFlags.None,
            MiscFlags = ResourceOptionFlags.None,
            StructureByteStride = 0,
        });
        _trapUav = _device.CreateUnorderedAccessView(_trapBuf, new UnorderedAccessViewDescription
        {
            Format = Vortice.DXGI.Format.Unknown,
            ViewDimension = UnorderedAccessViewDimension.Buffer,
            Buffer = new BufferUnorderedAccessView { FirstElement = 0, NumElements = (uint)n, Flags = 0 },
        });
        _trapAllocPixels = n;
    }

    private void AllocParamsBuffer()
    {
        var desc = new BufferDescription(
            byteWidth: 96,      // #1481: Params is 88 bytes (row bands), float4-rounded
            bindFlags: BindFlags.ConstantBuffer,
            usage: ResourceUsage.Dynamic,
            cpuAccessFlags: CpuAccessFlags.Write);
        _paramsBuf = _device.CreateBuffer(desc);
    }

    private void EnsurePerRowBuffer(int height)
    {
        if (_perRowBuf != null && _perRowAllocRows == height) return;
        _perRowSrv?.Dispose();
        _perRowBuf?.Dispose();
        var desc = new BufferDescription
        {
            ByteWidth = (uint)(height * sizeof(uint)),
            BindFlags = BindFlags.ShaderResource,
            Usage = ResourceUsage.Dynamic,
            CPUAccessFlags = CpuAccessFlags.Write,
            MiscFlags = ResourceOptionFlags.BufferStructured,
            StructureByteStride = sizeof(uint),
        };
        _perRowBuf = _device.CreateBuffer(desc);
        var srvDesc = new ShaderResourceViewDescription
        {
            Format = Vortice.DXGI.Format.Unknown,
            ViewDimension = Vortice.Direct3D.ShaderResourceViewDimension.Buffer,
            Buffer = new BufferShaderResourceView { FirstElement = 0, NumElements = (uint)height },
        };
        _perRowSrv = _device.CreateShaderResourceView(_perRowBuf, srvDesc);
        _perRowAllocRows = height;
    }

    /// <summary>#1394 — masked dispatches (see <see cref="IGpuKernel.PixelMask"/>).</summary>
    public bool SupportsPixelMask => true;

    /// <summary>#1394 — the mask of the following dispatches; null = every pixel.</summary>
    public GpuPixelMask? PixelMask { get; set; }

    private GpuPixelMask? ActiveMask(int width, int height)
        => PixelMask is { } m && m.Fits(width, height) ? m : null;

    /// <summary>#1394 — upload <paramref name="mask"/> and bind it at t15.</summary>
    private void BindMask(GpuPixelMask mask)
    {
        int words = mask.Words.Length;
        if (_maskBuf == null || _maskAllocWords < words)
        {
            _maskSrv?.Dispose();
            _maskBuf?.Dispose();
            _maskBuf = _device.CreateBuffer(new BufferDescription
            {
                ByteWidth = (uint)(words * sizeof(uint)),
                BindFlags = BindFlags.ShaderResource,
                Usage = ResourceUsage.Dynamic,
                CPUAccessFlags = CpuAccessFlags.Write,
                MiscFlags = ResourceOptionFlags.BufferStructured,
                StructureByteStride = sizeof(uint),
            });
            _maskSrv = _device.CreateShaderResourceView(_maskBuf, new ShaderResourceViewDescription
            {
                Format = Vortice.DXGI.Format.Unknown,
                ViewDimension = Vortice.Direct3D.ShaderResourceViewDimension.Buffer,
                Buffer = new BufferShaderResourceView { FirstElement = 0, NumElements = (uint)words },
            });
            _maskAllocWords = words;
        }
        var mapped = _ctx.Map(_maskBuf, 0, Vortice.Direct3D11.MapMode.WriteDiscard, MapFlags.None);
        unsafe
        {
            fixed (uint* src = mask.Words)
                Buffer.MemoryCopy(src, (void*)mapped.DataPointer, (long)words * sizeof(uint), (long)words * sizeof(uint));
        }
        _ctx.Unmap(_maskBuf, 0);
        _ctx.CSSetShaderResource(MaskSlot, _maskSrv);
    }

    private const uint MaskSlot = 15;   // t15: MandelbrotKernelSource.WaveFetch's gMask

    private void EnsureOutputBuffers(int width, int height, int[] iterDst)
    {
        FlushDeferredLocked(iterDst);   // #1332 — before anything reuses the output buffers
        int n = width * height;
        if (_iterBuf != null && _allocPixels == n) return;

        _iterSrv?.Dispose(); _iterSrv = null;   // #1332
        _finalZDSrv?.Dispose(); _finalZDSrv = null;   // #2028
        _iterUav?.Dispose();
        _smoothUav?.Dispose();
        _finalZDUav?.Dispose();
        _iterBuf?.Dispose();
        _smoothBuf?.Dispose();
        _finalZDBuf?.Dispose();
        _iterStaging?.Dispose();
        _smoothStaging?.Dispose();
        _finalZDStaging?.Dispose();

        // Structured buffers — one uint per pixel for iter, one float per pixel
        // for smooth. Default usage so the CS writes via UAV; staging buffers
        // are CPU-readable copies populated each frame via CopyResource +
        // Map(Read).
        var iterDesc = new BufferDescription
        {
            ByteWidth = (uint)(n * sizeof(uint)),
            BindFlags = BindFlags.UnorderedAccess | BindFlags.ShaderResource,
            Usage = ResourceUsage.Default,
            CPUAccessFlags = CpuAccessFlags.None,
            MiscFlags = ResourceOptionFlags.BufferStructured,
            StructureByteStride = sizeof(uint),
        };
        _iterBuf = _device.CreateBuffer(iterDesc);

        var smoothDesc = iterDesc with { StructureByteStride = sizeof(float) };
        _smoothBuf = _device.CreateBuffer(smoothDesc);

        // FinalZD: float4 per pixel (zr, zi, dr, di).
        var finalZDDesc = new BufferDescription
        {
            ByteWidth = (uint)(n * 4 * sizeof(float)),
            BindFlags = BindFlags.UnorderedAccess | BindFlags.ShaderResource,
            Usage = ResourceUsage.Default,
            CPUAccessFlags = CpuAccessFlags.None,
            MiscFlags = ResourceOptionFlags.BufferStructured,
            StructureByteStride = 4 * sizeof(float),
        };
        _finalZDBuf = _device.CreateBuffer(finalZDDesc);

        var stageIter = new BufferDescription
        {
            ByteWidth = (uint)(n * sizeof(uint)),
            Usage = ResourceUsage.Staging,
            CPUAccessFlags = CpuAccessFlags.Read,
            BindFlags = BindFlags.None,
            MiscFlags = ResourceOptionFlags.None,
            StructureByteStride = 0,
        };
        _iterStaging = _device.CreateBuffer(stageIter);

        var stageSmooth = stageIter with { ByteWidth = (uint)(n * sizeof(float)) };
        _smoothStaging = _device.CreateBuffer(stageSmooth);

        var stageFinalZD = stageIter with { ByteWidth = (uint)(n * 4 * sizeof(float)) };
        _finalZDStaging = _device.CreateBuffer(stageFinalZD);

        var uavDesc = new UnorderedAccessViewDescription
        {
            Format = Vortice.DXGI.Format.Unknown,
            ViewDimension = UnorderedAccessViewDimension.Buffer,
            Buffer = new BufferUnorderedAccessView { FirstElement = 0, NumElements = (uint)n, Flags = 0 },
        };
        _iterUav = _device.CreateUnorderedAccessView(_iterBuf, uavDesc);
        _smoothUav = _device.CreateUnorderedAccessView(_smoothBuf, uavDesc);
        _finalZDUav = _device.CreateUnorderedAccessView(_finalZDBuf, uavDesc);

        _allocPixels = n;
    }

    /// <summary>Run the kernel and read back per-pixel iter + smooth into the
    /// caller's pinned buffers. iterDst length must be at least width*height,
    /// likewise smoothDst. Phase 1: synchronous readback — caller blocks on
    /// the CPU mapping; total cost ~2-5 ms per Mp at 1080p on a modest IGP.</summary>
    /// <summary>Last dispatch's wall time in ms — measured from start of
    /// Run() up to the first Map(Read), so it covers cbuffer + per-row
    /// uploads, Dispatch submission, and the implicit GPU flush triggered
    /// by the first staging Map. Includes driver synchronisation, not just
    /// shader runtime.</summary>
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

    /// <summary>#1481 — the TDR row bands (dispatches) of the last shallow frame.</summary>
    public int LastShallowBandCount { get; private set; }

    /// <summary>#2296 — the band budget (iteration-pixels per dispatch) the last shallow
    /// frame was split with.</summary>
    public long LastShallowBandBudget { get; private set; }

    /// <summary>#2296 — the loop steps the last shallow frame ran (the kernel's count,
    /// rounded down per thread), or -1 when it was not read (a frame left on the GPU).</summary>
    public long LastShallowSteps { get; private set; } = -1;

    /// <summary>#2296 — this device's shallow band budgets, learned from measured throughput.
    /// #2302 — their target comes from the adapter's compute preemption granularity
    /// (<see cref="ShallowBandTargetMs"/>), set the first time the budgets are asked for.</summary>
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

    /// <summary>#2302 — the compute preemption granularity DXGI reports for this device's
    /// adapter (DXGI_ADAPTER_DESC2.ComputePreemptionGranularity, read through
    /// IDXGIAdapter2.GetDesc2), or <see cref="ShallowBandBudget.PreemptUnknown"/>.</summary>
    public int ComputePreemption => _computePreemption ??= ReadComputePreemption();
    private int? _computePreemption;

    private int ReadComputePreemption()
    {
        try
        {
            using var dxgi = _device.QueryInterface<Vortice.DXGI.IDXGIDevice>();
            using var adapter = dxgi.GetAdapter();
            using var adapter2 = adapter.QueryInterfaceOrNull<Vortice.DXGI.IDXGIAdapter2>();
            return adapter2 == null ? ShallowBandBudget.PreemptUnknown : (int)adapter2.Description2.ComputePreemptionGranularity;
        }
        catch (Exception) { return ShallowBandBudget.PreemptUnknown; }
    }

    /// <summary>#2302 — this device's shallow band target, ms (<see cref="ShallowBandBudget.TargetFor(int)"/>).</summary>
    public double ShallowBandTargetMs => ShallowBandBudget.TargetFor(ComputePreemption);

    /// <summary>#2296 — whether the last shallow frame calibrated its shader first.</summary>
    public bool LastShallowCalibrated { get; private set; }

    /// <summary>Last dispatch's CPU readback cost in ms — Map+memcpy of
    /// all three staging buffers (iter, smooth, finalZD). Useful for
    /// diagnosing PCIe / unified-memory bandwidth bottlenecks on weak
    /// IGPs.</summary>
    public double LastReadbackMs { get; private set; }

    // ── #1332: deferred readback ────────────────────────────────────────────
    //
    // RunDeferred leaves iter / smooth / finalZD on the GPU; ReadDeferred copies
    // them into the arrays that frame was handed when a CPU reader first asks. The
    // next dispatch into the shared output buffers (EnsureOutputBuffers) flushes a
    // still-pending frame into its arrays first, or drops it when the dispatch
    // targets those same arrays, which it is about to overwrite. The eager paths
    // use the same CopyAux / MapAux, so a deferred read copies the same bytes.
    private GpuAuxOutputs _defPending;
    private int[]? _defIter;
    private float[]? _defSmooth, _defZr, _defZi, _defDr, _defDi;
    private int _defN;

    public bool SupportsDeferredReadback => true;

    public void ReadDeferred(int[] iterDst, GpuAuxOutputs outputs)
    {
        lock (_d3dGate)
        {
            if (_disposed || !ReferenceEquals(iterDst, _defIter)) return;
            var parts = outputs & _defPending;
            if (parts == GpuAuxOutputs.None) return;
            ReadDeferredLocked(parts);
            _defPending &= ~parts;
            if (_defPending == GpuAuxOutputs.None) ClearDeferred();
        }
    }

    public void DropDeferred(int[] iterDst)
    {
        lock (_d3dGate) { if (ReferenceEquals(iterDst, _defIter)) ClearDeferred(); }
    }

    private void FlushDeferredLocked(int[] nextIterDst)
    {
        if (_defPending == GpuAuxOutputs.None) return;
        if (!ReferenceEquals(nextIterDst, _defIter)) ReadDeferredLocked(_defPending);
        ClearDeferred();
    }

    private void ReadDeferredLocked(GpuAuxOutputs parts)
    {
        CopyAux(parts);
        MapAux(parts, _defN, _defIter!, _defSmooth!, _defZr!, _defZi!, _defDr!, _defDi!);
    }

    private void ClearDeferred()
    {
        _defPending = GpuAuxOutputs.None;
        _defIter = null;
        _defSmooth = _defZr = _defZi = _defDr = _defDi = null;
        _defN = 0;
    }

    /// <summary>#1332 — after a <see cref="RunDeferred"/>: whether any pixel escaped
    /// (iteration &lt; maxIter), counted on the GPU; null when it wasn't (an eager
    /// frame, or per-row caps).</summary>
    public bool? LastDeferredAnyEscaped { get; private set; }

    /// <summary>#1426 — counted with <see cref="LastDeferredAnyEscaped"/>: in-set pixels
    /// and late escapes (gLate = maxIter / 2 ≤ iteration &lt; maxIter); null when not.</summary>
    public (int InSet, int Late)? LastDeferredCounts { get; private set; }

    // #1426 — gAny[0] any escaped (#1332), gAny[1] in-set pixels, gAny[2] late escapes
    // (gLate <= iteration < gMaxIter). Each group counts in groupshared memory and adds
    // its totals once, so the counters see one atomic per group, not per pixel.
    private const string AnyEscapedHlsl = @"
StructuredBuffer<uint> gIter : register(t0);
RWStructuredBuffer<uint> gAny : register(u0);
cbuffer EscParams : register(b0) { uint gN; uint gMaxIter; uint gGroupsX; uint gLate; };
groupshared uint sIn;
groupshared uint sLate;
[numthreads(256, 1, 1)]
void CSAnyEscaped(uint3 gid : SV_GroupID, uint3 gtid : SV_GroupThreadID)
{
    if (gtid.x == 0) { sIn = 0; sLate = 0; }
    GroupMemoryBarrierWithGroupSync();
    uint base = (gid.y * gGroupsX + gid.x) * 256;
    uint i = base + gtid.x;
    if (i < gN)
    {
        uint it = gIter[i];
        if (it >= gMaxIter) InterlockedAdd(sIn, 1u);
        else if (it >= gLate) InterlockedAdd(sLate, 1u);
    }
    GroupMemoryBarrierWithGroupSync();
    if (gtid.x == 0 && base < gN)
    {
        uint valid = min(256u, gN - base);
        if (sIn < valid) InterlockedOr(gAny[0], 1u);
        if (sIn != 0) InterlockedAdd(gAny[1], sIn);
        if (sLate != 0) InterlockedAdd(gAny[2], sLate);
    }
}";
    // #1340 — the wavefront entry's pixel counter (u5, gWork[0]), zeroed per dispatch.
    // #2296 — the shallow entry's step counter takes its first ShallowWorkSlots words;
    // _workStaging reads them back.
    private ID3D11Buffer? _workBuf;
    private ID3D11UnorderedAccessView? _workUav;
    private ID3D11Buffer? _workStaging;

    private int _workCount;

    /// <summary>At least <paramref name="count"/> counters (one per perturbation band).</summary>
    private void EnsureWorkBuffer(int count = 1)
    {
        count = Math.Max(4, count);
        if (_workUav != null && _workCount >= count) return;
        _workUav?.Dispose();
        _workBuf?.Dispose();
        _workBuf = _device.CreateBuffer(new BufferDescription
        {
            ByteWidth = (uint)(count * sizeof(uint)), BindFlags = BindFlags.UnorderedAccess, Usage = ResourceUsage.Default,
            MiscFlags = ResourceOptionFlags.BufferStructured, StructureByteStride = sizeof(uint),
        });
        _workUav = _device.CreateUnorderedAccessView(_workBuf, new UnorderedAccessViewDescription
        {
            Format = Vortice.DXGI.Format.Unknown,
            ViewDimension = UnorderedAccessViewDimension.Buffer,
            Buffer = new BufferUnorderedAccessView { FirstElement = 0, NumElements = (uint)count, Flags = 0 },
        });
        _workCount = count;
    }

    private ID3D11ComputeShader? _csAnyEscaped;
    private ID3D11Buffer? _escBuf, _escStaging, _escParams;
    private ID3D11UnorderedAccessView? _escUav;
    private ID3D11ShaderResourceView? _iterSrv;

    // One of the per-pixel output buffers as a shader input.
    private ID3D11ShaderResourceView OutputSrv(ID3D11Buffer? buf)
        => _device.CreateShaderResourceView(buf, new ShaderResourceViewDescription
        {
            Format = Vortice.DXGI.Format.Unknown,
            ViewDimension = Vortice.Direct3D.ShaderResourceViewDimension.Buffer,
            Buffer = new BufferShaderResourceView { FirstElement = 0, NumElements = (uint)_allocPixels },
        });

    private void DispatchAnyEscaped(int n, int maxIter)
    {
        if (_csAnyEscaped == null)
        {
            _csAnyEscaped = CompileShader(AnyEscapedHlsl, label: "anyescaped", entryPoint: "CSAnyEscaped");
            _escBuf = _device.CreateBuffer(new BufferDescription
            {
                ByteWidth = 3 * sizeof(uint), BindFlags = BindFlags.UnorderedAccess, Usage = ResourceUsage.Default,
                MiscFlags = ResourceOptionFlags.BufferStructured, StructureByteStride = sizeof(uint),
            });
            _escStaging = _device.CreateBuffer(new BufferDescription
            {
                ByteWidth = 3 * sizeof(uint), Usage = ResourceUsage.Staging, CPUAccessFlags = CpuAccessFlags.Read,
            });
            _escParams = _device.CreateBuffer(new BufferDescription(16, BindFlags.ConstantBuffer,
                ResourceUsage.Dynamic, CpuAccessFlags.Write));
            _escUav = _device.CreateUnorderedAccessView(_escBuf, new UnorderedAccessViewDescription
            {
                Format = Vortice.DXGI.Format.Unknown,
                ViewDimension = UnorderedAccessViewDimension.Buffer,
                Buffer = new BufferUnorderedAccessView { FirstElement = 0, NumElements = 3, Flags = 0 },
            });
        }
        _iterSrv ??= OutputSrv(_iterBuf);
        uint groups = (uint)((n + 255) / 256);
        uint gx = Math.Min(groups, 65535u), gy = (groups + gx - 1) / gx;
        var m = _ctx.Map(_escParams!, 0, Vortice.Direct3D11.MapMode.WriteDiscard, MapFlags.None);
        unsafe
        {
            uint* q = (uint*)m.DataPointer;
            q[0] = (uint)n; q[1] = (uint)Math.Max(maxIter, 0); q[2] = gx;
            q[3] = (uint)Math.Max(maxIter, 0) / 2;   // #1426: IterationRescue.LateFrom
        }
        _ctx.Unmap(_escParams!, 0);
        _ctx.ClearUnorderedAccessView(_escUav!, new Vortice.Mathematics.Int4(0, 0, 0, 0));
        _ctx.CSSetShader(_csAnyEscaped);
        _ctx.CSSetConstantBuffer(0, _escParams);
        _ctx.CSSetShaderResource(0, _iterSrv);
        _ctx.CSSetUnorderedAccessView(0, _escUav);
        _ctx.Dispatch(gx, gy, 1);
        _ctx.CSUnsetUnorderedAccessView(0);
        _ctx.CSUnsetShaderResource(0);
        _ctx.CopyResource(_escStaging!, _escBuf!);
    }

    private unsafe (bool Any, int InSet, int Late) ReadAnyEscaped()
    {
        var m = _ctx.Map(_escStaging!, 0, Vortice.Direct3D11.MapMode.Read, MapFlags.None);
        try
        {
            uint* p = (uint*)m.DataPointer;
            return (p[0] != 0, (int)p[1], (int)p[2]);
        }
        finally { _ctx.Unmap(_escStaging!, 0); }
    }

    /// <summary>Queue the default → staging copies of the given outputs.</summary>
    private void CopyAux(GpuAuxOutputs parts)
    {
        if ((parts & GpuAuxOutputs.Iterations) != 0) _ctx.CopyResource(_iterStaging, _iterBuf);
        if ((parts & GpuAuxOutputs.Smooth) != 0) _ctx.CopyResource(_smoothStaging, _smoothBuf);
        if ((parts & GpuAuxOutputs.FinalZ) != 0) _ctx.CopyResource(_finalZDStaging, _finalZDBuf);
    }

    /// <summary>Map the staged outputs and unpack them into the caller's arrays
    /// (the packed finalZD float4 scatters to four arrays).</summary>
    private unsafe void MapAux(GpuAuxOutputs parts, int n, int[] iterDst, float[] smoothDst,
        float[] finalZrDst, float[] finalZiDst, float[] finalDrDst, float[] finalDiDst,
        GpuPixelMask? mask = null)
    {
        if ((parts & GpuAuxOutputs.Iterations) != 0)
        {
            var iterMap = _ctx.Map(_iterStaging, 0, Vortice.Direct3D11.MapMode.Read, MapFlags.None);
            try
            {
                uint* src = (uint*)iterMap.DataPointer;
                fixed (int* dst = iterDst)
                {
                    if (mask != null) mask.CopyMarked((int*)src, dst, n);   // #1394
                    else Buffer.MemoryCopy(src, dst, (long)n * sizeof(int), (long)n * sizeof(int));   // #2013: same bits
                }
            }
            finally { _ctx.Unmap(_iterStaging, 0); }
        }

        if ((parts & GpuAuxOutputs.Smooth) != 0)
        {
            var smoothMap = _ctx.Map(_smoothStaging, 0, Vortice.Direct3D11.MapMode.Read, MapFlags.None);
            try
            {
                float* src = (float*)smoothMap.DataPointer;
                fixed (float* dst = smoothDst)
                {
                    if (mask != null) mask.CopyMarked(src, dst, n);   // #1394
                    else Buffer.MemoryCopy(src, dst, (long)n * sizeof(float), (long)n * sizeof(float));   // #2013
                }
            }
            finally { _ctx.Unmap(_smoothStaging, 0); }
        }

        // Unpack the packed float4 into four CPU arrays. Could be SIMD'd
        // (Avx.GatherVector256) — left scalar for clarity since cost is
        // ~0.5 ms at 1080p, much less than the kernel + IColorMap pass.
        if ((parts & GpuAuxOutputs.FinalZ) != 0)
        {
            var fzdMap = _ctx.Map(_finalZDStaging, 0, Vortice.Direct3D11.MapMode.Read, MapFlags.None);
            try
            {
                float* src = (float*)fzdMap.DataPointer;
                if (mask != null) mask.ScatterMarkedFinalZD(src, finalZrDst, finalZiDst, finalDrDst, finalDiDst, n);   // #1394
                else
                fixed (float* zr = finalZrDst)
                fixed (float* zi = finalZiDst)
                fixed (float* dr = finalDrDst)
                fixed (float* di = finalDiDst)
                {
                    GpuReadback.ScatterFinalZD(src, zr, zi, dr, di, n);   // #2013: in parallel
                }
            }
            finally { _ctx.Unmap(_finalZDStaging, 0); }
        }
    }

    public void Run(int width, int height, double centerX, double centerY,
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
        => _ = RunCore(width, height, centerX, centerY, scale, maxIter, bailout2,
            iterDst, smoothDst, finalZrDst, finalZiDst, finalDrDst, finalDiDst,
            perRowMaxIter, kind, param0, param1, colorDst, trapDst, warp, defer: false);

    /// <summary>#1332 — <see cref="Run"/> that leaves iter / smooth / finalZD on the
    /// GPU (colour and trap still come back); <see cref="ReadDeferred"/> copies them
    /// into the arrays handed here when a CPU reader first asks.</summary>
    public GpuAuxOutputs RunDeferred(int width, int height, double centerX, double centerY,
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
        bool deferred = RunCore(width, height, centerX, centerY, scale, maxIter, bailout2,
            iterDst, smoothDst, finalZrDst, finalZiDst, finalDrDst, finalDiDst,
            perRowMaxIter, kind, param0, param1, colorDst, trapDst, warp, defer: true);
        return deferred ? GpuAuxOutputs.All : GpuAuxOutputs.None;
    }

    /// <summary>Returns whether the frame's aux outputs were deferred.</summary>
    private bool RunCore(int width, int height, double centerX, double centerY,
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
        if (_disposed) throw new ObjectDisposedException(nameof(MandelbrotGpuKernel));
        if (width <= 0 || height <= 0) return false;

        // #1394 — a masked frame reads its marked pixels back now (nothing deferred).
        var mask = ActiveMask(width, height);
        if (mask != null) defer = false;

        // Phase 2/4: GPU palette path is only taken when a colorDst array is
        // supplied AND a palette is active. Mandelbrot-only — Julia and the
        // alt fractals come back through the CPU palette path for now.
        bool useColorPath = colorDst != null && HasGpuPalette;
        // #1173-J — only the orbit variant declares the u4 trap output.
        bool useTrap = useColorPath && trapDst != null && _orbitPaletteIds.Contains(_activePaletteId!);
        lock (_d3dGate)
        {
            EnsureShape(GpuGroupShapes.SlotEscape);   // #1339 (may tune: before this frame starts)
            EnsureShallowWave();                      // #2295 (may tune: before this frame starts)
            // #1340 — the wavefront schedule (HlslEntry; #1384: the orbit colour entry too);
            // #2295 — at the device's tuned thread count unless this thread set one.
            int waveThreads = GpuWavefront.ShallowThreads(_shallowWaveThreads);
            bool wave = waveThreads > 0;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            BeginFrameTiming();   // #1329
            EnsureOutputBuffers(width, height, iterDst);
            if (useColorPath) EnsureColorBuffers(width * height);
            if (useTrap) EnsureTrapBuffers(width * height);

            bool usePerRow = perRowMaxIter != null && perRowMaxIter.Length >= height;
            if (usePerRow)
            {
                EnsurePerRowBuffer(height);
                // Upload per-row caps as uint[] via WriteDiscard. perRowMaxIter
                // is int[] from the calculator — we narrow per-element to uint
                // since negative caps don't make sense (defensive: shader
                // falls back to gMaxIter when cell is 0).
                var prMapped = _ctx.Map(_perRowBuf!, 0, Vortice.Direct3D11.MapMode.WriteDiscard, MapFlags.None);
                unsafe
                {
                    uint* dst = (uint*)prMapped.DataPointer;
                    for (int i = 0; i < height; i++)
                    {
                        int v = perRowMaxIter![i];
                        dst[i] = v > 0 ? (uint)v : 0u;
                    }
                }
                _ctx.Unmap(_perRowBuf!, 0);
            }

            // Update params (split centre + split scale so we keep ~6 extra
            // mantissa bits past FP32 — fragile past zoom ~1e9 anyway).
            var p = new Params
            {
                Width = width,
                Height = height,
                MaxIter = maxIter,
                Bailout2 = (float)bailout2,
                CXHi = (float)centerX,
                CXLo = (float)(centerX - (float)centerX),
                CYHi = (float)centerY,
                CYLo = (float)(centerY - (float)centerY),
                ScaleHi = (float)scale,
                ScaleLo = (float)(scale - (float)scale),
                UsePerRow = usePerRow ? 1 : 0,
                FractalKind = (int)kind,
                Param0 = param0,
                Param1 = param1,
                // F11b: same runtime knob as the CPU deband (F11a). Default-off
                // statics → 0 → the shader packs the plain round, unchanged.
                DitherStrength = FracturingFog.Models.GradientColorMap.DitherEnabled
                    ? FracturingFog.Models.GradientColorMap.DitherStrength
                    : 0f,
                WarpStrength = warp.Active ? warp.Strength : 0f,
                WarpK = warp.K,
                WarpHalfSpan = warp.HalfSpan,
                Wave = wave ? 1 : 0,
            };

            // Pick the right CS variant. Color path uses the cached
            // per-palette shader; non-color path uses the base.
            // #1342: kind + periodicity variant (VariantKey; 0 = plain Mandelbrot).
            int variant = MandelbrotKernelSource.VariantKey((int)kind, GpuPeriodicity.Mode);
            // #2296 — the TDR band budget learned for this device and shader, and whether
            // this is a sample frame. A sample frame runs the step-counting variant; its
            // steps are read once the frame has finished anyway, so a frame left on the GPU
            // with nothing to wait for (deferred, per-row caps) is not one.
            long shaderKey = ShallowBandBudget.Key(variant, useColorPath ? _activePaletteId : null, useTrap, wave,
                kind == FractalKind.Multibrot ? (int)param0 : 0);
            // #2296 — a frame that needs more bands than one calibrates its shader first
            // (a fast GPU's frames are too latency-bound in bands to show its rate).
            LastShallowCalibrated = mask == null
                && ShallowBudget.WantsCalibration(shaderKey, width, height, maxIter, MandelbrotKernelSource.ShallowBandRowsOverride);
            if (LastShallowCalibrated)
            {
                CalibrateShallow(shaderKey, p, width, height, kind, useColorPath, useTrap, waveThreads);
                BeginFrameTiming();   // the calibration used the timer
            }
            long budget = ShallowBudget.For(shaderKey, out bool sample);
            bool countEscaped = defer && !usePerRow;
            bool countSteps = sample && (!defer || countEscaped || useColorPath || useTrap);
            int shaderVariant = countSteps ? variant | MandelbrotKernelSource.CountStepsBit : variant;
            var shader = useColorPath
                ? PaletteShader(_activePaletteId!, shaderVariant)
                : BaseShader(shaderVariant);
            _ctx.CSSetShader(shader);
            _ctx.CSSetConstantBuffer(0, _paramsBuf);
            _ctx.CSSetUnorderedAccessView(0, _iterUav);
            _ctx.CSSetUnorderedAccessView(1, _smoothUav);
            _ctx.CSSetUnorderedAccessView(2, _finalZDUav);
            if (useColorPath) _ctx.CSSetUnorderedAccessView(3, _colorUav);
            if (useTrap) _ctx.CSSetUnorderedAccessView(4, _trapUav);
            if (usePerRow) _ctx.CSSetShaderResource(0, _perRowSrv);
            if (mask != null) BindMask(mask);   // #1394

            var shape = Shape(GpuGroupShapes.SlotEscape);   // #1339
            // #1481 — TDR row bands, each its own dispatch and GPU packet (Flush), as the
            // deep kernels have (DispatchPerturbBands): the whole frame in one dispatch ran
            // past the OS watchdog on a GT 710 (1080p orbit minibrot, 4000 iterations).
            // #2296 — sized from this device's measured throughput for the shader.
            var bands = MandelbrotKernelSource.ShallowBands(width, height, maxIter, shape.Y, mask?.Words, budget);
            LastShallowBandCount = bands.Length;
            LastShallowBandBudget = budget;
            LastFrameWavefront = wave;
            LastShallowWaveThreads = waveThreads;
            // One wavefront counter per band (gWork[band]; #2296: past the step counter's
            // ShallowWorkSlots words in a counting frame), all zeroed up front.
            if (countSteps || wave)
            {
                EnsureWorkBuffer((countSteps ? MandelbrotKernelSource.ShallowWorkSlots : 0) + bands.Length);
                _ctx.ClearUnorderedAccessView(_workUav!, new Vortice.Mathematics.Int4(0, 0, 0, 0));
                _ctx.CSSetUnorderedAccessView(5, _workUav);
            }
            for (int band = 0; band < bands.Length; band++)
            {
                var (rowBase, rows) = bands[band];
                p.RowBase = rowBase;
                p.BandRows = rows;
                p.Band = band;
                var mapped = _ctx.Map(_paramsBuf, 0, Vortice.Direct3D11.MapMode.WriteDiscard, MapFlags.None);
                unsafe
                {
                    *(Params*)mapped.DataPointer = p;
                }
                _ctx.Unmap(_paramsBuf, 0);
                _timer.Begin();
                if (wave) _ctx.Dispatch(GpuWavefront.Groups((long)rows * width, shape.Threads, waveThreads), 1, 1);
                else _ctx.Dispatch(shape.GroupsX(width), shape.GroupsY(rows), 1);
                _timer.Mark(GpuStage.Dispatch);
                if (band < bands.Length - 1) _ctx.Flush();   // this band is its own GPU packet (resets the TDR clock)
            }

            if (countSteps || wave) _ctx.CSUnsetUnorderedAccessView(5);
            _ctx.CSUnsetUnorderedAccessView(0);
            _ctx.CSUnsetUnorderedAccessView(1);
            _ctx.CSUnsetUnorderedAccessView(2);
            if (useColorPath) _ctx.CSUnsetUnorderedAccessView(3);
            if (useTrap) _ctx.CSUnsetUnorderedAccessView(4);
            if (usePerRow) _ctx.CSUnsetShaderResource(0);
            if (mask != null) _ctx.CSUnsetShaderResource(MaskSlot);

            // #1332 — a deferred frame without per-row caps counts its escaped pixels
            // on the GPU, so the solid-frame check needn't read the iterations back.
            if (countEscaped) DispatchAnyEscaped(width * height, maxIter);
            if (countSteps) CopyStepSlots();   // #2296

            // Copy default → staging then Map(Read) for CPU readback. Synchronous.
            // #1332 — a deferred frame leaves iter / smooth / finalZD on the GPU.
            if (!defer) CopyAux(GpuAuxOutputs.All);
            if (useColorPath) _ctx.CopyResource(_colorStaging!, _colorBuf!);
            if (useTrap) _ctx.CopyResource(_trapStaging!, _trapBuf!);
            _timer.Mark(GpuStage.CopyOut);

            // Dispatch + flush cost: the first Map(Read) below blocks until
            // GPU finishes, so dispatch_ms covers cbuffer upload, Dispatch
            // submission, and the implicit flush — everything but the
            // CPU-side memcpy.
            long tDispatch = System.Diagnostics.Stopwatch.GetTimestamp();
            int n = width * height;
            LastDeferredAnyEscaped = null;
            LastDeferredCounts = null;   // #1426
            if (!defer)
                MapAux(GpuAuxOutputs.All, n, iterDst, smoothDst, finalZrDst, finalZiDst, finalDrDst, finalDiDst, mask);
            else
            {
                if (countEscaped)
                {
                    var esc = ReadAnyEscaped();
                    LastDeferredAnyEscaped = esc.Any;
                    LastDeferredCounts = (esc.InSet, esc.Late);   // #1426
                }
                _defIter = iterDst; _defSmooth = smoothDst;
                _defZr = finalZrDst; _defZi = finalZiDst; _defDr = finalDrDst; _defDi = finalDiDst;
                _defN = n;
                _defPending = GpuAuxOutputs.All;
            }

            if (useColorPath)
            {
                var colMap = _ctx.Map(_colorStaging!, 0, Vortice.Direct3D11.MapMode.Read, MapFlags.None);
                try
                {
                    unsafe
                    {
                        uint* src = (uint*)colMap.DataPointer;
                        fixed (uint* dst = colorDst!)
                        {
                            // Plain memcpy — packed BGRA matches CPU
                            // ColorBuffer layout (0xAARRGGBB with A=0xFF).
                            if (mask != null) mask.CopyMarked(src, dst, n);   // #1394
                            else Buffer.MemoryCopy(src, dst, (long)n * sizeof(uint), (long)n * sizeof(uint));
                        }
                    }
                }
                finally { _ctx.Unmap(_colorStaging!, 0); }
            }

            if (useTrap)
            {
                var trapMap = _ctx.Map(_trapStaging!, 0, Vortice.Direct3D11.MapMode.Read, MapFlags.None);
                try
                {
                    unsafe
                    {
                        fixed (float* dst = trapDst!)
                        {
                            if (mask != null) mask.CopyMarked((float*)trapMap.DataPointer, dst, n);   // #1394
                            else Buffer.MemoryCopy((void*)trapMap.DataPointer, dst, (long)n * sizeof(float), (long)n * sizeof(float));
                        }
                    }
                }
                finally { _ctx.Unmap(_trapStaging!, 0); }
            }

            // #1611 — a frame that ran past the OS watchdog (TDR, #1481) can read back
            // without an error but hold garbage; the device reports the loss. Throw, so
            // the calculator renders this frame on the CPU instead of keeping it.
            if (_device.DeviceRemovedReason.Failure)
                throw new InvalidOperationException(
                    $"GPU device removed during the frame ({_device.DeviceRemovedReason}); rendering it on the CPU");

            LastShallowSteps = countSteps ? ReadStepSlots() : -1;
            LastGpuStageTimes = _timer.EndFrame();
            if (LastShallowSteps >= 0) ShallowBudget.Observe(shaderKey, LastShallowSteps, LastGpuStageTimes?.DispatchMs);   // #2296
            long tEnd = System.Diagnostics.Stopwatch.GetTimestamp();
            double freq = System.Diagnostics.Stopwatch.Frequency;
            LastDispatchMs = (tDispatch - t0) * 1000.0 / freq;
            LastReadbackMs = (tEnd - tDispatch) * 1000.0 / freq;
            return defer;
        }
    }

    // #2296 — calibration (ShallowBandBudget.Calibrate): synthetic frames of the frame's
    // shader with the periodicity check off and the step counter on, over the frame's
    // first rows, every pixel interior (CalibrationView), so every pixel runs to the cap.
    // Each is one dispatch, timed alone and waited for; the frame's own dispatches rebind
    // everything and overwrite every output after it (a masked frame never calibrates).
    private void CalibrateShallow(long shaderKey, Params frame, int width, int height, FractalKind kind,
        bool useColorPath, bool useTrap, int waveThreads)
    {
        bool wave = waveThreads > 0;
        var view = ShallowBandBudget.CalibrationView((int)kind, frame.Param0);
        int variant = MandelbrotKernelSource.VariantKey((int)kind, GpuPeriodicity.Off) | MandelbrotKernelSource.CountStepsBit;
        var p = frame;
        p.CXHi = (float)view.CenterX; p.CXLo = (float)(view.CenterX - (float)view.CenterX);
        p.CYHi = (float)view.CenterY; p.CYLo = (float)(view.CenterY - (float)view.CenterY);
        p.ScaleHi = (float)view.Scale; p.ScaleLo = (float)(view.Scale - (float)view.Scale);
        p.Param0 = view.Param0; p.Param1 = view.Param1;
        p.UsePerRow = 0;
        p.WarpStrength = 0f;
        (p.RowBase, p.Band) = (0, 0);
        var shape = Shape(GpuGroupShapes.SlotEscape);
        try
        {
            ShallowBudget.Calibrate(shaderKey, width, ShallowBandBudget.CalibrationRows(width, height), (rows, cap) =>
            {
                p.MaxIter = cap;
                p.BandRows = rows;
                var shader = useColorPath ? PaletteShader(_activePaletteId!, variant) : BaseShader(variant);
                var mapped = _ctx.Map(_paramsBuf, 0, Vortice.Direct3D11.MapMode.WriteDiscard, MapFlags.None);
                unsafe { *(Params*)mapped.DataPointer = p; }
                _ctx.Unmap(_paramsBuf, 0);
                _ctx.CSSetShader(shader);
                _ctx.CSSetConstantBuffer(0, _paramsBuf);
                _ctx.CSSetUnorderedAccessView(0, _iterUav);
                _ctx.CSSetUnorderedAccessView(1, _smoothUav);
                _ctx.CSSetUnorderedAccessView(2, _finalZDUav);
                if (useColorPath) _ctx.CSSetUnorderedAccessView(3, _colorUav);
                if (useTrap) _ctx.CSSetUnorderedAccessView(4, _trapUav);
                EnsureWorkBuffer(MandelbrotKernelSource.ShallowWorkSlots + 1);
                _ctx.ClearUnorderedAccessView(_workUav!, new Vortice.Mathematics.Int4(0, 0, 0, 0));
                _ctx.CSSetUnorderedAccessView(5, _workUav);

                _timer.BeginFrame();
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                _timer.Begin();
                if (wave) _ctx.Dispatch(GpuWavefront.Groups((long)rows * width, shape.Threads, waveThreads), 1, 1);
                else _ctx.Dispatch(shape.GroupsX(width), shape.GroupsY(rows), 1);
                _timer.Mark(GpuStage.Dispatch);
                CopyStepSlots();
                long steps = ReadStepSlots();   // waits for the dispatch
                double wallMs = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                var times = _timer.EndFrame();
                if (_device.DeviceRemovedReason.Failure)
                    throw new InvalidOperationException($"GPU device removed during calibration ({_device.DeviceRemovedReason})");
                return new ShallowBandBudget.CalibrationSample(steps, times?.DispatchMs, wallMs);
            });
        }
        finally
        {
            _ctx.CSUnsetUnorderedAccessView(5);
            _ctx.CSUnsetUnorderedAccessView(0);
            _ctx.CSUnsetUnorderedAccessView(1);
            _ctx.CSUnsetUnorderedAccessView(2);
            if (useColorPath) _ctx.CSUnsetUnorderedAccessView(3);
            if (useTrap) _ctx.CSUnsetUnorderedAccessView(4);
        }
    }

    // #2296 — the shallow step counter: copy its slots to a small staging buffer after
    // the frame's dispatches; read (and sum) them after the frame's other reads, when the
    // GPU has finished and the Map does not wait.
    private void CopyStepSlots()
    {
        const int bytes = MandelbrotKernelSource.ShallowWorkSlots * sizeof(uint);
        _workStaging ??= _device.CreateBuffer(new BufferDescription
        {
            ByteWidth = bytes, BindFlags = BindFlags.None, Usage = ResourceUsage.Staging,
            CPUAccessFlags = CpuAccessFlags.Read,
        });
        _ctx.CopySubresourceRegion(_workStaging, 0, 0, 0, 0, _workBuf!, 0, new Vortice.Mathematics.Box(0, 0, 0, bytes, 1, 1));
    }

    private long ReadStepSlots()
    {
        var map = _ctx.Map(_workStaging!, 0, Vortice.Direct3D11.MapMode.Read, MapFlags.None);
        try
        {
            long units = 0;
            unsafe
            {
                uint* w = (uint*)map.DataPointer;
                for (int i = 0; i < MandelbrotKernelSource.ShallowWorkSlots; i++) units += w[i];
            }
            return units << MandelbrotKernelSource.ShallowWorkUnitShift;
        }
        finally { _ctx.Unmap(_workStaging!, 0); }
    }

    // ── V6 (#82): deep-zoom GPU perturbation ─────────────────────────────────

    /// <summary>Whether this D3D device can run the double perturbation kernel
    /// — i.e. advertises <c>DoublePrecisionFloatShaderOps</c>. Queried once and
    /// cached. The calculator gates its GPU-perturbation dispatch on this so a
    /// device without FP64 shader ops falls back to the CPU deep path.</summary>
    public string BackendLabel => "D3D11";

    /// <summary>#1457 — the DXGI adapter this kernel's device runs on.</summary>
    public string? DeviceName => _deviceName ??= AdapterName();
    private string? _deviceName;

    private string? AdapterName()
    {
        try
        {
            using var dxgi = _device.QueryInterface<Vortice.DXGI.IDXGIDevice>();
            using var adapter = dxgi.GetAdapter();
            string name = adapter.Description.Description.Trim();
            return name.Length == 0 ? null : name;
        }
        catch { return null; }
    }

    public bool SupportsPerturbation
    {
        get
        {
            if (_fp64 < 0)
            {
                try
                {
                    var d = _device.CheckFeatureSupport<FeatureDataDoubles>(Feature.Doubles);
                    _fp64 = d.DoublePrecisionFloatShaderOps ? 1 : 0;
                }
                catch { _fp64 = 0; }
            }
            return _fp64 == 1;
        }
    }

    /// <summary>Deep-zoom perturbation dispatch. Runs the double δ-rebased loop
    /// (MandelbrotKernelSource.BuildPerturb, entry CSPerturb — the same HLSL the
    /// Vulkan backend runs) over a CPU-built Hi-limb reference orbit, writing
    /// back iter/smooth/finalZD exactly like <see cref="Run"/>. Colour stays on
    /// the CPU (the calculator's FillAuxAndColorHP pass consumes finalZD).</summary>
    public void RunPerturb(
        int width, int height,
        double scale, int maxIter, double escapeRadius2,
        double offsetX0, double offsetY0,
        double[] refZr, double[] refZi, int refLen,
        int[] iterDst, float[] smoothDst,
        float[] finalZrDst, float[] finalZiDst,
        float[] finalDrDst, float[] finalDiDst)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(MandelbrotGpuKernel));
        if (!SupportsPerturbation)
            throw new NotSupportedException("D3D device has no DoublePrecisionFloatShaderOps — cannot run the perturbation kernel.");
        if (width <= 0 || height <= 0) return;
        if (refLen < 1) throw new ArgumentException("reference orbit is empty", nameof(refLen));
        if (refZr.Length < refLen || refZi.Length < refLen)
            throw new ArgumentException("reference-orbit arrays shorter than refLen");

        lock (_d3dGate)
        {
            EnsureShape(GpuGroupShapes.SlotPerturb);   // #1339
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            BeginFrameTiming();   // #1329
            EnsureOutputBuffers(width, height, iterDst);      // shares iter/smooth/finalZD UAVs (u0/u1/u2)
            EnsurePerturbParamsBuffer();
            EnsureRefOrbitBuffers(refLen);
            EnsurePerturbPeriodicity();   // #1805
            _csPerturb ??= CompileShaped(GpuGroupShapes.SlotPerturb, MandelbrotKernelSource.BuildPerturb(_perturbPeriodicity), label: $"perturb-p{_perturbPeriodicity}",
                entryPoint: MandelbrotKernelSource.PerturbEntryPoint);

            // Upload the reference orbit (Hi-limb doubles) into t0/t1.
            UploadDoubles(_refZrBuf!, refZr, refLen);
            UploadDoubles(_refZiBuf!, refZi, refLen);

            bool wave = GpuWavefront.UsePerturb;   // #1340
            LastFrameWavefront = wave;
            var p = new PerturbParams
            {
                Width = width, Height = height, MaxIter = maxIter, RefLen = refLen,
                Scale = scale, EscapeR2 = escapeRadius2, OffX0 = offsetX0, OffY0 = offsetY0,
                RowBase = 0, Pad0 = wave ? 1 : 0,   // gWave
            };

            DispatchPerturbBands(Shape(GpuGroupShapes.SlotPerturb), width, height, maxIter, srvCount: 2, "", () =>
            {
                _ctx.CSSetShader(_csPerturb);
                _ctx.CSSetShaderResource(0, _refZrSrv);   // t0
                _ctx.CSSetShaderResource(1, _refZiSrv);   // t1
            }, (rowBase, rows, band) =>
            {
                p.RowBase = rowBase;
                p.Pad1 = rows;   // gBandRows
                p.Pad2 = band;   // gBand
                var mapped = _ctx.Map(_perturbParamsBuf!, 0, Vortice.Direct3D11.MapMode.WriteDiscard, MapFlags.None);
                unsafe { *(PerturbParams*)mapped.DataPointer = p; }
                _ctx.Unmap(_perturbParamsBuf!, 0);
                _ctx.CSSetConstantBuffer(0, _perturbParamsBuf);   // re-bind after WriteDiscard rename
            }, wave: wave, mask: ActiveMask(width, height));   // #1394
            ReadPerturbOutputs(width * height, t0, iterDst, smoothDst, finalZrDst, finalZiDst, finalDrDst, finalDiDst,
                mask: ActiveMask(width, height));
        }
    }

    // ── #1331 fp32 deep-zoom perturbation (scaled fp32 / float-exp) ──────────────

    // 48 bytes, no doubles: the HLSL PerturbFxParams cbuffer.
    [StructLayout(LayoutKind.Sequential)]
    private struct PerturbFxParams
    {
        public float ScaleM; public int ScaleE; public float OffX0, OffY0;
        public int Width, Height, MaxIter, RefLen, RowBase;
        public float EscapeR2;
        public int Wave, BandRows, Band;   // #1384 (Wave / BandRows were Pad0 / Pad1)
        public float ScaleML, OffX0L, OffY0L;   // #2030: the two-float kernels' low words (were Pad0..2): 64 bytes
    }

    private ID3D11ComputeShader? _csPerturbFx, _csPerturbF32;
    private ID3D11ComputeShader? _csPerturbFx2, _csPerturbF32x2, _csFloat2Check;   // #2030: two-float

    /// <summary>#1805 — test / probe hook: take the float-exp entry even where the
    /// scaled-fp32 one applies (as VulkanComputeKernel.ForceFloatExpEntry).</summary>
    [ThreadStatic] public static bool ForceFloatExpEntry;

    /// <summary>#2030 — probe hook: <see cref="RunPerturbFloat2"/> runs the arithmetic check
    /// (GpuFloat2Check) instead of a frame.</summary>
    [ThreadStatic] public static bool RunFloat2CheckEntry;

    // #1805 — the GpuPeriodicity mode the deep shaders (_csPerturb, _csPerturbSa,
    // _csPerturbFx, _csPerturbF32) were compiled for; a change rebuilds them.
    private int _perturbPeriodicity = -1;

    private void EnsurePerturbPeriodicity()
    {
        int mode = GpuPeriodicity.Mode;
        if (mode == _perturbPeriodicity) return;
        try { _csPerturb?.Dispose(); } catch { }
        try { _csPerturbSa?.Dispose(); } catch { }
        try { _csPerturbFx?.Dispose(); } catch { }
        try { _csPerturbF32?.Dispose(); } catch { }
        try { _csPerturbFx2?.Dispose(); } catch { }   // #2030
        try { _csPerturbF32x2?.Dispose(); } catch { }
        _csPerturb = _csPerturbSa = _csPerturbFx = _csPerturbF32 = _csPerturbFx2 = _csPerturbF32x2 = null;
        _perturbPeriodicity = mode;
    }
    private ID3D11Buffer? _fxParamsBuf, _fxRefZBuf;
    private ID3D11ShaderResourceView? _fxRefZSrv;
    private int _fxRefAlloc;
    private ID3D11Buffer? _f2RefZBuf;   // #2030
    private ID3D11ShaderResourceView? _f2RefZSrv;
    private int _f2RefAlloc;

    /// <summary>#1331 — the fp32 kernels need no double shader ops.</summary>
    public bool SupportsPerturbationFloatExp => true;

    // #1331 — the reference orbit as float2 (t0 of the float-exp kernels); #1664 shares it.
    private void UploadFxRefOrbit(double[] refZr, double[] refZi, int refLen)
    {
        EnsureFloatRefBuffer(ref _fxRefZBuf, ref _fxRefZSrv, ref _fxRefAlloc, refLen, 2);
        var zm = _ctx.Map(_fxRefZBuf!, 0, Vortice.Direct3D11.MapMode.WriteDiscard, MapFlags.None);
        unsafe
        {
            float* dst = (float*)zm.DataPointer;
            for (int i = 0; i < refLen; i++) { dst[2 * i] = (float)refZr[i]; dst[2 * i + 1] = (float)refZi[i]; }
        }
        _ctx.Unmap(_fxRefZBuf!, 0);
    }

    // #2030 — the reference orbit as float4: high words (re, im), low words (re, im).
    private void UploadFloat2RefOrbit(double[] refZr, double[] refZi, int refLen)
    {
        EnsureFloatRefBuffer(ref _f2RefZBuf, ref _f2RefZSrv, ref _f2RefAlloc, refLen, 4);
        var zm = _ctx.Map(_f2RefZBuf!, 0, Vortice.Direct3D11.MapMode.WriteDiscard, MapFlags.None);
        unsafe
        {
            float* dst = (float*)zm.DataPointer;
            for (int i = 0; i < refLen; i++, dst += 4)
            {
                (dst[0], dst[2]) = GpuFloat2.Split(refZr[i]);
                (dst[1], dst[3]) = GpuFloat2.Split(refZi[i]);
            }
        }
        _ctx.Unmap(_f2RefZBuf!, 0);
    }

    // A dynamic structured buffer of refLen × floats words, grown as needed.
    private void EnsureFloatRefBuffer(ref ID3D11Buffer? buf, ref ID3D11ShaderResourceView? srv, ref int alloc, int refLen, int floats)
    {
        if (buf != null && alloc >= refLen) return;
        srv?.Dispose();
        buf?.Dispose();
        buf = _device.CreateBuffer(new BufferDescription
        {
            ByteWidth = (uint)(refLen * floats * sizeof(float)),
            BindFlags = BindFlags.ShaderResource,
            Usage = ResourceUsage.Dynamic,
            CPUAccessFlags = CpuAccessFlags.Write,
            MiscFlags = ResourceOptionFlags.BufferStructured,
            StructureByteStride = (uint)(floats * sizeof(float)),
        });
        srv = _device.CreateShaderResourceView(buf, new ShaderResourceViewDescription
        {
            Format = Vortice.DXGI.Format.Unknown,
            ViewDimension = Vortice.Direct3D.ShaderResourceViewDimension.Buffer,
            Buffer = new BufferShaderResourceView { FirstElement = 0, NumElements = (uint)refLen },
        });
        alloc = refLen;
    }

    /// <summary>#1331 — the last fp32 frame ran the scaled-fp32 entry (not float-exp).</summary>
    public bool LastPerturbFloatExpWasScaledF32 { get; private set; }

    /// <summary>#1331 — <see cref="RunPerturb"/> on the fp32 kernels
    /// (MandelbrotKernelSource.BuildPerturbFloatExp): scaled fp32 while the pixel
    /// scale is in float range, float-exp deeper. Same outputs and bands.</summary>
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
        if (_disposed) throw new ObjectDisposedException(nameof(MandelbrotGpuKernel));
        if (width <= 0 || height <= 0) return;
        if (refLen < 1) throw new ArgumentException("reference orbit is empty", nameof(refLen));
        if (refZr.Length < refLen || refZi.Length < refLen)
            throw new ArgumentException("reference-orbit arrays shorter than refLen");
        if (!(scale > 0) || !double.IsFinite(scale)) throw new ArgumentOutOfRangeException(nameof(scale));

        lock (_d3dGate)
        {
            EnsureShape(GpuGroupShapes.SlotPerturbFp32);   // #1339
            EnsurePerturbPeriodicity();   // #1805
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            BeginFrameTiming();   // #1329
            EnsureOutputBuffers(width, height, iterDst);
            _fxParamsBuf ??= _device.CreateBuffer(new BufferDescription(
                byteWidth: 64, bindFlags: BindFlags.ConstantBuffer,   // #1384
                usage: ResourceUsage.Dynamic, cpuAccessFlags: CpuAccessFlags.Write));
            if (f2) UploadFloat2RefOrbit(refZr, refZi, refLen);   // #2030
            else UploadFxRefOrbit(refZr, refZi, refLen);

            int e = Math.ILogB(scale);
            float m = (float)Math.ScaleB(scale, -e);
            bool f32 = e >= MandelbrotKernelSource.PerturbF32MinScaleExponent && !ForceFloatExpEntry;
            LastPerturbFloatExpWasScaledF32 = f32;
            var cs = f2 && RunFloat2CheckEntry
                ? _csFloat2Check ??= CompileShaped(GpuGroupShapes.SlotPerturbFp32, Float2KernelSource.BuildPerturb(), label: "float2-check",
                    entryPoint: Float2KernelSource.CheckEntryPoint)
                : f2
                ? f32
                    ? _csPerturbF32x2 ??= CompileShaped(GpuGroupShapes.SlotPerturbFp32, Float2KernelSource.BuildPerturb(_perturbPeriodicity), label: $"perturb-f32x2-p{_perturbPeriodicity}",
                        entryPoint: MandelbrotKernelSource.PerturbF32EntryPoint)
                    : _csPerturbFx2 ??= CompileShaped(GpuGroupShapes.SlotPerturbFp32, Float2KernelSource.BuildPerturb(_perturbPeriodicity), label: $"perturb-fx2-p{_perturbPeriodicity}",
                        entryPoint: MandelbrotKernelSource.PerturbFxEntryPoint)
                : f32
                ? _csPerturbF32 ??= CompileShaped(GpuGroupShapes.SlotPerturbFp32, MandelbrotKernelSource.BuildPerturbFloatExp(_perturbPeriodicity), label: $"perturb-f32-p{_perturbPeriodicity}",
                    entryPoint: MandelbrotKernelSource.PerturbF32EntryPoint)
                : _csPerturbFx ??= CompileShaped(GpuGroupShapes.SlotPerturbFp32, MandelbrotKernelSource.BuildPerturbFloatExp(_perturbPeriodicity), label: $"perturb-fx-p{_perturbPeriodicity}",
                    entryPoint: MandelbrotKernelSource.PerturbFxEntryPoint);
            var p = new PerturbFxParams
            {
                ScaleM = m, ScaleE = e, OffX0 = (float)offsetX0, OffY0 = (float)offsetY0,
                Width = width, Height = height, MaxIter = maxIter, RefLen = refLen,
                EscapeR2 = (float)escapeRadius2,
            };
            if (f2)
            {
                (p.ScaleM, p.ScaleML) = GpuFloat2.Split(Math.ScaleB(scale, -e));
                (p.OffX0, p.OffX0L) = GpuFloat2.Split(offsetX0);
                (p.OffY0, p.OffY0L) = GpuFloat2.Split(offsetY0);
            }
            bool wave = GpuWavefront.UsePerturb;   // #1384
            LastFrameWavefront = wave;
            p.Wave = wave ? 1 : 0;
            DispatchPerturbBands(Shape(GpuGroupShapes.SlotPerturbFp32), width, height, maxIter, srvCount: 1,
                (f32 ? " (scaled fp32" : " (float-exp") + (f2 ? "x2)" : ")"), () =>
            {
                _ctx.CSSetShader(cs);
                _ctx.CSSetShaderResource(0, f2 ? _f2RefZSrv : _fxRefZSrv);   // t0
            }, (rowBase, rows, band) =>
            {
                p.RowBase = rowBase;
                p.BandRows = rows;
                p.Band = band;
                var mapped = _ctx.Map(_fxParamsBuf!, 0, Vortice.Direct3D11.MapMode.WriteDiscard, MapFlags.None);
                unsafe { *(PerturbFxParams*)mapped.DataPointer = p; }
                _ctx.Unmap(_fxParamsBuf!, 0);
                _ctx.CSSetConstantBuffer(0, _fxParamsBuf);
            }, wave: wave, mask: ActiveMask(width, height));   // #1394
            ReadPerturbOutputs(width * height, t0, iterDst, smoothDst, finalZrDst, finalZiDst, finalDrDst, finalDiDst,
                mask: ActiveMask(width, height));
        }
    }

    // ── #838 / G4.7 Buddhabrot sample pass ───────────────────────────────────────

    // 64 bytes: 11 ints, 3 floats, 1 int, 1 float — the HLSL BuddhaParams cbuffer byte-for-byte.
    [StructLayout(LayoutKind.Sequential)]
    private struct BuddhaParams
    {
        public int Width, Height, MaxOrbit, InSet, Low, Mid, Hd;
        public uint Seed, Batch, ThreadBase, ThreadCount;
        public float Scale, MidX, MidY;
        public int MinIter;      // #1218
        public float Pad1;
    }

    private ID3D11ComputeShader? _csBuddha;
    private ID3D11Buffer? _buddhaParamsBuf;
    private ID3D11Buffer? _buddhaHitsBuf;
    private ID3D11Buffer? _buddhaHitsStaging;
    private ID3D11UnorderedAccessView? _buddhaHitsUav;
    private ID3D11Query? _buddhaDone;
    private int _buddhaHitsAlloc;

    /// <summary>#838 / G4.7 — the uniform Buddhabrot sample pass is plain float.</summary>
    public bool SupportsBuddhabrot => true;

    /// <summary>#838 / G4.7 — one Buddhabrot uniform sample batch
    /// (BuddhaKernelSource, the same HLSL Vulkan runs): clear the device histogram,
    /// run the samples in adaptive TDR-sized dispatches (BuddhaKernelSource.Plan;
    /// each Flushed and waited on through an event query, the shared D3D gate held
    /// per dispatch so presentation can run between them), then add the three bands
    /// into the caller's arrays.</summary>
    public void RunBuddhaBatch(in GpuBuddhaBatch b, uint[] hitsR, uint[] hitsG, uint[] hitsB)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(MandelbrotGpuKernel));
        int n = b.Width * b.Height;
        if (n <= 0 || b.Samples <= 0) return;
        if (hitsR.Length < n || hitsG.Length < n || hitsB.Length < n)
            throw new ArgumentException("hit arrays shorter than width * height");

        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        lock (_d3dGate)
        {
            _csBuddha ??= CompileShader(BuddhaKernelSource.Build(), label: "buddha", entryPoint: BuddhaKernelSource.EntryPoint);
            _buddhaParamsBuf ??= _device.CreateBuffer(new BufferDescription(
                byteWidth: 64, bindFlags: BindFlags.ConstantBuffer,
                usage: ResourceUsage.Dynamic, cpuAccessFlags: CpuAccessFlags.Write));
            _buddhaDone ??= _device.CreateQuery(new QueryDescription(QueryType.Event));
            EnsureBuddhaHits(n * 3);
            _ctx.ClearUnorderedAccessView(_buddhaHitsUav!, new Vortice.Mathematics.Int4(0, 0, 0, 0));
            BeginFrameTiming();   // #1329
        }

        var p = new BuddhaParams
        {
            Width = b.Width, Height = b.Height, MaxOrbit = b.MaxOrbit, InSet = b.InSet ? 1 : 0,
            Low = b.Low, Mid = b.Mid, Hd = b.HighDefinition ? 1 : 0,
            Seed = b.Seed, Batch = (uint)b.Batch, ThreadCount = (uint)b.Samples,
            Scale = (float)b.Scale, MidX = (float)b.MidX, MidY = (float)b.MidY,
            MinIter = b.MinIter,
        };
        BuddhaKernelSource.Plan(b.Samples, b.MaxOrbit, (baseT, count) =>
        {
            lock (_d3dGate)
            {
                long tChunk = System.Diagnostics.Stopwatch.GetTimestamp();
                var pl = p;
                pl.ThreadBase = (uint)baseT;
                var mapped = _ctx.Map(_buddhaParamsBuf!, 0, Vortice.Direct3D11.MapMode.WriteDiscard, MapFlags.None);
                unsafe { *(BuddhaParams*)mapped.DataPointer = pl; }
                _ctx.Unmap(_buddhaParamsBuf!, 0);
                _ctx.CSSetShader(_csBuddha);
                _ctx.CSSetConstantBuffer(0, _buddhaParamsBuf);
                _ctx.CSSetUnorderedAccessView(0, _buddhaHitsUav);
                _timer.Begin();
                _ctx.Dispatch((uint)((count + BuddhaKernelSource.GroupSize - 1) / BuddhaKernelSource.GroupSize), 1, 1);
                _timer.Mark(GpuStage.Dispatch);
                _ctx.CSUnsetUnorderedAccessView(0);
                // One GPU packet per dispatch (TDR); wait for it so the next is sized
                // from a real time.
                _ctx.End(_buddhaDone!);
                _ctx.Flush();
                while (_ctx.GetData(_buddhaDone!, IntPtr.Zero, 0, AsyncGetDataFlags.None).Code != 0)   // S_FALSE until done
                    System.Threading.Thread.Yield();
                return (System.Diagnostics.Stopwatch.GetTimestamp() - tChunk) * 1000.0
                       / System.Diagnostics.Stopwatch.Frequency;
            }
        });

        long tDispatch = System.Diagnostics.Stopwatch.GetTimestamp();
        lock (_d3dGate)
        {
            _timer.Begin();
            _ctx.CopyResource(_buddhaHitsStaging!, _buddhaHitsBuf!);
            _timer.Mark(GpuStage.CopyOut);
            var map = _ctx.Map(_buddhaHitsStaging!, 0, Vortice.Direct3D11.MapMode.Read, MapFlags.None);
            try
            {
                unsafe
                {
                    uint* src = (uint*)map.DataPointer;
                    for (int i = 0; i < n; i++)
                    {
                        hitsR[i] += src[i];
                        hitsG[i] += src[n + i];
                        hitsB[i] += src[2 * n + i];
                    }
                }
            }
            finally { _ctx.Unmap(_buddhaHitsStaging!, 0); }
            LastGpuStageTimes = _timer.EndFrame();
        }
        long tEnd = System.Diagnostics.Stopwatch.GetTimestamp();
        double freq = System.Diagnostics.Stopwatch.Frequency;
        LastDispatchMs = (tDispatch - t0) * 1000.0 / freq;
        LastReadbackMs = (tEnd - tDispatch) * 1000.0 / freq;
    }

    private void EnsureBuddhaHits(int uints)
    {
        if (_buddhaHitsBuf != null && _buddhaHitsAlloc == uints) return;
        _buddhaHitsUav?.Dispose();
        _buddhaHitsBuf?.Dispose();
        _buddhaHitsStaging?.Dispose();
        _buddhaHitsBuf = _device.CreateBuffer(new BufferDescription
        {
            ByteWidth = (uint)(uints * sizeof(uint)),
            BindFlags = BindFlags.UnorderedAccess,
            Usage = ResourceUsage.Default,
            MiscFlags = ResourceOptionFlags.BufferStructured,
            StructureByteStride = sizeof(uint),
        });
        _buddhaHitsStaging = _device.CreateBuffer(new BufferDescription
        {
            ByteWidth = (uint)(uints * sizeof(uint)),
            Usage = ResourceUsage.Staging,
            CPUAccessFlags = CpuAccessFlags.Read,
            BindFlags = BindFlags.None,
            MiscFlags = ResourceOptionFlags.None,
            StructureByteStride = 0,
        });
        _buddhaHitsUav = _device.CreateUnorderedAccessView(_buddhaHitsBuf, new UnorderedAccessViewDescription
        {
            Format = Vortice.DXGI.Format.Unknown,
            ViewDimension = UnorderedAccessViewDimension.Buffer,
            Buffer = new BufferUnorderedAccessView { FirstElement = 0, NumElements = (uint)uints },
        });
        _buddhaHitsAlloc = uints;
    }

    /// <summary>#607 / G4.6 — the orbit kernel's double work is the plain kernel's;
    /// its sampling is float.</summary>
    public bool SupportsPerturbationOrbit => SupportsPerturbation;

    /// <summary>#607 / G4.6 — deep-zoom perturbation with orbit accumulation
    /// (MandelbrotKernelSource.BuildPerturbOrbit, one shader per mask). Same band
    /// tiling, too-slow abort and readback as <see cref="RunPerturb"/>, plus the
    /// gOrbit means (u3).</summary>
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
        if (_disposed) throw new ObjectDisposedException(nameof(MandelbrotGpuKernel));
        if (!SupportsPerturbation)
            throw new NotSupportedException("D3D device has no DoublePrecisionFloatShaderOps — cannot run the orbit perturbation kernel.");
        orbitMask &= MandelbrotKernelSource.OrbAll;
        int stride = MandelbrotKernelSource.PerturbOrbitStride(orbitMask);
        if (stride == 0) throw new ArgumentException("no orbit inputs in the mask", nameof(orbitMask));
        if (width <= 0 || height <= 0) return;
        if (refLen < 1) throw new ArgumentException("reference orbit is empty", nameof(refLen));
        if (refZr.Length < refLen || refZi.Length < refLen)
            throw new ArgumentException("reference-orbit arrays shorter than refLen");
        int n = width * height;
        if (orbitDst.Length < n * stride) throw new ArgumentException("orbitDst shorter than width * height * stride", nameof(orbitDst));

        lock (_d3dGate)
        {
            EnsureShape(GpuGroupShapes.SlotPerturb);   // #1339
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            BeginFrameTiming();   // #1329
            EnsureOutputBuffers(width, height, iterDst);
            EnsurePerturbParamsBuffer();
            EnsureRefOrbitBuffers(refLen);
            EnsureOrbitOutBuffers(n * stride);
            int per = GpuPeriodicity.Mode;   // #1368: the periodicity variant
            int key = orbitMask | (per << 24);
            if (!_csPerturbOrbit.TryGetValue(key, out var cs))
            {
                cs = CompileShaped(GpuGroupShapes.SlotPerturb, MandelbrotKernelSource.BuildPerturbOrbit(orbitMask, per), label: $"perturb-orbit-{orbitMask:X}-p{per}",
                    entryPoint: MandelbrotKernelSource.PerturbOrbitEntryPoint);
                _csPerturbOrbit[key] = cs;
            }

            UploadDoubles(_refZrBuf!, refZr, refLen);
            UploadDoubles(_refZiBuf!, refZi, refLen);

            bool wave = GpuWavefront.UsePerturb;   // #1384
            LastFrameWavefront = wave;
            var p = new PerturbOrbitParams
            {
                Width = width, Height = height, MaxIter = maxIter, RefLen = refLen,
                Scale = scale, EscapeR2 = escapeRadius2, OffX0 = offsetX0, OffY0 = offsetY0,
                RowBase = 0, CRe = (float)centerRe, CIm = (float)centerIm, Wave = wave ? 1 : 0,
            };

            DispatchPerturbBands(Shape(GpuGroupShapes.SlotPerturb), width, height, maxIter, srvCount: 2, " (orbit)", () =>
            {
                _ctx.CSSetShader(cs);
                _ctx.CSSetShaderResource(0, _refZrSrv);
                _ctx.CSSetShaderResource(1, _refZiSrv);
                _ctx.CSSetUnorderedAccessView(3, _orbitOutUav);   // u3 (unbound by DispatchPerturbBands)
            }, (rowBase, rows, band) =>
            {
                p.RowBase = rowBase;
                p.BandRows = rows;
                p.Band = band;
                var mapped = _ctx.Map(_perturbParamsBuf!, 0, Vortice.Direct3D11.MapMode.WriteDiscard, MapFlags.None);
                unsafe { *(PerturbOrbitParams*)mapped.DataPointer = p; }
                _ctx.Unmap(_perturbParamsBuf!, 0);
                _ctx.CSSetConstantBuffer(0, _perturbParamsBuf);
            }, uavCount: 4, wave: wave, workSlot: 4);   // #1384: gWork at u4 (u3 = gOrbit)
            ReadPerturbOutputs(n, t0, iterDst, smoothDst, finalZrDst, finalZiDst, finalDrDst, finalDiDst,
                () => _ctx.CopyResource(_orbitOutStaging, _orbitOutBuf));

            var map = _ctx.Map(_orbitOutStaging!, 0, Vortice.Direct3D11.MapMode.Read, MapFlags.None);
            try
            {
                unsafe { new ReadOnlySpan<float>((void*)map.DataPointer, n * stride).CopyTo(orbitDst); }
            }
            finally { _ctx.Unmap(_orbitOutStaging!, 0); }
        }
    }

    // #607 / G4.6 — orbit perturbation shaders (one per mask) + the gOrbit output.
    private readonly Dictionary<int, ID3D11ComputeShader> _csPerturbOrbit = new();
    private ID3D11Buffer? _orbitOutBuf;
    private ID3D11Buffer? _orbitOutStaging;
    private ID3D11UnorderedAccessView? _orbitOutUav;
    private int _orbitOutAllocFloats;

    private void EnsureOrbitOutBuffers(int floats)
    {
        if (_orbitOutBuf != null && _orbitOutAllocFloats >= floats) return;
        _orbitOutUav?.Dispose();
        _orbitOutBuf?.Dispose();
        _orbitOutStaging?.Dispose();
        _orbitOutBuf = _device.CreateBuffer(new BufferDescription
        {
            ByteWidth = (uint)(floats * sizeof(float)),
            BindFlags = BindFlags.UnorderedAccess,
            Usage = ResourceUsage.Default,
            MiscFlags = ResourceOptionFlags.BufferStructured,
            StructureByteStride = sizeof(float),
        });
        _orbitOutStaging = _device.CreateBuffer(new BufferDescription
        {
            ByteWidth = (uint)(floats * sizeof(float)),
            Usage = ResourceUsage.Staging,
            CPUAccessFlags = CpuAccessFlags.Read,
            BindFlags = BindFlags.None,
            MiscFlags = ResourceOptionFlags.None,
            StructureByteStride = 0,
        });
        _orbitOutUav = _device.CreateUnorderedAccessView(_orbitOutBuf, new UnorderedAccessViewDescription
        {
            Format = Vortice.DXGI.Format.Unknown,
            ViewDimension = UnorderedAccessViewDimension.Buffer,
            Buffer = new BufferUnorderedAccessView { FirstElement = 0, NumElements = (uint)floats },
        });
        _orbitOutAllocFloats = floats;
    }

    /// <summary>#88 / G4.5 — the SA kernel needs only the double ops the plain one
    /// does (squared-magnitude FindSkip, no double sqrt / division).</summary>
    public bool SupportsPerturbationSA => SupportsPerturbation;

    /// <summary>#88 / G4.5 — deep-zoom perturbation with the Series-Approximation
    /// prelude (MandelbrotKernelSource.BuildPerturbSA, entry CSPerturbSA — the same
    /// HLSL the Vulkan backend runs): per pixel FindSkip → k, δ_k, dz_k from the
    /// uploaded coefficients, then the rebased δ loop from k. Same band tiling,
    /// too-slow abort and readback as <see cref="RunPerturb"/>.</summary>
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
        if (_disposed) throw new ObjectDisposedException(nameof(MandelbrotGpuKernel));
        if (!SupportsPerturbation)
            throw new NotSupportedException("D3D device has no DoublePrecisionFloatShaderOps — cannot run the SA perturbation kernel.");
        if (blaCoeffs == null || blaCoeffs.Length < 5) blaLevels = 0;   // #88 / G4.5b
        if (width <= 0 || height <= 0) return;
        if (refLen < 1) throw new ArgumentException("reference orbit is empty", nameof(refLen));
        if (refZr.Length < refLen || refZi.Length < refLen)
            throw new ArgumentException("reference-orbit arrays shorter than refLen");
        int coeffLen = aR.Length;   // SA arrays are refLen + 1 long
        if (coeffLen < refLen + 1)
            throw new ArgumentException("SA coefficient arrays shorter than refLen + 1");

        lock (_d3dGate)
        {
            EnsureShape(GpuGroupShapes.SlotPerturb);   // #1339
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            BeginFrameTiming();   // #1329
            EnsureOutputBuffers(width, height, iterDst);
            EnsureRefOrbitBuffers(refLen);
            EnsureSaBuffers(coeffLen);
            EnsurePerturbPeriodicity();   // #1805
            _csPerturbSa ??= CompileShaped(GpuGroupShapes.SlotPerturb, MandelbrotKernelSource.BuildPerturbSA(_perturbPeriodicity), label: $"perturb-sa-p{_perturbPeriodicity}",
                entryPoint: MandelbrotKernelSource.PerturbSaEntryPoint);

            UploadDoubles(_refZrBuf!, refZr, refLen);
            UploadDoubles(_refZiBuf!, refZi, refLen);
            var coeffs = new[] { aR, aI, bR, bI, cR, cI, dR, dI };
            for (int i = 0; i < 8; i++) UploadDoubles(_saBufs[i]!, coeffs[i], coeffLen);
            EnsureBlaBuffer(blaLevels > 0 ? blaCoeffs!.Length : 5);
            if (blaLevels > 0) UploadDoubles(_blaBuf!, blaCoeffs!, blaCoeffs!.Length);

            var p = new PerturbSaParams
            {
                Width = width, Height = height, MaxIter = maxIter, RefLen = refLen,
                Scale = scale, EscapeR2 = escapeRadius2, OffX0 = offsetX0, OffY0 = offsetY0,
                SaTol = saTolerance, SafeMax = safeMax, RowBase = 0,
                BlaLevels = blaLevels,
            };

            bool wave = GpuWavefront.UsePerturb;   // #1340
            LastFrameWavefront = wave;
            p.Wave = wave ? 1 : 0;
            DispatchPerturbBands(Shape(GpuGroupShapes.SlotPerturb), width, height, maxIter, srvCount: 11, blaLevels > 0 ? " (SA+BLA)" : " (SA)", () =>
            {
                _ctx.CSSetShader(_csPerturbSa);
                _ctx.CSSetShaderResource(0, _refZrSrv);   // t0
                _ctx.CSSetShaderResource(1, _refZiSrv);   // t1
                for (int i = 0; i < 8; i++) _ctx.CSSetShaderResource((uint)(2 + i), _saSrvs[i]);   // t2..t9
                _ctx.CSSetShaderResource(10, _blaSrv);                                              // t10 (BLA)
            }, (rowBase, rows, band) =>
            {
                p.RowBase = rowBase;
                p.BandRows = rows;
                p.Band = band;
                var mapped = _ctx.Map(_saParamsBuf!, 0, Vortice.Direct3D11.MapMode.WriteDiscard, MapFlags.None);
                unsafe { *(PerturbSaParams*)mapped.DataPointer = p; }
                _ctx.Unmap(_saParamsBuf!, 0);
                _ctx.CSSetConstantBuffer(0, _saParamsBuf);
            }, wave: wave, mask: ActiveMask(width, height));   // #1394
            ReadPerturbOutputs(width * height, t0, iterDst, smoothDst, finalZrDst, finalZiDst, finalDrDst, finalDiDst,
                mask: ActiveMask(width, height));
        }
    }

    // ── #1630 (epic #1623, S7) — the LA stage perturbation kernel ─────────────────

    // #1661 — on with fp64 (FF_D3D_LA=0 turns it off). It was gated off after #1630: on a
    // GeForce GT 710 the kernel hung the device (TDR, even on an 8x8 frame). The cause
    // was a livelock in the kernel's plain tail (LaKernelSource, the j > 0 test), not
    // the driver: design doc §4.6.
    private static readonly bool s_laAllowed = Environment.GetEnvironmentVariable("FF_D3D_LA") != "0";
    public bool SupportsPerturbationLa => SupportsPerturbation && s_laAllowed;

    /// <summary>This assembly's <see cref="FracturingFog.Rendering.LaKernelSource.SkewPlainMagnitudesForTests"/>
    /// (the Vulkan assembly links its own copy of the type), for --gpulaprobe.</summary>
    public static bool LaSkewPlainMagnitudesForTests
    {
        get => FracturingFog.Rendering.LaKernelSource.SkewPlainMagnitudesForTests;
        set => FracturingFog.Rendering.LaKernelSource.SkewPlainMagnitudesForTests = value;
    }

    // 12 doubles then 12 ints: LaKernelSource's PerturbParams cbuffer, 144 bytes.
    [StructLayout(LayoutKind.Sequential, Size = 144)]
    private struct LaParams
    {
        public double Scale, EscapeR2, OffX0, OffY0, AtThrC, AtEsc2, AtRefCR, AtRefCI, AtCR, AtCI, AtInvZR, AtInvZI;
        public int Width, Height, MaxIter, RefLen, RowBase, Stages, AtLen, MaxLen, Wave, BandRows, Band, Periodicity;
    }

    private ID3D11Buffer? _laParamsBuf;
    private ID3D11ComputeShader? _csPerturbLa;
    private ID3D11Buffer? _laStepBuf, _laIntBuf;
    private ID3D11ShaderResourceView? _laStepSrv, _laIntSrv;
    private int _laStepAlloc, _laIntAlloc;

    private void EnsureStructured(ref ID3D11Buffer? buf, ref ID3D11ShaderResourceView? srv, ref int alloc, int count, int stride)
    {
        if (buf != null && alloc >= count) return;
        srv?.Dispose();
        buf?.Dispose();
        buf = _device.CreateBuffer(new BufferDescription
        {
            ByteWidth = (uint)(count * stride),
            BindFlags = BindFlags.ShaderResource,
            Usage = ResourceUsage.Dynamic,
            CPUAccessFlags = CpuAccessFlags.Write,
            MiscFlags = ResourceOptionFlags.BufferStructured,
            StructureByteStride = (uint)stride,
        });
        srv = _device.CreateShaderResourceView(buf, new ShaderResourceViewDescription
        {
            Format = Vortice.DXGI.Format.Unknown,
            ViewDimension = Vortice.Direct3D.ShaderResourceViewDimension.Buffer,
            Buffer = new BufferShaderResourceView { FirstElement = 0, NumElements = (uint)count },
        });
        alloc = count;
    }

    private void UploadUInts(ID3D11Buffer buf, uint[] src)
    {
        var m = _ctx.Map(buf, 0, Vortice.Direct3D11.MapMode.WriteDiscard, MapFlags.None);
        unsafe
        {
            uint* dst = (uint*)m.DataPointer;
            fixed (uint* s = src) { for (int i = 0; i < src.Length; i++) dst[i] = s[i]; }
        }
        _ctx.Unmap(buf, 0);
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
        if (_disposed) throw new ObjectDisposedException(nameof(MandelbrotGpuKernel));
        if (!SupportsPerturbation)
            throw new NotSupportedException("D3D device has no DoublePrecisionFloatShaderOps — cannot run the LA perturbation kernel.");
        if (width <= 0 || height <= 0) return;
        if (refLen < 1) throw new ArgumentException("reference orbit is empty", nameof(refLen));
        if (stages < 1 || laInts.Length < 2 * stages || laSteps.Length < 8) throw new ArgumentException("empty LA table");

        lock (_d3dGate)
        {
            EnsureShape(GpuGroupShapes.SlotPerturb);
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            BeginFrameTiming();
            EnsureOutputBuffers(width, height, iterDst);
            EnsureRefOrbitBuffers(refLen);
            _laParamsBuf ??= _device.CreateBuffer(new BufferDescription(
                byteWidth: 144, bindFlags: BindFlags.ConstantBuffer,
                usage: ResourceUsage.Dynamic, cpuAccessFlags: CpuAccessFlags.Write));
            EnsureStructured(ref _laStepBuf, ref _laStepSrv, ref _laStepAlloc, laSteps.Length, sizeof(double));
            EnsureStructured(ref _laIntBuf, ref _laIntSrv, ref _laIntAlloc, laInts.Length, sizeof(uint));
            _csPerturbLa ??= CompileShaped(GpuGroupShapes.SlotPerturb, FracturingFog.Rendering.LaKernelSource.Build(), label: "perturb-la",
                entryPoint: FracturingFog.Rendering.LaKernelSource.EntryPoint);

            UploadDoubles(_refZrBuf!, refZr, refLen);
            UploadDoubles(_refZiBuf!, refZi, refLen);
            UploadDoubles(_laStepBuf!, laSteps, laSteps.Length);
            UploadUInts(_laIntBuf!, laInts);

            var p = new LaParams
            {
                Scale = scale, EscapeR2 = escapeRadius2, OffX0 = offsetX0, OffY0 = offsetY0,
                AtThrC = at.ThrC, AtEsc2 = at.Esc2, AtRefCR = at.RefCRe, AtRefCI = at.RefCIm,
                AtCR = at.CRe, AtCI = at.CIm, AtInvZR = at.InvZRe, AtInvZI = at.InvZIm,
                Width = width, Height = height, MaxIter = maxIter, RefLen = refLen, RowBase = 0,
                Stages = stages, AtLen = at.Len, MaxLen = GpuLaInts.MaxLen(laInts, stages), Periodicity = GpuPeriodicity.Mode,
            };

            bool wave = GpuWavefront.UsePerturb;
            LastFrameWavefront = wave;
            p.Wave = wave ? 1 : 0;
            DispatchPerturbBands(Shape(GpuGroupShapes.SlotPerturb), width, height, maxIter, srvCount: 4, " (LA)", () =>
            {
                _ctx.CSSetShader(_csPerturbLa);
                _ctx.CSSetShaderResource(0, _refZrSrv);   // t0
                _ctx.CSSetShaderResource(1, _refZiSrv);   // t1
                _ctx.CSSetShaderResource(2, _laStepSrv);  // t2
                _ctx.CSSetShaderResource(3, _laIntSrv);   // t3
            }, (rowBase, rows, band) =>
            {
                p.RowBase = rowBase;
                p.BandRows = rows;
                p.Band = band;
                var mapped = _ctx.Map(_laParamsBuf!, 0, Vortice.Direct3D11.MapMode.WriteDiscard, MapFlags.None);
                unsafe { *(LaParams*)mapped.DataPointer = p; }
                _ctx.Unmap(_laParamsBuf!, 0);
                _ctx.CSSetConstantBuffer(0, _laParamsBuf);
            }, wave: wave, mask: ActiveMask(width, height));   // #1394
            ReadPerturbOutputs(width * height, t0, iterDst, smoothDst, finalZrDst, finalZiDst, finalDrDst, finalDiDst,
                mask: ActiveMask(width, height));
        }
    }

    // ── #1664 — the LA stages on the float-exp kernel ───────────────────────────

    private ID3D11Buffer? _laFxParamsBuf;
    private ID3D11ComputeShader? _csPerturbLaFx;
    private ID3D11Buffer? _laFxStepBuf;
    private ID3D11ShaderResourceView? _laFxStepSrv;
    private int _laFxStepAlloc;
    private ID3D11Buffer? _laFxRefBuf, _laFxRefExpBuf;          // #1887; #1819: mantissas (two-float), exponents
    private ID3D11ShaderResourceView? _laFxRefSrv, _laFxRefExpSrv;
    private int _laFxRefAlloc, _laFxRefExpAlloc;

    /// <summary>#1664 — needs no double shader ops. Under the same D3D11 gate as the fp64
    /// LA kernel (#1661).</summary>
    public bool SupportsPerturbationLaFloatExp => s_laAllowed;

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
        if (_disposed) throw new ObjectDisposedException(nameof(MandelbrotGpuKernel));
        if (width <= 0 || height <= 0) return;
        if (refLen < 1) throw new ArgumentException("reference orbit is empty", nameof(refLen));
        if (refZr.Length < refLen || refZi.Length < refLen)
            throw new ArgumentException("reference-orbit arrays shorter than refLen");
        if (stages < 1 || laInts.Length < 2 * stages || laStepsFx.Length < FracturingFog.Rendering.LaKernelSource.StepWordsFloatExp)
            throw new ArgumentException("empty LA table");
        var p = GpuLaFxParams.Make(width, height, scale, maxIter, escapeRadius2, offsetX0, offsetY0, refLen, stages, at, scaleExp2);
        p.MaxLen = GpuLaInts.MaxLen(laInts, stages);
        p.Periodicity = GpuPeriodicity.Mode;   // #1809

        lock (_d3dGate)
        {
            EnsureShape(GpuGroupShapes.SlotPerturbFp32);
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            BeginFrameTiming();
            EnsureOutputBuffers(width, height, iterDst);
            // #1887 — the reference with an exponent per entry (its own buffers: the plain
            // fp32 kernels keep the float ones). #1819 — two-float mantissas.
            var (refM, refE) = FracturingFog.Rendering.LaKernelSource.PackRefFloatExp(refZr, refZi, refLen);
            EnsureStructured(ref _laFxRefBuf, ref _laFxRefSrv, ref _laFxRefAlloc, refLen, 4 * sizeof(uint));
            EnsureStructured(ref _laFxRefExpBuf, ref _laFxRefExpSrv, ref _laFxRefExpAlloc, refLen, sizeof(uint));
            UploadUInts(_laFxRefBuf!, refM);
            UploadUInts(_laFxRefExpBuf!, refE);
            _laFxParamsBuf ??= _device.CreateBuffer(new BufferDescription(
                byteWidth: GpuLaFxParams.Bytes, bindFlags: BindFlags.ConstantBuffer,
                usage: ResourceUsage.Dynamic, cpuAccessFlags: CpuAccessFlags.Write));
            EnsureStructured(ref _laFxStepBuf, ref _laFxStepSrv, ref _laFxStepAlloc, laStepsFx.Length / 4, 4 * sizeof(uint));
            EnsureStructured(ref _laIntBuf, ref _laIntSrv, ref _laIntAlloc, laInts.Length, sizeof(uint));
            _csPerturbLaFx ??= CompileShaped(GpuGroupShapes.SlotPerturbFp32, FracturingFog.Rendering.LaKernelSource.BuildFloatExp(), label: "perturb-la-fx",
                entryPoint: FracturingFog.Rendering.LaKernelSource.FloatExpEntryPoint);
            UploadUInts(_laFxStepBuf!, laStepsFx);
            UploadUInts(_laIntBuf!, laInts);

            bool wave = GpuWavefront.UsePerturb;
            LastFrameWavefront = wave;
            p.Wave = wave ? 1 : 0;
            DispatchPerturbBands(Shape(GpuGroupShapes.SlotPerturbFp32), width, height, maxIter, srvCount: 4, " (LA, float-exp)", () =>
            {
                _ctx.CSSetShader(_csPerturbLaFx);
                _ctx.CSSetShaderResource(0, _laFxRefSrv);     // t0
                _ctx.CSSetShaderResource(1, _laFxRefExpSrv);  // t1
                _ctx.CSSetShaderResource(2, _laFxStepSrv);  // t2
                _ctx.CSSetShaderResource(3, _laIntSrv);     // t3
            }, (rowBase, rows, band) =>
            {
                p.RowBase = rowBase;
                p.BandRows = rows;
                p.Band = band;
                var mapped = _ctx.Map(_laFxParamsBuf!, 0, Vortice.Direct3D11.MapMode.WriteDiscard, MapFlags.None);
                unsafe { *(GpuLaFxParams*)mapped.DataPointer = p; }
                _ctx.Unmap(_laFxParamsBuf!, 0);
                _ctx.CSSetConstantBuffer(0, _laFxParamsBuf);
            }, wave: wave, mask: ActiveMask(width, height));   // #1394
            ReadPerturbOutputs(width * height, t0, iterDst, smoothDst, finalZrDst, finalZiDst, finalDrDst, finalDiDst,
                mask: ActiveMask(width, height));
        }
    }

    /// <summary>TDR row-band tiling for the perturbation kernels. <paramref name="bind"/>
    /// binds the shader and its SRVs (and any extra UAV); <paramref name="writeParams"/>
    /// uploads the band's cbuffer. A deep-zoom full-image dispatch runs long enough on a
    /// weak-FP64 GPU to trip the OS watchdog (DXGI_ERROR_DEVICE_REMOVED), which also
    /// kills the shared present device, so each band is Flushed as its own packet.
    /// Band 0 is waited on and timed: if the extrapolated frame is too slow (weak FP64)
    /// it throws the too-slow marker so the caller drops to the CPU deep path.
    /// <paramref name="workSlot"/>: the UAV register of the wavefront counters (u3;
    /// the orbit kernel's is u4, #1384).
    /// <para>#1318 — the shared D3D gate is released while the GPU runs a band, so a
    /// present from another thread (the selection outline, an overlay repaint) gets in
    /// between bands instead of waiting for the whole frame. Each band is followed by an
    /// event query; once <see cref="PerturbBandLookahead"/> bands are queued, the next
    /// band waits for the oldest one, polling the query with the gate released (the
    /// immediate context is only touched under the gate). A present therefore queues
    /// behind at most the bands already submitted. Every band re-binds its state, since
    /// a present in between may have changed the context's.</para></summary>
    private void DispatchPerturbBands(GpuGroupShape shape, int width, int height, int maxIter, int srvCount, string label,
        Action bind, Action<int, int, int> writeParams, int uavCount = 3, bool wave = false, int workSlot = 3,
        GpuPixelMask? mask = null)
    {
        if (mask != null) BindMask(mask);   // #1394 — uploads it (re-bound per band below)

        // #1394 — with a mask, a band's budget counts only its marked pixels.
        var bands = MandelbrotKernelSource.PerturbBands(width, height, maxIter, shape.Y, mask?.Words);
        int bandCount = bands.Length;
        if (wave)
        {
            // #1340: one counter per band (gWork[band], u3 / u4), all zeroed up front.
            EnsureWorkBuffer(bandCount);
            _ctx.ClearUnorderedAccessView(_workUav!, new Vortice.Mathematics.Int4(0, 0, 0, 0));
            uavCount = Math.Max(uavCount, workSlot + 1);
        }

        void Bind()
        {
            bind();
            _ctx.CSSetUnorderedAccessView(0, _iterUav);
            _ctx.CSSetUnorderedAccessView(1, _smoothUav);
            _ctx.CSSetUnorderedAccessView(2, _finalZDUav);
            if (wave) _ctx.CSSetUnorderedAccessView((uint)workSlot, _workUav);
            if (mask != null) _ctx.CSSetShaderResource(MaskSlot, _maskSrv);
        }
        void Unbind()
        {
            for (int i = 0; i < uavCount; i++) _ctx.CSUnsetUnorderedAccessView((uint)i);   // u3: the orbit variant (#607)
            for (int i = 0; i < srvCount; i++) _ctx.CSSetShaderResource((uint)i, null);
            if (mask != null) _ctx.CSSetShaderResource(MaskSlot, null);
        }

        EnsureBandEvents();
        int lookahead = PerturbBandLookahead >= 0 ? Math.Min(PerturbBandLookahead, BandEvents - 1) : 1;
        LastPerturbBandCount = bandCount;
        // #2012 — band 0 is always waited on (lookahead); band 1 too while the too-slow
        // guard is on, so the estimate isn't band 0's alone.
        int timed = MandelbrotKernelSource.PerturbBudgetMs > 0 ? MandelbrotKernelSource.PerturbTimedBands(bandCount) : Math.Min(bandCount - 1, 1);
        long tStart = 0;
        double band0Ms = 0, band1Ms = 0;
        double bandMs = 0;     // #2206: the time per band, from the last waits
        long tWaited = 0;
        for (int bandIndex = 0; bandIndex < bandCount; bandIndex++)
        {
            var (rowBase, rows) = bands[bandIndex];
            Bind();
            writeParams(rowBase, rows, bandIndex);

            long tBand = System.Diagnostics.Stopwatch.GetTimestamp();
            _timer.Begin();
            if (wave) _ctx.Dispatch(GpuWavefront.PerturbGroups(rows * width, shape.Threads), 1, 1);
            else _ctx.Dispatch(shape.GroupsX(width), shape.GroupsY(rows), 1);
            _timer.Mark(GpuStage.Dispatch);
            Unbind();   // leave the context clean for whoever gets the gate next
            _ctx.End(_bandDone![bandIndex % BandEvents]);
            _ctx.Flush();   // submit this band as its own GPU packet (resets the TDR clock)

            // Perf-fallback: the timed bands are waited on -> real GPU times (#2012: bands 0 and 1).
            if (bandIndex == 0) tStart = tBand;
            if (bandIndex < timed)
            {
                WaitBand(_bandDone[bandIndex % BandEvents], queuedMs: 0);   // nothing queued behind it: don't oversleep
                long now = System.Diagnostics.Stopwatch.GetTimestamp();
                double ms = (now - tBand) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                double elapsed = (now - tStart) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                if (bandIndex == 0) band0Ms = ms; else band1Ms = ms;
                if (MandelbrotKernelSource.PerturbTooSlowAfter(bandIndex, band0Ms, band1Ms, elapsed, bandCount))
                    throw new TimeoutException(MandelbrotKernelSource.PerturbTooSlowMessage(band0Ms, band1Ms, timed, bandCount, label));
                if (PerturbBandLookahead < 0) lookahead = AutoLookahead(bandIndex == 0 ? band0Ms : Math.Min(band0Ms, band1Ms));
                LastPerturbLookahead = lookahead;
                bandMs = bandIndex == 0 ? band0Ms : Math.Min(band0Ms, band1Ms);
                tWaited = now;
            }
            else if (bandIndex >= lookahead)
            {
                // Keep at most lookahead + 1 queued (0: one band at a time).
                WaitBand(_bandDone[(bandIndex - lookahead) % BandEvents], lookahead * bandMs);
                // #2206 — the queue ran since the last wait, so the time between two waits is
                // a band's: later bands may be far shorter than the timed ones (or longer).
                long now = System.Diagnostics.Stopwatch.GetTimestamp();
                if (bandIndex - lookahead >= timed) bandMs = (now - tWaited) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                tWaited = now;
            }
        }
        WaitBand(_bandDone![(bandCount - 1) % BandEvents], queuedMs: 0);   // the readback below then finds the GPU idle
    }

    /// <summary>#1318 — bands queued ahead of the one the CPU waits for; a present waits
    /// for at most lookahead + 1 bands. 0 = each band waited on before the next is
    /// submitted (a bubble per band). -1 (default) = <see cref="AutoLookahead"/> from
    /// band 0's time. Test / probe hook.</summary>
    public static int PerturbBandLookahead = -1;

    /// <summary>#1318 — the GPU work kept queued ahead of the wait (ms). The wait polled
    /// with Sleep(1), which on Windows can take a whole ~15.6 ms timer tick: with less
    /// queued than that the GPU ran dry between short bands (68 bands of ~9 ms on a
    /// GT 710: +14 % wall time at one band ahead). Bands under ~5 ms never got there,
    /// <see cref="BandEvents"/> being the most that are queued: see <see cref="WaitBand"/>
    /// (#2206).</summary>
    public const double QueueTargetMs = 32.0;

    /// <summary>#1318 — bands to keep queued for bands of <paramref name="bandMs"/>:
    /// enough for <see cref="QueueTargetMs"/>, at least 1.</summary>
    public static int AutoLookahead(double bandMs)
        => (int)Math.Clamp(Math.Ceiling(QueueTargetMs / Math.Max(bandMs, 0.1)), 1, BandEvents - 1);

    /// <summary>#1318 — the lookahead the last multi-band deep frame used.</summary>
    public int LastPerturbLookahead { get; private set; }

    /// <summary>#1318 — the perturbation bands of the last deep frame.</summary>
    public int LastPerturbBandCount { get; private set; }

    private ShortSleep? _sleep;
    private bool _sleepTried;

    private const int BandEvents = 8;   // > the largest lookahead used
    private ID3D11Query[]? _bandDone;

    private void EnsureBandEvents()
    {
        if (_bandDone != null) return;
        _bandDone = new ID3D11Query[BandEvents];
        for (int i = 0; i < BandEvents; i++) _bandDone[i] = _device.CreateQuery(new QueryDescription(QueryType.Event));
    }

    /// <summary>#1318 — wait until <paramref name="done"/> (an ended event query) is
    /// reached, polling it under the shared gate and releasing the gate between polls,
    /// so another thread can present meanwhile. Called with the gate held (once); it is
    /// held again on return. A lost device ends the wait (the readback then throws);
    /// a kernel disposed meanwhile (the host rebuilds kernels under the gate) throws.
    /// <para>#2206 — <paramref name="queuedMs"/>: the GPU work queued behind the band waited
    /// for. The wait must end before that runs out, or the GPU idles. Thread.Sleep(1) can
    /// take a whole ~15.6 ms Windows timer tick: 135 bands of 0.17 ms on an RTX 5080, eight
    /// queued at a time, made a 22.7 ms frame take 218 ms. So the wait sleeps on a
    /// high-resolution timer (<see cref="ShortSleep"/>), and polls with Thread.Yield alone
    /// when less is queued than that sleep may take (band 0, the last band, a fast GPU's
    /// short bands). Without such a timer (before Windows 10 1803) it is Sleep(1) or
    /// Yield by the same rule (<see cref="GpuBandWaits"/>).</para></summary>
    private void WaitBand(ID3D11Query done, double queuedMs)
    {
        if (!_sleepTried) { _sleepTried = true; _sleep = ShortSleep.Create(); }
        var wait = GpuBandWaits.For(_sleep != null, queuedMs);
        for (int polls = 0; ; polls++)
        {
            var r = _ctx.GetData(done, IntPtr.Zero, 0, AsyncGetDataFlags.None);
            if (r.Code == 0 || r.Failure) return;   // S_FALSE until the GPU reaches it
            System.Threading.Monitor.Exit(_d3dGate);
            try
            {
                if (polls < 16 || wait == GpuBandWait.Spin) System.Threading.Thread.Yield();
                else if (wait == GpuBandWait.Tick) System.Threading.Thread.Sleep(1);
                else if (!_sleep!.Sleep(GpuBandWaits.ShortSleepMs)) wait = GpuBandWait.Spin;   // the timer failed
            }
            finally { System.Threading.Monitor.Enter(_d3dGate); }
            if (_disposed) throw new ObjectDisposedException(nameof(MandelbrotGpuKernel), "disposed during a deep frame");
        }
    }

    /// <summary>Copy the perturbation outputs (iter / smooth / finalZD) back to the
    /// caller's arrays and record the dispatch / readback timings.</summary>
    private void ReadPerturbOutputs(int n, long t0, int[] iterDst, float[] smoothDst,
        float[] finalZrDst, float[] finalZiDst, float[] finalDrDst, float[] finalDiDst,
        Action? extraCopies = null, GpuPixelMask? mask = null)
    {
        if (extraCopies == null && mask == null && ShadeProgram(n) is { } shader)   // #2028
        {
            ShadePerturbOutputs(DeepShade!, shader, n, t0, iterDst, smoothDst, finalZrDst, finalZiDst, finalDrDst, finalDiDst);
            return;
        }
        {
            _timer.Begin();
            CopyAux(GpuAuxOutputs.All);
            extraCopies?.Invoke();   // #607 orbit means
            _timer.Mark(GpuStage.CopyOut);

            long tDispatch = System.Diagnostics.Stopwatch.GetTimestamp();
            MapAux(GpuAuxOutputs.All, n, iterDst, smoothDst, finalZrDst, finalZiDst, finalDrDst, finalDiDst, mask);

            LastGpuStageTimes = _timer.EndFrame();
            long tEnd = System.Diagnostics.Stopwatch.GetTimestamp();
            double freq = System.Diagnostics.Stopwatch.Frequency;
            LastDispatchMs = (tDispatch - t0) * 1000.0 / freq;
            LastReadbackMs = (tEnd - tDispatch) * 1000.0 / freq;
        }
    }

    // ── #2028: the deep frame's colours on the GPU (GpuDeepShade) ────────────────

    // By PaletteId; null = it didn't compile (the CPU colours that theme's deep frames).
    private readonly Dictionary<string, ID3D11ComputeShader?> _shadeByPalette = new(StringComparer.Ordinal);
    private ID3D11Buffer? _shadeParams, _shadeStats, _shadeStatsStaging;
    private ID3D11UnorderedAccessView? _shadeStatsUav;
    private ID3D11ShaderResourceView? _finalZDSrv;

    public bool SupportsDeepShade => true;

    /// <summary>#2028 — see <see cref="IGpuKernel.DeepShade"/>.</summary>
    public GpuDeepShade? DeepShade { get; set; }

    public bool PrepareDeepShade(FracturingFog.Interefaces.IGpuHlslPalette palette)
    {
        string id = palette.PaletteId ?? "";
        if (id.Length == 0) return false;
        lock (_d3dGate)
        {
            if (_disposed) return false;
            if (_shadeByPalette.TryGetValue(id, out var known)) return known != null;
            ID3D11ComputeShader? cs = null;
            try
            {
                if (DeepShadeKernelSource.Build(palette.HlslPrelude, palette.HlslPaletteBody) is { } hlsl)
                    cs = CompileShader(hlsl, label: $"deepshade.{id}", DeepShadeKernelSource.EntryPoint);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"[MandelbrotGpuKernel] palette '{id}' deep colour pass compile failed; staying on the CPU: {ex.Message}");
            }
            _shadeByPalette[id] = cs;
            return cs != null;
        }
    }

    // The shader of the active request, when it asks for this dispatch.
    private ID3D11ComputeShader? ShadeProgram(int n)
        => DeepShade is { } s && s.Matches(n) ? _shadeByPalette.GetValueOrDefault(s.Palette.PaletteId) : null;

    private void EnsureShadeBuffers()
    {
        _finalZDSrv ??= OutputSrv(_finalZDBuf);
        _iterSrv ??= OutputSrv(_iterBuf);
        if (_shadeStatsUav != null) return;
        const uint bytes = GpuDeepShade.StatWords * sizeof(uint);
        _shadeParams = _device.CreateBuffer(new BufferDescription(GpuDeepShade.ConstantBytes, BindFlags.ConstantBuffer,
            ResourceUsage.Dynamic, CpuAccessFlags.Write));
        _shadeStats = _device.CreateBuffer(new BufferDescription
        {
            ByteWidth = bytes, BindFlags = BindFlags.UnorderedAccess, Usage = ResourceUsage.Default,
            MiscFlags = ResourceOptionFlags.BufferStructured, StructureByteStride = sizeof(uint),
        });
        _shadeStatsStaging = _device.CreateBuffer(new BufferDescription
        {
            ByteWidth = bytes, Usage = ResourceUsage.Staging, CPUAccessFlags = CpuAccessFlags.Read,
        });
        _shadeStatsUav = _device.CreateUnorderedAccessView(_shadeStats, new UnorderedAccessViewDescription
        {
            Format = Vortice.DXGI.Format.Unknown,
            ViewDimension = UnorderedAccessViewDimension.Buffer,
            Buffer = new BufferUnorderedAccessView { FirstElement = 0, NumElements = GpuDeepShade.StatWords, Flags = 0 },
        });
    }

    /// <summary>The colour pass over the frame's iterations and final z / dz, then only the
    /// colours read back; the inputs stay pending (<see cref="ReadDeferred"/>).</summary>
    private unsafe void ShadePerturbOutputs(GpuDeepShade s, ID3D11ComputeShader shader, int n, long t0,
        int[] iterDst, float[] smoothDst, float[] finalZrDst, float[] finalZiDst, float[] finalDrDst, float[] finalDiDst)
    {
        EnsureColorBuffers(n);
        EnsureShadeBuffers();
        var mapped = _ctx.Map(_shadeParams!, 0, Vortice.Direct3D11.MapMode.WriteDiscard, MapFlags.None);
        *(GpuDeepShade.Constants*)mapped.DataPointer = s.ToConstants();
        _ctx.Unmap(_shadeParams!, 0);
        _ctx.ClearUnorderedAccessView(_shadeStatsUav!, new Vortice.Mathematics.Int4(0, 0, 0, 0));
        _timer.Begin();
        _ctx.CSSetShader(shader);
        _ctx.CSSetConstantBuffer(0, _shadeParams);
        _ctx.CSSetShaderResource(0, _iterSrv);
        _ctx.CSSetShaderResource(1, _finalZDSrv);
        _ctx.CSSetUnorderedAccessView(0, _shadeStatsUav);
        _ctx.CSSetUnorderedAccessView(3, _colorUav);
        _ctx.Dispatch(s.GroupsX, s.GroupsY, 1);
        _ctx.CSUnsetUnorderedAccessView(3);
        _ctx.CSUnsetUnorderedAccessView(0);
        _ctx.CSUnsetShaderResource(1);
        _ctx.CSUnsetShaderResource(0);
        _timer.Mark(GpuStage.Dispatch);
        _ctx.CopyResource(_colorStaging!, _colorBuf!);
        _ctx.CopyResource(_shadeStatsStaging!, _shadeStats!);
        _timer.Mark(GpuStage.CopyOut);

        long tDispatch = System.Diagnostics.Stopwatch.GetTimestamp();
        var colours = _ctx.Map(_colorStaging!, 0, Vortice.Direct3D11.MapMode.Read, MapFlags.None);
        try { new ReadOnlySpan<uint>((void*)colours.DataPointer, n).CopyTo(s.ColorDst); }
        finally { _ctx.Unmap(_colorStaging!, 0); }
        var stats = _ctx.Map(_shadeStatsStaging!, 0, Vortice.Direct3D11.MapMode.Read, MapFlags.None);
        try { s.Complete(new ReadOnlySpan<uint>((void*)stats.DataPointer, GpuDeepShade.StatWords)); }
        finally { _ctx.Unmap(_shadeStatsStaging!, 0); }

        _defIter = iterDst; _defSmooth = smoothDst;
        _defZr = finalZrDst; _defZi = finalZiDst; _defDr = finalDrDst; _defDi = finalDiDst;
        _defN = n;
        _defPending = GpuAuxOutputs.Iterations | GpuAuxOutputs.FinalZ;

        LastGpuStageTimes = _timer.EndFrame();
        long tEnd = System.Diagnostics.Stopwatch.GetTimestamp();
        double freq = System.Diagnostics.Stopwatch.Frequency;
        LastDispatchMs = (tDispatch - t0) * 1000.0 / freq;
        LastReadbackMs = (tEnd - tDispatch) * 1000.0 / freq;
    }

    // #88 / G4.5 — SA cbuffer (b0 of CSPerturbSA): 5 doubles then 10 ints = 80 bytes,
    // byte-for-byte the HLSL PerturbParams in BuildPerturbSA (and the Vulkan blob).
    [StructLayout(LayoutKind.Sequential)]
    private struct PerturbSaParams
    {
        public double Scale, EscapeR2, OffX0, OffY0, SaTol;
        public int Width, Height, MaxIter, RefLen, RowBase, SafeMax, BlaLevels;   // BlaLevels: G4.5b (was Pad0)
        public int Wave, BandRows, Band;   // #1340 (were Pad1..Pad3)
    }

    // SA coefficient SRVs t2..t9: A, B, C, D (re, im each), length refLen + 1.
    private readonly ID3D11Buffer?[] _saBufs = new ID3D11Buffer?[8];
    private readonly ID3D11ShaderResourceView?[] _saSrvs = new ID3D11ShaderResourceView?[8];
    private int _saAllocLen;
    private ID3D11Buffer? _saParamsBuf;
    private ID3D11ComputeShader? _csPerturbSa;

    // #88 / G4.5b — the flattened BLA table (t10); a 5-double placeholder without BLA.
    private ID3D11Buffer? _blaBuf;
    private ID3D11ShaderResourceView? _blaSrv;
    private int _blaAllocLen;

    private void EnsureBlaBuffer(int doubles)
    {
        if (_blaBuf != null && _blaAllocLen >= doubles) return;
        _blaSrv?.Dispose();
        _blaBuf?.Dispose();
        _blaBuf = _device.CreateBuffer(new BufferDescription
        {
            ByteWidth = (uint)(doubles * sizeof(double)),
            BindFlags = BindFlags.ShaderResource,
            Usage = ResourceUsage.Dynamic,
            CPUAccessFlags = CpuAccessFlags.Write,
            MiscFlags = ResourceOptionFlags.BufferStructured,
            StructureByteStride = sizeof(double),
        });
        _blaSrv = _device.CreateShaderResourceView(_blaBuf, new ShaderResourceViewDescription
        {
            Format = Vortice.DXGI.Format.Unknown,
            ViewDimension = Vortice.Direct3D.ShaderResourceViewDimension.Buffer,
            Buffer = new BufferShaderResourceView { FirstElement = 0, NumElements = (uint)doubles },
        });
        _blaAllocLen = doubles;
    }

    private void EnsureSaBuffers(int coeffLen)
    {
        _saParamsBuf ??= _device.CreateBuffer(new BufferDescription(
            byteWidth: 80, bindFlags: BindFlags.ConstantBuffer,
            usage: ResourceUsage.Dynamic, cpuAccessFlags: CpuAccessFlags.Write));
        if (_saBufs[0] != null && _saAllocLen >= coeffLen) return;
        for (int i = 0; i < 8; i++) { _saSrvs[i]?.Dispose(); _saBufs[i]?.Dispose(); }
        var desc = new BufferDescription
        {
            ByteWidth = (uint)(coeffLen * sizeof(double)),
            BindFlags = BindFlags.ShaderResource,
            Usage = ResourceUsage.Dynamic,
            CPUAccessFlags = CpuAccessFlags.Write,
            MiscFlags = ResourceOptionFlags.BufferStructured,
            StructureByteStride = sizeof(double),
        };
        var srvDesc = new ShaderResourceViewDescription
        {
            Format = Vortice.DXGI.Format.Unknown,
            ViewDimension = Vortice.Direct3D.ShaderResourceViewDimension.Buffer,
            Buffer = new BufferShaderResourceView { FirstElement = 0, NumElements = (uint)coeffLen },
        };
        for (int i = 0; i < 8; i++)
        {
            _saBufs[i] = _device.CreateBuffer(desc);
            _saSrvs[i] = _device.CreateShaderResourceView(_saBufs[i]!, srvDesc);
        }
        _saAllocLen = coeffLen;
    }

    private void EnsurePerturbParamsBuffer()
    {
        if (_perturbParamsBuf != null) return;
        var desc = new BufferDescription(
            byteWidth: 80,      // #1384: the orbit kernel's 80-byte cbuffer; CSPerturb reads 64
            bindFlags: BindFlags.ConstantBuffer,
            usage: ResourceUsage.Dynamic,
            cpuAccessFlags: CpuAccessFlags.Write);
        _perturbParamsBuf = _device.CreateBuffer(desc);
    }

    private void EnsureRefOrbitBuffers(int refLen)
    {
        if (_refZrBuf != null && _refAllocLen >= refLen) return;
        _refZrSrv?.Dispose();
        _refZiSrv?.Dispose();
        _refZrBuf?.Dispose();
        _refZiBuf?.Dispose();

        var desc = new BufferDescription
        {
            ByteWidth = (uint)(refLen * sizeof(double)),
            BindFlags = BindFlags.ShaderResource,
            Usage = ResourceUsage.Dynamic,
            CPUAccessFlags = CpuAccessFlags.Write,
            MiscFlags = ResourceOptionFlags.BufferStructured,
            StructureByteStride = sizeof(double),
        };
        _refZrBuf = _device.CreateBuffer(desc);
        _refZiBuf = _device.CreateBuffer(desc);

        var srvDesc = new ShaderResourceViewDescription
        {
            Format = Vortice.DXGI.Format.Unknown,
            ViewDimension = Vortice.Direct3D.ShaderResourceViewDimension.Buffer,
            Buffer = new BufferShaderResourceView { FirstElement = 0, NumElements = (uint)refLen },
        };
        _refZrSrv = _device.CreateShaderResourceView(_refZrBuf, srvDesc);
        _refZiSrv = _device.CreateShaderResourceView(_refZiBuf, srvDesc);
        _refAllocLen = refLen;
    }

    private void UploadDoubles(ID3D11Buffer buf, double[] src, int count)
    {
        var m = _ctx.Map(buf, 0, Vortice.Direct3D11.MapMode.WriteDiscard, MapFlags.None);
        unsafe
        {
            double* dst = (double*)m.DataPointer;
            fixed (double* s = src) { for (int i = 0; i < count; i++) dst[i] = s[i]; }
        }
        _ctx.Unmap(buf, 0);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ClearDeferred();   // #1332 — a pending frame's GPU data goes with the device
        if (_bandDone != null) foreach (var q in _bandDone) { try { q.Dispose(); } catch { } }   // #1318
        _sleep?.Dispose();   // #2206 (a wait in flight keeps its handle, then sees _disposed)
        try { _csAnyEscaped?.Dispose(); } catch { }
        try { _workUav?.Dispose(); } catch { }
        try { _workBuf?.Dispose(); } catch { }
        try { _workStaging?.Dispose(); } catch { }
        try { _escUav?.Dispose(); } catch { }
        try { _escBuf?.Dispose(); } catch { }
        try { _escStaging?.Dispose(); } catch { }
        try { _escParams?.Dispose(); } catch { }
        try { _iterSrv?.Dispose(); } catch { }
        try { _refZrSrv?.Dispose(); } catch { }
        try { _refZiSrv?.Dispose(); } catch { }
        try { _refZrBuf?.Dispose(); } catch { }
        try { _refZiBuf?.Dispose(); } catch { }
        try { _perturbParamsBuf?.Dispose(); } catch { }
        try { _csPerturb?.Dispose(); } catch { }
        try { _csPerturbSa?.Dispose(); } catch { }
        try { _csPerturbLa?.Dispose(); _laParamsBuf?.Dispose(); _laStepSrv?.Dispose(); _laStepBuf?.Dispose(); _laIntSrv?.Dispose(); _laIntBuf?.Dispose(); } catch { }   // #1630
        foreach (var cs in _csPerturbOrbit.Values) { try { cs.Dispose(); } catch { } }   // #607
        try { _csBuddha?.Dispose(); } catch { }   // #838
        try { _buddhaParamsBuf?.Dispose(); } catch { }
        try { _buddhaHitsUav?.Dispose(); } catch { }
        try { _buddhaHitsBuf?.Dispose(); } catch { }
        try { _buddhaHitsStaging?.Dispose(); } catch { }
        try { _buddhaDone?.Dispose(); } catch { }
        try { _timer.Dispose(); } catch { }   // #1329
        try { _csPerturbFx?.Dispose(); } catch { }   // #1331
        try { _csPerturbLaFx?.Dispose(); _laFxParamsBuf?.Dispose(); _laFxStepSrv?.Dispose(); _laFxStepBuf?.Dispose(); } catch { }   // #1664
        try { _laFxRefSrv?.Dispose(); _laFxRefBuf?.Dispose(); } catch { }   // #1887
        try { _laFxRefExpSrv?.Dispose(); _laFxRefExpBuf?.Dispose(); } catch { }   // #1819
        try { _csPerturbF32?.Dispose(); } catch { }
        try { _csPerturbFx2?.Dispose(); } catch { }   // #2030
        try { _csPerturbF32x2?.Dispose(); } catch { }
        try { _csFloat2Check?.Dispose(); } catch { }
        try { _fxRefZSrv?.Dispose(); } catch { }
        try { _fxRefZBuf?.Dispose(); } catch { }
        try { _f2RefZSrv?.Dispose(); } catch { }
        try { _f2RefZBuf?.Dispose(); } catch { }
        try { _fxParamsBuf?.Dispose(); } catch { }
        _csPerturbOrbit.Clear();
        try { _orbitOutUav?.Dispose(); } catch { }
        try { _orbitOutBuf?.Dispose(); } catch { }
        try { _orbitOutStaging?.Dispose(); } catch { }
        foreach (var cs in _shadeByPalette.Values) try { cs?.Dispose(); } catch { }   // #2028
        _shadeByPalette.Clear();
        try { _finalZDSrv?.Dispose(); } catch { }
        try { _shadeStatsUav?.Dispose(); } catch { }
        try { _shadeStats?.Dispose(); _shadeStatsStaging?.Dispose(); _shadeParams?.Dispose(); } catch { }
        try { _saParamsBuf?.Dispose(); } catch { }
        try { _blaSrv?.Dispose(); } catch { }
        try { _blaBuf?.Dispose(); } catch { }
        for (int i = 0; i < 8; i++)
        {
            try { _saSrvs[i]?.Dispose(); } catch { }
            try { _saBufs[i]?.Dispose(); } catch { }
        }
        try { _iterUav?.Dispose(); } catch { }
        try { _smoothUav?.Dispose(); } catch { }
        try { _finalZDUav?.Dispose(); } catch { }
        try { _colorUav?.Dispose(); } catch { }
        try { _iterBuf?.Dispose(); } catch { }
        try { _smoothBuf?.Dispose(); } catch { }
        try { _finalZDBuf?.Dispose(); } catch { }
        try { _colorBuf?.Dispose(); } catch { }
        try { _iterStaging?.Dispose(); } catch { }
        try { _smoothStaging?.Dispose(); } catch { }
        try { _finalZDStaging?.Dispose(); } catch { }
        try { _colorStaging?.Dispose(); } catch { }
        try { _trapUav?.Dispose(); } catch { }
        try { _trapBuf?.Dispose(); } catch { }
        try { _trapStaging?.Dispose(); } catch { }
        try { _perRowSrv?.Dispose(); } catch { }
        try { _perRowBuf?.Dispose(); } catch { }
        try { _maskSrv?.Dispose(); } catch { }   // #1394
        try { _maskBuf?.Dispose(); } catch { }
        try { _paramsBuf?.Dispose(); } catch { }
        foreach (var cs in _csBaseByKind.Values)
        {
            try { cs.Dispose(); } catch { }
        }
        _csBaseByKind.Clear();
        foreach (var cs in _csByPaletteKind.Values)
        {
            try { cs.Dispose(); } catch { }
        }
        _csByPaletteKind.Clear();
        _hlslByPaletteId.Clear();
        try { _ownedContext?.Dispose(); } catch { }   // #1611 — last: a device of its own
        try { _ownedDevice?.Dispose(); } catch { }
    }
}
