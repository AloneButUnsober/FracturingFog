// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2433: what is really on the desktop, and when. DXGI desktop duplication hands over every
// desktop frame with the time DWM presented it (LastPresentTime, QueryPerformanceCounter ticks,
// the clock of Stopwatch), so every route is judged by the same outside observer.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace FracturingFog.Probes.RenderSurface;

/// <summary>A frame number as black and white cells: 8 sync bits, 16 number bits, 8 check bits.</summary>
internal static class Marker
{
    public const int Cell = 8, Rows = 16, Cells = 32, Width = Cells * Cell, X = 16, Y = 16;
    private const int Sync = 0b10110010;

    public static bool Bit(int id, int cell)
    {
        id &= 0xFFFF;
        int check = ((id >> 8) ^ id ^ 0x5A) & 0xFF;
        uint word = ((uint)Sync << 24) | ((uint)id << 8) | (uint)check;
        return ((word >> (31 - cell)) & 1) != 0;
    }

    public static void Draw(uint[] bgra, int stride, int id)
    {
        for (int c = 0; c < Cells; c++)
        {
            uint v = Bit(id, c) ? 0xFFFFFFFF : 0xFF000000;
            for (int y = Y; y < Y + Rows; y++) Array.Fill(bgra, v, y * stride + X + c * Cell, Cell);
        }
    }

    /// <summary>The number in one row of pixels, or -1.</summary>
    public static unsafe int Read(uint* row)
    {
        uint word = 0;
        for (int c = 0; c < Cells; c++) word = (word << 1) | ((row[c * Cell + Cell / 2] & 0xFF) > 127 ? 1u : 0u);
        int id = (int)((word >> 8) & 0xFFFF);
        int check = ((id >> 8) ^ id ^ 0x5A) & 0xFF;
        return (word >> 24) == Sync && (word & 0xFF) == check ? id : -1;
    }
}

internal sealed class Desktop : IDisposable
{
    private readonly ID3D11Device _dev;
    private readonly ID3D11DeviceContext _ctx;
    private readonly IDXGIOutputDuplication _dup;
    private readonly ID3D11Texture2D _markStage, _last;
    private readonly Thread _thread;
    private readonly object _gate = new();
    private readonly List<(int Id, long At)>[] _seen = [[], []];
    private readonly PixelPoint[] _at = [new(-1, -1), new(-1, -1)];
    private readonly int[] _lastId = [-1, -1];
    private volatile bool _stop;
    private long _frames;

    public string Name { get; }
    public int Width { get; }
    public int Height { get; }
    public double Hz { get; }
    public string? Error { get; private set; }

    public readonly record struct PixelPoint(int X, int Y);

    public Desktop()
    {
        (_dev, _ctx, _dup, Name) = Open();
        var mode = _dup.Description.ModeDescription;
        Width = (int)mode.Width; Height = (int)mode.Height;
        Hz = mode.RefreshRate.Denominator == 0 ? 0 : (double)mode.RefreshRate.Numerator / mode.RefreshRate.Denominator;
        _markStage = _dev.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, Marker.Width, 2, 1, 1, BindFlags.None, ResourceUsage.Staging, CpuAccessFlags.Read));
        _last = _dev.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, mode.Width, mode.Height, 1, 1, BindFlags.None, ResourceUsage.Default));
        _thread = new Thread(Loop) { IsBackground = true, Name = "desktop", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    private static (ID3D11Device, ID3D11DeviceContext, IDXGIOutputDuplication, string) Open()
    {
        string why = "no output found";
        using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
        for (uint a = 0; factory.EnumAdapters1(a, out IDXGIAdapter1? adapter).Success && adapter != null; a++)
            using (adapter)
                for (uint o = 0; adapter.EnumOutputs(o, out IDXGIOutput? output).Success && output != null; o++)
                    using (output)
                    {
                        if (!output.Description.AttachedToDesktop || output.Description.DesktopCoordinates.Left != 0 || output.Description.DesktopCoordinates.Top != 0) continue;
                        D3D11.D3D11CreateDevice(adapter, DriverType.Unknown, DeviceCreationFlags.BgraSupport, null!, out ID3D11Device? d, out ID3D11DeviceContext? c).CheckError();
                        using var mt = c!.QueryInterface<ID3D11Multithread>();
                        mt.SetMultithreadProtected(true);
                        try
                        {
                            using var o1 = output.QueryInterface<IDXGIOutput1>();
                            return (d!, c!, o1.DuplicateOutput(d!), $"{adapter.Description1.Description.TrimEnd('\0').Trim()} {output.Description.DeviceName.TrimEnd('\0')}");
                        }
                        catch (Exception ex) { why = $"{adapter.Description1.Description.Trim()}: {ex.Message}"; c!.Dispose(); d!.Dispose(); }
                    }
        throw new InvalidOperationException("the desktop cannot be watched: " + why);
    }

    /// <summary>Watch a marker whose first cell is at this desktop pixel. 0 = the picture, 1 = the UI.</summary>
    public void Watch(int which, int x, int y)
    {
        lock (_gate) { _at[which] = new(x, y); _lastId[which] = -1; _seen[which].Clear(); }
    }

    public (int Id, long At)[] Seen(int which) { lock (_gate) return _seen[which].ToArray(); }

    public int LastId(int which) { lock (_gate) return _lastId[which]; }

    public long Frames => Interlocked.Read(ref _frames);

    private unsafe void Loop()
    {
        try
        {
            while (!_stop)
            {
                var hr = _dup.AcquireNextFrame(100, out OutduplFrameInfo info, out IDXGIResource? res);
                if (hr.Failure)
                {
                    if (hr.Code == unchecked((int)0x887A0027)) continue;   // nothing changed for 100 ms
                    Error = $"AcquireNextFrame 0x{hr.Code:X8}"; return;
                }
                try
                {
                    if (info.LastPresentTime == 0) continue;               // only the mouse moved
                    using var tex = res!.QueryInterface<ID3D11Texture2D>();
                    lock (_gate)
                    {
                        _ctx.CopyResource(_last, tex);
                        Interlocked.Increment(ref _frames);
                        for (int m = 0; m < 2; m++)
                        {
                            var p = _at[m];
                            if (p.X < 0) continue;
                            _ctx.CopySubresourceRegion(_markStage, 0, 0, (uint)m, 0, tex, 0, new Box(p.X, p.Y + Marker.Rows / 2, 0, p.X + Marker.Width, p.Y + Marker.Rows / 2 + 1, 1));
                        }
                        var map = _ctx.Map(_markStage, 0, MapMode.Read);
                        for (int m = 0; m < 2; m++)
                        {
                            if (_at[m].X < 0) continue;
                            int id = Marker.Read((uint*)((byte*)map.DataPointer + m * map.RowPitch));
                            if (id >= 0 && id != _lastId[m]) { _lastId[m] = id; _seen[m].Add((id, info.LastPresentTime)); }
                        }
                        _ctx.Unmap(_markStage, 0);
                    }
                }
                finally { res?.Dispose(); _dup.ReleaseFrame(); }
            }
        }
        catch (Exception ex) { Error = ex.Message; }
    }

    /// <summary>The desktop as last presented, cut to a rectangle.</summary>
    public unsafe uint[] Grab(int x, int y, int w, int h)
    {
        lock (_gate)
        {
            using var st = _dev.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)w, (uint)h, 1, 1, BindFlags.None, ResourceUsage.Staging, CpuAccessFlags.Read));
            _ctx.CopySubresourceRegion(st, 0, 0, 0, 0, _last, 0, new Box(x, y, 0, x + w, y + h, 1));
            var map = _ctx.Map(st, 0, MapMode.Read);
            var r = new uint[w * h];
            for (int j = 0; j < h; j++) new ReadOnlySpan<uint>((byte*)map.DataPointer + j * map.RowPitch, w).CopyTo(r.AsSpan(j * w, w));
            _ctx.Unmap(st, 0);
            return r;
        }
    }

    public static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

    public void Dispose()
    {
        _stop = true; _thread.Join(1000);
        _dup.Dispose(); _markStage.Dispose(); _last.Dispose(); _ctx.Dispose(); _dev.Dispose();
    }
}
