// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2111 — Control Center: region pictures and their cache, the gallery's chips and the commands by name, the
// Look cards' summary, and single detached cards. The gallery is driven through the shell as the app builds
// it; the pictures come from a counting stand-in for the renderer.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using System.Threading;

using FracturingFog.Abstractions.Assets;
using FracturingFog.Assets;
using FracturingFog.Hosting;
using FracturingFog.Input;
using FracturingFog.Inspector;
using FracturingFog.Models;
using FracturingFog.Pickers;
using FracturingFog.Rendering;
using FracturingFog.Rendering.Lighting;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.Services;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.UI.Avalonia.ViewModels.Animation;
using FracturingFog.ViewState;

using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S2111PictureTests
{
    [Fact]
    public void A_Shrunk_Frame_Keeps_Its_Mean_Colour()
    {
        // 64 x 40 in blocks of 4 x 4 whose mean is known: every other pixel is 0 or 200.
        var src = new uint[64 * 40];
        for (int y = 0; y < 40; y++) for (int x = 0; x < 64; x++) src[y * 64 + x] = ((x + y) & 1) == 0 ? 0xFF000000u : 0xFFC86432u;
        var dst = FrameThumbnail.Shrink(src, 64, 40, 16, 10)!;
        Assert.Equal(160, dst.Length);
        Assert.All(dst, p => Assert.Equal(0xFF643219u, p));   // half of C8, 64, 32
    }

    [Fact]
    public void A_Wider_Frame_Loses_Its_Sides_Evenly()
    {
        // 30 x 10 into 10 x 10: the middle third is kept.
        var src = new uint[300];
        for (int y = 0; y < 10; y++) for (int x = 0; x < 30; x++) src[y * 30 + x] = 0xFF000000u | (uint)x;
        var dst = FrameThumbnail.Shrink(src, 30, 10, 10, 10)!;
        Assert.Equal(10u, dst[0] & 255);
        Assert.Equal(19u, dst[9] & 255);
    }

    [Fact]
    public void A_Small_Frame_Grows_And_A_Short_Buffer_Is_Refused()
    {
        var dst = FrameThumbnail.Shrink(new[] { 0xFF102030u }, 1, 1, 4, 3)!;
        Assert.All(dst, p => Assert.Equal(0xFF102030u, p));
        Assert.Null(FrameThumbnail.Shrink(new uint[5], 3, 2, 4, 4));
        Assert.Null(FrameThumbnail.Shrink(null, 3, 2, 4, 4));
    }

    [Fact]
    public void Pictures_Are_Made_Newest_First_Two_At_A_Time_And_Old_Requests_Are_Given_Up()
    {
        using var gate = new ManualResetEventSlim();
        using var delivered = new CountdownEvent(RegionThumbnailQueue.Workers + RegionThumbnailQueue.MaxWaiting);
        var asked = new List<string>();
        int now = 0, most = 0;
        var queue = new RegionThumbnailQueue(name =>
        {
            lock (asked) { asked.Add(name); most = Math.Max(most, ++now); }
            gate.Wait(TimeSpan.FromSeconds(30));
            lock (asked) now--;
            return null;
        }, a => { a(); delivered.Signal(); });

        var cards = Enumerable.Range(0, RegionThumbnailQueue.Workers + RegionThumbnailQueue.MaxWaiting + 5)
            .Select(i => new RegionCard("r" + i, "Julia", true, false, queue)).ToList();
        for (int i = 0; i < RegionThumbnailQueue.Workers; i++) Assert.Null(cards[i].Thumbnail);
        Assert.True(SpinWait.SpinUntil(() => { lock (asked) return asked.Count == RegionThumbnailQueue.Workers; }, 10_000));
        foreach (var c in cards.Skip(RegionThumbnailQueue.Workers)) _ = c.Thumbnail;   // five more than can wait
        Assert.Equal("…", cards[^1].Placeholder);
        gate.Set();
        Assert.True(delivered.Wait(TimeSpan.FromSeconds(30)));

        Assert.Equal(RegionThumbnailQueue.Workers, most);
        // Newest first. The workers wake together, so which of them is noted first is chance.
        Assert.InRange(asked.IndexOf(cards[^1].Name), RegionThumbnailQueue.Workers, 3 * RegionThumbnailQueue.Workers);
        var givenUp = cards.Skip(RegionThumbnailQueue.Workers).Take(5).ToList();
        Assert.DoesNotContain(givenUp, c => asked.Contains(c.Name));
        Assert.Equal("no picture", cards[^1].Placeholder);

        // Shown again, a given-up card asks again; one that was answered does not.
        delivered.Reset(1);
        _ = cards[^1].Thumbnail;
        _ = givenUp[0].Thumbnail;
        Assert.True(delivered.Wait(TimeSpan.FromSeconds(30)));
        Assert.Contains(givenUp[0].Name, asked);
        Assert.Equal(1, asked.Count(n => n == cards[^1].Name));
    }
}

public sealed class S2111CardKeyTests
{
    [Fact]
    public void A_Card_Key_Names_A_Section_And_A_Title()
    {
        Assert.True(ControlCenterCards.TryParse("Performance/A / B", out var s, out var t));
        Assert.Equal((ControlCenterSection.Performance, "A / B"), (s, t));   // only the first slash cuts
        Assert.Equal("Performance/A / B", ControlCenterCards.KeyFor(s, t));
        // A section replaced in #2062 opens its replacement, like the section panels.
        Assert.True(ControlCenterCards.TryParse("ColorLight/Relief 3D", out s, out _));
        Assert.Equal(ControlCenterSection.Look, s);
        foreach (var bad in new[] { null, "", "Look", "Look/", "/Relief 3D", "Nowhere/Card", "99/Card" })
            Assert.False(ControlCenterCards.TryParse(bad, out _, out _), bad);
    }

    [Fact]
    public void Every_Card_Of_A_Section_Has_Its_Own_Title()
    {
        // The title is the key, so two cards with one title in a section would open the same window.
        string dir = Path.Combine(RepoRoot(), "UI.Avalonia", "Views", "ControlCenterSections");
        int cards = 0;
        foreach (var file in Directory.GetFiles(dir, "*.axaml"))
        {
            var titles = Regex.Matches(File.ReadAllText(file), "<Border [^>]*Classes=\"group\"[^>]*:Help\\.Label=\"([^\"]+)\"")
                .Select(m => m.Groups[1].Value).ToList();
            Assert.Equal(titles.Count, titles.Distinct().Count());
            cards += titles.Count;
        }
        Assert.True(cards >= 30, $"{cards} cards");
    }

    [Fact]
    public void A_Workspace_Keeps_Which_Card_A_Window_Showed()
    {
        Assert.Equal(40, (int)WindowRole.DetachedCard);
        var layout = new WorkspaceLayout { Name = "w" };
        foreach (var k in new[] { "Look/Relief 3D", "Home/Workspace" })
            layout.Satellites.Add(new SatelliteWindowState { Role = WindowRole.DetachedCard, CardKey = k, Visible = true, X = 5 });
        Assert.Equal(new[] { "Look/Relief 3D", "Home/Workspace" }, layout.Clone().Satellites.Select(s => s.CardKey));
        var back = System.Text.Json.JsonSerializer.Deserialize<WorkspaceLayout>(System.Text.Json.JsonSerializer.Serialize(layout))!;
        Assert.Equal(new[] { "Look/Relief 3D", "Home/Workspace" }, back.Satellites.Select(s => s.CardKey));
        // A workspace saved before cards existed has none.
        Assert.Null(System.Text.Json.JsonSerializer.Deserialize<SatelliteWindowState>("{\"Role\":4,\"Visible\":true}")!.CardKey);
    }

    private static string RepoRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "FracturingFogCLD.sln"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("repository root not found");
    }
}

public sealed class S2111LookSummaryTests
{
    private readonly FractalParameters _p = new();
    private int _renders;

    private LookSummaryViewModel New() => new(() => (FractalType.Mandelbrot, _p), () => _renders++);

    [Fact]
    public void Fresh_Parameters_Count_No_Change()
    {
        var look = New();
        Assert.Equal((0, 0), (look.ReliefChanged, look.LightingChanged));
        Assert.Equal("All settings at their defaults", look.ReliefChangedText);
        Assert.False(look.ReliefOn);
        Assert.Equal(0, _renders);
    }

    [Fact]
    public void The_Count_Is_The_Inspectors_Own()
    {
        var look = New();
        _p.Relief2DHeightScale += 1;
        _p.Relief2DCameraFovDeg += 5;
        var l = _p.Lighting; l.Light1.Intensity += 0.5; _p.Lighting = l;
        look.Refresh();
        Assert.Equal((2, 1), (look.ReliefChanged, look.LightingChanged));
        Assert.Equal("1 setting changed from default", look.LightingChangedText);
    }

    [Fact]
    public void The_Relief_Card_Edits_The_Live_Parameters()
    {
        var look = New();
        look.ReliefOn = true;
        Assert.True(_p.Relief2DEnabled);
        Assert.Equal(1, _renders);
        look.UseReliefModeCommand.Execute("3D view").Subscribe();
        Assert.True(_p.Relief2DRaymarch && look.IsReliefView && look.CanSetQuality);
        foreach (var rung in ReliefQualityLadder.Rungs)
        {
            look.UseQualityCommand.Execute(rung.Name).Subscribe();
            Assert.Equal(rung.Name, look.ReliefQuality);
            Assert.Equal(rung.Values["Relief2DSupersample"], _p.Relief2DSupersample);
        }
        _p.Relief2DSupersample = 2;
        look.Refresh();
        Assert.True(look.IsCustomQuality);
        look.UseReliefModeCommand.Execute("Flat relief").Subscribe();
        Assert.False(_p.Relief2DRaymarch);
    }

    [Fact]
    public void A_Fog_Look_Is_Lit_While_The_Fog_Is_Exactly_That_Look()
    {
        var look = New();
        Assert.Equal(VolumetricFxPresets.All.Select(p => p.Name), look.FogChips.Select(c => c.Name));
        foreach (var chip in look.FogChips)
        {
            look.UseFogCommand.Execute(chip).Subscribe();
            Assert.True(chip.IsOn, chip.Name);
            Assert.Equal(VolumetricFxPresets.ApplyByName(chip.Name, _p.Lighting), _p.Lighting);
        }
        var rays = look.FogChips.First(c => c.Name == "God rays");
        look.UseFogCommand.Execute(rays).Subscribe();
        var l = _p.Lighting; l.FogDensity += 0.01; _p.Lighting = l;
        look.Refresh();
        Assert.False(rays.IsOn);
        look.UseFogCommand.Execute(rays).Subscribe();   // the same look again puts it back
        Assert.True(rays.IsOn);
        Assert.Equal(0.45, _p.Lighting.FogDensity);
    }

    [Fact]
    public void Another_Parameter_Object_Is_Followed()
    {
        var current = new FractalParameters();
        var look = new LookSummaryViewModel(() => (FractalType.Julia, current), () => { });
        current = new FractalParameters { Relief2DEnabled = true };
        look.Refresh();
        Assert.True(look.ReliefOn);
        look.ReliefOn = false;
        Assert.False(current.Relief2DEnabled);
    }

    [Fact]
    public void The_Light_Line_Says_What_Is_On()
    {
        var l = new LightingFxData();
        Assert.Equal("no light · no fog", LookSummaryViewModel.Describe(l));
        l.Light1.Intensity = 1; l.Light3.Intensity = 0.5; l.ShadowSteps = 8; l.SsaoSamples = 4; l.FogDensity = 0.25;
        Assert.Equal("2 lights · shadows · AO · fog 0.25", LookSummaryViewModel.Describe(l));
    }
}

[Collection(FractalRegionLibraryCollection.Name)]   // writes the shared region library; serial, as a live host must be
public sealed class S2111RegionGalleryTests : IDisposable
{
    private const string Mine = "S2111 my region", Other = "S2111 my julia";

    private sealed class NullRenderer : IFractalRenderer
    {
        public void UpdateTexture(uint[] colorBuffer, int width, int height) { }
        public void Render() { }
        public void Resize(int width, int height) { }
        public string RendererDescription => "null";
        public bool VSync { get; set; }
        public void Dispose() { }
    }

    private readonly FractalViewState _vs = new() { FractalType = FractalType.Mandelbrot, CenterX = -0.5, Zoom = 1.0 };
    private readonly FractalRenderHost _host;
    private readonly HostColorThemeService _service;
    private readonly ShellViewModel _shell;
    private readonly ControlCenterViewModel _cc;
    private readonly Func<FractalRegion, int, int, uint[]?>? _renderer = RegionAssetSource.ThumbnailRenderer;
    private int _rendered;

    public S2111RegionGalleryTests()
    {
        AnimationBusHost.Initialize(() => { });
        var lib = FractalRegionLibrary.Instance;
        lib.UserRegions.RemoveAll(r => r.Name.StartsWith("S2111", StringComparison.Ordinal));
        lib.UserRegions.Add(new FractalRegion { Name = Mine, FractalType = FractalType.Mandelbrot, RegionType = RegionType.UserDefined, CenterX = -0.7, Zoom = 3 });
        lib.UserRegions.Add(new FractalRegion { Name = Other, FractalType = FractalType.Julia, RegionType = RegionType.UserDefined, Zoom = 1 });
        RegionAssetSource.ThumbnailRenderer = (r, w, h) => { _rendered++; return new uint[w * h]; };

        _host = new FractalRenderHost(new NullRenderer(), _vs, 64, 36, ColorPalette.BuiltIns[0]);
        _service = new HostColorThemeService(_host);
        _shell = new ShellViewModel(_host, new FractalInputController(_vs), _service, new HostHelpContentProvider());
        _cc = _shell.EnsureControlCenter();
        _shell.RefreshRegionListsFromService();
    }

    public void Dispose()
    {
        RegionAssetSource.ThumbnailRenderer = _renderer;
        FractalRegionLibrary.Instance.UserRegions.RemoveAll(r => r.Name.StartsWith("S2111", StringComparison.Ordinal));
        foreach (var n in new[] { Mine, Other, Mine + " 2" }) RegionFavourites.Set(n, false);
        AnimationBusHost.LookAhead = null;
        _host.Dispose();
    }

    private RegionCard Card(string name) => _cc.ShownRegions.First(c => c.Name == name);
    private string[] Shown => _cc.ShownRegions.Select(c => c.Name).ToArray();

    [Fact]
    public void The_Chips_Narrow_The_List_Together()
    {
        Assert.Contains(Mine, Shown);
        Assert.DoesNotContain(Other, Shown);                       // another type
        Assert.True(_cc.ShownRegions.Count > 5);
        _cc.RegionsMineOnly = true;
        Assert.All(_cc.ShownRegions, c => Assert.True(c.IsMine));
        Assert.Contains(Mine, Shown);
        _shell.FloatingMenu.RegionsAllTypes = true;                // the chip above keeps its effect
        Assert.Contains(Other, Shown);
        _cc.ToggleRegionFavouriteCommand.Execute(Card(Other)).Subscribe();
        _cc.RegionsFavouritesOnly = true;
        Assert.Equal(new[] { Other }, Shown);
        _cc.RegionsMineOnly = false;
        Assert.Contains(Other, Shown);
        _cc.ToggleRegionFavouriteCommand.Execute(Card(Other)).Subscribe();
        Assert.DoesNotContain(Other, Shown);                       // leaves the list with its star
    }

    [Fact]
    public void The_Rows_Hold_Every_Shown_Region_In_Order()
    {
        foreach (int columns in new[] { 3, 1, 2 })
        {
            _cc.RegionColumns = columns;
            Assert.Equal(Shown, _cc.RegionRows.SelectMany(r => r.Items).Select(c => c.Name));
            Assert.All(_cc.RegionRows.SkipLast(1), r => Assert.Equal(columns, r.Items.Count));
        }
    }

    [Fact]
    public void A_Star_Is_The_Same_In_The_Library_And_In_Quick_Switch()
    {
        _cc.ToggleRegionFavouriteCommand.Execute(Card(Mine)).Subscribe();
        Assert.Contains(LibraryFavourites.Key(AssetKind.Region, Mine), LibraryFavourites.Load());
        Assert.True(PickerStateStore.Shared.IsFavourite("quick", "qs:region:" + Mine));
        RegionFavourites.Set(Mine, false);

        // Starred in one of the others only: a favourite here, and clearing it here clears it there.
        PickerStateStore.Shared.ToggleFavourite("quick", "qs:region:" + Mine);
        _cc.RegionsFavouritesOnly = true;
        Assert.Contains(Mine, Shown);
        _cc.ToggleRegionFavouriteCommand.Execute(Card(Mine)).Subscribe();
        Assert.False(PickerStateStore.Shared.IsFavourite("quick", "qs:region:" + Mine));

        RegionFavourites.Set(Mine, true);
        RegionFavourites.Renamed(Mine, Mine + " 2");
        Assert.True(RegionFavourites.Snapshot()(Mine + " 2"));
        Assert.False(RegionFavourites.Snapshot()(Mine));
    }

    [Fact]
    public void A_Click_Goes_To_The_Region_And_Marks_Its_Card()
    {
        _cc.OpenRegionCommand.Execute(Card(Mine)).Subscribe();
        Assert.Equal(Mine, _shell.FloatingMenu.SelectedRegion);
        Assert.Equal(new[] { Mine }, _cc.ShownRegions.Where(c => c.IsSelected).Select(c => c.Name));
        Assert.Equal(Mine, _cc.RecentPlaces[0].Name);
        // A region that is gone from the library is not offered again.
        FractalRegionLibrary.Instance.UserRegions.RemoveAll(r => r.Name == Mine);
        _shell.RefreshRegionListsFromService();
        Assert.DoesNotContain(_cc.RecentPlaces, p => p.Name == Mine);
        Assert.DoesNotContain(Mine, Shown);
    }

    [Fact]
    public void The_Menu_Acts_On_Its_Own_Card()
    {
        string? deleted = null, exported = null;
        _shell.DeleteRegionRequested += (_, e) => deleted = e.Name;
        _shell.ExportRegionRequested += (_, n) => exported = n;
        var builtIn = _cc.ShownRegions.First(c => c.IsBuiltIn);
        _cc.OpenRegionCommand.Execute(builtIn).Subscribe();        // another region is selected
        _cc.DeleteRegionByNameCommand.Execute(Card(Mine)).Subscribe();
        _cc.ExportRegionCommand.Execute(Card(Mine)).Subscribe();
        Assert.Equal((Mine, Mine), (deleted, exported));
        deleted = null;
        _cc.DeleteRegionByNameCommand.Execute(builtIn).Subscribe();
        Assert.Null(deleted);
        _cc.EditRegionCommand.Execute(Card(Mine)).Subscribe();
        Assert.Equal(Mine, _shell.RegionEditor!.Name);
    }

    [Fact]
    public void An_Edited_Region_Gets_A_New_Picture()
    {
        // Content no other test draws: an editor opened on the usual one caches its picture (#2496).
        FractalRegionLibrary.Instance.UserRegions.First(r => r.Name == Mine).Zoom = 3.25;
        Assert.NotNull(_service.GetRegionThumbnailPng(Mine));
        Assert.NotNull(_service.GetRegionThumbnailPng(Mine));
        Assert.Equal(1, _rendered);                                // the second came from the cache
        FractalRegionLibrary.Instance.UserRegions.First(r => r.Name == Mine).Zoom = 4;
        Assert.NotNull(_service.GetRegionThumbnailPng(Mine));
        Assert.Equal(2, _rendered);
        Assert.Null(_service.GetRegionThumbnailPng("S2111 no such region"));
    }

    [Fact]
    public void A_Region_Too_Slow_To_Draw_Is_Tried_Once()
    {
        var limit = RegionThumbnails.SlowFailure;
        try
        {
            RegionAssetSource.ThumbnailRenderer = (_, _, _) => { _rendered++; return null; };
            // The slow list lasts for the process and is keyed by content: a zoom no other test uses.
            FractalRegionLibrary.Instance.UserRegions.First(r => r.Name == Mine).Zoom = 7;
            Assert.Null(_service.GetRegionThumbnailPng(Mine));
            Assert.Null(_service.GetRegionThumbnailPng(Mine));
            Assert.Equal(2, _rendered);                            // a quick failure may be temporary
            RegionThumbnails.SlowFailure = TimeSpan.Zero;
            Assert.Null(_service.GetRegionThumbnailPng(Mine));
            Assert.Null(_service.GetRegionThumbnailPng(Mine));
            Assert.Equal(3, _rendered);
            FractalRegionLibrary.Instance.UserRegions.First(r => r.Name == Mine).Zoom = 8;
            Assert.Null(_service.GetRegionThumbnailPng(Mine));     // edited: tried again
            Assert.Equal(4, _rendered);
        }
        finally { RegionThumbnails.SlowFailure = limit; }
    }

    [Fact]
    public void A_Picture_Render_Can_Be_Given_Up()
    {
        string theme = ColorPalette.GetStaticName(ColorPalette.BuiltIns[0]);
        foreach (var name in new[] { Mine, Other })
        {
            Assert.NotNull(_service.RenderRegionThumbnail(name, theme, null, 24, 15, CancellationToken.None));
            Assert.Null(_service.RenderRegionThumbnail(name, theme, null, 24, 15, new CancellationToken(true)));
        }
    }

    [Fact]
    public void One_Region_Is_Exported_And_Read_Back()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var r = ((IColorThemeService)_service).ExportRegionToFile(Mine, path);
            Assert.True(r.Success, r.ErrorMessage);
            Assert.Equal(1, r.RegionCount);
            FractalRegionLibrary.Instance.UserRegions.RemoveAll(x => x.Name.StartsWith("S2111", StringComparison.Ordinal));
            Assert.Equal(1, ((IColorThemeService)_service).ImportRegionsFromFile(path).Added);
            Assert.Equal(-0.7, FractalRegionLibrary.Instance.UserRegions.Single(x => x.Name == Mine).CenterX);
            var builtIn = FractalRegionLibrary.Instance.BuiltIns[0].Name;
            Assert.False(((IColorThemeService)_service).ExportRegionToFile(builtIn, path).Success);
        }
        finally { File.Delete(path); }
    }
}
