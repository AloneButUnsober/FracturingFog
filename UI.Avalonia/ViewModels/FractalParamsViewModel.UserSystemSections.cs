// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// FractalParamsViewModel.UserSystemSections.cs (#2257, Physics Lab P5c — epic #2159)
//
// The view-model side of the shared User System inspector sections (design board 42), shown by
// UserSystemSectionsView in both the User System Params form and the Physics Lab:
//   Params      a slider per declared param (UserSysP0-P7, the rows of FractalParamsViewModel.UserSystem.cs);
//               past the eighth, the extras stay at their declared values with a yellow note.
//   Launch      the launch axes (ComboBoxes over the state names; a pick rewrites the text's launch
//               line, so the text stays the source of truth), their ranges (the view: pan / zoom the
//               render), the other state variables' launch values (from the text), time span and
//               section period.
//   Outcomes    one row per fate (swatch, name, rule, share of pixels in the last frame) plus "no fate
//               yet"; a swatch sets UserSysFateColors / UserSysNoFateColor.
//   Colouring   Fate / Time to fate / Steps / Energy drift / Final angle / FTLE / FLI / MEGNO
//               (UserSysColourBy), Shade by time, palette scale.
//   Integrator  method (Dormand–Prince 5(4), Dormand & Prince 1980, already credited), tolerance presets
//               plus a typeable value, max step, max time, step cap.
// Every control is a FractalParameters key, so --param and the Command builder carry it (batch parity).

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Reactive;
using System.Reactive.Linq;
using System.Text.RegularExpressions;

using FracturingFog;
using FracturingFog.Models;
using FracturingFog.UI.Avalonia.Controls;

using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

public sealed partial class FractalParamsViewModel
{
    private UserSystemColourBy _usColourBy;
    private double _usShade, _usChannelScale;
    private string _usFateColors = "", _usNoFateColor = "";
    private IDisposable? _usSharesSub;
    private UserSystemFateShares? _usShares;
    private string[] _usStateNames = Array.Empty<string>();
    private string _usOthers = "", _usSection = "", _usFrozenNote = "";

    /// <summary>The fate rows of the Outcomes section (fate order), then "no fate yet".</summary>
    public ObservableCollection<UserSysFateRow> UserSysFates { get; } = new();

    /// <summary>Params past the eighth (fixed at their declared values).</summary>
    public ObservableCollection<UserSysFrozenParam> UserSysFrozen { get; } = new();

    private void LoadUserSystemSections()
    {
        _usColourBy = _p.UserSysColourBy;
        _usShade = _p.UserSysShadeByTime;
        _usChannelScale = _p.UserSysChannelScale;
        _usFateColors = _p.UserSysFateColors ?? "";
        _usNoFateColor = _p.UserSysNoFateColor ?? "";
        if (IsUserSystemFamily && _usSharesSub == null)
        {
            _usShares = UserSystemFateShares.Last;
            _usSharesSub = Observable.FromEvent<UserSystemFateShares>(h => UserSystemFateShares.Published += h, h => UserSystemFateShares.Published -= h)
                .Sample(TimeSpan.FromMilliseconds(250))
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .Subscribe(s => { _usShares = s; UpdateUserSysShares(); SetUserSysNoChaos(UserSystemFrameReport.Last?.NoChaos); });
        }
        RebuildUserSysSections();
        foreach (var n in new[] { nameof(UserSysColourBy), nameof(UserSysShadeByTime), nameof(UserSysChannelScale),
                                  nameof(UserSysColourIsFate), nameof(UserSysColourIsChannel), nameof(UserSysToleranceChoice) })
            this.RaisePropertyChanged(n);
    }

    /// <summary>#2257 — re-read every User System setting from the parameters (after the Physics Lab or
    /// a region wrote them).</summary>
    public void ReloadUserSystem() => LoadUserSystem();

    /// <summary>Stop listening for fate shares (the host's detach).</summary>
    private void UnhookUserSystemSections()
    {
        _usSharesSub?.Dispose();
        _usSharesSub = null;
    }

    /// <summary>Rebuild the parts of the sections that come from the text: fates, frozen params,
    /// launch axes and the other state variables. Keeps the last good rows when the text does not parse.</summary>
    private void RebuildUserSysSections()
    {
        if (!RealSystem.TryParse(_usText, out var sys, out _) || sys == null) return;
        // The axis pickers' item list: replaced only when the names change (a new list resets a
        // ComboBox's selection mid-pick; smoke test on #2269).
        bool namesChanged = !_usStateNames.SequenceEqual(sys.State);
        if (namesChanged) _usStateNames = sys.State.ToArray();
        _usHasEnergy = sys.Energy != null;
        _usHasInvariants = sys.Invariants.Count > 0;   // #2234
        _usIsMap = sys.IsMap;   // #2263
        if (_usMethod != sys.Method)   // #2235
        {
            _usMethod = sys.Method;
            this.RaisePropertyChanged(nameof(UserSysMethod));
            this.RaisePropertyChanged(nameof(UserSysAdaptive));
        }

        // Params past the eighth.
        UserSysFrozen.Clear();
        for (int k = RealSystem.ParamSlots; k < sys.Params.Count; k++)
            UserSysFrozen.Add(new UserSysFrozenParam(sys.Params[k].Name, Num(sys.Params[k].Value)));
        _usFrozenNote = sys.Params.Count <= RealSystem.ParamSlots ? ""
            : $"⚠ This system declares {sys.Params.Count} params; FF has {RealSystem.ParamSlots} animatable slots (UserSysP0–P7). "
              + string.Join(", ", sys.Params.Skip(RealSystem.ParamSlots).Select(p => p.Name))
              + " stay at their declared values. Edit them in the text.";

        // Other state variables and the section period.
        var others = new List<string>();
        for (int k = 0; k < sys.State.Count; k++)
        {
            if (k == sys.LaunchA || k == sys.LaunchB || k == sys.LaunchC) continue;
            var init = sys.Inits.FirstOrDefault(i => i.Index == k);
            string value = init == null ? "0"
                : init.IsSolve ? $"solved from {RealExpressionText.Format(init.Value)} = {RealExpressionText.Format(init.Target!)}"
                : RealExpressionText.Format(init.Value);
            others.Add($"{sys.State[k]} = {value}");
        }
        _usOthers = others.Count == 0 ? "— (every state variable is a launch axis)" : string.Join(" · ", others);
        _usSection = sys.SectionEvery == null ? "— (no section every line)" : RealExpressionText.Format(sys.SectionEvery);

        // Fates.
        var rows = new List<UserSysFateRow>();
        bool anyExpression = sys.Exits.Any(e => e.Fate != null) || sys.Classify != null;
        int fateCount = Math.Clamp(Math.Max(sys.Exits.Count + sys.Attractors.Count, anyExpression ? 4 : 1), 1, RealSystem.MaxFate + 1);
        if (sys.Exits.Count + sys.Attractors.Count == 0 && sys.Classify == null) fateCount = 0;
        var named = new Dictionary<int, (string Name, string Rule)>();
        foreach (var a in sys.Attractors)
            named[a.Ordinal] = (a.Name, $"attractor at {string.Join(", ", a.At.Select(RealExpressionText.Format))} r {RealExpressionText.Format(a.Radius)}");
        foreach (var x in sys.Exits)
            if (x.Fate == null) named[x.Ordinal] = ($"exit {x.Ordinal}", "exit if " + RealExpressionText.Format(x.Condition));
        string formula = string.Join(" · ", sys.Exits.Where(e => e.Fate != null).Select(e => "exit fate = " + RealExpressionText.Format(e.Fate!))
            .Concat(sys.Classify == null ? Array.Empty<string>() : new[] { "classify " + RealExpressionText.Format(sys.Classify) }));
        for (int f = 0; f < fateCount; f++)
            rows.Add(named.TryGetValue(f, out var nr) ? NewFateRow(f, nr.Name, nr.Rule) : NewFateRow(f, $"fate {f}", formula.Length > 0 ? formula : "—"));
        rows.Add(NewFateRow(-1, "no fate yet", "nothing reached by the time or step limit"));
        UserSysFates.Clear();
        foreach (var r in rows) UserSysFates.Add(r);
        UpdateUserSysShares();

        if (namesChanged) this.RaisePropertyChanged(nameof(UserSysStateNames));
        SyncAngleNames();   // #2262
        RaiseLagrangian();   // #2263
        foreach (var n in new[] { nameof(UserSysLaunchAxisA), nameof(UserSysLaunchAxisB),
                                  nameof(UserSysOthersText), nameof(UserSysSectionText), nameof(UserSysFrozenNote),
                                  nameof(UserSysHasFrozen), nameof(UserSysHasEnergy), nameof(UserSysHasInvariants), nameof(UserSysAxisRangeA), nameof(UserSysAxisRangeB) })
            this.RaisePropertyChanged(n);
    }

    private bool _usHasEnergy, _usHasInvariants, _usIsMap;

    private UserSysFateRow NewFateRow(int fate, string name, string rule)
        => new(fate, name, rule, ColourOfFate(fate), IsCustomColour(fate), this);

    private uint ColourOfFate(int fate)
        => fate < 0 ? UserSystemFatePalette.NoFateFor(_usNoFateColor)
                    : UserSystemFatePalette.ColourFor(fate, UserSystemFatePalette.ParseList(_usFateColors));

    private bool IsCustomColour(int fate)
    {
        if (fate < 0) return UserSystemFatePalette.ParseColour(_usNoFateColor) != null;
        var list = UserSystemFatePalette.ParseList(_usFateColors);
        return fate < list.Length && list[fate] != null;
    }

    /// <summary>Set (or with null / "" reset) fate <paramref name="fate"/>'s colour (-1: no fate yet).</summary>
    public void SetUserSysFateColour(int fate, string? hex)
    {
        if (fate < 0) UserSysNoFateColor = UserSystemFatePalette.ParseColour(hex) is { } c ? UserSystemFatePalette.Hex(c) : "";
        else UserSysFateColors = UserSystemFatePalette.WithColour(_usFateColors, fate, hex);
    }

    private void RefreshFateSwatches()
    {
        foreach (var r in UserSysFates) r.Refresh(ColourOfFate(r.Fate), IsCustomColour(r.Fate));
    }

    private void UpdateUserSysShares()
    {
        var s = _usShares;
        foreach (var r in UserSysFates)
        {
            double share = s?.ShareOf(r.Fate) ?? double.NaN;
            r.ShareText = double.IsFinite(share) ? (share * 100).ToString(share < 0.001 && share > 0 ? "0.00" : "0.0", CultureInfo.InvariantCulture) + " %" : "— %";
        }
        // A classify rule can produce fates past the rows (more than the four expected).
        if (s != null && s.Counts.Count > UserSysFates.Count - 1)
        {
            for (int f = UserSysFates.Count - 1; f < s.Counts.Count; f++)
            {
                var row = NewFateRow(f, $"fate {f}", "from the exit / classify formula");
                double share = s.ShareOf(f);
                row.ShareText = double.IsFinite(share) ? (share * 100).ToString("0.0", CultureInfo.InvariantCulture) + " %" : "— %";
                UserSysFates.Insert(UserSysFates.Count - 1, row);
            }
        }
    }

    // ── Params ──────────────────────────────────────────────────────────────────────────────────
    public string UserSysFrozenNote => _usFrozenNote;
    public bool UserSysHasFrozen => UserSysFrozen.Count > 0;

    /// <summary>Set by the host: ∿ on a param row (open the animation editor for that key).</summary>
    public event Action<string>? UserSysAnimateRequested;
    public void RequestUserSysAnimate(string key) => UserSysAnimateRequested?.Invoke(key);

    /// <summary>The audio binding card of a slot key (♪ on a param row), or null.</summary>
    public AudioBindingRowViewModel? UserSysAudioRow(string key)
        => AudioDrivableParams.FirstOrDefault(r => string.Equals(r.ParamName, key, StringComparison.Ordinal));

    // ── Launch ──────────────────────────────────────────────────────────────────────────────────
    public IReadOnlyList<string> UserSysStateNames => _usStateNames;
    public string UserSysOthersText => _usOthers;
    public string UserSysSectionText => _usSection;

    /// <summary>The first launch axis (left to right). Setting it rewrites the text's launch line.</summary>
    public string UserSysLaunchAxisA
    {
        get => _usLaunchNames[0];
        set => SetLaunchAxis(0, value);
    }

    /// <summary>The second launch axis (bottom to top). Setting it rewrites the text's launch line.</summary>
    public string UserSysLaunchAxisB
    {
        get => _usLaunchNames[1];
        set => SetLaunchAxis(1, value);
    }

    private void SetLaunchAxis(int which, string? name)
    {
        if (string.IsNullOrEmpty(name) || name == _usLaunchNames[which]) return;
        var names = (string[])_usLaunchNames.Clone();
        int other = 1 - which;
        if (names[other] == name) names[other] = names[which];       // picking the other axis swaps them
        if (names[2] == name) names[2] = names[which];               // or swaps with the third
        names[which] = name;
        UserSysText = WithLaunchLine(_usText, names);
    }

    /// <summary>The text with its launch line set to <paramref name="names"/> (two, or three when the
    /// third is not empty); a text without a launch line gets one at the end. The pixel sets a launch
    /// axis, so an <c>init</c> line for a variable that becomes an axis is commented out (kept, so
    /// picking the old axis back shows what it was).</summary>
    public static string WithLaunchLine(string text, IReadOnlyList<string> names)
    {
        var axes = names.Where(n => !string.IsNullOrEmpty(n)).ToArray();
        string line = "launch " + string.Join(" ", axes);
        var rx = new Regex(@"(?m)^([ \t]*)launch\b[^\r\n;#/]*?(?=[ \t]*(?://|\r|\n|$))");
        string result = rx.IsMatch(text) ? rx.Replace(text, m => m.Groups[1].Value + line, 1)
            : text.TrimEnd() + Environment.NewLine + line + Environment.NewLine;
        foreach (var axis in axes)
            result = Regex.Replace(result, @"(?m)^([ \t]*)(init[ \t]+" + Regex.Escape(axis) + @"\b[^\r\n]*)", "$1// $2   (now a launch axis)");
        return result;
    }

    /// <summary>Set by the host: the view's ranges on the two launch axes (aMin, aMax, bMin, bMax), or null.</summary>
    public Func<(double AMin, double AMax, double BMin, double BMax)?>? UserSysViewRangeProvider { get; set; }

    public string UserSysAxisRangeA => RangeText(true);
    public string UserSysAxisRangeB => RangeText(false);

    private string RangeText(bool a)
    {
        if (UserSysViewRangeProvider?.Invoke() is not { } r) return "the view (pan / zoom the render)";
        return a ? $"{Num(r.AMin)} … {Num(r.AMax)}" : $"{Num(r.BMin)} … {Num(r.BMax)}";
    }

    /// <summary>Refresh the axis ranges (after a frame: the view may have moved).</summary>
    public void RefreshUserSysView()
    {
        if (!IsUserSystemFamily) return;
        this.RaisePropertyChanged(nameof(UserSysAxisRangeA));
        this.RaisePropertyChanged(nameof(UserSysAxisRangeB));
    }

    // ── Outcomes / Colouring ────────────────────────────────────────────────────────────────────
    /// <summary>UserSysFateColors (comma-separated #RRGGBB per fate; empty = the default palette).</summary>
    public string UserSysFateColors
    {
        get => _usFateColors;
        set
        {
            string v = value ?? "";
            if (!Set(ref _usFateColors, v)) return;
            _p.UserSysFateColors = v;
            RefreshFateSwatches();
            Fire();
        }
    }

    /// <summary>UserSysNoFateColor (#RRGGBB; empty = #2A2A2A).</summary>
    public string UserSysNoFateColor
    {
        get => _usNoFateColor;
        set
        {
            string v = value ?? "";
            if (!Set(ref _usNoFateColor, v)) return;
            _p.UserSysNoFateColor = v;
            RefreshFateSwatches();
            Fire();
        }
    }

    private ReactiveCommand<Unit, Unit>? _usResetColoursCmd;
    /// <summary>Every fate and the no-fate colour back to the default palette.</summary>
    public ReactiveCommand<Unit, Unit> UserSysResetColoursCommand => _usResetColoursCmd ??= ReactiveCommand.Create(() =>
    {
        UserSysFateColors = "";
        UserSysNoFateColor = "";
    });

    public UserSystemColourBy UserSysColourBy
    {
        get => _usColourBy;
        set
        {
            if (!Set(ref _usColourBy, value)) return;
            _p.UserSysColourBy = value;
            this.RaisePropertyChanged(nameof(UserSysColourIsFate));
            this.RaisePropertyChanged(nameof(UserSysColourIsChannel));
            this.RaisePropertyChanged(nameof(UserSysPicksAngle));   // #2262
            this.RaisePropertyChanged(nameof(PicksLyapunov));   // #2234
            RaiseLagrangian();   // #2263
            Fire();
        }
    }

    /// <summary>#2149 — why a chosen chaos indicator cannot be drawn ("" when it can): the render keeps the
    /// fate colours then.</summary>
    public string UserSysChaosNote
    {
        get
        {
            if (_usColourBy is not (UserSystemColourBy.Megno or UserSystemColourBy.Fli or UserSystemColourBy.Ftle or UserSystemColourBy.FtleMax
                or UserSystemColourBy.Lyapunov or UserSystemColourBy.LagrangianForward or UserSystemColourBy.LagrangianBackward or UserSystemColourBy.LagrangianSum)) return "";
            if (!IsUserSystemBasins) return "A launch volume keeps only each cell's fate and time, so it shows the fate colours.";
            if (_usColourBy >= UserSystemColourBy.LagrangianForward) return LagrangianNote;   // #2263: needs no variational equations
            return _usNoChaos is { } why ? why + " The launches keep their fate colours." : "";
        }
    }

    /// <summary>From the last frame's report (raised on the UI thread).</summary>
    private void SetUserSysNoChaos(string? why)
    {
        if (_usNoChaos == why) return;
        _usNoChaos = why;
        this.RaisePropertyChanged(nameof(UserSysChaosNote));
    }
    private string? _usNoChaos;

    public bool UserSysColourIsFate => _usColourBy == UserSystemColourBy.Fate;
    public bool UserSysColourIsChannel => !UserSysColourIsFate;
    /// <summary>The system declares an energy (the Energy drift colouring has something to show).</summary>
    public bool UserSysHasEnergy => _usHasEnergy;
    /// <summary>#2234 — the system declares an invariant.</summary>
    public bool UserSysHasInvariants => _usHasInvariants;

    /// <summary>The colourings, in board order, with what each shows.</summary>
    public static IReadOnlyList<UserSysColouring> UserSysColourings { get; } = new[]
    {
        new UserSysColouring(UserSystemColourBy.Fate, "Fate", "which exit or attractor the launch reached"),
        new UserSysColouring(UserSystemColourBy.TimeToFate, "Time to fate", "how long it took; boundaries take longest"),
        new UserSysColouring(UserSystemColourBy.Steps, "Steps", "integrator steps used: shows where the system is stiff"),
        new UserSysColouring(UserSystemColourBy.EnergyDrift, "Energy drift", "how far the declared energy moved: an integrator trust map (not a check for a system meant to lose energy)"),
        new UserSysColouring(UserSystemColourBy.FinalAngle, "Final angle", "where an angle variable points at the end (a pendulum's theta), one turn on the blue-amber Phase Wheel"),
        new UserSysColouring(UserSystemColourBy.Ftle, "FTLE", "how fast nearby launches separate, averaged over the time span (finite-time Lyapunov exponent)"),
        new UserSysColouring(UserSystemColourBy.Fli, "FLI", "the largest log separation reached (fast Lyapunov indicator): separates chaotic from regular orbits quickly"),
        new UserSysColouring(UserSystemColourBy.Megno, "MEGNO", "levels off near 2 on regular orbits (pale), keeps growing on chaotic ones (amber to brown)"),
        new UserSysColouring(UserSystemColourBy.FtleMax, "FTLE, launch plane", "the fastest separation over every direction in the picture: bright ridges run along the borders between flows"),
        new UserSysColouring(UserSystemColourBy.Lyapunov, "Lyapunov exponent", "one exponent of the spectrum, or their sum: amber where launches part, pale at 0, blue where they close in"),
        new UserSysColouring(UserSystemColourBy.InvariantDrift, "Invariant drift", "how far the declared invariants moved, the worst of them: an integrator trust map"),
        new UserSysColouring(UserSystemColourBy.LagrangianSum, "Path length", "how much ground the orbit covers before and after the launch, within the window: creases mark the borders between kinds of motion (Lagrangian descriptor)"),
        new UserSysColouring(UserSystemColourBy.LagrangianForward, "Path length, after", "the forward part alone: creases along the launches that head for a saddle"),
        new UserSysColouring(UserSystemColourBy.LagrangianBackward, "Path length, before", "the backward part alone: creases along the launches that come from a saddle"),
    };

    public double UserSysShadeByTime
    {
        get => _usShade;
        set { if (!Set(ref _usShade, Clamp(value, 0, 1))) return; _p.UserSysShadeByTime = _usShade; Fire(); }
    }

    public double UserSysChannelScale
    {
        get => _usChannelScale;
        set { if (!Set(ref _usChannelScale, Clamp(value, 0.01, 100))) return; _p.UserSysChannelScale = _usChannelScale; Fire(); }
    }

    // ── Integrator ──────────────────────────────────────────────────────────────────────────────
    private RealSystemMethod _usMethod;

    /// <summary>#2235 — the method in use: the adaptive one, or what the text's <c>method</c> line picks.</summary>
    public string UserSysMethod => _usMethod switch
    {
        RealSystemMethod.Verlet => "Störmer–Verlet, equal steps",
        RealSystemMethod.Symplectic4 => "Symplectic, order 4, equal steps",
        RealSystemMethod.Midpoint => "Implicit midpoint, equal steps",
        _ => "Dormand–Prince 5(4)",
    };

    /// <summary>#2235 — the method adapts its step, so the tolerance and the first step are used.</summary>
    public bool UserSysAdaptive => _usMethod == RealSystemMethod.Adaptive;

    /// <summary>The tolerance presets of the Integrator section (then "Custom").</summary>
    public static IReadOnlyList<string> UserSysTolerancePresets { get; } = new[] { "1e-6", "1e-8", "1e-10", "Custom" };

    /// <summary>The preset the tolerance matches, else "Custom". Picking a preset sets the tolerance.</summary>
    public string UserSysToleranceChoice
    {
        get
        {
            foreach (var t in UserSysTolerancePresets)
                if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && Math.Abs(_usTol - v) <= v * 1e-9) return t;
            return "Custom";
        }
        set
        {
            if (value != null && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v)) UserSysTolerance = v;
            this.RaisePropertyChanged();
        }
    }

    private static string Num(double v) => v.ToString("G6", CultureInfo.InvariantCulture);

    // ── #2486 — one line for a closed section ───────────────────────────────────────────────────

    // As its number field shows it.
    private static string Short(double v) => NumText.TryExact(v, out var m) ? NumText.Short(m, NumKind.Sci) : Num(v);

    /// <summary>The values of a section, for the header of its closed card; a fate comes with its colour.</summary>
    public (string Text, uint? Colour)[] UserSysSummary(string section)
    {
        var parts = new List<(string, uint?)>();
        void Add(string text) => parts.Add((text, null));
        switch (section)
        {
            case "Params":
                foreach (var r in UserSysSliders) Add($"{r.Name} {Short(r.Value)}");
                if (UserSysFrozen.Count > 0) Add($"{UserSysFrozen.Count} fixed");
                if (parts.Count == 0) Add("none in the text");
                break;
            case "Launch":
                Add($"{_usLaunchNames[0]} ↔");
                Add($"{_usLaunchNames[1]} ↕");
                if (UserSysHasThirdLaunch) Add($"{_usLaunchNames[2]} up");
                Add($"t ≤ {Short(UserSysMaxTime)}");
                if (!_usOthers.StartsWith('—')) Add(_usOthers);
                break;
            case "Outcomes":
                foreach (var r in UserSysFates)
                    if (r.Fate >= 0) parts.Add((r.Name, r.Colour));
                if (parts.Count == 0) Add("none in the text");
                break;
            case "Colouring":
                Add(UserSysColourings.FirstOrDefault(c => c.By == _usColourBy)?.Label ?? _usColourBy.ToString());
                if (UserSysPicksAngle && _phAngleState < PhysicsAngleNames.Count) Add(PhysicsAngleNames[_phAngleState]);
                if (PicksLyapunov) Add(PhysicsLyapunovIndex == 0 ? "sum" : PhysicsLyapunovChoices[PhysicsLyapunovIndex].Split(' ')[0]);
                if (PicksLagrangian) Add($"window {Short(PhysicsLagrangianWindow)}");
                Add(UserSysColourIsFate ? $"shade {Short(UserSysShadeByTime)}" : $"scale {Short(UserSysChannelScale)}");
                if (PhysicsShadeFates && UserSysColourIsChannel) Add("hue = fate");
                if (PhysicsSolidBlocks && IsUserSystemBasins) Add("solid blocks");
                break;
            case "Integrator":
                Add(_usMethod switch
                {
                    RealSystemMethod.Verlet => "Verlet", RealSystemMethod.Symplectic4 => "Symplectic 4", RealSystemMethod.Midpoint => "Midpoint", _ => "DP5(4)",
                });
                if (UserSysAdaptive) Add($"tol {Short(UserSysTolerance)}");
                Add($"step ≤ {Short(UserSysMaxStep)}");
                Add($"budget {(UserSysStepBudget < 10_000 ? Short(UserSysStepBudget) : NumText.Scientific(UserSysStepBudget, 3))}");
                break;
        }
        return parts.ToArray();
    }
}

/// <summary>#2257 — one fate of the Outcomes section.</summary>
public sealed class UserSysFateRow : ViewModelBase
{
    private readonly FractalParamsViewModel _owner;
    private uint _colour;
    private bool _custom;
    private string _share = "— %";

    public UserSysFateRow(int fate, string name, string rule, uint colour, bool custom, FractalParamsViewModel owner)
    {
        Fate = fate; Name = name; Rule = rule; _colour = colour; _custom = custom; _owner = owner;
    }

    /// <summary>The fate number (-1: no fate yet).</summary>
    public int Fate { get; }
    public string Name { get; }
    public string Rule { get; }
    /// <summary>The colour (0xAARRGGBB).</summary>
    public uint Colour => _colour;
    public string Hex => UserSystemFatePalette.Hex(_colour);
    /// <summary>True when the colour is the user's, not the default.</summary>
    public bool IsCustom => _custom;
    public string ShareText { get => _share; set => this.RaiseAndSetIfChanged(ref _share, value); }

    /// <summary>Set this fate's colour (null / empty: back to the default).</summary>
    public void SetColour(string? hex) => _owner.SetUserSysFateColour(Fate, hex);

    internal void Refresh(uint colour, bool custom)
    {
        _colour = colour; _custom = custom;
        this.RaisePropertyChanged(nameof(Colour));
        this.RaisePropertyChanged(nameof(Hex));
        this.RaisePropertyChanged(nameof(IsCustom));
    }
}

/// <summary>#2257 — a param past the eighth: fixed at its declared value.</summary>
public sealed record UserSysFrozenParam(string Name, string Value);

/// <summary>#2257 — one colouring of the Colouring section (<see cref="By"/> null: not available yet).</summary>
public sealed record UserSysColouring(UserSystemColourBy By, string Label, string Description)
{
    /// <summary>#2486 — which colours it uses, and what it costs.</summary>
    public string Note => By switch
    {
        UserSystemColourBy.Fate => "Uses the colours under Outcomes.",
        UserSystemColourBy.FinalAngle => "Has its own colours.",
        UserSystemColourBy.Ftle or UserSystemColourBy.Fli or UserSystemColourBy.Megno => "Has its own fixed scale; takes two to four times as long to trace.",
        UserSystemColourBy.FtleMax or UserSystemColourBy.Lyapunov => "Has its own fixed scale; runs on the CPU and takes two to four times as long to trace.",
        _ => "Uses the active colour theme.",
    };
}
