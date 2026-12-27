// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #780 — a .json file imported into one kind from the Library: the files the program itself writes are read
// (regions file, themes file, the camelCase preset stores), another kind's file adds nothing, and an open
// Library panel shows the result.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

using FracturingFog.Abstractions.Assets;
using FracturingFog.Assets;
using FracturingFog.Hosting;
using FracturingFog.Input;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.UI.Avalonia.ViewModels.Animation;
using FracturingFog.ViewState;

using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(FractalRegionLibraryCollection.Name)]   // writes the shared stores; serial, as a live host must be
public sealed class S780LibraryJsonImportTests : IDisposable
{
    private sealed class NullRenderer : IFractalRenderer
    {
        public void UpdateTexture(uint[] colorBuffer, int width, int height) { }
        public void Render() { }
        public void Resize(int width, int height) { }
        public string RendererDescription => "null";
        public bool VSync { get; set; }
        public void Dispose() { }
    }

    private readonly FractalRenderHost _host;
    private readonly IColorThemeService _service;
    private readonly ShellViewModel _shell;
    private readonly string _tag = "S780 " + Guid.NewGuid().ToString("N")[..8];

    public S780LibraryJsonImportTests()
    {
        AnimationBusHost.Initialize(() => { });
        var vs = new FractalViewState { FractalType = FractalType.Mandelbrot, Zoom = 1 };
        _host = new FractalRenderHost(new NullRenderer(), vs, 64, 36, ColorPalette.BuiltIns[0]);
        _service = new HostColorThemeService(_host);
        _shell = new ShellViewModel(_host, new FractalInputController(vs), _service, new HostHelpContentProvider(), assetSources: AssetSourceRegistry.All());
    }

    public void Dispose()
    {
        foreach (var s in AssetSourceRegistry.All())
            foreach (var n in s.Enumerate().Where(d => d.Name.StartsWith("S780", StringComparison.Ordinal)).Select(d => d.Name).ToList())
                s.Delete(n);
        AnimationBusHost.LookAhead = null;
        _host.Dispose();
    }

    private static IAssetSource Source(AssetKind k) => AssetSourceRegistry.All().First(s => s.Kind == k);

    private string FileText(Func<string, bool> write)
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".json");
        try { Assert.True(write(path)); return File.ReadAllText(path); }
        finally { File.Delete(path); }
    }

    [Fact]
    public void A_Regions_File_Comes_Back_With_Its_Sandbox_Equation()
    {
        var regions = FractalRegionLibrary.Instance.UserRegions;
        var equations = SandboxEquationStore.Instance.Equations;
        equations.Add(new SandboxEquationEntry { Name = _tag + " eq", Source = "z*z + c" });
        regions.Add(new FractalRegion { Name = _tag, FractalType = FractalType.Sandbox, SandboxName = _tag + " eq", RegionType = RegionType.UserDefined, CenterX = -0.25, Zoom = 3 });
        string json = FileText(p => _service.ExportRegionToFile(_tag, p).Success);
        regions.RemoveAll(r => r.Name == _tag);
        equations.RemoveAll(e => e.Name == _tag + " eq");

        var s = _shell.ImportAssetsFromJson(AssetKind.Region, json, overwrite: false);
        Assert.Equal((1, 0, false), (s.Added, s.Failed, s.Unreadable));
        Assert.Equal(-0.25, regions.Single(r => r.Name == _tag).CenterX);
        Assert.Equal("z*z + c", SandboxEquationStore.Instance.GetByName(_tag + " eq")!.Source);

        // Again: skipped, or replaced when asked.
        Assert.Equal(1, _shell.ImportAssetsFromJson(AssetKind.Region, json, overwrite: false).Skipped);
        Assert.Equal(1, _shell.ImportAssetsFromJson(AssetKind.Region, json, overwrite: true).Replaced);
    }

    [Fact]
    public void A_Themes_File_Is_Read()
    {
        // The library's own form: enums as names, which the Library's importer could not read.
        var theme = new ColorThemeData { Name = _tag };
        string json = JsonSerializer.Serialize(new[] { theme }, UserColorThemeLibrary.BuildJsonOptions());
        Assert.Equal(1, _shell.ImportAssetsFromJson(AssetKind.ColorTheme, json, overwrite: false).Added);
        Assert.Contains(UserColorThemeLibrary.Instance.Themes, t => t.Name == _tag);
    }

    [Fact]
    public void Camel_Case_Presets_And_Enum_Names_Are_Read()
    {
        Assert.Equal(1, _shell.ImportAssetsFromJson(AssetKind.SlideshowConfig, $"[{{\"name\":\"{_tag}\"}}]", false).Added);
        string workspace = $"{{\"name\":\"{_tag}\",\"satellites\":[{{\"role\":\"DetachedCard\",\"cardKey\":\"Look/Relief 3D\",\"visible\":true}}]}}";
        Assert.Equal(1, _shell.ImportAssetsFromJson(AssetKind.Workspace, workspace, false).Added);
        var w = WorkspaceLayoutLibrary.Load().Layouts.Single(l => l.Name == _tag);
        Assert.Equal("Look/Relief 3D", Assert.Single(w.Satellites).CardKey);
    }

    [Fact]
    public void Every_Kind_Reads_Its_Own_Export_And_Refuses_Other_Kinds()
    {
        // The three equation stores have the same shape (Name, Source, …), so they can't be told apart.
        var code = new[] { AssetKind.UserEquation, AssetKind.SandboxEquation, AssetKind.UserBulb, AssetKind.UserSystem };
        var exports = new Dictionary<AssetKind, string>();
        foreach (var s in AssetSourceRegistry.All())
        {
            string seed = s.Kind == AssetKind.UserSystem
                ? JsonSerializer.Serialize(new { Name = _tag, Source = "x' = y\ny' = -x" })
                : s.Kind == AssetKind.LightingFx ? JsonSerializer.Serialize(new { name = _tag })   // its files are camelCase only
                : JsonSerializer.Serialize(new { Name = _tag });
            Assert.True(s.ImportJson(seed, true).Status is AssetImportStatus.Added or AssetImportStatus.Replaced, s.Kind.ToString());
            exports[s.Kind] = s.ExportJson(_tag)!;
            Assert.Equal(AssetImportStatus.Replaced, s.ImportJson(exports[s.Kind], true).Status);
        }
        foreach (var s in AssetSourceRegistry.All())
            foreach (var (kind, json) in exports)
            {
                if (kind == s.Kind || code.Contains(kind) && code.Contains(s.Kind)) continue;
                Assert.True(s.ImportJson(json, true).Status == AssetImportStatus.Failed, $"{kind} file read as {s.Kind}");
            }
    }

    [Fact]
    public void A_Library_Panel_On_Its_Own_Shows_The_Import()
    {
        var panel = _shell.CreateLibraryPanel(AssetKind.Region);
        Assert.False(_shell.IsAssetManagerVisible);
        AssetJsonImportEventArgs? asked = null;
        _shell.AssetJsonImportRequested += (_, e) => asked = e;
        panel.ImportJson();
        Assert.Equal(AssetKind.Region, asked!.Kind);
        string json = JsonSerializer.Serialize(new FractalRegion { Name = _tag, Zoom = 2 });
        Assert.Equal(1, _shell.ImportAssetsFromJson(asked.Kind, json, false).Added);
        Assert.Contains(panel.Items, i => i.Name == _tag);
    }
}
