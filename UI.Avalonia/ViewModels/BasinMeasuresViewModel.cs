// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// BasinMeasuresViewModel.cs (#2285): the basin field picker and the figures of the frame on screen, for the
// Params forms and the User Equation's Newton potential. The host measures a frame only while a view of
// this is open.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive.Linq;

using FracturingFog.Models;

using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

public sealed class BasinMeasuresViewModel : ViewModelBase
{
    private readonly Func<FractalType> _type;
    private readonly Func<FractalParameters> _params;
    private readonly Action _render;
    private IDisposable? _sub;
    private BasinStats? _stats;

    public BasinMeasuresViewModel(Func<FractalType> type, Func<FractalParameters> parameters, Action render)
    {
        _type = type; _params = parameters; _render = render;
    }

    /// <summary>The view has one outcome per pixel.</summary>
    public bool Applies => BasinFieldFamilies.Has(_type(), _params());

    /// <summary>The picker's rows, in <see cref="BasinField"/> order.</summary>
    public IReadOnlyList<string> Fields { get; } = new[] { "Outcomes (off)", "Basin entropy", "Uncertainty exponent" };

    public int FieldIndex
    {
        get => Math.Clamp((int)_params().BasinField, 0, Fields.Count - 1);
        set
        {
            if (value < 0 || value >= Fields.Count || value == (int)_params().BasinField) return;
            _params().BasinField = (BasinField)value;
            this.RaisePropertyChanged();
            this.RaisePropertyChanged(nameof(FieldOn));
            this.RaisePropertyChanged(nameof(FieldHint));
            _render();
        }
    }

    public bool FieldOn => _params().BasinField != BasinField.None;

    public string FieldHint => _params().BasinField switch
    {
        BasinField.Entropy => "Dark: one outcome in the window. Amber: ln 2, the most two outcomes can give. White: more.",
        BasinField.Uncertainty => "Dark: no boundary. Blue: smooth. Amber to white: more and more fractal.",
        _ => "",
    };

    public int Window
    {
        get => BasinFieldFamilies.Window(_params().BasinWindow);
        set
        {
            int w = BasinFieldFamilies.Window(value);
            if (w == Window) return;
            _params().BasinWindow = w;
            this.RaisePropertyChanged();
            if (FieldOn) _render();
        }
    }

    /// <summary>The figures of the frame on screen.</summary>
    public string Text => _stats == null ? "No outcomes measured yet." : string.Join(Environment.NewLine, _stats.Lines());

    /// <summary>Follow the frames on screen.</summary>
    public void Hook()
    {
        if (_sub != null) return;
        _sub = Observable.FromEvent<Action<FractalType, BasinStats?>, (FractalType, BasinStats?)>(
                h => (t, s) => h((t, s)), h => BasinStats.Published += h, h => BasinStats.Published -= h)
            .Sample(TimeSpan.FromMilliseconds(250))
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .Subscribe(f => Show(f.Item1, f.Item2));
        BasinStats.Refresh?.Invoke();
    }

    public void Unhook()
    {
        _sub?.Dispose();
        _sub = null;
    }

    /// <summary>Show a frame's figures; a frame of another type is not this form's.</summary>
    public void Show(FractalType type, BasinStats? stats)
    {
        if (type != _type()) return;
        _stats = stats;
        this.RaisePropertyChanged(nameof(Text));
    }

    /// <summary>The parameters or the type changed elsewhere.</summary>
    public void Reload()
    {
        foreach (var n in new[] { nameof(Applies), nameof(FieldIndex), nameof(FieldOn), nameof(FieldHint), nameof(Window) }) this.RaisePropertyChanged(n);
    }
}
