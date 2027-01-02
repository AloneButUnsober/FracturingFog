// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.IO;

using FracturingFog.Abstractions;
using FracturingFog.Models;

using Xunit;

namespace FracturingFog.Server.Tests;

/// <summary>#71 — the folder of each kind of file.</summary>
public sealed class S71FileLocationsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("ff-71-").FullName;
    private string File_ => Path.Combine(_dir, "file-locations.json");
    private string Sub(string name) => Directory.CreateDirectory(Path.Combine(_dir, name)).FullName;
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void A_choice_is_used_kept_and_taken_back()
    {
        var l = new FileLocations(File_);
        foreach (var k in Enum.GetValues<FileKind>())
        {
            Assert.Null(l.Chosen(k));
            Assert.Equal(FileLocations.Usual(k), l.Folder(k));
            string to = Sub(k.ToString());
            l.Choose(k, to);
            Assert.Equal(to, l.Folder(k));
            Assert.Empty(Directory.GetFileSystemEntries(to));   // the look whether it can be written to leaves nothing
        }
        var again = new FileLocations(File_);
        Assert.Equal(Sub("Videos"), again.Folder(FileKind.Videos));
        again.Choose(FileKind.Videos, null);
        Assert.Equal(FileLocations.Usual(FileKind.Videos), again.Folder(FileKind.Videos));
        var third = new FileLocations(File_);
        Assert.Null(third.Chosen(FileKind.Videos));
        Assert.Equal(Sub("WorkFiles"), third.Folder(FileKind.WorkFiles));
    }

    [Fact]
    public void A_missing_folder_is_neither_made_nor_forgotten_and_said_once()
    {
        string gone = Path.Combine(_dir, "gone");
        var l = new FileLocations(File_);
        l.Choose(FileKind.Videos, gone);
        var said = new List<string>();
        var before = FileLocations.Notice;
        FileLocations.Notice = said.Add;
        try
        {
            Assert.Equal(FileLocations.Usual(FileKind.Videos), l.Folder(FileKind.Videos));
            Assert.Null(l.Usable(FileKind.Videos));
            Assert.Single(said, s => s.Contains(gone));
            Assert.False(Directory.Exists(gone));
            Assert.Equal(gone, l.Chosen(FileKind.Videos));
            Assert.Contains(gone, Assert.Single(l.Problems()));
            Directory.CreateDirectory(gone);   // the drive is back
            Assert.Equal(gone, new FileLocations(File_).Folder(FileKind.Videos));
        }
        finally { FileLocations.Notice = before; }
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{ "Videos": null, "Nonsense": "C:\\x", "77": "C:\\y" }""")]
    public void A_damaged_file_means_the_usual_places(string text)
    {
        File.WriteAllText(File_, text);
        var l = new FileLocations(File_);
        foreach (var k in Enum.GetValues<FileKind>()) Assert.Null(l.Chosen(k));
    }

    [Theory]
    [InlineData("a.png", FileKind.Pictures)]
    [InlineData("a.EXR", FileKind.Pictures)]
    [InlineData("a.mp4", FileKind.Videos)]
    [InlineData("a.wav", FileKind.Audio)]
    [InlineData("a.stl", FileKind.Models)]
    [InlineData("regions.json", FileKind.Exports)]
    [InlineData("run.ps1", FileKind.Exports)]
    [InlineData(null, FileKind.Exports)]
    public void A_save_window_opens_by_the_kind_of_its_file(string? name, FileKind kind) => Assert.Equal(kind, FileLocations.KindOf(name));

    [Fact]
    public void The_places_that_make_files_ask_for_their_folder()
    {
        // One choice of this process: put back at once, other tests run beside this one.
        string work = Sub("work"), video = Sub("video");
        var l = FileLocations.Current;
        try
        {
            l.Choose(FileKind.WorkFiles, work);
            l.Choose(FileKind.Videos, video);
            Assert.Equal(Path.Combine(work, "a", "b"), FileLocations.Work("a", "b"));
            Assert.Equal(video, new OutputProfile().ResolveOutputFolder());
            Assert.Equal(@"D:\own", new OutputProfile { OutputFolder = @"D:\own" }.ResolveOutputFolder());
        }
        finally { l.Choose(FileKind.WorkFiles, null); l.Choose(FileKind.Videos, null); }
    }

    // Work files of a render went to the system's temporary folder in eight places.
    [Fact]
    public void No_renderer_goes_round_the_choice_for_work_files()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "FracturingFogCLD.sln"))) root = root.Parent!;
        foreach (string f in new[] { "Engine/Export/EquationMorphVideo.cs", "Engine/Export/SceneVideoRenderer.cs", "Engine/Imaging/FfmpegVideoWriter.cs",
                     "Engine/Rendering/FractalRenderHost.LiveRecord.cs", "Batch/BatchRenderer.cs", "Client/LiveCluster/LiveClusterTransports.cs", "Server/Cluster/FFWorkerAgent.cs" })
        {
            string text = File.ReadAllText(Path.Combine(root.FullName, f));
            Assert.DoesNotContain("GetTempPath", text);
            Assert.Contains("FileLocations.Work(", text);
        }
    }
}
