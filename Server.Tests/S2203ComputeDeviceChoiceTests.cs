// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2203 — the ILGPU device FF's 3-D fractal kernels and GPU post-FX go on. Server.Tests has
// no GPU to enumerate, so:
//   • the choice rules (ComputeDeviceChoice.Choose) run on made-up device lists, including the
//     machine that found the bug (Intel Core Ultra iGPU listed before an RTX 5080, both fp64);
//   • a source scan checks Engine and Hosting pick ILGPU GPUs through ChooseGpuDevice, not
//     ILGPU's GetPreferredDevice (the hardware side is --gpuinfo's job: Probes/GpuInfoProbe.cs).
// #2204 — the GPU kernel bench's shallow-zoom case uses a zoom the fp32 kernel resolves.

using System;
using System.IO;
using System.Linq;
using FracturingFog.Render;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S2203ComputeDeviceChoiceTests
{
    private const long GB = 1024L * 1024 * 1024;

    private static ComputeDeviceInfo D(int order, string kind, string name, string vendor, long gb, bool fp64 = true)
        => new(order, kind, name, vendor, gb * GB, fp64);

    // The bug machine: ILGPU lists the CPU, then Intel OpenCL (fp64, a large shared-memory
    // figure), then CUDA. The first-fp64-GPU rule took the Intel device.
    private static readonly ComputeDeviceInfo[] Hybrid =
    [
        D(0, "CPU", "CPUAccelerator", "", 64),
        D(1, "OpenCL", "Intel(R) Graphics", "Intel(R) Corporation", 32),
        D(2, "Cuda", "NVIDIA GeForce RTX 5080", "NVIDIA", 16),
    ];

    [Fact]
    public void Auto_Picks_Cuda_Over_An_Intel_Igpu_Listed_First()
    {
        var c = ComputeDeviceChoice.Choose(Hybrid, null);
        Assert.Equal(2, c.Order);
        Assert.Equal("CUDA GPU", c.Reason);
    }

    [Fact]
    public void Auto_Picks_A_Non_Intel_OpenCL_Gpu_Over_Intel_Without_Cuda()
    {
        ComputeDeviceInfo[] amd =
        [
            D(0, "OpenCL", "Intel(R) UHD Graphics 770", "Intel(R) Corporation", 32),
            D(1, "OpenCL", "gfx1100", "Advanced Micro Devices, Inc.", 24),
        ];
        var c = ComputeDeviceChoice.Choose(amd, "auto");
        Assert.Equal(1, c.Order);
        Assert.Equal("discrete-class GPU over Intel graphics", c.Reason);
    }

    [Fact]
    public void Ties_Go_To_The_Most_Memory_Then_List_Order()
    {
        ComputeDeviceInfo[] two =
        [
            D(0, "Cuda", "NVIDIA GeForce GT 710", "NVIDIA", 2),
            D(1, "Cuda", "NVIDIA GeForce RTX 5080", "NVIDIA", 16),
        ];
        var c = ComputeDeviceChoice.Choose(two, null);
        Assert.Equal(1, c.Order);
        Assert.Equal("CUDA GPU, most memory", c.Reason);

        ComputeDeviceInfo[] same = [D(0, "Cuda", "A", "NVIDIA", 8), D(1, "Cuda", "B", "NVIDIA", 8)];
        Assert.Equal(0, ComputeDeviceChoice.Choose(same, null).Order);
    }

    [Fact]
    public void Only_Intel_Graphics_Is_Still_Used()
    {
        ComputeDeviceInfo[] intel = [D(0, "CPU", "CPUAccelerator", "", 16), D(1, "OpenCL", "Intel(R) Arc(TM) Graphics", "Intel(R) Corporation", 8)];
        var c = ComputeDeviceChoice.Choose(intel, null);
        Assert.Equal(1, c.Order);
        Assert.Equal("only Intel graphics available", c.Reason);
    }

    [Fact]
    public void Fp64_Is_Required_For_The_3D_Kernels_But_Not_For_Post_Fx()
    {
        ComputeDeviceInfo[] noFp64 =
        [
            D(0, "CPU", "CPUAccelerator", "", 16),
            D(1, "OpenCL", "Intel(R) UHD Graphics 630", "Intel(R) Corporation", 8, fp64: false),
        ];
        var strict = ComputeDeviceChoice.Choose(noFp64, null);
        Assert.Null(strict.Order);
        Assert.Equal("no fp64 GPU device", strict.Reason);

        var post = ComputeDeviceChoice.Choose(noFp64, null, requireFloat64: false);
        Assert.Equal(1, post.Order);

        // An fp64 GPU later in the list beats an fp32-only one earlier, whatever its rank.
        ComputeDeviceInfo[] mixed = [D(0, "Cuda", "fp32 only", "NVIDIA", 8, fp64: false), D(1, "OpenCL", "Intel(R) Graphics", "Intel", 8)];
        Assert.Equal(1, ComputeDeviceChoice.Choose(mixed, null).Order);
    }

    [Fact]
    public void Cpu_Backends_Are_Never_Chosen()
    {
        ComputeDeviceInfo[] cpuOnly = [D(0, "CPU", "CPUAccelerator", "", 64), D(1, "Velocity", "Velocity", "", 64)];
        Assert.Null(ComputeDeviceChoice.Choose(cpuOnly, null).Order);
        Assert.Null(ComputeDeviceChoice.Choose(cpuOnly, "CPU").Order);
    }

    [Fact]
    public void Default_Restores_The_First_Gpu_Rule()
    {
        var c = ComputeDeviceChoice.Choose(Hybrid, "default");
        Assert.Equal(1, c.Order);
        Assert.Equal("first GPU ILGPU lists (FF_GPU_ADAPTER=default)", c.Reason);
    }

    [Theory]
    [InlineData("5080", 2)]
    [InlineData("rtx", 2)]
    [InlineData("intel", 1)]
    public void A_Name_Part_Picks_That_Device(string setting, int expected)
    {
        var c = ComputeDeviceChoice.Choose(Hybrid, setting);
        Assert.Equal(expected, c.Order);
        Assert.Equal($"FF_GPU_ADAPTER={setting}", c.Reason);
    }

    [Fact]
    public void A_Dxgi_Index_Matches_No_Device_And_Says_So()
    {
        var c = ComputeDeviceChoice.Choose(Hybrid, "1");
        Assert.Equal(2, c.Order);
        Assert.Equal("FF_GPU_ADAPTER=1 matches no compute device; CUDA GPU", c.Reason);
    }

    [Fact]
    public void Naming_A_Device_Without_Fp64_Falls_Back_And_Says_So()
    {
        ComputeDeviceInfo[] list = [D(0, "OpenCL", "Intel(R) UHD Graphics 630", "Intel", 8, fp64: false), D(1, "Cuda", "NVIDIA GeForce GT 710", "NVIDIA", 2)];
        var c = ComputeDeviceChoice.Choose(list, "uhd");
        Assert.Equal(1, c.Order);
        Assert.Equal("FF_GPU_ADAPTER=uhd names a device without fp64; CUDA GPU", c.Reason);
    }

    [Fact]
    public void Engine_And_Hosting_Pick_Ilgpu_Gpus_Through_ChooseGpuDevice()
    {
        string root = RepoRoot();
        string sep = Path.DirectorySeparatorChar.ToString();
        // AcceleratorProbe reports ILGPU's own preferred device on purpose (a platform smoke).
        string[] allowed = [$"{sep}Engine{sep}Calculators{sep}AcceleratorProbe.cs"];
        var offenders = new[] { "Engine", "Hosting" }
            .SelectMany(d => Directory.EnumerateFiles(Path.Combine(root, d), "*.cs", SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{sep}bin{sep}") && !f.Contains($"{sep}obj{sep}") && !allowed.Any(a => f.EndsWith(a, StringComparison.Ordinal)))
            .Where(f =>
            {
                string src = File.ReadAllText(f);
                return src.Contains("GetPreferredDevice(preferCPU: false)", StringComparison.Ordinal)
                    && !src.Contains("ChooseGpuDevice(", StringComparison.Ordinal);
            })
            .Select(f => Path.GetRelativePath(root, f))
            .ToList();
        Assert.True(offenders.Count == 0, "ILGPU GPU picked without ChooseGpuDevice (#2203): " + string.Join(", ", offenders));

        string host = File.ReadAllText(Path.Combine(root, "Engine", "Calculators", "Gpu", "GpuAcceleratorHost.cs"));
        int sel = host.IndexOf("internal static Device? SelectFloat64Device", StringComparison.Ordinal);
        Assert.True(sel >= 0);
        Assert.Contains("ChooseGpuDevice(", host.Substring(sel, 600), StringComparison.Ordinal);
    }

    // #2204 — MandelbrotGpuKernelBench.SpZoomDeep (1e3): the seahorse view resolves in fp32 at
    // both bench sizes, so the SpZoom1e3 case times the GPU. The old 1e4 did not (#1611).
    [Theory]
    [InlineData(640, 360)]
    [InlineData(1920, 1080)]
    public void Gpu_Kernel_Bench_Shallow_Zoom_Resolves_In_Fp32(int w, int h)
    {
        const double cx = -0.743643887037151, cy = 0.131825904205330;
        Assert.True(MandelbrotCalculator.Fp32GpuResolves(cx, cy, 1e3, w, h));
        if (MandelbrotCalculator.Fp32MinPixelUlps == 8)
            Assert.False(MandelbrotCalculator.Fp32GpuResolves(cx, cy, 1e4, w, h));
        string bench = File.ReadAllText(Path.Combine(RepoRoot(), "Benchmarks", "MandelbrotGpuKernelBench.cs"));
        Assert.Contains("public const double SpZoomDeep = 1e3;", bench, StringComparison.Ordinal);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "FracturingFogCLD.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("FracturingFogCLD.sln not found above the test binaries");
    }
}
