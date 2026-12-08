// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2196 (U0, epic #2195) — the graphics adapter FF's D3D11 / D3D12 devices go on, and the
// status bar naming the device a frame ran on. Server.Tests cannot load the D3D11 backend, so:
//   • the choice rules (GpuAdapterChoice.Choose) run on made-up adapter lists: high-performance
//     first, the most video memory without the preference API, a one-GPU machine unchanged, and
//     FF_GPU_ADAPTER by index / name / "default", with a fallback that says so;
//   • a source scan checks every D3D11 device creation goes through D3DAdapters (the hardware
//     side is --gpuinfo's job: Probes/GpuInfoProbe.cs);
//   • GpuRoute names the device, shortened, in the status tag;
//   • FF_GPU_ADAPTER is in the Environment catalogue.

using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using FracturingFog.Cli;
using FracturingFog.Render;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S2196GpuAdapterTests
{
    private static GpuAdapterInfo A(int i, string name, ulong mb, int hp = -1, bool software = false)
        => new(i, name, mb * 1024 * 1024, software, 0, 0, 1000 + i, hp);

    // A hybrid machine whose default adapter (index 0) is the integrated GPU.
    private static readonly GpuAdapterInfo[] Hybrid =
    [
        A(0, "Intel(R) UHD Graphics 770", 128, hp: 1),
        A(1, "NVIDIA GeForce RTX 5080", 16_303, hp: 0),
        A(2, "Microsoft Basic Render Driver", 0, hp: 2, software: true),
    ];

    [Fact]
    public void Auto_Picks_The_High_Performance_Gpu_Not_The_Default_Adapter()
    {
        var c = GpuAdapterChoice.Choose(Hybrid, null);
        Assert.Equal(1, c.Index);
        Assert.Equal("high-performance GPU", c.Reason);
        Assert.Equal(c, GpuAdapterChoice.Choose(Hybrid, ""));
        Assert.Equal(c, GpuAdapterChoice.Choose(Hybrid, " Auto "));
    }

    [Fact]
    public void A_Software_Adapter_Is_Never_The_Auto_Choice()
    {
        var list = new[] { A(0, "Microsoft Basic Render Driver", 0, hp: 0, software: true), A(1, "AMD Radeon RX 7900 XTX", 24_000, hp: 1) };
        Assert.Equal(1, GpuAdapterChoice.Choose(list, null).Index);
        // Only a software adapter: the runtime default, as before.
        Assert.Null(GpuAdapterChoice.Choose([list[0]], null).Index);
        Assert.Null(GpuAdapterChoice.Choose([], null).Index);
    }

    [Fact]
    public void Without_The_Preference_Api_The_Most_Video_Memory_Wins()
    {
        var list = new[] { A(0, "Intel(R) UHD Graphics", 128), A(1, "NVIDIA GeForce GT 710", 2_007), A(2, "NVIDIA GeForce GT 710", 2_007) };
        var c = GpuAdapterChoice.Choose(list, null);
        Assert.Equal(1, c.Index);   // ties: the lower index
        Assert.Contains("video memory", c.Reason);
    }

    [Fact]
    public void A_One_Gpu_Machine_Keeps_Its_Only_Adapter()
    {
        var list = new[] { A(0, "NVIDIA GeForce GT 710", 2_007, hp: 0), A(1, "Microsoft Basic Render Driver", 0, hp: 1, software: true) };
        Assert.Equal(0, GpuAdapterChoice.Choose(list, null).Index);
    }

    [Theory]
    [InlineData("0", 0)]          // by index: the integrated GPU
    [InlineData("2", 2)]          // by index: even the software adapter, when asked for
    [InlineData("intel", 0)]      // by name, case-insensitive
    [InlineData("5080", 1)]
    [InlineData("Basic Render", 2)]
    public void The_Override_Selects_Any_Adapter(string setting, int expected)
    {
        var c = GpuAdapterChoice.Choose(Hybrid, setting);
        Assert.Equal(expected, c.Index);
        Assert.Equal($"FF_GPU_ADAPTER={setting}", c.Reason);
    }

    [Fact]
    public void A_Name_Prefers_A_Hardware_Adapter()
    {
        var list = new[] { A(0, "Microsoft Basic Render Driver", 0, software: true), A(1, "Microsoft Hyper-V Video", 64) };
        Assert.Equal(1, GpuAdapterChoice.Choose(list, "microsoft").Index);
    }

    [Fact]
    public void Default_Restores_The_Old_Behaviour()
    {
        var c = GpuAdapterChoice.Choose(Hybrid, "DEFAULT");
        Assert.Null(c.Index);
        Assert.Contains("default adapter", c.Reason);
    }

    [Theory]
    [InlineData("9")]
    [InlineData("radeon")]
    public void An_Override_That_Matches_Nothing_Falls_Back_And_Says_So(string setting)
    {
        var c = GpuAdapterChoice.Choose(Hybrid, setting);
        Assert.Equal(1, c.Index);
        Assert.Equal($"FF_GPU_ADAPTER={setting} matches no adapter; high-performance GPU", c.Reason);
    }

    [Theory]
    [InlineData("NVIDIA GeForce RTX 5080", "RTX 5080")]
    [InlineData("Intel(R) UHD Graphics 770", "UHD Graphics 770")]
    [InlineData("AMD Radeon(TM) RX 7900 XTX", "Radeon RX 7900 XTX")]
    [InlineData("Cuda NVIDIA GeForce GT 710", "Cuda GT 710")]
    [InlineData("Microsoft Basic Render Driver", "WARP")]
    [InlineData("D3D11", "D3D11")]
    [InlineData("NVIDIA", "NVIDIA")]   // nothing left after dropping the brand: keep the name
    [InlineData(null, "GPU")]
    public void Short_Names_Drop_Brand_Words(string? name, string expected)
        => Assert.Equal(expected, GpuAdapterChoice.ShortName(name));

    [Fact]
    public void The_Status_Tag_Names_The_Device()
    {
        var r = GpuRoute.OnDevice("D3D11", "NVIDIA GeForce RTX 5080", "deep-zoom perturbation");
        Assert.Equal("NVIDIA GeForce RTX 5080", r.Reason);
        Assert.Equal("D3D11 on NVIDIA GeForce RTX 5080: deep-zoom perturbation", r.Detail);
        Assert.Equal("[GPU: RTX 5080]", r.StatusTag);
        Assert.Equal("[GPU fp32: RTX 5080]", (r with { Mode = "fp32" }).StatusTag);
        Assert.Equal("gpu    on: D3D11 on NVIDIA GeForce RTX 5080: deep-zoom perturbation", r.HudLine);

        // A kernel that does not know its device: the backend, once.
        var bare = GpuRoute.OnDevice("Vulkan", null);
        Assert.Equal("Vulkan", bare.Detail);
        Assert.Equal("[GPU: Vulkan]", bare.StatusTag);
        Assert.Equal("[GPU]", new GpuRoute(GpuRouteState.Gpu).StatusTag);
        Assert.Equal("[CPU: GPU compute off]", GpuRoute.Cpu("GPU compute off").StatusTag);
    }

    [Fact]
    public void Every_D3D11_Device_Creation_Goes_Through_The_Picker()
    {
        string root = RepoRoot();
        var direct = new Regex(@"D3D11CreateDevice\s*\(\s*(adapter\s*:\s*)?null\b");
        var offenders = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                     && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                     && !f.Contains($"{Path.DirectorySeparatorChar}Server.Tests{Path.DirectorySeparatorChar}")
                     && Path.GetFileName(f) != "D3DAdapters.cs")
            .Where(f => direct.IsMatch(File.ReadAllText(f)))
            .Select(f => Path.GetRelativePath(root, f))
            .ToList();
        Assert.True(offenders.Count == 0, "D3D11 devices made on the default adapter, not via D3DAdapters.CreateDevice: " + string.Join(", ", offenders));

        string dx12 = File.ReadAllText(Path.Combine(root, "Rendering.D3D", "DirectX12Renderer.cs"));
        Assert.Contains("D3DAdapters.AdapterForD3D12()", dx12);
    }

    [Fact]
    public void The_Switch_Is_In_The_Environment_Catalogue()
    {
        var e = EnvVarCatalog.Find(GpuAdapterChoice.EnvName);
        Assert.NotNull(e);
        Assert.Equal(EnvVarKind.Text, e!.Kind);
        Assert.Equal(EnvVarGroup.Renderer, e.Group);
        Assert.True(e.RequiresRestart);
        Assert.False(e.Developer);   // listed without "Show developer switches"
        Assert.Contains("--gpuinfo", e.Description);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "FracturingFogCLD.sln"))) dir = dir.Parent;
        return dir!.FullName;
    }
}
