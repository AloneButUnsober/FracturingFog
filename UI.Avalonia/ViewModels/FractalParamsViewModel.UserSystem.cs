// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// FractalParamsViewModel.UserSystem.cs (#2161, Physics DSL P1 — epic #2159)
//
// The User System panel: the system text (applied on focus loss), one slider per declared param
// (the first eight are the slots UserSysP0..P7; name and range come from the text), the integrator
// settings, and "Open as user system" for the User Potential / User Hamiltonian panels. #2167: the
// third launch value (a system with `launch x y z`, 2D view) and the User System Volume's launch box,
// grid, draw and camera settings. #2255: the system picker (built-in examples and saved systems,
// Models/UserSystemStore.cs) and Save. The parse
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
    public bool IsUserSystemVolume => FractalType == FractalType.UserSystemVolume;   // #2167
    /// <summary>#2167 — either User System type: the system text, params and integrator rows.</summary>
    public bool IsUserSystemFamily => IsUserSystemBasins || IsUserSystemVolume;
    /// <summary>The User Potential / User Hamiltonian panels offer "Open as user system".</summary>
    public bool UserSysCanOpenAs => FractalType is FractalType.UserPotentialBasins or FractalType.UserHamiltonianBasins;

    private string _usText = "";
    private double _usMaxTime, _usTol, _usMaxStep, _usInitialStep;
    private int _usBudget;
    private BlackHoleGpuPrecision _usGpuPrecision;
    private string _usError = "", _usNotes = "";
    private double _usLaunchC, _usvCa, _usvCb, _usvCc, _usvSa, _usvSb, _usvSc, _usvOpacity, _usvDist, _usvTheta, _usvPhi;
    private int _usvGrid, _usvFate, _usvSteps;
    private UserSystemVolumeShow _usvShow;
    private string[] _usLaunchNames = { "x", "y", "" };
    private string _usDepthParam = "";

    /// <summary>One slider per declared param (at most <see cref="RealSystem.ParamSlots"/>).</summary>
    public ObservableCollection<UserSysSlotRow> UserSysSliders { get; } = new();

    private void LoadUserSystem()
    {
        _usText = _p.UserSysText ?? "";
        _usMaxTime = _p.UserSysMaxTime; _usTol = _p.UserSysTolerance; _usMaxStep = _p.UserSysMaxStep;
        _usInitialStep = _p.UserSysInitialStep; _usBudget = _p.UserSysStepBudget;
        _usGpuPrecision = _p.UserSysGpuPrecision;
        _usLaunchC = _p.UserSysLaunchC;
        _usvCa = _p.UserSysVolumeCenterA; _usvCb = _p.UserSysVolumeCenterB; _usvCc = _p.UserSysVolumeCenterC;
        _usvSa = _p.UserSysVolumeSpanA; _usvSb = _p.UserSysVolumeSpanB; _usvSc = _p.UserSysVolumeSpanC;
        _usvGrid = _p.UserSysVolumeGrid; _usvShow = _p.UserSysVolumeShow; _usvFate = _p.UserSysVolumeFate;
        _usvOpacity = _p.UserSysVolumeOpacity; _usvSteps = _p.UserSysVolumeSteps;
        _usvDist = _p.UserSysVolumeCameraDistance; _usvTheta = _p.UserSysVolumeCameraTheta; _usvPhi = _p.UserSysVolumeCameraPhi;
        UpdateUserSysDiagnostics();
        RebuildUserSysSliders();
        RefreshUserSysSystems();
        LoadUserSystemSections();   // #2257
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
            RebuildUserSysSections();   // #2257
            SyncUserSysPicked();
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
            _usLaunchNames = new[] { sys.State[sys.LaunchA], sys.State[sys.LaunchB], sys.LaunchC >= 0 ? sys.State[sys.LaunchC] : "" };
            _usDepthParam = sys.Params.Count > 0 ? sys.Params[0].Name : "";
            foreach (var n in new[] { nameof(UserSysHasThirdLaunch), nameof(UserSysThirdLaunchRow), nameof(UserSysThirdLaunchLabel),
                                      nameof(UserSysLaunchALabel), nameof(UserSysLaunchBLabel), nameof(UserSysLaunchCLabel), nameof(BasLaunchTab) })
                this.RaisePropertyChanged(n);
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
            var row = new UserSysSlotRow(slot, param.Name, param.Min, param.Max, _p.GetUserSysSlot(slot), param.Value);
            row.OnChanged = v => { _p.SetUserSysSlot(slot, v); Fire(); };
            UserSysSliders.Add(row);
        }
        this.RaisePropertyChanged(nameof(UserSysHasParams));
    }

    public bool UserSysHasParams => UserSysSliders.Count > 0;

    public double UserSysMaxTime { get => _usMaxTime; set { Set(ref _usMaxTime, Clamp(value, 1e-3, 1e5)); _p.UserSysMaxTime = _usMaxTime; Fire(); } }
    public double UserSysTolerance { get => _usTol; set { Set(ref _usTol, Clamp(value, 1e-13, 1e-3)); _p.UserSysTolerance = _usTol; this.RaisePropertyChanged(nameof(UserSysToleranceChoice)); Fire(); } }
    public double UserSysMaxStep { get => _usMaxStep; set { Set(ref _usMaxStep, Clamp(value, 1e-6, 10.0)); _p.UserSysMaxStep = _usMaxStep; Fire(); } }
    public double UserSysInitialStep { get => _usInitialStep; set { Set(ref _usInitialStep, Clamp(value, 1e-9, 10.0)); _p.UserSysInitialStep = _usInitialStep; Fire(); } }
    public int UserSysStepBudget { get => _usBudget; set { Set(ref _usBudget, Math.Clamp(value, 1000, 100_000_000)); _p.UserSysStepBudget = _usBudget; Fire(); } }
    /// <summary>#2162 — GPU precision: Single = the fp32 GPU route; Double = fp64 on the GPU (#2163).</summary>
    public BlackHoleGpuPrecision UserSysGpuPrecision { get => _usGpuPrecision; set { Set(ref _usGpuPrecision, value); _p.UserSysGpuPrecision = value; Fire(); } }

    // ── #2167 — the third launch variable and the launch volume ──────────────────────────────────
    /// <summary>The system names three launch variables (<c>launch x y z</c>).</summary>
    public bool UserSysHasThirdLaunch => _usLaunchNames[2].Length > 0;
    /// <summary>The 2D view's "third launch value" row: User System with a three-variable launch.</summary>
    public bool UserSysThirdLaunchRow => IsUserSystemBasins && UserSysHasThirdLaunch;
    public string UserSysThirdLaunchLabel => $"Third launch ({_usLaunchNames[2]}):";
    public string UserSysLaunchALabel => $"{_usLaunchNames[0]} centre / width:";
    public string UserSysLaunchBLabel => $"{_usLaunchNames[1]} centre / width:";
    /// <summary>The volume's up axis: the third launch variable, else the first param (a two-variable launch).</summary>
    public string UserSysLaunchCLabel => UserSysHasThirdLaunch ? $"{_usLaunchNames[2]} (up) centre / width:"
        : _usDepthParam.Length > 0 ? $"{_usDepthParam} (param, up) centre / width:" : "Third (up) centre / width:";

    /// <summary>The third launch variable's value in the 2D view (the slice through the launch volume).</summary>
    public double UserSysLaunchC { get => _usLaunchC; set { Set(ref _usLaunchC, Clamp(value, -1e12, 1e12)); _p.UserSysLaunchC = _usLaunchC; Fire(); } }
    public double UserSysVolumeCenterA { get => _usvCa; set { Set(ref _usvCa, Clamp(value, -1e12, 1e12)); _p.UserSysVolumeCenterA = _usvCa; Fire(); } }
    public double UserSysVolumeCenterB { get => _usvCb; set { Set(ref _usvCb, Clamp(value, -1e12, 1e12)); _p.UserSysVolumeCenterB = _usvCb; Fire(); } }
    public double UserSysVolumeCenterC { get => _usvCc; set { Set(ref _usvCc, Clamp(value, -1e12, 1e12)); _p.UserSysVolumeCenterC = _usvCc; Fire(); } }
    public double UserSysVolumeSpanA { get => _usvSa; set { Set(ref _usvSa, Clamp(value, 1e-9, 1e12)); _p.UserSysVolumeSpanA = _usvSa; Fire(); } }
    public double UserSysVolumeSpanB { get => _usvSb; set { Set(ref _usvSb, Clamp(value, 1e-9, 1e12)); _p.UserSysVolumeSpanB = _usvSb; Fire(); } }
    public double UserSysVolumeSpanC { get => _usvSc; set { Set(ref _usvSc, Clamp(value, 1e-9, 1e12)); _p.UserSysVolumeSpanC = _usvSc; Fire(); } }
    public int UserSysVolumeGrid { get => _usvGrid; set { Set(ref _usvGrid, Math.Clamp(value, 16, 256)); _p.UserSysVolumeGrid = _usvGrid; Fire(); } }
    public UserSystemVolumeShow[] UserSysVolumeShows { get; } = Enum.GetValues<UserSystemVolumeShow>();
    public UserSystemVolumeShow UserSysVolumeShow { get => _usvShow; set { Set(ref _usvShow, value); _p.UserSysVolumeShow = value; this.RaisePropertyChanged(nameof(UserSysVolumeIsOneFate)); Fire(); } }
    public bool UserSysVolumeIsOneFate => _usvShow == UserSystemVolumeShow.OneFate;
    public int UserSysVolumeFate { get => _usvFate; set { Set(ref _usvFate, Math.Clamp(value, 0, RealSystem.MaxFate)); _p.UserSysVolumeFate = _usvFate; Fire(); } }
    public double UserSysVolumeOpacity { get => _usvOpacity; set { Set(ref _usvOpacity, Clamp(value, 0, 1000)); _p.UserSysVolumeOpacity = _usvOpacity; Fire(); } }
    public int UserSysVolumeSteps { get => _usvSteps; set { Set(ref _usvSteps, Math.Clamp(value, 8, 4096)); _p.UserSysVolumeSteps = _usvSteps; Fire(); } }
    public double UserSysVolumeCameraDistance { get => _usvDist; set { Set(ref _usvDist, Clamp(value, 0.3, 50)); _p.UserSysVolumeCameraDistance = _usvDist; Fire(); } }
    public double UserSysVolumeCameraTheta { get => _usvTheta; set { Set(ref _usvTheta, Clamp(value, -Math.PI, Math.PI)); _p.UserSysVolumeCameraTheta = _usvTheta; Fire(); } }
    public double UserSysVolumeCameraPhi { get => _usvPhi; set { Set(ref _usvPhi, Clamp(value, 0.05, Math.PI - 0.05)); _p.UserSysVolumeCameraPhi = _usvPhi; Fire(); } }

    // ── #2255 — the system picker and Save ───────────────────────────────────────────────────────

    /// <summary>The built-in examples (in their groups) and the saved systems.</summary>
    public ObservableCollection<UserSysPickItem> UserSysSystems { get; } = new();

    private UserSysPickItem? _usPicked;
    private bool _usPickSilent;
    private string _usSaveName = "", _usSaveStatus = "";

    /// <summary>Raised with a system's name when one is picked; the host opens it (text, settings,
    /// type and view, or the built-in's preset region) through the shell.</summary>
    public event Action<string>? UserSysOpenRequested;

    /// <summary>Set by the host: the live view (centre and zoom) saved with a system.</summary>
    public Func<(double CenterX, double CenterY, double Zoom)>? UserSysViewProvider { get; set; }

    /// <summary>The system whose text is in the panel (null when the text is not a saved system or
    /// an example: "unsaved").</summary>
    public UserSysPickItem? UserSysPicked
    {
        get => _usPicked;
        set
        {
            // #2310 — compare as RaiseAndSetIfChanged does (UserSysPickItem is a record): a write-back of
            // the rebuilt list's equal item is the system already picked, not a request to open it.
            if (Equals(_usPicked, value)) return;
            this.RaiseAndSetIfChanged(ref _usPicked, value);
            this.RaisePropertyChanged(nameof(UserSysPickedNote));
            if (!_usPickSilent && value != null) UserSysOpenRequested?.Invoke(value.Name);
        }
    }

    /// <summary>"Unsaved" when the text matches no saved system or example, else the example's note.</summary>
    public string UserSysPickedNote => _usPicked == null ? "Unsaved: not a saved system or a built-in example."
        : _usPicked.IsBuiltIn ? "Built-in example (read-only): " + (_usPicked.Note ?? "") : "Saved system.";

    /// <summary>The name Save stores the panel's system under.</summary>
    public string UserSysSaveName { get => _usSaveName; set => Set(ref _usSaveName, value ?? ""); }

    /// <summary>The result of the last Save (or why it was refused).</summary>
    public string UserSysSaveStatus { get => _usSaveStatus; private set => Set(ref _usSaveStatus, value); }

    private ReactiveCommand<Unit, Unit>? _usSaveCmd;
    public ReactiveCommand<Unit, Unit> UserSysSaveCommand => _usSaveCmd ??= ReactiveCommand.Create(() => { SaveUserSystem(); });

    /// <summary>Re-list the systems (after a load or a save) and select the one in the panel.</summary>
    public void RefreshUserSysSystems()
    {
        _usPickSilent = true;
        try
        {
            UserSysSystems.Clear();
            foreach (var e in UserSystemStore.Instance.All)
                UserSysSystems.Add(new UserSysPickItem(e.Name, e.Group, UserSystemStore.IsBuiltInName(e.Name) && UserSystemStore.Instance.GetSaved(e.Name) == null, e.Note));
        }
        finally { _usPickSilent = false; }
        SyncUserSysPicked();
    }

    /// <summary>Select the system the text belongs to, without opening it; seed the Save name
    /// (a built-in suggests "… (copy)").</summary>
    private void SyncUserSysPicked()
    {
        var match = UserSystemStore.Instance.FindBySource(_usText);
        _usPickSilent = true;
        try { UserSysPicked = match == null ? null : UserSysSystems.FirstOrDefault(i => i.Name.Equals(match.Name, StringComparison.OrdinalIgnoreCase)); }
        finally { _usPickSilent = false; }
        if (match != null)
            UserSysSaveName = UserSystemStore.IsBuiltInName(match.Name) ? AssetNamesCopy(match.Name) : match.Name;
        else if (_usSaveName.Length == 0 || UserSystemStore.IsBuiltInName(_usSaveName))
            UserSysSaveName = "My system";
    }

    private static string AssetNamesCopy(string name) =>
        FracturingFog.Abstractions.Assets.AssetNames.CopyName(name, UserSystemStore.Instance.All.Select(e => e.Name));

    /// <summary>Save the panel's system (text, every UserSys* setting, the type and the view) under
    /// <see cref="UserSysSaveName"/>. Refused for a blank name, a built-in's name, or text that does
    /// not parse. Replaces a saved system of the same name. Returns the saved entry.</summary>
    public UserSystemEntry? SaveUserSystem()
    {
        string name = _usSaveName.Trim();
        if (UserSystemStore.NameProblem(name) is { } problem) { UserSysSaveStatus = problem; return null; }
        if (!RealSystem.TryParse(_usText, out _, out var err)) { UserSysSaveStatus = "Fix the system text first: " + err; return null; }
        var view = UserSysViewProvider?.Invoke();
        var from = UserSystemStore.Instance.FindBySource(_usText);
        var e = UserSystemEntry.Capture(name, FractalType, _p, view?.CenterX, view?.CenterY, view?.Zoom);
        e.CopiedFrom = from != null && UserSystemStore.IsBuiltInName(from.Name) ? from.Name : UserSystemStore.Instance.GetSaved(name)?.CopiedFrom;
        bool replaced = UserSystemStore.Instance.GetSaved(name) != null;
        var saved = UserSystemStore.Instance.SaveSystem(e);
        if (saved == null) { UserSysSaveStatus = "Not saved."; return null; }
        UserSysSaveStatus = replaced ? $"Saved over “{saved.Name}”." : $"Saved as “{saved.Name}” (Library › Systems).";
        RefreshUserSysSystems();
        return saved;
    }

    // ── #2256 "✎ Open Physics Lab" ──────────────────────────────────────────────────────────────
    private ReactiveCommand<Unit, Unit>? _openPhysicsLabCmd;

    /// <summary>#2256 — the form's "✎ Open Physics Lab": the host opens the Lab on the live system.</summary>
    public event Action? PhysicsLabRequested;

    public ReactiveCommand<Unit, Unit> OpenPhysicsLabCommand =>
        _openPhysicsLabCmd ??= ReactiveCommand.Create(() => PhysicsLabRequested?.Invoke());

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

/// <summary>#2255 — one entry of the User System panel's system picker.</summary>
public sealed record UserSysPickItem(string Name, string Group, bool IsBuiltIn, string? Note)
{
    public string Display => $"{Group} › {Name}";
    public override string ToString() => Display;
}

/// <summary>#2161 — one param slider of the User System panel (name and range from the text).</summary>
public sealed class UserSysSlotRow : ViewModelBase
{
    private double _value;

    public UserSysSlotRow(int slot, string name, double min, double max, double value, double declared)
    {
        Slot = slot; Name = name; Min = min; Max = max; _value = value; Declared = declared;
    }

    public int Slot { get; }
    public string Name { get; }
    public double Min { get; }
    public double Max { get; }
    /// <summary>The value in the text.</summary>
    public double Declared { get; }
    /// <summary>#2484 — not the text's value.</summary>
    public bool IsChanged => _value != Declared;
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
