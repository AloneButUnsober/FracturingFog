// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reactive;
using System.Reflection;
using System.Text.Json;

using ReactiveUI;

using FracturingFog.Imaging;

namespace FracturingFog.UI.Avalonia.ViewModels;

// #2499 (design board 69) — the rows of the panel in their groups, Find effect, "Only on", and the presets.
public sealed partial class AsciiFxPanelViewModel
{
    public IReadOnlyList<AsciiFxGroup> Groups { get; private set; } = [];

    private AsciiFxRow[] _rows = [];

    private void BuildRows()
    {
        Groups = AsciiFxCatalog.Groups.Select(g => new AsciiFxGroup(this, g)).ToArray();
        _rows = Groups.SelectMany(g => g.Rows).ToArray();
        foreach (var n in AsciiFxPresetStore.Instance.Names) PresetNames.Add(n);
        DeletePresetCommand = ReactiveCommand.Create(DeletePreset);
        PropertyChanged += (_, e) =>
        {
            foreach (var r in _rows) r.OnPanel(e.PropertyName);
        };
        SyncRows();
    }

    // Any setting changed, or all of them at once.
    private void OnSettings()
    {
        SyncRows();
        SyncPreset();
        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    // ── Find and "Only on" ────────────────────────────────────────────────

    private string _find = "";
    public string Find
    {
        get => _find;
        set { this.RaiseAndSetIfChanged(ref _find, value ?? ""); SyncRows(); }
    }

    private bool _onlyOn;
    /// <summary>Leave out the effects that are off. One turned off meanwhile stays until this is turned off, so that a row
    /// does not vanish under the mouse.</summary>
    public bool OnlyOn
    {
        get => _onlyOn;
        set
        {
            foreach (var r in _rows) r.Kept = false;
            this.RaiseAndSetIfChanged(ref _onlyOn, value);
            SyncRows();
        }
    }

    public int OnCount => _rows.Count(r => r.Effect.IsEffect && r.IsOn);
    public string OnlyOnText => $"Only on ({OnCount})";
    public string Title => $"ASCII FX · {OnCount} of {AsciiFxCatalog.EffectCount} on";

    /// <summary>Why the list is empty, or "".</summary>
    public string EmptyText => _rows.Any(r => r.IsShown) ? ""
        : _find.Trim().Length > 0 ? $"No effect has \"{_find.Trim()}\" in its name{(_onlyOn ? " and is on" : "")}." : "No effect is on.";

    private void SyncRows()
    {
        string find = _find.Trim();
        foreach (var r in _rows)
        {
            var parents = r.Effect.Under.Select(u => _rows.First(x => x.Effect.Switch == u)).ToArray();
            r.CanUse = parents.Length == 0 || parents.Any(p => p.IsOn);
            bool on = parents.Length == 0 ? r.IsOn : r.CanUse;
            if (_onlyOn && on) r.Kept = true;
            r.IsShown = (!_onlyOn || r.Kept)
                        && (find.Length == 0 || r.Effect.Group.Contains(find, StringComparison.OrdinalIgnoreCase) || r.Has(find) || parents.Any(p => p.Has(find)));
            r.Lit = on && (parents.Length == 0 || r.Effect.Switch == null || r.IsOn);
        }
        foreach (var g in Groups) g.Sync(find.Length > 0 || _onlyOn);
        foreach (var p in new[] { nameof(OnCount), nameof(OnlyOnText), nameof(Title), nameof(EmptyText) }) this.RaisePropertyChanged(p);
    }

    // ── Presets ───────────────────────────────────────────────────────────

    /// <summary>"None", the built-in presets and the user's own; the toolbar has the same list.</summary>
    public ObservableCollection<string> PresetNames { get; } = new();

    private string? _selectedPreset = AsciiFxPresets.NoneName;
    // The one chosen last: the effects can come back to it, and Save preset… offers its name.
    private string? _lastPreset;

    /// <summary>The preset whose effects these are, "None" with none on, else null.</summary>
    public string? SelectedPreset
    {
        get => _selectedPreset;
        set
        {
            // A list that has no such entry says null: nothing was chosen.
            if (value == null || AsciiFxPresetStore.Instance.Find(value) is not { } fx) return;
            _lastPreset = value;
            LoadFrom(fx);
        }
    }

    public string SuggestedPresetName => AsciiFxPresetStore.Instance.IsOwn(_lastPreset) ? _lastPreset! : "";
    public bool CanDeletePreset => AsciiFxPresetStore.Instance.IsOwn(_selectedPreset);
    public string DeletePresetText => $"Delete the preset \"{_selectedPreset}\"?";

    private string _presetNote = "";
    /// <summary>Why the last delete did not work.</summary>
    public string PresetNote { get => _presetNote; private set => this.RaiseAndSetIfChanged(ref _presetNote, value); }

    public ReactiveCommand<Unit, Unit> DeletePresetCommand { get; private set; } = null!;

    /// <summary>Gives back why it did not save, or null.</summary>
    public string? SavePreset(string name)
    {
        if (AsciiFxPresetStore.Instance.Save(name, Snapshot()) is { } why) return why;
        _lastPreset = AsciiFxPresetStore.Instance.Own.First(p => p.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase)).Name;
        SyncNames();
        SyncPreset();
        return null;
    }

    // The effects stay.
    private void DeletePreset()
    {
        if (!CanDeletePreset) return;
        PresetNote = AsciiFxPresetStore.Instance.Remove(_selectedPreset!) ?? "";
        if (PresetNote.Length > 0) return;
        _lastPreset = null;
        SyncPreset();   // first, so that no list has a selection it lost
        SyncNames();
    }

    private void SyncNames()
    {
        var names = AsciiFxPresetStore.Instance.Names.ToArray();
        foreach (var gone in PresetNames.Except(names).ToArray()) PresetNames.Remove(gone);
        foreach (var n in names.Except(PresetNames).ToArray()) PresetNames.Add(n);
    }

    private void SyncPreset()
    {
        var now = Snapshot();
        _selectedPreset = !now.AnyEnabled ? AsciiFxPresets.NoneName
            : AsciiFxPresetStore.Instance.Find(_lastPreset) is { } p && JsonSerializer.Serialize(p) == JsonSerializer.Serialize(now) ? _lastPreset : null;
        foreach (var p2 in new[] { nameof(SelectedPreset), nameof(CanDeletePreset), nameof(DeletePresetText) }) this.RaisePropertyChanged(p2);
    }
}

/// <summary>A group of effects in the panel.</summary>
public sealed class AsciiFxGroup : ReactiveObject
{
    internal AsciiFxGroup(AsciiFxPanelViewModel panel, string name)
    {
        Name = name;
        Rows = AsciiFxCatalog.Rows.Where(r => r.Group == name).Select(r => new AsciiFxRow(panel, r)).ToArray();
        _isOpen = name is "Glyph" or "Colour";
    }

    public string Name { get; }
    public IReadOnlyList<AsciiFxRow> Rows { get; }

    private bool _isOpen, _forced, _isShown = true;
    private int _on;

    /// <summary>As the user left it, for as long as FF runs. Always open while only some rows show.</summary>
    public bool IsOpen
    {
        get => _isOpen || _forced;
        set { if (!_forced) this.RaiseAndSetIfChanged(ref _isOpen, value); }
    }

    public bool IsShown { get => _isShown; private set => this.RaiseAndSetIfChanged(ref _isShown, value); }
    public bool AnyOn => _on > 0;
    public string Count => $"{_on} on · {Rows.Count(r => r.Effect.IsEffect)}";

    internal void Sync(bool forced)
    {
        _on = Rows.Count(r => r.Effect.IsEffect && r.IsOn);
        IsShown = Rows.Any(r => r.IsShown);
        if (_forced != forced) { _forced = forced; this.RaisePropertyChanged(nameof(IsOpen)); }
        this.RaisePropertyChanged(nameof(AnyOn));
        this.RaisePropertyChanged(nameof(Count));
    }
}

/// <summary>An effect, or a setting of one, as a row of the panel. It reads and writes the panel's own properties.</summary>
public sealed class AsciiFxRow : ReactiveObject
{
    private readonly AsciiFxPanelViewModel _panel;
    private readonly PropertyInfo? _switch, _value;

    internal AsciiFxRow(AsciiFxPanelViewModel panel, AsciiFxEffect effect)
    {
        _panel = panel;
        Effect = effect;
        _switch = effect.Switch == null ? null : typeof(AsciiFxPanelViewModel).GetProperty(effect.Switch);
        _value = effect.Value == null ? null : typeof(AsciiFxPanelViewModel).GetProperty(effect.Value);
    }

    public AsciiFxPanelViewModel Panel => _panel;
    public AsciiFxEffect Effect { get; }
    public string Name => Effect.IsEffect ? Effect.Name : "→ " + Effect.Name;
    public string Hint => Effect.Hint;
    public string? Tip => Hint.Length > 0 ? Hint : null;
    public bool IsSub => !Effect.IsEffect;
    public bool HasSwitch => _switch != null;
    public bool HasValue => _value != null;
    public bool IsCharset => Effect.Switch == nameof(AsciiFxPanelViewModel.CharsetSwap);
    public string ValueName => Effect.Name + (Hint.Length > 0 ? ", " + Hint : "");
    public string Range => HasValue ? FormattableString.Invariant($"{Effect.Min} … {Effect.Max}") : "";

    public bool IsOn { get => _switch?.GetValue(_panel) is true; set => _switch?.SetValue(_panel, value); }

    public double Value
    {
        get => _value?.GetValue(_panel) is double v ? v : 0;
        set
        {
            if (_value == null) return;
            if (Effect.Whole) value = Math.Round(value);
            if (value != Value) _value.SetValue(_panel, value);
            else this.RaisePropertyChanged();   // a slider between two whole numbers goes back
        }
    }

    private bool _canUse = true, _isShown = true, _lit;
    /// <summary>False for a setting whose effect is off.</summary>
    public bool CanUse { get => _canUse; internal set => this.RaiseAndSetIfChanged(ref _canUse, value); }
    public bool IsShown { get => _isShown; internal set => this.RaiseAndSetIfChanged(ref _isShown, value); }
    /// <summary>On, and with an effect.</summary>
    public bool Lit { get => _lit; internal set => this.RaiseAndSetIfChanged(ref _lit, value); }
    internal bool Kept { get; set; }

    internal bool Has(string find) => Effect.Name.Contains(find, StringComparison.OrdinalIgnoreCase) || Hint.Contains(find, StringComparison.OrdinalIgnoreCase);

    internal void OnPanel(string? property)
    {
        if (property == Effect.Switch && property != null) this.RaisePropertyChanged(nameof(IsOn));
        if (property == Effect.Value && property != null) this.RaisePropertyChanged(nameof(Value));
    }
}
