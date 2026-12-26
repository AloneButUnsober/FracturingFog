// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2230 — the User Bulb editor's "Import .frag…": read a Fragmentarium script's controls and
// presets, put a chosen preset onto the bulb and list what was applied, what is only close and
// what FF has no setting for. The import itself is Abstractions/Models/FragmentariumImport.cs
// (format: Mikael Hvidtfeldt Christensen / Syntopia, see Docs/Resources-Bibliography.md
// #fragmentarium-frag-format); --frag-import uses the same code.

using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Reactive;
using System.Threading.Tasks;

using FracturingFog.Models;

using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>One row of the import report.</summary>
public sealed class FragReportRow
{
    public FragReportRow(FragImportItem item)
    {
        Name = item.Name;
        Value = item.Value;
        Status = item.StatusText;
        IsMissing = item.Status == FragImportStatus.NotImported;
        Detail = item.Target.Length == 0 ? item.Note
            : item.Note.Length == 0 ? item.Target : $"{item.Target}: {item.Note}";
    }

    public string Name { get; }
    public string Value { get; }
    public string Status { get; }
    public string Detail { get; }
    public bool IsMissing { get; }
}

public sealed partial class UserBulbViewModel
{
    /// <summary>Entry of the preset picker for a script without presets.</summary>
    public const string FragNoPreset = "(the controls' own defaults)";

    private FragmentariumFile? _frag;
    private bool _fragLoading;

    /// <summary>Pick a .frag file and import it.</summary>
    public ReactiveCommand<Unit, Unit> ImportFragCommand { get; private set; } = null!;

    /// <summary>Close the import panel; what was imported stays.</summary>
    public ReactiveCommand<Unit, Unit> CloseFragCommand { get; private set; } = null!;

    /// <summary>The import set the camera: the host puts the pan at the centre and the zoom at 1,
    /// as the camera distance is divided by the zoom.</summary>
    public event EventHandler? ViewHomeRequested;

    /// <summary>Raised after an import changed settings other windows show (Lighting &amp; FX).</summary>
    public event EventHandler? ParametersReplaced;

    public ObservableCollection<string> FragPresets { get; } = new();
    public ObservableCollection<FragReportRow> FragReport { get; } = new();
    public ObservableCollection<string> FragNotes { get; } = new();

    public bool FragPanelVisible => _frag != null;

    private string _fragFileName = "";
    public string FragFileName { get => _fragFileName; private set => this.RaiseAndSetIfChanged(ref _fragFileName, value); }

    private string _fragSummary = "";
    public string FragSummary { get => _fragSummary; private set => this.RaiseAndSetIfChanged(ref _fragSummary, value); }

    private string? _selectedFragPreset;
    /// <summary>The preset on the bulb; choosing another applies it at once.</summary>
    public string? SelectedFragPreset
    {
        get => _selectedFragPreset;
        set
        {
            if (value == null || value == _selectedFragPreset) return;   // the list was refilled, or nothing new
            this.RaiseAndSetIfChanged(ref _selectedFragPreset, value);
            if (!_fragLoading) ApplyFragPreset();
        }
    }

    private void InitFragmentarium()
    {
        ImportFragCommand = ReactiveCommand.CreateFromTask(OnImportFragAsync);
        CloseFragCommand = ReactiveCommand.Create(CloseFrag);
    }

    private async Task OnImportFragAsync()
    {
        var args = new OpenFileEventArgs("Import Fragmentarium script", "Fragmentarium script (*.frag)|*.frag|All files (*.*)|*.*");
        if (OpenFilePromptRequested is { } pick) await pick(args);
        if (!string.IsNullOrEmpty(args.Path)) ImportFragFile(args.Path!);
    }

    /// <summary>Read a script and apply its default preset. False (with a message) when it is not one.</summary>
    public bool ImportFragFile(string path)
    {
        if (!FragmentariumFile.TryReadFile(path, out var file, out string? error))
        {
            MessageRequested?.Invoke(this, $"{Path.GetFileName(path)}: {error}");
            return false;
        }
        _frag = file;
        FragFileName = Path.GetFileName(path);
        _fragLoading = true;
        try
        {
            FragPresets.Clear();
            foreach (var p in file!.Presets) FragPresets.Add(p.Name);
            if (FragPresets.Count == 0) FragPresets.Add(FragNoPreset);
            _selectedFragPreset = null;
            SelectedFragPreset = file.DefaultPreset?.Name ?? FragNoPreset;
        }
        finally { _fragLoading = false; }
        this.RaisePropertyChanged(nameof(FragPanelVisible));
        ApplyFragPreset();
        return true;
    }

    private void ApplyFragPreset()
    {
        if (_frag == null) return;
        string? name = _frag.Presets.Count == 0 ? null : _selectedFragPreset;
        if (!FragmentariumImport.TryApply(_frag, name, _params, out var report, out string? error))
        {
            MessageRequested?.Invoke(this, error!);
            return;
        }
        FragReport.Clear();
        // What FF could not take first: that is what the user has to see to.
        foreach (var item in report!.Items.OrderByDescending(i => i.Status == FragImportStatus.NotImported)) FragReport.Add(new FragReportRow(item));
        FragNotes.Clear();
        foreach (string n in report.Notes) FragNotes.Add(n);
        FragSummary = report.Summary;

        SyncMirrorFromParams();
        ViewHomeRequested?.Invoke(this, EventArgs.Empty);
        ParametersReplaced?.Invoke(this, EventArgs.Empty);
        CompileRequested?.Invoke(this, EventArgs.Empty);   // the step may use the new parameters
    }

    private void CloseFrag()
    {
        _frag = null;
        this.RaisePropertyChanged(nameof(FragPanelVisible));
    }
}
