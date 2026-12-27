// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2111 — the Control Center's Look cards: what Relief 3D and Lighting & FX are
// set to now, with the few settings worth a click there. It edits the live
// parameters through the same view model as the two inspectors, so the values,
// their limits and the "changed from default" count are the inspectors' own.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive;

using FracturingFog.Inspector;
using FracturingFog.Models;
using FracturingFog.Rendering.Lighting;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.Services;
using FracturingFog.UI.Avalonia.Views;

using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>One fog look on the Lighting &amp; FX card.</summary>
public sealed class FogChip : ViewModelBase
{
    public FogChip(string name) => Name = name;

    /// <summary>Name of the fog preset (the Lighting &amp; FX inspector's list).</summary>
    public string Name { get; }

    private bool _isOn;

    /// <summary>The live fog is exactly this look.</summary>
    public bool IsOn { get => _isOn; set => this.RaiseAndSetIfChanged(ref _isOn, value); }
}

/// <summary>Summary of Relief 3D and Lighting &amp; FX for the Look section.</summary>
public sealed class LookSummaryViewModel : ViewModelBase
{
    private readonly Func<(FractalType Type, FractalParameters Parameters)> _live;
    private readonly Action _render;
    private readonly object? _defaults = InspectorDefaults.Create();
    private FractalParameters? _parameters;
    private FractalParamsViewModel? _vm;
    private bool _editing;

    /// <param name="live">The current fractal type and its live parameters.</param>
    /// <param name="render">Draws the view again after an edit.</param>
    public LookSummaryViewModel(Func<(FractalType, FractalParameters)> live, Action render)
    {
        _live = live;
        _render = render;
        FogChips = VolumetricFxPresets.All.Select(p => new FogChip(p.Name)).ToList();
        UseReliefModeCommand = ReactiveCommand.Create<string>(m => Edit(vm => vm.Relief2DRaymarch = m == "3D view"));
        UseQualityCommand = ReactiveCommand.Create<string>(UseQuality);
        UseFogCommand = ReactiveCommand.Create<FogChip>(UseFog);
        Refresh();
    }

    public ReactiveCommand<string, Unit> UseReliefModeCommand { get; }
    public ReactiveCommand<string, Unit> UseQualityCommand { get; }
    public ReactiveCommand<FogChip, Unit> UseFogCommand { get; }

    // ── Relief 3D ───────────────────────────────────────────────────────────

    private bool _reliefOn;
    public bool ReliefOn
    {
        get => _reliefOn;
        set { if (value != _reliefOn) Edit(vm => vm.Relief2DEnabled = value); }
    }

    private bool _isReliefView;

    /// <summary>The oblique 3D view (raymarch); otherwise relief shaded on the flat picture.</summary>
    public bool IsReliefView { get => _isReliefView; private set => this.RaiseAndSetIfChanged(ref _isReliefView, value); }
    public bool IsReliefFlat => !_isReliefView;

    private string _reliefQuality = "";

    /// <summary>Draft, Preview, Final, or Custom for a mix of your own.</summary>
    public string ReliefQuality { get => _reliefQuality; private set => this.RaiseAndSetIfChanged(ref _reliefQuality, value); }
    public bool IsDraft => _reliefQuality == "Draft";
    public bool IsPreview => _reliefQuality == "Preview";
    public bool IsFinal => _reliefQuality == "Final";
    public bool IsCustomQuality => _reliefQuality == "Custom";

    /// <summary>The quality steps only act on the 3D view.</summary>
    public bool CanSetQuality => _reliefOn && _isReliefView;

    private int _reliefChanged;
    public int ReliefChanged { get => _reliefChanged; private set => this.RaiseAndSetIfChanged(ref _reliefChanged, value); }
    public string ReliefChangedText => ChangedText(_reliefChanged);

    // ── Lighting & FX ───────────────────────────────────────────────────────

    private string _lightSummary = "";

    /// <summary>For example "2 lights · shadows · AO · fog 0.25".</summary>
    public string LightSummary { get => _lightSummary; private set => this.RaiseAndSetIfChanged(ref _lightSummary, value); }

    public IReadOnlyList<FogChip> FogChips { get; }

    private int _lightingChanged;
    public int LightingChanged { get => _lightingChanged; private set => this.RaiseAndSetIfChanged(ref _lightingChanged, value); }
    public string LightingChangedText => ChangedText(_lightingChanged);

    private static string ChangedText(int n)
        => n == 0 ? "All settings at their defaults" : n == 1 ? "1 setting changed from default" : $"{n} settings changed from default";

    /// <summary>One line on what the lighting block does now.</summary>
    public static string Describe(in LightingFxData l)
    {
        int lights = (l.Light1.Intensity > 0 ? 1 : 0) + (l.Light2.Intensity > 0 ? 1 : 0) + (l.Light3.Intensity > 0 ? 1 : 0);
        var parts = new List<string> { lights == 0 ? "no light" : lights == 1 ? "1 light" : $"{lights} lights" };
        if (l.ShadowSteps > 0) parts.Add("shadows");
        if (l.AoSamples > 0 || l.SsaoSamples > 0) parts.Add("AO");
        parts.Add(l.FogDensity > 0 ? "fog " + l.FogDensity.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) : "no fog");
        return string.Join(" · ", parts);
    }

    // ── Reading and editing ─────────────────────────────────────────────────

    private FractalParamsViewModel Vm()
    {
        var (type, p) = _live();
        if (_vm == null || !ReferenceEquals(_parameters, p))
        {
            _parameters = p;
            _vm = new FractalParamsViewModel(type, p);
            _vm.ParamChanged += () => _render();
        }
        return _vm;
    }

    private void Edit(Action<FractalParamsViewModel> change)
    {
        if (_editing) return;
        _editing = true;
        try { change(Vm()); }
        finally { _editing = false; }
        Refresh();
        // An open inspector works on the same parameters: let it read them again.
        foreach (var role in new[] { WindowRole.Relief3D, WindowRole.LightingFx, WindowRole.FractalParams })
            if (WindowService.Find(role)?.DataContext is FractalParamsViewModel open) open.Refresh();
    }

    private void UseQuality(string rung)
    {
        var r = ReliefQualityLadder.Rungs.FirstOrDefault(x => x.Name == rung);
        if (r == null) return;
        Edit(vm => { foreach (var kv in r.Values) InspectorValues.Write(vm, kv.Key, kv.Value); });
    }

    private void UseFog(FogChip chip) => Edit(vm =>
    {
        vm.SelectedVolumetricPreset = VolumetricFxPresets.NoneName;   // so the same look can be applied twice
        vm.SelectedVolumetricPreset = chip.Name;
    });

    /// <summary>Read the live parameters again (a region, a theme or an inspector may have changed them).</summary>
    public void Refresh()
    {
        if (_editing) return;
        var vm = Vm();
        vm.Refresh();
        _reliefOn = vm.Relief2DEnabled;
        IsReliefView = vm.Relief2DRaymarch;
        ReliefQuality = ReliefQualityLadder.Classify(p => InspectorValues.Read(vm, p));
        ReliefChanged = InspectorValues.CountChanged(InspectorSchemas.Relief3D, vm, _defaults);
        LightingChanged = InspectorValues.CountChanged(InspectorSchemas.LightingFx, vm, _defaults);

        var l = _parameters!.Lighting;
        LightSummary = Describe(l);
        foreach (var c in FogChips)
        {
            // Without fog the other fog values have no effect, so any clear lighting is the clear look.
            var look = VolumetricFxPresets.ApplyByName(c.Name, l);
            c.IsOn = look.FogDensity <= 0 ? l.FogDensity <= 0 : look.Equals(l);
        }

        foreach (var n in new[]
                 {
                     nameof(ReliefOn), nameof(IsReliefFlat), nameof(IsDraft), nameof(IsPreview), nameof(IsFinal), nameof(IsCustomQuality),
                     nameof(CanSetQuality), nameof(ReliefChangedText), nameof(LightingChangedText),
                 })
            this.RaisePropertyChanged(n);
    }
}
