// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// UI.Avalonia/ViewModels/OutputProfileEditorViewModel.cs
//
// #2081 — the Output profile editor (opened by "Edit…" on any profile line).
// Edits copies of every saved profile; OK writes them back in one step
// (OutputProfileStore.ReplaceAll) and makes the selected one active, Cancel
// discards. Replaces the Video Settings dialog's output half and the Control
// Center's Quick Record option grid.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reactive;

using FracturingFog.Models;
using FracturingFog.Render;

using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

public sealed class OutputProfileEditorViewModel : ViewModelBase
{
    private static readonly LiveRecordingFormat[] s_formats =
    {
        LiveRecordingFormat.Mp4H264, LiveRecordingFormat.Mp4H265, LiveRecordingFormat.WebmVp9,
        LiveRecordingFormat.MkvFfv1, LiveRecordingFormat.Gif, LiveRecordingFormat.PngSequence,
    };

    private static readonly LiveRecordingQuality[] s_qualities =
    {
        LiveRecordingQuality.Lossless, LiveRecordingQuality.High, LiveRecordingQuality.Medium, LiveRecordingQuality.Low,
    };

    private static readonly VideoIterCapMode[] s_iterCaps =
    {
        VideoIterCapMode.Off, VideoIterCapMode.Global, VideoIterCapMode.PerTile,
    };

    private readonly List<OutputProfile> _profiles;
    private OutputProfile _p;
    private string _error = "";

    public OutputProfileEditorViewModel()
    {
        _profiles = OutputProfileStore.Names
            .Select(n => OutputProfileStore.Get(n))
            .Where(p => p != null)
            .Select(p => p!)
            .ToList();
        if (_profiles.Count == 0) _profiles.Add(new OutputProfile());
        string active = OutputProfileStore.Current.Name;
        _p = _profiles.FirstOrDefault(p => string.Equals(p.Name, active, StringComparison.OrdinalIgnoreCase)) ?? _profiles[0];
        Names = new ObservableCollection<string>(_profiles.Select(p => p.Name));

        NewCommand = ReactiveCommand.Create(() => Add(new OutputProfile { Name = Unique("Profile") }));
        DuplicateCommand = ReactiveCommand.Create(() => { var c = _p.Clone(); c.Name = Unique(_p.Name + " copy"); Add(c); });
        DeleteCommand = ReactiveCommand.Create(DeleteSelected);   // the button binds IsEnabled to CanDelete
    }

    // ── Profile list ──────────────────────────────────────────────────────

    public ObservableCollection<string> Names { get; }

    public string? SelectedName
    {
        get => _p.Name;
        set
        {
            if (value == null) return;   // ItemsSource refresh
            var hit = _profiles.FirstOrDefault(p => p.Name == value);
            if (hit == null || ReferenceEquals(hit, _p)) return;
            _p = hit;
            RaiseAll();
        }
    }

    public bool CanDelete => _profiles.Count > 1;

    public ReactiveCommand<Unit, Unit> NewCommand { get; }
    public ReactiveCommand<Unit, Unit> DuplicateCommand { get; }
    public ReactiveCommand<Unit, Unit> DeleteCommand { get; }

    private string Unique(string stem)
    {
        stem = string.IsNullOrWhiteSpace(stem) ? "Profile" : stem.Trim();
        if (!_profiles.Any(p => string.Equals(p.Name, stem, StringComparison.OrdinalIgnoreCase))) return stem;
        for (int n = 2; ; n++)
        {
            string c = $"{stem} {n}";
            if (!_profiles.Any(p => string.Equals(p.Name, c, StringComparison.OrdinalIgnoreCase))) return c;
        }
    }

    private void Add(OutputProfile p)
    {
        _profiles.Add(p);
        Names.Add(p.Name);
        _p = p;
        this.RaisePropertyChanged(nameof(CanDelete));
        RaiseAll();
    }

    private void DeleteSelected()
    {
        if (_profiles.Count <= 1) return;
        int i = _profiles.IndexOf(_p);
        _profiles.RemoveAt(i);
        Names.RemoveAt(i);
        _p = _profiles[Math.Min(i, _profiles.Count - 1)];
        this.RaisePropertyChanged(nameof(CanDelete));
        RaiseAll();
    }

    /// <summary>The selected profile's name; renaming updates the list entry.</summary>
    public string ProfileName
    {
        get => _p.Name;
        set
        {
            value ??= "";
            if (value == _p.Name) return;
            int i = _profiles.IndexOf(_p);
            _p.Name = value;
            Names[i] = value;   // replaces the item → the combo re-selects via SelectedName
            this.RaisePropertyChanged();
            this.RaisePropertyChanged(nameof(SelectedName));
            Validate();
        }
    }

    // ── Recording ─────────────────────────────────────────────────────────

    public IReadOnlyList<string> FormatChoices { get; } = s_formats.Select(OutputProfile.FormatLabel).ToList();
    public IReadOnlyList<string> QualityChoices { get; } = s_qualities.Select(q => q.ToString()).ToList();
    public IReadOnlyList<int> FpsChoices { get; } = new[] { 15, 24, 25, 30, 50, 60 };
    public IReadOnlyList<int> ScaleChoices { get; } = new[] { 100, 75, 50, 25 };
    public IReadOnlyList<string> IterCapChoices { get; } = new[]
    {
        "Off (full quality, strong-HW recommended)",
        "Global (per-frame adaptive multiplier)",
        "PerTile (per-band cap from prior frame stats)",
    };

    public bool Record { get => _p.Record; set { _p.Record = value; Touched(); } }

    public int FormatIndex
    {
        get => Math.Max(0, Array.IndexOf(s_formats, _p.Format));
        set
        {
            if (value < 0 || value >= s_formats.Length) return;
            _p.Format = s_formats[value];
            Touched();
            this.RaisePropertyChanged(nameof(IsQualityApplicable));
            this.RaisePropertyChanged(nameof(OfflineNote));
            this.RaisePropertyChanged(nameof(HasOfflineNote));
        }
    }

    public int QualityIndex
    {
        get => Math.Max(0, Array.IndexOf(s_qualities, _p.Quality));
        set
        {
            if (value < 0 || value >= s_qualities.Length) return;
            _p.Quality = s_qualities[value];
            Touched();
        }
    }

    public bool IsQualityApplicable => _p.IsQualityApplicable;

    /// <summary>Yellow note when the offline encoders (image slideshow recording,
    /// Scene export, batch) can't write the chosen format.</summary>
    public string OfflineNote => _p.IsOfflineEncodeExact
        ? ""
        : $"Image / Animation slideshow recordings and Scene export can't write {OutputProfile.FormatLabel(_p.Format)}: they save high-quality H.264 MP4 instead.";

    public bool HasOfflineNote => !_p.IsOfflineEncodeExact;

    public int CaptureFps { get => _p.CaptureFps; set { if (value > 0) { _p.CaptureFps = value; Touched(); } } }
    public int OutputFps { get => _p.OutputFps; set { if (value > 0) { _p.OutputFps = value; Touched(); } } }
    public int ScalePercent { get => _p.ScalePercent; set { if (value > 0) { _p.ScalePercent = value; Touched(); } } }

    public bool AskOnStop
    {
        get => _p.AskOnStop;
        set { _p.AskOnStop = value; Touched(); }
    }

    public string OutputFolder
    {
        get => _p.OutputFolder;
        set { _p.OutputFolder = value ?? ""; Touched(); this.RaisePropertyChanged(nameof(OutputFolderDisplay)); }
    }

    /// <summary>Folder shown in the UI — the resolved default when unset.</summary>
    public string OutputFolderDisplay => string.IsNullOrWhiteSpace(_p.OutputFolder)
        ? $"{_p.ResolveOutputFolder()} (default)"
        : _p.OutputFolder;

    // ── Live video quality ────────────────────────────────────────────────

    public int TaaSmoothing { get => _p.TaaSmoothing; set { _p.TaaSmoothing = Math.Clamp(value, 0, 100); Touched(); } }
    public bool BandDither { get => _p.BandDither; set { _p.BandDither = value; Touched(); } }
    public int BandDitherStrength { get => _p.BandDitherStrength; set { _p.BandDitherStrength = Math.Clamp(value, 0, 100); Touched(); } }

    public int IterCapIndex
    {
        get => Math.Max(0, Array.IndexOf(s_iterCaps, _p.IterCapMode));
        set
        {
            if (value < 0 || value >= s_iterCaps.Length) return;
            _p.IterCapMode = s_iterCaps[value];
            Touched();
        }
    }

    public string Summary => _p.Summary;

    // ── Validation / commit ───────────────────────────────────────────────

    public string Error
    {
        get => _error;
        private set
        {
            this.RaiseAndSetIfChanged(ref _error, value);
            this.RaisePropertyChanged(nameof(HasError));
        }
    }

    public bool HasError => _error.Length > 0;

    private void Validate()
    {
        var names = _profiles.Select(p => (p.Name ?? "").Trim()).ToList();
        if (names.Any(n => n.Length == 0))
            Error = "Every profile needs a name.";
        else if (names.GroupBy(n => n, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1))
            Error = "Two profiles have the same name.";
        else
            Error = "";
    }

    /// <summary>Write every profile back and activate the selected one. False
    /// (nothing written) while the names are invalid.</summary>
    public bool Commit()
    {
        Validate();
        if (HasError) return false;
        foreach (var p in _profiles) p.Name = p.Name.Trim();
        OutputProfileStore.ReplaceAll(_profiles, _p.Name);
        return true;
    }

    private void Touched() => this.RaisePropertyChanged(nameof(Summary));

    private void RaiseAll()
    {
        foreach (var n in new[]
        {
            nameof(SelectedName), nameof(ProfileName), nameof(Record), nameof(FormatIndex), nameof(QualityIndex),
            nameof(IsQualityApplicable), nameof(OfflineNote), nameof(HasOfflineNote), nameof(CaptureFps),
            nameof(OutputFps), nameof(ScalePercent), nameof(AskOnStop), nameof(OutputFolder),
            nameof(OutputFolderDisplay), nameof(TaaSmoothing), nameof(BandDither), nameof(BandDitherStrength),
            nameof(IterCapIndex), nameof(Summary),
        })
            this.RaisePropertyChanged(n);
        Validate();
    }
}
