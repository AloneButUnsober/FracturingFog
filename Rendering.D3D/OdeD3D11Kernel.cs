// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Rendering.D3D/OdeD3D11Kernel.cs (#2049, physics epic #2048)
//
// D3D11 compute backend of the ODE template (OdeKernelSource + a family's equations), FXC
// cs_5_0, on a device this kernel owns (hardware, or WARP for tests), so it does not contend
// with the renderer's device. The double kernel needs D3D11 fp64 shader ops
// (FeatureDataDoubles); without them only the single-precision kernel runs.
//
// The job is traced in chunks of OdeTraceBackends.ChunkItems items (launch, outcome and state
// buffers sized to a chunk). The kernel is resumable (OdeKernelSource): each pass integrates every
// unfinished item of the chunk for at most a step budget and the host waits on an event query,
// then reads the count of items still running and passes again until it is zero. The budget is
// steered toward ~100 ms per pass, so no dispatch runs long enough to trip the Windows GPU
// timeout however long one trajectory is (the #1318 / #1481 / #1972 TDR pattern, by time per
// thread rather than by band of threads). A chunk is at most 2^18 items = 4,096 groups (#2045).
// #2215 — the budget is kept per family and precision and learned only from busy passes
// (OdePassBudget): a shared one let an fp32 live frame start the fp64 settle frame on a 10 s pass.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;

using FracturingFog.Calculators.Gpu;
using Vortice.Direct3D;
using Vortice.Direct3D11;

namespace FracturingFog.Rendering;

[SupportedOSPlatform("windows")]
public sealed class OdeD3D11Kernel : IOdeTraceKernel
{
    [StructLayout(LayoutKind.Sequential)]
    // FiniteZero must stay 0: the kernel's Finite reads it as an operand the compiler cannot fold (GpuFiniteSource, #2280).
    private struct Ints { public uint Count, FirstPass, StepBudget, MaxSteps, Stride, StateStride, FiniteZero, Pad1; }

    private readonly ID3D11Device _device;
    private readonly ID3D11DeviceContext _ctx;
    private readonly bool _ownsDevice;
    private readonly object _gate = new();
    private readonly Dictionary<(string, bool), ID3D11ComputeShader> _shaders = new();
    /// <summary>#2162 — live shaders kept before the set is dropped and rebuilt from the blob cache.</summary>
    public const int MaxShaders = 48;
    private readonly ID3D11Buffer _intsBuf;
    private readonly ID3D11Query _done;
    private readonly bool _doubles;
    private readonly OdePassBudget _budget = new(BandTargetMs);   // #2215
    /// <summary>Most attempts per item per pass (the budget the steering may reach).</summary>
    public const int MaxStepBudget = OdePassBudget.Max;
    /// <summary>A pass count no finite job reaches (every pass advances each running item by at least
    /// 16 attempts): past it the counter is not draining and the trace fails instead of hanging.</summary>
    public const long MaxPasses = 10_000_000;

    public string Backend => "D3D11";
    public string DeviceName { get; }
    public string LastError { get; private set; } = "";
    public bool SupportsDouble => _doubles;
    public const double BandTargetMs = 100;
    /// <summary>#2215 — the longest pass of the last trace.</summary>
    public double LongestPassMs { get; private set; }

    public OdeD3D11Kernel(ID3D11Device device, ID3D11DeviceContext ctx, bool ownsDevice, string name)
    {
        _device = device; _ctx = ctx; _ownsDevice = ownsDevice; DeviceName = name;
        _intsBuf = _device.CreateBuffer(new BufferDescription(byteWidth: 32, bindFlags: BindFlags.ConstantBuffer,
            usage: ResourceUsage.Dynamic, cpuAccessFlags: CpuAccessFlags.Write));
        _done = _device.CreateQuery(new QueryDescription(QueryType.Event));
        try { _doubles = _device.CheckFeatureSupport<FeatureDataDoubles>(Feature.Doubles).DoublePrecisionFloatShaderOps; }
        catch { _doubles = false; }
    }

    /// <summary>A kernel on its own hardware device (or WARP when <paramref name="warp"/>), or null.</summary>
    public static OdeD3D11Kernel? TryCreateWithOwnDevice(bool warp = false)
    {
        try
        {
            var hr = D3DAdapters.CreateDevice(warp ? DriverType.Warp : DriverType.Hardware, DeviceCreationFlags.None,
                null!, out ID3D11Device? dev, out _, out ID3D11DeviceContext? ctx);
            if (hr.Failure || dev == null || ctx == null) return null;
            string name = warp ? "WARP" : "D3D11 device";
            try
            {
                using var dxgi = dev.QueryInterface<Vortice.DXGI.IDXGIDevice>();
                using var adapter = dxgi.GetAdapter();
                name = adapter.Description.Description;
            }
            catch { }
            return new OdeD3D11Kernel(dev, ctx, ownsDevice: true, name);
        }
        catch (Exception) { return null; }
    }

    private ID3D11ComputeShader Shader(OdeFamily fam, bool dbl)
    {
        if (_shaders.TryGetValue((fam.Key, dbl), out var cs)) return cs;
        if (_shaders.Count >= MaxShaders)
        {
            // #2162 — every User System text is its own shader: bound the live set (the bytecode stays
            // in the blob cache, so a dropped built-in comes back without FXC).
            _ctx.CSSetShader(null);
            foreach (var old in _shaders.Values) old.Dispose();
            _shaders.Clear();
        }
        cs = D3DShaderCache.CompileOrLoad(_device, OdeKernelSource.Build(fam.Hlsl, fam.Dimension, fam.Channels, dbl),
            OdeKernelSource.Entry, "cs_5_0", $"Ode.{fam.Key}.{(dbl ? "f64" : "f32")}.hlsl", "OdeD3D11Kernel");
        _shaders[(fam.Key, dbl)] = cs;
        return cs;
    }

    /// <summary>#2348 — build the family's shader ahead of a timed trace; a failure shows in the trace.</summary>
    public void Prepare(OdeFamily family, bool single)
    {
        if (!single && !_doubles) return;
        lock (_gate)
            try { Shader(family, !single); } catch (Exception) { }
    }

    public OdeResult? Trace(OdeJob job, CancellationToken ct = default)
    {
        bool dbl = !job.Single;
        if (dbl && !_doubles) { LastError = $"{DeviceName}: no D3D11 fp64 shader ops (use single precision)"; return null; }
        var fam = job.Family;
        int dim = fam.Dimension, stride = OdeKernelSource.Stride(dim, fam.Channels, dbl, fam.Tangent, fam.Descriptor);
        var result = new OdeResult(job.Count, fam);
        if (job.Count == 0) return result;
        lock (_gate)
        {
            LongestPassMs = 0;
            ID3D11Buffer? pBuf = null;
            ID3D11ShaderResourceView? pSrv = null;
            try
            {
                var cs = Shader(fam, dbl);
                var par = OdeTraceBackends.Params(job);
                pBuf = dbl ? Structured(par, sizeof(double)) : Structured(ToFloat(par), sizeof(float));
                pSrv = Srv(pBuf, par.Length);
                int chunk = Math.Min(OdeTraceBackends.ChunkItems, job.Count);
                var launch = new double[chunk * dim];
                var words = new uint[chunk * stride];
                for (int first = 0, n; first < job.Count; first += n)
                {
                    if (ct.IsCancellationRequested) return null;
                    n = _budget.Items(fam.Key, dbl, Math.Min(chunk, job.Count - first));   // #2348: no pass past the target
                    job.Launches(first, n, launch);
                    if (!RunChunk(cs, pSrv, launch, n, dim, stride, OdeKernelSource.StateStride(dim, fam.Channels, dbl, fam.Tangent, fam.Descriptor), dbl, fam.Key, job.MaxSteps, job.FixedPassBudget, words, ct)) return null;
                    OdeTraceBackends.Decode(words, first, n, fam, !dbl, result);
                }
                LastError = "";
                return result;
            }
            catch (Exception ex)
            {
                LastError = $"ODE D3D11 trace failed: {ex.Message}";
                return null;
            }
            finally { pSrv?.Dispose(); pBuf?.Dispose(); }
        }
    }

    private bool RunChunk(ID3D11ComputeShader cs, ID3D11ShaderResourceView pSrv, double[] launch, int n, int dim, int stride,
        int stateStride, bool dbl, string family, int maxSteps, int fixedBudget, uint[] words, CancellationToken ct)
    {
        ID3D11Buffer? lBuf = null, oBuf = null, sBuf = null, cBuf = null, stage = null, cStage = null, zero = null;
        ID3D11ShaderResourceView? lSrv = null;
        ID3D11UnorderedAccessView? oUav = null, sUav = null, cUav = null;
        try
        {
            if (dbl) lBuf = Structured(launch.AsSpan(0, n * dim).ToArray(), sizeof(double));
            else lBuf = Structured(ToFloat(launch.AsSpan(0, n * dim)), sizeof(float));
            lSrv = Srv(lBuf, n * dim);
            int uints = n * stride;
            (oBuf, oUav) = Uav(uints);
            (sBuf, sUav) = Uav(n * stateStride);
            (cBuf, cUav) = Uav(1);
            stage = Staging(uints);
            cStage = Staging(1);
            zero = Structured(new uint[] { 0 }, sizeof(uint));   // the Running counter is reset by a copy from this
            _ctx.CSSetShader(cs);
            _ctx.CSSetShaderResource(0, lSrv);
            _ctx.CSSetShaderResource(1, pSrv);
            _ctx.CSSetUnorderedAccessView(0, oUav);
            _ctx.CSSetUnorderedAccessView(1, sUav);
            _ctx.CSSetUnorderedAccessView(2, cUav);
            _ctx.CSSetConstantBuffer(0, _intsBuf);
            uint groups = (uint)((n + OdeKernelSource.GroupSize - 1) / OdeKernelSource.GroupSize);
            bool first = true;
            long passes = 0;
            int budget = fixedBudget > 0 ? fixedBudget : _budget.Start(family, dbl, n);
            long runningBefore = n;
            while (true)
            {
                if (ct.IsCancellationRequested) break;
                if (++passes > MaxPasses) throw new InvalidOperationException($"ODE kernel still running after {MaxPasses} passes");
                _ctx.CopyResource(cBuf, zero);
                WriteInts((uint)n, first ? 1u : 0u, (uint)budget, (uint)Math.Max(1, maxSteps), (uint)stride, (uint)stateStride);
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                _ctx.Dispatch(groups, 1, 1);
                _ctx.CopyResource(cStage, cBuf);
                _ctx.End(_done);
                _ctx.Flush();
                while (_ctx.GetData(_done, IntPtr.Zero, 0, AsyncGetDataFlags.None).Code != 0)
                {
                    if (ct.IsCancellationRequested) break;
                    Thread.Yield();
                }
                // #2215 review — a cancelled wait cut the pass time short: never steer (or teach) on it.
                // The dispatch may still be running; D3D11 keeps its resources alive until it ends.
                if (ct.IsCancellationRequested) break;
                double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                LongestPassMs = Math.Max(LongestPassMs, ms);
                first = false;
                uint running;
                var cm = _ctx.Map(cStage, 0, MapMode.Read, MapFlags.None);
                unsafe { running = *(uint*)cm.DataPointer; }
                _ctx.Unmap(cStage, 0);
                if (running == 0) { if (fixedBudget <= 0) _budget.Finished(family, dbl, budget, ms, runningBefore, n); break; }
                if (fixedBudget <= 0) budget = _budget.Next(family, dbl, budget, ms, runningBefore, n);
                runningBefore = running;
            }
            _ctx.CSSetUnorderedAccessView(0, null);
            _ctx.CSSetUnorderedAccessView(1, null);
            _ctx.CSSetUnorderedAccessView(2, null);
            _ctx.CSSetShaderResource(0, null);
            _ctx.CSSetShaderResource(1, null);
            if (ct.IsCancellationRequested) return false;
            _ctx.CopyResource(stage, oBuf);
            var m = _ctx.Map(stage, 0, MapMode.Read, MapFlags.None);
            try
            {
                unsafe { new ReadOnlySpan<uint>((void*)m.DataPointer, uints).CopyTo(words); }
            }
            finally { _ctx.Unmap(stage, 0); }
            return true;
        }
        finally
        {
            lSrv?.Dispose(); oUav?.Dispose(); sUav?.Dispose(); cUav?.Dispose();
            lBuf?.Dispose(); oBuf?.Dispose(); sBuf?.Dispose(); cBuf?.Dispose(); stage?.Dispose(); cStage?.Dispose(); zero?.Dispose();
        }
    }

    private (ID3D11Buffer, ID3D11UnorderedAccessView) Uav(int uints)
    {
        var buf = _device.CreateBuffer(new BufferDescription
        {
            ByteWidth = (uint)(Math.Max(1, uints) * sizeof(uint)), BindFlags = BindFlags.UnorderedAccess, Usage = ResourceUsage.Default,
            MiscFlags = ResourceOptionFlags.BufferStructured, StructureByteStride = sizeof(uint),
        });
        var u = _device.CreateUnorderedAccessView(buf, new UnorderedAccessViewDescription
        {
            Format = Vortice.DXGI.Format.Unknown, ViewDimension = UnorderedAccessViewDimension.Buffer,
            Buffer = new BufferUnorderedAccessView { FirstElement = 0, NumElements = (uint)Math.Max(1, uints) },
        });
        return (buf, u);
    }

    private ID3D11Buffer Staging(int uints) => _device.CreateBuffer(new BufferDescription
    {
        ByteWidth = (uint)(Math.Max(1, uints) * sizeof(uint)), Usage = ResourceUsage.Staging, CPUAccessFlags = CpuAccessFlags.Read, BindFlags = BindFlags.None,
    });

    private static float[] ToFloat(ReadOnlySpan<double> d)
    {
        var f = new float[d.Length];
        for (int i = 0; i < f.Length; i++) f[i] = (float)d[i];
        return f;
    }

    private unsafe void WriteInts(uint count, uint firstPass, uint budget, uint maxSteps, uint stride, uint stateStride)
    {
        var v = new Ints { Count = count, FirstPass = firstPass, StepBudget = budget, MaxSteps = maxSteps, Stride = stride, StateStride = stateStride };
        var m = _ctx.Map(_intsBuf, 0, MapMode.WriteDiscard, MapFlags.None);
        *(Ints*)m.DataPointer = v;
        _ctx.Unmap(_intsBuf, 0);
    }

    private unsafe ID3D11Buffer Structured<T>(T[] values, int stride) where T : unmanaged
    {
        fixed (T* ptr = values)
        {
            return _device.CreateBuffer(new BufferDescription
            {
                ByteWidth = (uint)(Math.Max(1, values.Length) * stride), BindFlags = BindFlags.ShaderResource, Usage = ResourceUsage.Immutable,
                MiscFlags = ResourceOptionFlags.BufferStructured, StructureByteStride = (uint)stride,
            }, new SubresourceData((IntPtr)ptr));
        }
    }

    private ID3D11ShaderResourceView Srv(ID3D11Buffer b, int count) => _device.CreateShaderResourceView(b, new ShaderResourceViewDescription
    {
        Format = Vortice.DXGI.Format.Unknown, ViewDimension = ShaderResourceViewDimension.Buffer,
        Buffer = new BufferShaderResourceView { FirstElement = 0, NumElements = (uint)Math.Max(1, count) },
    });

    public void Dispose()
    {
        lock (_gate)
        {
            foreach (var cs in _shaders.Values) cs.Dispose();
            _shaders.Clear();
            _intsBuf.Dispose(); _done.Dispose();
            if (_ownsDevice) { _ctx.Dispose(); _device.Dispose(); }
        }
    }
}
