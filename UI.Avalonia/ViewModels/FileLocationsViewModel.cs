// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// ViewModels/FileLocationsViewModel.cs
// #71 — Control Center > System > File locations: where each kind of file goes, and another folder for it.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reactive;
using System.Threading.Tasks;

using FracturingFog.Abstractions;

using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

public sealed class FileLocationsViewModel : ViewModelBase
{
    public FileLocationsViewModel(FileLocations? store = null)
    {
        Rows = Enum.GetValues<FileKind>().Select(k => new FileLocationRow(this, store, k)).ToList();
    }

    public IReadOnlyList<FileLocationRow> Rows { get; }

    /// <summary>Folder picker (title → path, null when cancelled).</summary>
    public Func<string, Task<string?>>? FolderRequested { get; set; }
    /// <summary>Shows a folder in the system's file manager.</summary>
    public Func<string, Task>? ShowRequested { get; set; }

    /// <summary>Looks at the disk again: a drive may have come or gone.</summary>
    public void Look() { foreach (var r in Rows) r.Look(); }
}

/// <summary>One kind of file.</summary>
public sealed class FileLocationRow : ViewModelBase
{
    private readonly FileLocationsViewModel _owner;
    private readonly FileLocations? _store;
    private readonly FileKind _kind;
    private string _problem = "";

    internal FileLocationRow(FileLocationsViewModel owner, FileLocations? store, FileKind kind)
    {
        (_owner, _store, _kind) = (owner, store, kind);
        ChooseCommand = ReactiveCommand.CreateFromTask(ChooseAsync);
        UsualCommand = ReactiveCommand.Create(() => Set(null));
        ShowCommand = ReactiveCommand.CreateFromTask(async () => { if (_owner.ShowRequested is { } show && CanShow) await show(Folder); });
        Look();
    }

    private FileLocations Store => _store ?? FileLocations.Current;

    public string Name => FileLocations.Name(_kind);
    public string About => _kind switch
    {
        FileKind.Pictures => "Where the save window opens for pictures and text art.",
        FileKind.Videos => "Where recordings go, and where the save window opens for videos. An Output profile with a folder of its own keeps it.",
        FileKind.Audio => "Where sound recordings go.",
        FileKind.Models => "Where the save window opens for meshes.",
        FileKind.Exports => "Where the save window opens for exported regions, themes, presets, bundles and batch scripts.",
        FileKind.Reports => "Where the tests and benchmarks of the Command panel write their reports.",
        FileKind.WorkFiles => "Frames of a recording or a video until it is finished. They need much room: a large, fast drive helps.",
        FileKind.ShaderCache => "Compiled graphics card programs. Without them the first use of each effect is slower.",
        _ => "Calculators saved from Equation Studio. Those in the old folder stay there: copy them to keep using them after the next start.",
    };

    /// <summary>The folder in use; empty where the save window opens where it was last.</summary>
    public string Folder => IsChosen && !HasProblem ? Store.Chosen(_kind)! : FileLocations.Usual(_kind);
    public string FolderText => Folder is { Length: > 0 } f ? f : "where you saved last";
    public bool IsChosen => Store.Chosen(_kind) != null;
    public bool HasFolder => Folder.Length > 0;
    /// <summary>The usual folder is made with its first file.</summary>
    public bool CanShow => Folder.Length > 0 && Directory.Exists(Folder);

    /// <summary>Why the chosen folder is not used.</summary>
    public string Problem { get => _problem; private set => this.RaiseAndSetIfChanged(ref _problem, value); }
    public bool HasProblem => _problem.Length > 0;

    public ReactiveCommand<Unit, Unit> ChooseCommand { get; }
    public ReactiveCommand<Unit, Unit> UsualCommand { get; }
    public ReactiveCommand<Unit, Unit> ShowCommand { get; }

    internal void Look() => Say(Store.Chosen(_kind) is { } p && FileLocations.Check(p) is { } why ? $"{why} {p}. The usual place is used instead." : "");

    private async Task ChooseAsync()
    {
        if (_owner.FolderRequested is not { } pick || await pick($"Folder for: {Name}") is not { Length: > 0 } path) return;
        // A folder that cannot be used is not taken over; the one before stays.
        if (FileLocations.Check(path) is { } why) { Say($"{why} {path}. Nothing was changed."); return; }
        Set(path);
    }

    private void Set(string? path)
    {
        try { Store.Choose(_kind, path); Look(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Say("The choice could not be saved: " + ex.Message);
        }
    }

    private void Say(string problem)
    {
        Problem = problem;
        foreach (var n in new[] { nameof(HasProblem), nameof(Folder), nameof(FolderText), nameof(IsChosen), nameof(HasFolder), nameof(CanShow) }) this.RaisePropertyChanged(n);
    }
}
