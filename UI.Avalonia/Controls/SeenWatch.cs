// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2514 — can a control be seen? Avalonia keeps its own "effectively visible changed" event to itself.

using System;
using System.Collections.Generic;

using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>Tells when a control, or anything around it, is shown or hidden, its window minimised or given the focus
/// (the user may come back from the system's settings).</summary>
internal sealed class SeenWatch
{
    private readonly Control _control;
    private readonly Action _changed;
    private readonly List<Visual> _around = [];
    private TopLevel? _top;

    public SeenWatch(Control control, Action changed)
    {
        _control = control;
        _changed = changed;
        control.AttachedToVisualTree += (_, _) => Attach();
        control.DetachedFromVisualTree += (_, _) => Detach();
    }

    public bool Seen => _top is { IsVisible: true } and not Window { WindowState: WindowState.Minimized } && _control.IsEffectivelyVisible;

    private void Attach()
    {
        _top = TopLevel.GetTopLevel(_control);
        _around.AddRange(_control.GetSelfAndVisualAncestors());
        foreach (var v in _around) v.PropertyChanged += OnChanged;
        _changed();
    }

    private void Detach()
    {
        foreach (var v in _around) v.PropertyChanged -= OnChanged;
        _around.Clear();
        _top = null;
        _changed();
    }

    private void OnChanged(object? s, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Visual.IsVisibleProperty || e.Property == Window.WindowStateProperty || e.Property == WindowBase.IsActiveProperty) _changed();
    }
}
