// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Reactive;

using FracturingFog.Abstractions.Animation;
using FracturingFog.Models;
using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>
/// View model for <see cref="Views.AppSettingsView"/> — the general
/// application-settings dialog. Today it hosts the Animation Roadmap Phase 6
/// animated-param ceiling override (previously JSON-only in
/// animation-settings.json); structured with a section header so further
/// app-global settings can slot in without a new dialog.
///
/// OK commits the edited <see cref="AnimationSettings"/> into
/// <see cref="Result"/>; Cancel leaves it null so the host discards edits.
/// </summary>
public sealed class AppSettingsViewModel : ViewModelBase, IClosableDialog
{
    private int _ceilingOverride;
    private bool _lookAheadEnabled;
    private int _lookAheadModeIndex;
    private int _lookAheadQualityIndex;
    private int _lookAheadBudgetMb;
    private int _lookAheadFps;

    public AppSettingsViewModel(AnimationSettings? current)
    {
        var s = current ?? new AnimationSettings();
        _ceilingOverride = Math.Clamp(s.AnimatedParamCeilingOverride, 0, CeilingMax);
        _lookAheadEnabled = s.LookAheadEnabled;                                       // #2198
        _lookAheadModeIndex = s.LookAheadMode == AnimationLookAheadMode.Drop ? 1 : 0;
        _lookAheadQualityIndex = s.LookAheadQuality == AnimationLookAheadQuality.Final ? 1 : 0;
        _lookAheadBudgetMb = ClampBudget(s.LookAheadBudgetMb);
        _lookAheadFps = Math.Clamp(s.LookAheadFps, AnimationSettings.MinLookAheadFps, AnimationSettings.MaxLookAheadFps);

        // Show the user what "Auto (0)" resolves to on this machine so the
        // override isn't a blind number. Both the 2D and 3D-raymarched
        // defaults, plus the hardware the policy saw.
        var hw = HardwareProfile.Detect();
        int def2d = AnimatedParamCeilingPolicy.DefaultCeiling(hw, includesRaymarched3D: false);
        int def3d = AnimatedParamCeilingPolicy.DefaultCeiling(hw, includesRaymarched3D: true);
        HardwareDefaultText =
            $"Auto (0) uses this machine's default: {def2d} tracks for 2D legs, " +
            $"{def3d} for 3D-raymarched legs ({hw.LogicalCores} logical cores, " +
            $"{(hw.DiscreteGpu ? "discrete GPU" : "integrated GPU")}).";

        OkCommand = ReactiveCommand.Create(Commit);
        CancelCommand = ReactiveCommand.Create(() => CloseRequested?.Invoke(this, false));
    }

    /// <summary>Upper clamp for the manual ceiling. Generous — the policy's
    /// own 2D default is 12; 64 leaves headroom for a strong workstation.</summary>
    public const int CeilingMax = 64;

    /// <summary>Populated by <see cref="Commit"/> on OK; null after Cancel.</summary>
    public AnimationSettings? Result { get; private set; }

    /// <summary>Raised with <c>true</c> on OK (after <see cref="Result"/> is
    /// set) and <c>false</c> on Cancel. The view closes on this signal.</summary>
    public event EventHandler<bool>? CloseRequested;

    public string HardwareDefaultText { get; }

    /// <summary>Manual animated-param ceiling. <c>0</c> = auto (derive from
    /// hardware + whether the leg animates a 3D-raymarched param). A positive
    /// value pins the ceiling; the bus drops the most expensive tracks past
    /// it.</summary>
    public int AnimatedParamCeilingOverride
    {
        get => _ceilingOverride;
        set => this.RaiseAndSetIfChanged(ref _ceilingOverride, Math.Clamp(value, 0, CeilingMax));
    }

    /// <summary>#2198 — play recalled regions' animations from the look-ahead cache.</summary>
    public bool LookAheadEnabled
    {
        get => _lookAheadEnabled;
        set => this.RaiseAndSetIfChanged(ref _lookAheadEnabled, value);
    }

    /// <summary>#2198 — the choices for <see cref="LookAheadModeIndex"/> (Wait, Drop).</summary>
    public string[] LookAheadModeChoices { get; } =
    {
        "Wait for it (smooth)",
        "Skip it (real time)",
    };

    /// <summary>#2198 — 0 = <see cref="AnimationLookAheadMode.Wait"/>, 1 = Drop.</summary>
    public int LookAheadModeIndex
    {
        get => _lookAheadModeIndex;
        set => this.RaiseAndSetIfChanged(ref _lookAheadModeIndex, value == 1 ? 1 : 0);
    }

    /// <summary>#2198 — the choices for <see cref="LookAheadQualityIndex"/> (Live, Final).</summary>
    public string[] LookAheadQualityChoices { get; } =
    {
        "As the live view (fast)",
        "As a batch video (exact, slower)",
    };

    /// <summary>#2198 — 0 = <see cref="AnimationLookAheadQuality.Live"/>, 1 = Final.</summary>
    public int LookAheadQualityIndex
    {
        get => _lookAheadQualityIndex;
        set => this.RaiseAndSetIfChanged(ref _lookAheadQualityIndex, value == 1 ? 1 : 0);
    }

    /// <summary>#2198 — the cache's memory budget in MB; 0 = automatic.</summary>
    public int LookAheadBudgetMb
    {
        get => _lookAheadBudgetMb;
        set
        {
            this.RaiseAndSetIfChanged(ref _lookAheadBudgetMb, ClampBudget(value));
            this.RaisePropertyChanged(nameof(LookAheadBudgetText));
        }
    }

    private static int ClampBudget(int mb)
        => mb <= 0 ? 0 : Math.Clamp(mb, AnimationSettings.MinLookAheadBudgetMb, AnimationSettings.MaxLookAheadBudgetMb);

    /// <summary>This computer's memory, for the automatic budget (0 when unknown).</summary>
    internal static long TotalMemoryBytes
    {
        get { try { return GC.GetGCMemoryInfo().TotalAvailableMemoryBytes; } catch { return 0; } }
    }

    /// <summary>#2198 — cached playback's frames per second.</summary>
    public int LookAheadFps
    {
        get => _lookAheadFps;
        set
        {
            this.RaiseAndSetIfChanged(ref _lookAheadFps,
                Math.Clamp(value, AnimationSettings.MinLookAheadFps, AnimationSettings.MaxLookAheadFps));
            this.RaisePropertyChanged(nameof(LookAheadBudgetText));
        }
    }

    /// <summary>#2198 — the budget in effect, and what it holds at 1920x1080.</summary>
    public string LookAheadBudgetText
    {
        get
        {
            int mb = AnimationSettings.ResolveLookAheadBudgetMb(_lookAheadBudgetMb, TotalMemoryBytes);
            string which = _lookAheadBudgetMb <= 0 ? $"0 = automatic: {mb:N0} MB (a quarter of this computer's memory, at most 16 GB). " : string.Empty;
            long frame = 1920L * 1080 * 4;
            long frames = (long)mb * 1024 * 1024 / frame;
            double secs = frames / (double)Math.Max(1, _lookAheadFps);
            return $"{which}Holds {frames} frames at 1920x1080 ({secs:0.#} s at {_lookAheadFps} frames/s). "
                + "A longer loop is cached at a smaller size and scaled up on screen.";
        }
    }

    public ReactiveCommand<Unit, Unit> OkCommand { get; }
    public ReactiveCommand<Unit, Unit> CancelCommand { get; }

    /// <summary>Snapshot the edited fields into <see cref="Result"/> and ask
    /// the view to close with success.</summary>
    public void Commit()
    {
        Result = new AnimationSettings
        {
            AnimatedParamCeilingOverride = _ceilingOverride,
            LookAheadEnabled = _lookAheadEnabled,                                      // #2198
            LookAheadMode = _lookAheadModeIndex == 1 ? AnimationLookAheadMode.Drop : AnimationLookAheadMode.Wait,
            LookAheadBudgetMb = _lookAheadBudgetMb,
            LookAheadFps = _lookAheadFps,
            LookAheadQuality = _lookAheadQualityIndex == 1 ? AnimationLookAheadQuality.Final : AnimationLookAheadQuality.Live,
        };
        CloseRequested?.Invoke(this, true);
    }
}
