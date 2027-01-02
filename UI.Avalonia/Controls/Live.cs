// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Controls/Live.cs
// #2508 — a view model that asks a server at intervals does so only while something on screen shows it.
// ctl:Live.Source="{Binding Cluster}" on the part that shows it: the same view model can be shown in the
// Control Center and in a card's own window, and closing one must not stop the other.

using System.Collections.Generic;
using System.Linq;

using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>Something that refreshes itself while it is watched.</summary>
public interface ILiveSource
{
    void Watch();
    void Unwatch();
}

public static class Live
{
    public static readonly AttachedProperty<ILiveSource?> SourceProperty =
        AvaloniaProperty.RegisterAttached<Control, ILiveSource?>("Source", typeof(Live));

    private static readonly AttachedProperty<Eye?> EyeProperty =
        AvaloniaProperty.RegisterAttached<Control, Eye?>("Eye", typeof(Live));

    static Live() => SourceProperty.Changed.AddClassHandler<Control>((c, _) =>
    {
        if (c.GetValue(EyeProperty) is { } eye) eye.Look();
        else c.SetValue(EyeProperty, new Eye(c));
    });

    public static ILiveSource? GetSource(Control c) => c.GetValue(SourceProperty);
    public static void SetSource(Control c, ILiveSource? v) => c.SetValue(SourceProperty, v);

    private sealed class Eye
    {
        private readonly Control _control;
        private readonly List<Visual> _above = new();
        private ILiveSource? _watching;

        public Eye(Control control)
        {
            _control = control;
            control.AttachedToVisualTree += (_, _) => Attach();
            control.DetachedFromVisualTree += (_, _) => Detach();
            if (control.IsAttachedToVisualTree()) Attach();
        }

        // On screen = the part and everything around it is visible: a tab or a section not chosen and a
        // hidden window all show in IsVisible of something above.
        private void Attach()
        {
            Detach();
            _above.AddRange(_control.GetSelfAndVisualAncestors());
            foreach (var v in _above) v.PropertyChanged += OnChanged;
            Look();
        }

        private void Detach()
        {
            foreach (var v in _above) v.PropertyChanged -= OnChanged;
            _above.Clear();
            Look();
        }

        private void OnChanged(object? sender, AvaloniaPropertyChangedEventArgs e) { if (e.Property == Visual.IsVisibleProperty) Look(); }

        public void Look()
        {
            var now = _above.Count > 0 && _above.All(v => v.IsVisible) ? GetSource(_control) : null;
            if (ReferenceEquals(now, _watching)) return;
            var before = _watching;
            _watching = now;
            before?.Unwatch();
            now?.Watch();
        }
    }
}
