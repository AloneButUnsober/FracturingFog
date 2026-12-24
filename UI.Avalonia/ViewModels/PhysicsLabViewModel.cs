// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// PhysicsLabViewModel.cs (#2256, Physics Lab P5b — P5 #2164, epic #2159)
//
// The Physics Lab window: the system text in a code editor (the "system" grammar), validated 1200 ms
// after typing stops (as the equation editors), and applied to the live render with Apply
// (Ctrl+Enter) or on every good validation with Auto-apply. A text with errors never reaches the
// render: the last good system stays, with a yellow banner, and the Problems strip lists the error
// with its line and column and, where the parser has one, a did-you-mean that Apply fix (Ctrl+.)
// puts in. Header: the system picker (examples and saved systems, P5a #2255), Save, Save as and
// Revert. The Symbols panel (RealSystemSymbols) shows the names, the fates, the equations FF
// integrates and the Jacobian on demand. Designs: Docs/Design/Physics-Lab/ boards 39-41 and 46.
//
// The Lab edits the same FractalParameters as the render and the Params form: Apply writes
// UserSysText (slots whose param name changed reset to the declared value, as the form does), and
// the host re-renders and refreshes the form. Everything it changes is a UserSys* key, so the
// Command builder and --batch reproduce it with no Lab-only state.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reactive;
using System.Reactive.Linq;

using FracturingFog.Models;

using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>#2256 — one entry of the Problems strip.</summary>
public sealed record PhysicsLabProblem(int Line, int Column, string Message, string? Suggestion, int Start, int Length)
{
    public string Where => Line > 0 ? $"{Line}:{Column}" : "";
    public bool HasFix => Suggestion != null;
}

/// <summary>#2256 — one Jacobian cell for the grid.</summary>
public sealed record PhysicsLabJacobianCell(int Row, int Column, string Text, bool IsZero)
{
    public double Opacity => IsZero ? 0.35 : 1.0;
}

public sealed class PhysicsLabViewModel : ViewModelBase
{
    /// <summary>Validation waits this long after the last keystroke (as the equation editors).</summary>
    public const int DebounceMs = 1200;

    /// <summary>"Write your own": the six-line template of board 46.</summary>
    public const string Template =
        "// A damped oscillator: what changes, and how it changes\n" +
        "state x v\n" +
        "param k = 1 [0, 4]      // spring\n" +
        "x' = v\n" +
        "v' = -k*x - 0.1*v\n" +
        "attractor rest at 0 0 radius 0.05";

    private readonly Func<FractalParameters> _params;
    private FractalParameters _p => _params();
    private bool _pendingOpen;
    private readonly System.Reactive.Disposables.SerialDisposable _debounce = new();
    private string _text;
    private string _appliedText;
    private DateTime? _appliedAt;
    private bool _autoApply;
    private bool _checking;
    private RealSystem? _system;
    private RealSystemSymbols? _symbols;
    private bool _showJacobian;
    private string _saveName = "", _status = "";
    private UserSysPickItem? _picked;
    private bool _pickSilent;
    // #2310 — an open is running (RequestOpen → the host's OpenUserSystem → the reload); a selection
    // written meanwhile is an echo of the layout or the list changing, not the user's pick.
    private bool _opening, _echoDuringOpen;
    // #2310 — the IsStart last raised: the view rebuilds its whole layout on IsStart, so it is raised
    // only when the value changes (each open used to re-parent the picker under the picker's own commit).
    private bool? _raisedIsStart;

    public PhysicsLabViewModel(FractalParameters p, Func<FractalType>? currentType = null)
        : this(() => p, currentType)
    {
        ArgumentNullException.ThrowIfNull(p);
    }

    /// <param name="parameters">The live parameters (a function: a region jump may replace the object).</param>
    /// <param name="currentType">The live fractal type.</param>
    public PhysicsLabViewModel(Func<FractalParameters> parameters, Func<FractalType>? currentType = null)
    {
        _params = parameters ?? throw new ArgumentNullException(nameof(parameters));
        CurrentType = currentType ?? (() => FractalType.UserSystemBasins);
        _text = _appliedText = _p.UserSysText ?? "";
        ApplyCommand = ReactiveCommand.Create(() => { Apply(); });
        ApplyFixCommand = ReactiveCommand.Create(() => { ApplyFix(); });
        RevertCommand = ReactiveCommand.Create(Revert);
        SaveCommand = ReactiveCommand.Create(() => { Save(); });
        SaveAsCommand = ReactiveCommand.Create(() => { SaveAs(); });
        TryExampleCommand = ReactiveCommand.Create(TryExample);
        WriteOwnCommand = ReactiveCommand.Create(WriteOwn);
        ConvertCommand = ReactiveCommand.Create(() => ConvertRequested?.Invoke());
        Validate();
        RefreshSystems();
    }

    // ── Host hooks ──────────────────────────────────────────────────────────

    /// <summary>The live fractal type (the Start view shows when it is not a User System type).</summary>
    public Func<FractalType> CurrentType { get; }

    /// <summary>Raised after Apply wrote the text into the live parameters: re-render and refresh the
    /// Params form.</summary>
    public event Action? Applied;

    /// <summary>Raised with a system's name when one is picked (examples open their preset, saved
    /// systems their settings and view): the host opens it through the shell, then calls
    /// <see cref="ReloadFromParams"/>.</summary>
    public event Action<string>? OpenSystemRequested;

    /// <summary>"Write your own" on the Start view: switch the live type to User System (the host
    /// keeps or snaps the view), after this VM put the template in the parameters.</summary>
    public event Action? UseUserSystemRequested;

    /// <summary>"Convert a formula you already have": the host converts the live User Potential /
    /// User Hamiltonian (the Params form's "Open as user system", #2161).</summary>
    public event Action? ConvertRequested;

    /// <summary>The live view (centre and zoom) stored with a saved system.</summary>
    public Func<(double CenterX, double CenterY, double Zoom)>? ViewProvider { get; set; }

    // ── The text and its state ──────────────────────────────────────────────

    /// <summary>The editor text. Typing schedules validation (and, with Auto-apply, Apply).</summary>
    public string Text
    {
        get => _text;
        set
        {
            string v = value ?? "";
            if (v == _text) return;
            this.RaiseAndSetIfChanged(ref _text, v);
            Checking = true;
            _debounce.Disposable = Observable.Timer(TimeSpan.FromMilliseconds(DebounceMs))
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .Subscribe(_ => Validate());
            RaiseDirty();
        }
    }

    /// <summary>The text the render shows (the last applied good system).</summary>
    public string AppliedText => _appliedText;

    /// <summary>The editor text differs from what the render shows.</summary>
    public bool IsDirty => UserSystemEntry.Normalise(_text) != UserSystemEntry.Normalise(_appliedText);

    /// <summary>Grey "checking…" while the debounce runs.</summary>
    public bool Checking { get => _checking; private set => this.RaiseAndSetIfChanged(ref _checking, value); }

    public bool AutoApply
    {
        get => _autoApply;
        set { this.RaiseAndSetIfChanged(ref _autoApply, value); if (value && IsValid && IsDirty) Apply(); }
    }

    public ObservableCollection<PhysicsLabProblem> Problems { get; } = new();
    public bool IsValid => _system != null;
    public bool HasProblems => Problems.Count > 0;
    public bool CanApply => IsValid;

    /// <summary>Why Apply is off (its tooltip), or the shortcut.</summary>
    public string ApplyTip => IsValid ? "Apply the system to the render (Ctrl+Enter)." : "Fix the problems first: " + (Problems.FirstOrDefault()?.Message ?? "");

    /// <summary>The footer: "✓ Compiled · 0 problems · 4 state · …", or the problem count.</summary>
    public string StatusLine => Checking ? "checking…"
        : _system == null ? $"⚠ {Problems.Count} problem{(Problems.Count == 1 ? "" : "s")}: the render keeps the last good system"
        : $"✓ Compiled · 0 problems · {_system.State.Count} state · {_system.Params.Count} params · {_system.LetNames.Count} lets · {_symbols!.Fates.Count} fates · nodes {_symbols.RateNodes}";

    /// <summary>The yellow banner while the editor holds a text the render does not show.</summary>
    public string LastGoodBanner => !IsDirty ? ""
        : _system == null ? $"⚠ Showing the last good system{AppliedAtText}. Fix {(Problems.FirstOrDefault() is { Line: > 0 } pr ? "line " + pr.Line : "the text")} to update."
        : _autoApply ? "" : "Edited: Apply (Ctrl+Enter) to render it.";

    public bool HasBanner => LastGoodBanner.Length > 0;
    /// <summary>Yellow for a broken text (a warning); grey for "edited, not applied".</summary>
    public bool BannerIsWarning => IsDirty && _system == null;

    private string AppliedAtText => _appliedAt is { } at ? $" (applied at {at.ToLocalTime():HH:mm:ss})" : "";

    /// <summary>Parse the editor text: refill the Problems strip and the Symbols panel; with
    /// Auto-apply on, a good text is applied. Called by the debounce; public for tests and the
    /// host (e.g. before Save).</summary>
    public void Validate()
    {
        _debounce.Disposable = null;
        Checking = false;
        Problems.Clear();
        if (RealSystem.TryParse(_text, out var sys, out var err) && RealSystemBudget.Of(sys!) is { Over: true } budget)
        {
            // #2258 — past the node budget of #2160: the render would refuse it, so it never reaches the
            // render; the problem says which part is too large.
            _system = null;
            Problems.Add(new PhysicsLabProblem(0, 0,
                $"Too large to compile: past the node budget of {budget.Limit:N0} distinct operations per part. "
                + "Name repeated parts with let, or split the work." + Environment.NewLine + budget.Describe(), null, 0, 0));
        }
        else if (sys != null)
        {
            _system = sys;
            _symbols = new RealSystemSymbols(sys!);
        }
        else
        {
            _system = null;
            string msg = err ?? "The system text does not parse.";
            int line = 0, col = 0, start = 0, len = 0;
            if (EquationErrorSpan.TryLocate(_text, msg, out start, out len))
            {
                var m = System.Text.RegularExpressions.Regex.Match(msg, @"\bline\s+(\d+)");
                line = m.Success ? int.Parse(m.Groups[1].Value) : 1;
                var c = System.Text.RegularExpressions.Regex.Match(msg, @"\bcol\s+(\d+)");
                col = c.Success ? int.Parse(c.Groups[1].Value) : 1;
            }
            Problems.Add(new PhysicsLabProblem(line, col, msg, EquationErrorSpan.DidYouMean(msg), start, len));
        }
        RaiseSymbols();
        RaiseDirty();
        if (_autoApply && IsValid && IsDirty) Apply();
    }

    /// <summary>Write the editor text into the live parameters, if it parses; else keep the last good
    /// system. True when applied.</summary>
    public bool Apply()
    {
        if (_debounce.Disposable != null) Validate();
        if (_system == null) { RaiseDirty(); return false; }
        bool hadOld = RealSystem.TryReadParams(_p.UserSysText, out var before, out _);
        _p.UserSysText = _text;
        if (RealSystem.TryReadParams(_text, out var after, out _))
            _p.ResetUserSysSlots(k => !hadOld || NameAt(before, k) != NameAt(after, k));
        _appliedText = _text;
        _appliedAt = DateTime.UtcNow;
        RaiseDirty();
        SyncPicked();
        Applied?.Invoke();
        return true;
    }

    private static string? NameAt(IReadOnlyList<RealSystemParam> ps, int k) => k < ps.Count ? ps[k].Name : null;

    /// <summary>Put the first problem's did-you-mean in place of the name it points at.</summary>
    public bool ApplyFix()
    {
        var pr = Problems.FirstOrDefault(x => x.HasFix);
        if (pr == null || pr.Length <= 0 || pr.Start + pr.Length > _text.Length) return false;
        _text = _text.Substring(0, pr.Start) + pr.Suggestion + _text.Substring(pr.Start + pr.Length);
        this.RaisePropertyChanged(nameof(Text));
        Validate();
        return true;
    }

    /// <summary>Back to the text the render shows.</summary>
    public void Revert()
    {
        _text = _appliedText;
        this.RaisePropertyChanged(nameof(Text));
        Validate();
    }

    /// <summary>Re-read the live parameters (after the host opened a system, or the Params form
    /// changed the text). The editor's unapplied edits are replaced.</summary>
    public void ReloadFromParams()
    {
        _text = _appliedText = _p.UserSysText ?? "";
        _appliedAt = DateTime.UtcNow;
        this.RaisePropertyChanged(nameof(Text));
        Validate();
        RefreshSystems();
        RaiseIsStart();
    }

    /// <summary>Open a system by name (picker, Examples, Start view): the next
    /// <see cref="SyncFromParams"/> replaces the editor text even when it has unapplied edits.</summary>
    public void RequestOpen(string name)
    {
        if (_opening) { _echoDuringOpen = true; return; }   // #2310 — no open inside an open
        _pendingOpen = true;
        _opening = true;
        try { OpenSystemRequested?.Invoke(name); }
        finally { _opening = false; }
        // An echo during the open may have moved Picked off the system the render now shows.
        if (_echoDuringOpen) { _echoDuringOpen = false; SyncPicked(); }
    }

    /// <summary>Follow the live parameters: after a system was opened (always), or when the render's
    /// text changed elsewhere (the Params form, a region jump) and the editor has no unapplied edits.
    /// Also refreshes the Start view for the live type.</summary>
    public void SyncFromParams()
    {
        FollowLiveText();
        _pendingOpen = false;
        TypeChanged();
    }

    private void FollowLiveText()
    {
        string live = _p.UserSysText ?? "";
        bool changed = UserSystemEntry.Normalise(live) != UserSystemEntry.Normalise(_appliedText);
        if (_pendingOpen || (changed && !IsDirty)) ReloadFromParams();
        else if (changed) { _appliedText = live; RaiseDirty(); }
    }

    // ── #2257 — the inspector sections (shared with the User System Params form) ───────────────

    private FractalParamsViewModel? _sections;
    private Action? _sectionsDetach;
    private FractalType _sectionsType;

    /// <summary>#2258 — the live view's badges and slow-render / node-budget states (the header shows them).</summary>
    public UserSystemBadgesViewModel? Badges { get; init; }

    /// <summary>Set by the host: a Params view model over the live view, and its detach (null: none).</summary>
    public Func<(FractalParamsViewModel Vm, Action Detach)?>? SectionsFactory { get; set; }

    /// <summary>The inspector sections' view model (null on the Start view or before the host set the factory).</summary>
    public FractalParamsViewModel? Sections => _sections;

    /// <summary>Follow the live type and settings: build the sections for a User System type (again when
    /// the type changed), re-read them otherwise, drop them on the Start view.</summary>
    public void RefreshSections()
    {
        var t = CurrentType();
        if (t is not (FractalType.UserSystemBasins or FractalType.UserSystemVolume)) { DropSections(); return; }
        if (_sections != null && _sectionsType == t) { _sections.ReloadUserSystem(); return; }
        DropSections();
        if (SectionsFactory?.Invoke() is not { } made) return;
        _sections = made.Vm;
        _sectionsDetach = made.Detach;
        _sectionsType = t;
        _sections.ParamChanged += OnSectionsChanged;
        this.RaisePropertyChanged(nameof(Sections));
    }

    /// <summary>Release the inspector sections (the Lab was hidden): their params view model stops
    /// following frames; showing the Lab again builds them anew.</summary>
    public void DropSections()
    {
        if (_sections == null) return;
        _sections.ParamChanged -= OnSectionsChanged;
        _sectionsDetach?.Invoke();
        _sections = null;
        _sectionsDetach = null;
        this.RaisePropertyChanged(nameof(Sections));
    }

    // A section changed a setting: a launch-axis pick rewrites the text, which the editor follows
    // (unless it has unapplied edits). The sections themselves are not rebuilt (a slider keeps its drag).
    private void OnSectionsChanged() => FollowLiveText();

    private void RaiseDirty()
    {
        foreach (var n in new[] { nameof(IsDirty), nameof(AppliedText), nameof(StatusLine), nameof(LastGoodBanner), nameof(HasBanner),
                                  nameof(BannerIsWarning), nameof(IsValid), nameof(CanApply), nameof(ApplyTip), nameof(HasProblems) })
            this.RaisePropertyChanged(n);
    }

    // ── Header: systems, Save, Save as ──────────────────────────────────────

    /// <summary>Built-in examples (by group) and saved systems.</summary>
    public ObservableCollection<UserSysPickItem> Systems { get; } = new();

    /// <summary>The examples only (the Examples menu and the Start view).</summary>
    public IEnumerable<UserSysPickItem> Examples => Systems.Where(s => s.IsBuiltIn);

    public UserSysPickItem? Picked
    {
        get => _picked;
        set
        {
            // #2310 — compare as RaiseAndSetIfChanged does (UserSysPickItem is a record). It never replaces
            // an equal item, so _picked keeps the instance first clicked while RefreshSystems rebuilds the
            // list on every open. With a reference check the picker's write-back of the rebuilt list's
            // (equal) instance passed, was not stored, and opened the system again; that open rebuilt the
            // layout around the picker, which wrote back again, 300 levels deep: a stack overflow.
            if (Equals(_picked, value)) return;
            this.RaiseAndSetIfChanged(ref _picked, value);
            this.RaisePropertyChanged(nameof(PickedLabel));
            if (!_pickSilent && value != null) RequestOpen(value.Name);
        }
    }

    /// <summary>The header's system name: the picked one, with "(edited)" when the editor differs.</summary>
    public string PickedLabel => _picked == null ? "Unsaved system" : _picked.Name + (_picked.IsBuiltIn ? " (example)" : "");

    public string SaveName { get => _saveName; set => this.RaiseAndSetIfChanged(ref _saveName, value ?? ""); }
    public string Status { get => _status; private set => this.RaiseAndSetIfChanged(ref _status, value); }

    public void RefreshSystems()
    {
        _pickSilent = true;
        try
        {
            Systems.Clear();
            foreach (var e in UserSystemStore.Instance.All)
                Systems.Add(new UserSysPickItem(e.Name, e.Group, UserSystemStore.IsBuiltInName(e.Name), e.Note));
        }
        finally { _pickSilent = false; }
        this.RaisePropertyChanged(nameof(Examples));
        SyncPicked();
    }

    private void SyncPicked()
    {
        var match = UserSystemStore.Instance.FindBySource(_appliedText);
        _pickSilent = true;
        try { Picked = match == null ? null : Systems.FirstOrDefault(i => i.Name.Equals(match.Name, StringComparison.OrdinalIgnoreCase)); }
        finally { _pickSilent = false; }
        if (match != null)
            SaveName = UserSystemStore.IsBuiltInName(match.Name)
                ? FracturingFog.Abstractions.Assets.AssetNames.CopyName(match.Name, UserSystemStore.Instance.All.Select(e => e.Name))
                : match.Name;
        else if (_saveName.Length == 0 || UserSystemStore.IsBuiltInName(_saveName))
            SaveName = "My system";
    }

    /// <summary>Save: over the picked saved system; for an example or an unsaved text, as
    /// <see cref="SaveName"/> (Save as). The editor text is applied first.</summary>
    public UserSystemEntry? Save()
    {
        if (_picked is { IsBuiltIn: false } saved && UserSystemStore.Instance.GetSaved(saved.Name) != null)
            return SaveUnder(saved.Name);
        return SaveAs();
    }

    /// <summary>Save as <see cref="SaveName"/> (an example's name is refused).</summary>
    public UserSystemEntry? SaveAs() => SaveUnder(_saveName.Trim());

    private UserSystemEntry? SaveUnder(string name)
    {
        if (UserSystemStore.NameProblem(name) is { } problem) { Status = problem; return null; }
        if (IsDirty && !Apply()) { Status = "Fix the problems first; nothing was saved."; return null; }
        var view = ViewProvider?.Invoke();
        var from = UserSystemStore.Instance.FindBySource(_appliedText);
        var type = CurrentType() is FractalType.UserSystemVolume ? FractalType.UserSystemVolume : FractalType.UserSystemBasins;
        var e = UserSystemEntry.Capture(name, type, _p, view?.CenterX, view?.CenterY, view?.Zoom);
        e.CopiedFrom = from != null && UserSystemStore.IsBuiltInName(from.Name) ? from.Name : UserSystemStore.Instance.GetSaved(name)?.CopiedFrom;
        bool replaced = UserSystemStore.Instance.GetSaved(name) != null;
        var stored = UserSystemStore.Instance.SaveSystem(e);
        if (stored == null) { Status = "Not saved."; return null; }
        Status = replaced ? $"Saved over “{stored.Name}”." : $"Saved as “{stored.Name}” (Library › Systems).";
        RefreshSystems();
        return stored;
    }

    // ── Start view (board 46) ───────────────────────────────────────────────

    /// <summary>The live type is not a User System type: show the Start view.</summary>
    public bool IsStart => CurrentType() is not (FractalType.UserSystemBasins or FractalType.UserSystemVolume);
    public bool CanConvert => CurrentType() is FractalType.UserPotentialBasins or FractalType.UserHamiltonianBasins;

    /// <summary>Call when the live type changed.</summary>
    public void TypeChanged()
    {
        RaiseIsStart();
        this.RaisePropertyChanged(nameof(CanConvert));
        RefreshSections();   // #2257
    }

    /// <summary>#2310 — raise <see cref="IsStart"/> when it changed since it was last raised.</summary>
    private void RaiseIsStart()
    {
        bool now = IsStart;
        if (_raisedIsStart == now) return;
        _raisedIsStart = now;
        this.RaisePropertyChanged(nameof(IsStart));
    }

    private void TryExample()
    {
        var first = Examples.FirstOrDefault();
        if (first != null) RequestOpen(first.Name);
    }

    private void WriteOwn()
    {
        _p.UserSysText = Template;
        _p.ResetUserSysSlots();
        ReloadFromParams();
        UseUserSystemRequested?.Invoke();
    }

    // ── Symbols ─────────────────────────────────────────────────────────────

    public RealSystemSymbols? Symbols => _symbols;
    public bool HasSymbols => _symbols != null;
    public string SymState => _symbols?.StateLine ?? "";
    public string SymParams => _symbols?.ParamsLine ?? "";
    public string SymLets => _symbols?.LetsLine ?? "";
    public string SymFates => _symbols?.FatesLine ?? "";
    public string SymMonitors => _symbols?.MonitorsLine ?? "";
    /// <summary>#2234 — the declared invariants, and whether the equations keep them.</summary>
    public string SymInvariants => _symbols?.InvariantsLine ?? "";
    public string SymKind => _symbols?.KindLine ?? "";
    public IReadOnlyList<RealSystemEquation> Equations => _symbols?.Equations ?? Array.Empty<RealSystemEquation>();
    public string? EnergyText => _symbols?.EnergyText;

    /// <summary>"Show Jacobian" (computed on demand: derivatives of every equation).</summary>
    public bool ShowJacobian
    {
        get => _showJacobian;
        set { this.RaiseAndSetIfChanged(ref _showJacobian, value); RaiseJacobian(); }
    }

    /// <summary>The Jacobian cells row by row (rows = equations, columns = state variables), up to
    /// 16 × 16; empty unless <see cref="ShowJacobian"/>.</summary>
    public IReadOnlyList<PhysicsLabJacobianCell> JacobianCells => !_showJacobian || _symbols == null
        ? Array.Empty<PhysicsLabJacobianCell>()
        : _symbols.Jacobian().Select(c => new PhysicsLabJacobianCell(c.Row, c.Column, c.Text, c.IsZero)).ToList();

    /// <summary>The non-zero cells as "∂vx'/∂x = …" lines (the sparse list).</summary>
    public IReadOnlyList<string> JacobianSparse => !_showJacobian || _symbols == null
        ? Array.Empty<string>()
        : _symbols.Jacobian().Where(c => !c.IsZero)
                  .Select(c => $"∂{_symbols.System.State[c.Row]}{(_symbols.System.IsMap ? "→" : "'")}/∂{_symbols.System.State[c.Column]} = {c.Text}").ToList();

    public int JacobianSize => _symbols == null ? 0 : Math.Min(16, _symbols.System.State.Count);
    public string JacobianSummary => _symbols == null ? "" :
        $"{JacobianSize} × {JacobianSize} · {(_showJacobian ? _symbols.Jacobian().Count(c => !c.IsZero) + " non-zero" : "computed on demand")}";
    public IReadOnlyList<string> JacobianColumns => _symbols?.System.State.Take(16).ToList() ?? (IReadOnlyList<string>)Array.Empty<string>();

    private void RaiseSymbols()
    {
        foreach (var n in new[] { nameof(Symbols), nameof(HasSymbols), nameof(SymState), nameof(SymParams), nameof(SymLets), nameof(SymFates),
                                  nameof(SymMonitors), nameof(SymInvariants), nameof(SymKind), nameof(Equations), nameof(EnergyText) })
            this.RaisePropertyChanged(n);
        RaiseJacobian();
    }

    private void RaiseJacobian()
    {
        foreach (var n in new[] { nameof(JacobianCells), nameof(JacobianSparse), nameof(JacobianSize), nameof(JacobianSummary), nameof(JacobianColumns) })
            this.RaisePropertyChanged(n);
    }

    // ── Commands ────────────────────────────────────────────────────────────

    public ReactiveCommand<Unit, Unit> ApplyCommand { get; }
    public ReactiveCommand<Unit, Unit> ApplyFixCommand { get; }
    public ReactiveCommand<Unit, Unit> RevertCommand { get; }
    public ReactiveCommand<Unit, Unit> SaveCommand { get; }
    public ReactiveCommand<Unit, Unit> SaveAsCommand { get; }
    public ReactiveCommand<Unit, Unit> TryExampleCommand { get; }
    public ReactiveCommand<Unit, Unit> WriteOwnCommand { get; }
    public ReactiveCommand<Unit, Unit> ConvertCommand { get; }
}
