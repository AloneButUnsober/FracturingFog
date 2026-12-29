// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Reactive;
using System.Threading.Tasks;
using System.Reactive.Linq;
using System.Text.Json;
using FracturingFog.Models;
using FracturingFog.UI.Avalonia.Controls;
using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>
/// Avalonia port of <c>SandboxDialog</c>. Edits
/// <see cref="FractalParameters.SandboxSource"/> with the same 500 ms idle
/// debounce as <see cref="UserEquationViewModel"/>. Source uses the restricted
/// SandboxExpression DSL — host owns the compiler; the VM only schedules
/// the compile request and surfaces the result via <see cref="ShowError"/>.
///
/// Export/Import go through host callbacks that own the OpenFile/SaveFile
/// dialog so the VM stays UI-agnostic.
/// </summary>
public sealed class SandboxViewModel : ViewModelBase, Views.IEquationSettings
{
    private readonly FractalParameters _params;
    private readonly System.Reactive.Disposables.SerialDisposable _debounce = new();
    private bool _loadingNamedEquation;

    public SandboxViewModel(FractalParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        _params = parameters;

        _source = string.IsNullOrWhiteSpace(parameters.SandboxSource)
            ? "z*z + c"
            : parameters.SandboxSource;

        SavedNames = new ObservableCollection<string>();

        SandboxEquationStore.Instance.Load();
        RefreshSavedList(parameters.SandboxName);

        SaveCommand = ReactiveCommand.CreateFromTask(OnSaveAsync);
        SaveSelectedCommand = ReactiveCommand.CreateFromTask(OnSaveSelectedAsync);
        RevertCommand = ReactiveCommand.Create(Revert, this.WhenAnyValue(x => x.IsDirty));
        ApplyCommand = ReactiveCommand.Create(Commit);
        ApplyFixCommand = ReactiveCommand.Create(ApplyFix);
        DeleteCommand = ReactiveCommand.CreateFromTask(OnDeleteAsync,
            this.WhenAnyValue(x => x.SelectedSavedName).Select(n => !string.IsNullOrEmpty(n)));
        ExportCommand = ReactiveCommand.CreateFromTask(OnExportAsync);
        ImportCommand = ReactiveCommand.CreateFromTask(OnImportAsync);
        OpenHelpCommand = ReactiveCommand.Create(() =>
            HelpRequested?.Invoke("User/Avalonia-UserGuide.md", "Sandbox", "Sandbox — Help"));

        _params.SandboxSource = _source;
        // Opened on a changed copy of a saved equation: Revert goes to the saved one.
        KeepAsSaved(SandboxEquationStore.Instance.GetByName(_selectedSavedName ?? "")?.Source ?? _source);
        Check();
    }

    // ── Apply, revert, problems (#2493) ──

    private bool _autoApply = true;
    /// <summary>On (the default): an edit renders when typing stops. Off: it is only checked, and renders with Apply.</summary>
    public bool AutoApply
    {
        get => _autoApply;
        set
        {
            if (_autoApply == value) return;
            this.RaiseAndSetIfChanged(ref _autoApply, value);
            if (value && NotApplied) Commit();
            this.RaisePropertyChanged(nameof(Banner));
        }
    }

    private bool NotApplied => _source != _params.SandboxSource;

    /// <summary>A line above the equation: it is not the one on screen.</summary>
    public string Banner => !NotApplied ? "" : StatusIsError ? "⚠ The render keeps the last equation that worked."
        : _autoApply ? "" : "Edited: Apply (Ctrl+Enter) to render it.";

    private string _savedSource = "", _savedName = "";
    private bool _isDirty;
    public bool IsDirty { get => _isDirty; private set => this.RaiseAndSetIfChanged(ref _isDirty, value); }

    private void KeepAsSaved(string source)
    {
        (_savedSource, _savedName) = (source, _selectedSavedName ?? "");
        IsDirty = _source != source;
    }

    /// <summary>Back to the equation as it was saved or opened.</summary>
    public void Revert()
    {
        Source = _savedSource;
        _params.SandboxName = _savedName.Length == 0 ? null : _savedName;
        Commit();
    }

    /// <summary>What is wrong with the equation.</summary>
    public ObservableCollection<CodeProblem> Problems { get; } = new();

    // The host compiles with the same parser (EquationLanguage is SandboxExpression).
    private bool Check()
    {
        bool ok = EquationLanguage.TryParse(_source ?? "", out _, out string? error);
        ShowError(ok ? null : error ?? "The equation doesn't parse.");
        if (ok) StatusText = "✓ Equation parses";
        return ok;
    }

    // A text with a problem does not go to the renderer: a pan or a zoom would then draw nothing.
    private void Commit()
    {
        _debounce.Disposable = null;
        if (!Check()) return;
        _params.SandboxSource = _source;
        CompileRequested?.Invoke();
        this.RaisePropertyChanged(nameof(Banner));
    }

    private void ApplyFix()
    {
        if (Problems.Count == 0 || Problems[0] is not { Suggestion: { } fix } p || p.Start + p.Length > _source.Length) return;
        Source = _source[..p.Start] + fix + _source[(p.Start + p.Length)..];
        Check();
    }

    // ── Settings shared with the User Equation (#2493) ──

    /// <summary>A setting changed; the equation is the same.</summary>
    public event Action? RenderRequested;

    public double EscapeRadius
    {
        get => _params.EscapeRadius;
        set
        {
            double clamped = Math.Max(0, value);
            if (_params.EscapeRadius == clamped) return;
            _params.EscapeRadius = clamped;
            Changed(nameof(EscapeRadius));
        }
    }

    public string? BailoutCondition
    {
        get => _params.UserEquationBailoutCondition;
        set
        {
            string? next = string.IsNullOrWhiteSpace(value) ? null : value;
            if (_params.UserEquationBailoutCondition == next) return;
            _params.UserEquationBailoutCondition = next;
            this.RaisePropertyChanged(nameof(BailoutProblem));
            Changed(nameof(BailoutCondition));
        }
    }

    /// <summary>The renderer leaves out a condition that does not parse, so say it.</summary>
    public string BailoutProblem => BailoutCondition is { } text && !EquationLanguage.TryParse(text, out _, out string? error) ? "Not used: " + error : "";

    public bool BailoutReplacesModulus
    {
        get => _params.UserEquationBailoutReplacesModulus;
        set
        {
            if (_params.UserEquationBailoutReplacesModulus == value) return;
            _params.UserEquationBailoutReplacesModulus = value;
            Changed(nameof(BailoutReplacesModulus));
        }
    }

    public IReadOnlyList<string> SmoothingChoices { get; } = ["Auto", "Degree 2", "Measured degree"];   // the order of EquationSmoothing

    public int SmoothingIndex
    {
        get => (int)_params.UserEquationSmoothing;
        set
        {
            // A combo box that loses its items writes -1 back.
            if (value < 0 || value >= SmoothingChoices.Count || (int)_params.UserEquationSmoothing == value) return;
            _params.UserEquationSmoothing = (EquationSmoothing)value;
            Changed(nameof(SmoothingIndex));
        }
    }

    private void Changed(string name)
    {
        this.RaisePropertyChanged(name);
        RenderRequested?.Invoke();
    }

    public ObservableCollection<string> SavedNames { get; }

    private string _source;
    public string Source
    {
        get => _source;
        set
        {
            if (_source == value) return;
            this.RaiseAndSetIfChanged(ref _source, value);
            if (!_loadingNamedEquation) _params.SandboxName = null;
            IsDirty = _source != _savedSource;
            this.RaisePropertyChanged(nameof(Banner));
            ScheduleCompile();
        }
    }

    private string? _selectedSavedName;
    public string? SelectedSavedName
    {
        get => _selectedSavedName;
        set
        {
            this.RaiseAndSetIfChanged(ref _selectedSavedName, value);
            this.RaisePropertyChanged(nameof(PromoteEnabled));
            OnSavedSelectionChanged();
        }
    }

    private bool _promote;
    public bool Promote
    {
        get => _promote;
        set
        {
            this.RaiseAndSetIfChanged(ref _promote, value);
            if (_selectedSavedName is null) return;
            if (SandboxEquationStore.Instance.SetPromoted(_selectedSavedName, value))
                PromotionChanged?.Invoke();
        }
    }

    public bool PromoteEnabled => !string.IsNullOrEmpty(_selectedSavedName);

    private string _statusText = string.Empty;
    public string StatusText { get => _statusText; private set => this.RaiseAndSetIfChanged(ref _statusText, value); }

    private bool _statusIsError;
    public bool StatusIsError { get => _statusIsError; private set => this.RaiseAndSetIfChanged(ref _statusIsError, value); }

    /// <summary>Asks for a name.</summary>
    public ReactiveCommand<Unit, Unit> SaveCommand { get; }
    /// <summary>Over the saved equation that is selected; without one, as <see cref="SaveCommand"/>.</summary>
    public ReactiveCommand<Unit, Unit> SaveSelectedCommand { get; }
    public ReactiveCommand<Unit, Unit> RevertCommand { get; }
    public ReactiveCommand<Unit, Unit> ApplyCommand { get; }
    public ReactiveCommand<Unit, Unit> ApplyFixCommand { get; }
    public ReactiveCommand<Unit, Unit> DeleteCommand { get; }
    public ReactiveCommand<Unit, Unit> ExportCommand { get; }
    public ReactiveCommand<Unit, Unit> ImportCommand { get; }
    public ReactiveCommand<Unit, Unit> OpenHelpCommand { get; }

    /// <summary>Args: (docId, anchor, title). View opens HelpViewerView.</summary>
    public event Action<string, string?, string>? HelpRequested;

    public event Action? CompileRequested;
    public event Action? PromotionChanged;

    /// <summary>Host shows a name-entry dialog and returns the entered name (or null).</summary>
    public event Func<string, Task<string?>>? NamePromptRequested;

    /// <summary>Host shows a yes/no confirm and returns true to proceed.</summary>
    public event Func<string, Task<bool>>? ConfirmDeleteRequested;

    /// <summary>Host shows a yes/no overwrite confirm and returns true to proceed.
    /// Fired only when Save would replace an existing equation with the same name.</summary>
    public event Func<string, Task<bool>>? ConfirmOverwriteRequested;

    /// <summary>Host shows SaveFile dialog; returns chosen path or null.</summary>
    public event Func<string, Task<string?>>? SaveFilePromptRequested;

    /// <summary>Host shows OpenFile dialog; returns chosen path or null.</summary>
    public event Func<Task<string?>>? OpenFilePromptRequested;

    /// <summary>Host shows a simple info/error message box.</summary>
    public event Action<string, string, bool>? MessageRequested;

    public void TriggerCompile()
    {
        _debounce.Disposable = null;
        _params.SandboxSource = _source;
        CompileRequested?.Invoke();
    }

    public void ShowError(string? error)
    {
        bool ok = string.IsNullOrEmpty(error);
        StatusText = ok ? "✓ Compiled" : error!;
        StatusIsError = !ok;
        // #1365 — the host only returns the message; recover the span from its
        // "line L, col C" so the editor can underline the bad token.
        if (!ok && EquationErrorSpan.TryLocate(_source, error, out int start, out int length))
            SetErrorSpan(start, Math.Max(1, length));
        else
            SetErrorSpan(0, 0);
        Problems.Clear();
        if (!ok) Problems.Add(CodeProblem.At(_source, ErrorSpanStart, ErrorSpanLength, error!, EquationErrorSpan.DidYouMean(error)));
        this.RaisePropertyChanged(nameof(Banner));
    }

    /// <summary>#1365 — offset / length of the last compile error in the source
    /// (length 0 = no error). The view applies it via <see cref="ErrorSpanChanged"/>.</summary>
    public int ErrorSpanStart { get; private set; }
    public int ErrorSpanLength { get; private set; }

    /// <summary>Raised after every compile result (span may be empty).</summary>
    public event Action? ErrorSpanChanged;

    private void SetErrorSpan(int start, int length)
    {
        ErrorSpanStart = Math.Max(0, start);
        ErrorSpanLength = Math.Max(0, length);
        ErrorSpanChanged?.Invoke();
    }

    public void LoadEquationByName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        var entry = SandboxEquationStore.Instance.GetByName(name);
        if (entry is null) return;

        _loadingNamedEquation = true;
        try { Source = entry.Source; }
        finally { _loadingNamedEquation = false; }
        _params.SandboxName = entry.Name;
        SelectedSavedName = entry.Name;
        _debounce.Disposable = null;
    }

    private void ScheduleCompile()
    {
        _debounce.Disposable = Observable
            .Timer(TimeSpan.FromMilliseconds(500))
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .Subscribe(_ => { if (_autoApply) Commit(); else Check(); });
    }

    private void OnSavedSelectionChanged()
    {
        if (_selectedSavedName is null) { _promote = false; this.RaisePropertyChanged(nameof(Promote)); return; }
        var entry = SandboxEquationStore.Instance.GetByName(_selectedSavedName);
        if (entry is null) return;

        _loadingNamedEquation = true;
        try { Source = entry.Source; }
        finally { _loadingNamedEquation = false; }
        _params.SandboxName = entry.Name;

        _promote = entry.Promoted;
        this.RaisePropertyChanged(nameof(Promote));

        Commit();
        KeepAsSaved(entry.Source);
    }

    private async Task OnSaveAsync()
    {
        string defaultName = _selectedSavedName ?? string.Empty;
        string? name = NamePromptRequested is { } prompt ? await prompt(defaultName) : null;
        if (string.IsNullOrWhiteSpace(name)) return;

        string trimmed = name.Trim();
        if (SandboxEquationStore.Instance.GetByName(trimmed) is not null
            && ConfirmOverwriteRequested is { } confirm
            && !await confirm(trimmed))
            return;
        SaveUnder(trimmed);
    }

    private async Task OnSaveSelectedAsync()
    {
        if (_selectedSavedName is not { } name || SandboxEquationStore.Instance.GetByName(name) is null) { await OnSaveAsync(); return; }
        SaveUnder(name);
        if (!StatusIsError) StatusText = $"✓ Saved \"{name}\"";
    }

    private void SaveUnder(string trimmed)
    {
        var entry = SandboxEquationStore.Instance.SaveEquation(trimmed, _source);
        if (entry is null) return;

        _params.SandboxName = entry.Name;
        RefreshSavedList(entry.Name);
        KeepAsSaved(_source);
    }

    private async Task OnDeleteAsync()
    {
        if (_selectedSavedName is null) return;
        if (ConfirmDeleteRequested is not { } confirm || !await confirm(_selectedSavedName)) return;

        SandboxEquationStore.Instance.Remove(_selectedSavedName);
        RefreshSavedList(null);
        _savedName = "";
    }

    private async Task OnExportAsync()
    {
        var equations = SandboxEquationStore.Instance.Equations;
        if (equations.Count == 0)
        {
            MessageRequested?.Invoke("Export Sandbox Equations",
                "There are no saved sandbox equations to export.", false);
            return;
        }

        string defaultName = (_selectedSavedName ?? "sandbox-equations") + ".json";
        string? path = SaveFilePromptRequested is { } pick ? await pick(defaultName) : null;
        if (string.IsNullOrWhiteSpace(path)) return;

        try
        {
            var snapshot = new List<SandboxEquationEntry>(equations.Count);
            foreach (var eq in equations)
                snapshot.Add(new SandboxEquationEntry
                {
                    Name = eq.Name,
                    Source = eq.Source,
                    Promoted = eq.Promoted,
                    LanguageVersion = eq.LanguageVersion,   // #1088
                });
            var opts = new JsonSerializerOptions { WriteIndented = true };
            File.WriteAllText(path, JsonSerializer.Serialize(snapshot, opts));
        }
        catch (Exception ex)
        {
            MessageRequested?.Invoke("Export Error", $"Export failed:\n\n{ex.Message}", true);
        }
    }

    private async Task OnImportAsync()
    {
        string? path = OpenFilePromptRequested is { } pick ? await pick() : null;
        if (string.IsNullOrWhiteSpace(path)) return;

        List<SandboxEquationEntry>? imported;
        try
        {
            string text = FracturingFog.Abstractions.ImportedJson.ReadFile(path);
            string trimmed = text.TrimStart();
            if (trimmed.StartsWith("["))
            {
                imported = JsonSerializer.Deserialize<List<SandboxEquationEntry>>(text);
            }
            else
            {
                using var doc = JsonDocument.Parse(text);
                if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                    doc.RootElement.TryGetProperty("SandboxEquations", out var arr) &&
                    arr.ValueKind == JsonValueKind.Array)
                {
                    imported = JsonSerializer.Deserialize<List<SandboxEquationEntry>>(arr.GetRawText());
                }
                else
                {
                    imported = null;
                }
            }
        }
        catch (Exception ex)
        {
            MessageRequested?.Invoke("Import Error",
                $"Could not read or parse the file:\n\n{ex.Message}", true);
            return;
        }

        if (imported == null || imported.Count == 0)
        {
            MessageRequested?.Invoke("Import Sandbox Equations",
                "The file contains no sandbox equations.", false);
            return;
        }

        int added = 0, skipped = 0;
        foreach (var eq in imported)
        {
            if (eq == null || string.IsNullOrWhiteSpace(eq.Name)) continue;
            if (SandboxEquationStore.Instance.GetByName(eq.Name) != null) { skipped++; continue; }
            SandboxEquationStore.Instance.Equations.Add(new SandboxEquationEntry
            {
                Name = eq.Name,
                Source = eq.Source ?? string.Empty,
                Promoted = eq.Promoted,
                LanguageVersion = eq.LanguageVersion,   // #1088 — an old export is version 1
            });
            added++;
        }

        if (added > 0)
        {
            SandboxEquationStore.Instance.UpgradeLegacyEntries(persist: false);   // #1088
            SandboxEquationStore.Instance.Save();
        }

        RefreshSavedList(_params.SandboxName);
        if (added > 0) PromotionChanged?.Invoke();

        string summary = added == 1 ? "1 equation imported" : $"{added} equations imported";
        if (skipped > 0) summary += $" ({skipped} skipped — name exists)";
        MessageRequested?.Invoke("Import Sandbox Equations", summary, false);
    }

    private void RefreshSavedList(string? selectName)
    {
        SavedNames.Clear();
        foreach (var e in SandboxEquationStore.Instance.Equations) SavedNames.Add(e.Name);

        string? toSelect = !string.IsNullOrEmpty(selectName) && SavedNames.Contains(selectName)
            ? selectName
            : null;

        _selectedSavedName = toSelect;
        this.RaisePropertyChanged(nameof(SelectedSavedName));
        this.RaisePropertyChanged(nameof(PromoteEnabled));

        if (toSelect is not null)
        {
            var entry = SandboxEquationStore.Instance.GetByName(toSelect);
            _promote = entry?.Promoted ?? false;
        }
        else _promote = false;
        this.RaisePropertyChanged(nameof(Promote));
    }
}
