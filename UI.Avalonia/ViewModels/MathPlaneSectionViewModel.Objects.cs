// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// UI.Avalonia/ViewModels/MathPlaneSectionViewModel.Objects.cs
//
// #2087 (Math Studio, boards 32 / 34) — the Objects tab:
//
//   * the object list as rows with a drag grip (reorder replaces Up / Down), an eye
//     (visible), a colour swatch, the name and "kind · value";
//   * the property card: one number box per number (MathPlaneStudioEdit.Fields),
//     with arrow keys and drag-to-scrub on the label; it writes the same scene text;
//   * the expression field for curves and regions: live check with the parser's
//     Did-you-mean (Fix), insert chips, Examples ▾ (the "+ kind" starters), and a
//     kind switch that keeps the text. The text is committed on Enter / leaving the
//     box when it checks out; a draft that does not stays in the box with its message.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Reactive;
using Avalonia.Media;
using FracturingFog.Models;
using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>#2087 — one row of the object list.</summary>
public sealed class MathPlaneObjectRow : ReactiveObject
{
    private string _name = "", _kind = "", _summary = "", _color = "#FFFFFF";
    private bool _visible, _isSelected, _showLabel;

    public int Index { get; set; }
    public string Name { get => _name; set => this.RaiseAndSetIfChanged(ref _name, value); }
    public string Kind { get => _kind; set => this.RaiseAndSetIfChanged(ref _kind, value); }
    /// <summary>"vector · (2, 1.5)".</summary>
    public string Summary { get => _summary; set => this.RaiseAndSetIfChanged(ref _summary, value); }
    /// <summary>#RRGGBB.</summary>
    public string Color
    {
        get => _color;
        set { this.RaiseAndSetIfChanged(ref _color, value); this.RaisePropertyChanged(nameof(SwatchBrush)); }
    }
    public IBrush SwatchBrush => global::Avalonia.Media.Brush.Parse(_color);
    public bool Visible { get => _visible; set { this.RaiseAndSetIfChanged(ref _visible, value); this.RaisePropertyChanged(nameof(EyeGlyph)); } }
    public bool ShowLabel { get => _showLabel; set { this.RaiseAndSetIfChanged(ref _showLabel, value); this.RaisePropertyChanged(nameof(LabelMenuText)); } }
    public bool IsSelected { get => _isSelected; set => this.RaiseAndSetIfChanged(ref _isSelected, value); }
    public string EyeGlyph => _visible ? "◉" : "○";
    public string LabelMenuText => _showLabel ? "Hide label" : "Show label";
}

/// <summary>#2087 — one number box on the property card.</summary>
public sealed class MathPlaneFieldItem : ReactiveObject
{
    private readonly MathPlaneSectionViewModel _owner;
    private double _value;
    internal bool Loading;

    internal MathPlaneFieldItem(MathPlaneSectionViewModel owner, MathPlaneField field, double value, double increment)
    { _owner = owner; Field = field; _value = value; Increment = increment; }

    public MathPlaneField Field { get; }
    public string Label => Field.Label;
    public double Increment { get; internal set; }

    public double Value
    {
        get => _value;
        set
        {
            if (!double.IsFinite(value) || value == _value) return;
            this.RaiseAndSetIfChanged(ref _value, value);
            if (!Loading) _owner.SetField(this, value);
        }
    }

    /// <summary>Drag-to-scrub / arrow keys: move by <paramref name="steps"/> increments.</summary>
    public void Nudge(double steps) => Value = Math.Round((_value + steps * Increment) / Increment * 1e6) / 1e6 * Increment;

    internal void SetSilently(double v)
    {
        if (v == _value) return;
        Loading = true;
        try { Value = v; } finally { Loading = false; }
    }
}

/// <summary>#2087 — a titled group of the property card (TIP, TAIL, VERTEX 2 ...).</summary>
public sealed class MathPlaneFieldGroup
{
    public MathPlaneFieldGroup(string title, string hint) { Title = title; Hint = hint; }
    public string Title { get; }
    public string Hint { get; }
    public bool HasHint => Hint.Length > 0;
    public ObservableCollection<MathPlaneFieldItem> Items { get; } = new();
}

/// <summary>#2087 — a colour the swatch flyout offers.</summary>
public sealed record MathPlaneSwatch(string Hex, IBrush Brush);

/// <summary>#2087 — an insert chip of the expression field.</summary>
public sealed record MathPlaneChip(string Label, string Insert, int CaretBack = 0);

public sealed partial class MathPlaneSectionViewModel
{
    // ── Rows ──

    public ObservableCollection<MathPlaneObjectRow> ObjectRows { get; } = new();

    public ReactiveCommand<MathPlaneObjectRow, Unit> ToggleVisibleCommand { get; private set; } = null!;
    public ReactiveCommand<MathPlaneObjectRow, Unit> ToggleRowLabelCommand { get; private set; } = null!;
    public ReactiveCommand<MathPlaneObjectRow, Unit> DuplicateRowCommand { get; private set; } = null!;
    public ReactiveCommand<MathPlaneObjectRow, Unit> DeleteRowCommand { get; private set; } = null!;
    public ReactiveCommand<MathPlaneObjectRow, Unit> SelectRowCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> AddVertexCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> RemoveVertexCommand { get; private set; } = null!;
    public ReactiveCommand<string, Unit> PickColorCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> CommitExpressionCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> ApplyExpressionFixCommand { get; private set; } = null!;
    public ReactiveCommand<MathPlaneExprExample, Unit> PickExampleCommand { get; private set; } = null!;
    public ReactiveCommand<MathPlaneCurveKind, Unit> SetCurveKindCommand { get; private set; } = null!;

    private void InitObjects()
    {
        ToggleVisibleCommand = ReactiveCommand.Create<MathPlaneObjectRow>(r => ApplyAt(r.Index, o => o with { Visible = !o.Visible }));
        ToggleRowLabelCommand = ReactiveCommand.Create<MathPlaneObjectRow>(r => ApplyAt(r.Index, o => o with { ShowLabel = !o.ShowLabel }));
        DuplicateRowCommand = ReactiveCommand.Create<MathPlaneObjectRow>(r => DuplicateObject(r.Index));
        DeleteRowCommand = ReactiveCommand.Create<MathPlaneObjectRow>(r => { SelectedIndex = r.Index; DeleteSelected(); });
        SelectRowCommand = ReactiveCommand.Create<MathPlaneObjectRow>(r => SelectedIndex = r.Index);
        AddVertexCommand = ReactiveCommand.Create(() => ApplySelected(MathPlaneStudioEdit.AddVertex));
        RemoveVertexCommand = ReactiveCommand.Create(() => ApplySelected(o => MathPlaneStudioEdit.RemoveVertex(o, o.PointCount - 1)));
        PickColorCommand = ReactiveCommand.Create<string>(c => SelectedColor = c);
        CommitExpressionCommand = ReactiveCommand.Create(() => { CommitExpression(); });
        ApplyExpressionFixCommand = ReactiveCommand.Create(ApplyExpressionFix);
        PickExampleCommand = ReactiveCommand.Create<MathPlaneExprExample>(PickExample);
        SetCurveKindCommand = ReactiveCommand.Create<MathPlaneCurveKind>(k => ExprCurveKind = k);
    }

    /// <summary>The colours the swatch offers (the scene's default palette, Okabe–Ito).</summary>
    public IReadOnlyList<MathPlaneSwatch> SwatchColors { get; } = MathPlaneScene.DefaultPalette
        .Select(c => "#" + (c & 0xFFFFFF).ToString("X6", CultureInfo.InvariantCulture))
        .Select(h => new MathPlaneSwatch(h, global::Avalonia.Media.Brush.Parse(h))).ToArray();

    private static string KindWord(MathPlaneObject o) => o.Kind switch
    {
        MathPlaneObjectKind.Curve => o.CurveKind switch
        {
            MathPlaneCurveKind.Explicit => "y = f(x)",
            MathPlaneCurveKind.Parametric => "parametric",
            MathPlaneCurveKind.Polar => "polar",
            MathPlaneCurveKind.Implicit => "F(x, y) = 0",
            _ => "curve",
        },
        _ => o.Kind.ToString().ToLowerInvariant(),
    };

    /// <summary>The row's value part: "(2, 1.5)", "sin(x)", "x^2 + y^2 &lt; 1".</summary>
    public static string RowValue(MathPlaneObject o) => o.Kind switch
    {
        MathPlaneObjectKind.Point => $"({Num(o.Coords[0])}, {Num(o.Coords[1])})",
        MathPlaneObjectKind.Vector => o.HasFrom
            ? $"({Num(o.Coords[0])}, {Num(o.Coords[1])}) from ({Num(o.Coords[2])}, {Num(o.Coords[3])})"
            : $"({Num(o.Coords[0])}, {Num(o.Coords[1])})",
        MathPlaneObjectKind.Segment => $"({Num(o.Coords[0])}, {Num(o.Coords[1])}) → ({Num(o.Coords[2])}, {Num(o.Coords[3])})",
        MathPlaneObjectKind.Polyline => $"{o.PointCount} points",
        MathPlaneObjectKind.Curve or MathPlaneObjectKind.Region => string.Join(", ", o.Expressions),
        MathPlaneObjectKind.Trajectory => MathPlaneSectionViewModel.TrajectoryText(o),
        MathPlaneObjectKind.Cloud => MathPlaneSectionViewModel.CloudText(o),
        MathPlaneObjectKind.Flow => MathPlaneUserSystem.Summary(MathPlaneUserSystem.TextOf(o, 0)),
        _ => "",
    };

    private void FillRow(MathPlaneObjectRow r, MathPlaneObject o, int i)
    {
        r.Index = i;
        r.Name = o.Name;
        r.Kind = KindWord(o);
        r.Summary = KindWord(o) + " · " + RowValue(o);
        r.Color = "#" + (o.Color & 0xFFFFFF).ToString("X6", CultureInfo.InvariantCulture);
        r.Visible = o.Visible;
        r.ShowLabel = o.ShowLabel;
        r.IsSelected = i == _selectedIndex;
    }

    private void RebuildObjectRows()
    {
        var objs = _scene.Objects;
        while (ObjectRows.Count > objs.Count) ObjectRows.RemoveAt(ObjectRows.Count - 1);
        for (int i = 0; i < objs.Count; i++)
        {
            if (i >= ObjectRows.Count) ObjectRows.Add(new MathPlaneObjectRow());
            FillRow(ObjectRows[i], objs[i], i);
        }
    }

    private void UpdateObjectRow(int i)
    {
        if (i >= 0 && i < ObjectRows.Count && i < _scene.Objects.Count) FillRow(ObjectRows[i], _scene.Objects[i], i);
    }

    private void ApplyAt(int index, Func<MathPlaneObject, MathPlaneObject> change)
    {
        if (!_sceneValid || index < 0 || index >= _scene.Objects.Count) return;
        Commit(MathPlaneSceneEdit.Replace(_scene, index, change(_scene.Objects[index])), _selectedIndex >= 0 ? _selectedIndex : null);
    }

    /// <summary>Drag-to-reorder: move object <paramref name="from"/> to place <paramref name="to"/>
    /// (later = drawn on top). The moved object stays selected.</summary>
    public void MoveObject(int from, int to)
    {
        if (!_sceneValid || from < 0 || from >= _scene.Objects.Count) return;
        to = Math.Clamp(to, 0, _scene.Objects.Count - 1);
        if (to == from) return;
        Commit(MathPlaneStudioEdit.Move(_scene, from, to), to);
    }

    public void DuplicateObject(int index)
    {
        if (!_sceneValid || index < 0 || index >= _scene.Objects.Count) return;
        var (s, i) = MathPlaneStudioEdit.Duplicate(_scene, index);
        Commit(s, i);
    }

    // ── Property card ──

    public ObservableCollection<MathPlaneFieldGroup> CardGroups { get; } = new();
    private string _cardShape = "";

    public bool SelectedIsPolyline => HasSelection && _scene.Objects[_selectedIndex].Kind == MathPlaneObjectKind.Polyline;
    public bool CanRemoveVertex => SelectedIsPolyline && _scene.Objects[_selectedIndex].PointCount > 2;

    /// <summary>An explicit or polar curve can limit its domain (a parametric curve always
    /// has one; an implicit curve never).</summary>
    public bool SelectedHasDomainToggle => HasSelection && _scene.Objects[_selectedIndex] is
        { Kind: MathPlaneObjectKind.Curve, CurveKind: MathPlaneCurveKind.Explicit or MathPlaneCurveKind.Polar };

    public bool SelectedDomainOn
    {
        get => HasSelection && _scene.Objects[_selectedIndex].Domain != null;
        set { if (!_loadingSelection && HasSelection && value != SelectedDomainOn) ApplySelected(o => MathPlaneStudioEdit.SetDomain(o, value)); }
    }

    /// <summary>The card's step for arrows and scrubbing: the plane's minor grid step.</summary>
    private double CardIncrement()
        => MathPlaneSceneEdit.MinorStep(FracturingFog.ViewState.ViewCamera.PlaneExtent / Math.Max(1e-300, _view.Zoom));

    private void RefreshCard()
    {
        if (!HasSelection) { CardGroups.Clear(); _cardShape = ""; return; }
        var o = _scene.Objects[_selectedIndex];
        var fields = MathPlaneStudioEdit.Fields(o);
        string shape = o.Kind + "|" + string.Join(",", fields.Select(f => f.Group + "/" + f.Label));
        double inc = CardIncrement();
        if (shape == _cardShape)
        {
            // Same boxes: update the values in place, so a box being typed in keeps its focus.
            int k = 0;
            foreach (var g in CardGroups)
                foreach (var item in g.Items)
                {
                    item.Increment = inc;
                    item.SetSilently(MathPlaneStudioEdit.Get(o, fields[k++]));
                }
            return;
        }
        _cardShape = shape;
        CardGroups.Clear();
        foreach (var grp in fields.GroupBy(f => f.Group))
        {
            var g = new MathPlaneFieldGroup(grp.Key, grp.First().Hint);
            foreach (var f in grp) g.Items.Add(new MathPlaneFieldItem(this, f, MathPlaneStudioEdit.Get(o, f), inc));
            CardGroups.Add(g);
        }
    }

    /// <summary>A number box changed: write it back through the scene text.</summary>
    internal void SetField(MathPlaneFieldItem item, double value)
    {
        if (_loadingSelection || !HasSelection || !_sceneValid) return;
        var candidate = MathPlaneStudioEdit.Set(_scene.Objects[_selectedIndex], item.Field, value);
        var test = MathPlaneSceneEdit.Replace(_scene, _selectedIndex, candidate);
        if (!MathPlaneScene.TryParse(test.Serialize(), out _, out var err))
        {
            EditError = err!.Message;
            return;
        }
        ApplySelected(_ => candidate);
    }

    // ── Expression field ──

    private string _exprDraft = "", _exprDraft2 = "";
    private MathPlaneCurveKind _exprKind;
    private MathPlaneExprCheck _exprCheck = new(true, null), _exprCheck2 = new(true, null);
    private bool _loadingExpr;

    /// <summary>The selection is a curve (not a 3D fractal mesh): the kind switch shows.</summary>
    public bool SelectedIsPlaneCurve => HasSelection && _scene.Objects[_selectedIndex] is
        { Kind: MathPlaneObjectKind.Curve, CurveKind: not MathPlaneCurveKind.Fractal };

    /// <summary>The selection is a curve or a region: the expression field shows.</summary>
    public bool SelectedIsExprObject => HasSelection && _scene.Objects[_selectedIndex] is
        { Kind: MathPlaneObjectKind.Region } or { Kind: MathPlaneObjectKind.Curve, CurveKind: not MathPlaneCurveKind.Fractal };

    /// <summary>The kind the expression box is for (switching keeps the text).</summary>
    public MathPlaneCurveKind ExprCurveKind
    {
        get => _exprKind;
        set
        {
            if (value == _exprKind || value == MathPlaneCurveKind.Fractal) return;
            this.RaiseAndSetIfChanged(ref _exprKind, value);
            if (value == MathPlaneCurveKind.Parametric && string.IsNullOrWhiteSpace(_exprDraft2)) ExprDraft2 = "t";
            RaiseExprLabels();
            CheckDrafts();
            if (!_loadingExpr && ExprOk) CommitExpression();
        }
    }

    // The kind switch's four segments (radio buttons bind one bool each).
    public bool ExprKindExplicit { get => _exprKind == MathPlaneCurveKind.Explicit; set { if (value) ExprCurveKind = MathPlaneCurveKind.Explicit; } }
    public bool ExprKindParametric { get => _exprKind == MathPlaneCurveKind.Parametric; set { if (value) ExprCurveKind = MathPlaneCurveKind.Parametric; } }
    public bool ExprKindPolar { get => _exprKind == MathPlaneCurveKind.Polar; set { if (value) ExprCurveKind = MathPlaneCurveKind.Polar; } }
    public bool ExprKindImplicit { get => _exprKind == MathPlaneCurveKind.Implicit; set { if (value) ExprCurveKind = MathPlaneCurveKind.Implicit; } }

    public IReadOnlyList<MathPlaneCurveKind> ExprCurveKinds { get; } = new[]
    {
        MathPlaneCurveKind.Explicit, MathPlaneCurveKind.Parametric, MathPlaneCurveKind.Polar, MathPlaneCurveKind.Implicit,
    };

    private MathPlaneObjectKind ExprObjectKind => HasSelection ? _scene.Objects[_selectedIndex].Kind : MathPlaneObjectKind.Curve;

    /// <summary>"y =", "x(t) =", "r(θ) =", "0 =", or "where" for a region.</summary>
    public string ExprLabel => ExprObjectKind == MathPlaneObjectKind.Region ? "where" : _exprKind switch
    {
        MathPlaneCurveKind.Parametric => "x(t) =",
        MathPlaneCurveKind.Polar => "r(θ) =",
        MathPlaneCurveKind.Implicit => "0 =",
        _ => "y =",
    };

    public bool ExprIsParametric => SelectedIsPlaneCurve && _exprKind == MathPlaneCurveKind.Parametric;

    /// <summary>The expression as typed (checked live, committed on Enter / leaving the box).</summary>
    public string ExprDraft
    {
        get => _exprDraft;
        set { this.RaiseAndSetIfChanged(ref _exprDraft, value ?? ""); if (!_loadingExpr) CheckDrafts(); }
    }

    /// <summary>A parametric curve's y(t), as typed.</summary>
    public string ExprDraft2
    {
        get => _exprDraft2;
        set { this.RaiseAndSetIfChanged(ref _exprDraft2, value ?? ""); if (!_loadingExpr) CheckDrafts(); }
    }

    public bool ExprOk => _exprCheck.Ok && (!ExprIsParametric || _exprCheck2.Ok);
    /// <summary>The first failing box's message, or null.</summary>
    public string? ExprMessage => !_exprCheck.Ok ? _exprCheck.Message : ExprIsParametric && !_exprCheck2.Ok ? "y(t): " + _exprCheck2.Message : null;
    public bool HasExprFix => ExprFixText != null;
    /// <summary>"Fix: sin" when the parser has a Did-you-mean.</summary>
    public string? ExprFixText
    {
        get
        {
            var c = !_exprCheck.Ok ? _exprCheck : ExprIsParametric && !_exprCheck2.Ok ? _exprCheck2 : null;
            return c?.Fix is { } f && c.Length > 0 ? "Fix: " + f : null;
        }
    }

    /// <summary>The draft differs from the stored expression (not yet committed).</summary>
    public bool ExprPending
    {
        get
        {
            if (!HasSelection) return false;
            var o = _scene.Objects[_selectedIndex];
            var e = o.Expressions;
            return (SelectedIsPlaneCurve && o.CurveKind != _exprKind)
                   || (e.Count > 0 ? e[0] : "") != _exprDraft
                   || (ExprIsParametric && (e.Count > 1 ? e[1] : "") != _exprDraft2);
        }
    }

    /// <summary>The insert chips: the kind's variable(s), then operators, functions, constants.</summary>
    public IReadOnlyList<MathPlaneChip> ExprChips
    {
        get
        {
            var vars = MathPlaneStudioEdit.AllowedVariables(ExprObjectKind, _exprKind);
            var list = vars.Select(v => new MathPlaneChip(v, v)).ToList();
            list.Add(new MathPlaneChip("^", "^"));
            foreach (var f in new[] { "sqrt", "sin", "cos", "exp", "log", "abs" }) list.Add(new MathPlaneChip(f, f + "()", 1));
            list.Add(new MathPlaneChip("pi", "pi"));
            list.Add(new MathPlaneChip("e", "e"));
            return list;
        }
    }

    /// <summary>Examples ▾: the "+ kind" starters for this object (curves for a curve, the
    /// region starter for a region).</summary>
    public IReadOnlyList<MathPlaneExprExample> ExprExamples
        => MathPlaneStudioEdit.Examples.Where(x => x.Kind == ExprObjectKind).ToList();

    private void LoadExprDraft()
    {
        _loadingExpr = true;
        try
        {
            if (HasSelection && _scene.Objects[_selectedIndex] is { Kind: MathPlaneObjectKind.Curve or MathPlaneObjectKind.Region } o)
            {
                ExprCurveKind = o.Kind == MathPlaneObjectKind.Region ? MathPlaneCurveKind.Explicit : o.CurveKind;
                _exprKind = o.Kind == MathPlaneObjectKind.Region ? MathPlaneCurveKind.Explicit : o.CurveKind;
                ExprDraft = o.Expressions.Count > 0 ? o.Expressions[0] : "";
                ExprDraft2 = o.Expressions.Count > 1 ? o.Expressions[1] : "";
            }
            else { ExprDraft = ""; ExprDraft2 = ""; }
        }
        finally { _loadingExpr = false; }
        this.RaisePropertyChanged(nameof(ExprCurveKind));
        RaiseExprLabels();
        CheckDrafts();
    }

    private void RaiseExprLabels()
    {
        this.RaisePropertyChanged(nameof(ExprKindExplicit));
        this.RaisePropertyChanged(nameof(ExprKindParametric));
        this.RaisePropertyChanged(nameof(ExprKindPolar));
        this.RaisePropertyChanged(nameof(ExprKindImplicit));
        this.RaisePropertyChanged(nameof(SelectedIsExprObject));
        this.RaisePropertyChanged(nameof(ExprLabel));
        this.RaisePropertyChanged(nameof(ExprIsParametric));
        this.RaisePropertyChanged(nameof(ExprChips));
        this.RaisePropertyChanged(nameof(ExprExamples));
        this.RaisePropertyChanged(nameof(SelectedIsPlaneCurve));
    }

    private void CheckDrafts()
    {
        var k = ExprObjectKind;
        _exprCheck = MathPlaneStudioEdit.CheckExpression(_exprDraft, k, _exprKind);
        _exprCheck2 = ExprIsParametric ? MathPlaneStudioEdit.CheckExpression(_exprDraft2, k, _exprKind) : new(true, null);
        this.RaisePropertyChanged(nameof(ExprOk));
        this.RaisePropertyChanged(nameof(ExprMessage));
        this.RaisePropertyChanged(nameof(ExprFixText));
        this.RaisePropertyChanged(nameof(HasExprFix));
        this.RaisePropertyChanged(nameof(ExprPending));
    }

    /// <summary>Write the draft (kind and text) to the scene when it checks out. False
    /// (and the draft kept, with its message) otherwise.</summary>
    public bool CommitExpression()
    {
        if (!HasSelection || !_sceneValid) return false;
        var o = _scene.Objects[_selectedIndex];
        if (o.Kind is not (MathPlaneObjectKind.Curve or MathPlaneObjectKind.Region)) return false;
        CheckDrafts();
        if (!ExprOk || !ExprPending) return false;
        var candidate = o.Kind == MathPlaneObjectKind.Curve ? MathPlaneStudioEdit.SetCurveKind(o, _exprKind) : o;
        candidate = candidate with
        {
            Sources = ExprIsParametric ? new[] { _exprDraft.Trim(), _exprDraft2.Trim() } : new[] { _exprDraft.Trim() },
        };
        var test = MathPlaneSceneEdit.Replace(_scene, _selectedIndex, candidate);
        if (!MathPlaneScene.TryParse(test.Serialize(), out _, out var err)) { EditError = err!.Message; return false; }
        ApplySelected(_ => candidate);
        return true;
    }

    private void ApplyExpressionFix()
    {
        if (!_exprCheck.Ok)
        {
            if (MathPlaneStudioEdit.ApplyFix(_exprDraft, _exprCheck) is { } f) ExprDraft = f;
        }
        else if (ExprIsParametric && !_exprCheck2.Ok && MathPlaneStudioEdit.ApplyFix(_exprDraft2, _exprCheck2) is { } f2)
            ExprDraft2 = f2;
        CommitExpression();
    }

    private void PickExample(MathPlaneExprExample x)
    {
        if (!HasSelection || x.Kind != ExprObjectKind) return;
        _loadingExpr = true;
        try
        {
            if (x.Kind == MathPlaneObjectKind.Curve) { _exprKind = x.CurveKind; this.RaisePropertyChanged(nameof(ExprCurveKind)); }
            ExprDraft = x.Sources.Count > 0 ? x.Sources[0] : "";
            ExprDraft2 = x.Sources.Count > 1 ? x.Sources[1] : "";
        }
        finally { _loadingExpr = false; }
        RaiseExprLabels();
        CheckDrafts();
        CommitExpression();
    }

    // ── Selection changed ──

    private void SelectionChangedForStudio()
    {
        foreach (var r in ObjectRows) r.IsSelected = r.Index == _selectedIndex;
        RefreshCard();
        LoadExprDraft();
        this.RaisePropertyChanged(nameof(SelectedIsPolyline));
        this.RaisePropertyChanged(nameof(CanRemoveVertex));
        this.RaisePropertyChanged(nameof(SelectedHasDomainToggle));
        this.RaisePropertyChanged(nameof(SelectedDomainOn));
        this.RaisePropertyChanged(nameof(SelectedSwatch));
    }

    /// <summary>The selected object's colour for the swatch.</summary>
    public IBrush SelectedSwatch => global::Avalonia.Media.Brush.Parse(HasSelection
        ? "#" + (_scene.Objects[_selectedIndex].Color & 0xFFFFFF).ToString("X6", CultureInfo.InvariantCulture) : "#000000");
}
