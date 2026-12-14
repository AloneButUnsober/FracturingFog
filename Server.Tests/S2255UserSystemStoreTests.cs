// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2255 — Physics Lab P5a: the system store, the built-in examples, Library › Systems and Save from
// the User System Params form.
//
// Independent checks (issue done-when):
//  - a saved system round-trips through the store FILE (re-read from disk), and a corrupt neighbour
//    entry neither stops the load nor is lost on the next save;
//  - an import goes through the JSON safeguard (ImportedJson) from a damaged file;
//  - the Library lists the examples in their groups, then the user's systems;
//  - opening a system (its text and settings on fresh params) renders the same fates, pixel for
//    pixel, as the preset region it came from, set up by the region path;
//  - every built-in example parses.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

using FracturingFog;
using FracturingFog.Abstractions;
using FracturingFog.Abstractions.Assets;
using FracturingFog.Assets;
using FracturingFog.Rendering;
using FracturingFog.Models;
using FracturingFog.Scattering;
using FracturingFog.UI.Avalonia.ViewModels;

using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(S2255Collection.Name)]
public sealed class S2255UserSystemStoreTests
{
    private static string FilePath => Path.Combine(AppDataPaths.Root, "usersystems.json");

    private static void Fresh()
    {
        UserSystemExamples.Register();
        var store = UserSystemStore.Instance;
        store.Systems.Clear();
        try { File.Delete(FilePath); } catch { }
        store.Load();
    }

    private static FractalParameters RegionParams(string regionName, out FractalRegion region)
    {
        region = FractalRegionLibrary.Instance.BuiltIns.Single(r => r.Name == regionName);
        var p = new FractalParameters();
        region.ApplyFamilyParams(p);
        return p;
    }

    // ── Built-in examples ──

    [Fact]
    public void Every_Example_Parses_And_Comes_From_A_Shipped_Preset()
    {
        UserSystemExamples.Register();
        var all = UserSystemStore.BuiltIns;
        Assert.Equal(UserSystemExamples.Table.Length, all.Count);
        foreach (var e in all)
        {
            Assert.True(RealSystem.TryParse(e.Source, out _, out var err), $"{e.Name}: {err}");
            Assert.All(e.Name, ch => Assert.True(ch < 128, $"{e.Name}: ASCII names only"));
            var region = FractalRegionLibrary.Instance.BuiltIns.Single(r => r.Name == e.RegionName);
            Assert.Equal(region.FractalType, e.FractalType);
            Assert.Equal(region.Params!.UserSysText, e.Source);
            Assert.False(string.IsNullOrWhiteSpace(e.Note));
            Assert.NotEqual(UserSystemGroups.Mine, e.Group);
        }
        // Listed group by group, in the board-45 order.
        var ranks = all.Select(e => UserSystemGroups.Rank(e.Group)).ToList();
        Assert.Equal(ranks.OrderBy(r => r), ranks);
    }

    [Fact]
    public void An_Example_Carries_Every_Setting_Of_Its_Preset()
    {
        UserSystemExamples.Register();
        foreach (var e in UserSystemStore.BuiltIns)
        {
            var want = RegionParams(e.RegionName!, out var region);
            var got = new FractalParameters();
            got.UserSysP0 = 99; got.UserSysMaxTime = 7; got.UserSysVolumeGrid = 17;   // stale values a load must overwrite
            e.ApplyTo(got);
            foreach (var pi in UserSystemEntry.SettingProperties.Append(typeof(FractalParameters).GetProperty(nameof(FractalParameters.UserSysText))!))
                Assert.True(Equals(pi.GetValue(want), pi.GetValue(got)), $"{e.Name}: {pi.Name} {pi.GetValue(want)} != {pi.GetValue(got)}");
            Assert.Equal(region.CenterX, e.CenterX);
            Assert.Equal(region.CenterY, e.CenterY);
            Assert.Equal(region.Zoom, e.Zoom);
        }
    }

    [Theory]
    [InlineData("User System - Duffing Wells")]
    [InlineData("User System - Driven Duffing Sections")]
    [InlineData("User System - Henon Map")]
    public void Opening_A_Saved_Copy_Renders_The_Same_Fates_As_The_Preset(string regionName)
    {
        Fresh();
        var want = RegionParams(regionName, out var region);
        // Saved from the preset's live state (Save in the form), then re-read from the file.
        var entry = UserSystemEntry.Capture("Preset copy", region.FractalType, want, region.CenterX, region.CenterY, region.Zoom);
        Assert.NotNull(UserSystemStore.Instance.SaveSystem(entry));
        UserSystemStore.Instance.Load();
        var loaded = UserSystemStore.Instance.GetSaved("Preset copy")!;

        var got = new FractalParameters();   // the defaults: the driven pendulum
        loaded.ApplyTo(got);
        const int w = 48, h = 32;
        sbyte[] Fates(FractalParameters p, double cx, double cy, double zoom)
        {
            var c = new UserSystemCalculator(w, h) { ColorMap = new HsvPalette(), FractalParameters = p, CenterX = cx, CenterY = cy, Zoom = zoom };
            c.Calculate(TestContext.Current.CancellationToken);
            return c.GateBuffer.ToArray();
        }
        var a = Fates(want, region.CenterX, region.CenterY, region.Zoom);
        var b = Fates(got, loaded.CenterX!.Value, loaded.CenterY!.Value, loaded.Zoom!.Value);
        Assert.Equal(a, b);
        Assert.True(a.Distinct().Count() > 1, "the test view shows more than one fate");
        UserSystemStore.Instance.Remove("Preset copy");
    }

    // ── The store file ──

    [Fact]
    public void A_Saved_System_Round_Trips_Through_The_File()
    {
        Fresh();
        var p = new FractalParameters
        {
            UserSysText = "state x v\nparam k = 2 [0, 5]\nx' = v\nv' = -k*x - 0.1*v\nattractor rest at 0 0 radius 0.05",
            UserSysMaxTime = 33.5, UserSysTolerance = 3e-9, UserSysStepBudget = 123_456,
            UserSysGpuPrecision = BlackHoleGpuPrecision.Single, UserSysVolumeShow = UserSystemVolumeShow.OneFate,
        };
        p.ResetUserSysSlots();
        p.UserSysP0 = 1.25;
        var saved = UserSystemStore.Instance.SaveSystem(UserSystemEntry.Capture("Spring", FractalType.UserSystemVolume, p, 0.5, -0.25, 3.0));
        Assert.NotNull(saved);
        Assert.True(File.Exists(FilePath));

        UserSystemStore.Instance.Systems.Clear();
        UserSystemStore.Instance.Load();
        var e = UserSystemStore.Instance.GetSaved("spring");   // names are case-insensitive
        Assert.NotNull(e);
        Assert.Equal(FractalType.UserSystemVolume, e!.FractalType);
        Assert.Equal(UserSystemGroups.Mine, e.Group);
        Assert.Equal((0.5, -0.25, 3.0), (e.CenterX!.Value, e.CenterY!.Value, e.Zoom!.Value));
        var q = new FractalParameters();
        e.ApplyTo(q);
        foreach (var pi in UserSystemEntry.SettingProperties)
            Assert.True(Equals(pi.GetValue(p), pi.GetValue(q)), $"{pi.Name}: {pi.GetValue(p)} != {pi.GetValue(q)}");
        Assert.Equal(p.UserSysText, q.UserSysText);
        Assert.Same(e, UserSystemStore.Instance.FindBySource(p.UserSysText.Replace("\n", "\r\n") + "\n\n"));
        UserSystemStore.Instance.Remove("Spring");
        Assert.Null(UserSystemStore.Instance.GetSaved("Spring"));
    }

    [Fact]
    public void A_Corrupt_Neighbour_Entry_Is_Skipped_And_Kept()
    {
        Fresh();
        string good = JsonSerializer.Serialize(new { Name = "Good", Source = "state x v\nx' = v\nv' = -x" });
        string bad = "{ \"Name\": \"Broken\", \"Source\": \"state x\", \"Settings\": 42 }";
        File.WriteAllText(FilePath, "[ " + good + ", " + bad + " ]");
        var store = UserSystemStore.Instance;
        store.Load();
        Assert.Equal(new[] { "Good" }, store.Systems.Select(s => s.Name));
        Assert.Equal(1, store.UnreadableCount);
        store.SaveSystem(new UserSystemEntry { Name = "Second", Source = "state x\nx' = -x" });
        string after = File.ReadAllText(FilePath);
        Assert.Contains("\"Broken\"", after);   // the entry this build cannot read is kept on disk
        Assert.Contains("\"Second\"", after);
        Fresh();
    }

    [Fact]
    public void Built_In_Names_Cannot_Be_Saved_Over()
    {
        Fresh();
        var builtIn = UserSystemStore.BuiltIns[0];
        Assert.Null(UserSystemStore.Instance.SaveSystem(new UserSystemEntry { Name = builtIn.Name.ToUpperInvariant(), Source = "state x\nx' = 1" }));
        Assert.NotNull(UserSystemStore.NameProblem(builtIn.Name));
        Assert.NotNull(UserSystemStore.NameProblem("  "));
        Assert.Null(UserSystemStore.NameProblem("Mine"));
        // A file entry named like a built-in (written by hand) is not loaded over it.
        File.WriteAllText(FilePath, JsonSerializer.Serialize(new[] { new { Name = builtIn.Name, Source = "state x\nx' = 1" } }));
        UserSystemStore.Instance.Load();
        Assert.Empty(UserSystemStore.Instance.Systems);
        Assert.Same(builtIn, UserSystemStore.Instance.Get(builtIn.Name));
        Fresh();
    }

    // ── Import / export through the Library source ──

    [Fact]
    public void An_Import_Goes_Through_The_Json_Safeguard()
    {
        Fresh();
        var src = new UserSystemAssetSource();
        // A built-in exports as a copy of itself; renamed and written as a damaged file (UTF-16 with a
        // BOM, a comment and a trailing comma), it imports into My systems.
        string json = src.ExportJson("Duffing wells")!;
        Assert.Contains("\"CopiedFrom\": \"Duffing wells\"", json);
        string renamed = AssetNames.WithName(json, "Wells (imported)")!;
        string damaged = renamed.Replace("{", "{ // exported from Fracturing Fog\n").TrimEnd().TrimEnd('}') + ",\n}";
        string path = Path.Combine(AppDataPaths.Root, "s2255-import.json");
        File.WriteAllText(path, damaged, new UnicodeEncoding(bigEndian: false, byteOrderMark: true));
        var report = new ImportTextReport();
        string text = ImportedJson.ReadFile(path, report);
        Assert.True(report.HasFixes);
        Assert.Equal(AssetImportStatus.Added, src.ImportJson(text, overwrite: false).Status);
        var e = UserSystemStore.Instance.GetSaved("Wells (imported)")!;
        Assert.Equal(UserSystemStore.GetBuiltIn("Duffing wells")!.Source, e.Source);
        Assert.Equal(UserSystemGroups.Mine, e.Group);
        Assert.Equal(AssetImportStatus.SkippedExists, src.ImportJson(text, overwrite: false).Status);
        // Refused: a built-in's name, no text, not JSON.
        Assert.Equal(AssetImportStatus.Failed, src.ImportJson(json, overwrite: true).Status);
        Assert.Equal(AssetImportStatus.Failed, src.ImportJson("{\"Name\":\"Empty\",\"Source\":\"\"}", overwrite: true).Status);
        Assert.Equal(AssetImportStatus.Failed, src.ImportJson("not json", overwrite: true).Status);
        File.Delete(path);
        Fresh();
    }

    // ── Library › Systems ──

    [Fact]
    public void The_Library_Lists_The_Examples_In_Their_Groups_Then_Mine()
    {
        Fresh();
        UserSystemStore.Instance.SaveSystem(new UserSystemEntry { Name = "Aardvark", Source = "state x\nx' = -x" });
        var lib = LibraryTestHost.Make(new UserSystemAssetSource());
        Assert.True(lib.IsCode);
        var items = lib.Items.ToList();
        Assert.Equal(UserSystemStore.BuiltIns.Count + 1, items.Count);
        var groups = items.Select(i => i.Descriptor.Group!).ToList();
        Assert.Equal(groups.Select(UserSystemGroups.Rank).OrderBy(r => r), groups.Select(UserSystemGroups.Rank));
        Assert.Equal("Aardvark", items[^1].Name);   // My systems last, though it sorts first by name
        Assert.All(items.Take(items.Count - 1), i => Assert.True(i.IsBuiltIn));
        Assert.False(items[^1].IsBuiltIn);
        Assert.StartsWith("Pendulums · built-in", items[0].Subtitle);
        Assert.Equal("Open in Physics Lab", LibraryViewModel.PrimaryLabelFor(AssetKind.UserSystem));   // #2256
        Assert.Contains("state", LibraryViewModel.SourcePreview(new UserSystemAssetSource().ExportJson(items[0].Name)));

        // Searching a group name finds its systems; Duplicate copies a built-in into My systems.
        lib.Search = "celestial";
        Assert.Equal(2, lib.Items.Count);
        lib.Search = "";
        string? copy = ((IAssetSource)new UserSystemAssetSource()).Duplicate("Henon map");
        Assert.Equal("Henon map (copy)", copy);
        var c = UserSystemStore.Instance.GetSaved(copy)!;
        Assert.Equal(("Henon map", UserSystemGroups.Mine), (c.CopiedFrom, c.Group));
        Assert.False(new UserSystemAssetSource().Delete("Henon map"));   // built-ins are not deleted
        Fresh();
    }

    // ── Save from the Params form ──

    [Fact]
    public void The_Form_Picks_The_System_By_Its_Text_And_Saves_A_Copy_Of_A_Built_In()
    {
        Fresh();
        LibraryTestHost.EnsureRx();
        var wells = UserSystemStore.GetBuiltIn("Duffing wells")!;
        var p = new FractalParameters();
        wells.ApplyTo(p);
        var vm = new FractalParamsViewModel(FractalType.UserSystemBasins, p)
        {
            UserSysViewProvider = () => (0.1, 0.2, 0.7),
        };
        vm.RefreshUserSysSystems();
        Assert.Equal("Duffing wells", vm.UserSysPicked?.Name);
        Assert.True(vm.UserSysPicked!.IsBuiltIn);
        Assert.Equal("Duffing wells (copy)", vm.UserSysSaveName);
        string? opened = null;
        vm.UserSysOpenRequested += n => opened = n;

        // Saving under the built-in's name is refused; the suggested copy name saves.
        vm.UserSysSaveName = "Duffing wells";
        Assert.Null(vm.SaveUserSystem());
        Assert.Contains("read-only", vm.UserSysSaveStatus);
        vm.UserSysSaveName = "Duffing wells (copy)";
        vm.UserSysSliders[0].Value = 0.3;
        var saved = vm.SaveUserSystem();
        Assert.NotNull(saved);
        Assert.Equal("Duffing wells", saved!.CopiedFrom);
        Assert.Equal((0.1, 0.2, 0.7), (saved.CenterX!.Value, saved.CenterY!.Value, saved.Zoom!.Value));
        Assert.Equal("0.3", saved.Settings![nameof(FractalParameters.UserSysP0)]);
        // The text now matches the saved copy first; picking from the list asks the host to open.
        Assert.Equal("Duffing wells (copy)", vm.UserSysPicked?.Name);
        Assert.Null(opened);
        vm.UserSysPicked = vm.UserSysSystems.First(i => i.Name == "Henon map");
        Assert.Equal("Henon map", opened);

        // Text that does not parse is not saved; an edited text reads as unsaved.
        vm.UserSysText = "state x\nx' = ";
        Assert.Null(vm.UserSysPicked);
        Assert.Null(vm.SaveUserSystem());
        Assert.StartsWith("Fix the system text first", vm.UserSysSaveStatus);
        Fresh();
    }
}

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class S2255Collection
{
    public const string Name = "S2255 user system store";
}

/// <summary>A Library view model over given sources (ReactiveUI set up once, as Library2071Tests).</summary>
internal static class LibraryTestHost
{
    private static readonly object s_lock = new();
    private static bool s_ready;

    public static void EnsureRx()
    {
        lock (s_lock)
        {
            if (s_ready) return;
            try { ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp(); } catch { }
            s_ready = true;
        }
    }

    public static LibraryViewModel Make(params IAssetSource[] sources)
    {
        EnsureRx();
        var core = new AssetManagerViewModel(sources);
        return new LibraryViewModel(core, sources, sources[0].Kind);
    }
}
