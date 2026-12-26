// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2230 — the User Bulb editor's "Import .frag…": read a Fragmentarium script's controls and
// presets, put a chosen preset onto the bulb and list what was applied, what is only close and
// what FF has no setting for. #2231 — its distance function becomes the bulb's equation, unless
// "Import .frag controls only…" was chosen or it cannot be translated. The import itself is Abstractions/Models/FragmentariumImport.cs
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
    private bool _fragTranslate;
    // #2231 — the three texts of the last translation, to see whether the user changed them since.
    private (string Source, string Dr, string Distance)? _fragTexts;

    /// <summary>Pick a .frag file and import it, its distance function included.</summary>
    public ReactiveCommand<Unit, Unit> ImportFragCommand { get; private set; } = null!;

    /// <summary>#2231 — pick a .frag file and import its controls and presets; the equation stays.</summary>
    public ReactiveCommand<Unit, Unit> ImportFragControlsCommand { get; private set; } = null!;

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
        ImportFragCommand = ReactiveCommand.CreateFromTask(() => OnImportFragAsync(true));
        ImportFragControlsCommand = ReactiveCommand.CreateFromTask(() => OnImportFragAsync(false));
        CloseFragCommand = ReactiveCommand.Create(CloseFrag);
    }

    private async Task OnImportFragAsync(bool translate)
    {
        var args = new OpenFileEventArgs("Import Fragmentarium script", "Fragmentarium script (*.frag)|*.frag|All files (*.*)|*.*");
        if (OpenFilePromptRequested is { } pick) await pick(args);
        if (!string.IsNullOrEmpty(args.Path)) ImportFragFile(args.Path!, translate);
    }

    /// <summary>Read a script and apply its default preset. False (with a message) when it is not one.</summary>
    public bool ImportFragFile(string path, bool translate = true)
    {
        if (!FragmentariumFile.TryReadFile(path, out var file, out string? error))
        {
            MessageRequested?.Invoke(this, $"{Path.GetFileName(path)}: {error}");
            return false;
        }
        _frag = file;
        _fragTranslate = translate;
        _fragTexts = null;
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
        // A translation the user went on to change is theirs: another preset brings its values only.
        var mine = (_source, _deBody, _distanceBody);
        bool edited = _fragTexts is { } last && last != mine;
        var before = _params.UserBulbParams;
        if (!FragmentariumImport.TryApply(_frag, name, _params, out var report, out string? error, _fragTranslate))
        {
            MessageRequested?.Invoke(this, error!);
            return;
        }
        if (report!.Translated)
        {
            if (edited)
            {
                static string? Blank(string s) => string.IsNullOrWhiteSpace(s) ? null : s;
                (_params.UserBulbSource, _params.UserBulbDeBody, _params.UserBulbDistanceBody) = (mine._source, Blank(mine._deBody), Blank(mine._distanceBody));
                foreach (var q in before) if (!_params.UserBulbParams.Exists(r => r.Name == q.Name)) _params.UserBulbParams.Add(q);
                report.Notes.Insert(0, "You changed the equation after the import, so its text was left as it is.");
            }
            ShowTranslation();
            if (!edited) _fragTexts = (_source, _params.UserBulbDeBody ?? "", _params.UserBulbDistanceBody ?? "");
        }
        FragReport.Clear();
        // What FF could not take first: that is what the user has to see to. Then how the equation did.
        foreach (var item in report.Items.OrderByDescending(i => i.Status == FragImportStatus.NotImported).ThenByDescending(i => i.Name == "DE")) FragReport.Add(new FragReportRow(item));
        FragNotes.Clear();
        foreach (string n in report.Notes) FragNotes.Add(n);
        FragSummary = report.Summary;

        SyncMirrorFromParams();
        ViewHomeRequested?.Invoke(this, EventArgs.Empty);
        ParametersReplaced?.Invoke(this, EventArgs.Empty);
        CompileRequested?.Invoke(this, EventArgs.Empty);   // the step may use the new parameters
    }

    // The code pane, the chain and the saved-bulb picker follow the new equation.
    private void ShowTranslation()
    {
        _loadingNamedEquation = true;
        try
        {
            Source = _params.UserBulbSource ?? "";
            Chain.Clear();
            foreach (var s in _params.UserBulbChain) Chain.Add(s);
        }
        finally { _loadingNamedEquation = false; }
        _selectedSavedName = null;
        this.RaisePropertyChanged(nameof(SelectedSavedName));
        SyncPromote();
        _debounce.Disposable = null;
    }

    private void CloseFrag()
    {
        _frag = null;
        this.RaisePropertyChanged(nameof(FragPanelVisible));
    }
}
