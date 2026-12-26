// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2069 — state for the redesigned User Bulb (3D) editor (boards 14 / 15):
// param rows that notify (so a slider can scrub a param and re-render without
// a recompile), Auto-apply + Apply (Ctrl+Enter), and small labels for the
// tab strip.

using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using System.Reactive;

using FracturingFog.Models;

using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>A param row with change notification over the stored <see cref="UserBulbParam"/>.</summary>
public sealed class UserBulbParamRow : ReactiveObject
{
    private readonly UserBulbViewModel _owner;

    public UserBulbParamRow(UserBulbParam model, UserBulbViewModel owner)
    {
        Model = model;
        _owner = owner;
    }

    /// <summary>The stored param (the source of truth the renderer reads).</summary>
    public UserBulbParam Model { get; }

    /// <summary>Name in the source; renaming recompiles.</summary>
    public string Name
    {
        get => Model.Name;
        set
        {
            if (Model.Name == value || string.IsNullOrWhiteSpace(value)) return;
            Model.Name = value.Trim();
            this.RaisePropertyChanged();
            _owner.OnParamRenamed();
        }
    }

    /// <summary>Value; changing it re-renders without a recompile.</summary>
    public double Value
    {
        get => Model.Value;
        set
        {
            if (Model.Value.Equals(value)) return;
            Model.Value = value;
            this.RaisePropertyChanged();
            _owner.OnParamValueEdited();
        }
    }

    /// <summary>Slider's low end.</summary>
    public double Min
    {
        get => Model.Min;
        set { if (Model.Min.Equals(value)) return; Model.Min = value; this.RaisePropertyChanged(); this.RaisePropertyChanged(nameof(RangeText)); }
    }

    /// <summary>Slider's high end.</summary>
    public double Max
    {
        get => Model.Max;
        set { if (Model.Max.Equals(value)) return; Model.Max = value; this.RaisePropertyChanged(); this.RaisePropertyChanged(nameof(RangeText)); }
    }

    /// <summary>"min … max" under the slider, with the group of an imported script's control (#2230).</summary>
    public string RangeText => $"{Model.Min:0.###} … {Model.Max:0.###}" + (string.IsNullOrEmpty(Model.Group) ? "" : $"  ·  {Model.Group}");
}

public sealed partial class UserBulbViewModel
{
    private bool _autoApply = true;
    private bool _pendingCompile;

    /// <summary>Param rows for the sliders, kept in step with <see cref="Params"/>.</summary>
    public ObservableCollection<UserBulbParamRow> ParamRows { get; } = new();

    /// <summary>On (default): compile shortly after the last keystroke. Off: only on Apply.</summary>
    public bool AutoApply
    {
        get => _autoApply;
        set
        {
            this.RaiseAndSetIfChanged(ref _autoApply, value);
            if (value && _pendingCompile) ApplyNow();
        }
    }

    /// <summary>True when an edit is waiting for Apply (Auto-apply off).</summary>
    public bool HasPendingApply
    {
        get => _pendingCompile;
        private set => this.RaiseAndSetIfChanged(ref _pendingCompile, value);
    }

    /// <summary>Apply the source now (Ctrl+Enter).</summary>
    public ReactiveCommand<Unit, Unit> ApplyNowCommand { get; private set; } = null!;

    /// <summary>Chain tab subtitle ("3 steps · overrides Step").</summary>
    public string ChainSummary => Chain.Count == 0 ? "empty" : $"{Chain.Count} step{(Chain.Count == 1 ? "" : "s")} · overrides Step";

    /// <summary>Right end of the t slider: the loop length, or 10 s with no loop.</summary>
    public double AnimSliderMax => AnimLoopSeconds > 0 ? AnimLoopSeconds : 10.0;

    /// <summary>Raised when a param value is edited (the host re-renders).</summary>
    internal void OnParamValueEdited()
    {
        if (_suppressRender) return;
        RenderRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>A param was renamed: the source refers to it by name, so recompile.</summary>
    internal void OnParamRenamed() => ScheduleCompile();

    private void InitStudio()
    {
        ApplyNowCommand = ReactiveCommand.Create(ApplyNow);
        InitFragmentarium();   // #2230
        RebuildParamRows();
        Params.CollectionChanged += (_, _) => RebuildParamRows();
        Chain.CollectionChanged += (_, _) => this.RaisePropertyChanged(nameof(ChainSummary));
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AnimLoopSeconds)) this.RaisePropertyChanged(nameof(AnimSliderMax));
        };
    }

    private void RebuildParamRows()
    {
        ParamRows.Clear();
        foreach (var p in Params) ParamRows.Add(new UserBulbParamRow(p, this));
    }

    /// <summary>Compile the current source now (Apply / Ctrl+Enter, or Auto-apply turned back on).</summary>
    public void ApplyNow()
    {
        _debounce.Disposable = null;
        HasPendingApply = false;
        _params.UserBulbSource = _source;
        _params.UserCodeOrigin = FracturingFog.Security.UserCodeOrigin.Interactive;
        CompileRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Gate for the debounced compile: with Auto-apply off the edit waits for Apply.</summary>
    private bool HoldForApply()
    {
        if (_autoApply) return false;
        HasPendingApply = true;
        return true;
    }
}
