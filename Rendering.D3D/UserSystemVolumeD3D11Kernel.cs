// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Rendering.D3D/UserSystemVolumeD3D11Kernel.cs (#2253, Physics DSL P8 follow-up — epic #2159)
//
// D3D11 compute backend of the User System Volume's fate raymarch: UserSystemVolumeKernelSource
// compiled by FXC (cs_5_0) on a device this kernel owns (hardware, or WARP for the probe). The packed
// field (cells + smoothed coverage) is uploaded once per field instance and kept, so camera moves only
// re-march. The Cosmic Web volume kernel's structure (#2024), with its TDR safety (the #1318 / #1481 /
// #1972 pattern): the frame is marched in bands, each its own Dispatch followed by an event query the
// host waits on. A band is a run of 64-pixel tiles spread over the whole frame (the shader's TileStride
// order), so it costs the frame's average per pixel; its size is steered toward ~100 ms from the time of
// the band that ran (UserSystemVolumeKernelSource.NextBand), and the longest band is reported
// (LongestPassMs).

using System;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;

using FracturingFog.Calculators.Gpu;
using FracturingFog.CosmicWeb;
using Vortice.Direct3D;
using Vortice.Direct3D11;

namespace FracturingFog.Rendering;

[SupportedOSPlatform("windows")]
public sealed class UserSystemVolumeD3D11Kernel : IUserSystemVolumeKernel
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Ints { public uint Width, Height, Grid, Steps, Background, BandStart, BandEnd, TileStride; }

    private readonly ID3D11Device _device;
    private readonly ID3D11DeviceContext _ctx;
    private readonly bool _ownsDevice;
    private readonly object _gate = new();
    private ID3D11ComputeShader? _cs;
    private readonly ID3D11Buffer _intsBuf;
    private readonly ID3D11Query _done;
    private int _bandPixels = 4096;
    // The field kept on the device (weak, so a dropped field is not pinned by the kernel).
    private WeakReference<UserSystemVolumeField>? _fieldKey;
    private ID3D11Buffer? _cellBuf, _smoothBuf;
    private ID3D11ShaderResourceView? _cellSrv, _smoothSrv;

    public string Backend => "D3D11";
    public string DeviceName { get; }
    public string LastError { get; private set; } = "";
    public double LongestPassMs { get; private set; }
    public const double BandTargetMs = 100;

    public UserSystemVolumeD3D11Kernel(ID3D11Device device, ID3D11DeviceContext ctx, bool ownsDevice, string name)
    {
        _device = device; _ctx = ctx; _ownsDevice = ownsDevice; DeviceName = name;
        _intsBuf = _device.CreateBuffer(new BufferDescription(byteWidth: 32, bindFlags: BindFlags.ConstantBuffer,
            usage: ResourceUsage.Dynamic, cpuAccessFlags: CpuAccessFlags.Write));
        _done = _device.CreateQuery(new QueryDescription(QueryType.Event));
    }

    /// <summary>A kernel on its own hardware device (or WARP when <paramref name="warp"/>), or null.</summary>
    public static UserSystemVolumeD3D11Kernel? TryCreateWithOwnDevice(bool warp = false)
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
            return new UserSystemVolumeD3D11Kernel(dev, ctx, ownsDevice: true, name);
        }
        catch (Exception) { return null; }
    }

    private ID3D11ComputeShader Shader()
        => _cs ??= D3DShaderCache.CompileOrLoad(_device, UserSystemVolumeKernelSource.Source, UserSystemVolumeKernelSource.Entry, "cs_5_0",
            "UserSystemVolume.hlsl", "UserSystemVolumeD3D11Kernel");

    private void Upload(UserSystemVolumeField field)
    {
        if (_cellSrv != null && _fieldKey != null && _fieldKey.TryGetTarget(out var held) && ReferenceEquals(held, field)) return;
        _cellSrv?.Dispose(); _cellBuf?.Dispose(); _smoothSrv?.Dispose(); _smoothBuf?.Dispose();
        _cellSrv = null; _cellBuf = null; _smoothSrv = null; _smoothBuf = null;
        _cellBuf = Structured(field.Cells, sizeof(uint));
        _cellSrv = Srv(_cellBuf, field.Cells.Length);
        _smoothBuf = Structured(field.Smooth, sizeof(float));
        _smoothSrv = Srv(_smoothBuf, field.Smooth.Length);
        _fieldKey = new WeakReference<UserSystemVolumeField>(field);
    }

    public CosmicWebVolumeFrame? Render(in CosmicWebVolumeParams p, UserSystemVolumeField field, CancellationToken ct = default)
    {
        int total = p.Width * p.Height;
        if (total <= 0 || field.Grid != p.Grid) return null;
        lock (_gate)
        {
            ID3D11Buffer? pBuf = null, colBuf = null, depBuf = null, colStage = null, depStage = null;
            ID3D11ShaderResourceView? pSrv = null;
            ID3D11UnorderedAccessView? colUav = null, depUav = null;
            try
            {
                var cs = Shader();
                Upload(field);
                var f = p.PackFloats();
                pBuf = Structured(f, sizeof(float));
                pSrv = Srv(pBuf, f.Length);
                (colBuf, colUav) = Uav(total);
                (depBuf, depUav) = Uav(total);
                colStage = Staging(total);
                depStage = Staging(total);

                _ctx.CSSetShader(cs);
                _ctx.CSSetShaderResource(0, pSrv);
                _ctx.CSSetShaderResource(1, _cellSrv);
                _ctx.CSSetShaderResource(2, _smoothSrv);
                _ctx.CSSetUnorderedAccessView(0, colUav);
                _ctx.CSSetUnorderedAccessView(1, depUav);
                _ctx.CSSetConstantBuffer(0, _intsBuf);
                LongestPassMs = 0;
                int threads = UserSystemVolumeKernelSource.Tiles(total) * UserSystemVolumeKernelSource.GroupSize;
                uint stride = UserSystemVolumeKernelSource.TileStride(UserSystemVolumeKernelSource.Tiles(total));
                int start = 0;
                while (start < threads)
                {
                    if (ct.IsCancellationRequested) break;
                    int end = Math.Min(threads, start + _bandPixels);
                    WriteInts(p, (uint)start, (uint)end, stride);
                    long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                    _ctx.Dispatch((uint)((end - start + UserSystemVolumeKernelSource.GroupSize - 1) / UserSystemVolumeKernelSource.GroupSize), 1, 1);
                    _ctx.End(_done);
                    _ctx.Flush();
                    while (_ctx.GetData(_done, IntPtr.Zero, 0, AsyncGetDataFlags.None).Code != 0)
                    {
                        if (ct.IsCancellationRequested) break;
                        Thread.Yield();
                    }
                    double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                    LongestPassMs = Math.Max(LongestPassMs, ms);
                    _bandPixels = UserSystemVolumeKernelSource.NextBand(end - start, ms, BandTargetMs);
                    start = end;
                }
                _ctx.CSSetUnorderedAccessView(0, null);
                _ctx.CSSetUnorderedAccessView(1, null);
                _ctx.CSSetShaderResource(0, null);
                _ctx.CSSetShaderResource(1, null);
                _ctx.CSSetShaderResource(2, null);
                if (ct.IsCancellationRequested) return null;

                _ctx.CopyResource(colStage, colBuf);
                _ctx.CopyResource(depStage, depBuf);
                var colour = new uint[total];
                var depth = new float[total];
                ReadBack(colStage, MemoryMarshal.AsBytes(colour.AsSpan()));
                ReadBack(depStage, MemoryMarshal.AsBytes(depth.AsSpan()));
                LastError = "";
                return new CosmicWebVolumeFrame(colour, depth);
            }
            catch (Exception ex)
            {
                LastError = $"User System volume D3D11 raymarch failed: {ex.Message}";
                return null;
            }
            finally
            {
                pSrv?.Dispose(); colUav?.Dispose(); depUav?.Dispose();
                pBuf?.Dispose(); colBuf?.Dispose(); depBuf?.Dispose(); colStage?.Dispose(); depStage?.Dispose();
            }
        }
    }

    private unsafe void WriteInts(in CosmicWebVolumeParams p, uint start, uint end, uint stride)
    {
        var v = new Ints
        {
            Width = (uint)p.Width, Height = (uint)p.Height, Grid = (uint)p.Grid, Steps = (uint)p.Steps,
            Background = p.Background, BandStart = start, BandEnd = end, TileStride = stride,
        };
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
                ByteWidth = (uint)(values.Length * stride), BindFlags = BindFlags.ShaderResource, Usage = ResourceUsage.Immutable,
                MiscFlags = ResourceOptionFlags.BufferStructured, StructureByteStride = (uint)stride,
            }, new SubresourceData((IntPtr)ptr));
        }
    }

    private ID3D11ShaderResourceView Srv(ID3D11Buffer b, int count) => _device.CreateShaderResourceView(b, new ShaderResourceViewDescription
    {
        Format = Vortice.DXGI.Format.Unknown, ViewDimension = ShaderResourceViewDimension.Buffer,
        Buffer = new BufferShaderResourceView { FirstElement = 0, NumElements = (uint)count },
    });

    private (ID3D11Buffer, ID3D11UnorderedAccessView) Uav(int uints)
    {
        var b = _device.CreateBuffer(new BufferDescription
        {
            ByteWidth = (uint)(uints * sizeof(uint)), BindFlags = BindFlags.UnorderedAccess, Usage = ResourceUsage.Default,
            MiscFlags = ResourceOptionFlags.BufferStructured, StructureByteStride = sizeof(uint),
        });
        var u = _device.CreateUnorderedAccessView(b, new UnorderedAccessViewDescription
        {
            Format = Vortice.DXGI.Format.Unknown, ViewDimension = UnorderedAccessViewDimension.Buffer,
            Buffer = new BufferUnorderedAccessView { FirstElement = 0, NumElements = (uint)uints },
        });
        return (b, u);
    }

    private ID3D11Buffer Staging(int uints) => _device.CreateBuffer(new BufferDescription
    {
        ByteWidth = (uint)(uints * sizeof(uint)), Usage = ResourceUsage.Staging, CPUAccessFlags = CpuAccessFlags.Read, BindFlags = BindFlags.None,
    });

    private unsafe void ReadBack(ID3D11Buffer staging, Span<byte> dst)
    {
        var m = _ctx.Map(staging, 0, MapMode.Read, MapFlags.None);
        try { new ReadOnlySpan<byte>((void*)m.DataPointer, dst.Length).CopyTo(dst); }
        finally { _ctx.Unmap(staging, 0); }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _cellSrv?.Dispose(); _cellBuf?.Dispose(); _smoothSrv?.Dispose(); _smoothBuf?.Dispose();
            _cs?.Dispose(); _intsBuf.Dispose(); _done.Dispose();
            if (_ownsDevice) { _ctx.Dispose(); _device.Dispose(); }
        }
    }
}
