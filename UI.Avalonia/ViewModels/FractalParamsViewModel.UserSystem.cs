// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// FractalParamsViewModel.UserSystem.cs (#2161, Physics DSL P1 — epic #2159)
//
// The User System panel: the system text (applied on focus loss), one slider per declared param
// (the first eight are the slots UserSysP0..P7; name and range come from the text), the integrator
// settings, and "Open as user system" for the User Potential / User Hamiltonian panels. The parse
// error shown here is the panel's early warning; the calculator checks the same text
// (Engine/Scattering/UserSystem.cs) and paints the frame yellow when it does not parse.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reactive;

using FracturingFog;
using FracturingFog.Models;

using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

public sealed partial class FractalParamsViewModel
{
    public bool IsUserSystemBasins => FractalType == FractalType.UserSystemBasins;   // #2161
    /// <summary>The User Potential / User Hamiltonian panels offer "Open as user system".</summary>
    public bool UserSysCanOpenAs => FractalType is FractalType.UserPotentialBasins or FractalType.UserHamiltonianBasins;

    private string _usText = "";
    private double _usMaxTime, _usTol, _usMaxStep, _usInitialStep;
    private int _usBudget;
    private BlackHoleGpuPrecision _usGpuPrecision;
    private string _usError = "", _usNotes = "";

    /// <summary>One slider per declared param (at most <see cref="RealSystem.ParamSlots"/>).</summary>
    public ObservableCollection<UserSysSlotRow> UserSysSliders { get; } = new();

    private void LoadUserSystem()
    {
        _usText = _p.UserSysText ?? "";
        _usMaxTime = _p.UserSysMaxTime; _usTol = _p.UserSysTolerance; _usMaxStep = _p.UserSysMaxStep;
        _usInitialStep = _p.UserSysInitialStep; _usBudget = _p.UserSysStepBudget;
        _usGpuPrecision = _p.UserSysGpuPrecision;
        UpdateUserSysDiagnostics();
        RebuildUserSysSliders();
    }

    /// <summary>The system text (default: the driven pendulum). A new param layout (a name
    /// added, removed or moved) resets the slots whose name changed to the declared values; slots
    /// that keep their name keep their value.</summary>
    public string UserSysText
    {
        get => _usText;
        set
        {
            string v = value ?? "";
            if (!Set(ref _usText, v)) return;
            bool hadOld = RealSystem.TryReadParams(_p.UserSysText, out var before, out _);
            _p.UserSysText = v;
            if (RealSystem.TryReadParams(v, out var after, out _))
                _p.ResetUserSysSlots(k => !hadOld || NameAt(before, k) != NameAt(after, k));
            UpdateUserSysDiagnostics();
            RebuildUserSysSliders();
            Fire();
        }
    }

    private static string? NameAt(IReadOnlyList<RealSystemParam> ps, int k) => k < ps.Count ? ps[k].Name : null;

    /// <summary>The parse error with its line and column (yellow in the panel), or empty.</summary>
    public string UserSysError { get => _usError; private set => Set(ref _usError, value); }
    /// <summary>Warnings (e.g. a param past the eighth, 'section every' before #2165), or empty.</summary>
    public string UserSysNotes { get => _usNotes; private set => Set(ref _usNotes, value); }

    private void UpdateUserSysDiagnostics()
    {
        string text = _usText;
        if (RealSystem.TryParse(text, out var sys, out var err))
        {
            UserSysError = "";
            UserSysNotes = string.Join(Environment.NewLine, sys!.Warnings);
        }
        else
        {
            UserSysError = err ?? "The system text does not parse.";
            UserSysNotes = "";
        }
    }

    private void RebuildUserSysSliders()
    {
        string text = _usText;
        if (!RealSystem.TryReadParams(text, out var ps, out _)) return;   // keep the last good sliders
        UserSysSliders.Clear();
        for (int k = 0; k < Math.Min(ps.Count, RealSystem.ParamSlots); k++)
        {
            int slot = k;
            var param = ps[k];
            var row = new UserSysSlotRow(slot, param.Name, param.Min, param.Max, _p.GetUserSysSlot(slot));
            row.OnChanged = v => { _p.SetUserSysSlot(slot, v); Fire(); };
            UserSysSliders.Add(row);
        }
        this.RaisePropertyChanged(nameof(UserSysHasParams));
    }

    public bool UserSysHasParams => UserSysSliders.Count > 0;

    public double UserSysMaxTime { get => _usMaxTime; set { Set(ref _usMaxTime, Clamp(value, 1e-3, 1e5)); _p.UserSysMaxTime = _usMaxTime; Fire(); } }
    public double UserSysTolerance { get => _usTol; set { Set(ref _usTol, Clamp(value, 1e-13, 1e-3)); _p.UserSysTolerance = _usTol; Fire(); } }
    public double UserSysMaxStep { get => _usMaxStep; set { Set(ref _usMaxStep, Clamp(value, 1e-6, 10.0)); _p.UserSysMaxStep = _usMaxStep; Fire(); } }
    public double UserSysInitialStep { get => _usInitialStep; set { Set(ref _usInitialStep, Clamp(value, 1e-9, 10.0)); _p.UserSysInitialStep = _usInitialStep; Fire(); } }
    public int UserSysStepBudget { get => _usBudget; set { Set(ref _usBudget, Math.Clamp(value, 1000, 100_000_000)); _p.UserSysStepBudget = _usBudget; Fire(); } }
    /// <summary>#2162 — GPU precision: Single = the fp32 GPU route (opt-in); Double = CPU until #2163.</summary>
    public BlackHoleGpuPrecision UserSysGpuPrecision { get => _usGpuPrecision; set { Set(ref _usGpuPrecision, value); _p.UserSysGpuPrecision = value; Fire(); } }

    // ── "Open as user system" (User Potential / User Hamiltonian panels) ─────────────────────────
    private ReactiveCommand<Unit, Unit>? _openAsUserSystemCmd;

    /// <summary>Raised after the User Potential / User Hamiltonian source was written as system text
    /// into the shared parameters; the host switches the family to User System and keeps the view
    /// (all three map pixels the same way).</summary>
    public event Action? OpenAsUserSystemRequested;

    public ReactiveCommand<Unit, Unit> OpenAsUserSystemCommand =>
        _openAsUserSystemCmd ??= ReactiveCommand.Create(OpenAsUserSystem);

    /// <summary>Write this panel's User Potential / User Hamiltonian as system text (with its
    /// integrator settings) and ask the host to switch to User System.</summary>
    public void OpenAsUserSystem()
    {
        string? text = FractalType switch
        {
            FractalType.UserPotentialBasins => UserSystemConvert.FromUserPotential(_p, _p, out _),
            FractalType.UserHamiltonianBasins => UserSystemConvert.FromUserHamiltonian(_p, _p, out _),
            _ => null,
        };
        if (text == null) return;
        _p.UserSysText = text;
        _p.ResetUserSysSlots();
        LoadUserSystem();
        OpenAsUserSystemRequested?.Invoke();
    }
}

/// <summary>#2161 — one param slider of the User System panel (name and range from the text).</summary>
public sealed class UserSysSlotRow : ViewModelBase
{
    private double _value;

    public UserSysSlotRow(int slot, string name, double min, double max, double value)
    {
        Slot = slot; Name = name; Min = min; Max = max; _value = value;
    }

    public int Slot { get; }
    public string Name { get; }
    public double Min { get; }
    public double Max { get; }
    /// <summary>The slot key (batch / animation name), e.g. UserSysP0.</summary>
    public string SlotKey => "UserSysP" + Slot;
    public string Label => $"{Name} ({SlotKey}):";
    public double Increment => Math.Max(1e-6, (Max - Min) / 200.0);

    /// <summary>Set by the owner: stores the slot and re-renders.</summary>
    public Action<double>? OnChanged;

    public double Value
    {
        get => _value;
        set
        {
            if (!double.IsFinite(value) || _value == value) return;
            _value = value;
            this.RaisePropertyChanged();
            OnChanged?.Invoke(value);
        }
    }
}
