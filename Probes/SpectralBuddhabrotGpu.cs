// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2132 (spike): the Buddhabrot kernel (BuddhaKernelSource) with other histograms, on D3D11, to see what they cost and whether they
// match the CPU. Three variants of the one HLSL source:
//   plain     as shipped: one add per visit, into the band of the orbit's length
//   residue   one add per visit, into layer n mod p
//   complex   three adds per visit: count, 256 cos, 256 sin
// Only orbits that escape (the bounded ones need repeat counts for their cycles, see ResidueSink).

using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;

using FracturingFog.Rendering;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace FracturingFog.Spectral;

internal static class SpectralGpu
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Params
    {
        public int Width, Height, MaxOrbit, InSet, Low, Mid, Hd;
        public uint Seed, Batch, ThreadBase, ThreadCount;
        public float Scale, MidX, MidY;
        public int MinIter;
        public float Pad;
    }

    // The kernel source is linked into both backends, so its name alone is ambiguous in the app.
    private static readonly Type s_kernel = typeof(MandelbrotGpuKernel).Assembly.GetType("FracturingFog.Rendering.BuddhaKernelSource", throwOnError: true)!;
    private static T Kernel<T>(string method) where T : Delegate => s_kernel.GetMethod(method)!.CreateDelegate<T>();
    private static readonly string s_entry = (string)s_kernel.GetField("EntryPoint")!.GetValue(null)!;
    private static readonly int s_group = (int)s_kernel.GetField("GroupSize")!.GetValue(null)!;

    private static string Replace(string s, string a, string b)
    {
        int i = s.IndexOf(a, StringComparison.Ordinal);
        if (i < 0 || s.IndexOf(a, i + 1, StringComparison.Ordinal) >= 0) throw new InvalidOperationException("kernel text changed: " + a);
        return s.Replace(a, b);
    }

    private static string Source(string variant, int p)
    {
        string s = Kernel<Func<string>>("Build")().Replace("\r\n", "\n");
        if (variant == "plain") return s;
        const string call = "if (k > 0) SplatPoint(bandBase, zr, zi, 1u, rng);";
        if (variant == "residue") return Replace(s, call, $"if (k > 0) SplatPoint((uint)(k % {p}) * (uint)(gWidth * gHeight), zr, zi, 1u, rng);");
        s = Replace(s, call, "if (k > 0) { gVisit = k; SplatPoint(0u, zr, zi, 1u, rng); }");
        s = Replace(s, "RWStructuredBuffer<uint> gHits : register(u0);", "RWStructuredBuffer<uint> gHits : register(u0); static int gVisit; void AddVisit(uint i) { uint n = (uint)(gWidth * gHeight); "
            + $"float a = 6.2831853 * (float)(gVisit % {p}) / {p}.0; InterlockedAdd(gHits[i], 1u); InterlockedAdd(gHits[n + i], (uint)(int)round(256.0 * cos(a))); InterlockedAdd(gHits[2u * n + i], (uint)(int)round(256.0 * sin(a))); }}");
        s = Replace(s, "InterlockedAdd(gHits[bandBase + (uint)(yi * gWidth + xi)], w);", "AddVisit((uint)(yi * gWidth + xi));");
        return Replace(s, "InterlockedAdd(gHits[bandBase + (uint)(iy * gWidth + ix)], w);", "AddVisit((uint)(iy * gWidth + ix));");
    }

    /// <summary>Returns the layers and the time of the dispatches in ms.</summary>
    private static (uint[] Hits, double Ms, double ReadMs) Dispatch(ID3D11Device dev, ID3D11DeviceContext ctx, string variant, int p, in GpuBuddhaBatch b)
    {
        int n = b.Width * b.Height, layers = variant == "residue" ? p : 3;
        var hr = Vortice.D3DCompiler.Compiler.Compile(Source(variant, p), s_entry, "SpectralBuddhabrot.hlsl", "cs_5_0", out var blob, out var errors);
        if (hr.Failure || blob == null) throw new InvalidOperationException("shader: " + errors?.AsString());
        using var cs = dev.CreateComputeShader(blob.AsBytes());
        blob.Dispose(); errors?.Dispose();
        using var cb = dev.CreateBuffer(new BufferDescription(byteWidth: 64, bindFlags: BindFlags.ConstantBuffer, usage: ResourceUsage.Dynamic, cpuAccessFlags: CpuAccessFlags.Write));
        using var buf = dev.CreateBuffer(new BufferDescription { ByteWidth = (uint)(n * layers * 4), BindFlags = BindFlags.UnorderedAccess, Usage = ResourceUsage.Default, MiscFlags = ResourceOptionFlags.BufferStructured, StructureByteStride = 4 });
        using var staging = dev.CreateBuffer(new BufferDescription { ByteWidth = (uint)(n * layers * 4), Usage = ResourceUsage.Staging, CPUAccessFlags = CpuAccessFlags.Read, MiscFlags = ResourceOptionFlags.BufferStructured, StructureByteStride = 4 });
        using var uav = dev.CreateUnorderedAccessView(buf);
        using var done = dev.CreateQuery(new QueryDescription(QueryType.Event));
        ctx.ClearUnorderedAccessView(uav, new Vortice.Mathematics.Int4(0, 0, 0, 0));
        void Wait() { ctx.End(done); ctx.Flush(); while (ctx.GetData(done, IntPtr.Zero, 0, AsyncGetDataFlags.None).Code == 1) System.Threading.Thread.Yield(); }
        Wait();
        var q = new Params { Width = b.Width, Height = b.Height, MaxOrbit = b.MaxOrbit, InSet = b.InSet ? 1 : 0, Low = b.Low, Mid = b.Mid, Hd = b.HighDefinition ? 1 : 0,
            Seed = b.Seed, Batch = (uint)b.Batch, ThreadCount = (uint)b.Samples, Scale = (float)b.Scale, MidX = (float)b.MidX, MidY = (float)b.MidY, MinIter = b.MinIter };
        double ms = 0;
        Kernel<Action<int, int, Func<int, int, double>>>("Plan")(b.Samples, b.MaxOrbit, (baseT, count) =>
        {
            long t0 = Stopwatch.GetTimestamp();
            q.ThreadBase = (uint)baseT;
            var map = ctx.Map(cb, 0, Vortice.Direct3D11.MapMode.WriteDiscard, Vortice.Direct3D11.MapFlags.None);
            unsafe { *(Params*)map.DataPointer = q; }
            ctx.Unmap(cb, 0);
            ctx.CSSetShader(cs); ctx.CSSetConstantBuffer(0, cb); ctx.CSSetUnorderedAccessView(0, uav);
            ctx.Dispatch((uint)((count + s_group - 1) / s_group), 1, 1);
            ctx.CSUnsetUnorderedAccessView(0);
            Wait();
            double d = Stopwatch.GetElapsedTime(t0).TotalMilliseconds; ms += d; return d;
        });
        long t1 = Stopwatch.GetTimestamp();
        ctx.CopyResource(staging, buf);
        var hits = new uint[n * layers];
        var m = ctx.Map(staging, 0, Vortice.Direct3D11.MapMode.Read, Vortice.Direct3D11.MapFlags.None);
        unsafe { new ReadOnlySpan<uint>((void*)m.DataPointer, hits.Length).CopyTo(hits); }
        ctx.Unmap(staging, 0);
        return (hits, ms, Stopwatch.GetElapsedTime(t1).TotalMilliseconds);
    }

    public static bool Run(Func<int, int, int, int, bool, GpuBuddhaBatch> frame)
    {
        var hr = D3DAdapters.CreateDevice(DriverType.Hardware, DeviceCreationFlags.None, [FeatureLevel.Level_11_1, FeatureLevel.Level_11_0],
                                          out ID3D11Device? dev, out _, out ID3D11DeviceContext? ctx);
        if (hr.Failure || dev == null || ctx == null) { Console.WriteLine("  no D3D11 device, skipped"); return true; }
        using (dev) using (ctx)
        {
            using (var x = dev.QueryInterface<IDXGIDevice>()) using (var a = x.GetAdapter()) Console.WriteLine($"  {a.Description.Description}");
            bool ok = true;
            foreach (bool hd in new[] { false, true })
            {
                const int p = 12;
                var b = frame(320, 240, 400_000, 2000, hd); int n = b.Width * b.Height;
                var cpu = new ResidueSink(n, p); SpectralSampler.Parallel(b, cpu);
                var (gpu, _, _) = Dispatch(dev, ctx, "residue", p, b);
                int differ = 0; long total = 0;
                for (int i = 0; i < n; i++) for (int r = 0; r < p; r++) { total += cpu.Hits[i * p + r]; if (cpu.Hits[i * p + r] != gpu[r * n + i]) differ++; }
                bool good = differ <= n * p / 1000 && Math.Abs(total - gpu.Sum(v => (long)v)) <= total / 2000;
                ok &= good;
                Console.WriteLine($"  {(good ? "ok  " : "FAIL")} n mod {p} on the GPU against the CPU, {(hd ? "HD" : "standard")}: {differ} of {n * p} counts differ, {total} visits against {gpu.Sum(v => (long)v)}");
            }
            foreach (var (w, h) in new[] { (640, 480), (1920, 1080) })
            {
                var b = frame(w, h, 2_000_000, 50_000, false); double plain = 0;
                foreach (var (variant, p) in new[] { ("plain", 1), ("residue", 3), ("residue", 12), ("complex", 3) })
                {
                    double best = double.MaxValue, read = 0;
                    for (int i = 0; i < 3; i++) { var (_, ms, r) = Dispatch(dev, ctx, variant, p, b); if (ms < best) { best = ms; read = r; } }
                    if (plain == 0) plain = best;
                    Console.WriteLine($"       {w}x{h}, 2 M samples: {variant + (p > 1 ? " " + p : ""),-11} {best,6:0} ms x{best / plain:0.00}, read back {read:0} ms");
                }
            }
            return ok;
        }
    }
}
