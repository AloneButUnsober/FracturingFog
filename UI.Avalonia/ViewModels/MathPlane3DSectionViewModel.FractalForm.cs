// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// UI.Avalonia/ViewModels/MathPlane3DSectionViewModel.FractalForm.cs
//
// #2088 — a fractal object's (or orbit's) settings through its family's Params form
// (the #2072 template, ParamsFormRegistry) instead of a KEY=VALUE box. The form edits
// a scratch FractalParameters loaded from the object's KEY=VALUE tokens; each change
// is written back as KEY=VALUE again: the family's --param pairs (the region snapshot
// the batch CLI reads, via FractalParamsViewModel.FamilyParamsSerializer) that differ
// from the type's defaults. So the scene text, and --param MathPlane3DScene, keep
// exactly the old form, and the batch render is unchanged.
//
// Writes are debounced (a slider drag re-meshes the fractal once it settles). Without
// the host's serializer (a test without the bootstrap) the KEY=VALUE box stays.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia.Threading;
using FracturingFog.Models;
using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

public sealed partial class MathPlane3DSectionViewModel
{
    /// <summary>How long the form waits after a change before writing the scene (Zero: at once).</summary>
    public TimeSpan FractalFormDebounce { get; set; } = TimeSpan.FromMilliseconds(350);

    private FractalParamsViewModel? _fractalForm;
    private FractalParameters _formParams = new();   // what the form edits
    private FractalType _formType;
    private int _formIndex = -1;
    private string _formSettings = "";
    private DispatcherTimer? _formTimer;

    /// <summary>The selected fractal's Params form view model (null: no form, the KEY=VALUE box shows).</summary>
    public FractalParamsViewModel? FractalForm
    {
        get => _fractalForm;
        private set
        {
            if (ReferenceEquals(_fractalForm, value)) return;
            if (_fractalForm != null) _fractalForm.ParamChanged -= OnFractalFormChanged;
            _fractalForm = value;
            if (value != null) value.ParamChanged += OnFractalFormChanged;
            this.RaisePropertyChanged();
            this.RaisePropertyChanged(nameof(HasFractalForm));
            this.RaisePropertyChanged(nameof(NoFractalForm));
            this.RaisePropertyChanged(nameof(FractalFormTemplate));
            this.RaisePropertyChanged(nameof(FractalFormTitle));
        }
    }

    public bool HasFractalForm => _fractalForm != null;
    /// <summary>A fractal is selected but has no form: the KEY=VALUE box is the editor.</summary>
    public bool NoFractalForm => _fractalForm == null && _selIsFractal;

    /// <summary>The #2072 template the form uses.</summary>
    public ParamsTemplate FractalFormTemplate => ParamsFormRegistry.TemplateFor(_formType);

    /// <summary>"Mandelbulb · 3D raymarched".</summary>
    public string FractalFormTitle => _fractalForm == null ? "" : $"{_formType} · {ParamsFormRegistry.LabelOf(FractalFormTemplate)}";

    // From LoadSelection: build (or keep) the form for the selected fractal.
    private void LoadFractalForm()
    {
        var ser = FractalParamsViewModel.FamilyParamsSerializer;
        var apply = FractalParamsViewModel.FamilyParamsApplier;
        if (!HasSelection || !_selIsFractal || ser == null || apply == null
            || !Enum.TryParse<FractalType>(_selFractalType, out var type))
        {
            DropFractalForm();
            return;
        }
        // Our own write coming back: keep the form (and the slider being dragged).
        if (_fractalForm != null && _formIndex == _selectedIndex && _formType == type && _formSettings == _selFractalSettings) return;
        _formTimer?.Stop();
        var p = new FractalParameters();
        var pairs = _selFractalSettings.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(t => t.Split('=', 2)).Where(kv => kv.Length == 2)
            .Select(kv => new KeyValuePair<string, string>(kv[0], kv[1])).ToList();
        if (pairs.Count > 0 && apply(type, p, pairs) != null)
        {
            DropFractalForm();   // settings the snapshot can't read: the KEY=VALUE box shows them
            return;
        }
        _formType = type;
        _formIndex = _selectedIndex;
        _formSettings = _selFractalSettings;
        _formParams = p;
        FractalForm = new FractalParamsViewModel(type, p);
        this.RaisePropertyChanged(nameof(NoFractalForm));
    }

    private void DropFractalForm()
    {
        _formTimer?.Stop();
        _formIndex = -1;
        FractalForm = null;
        this.RaisePropertyChanged(nameof(NoFractalForm));
    }

    private void OnFractalFormChanged()
    {
        if (FractalFormDebounce <= TimeSpan.Zero) { FlushFractalForm(); return; }
        _formTimer ??= new DispatcherTimer(FractalFormDebounce, DispatcherPriority.Background, (_, _) => FlushFractalForm());
        _formTimer.Interval = FractalFormDebounce;
        _formTimer.Stop();
        _formTimer.Start();
    }

    /// <summary>Write the form's settings to the selected object now. True when the scene changed.</summary>
    public bool FlushFractalForm()
    {
        _formTimer?.Stop();
        if (_fractalForm == null || !HasSelection || _formIndex != _selectedIndex || !_sceneValid) return false;
        var tokens = FormTokens(_formType, _formParams);
        string settings = string.Join(" ", tokens);
        if (settings == _selFractalSettings) return false;
        _formSettings = settings;
        var o = _scene.Objects[_selectedIndex];
        var sources = new[] { o.Expressions.Count > 0 ? o.Expressions[0] : _formType.ToString() }.Concat(tokens).ToArray();
        ApplySelected(x => x with { Sources = sources });
        return true;
    }

    /// <summary>The KEY=VALUE tokens for <paramref name="p"/>: the family's --param pairs that
    /// differ from the type's defaults (camera and Math Plane keys left out, a sub-type
    /// written by name), in the serializer's order.</summary>
    public static IReadOnlyList<string> FormTokens(FractalType type, FractalParameters p)
    {
        var ser = FractalParamsViewModel.FamilyParamsSerializer;
        if (ser == null) return Array.Empty<string>();
        var defaults = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in ser(type, new FractalParameters())) defaults[kv.Key] = kv.Value;
        var variant = MathPlane3DScene.VariantOf(type);
        var list = new List<string>();
        foreach (var kv in ser(type, p))
        {
            if (kv.Key.StartsWith("Cam3D", StringComparison.OrdinalIgnoreCase) || kv.Key.StartsWith("MathPlane", StringComparison.OrdinalIgnoreCase))
                continue;
            if (defaults.TryGetValue(kv.Key, out var d) && d == kv.Value) continue;
            string value = kv.Value;
            if (variant != null && kv.Key.Equals(variant.Key, StringComparison.OrdinalIgnoreCase)
                && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n)
                && Enum.IsDefined(variant.Enum, n))
                value = Enum.GetName(variant.Enum, n) ?? value;
            string token = kv.Key + "=" + value;
            if (MathPlane3DScene.IsFractalKeyToken(token)) list.Add(token);
        }
        return list;
    }
}
