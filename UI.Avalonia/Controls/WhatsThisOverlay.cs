// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// UI.Avalonia/Controls/WhatsThisOverlay.cs
//
// #2093 — Shift+F1 "What's this?". An overlay on the window's adorner layer
// outlines every visible control that has help (a Help.Topic that resolves),
// in dotted yellow, with the help cursor. The next click opens help for the
// smallest outlined control under the pointer instead of acting on it; a
// click elsewhere, Esc or Shift+F1 again cancels. (Yellow, never red: the
// user is red/green colour-blind.)

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Rendering;
using Avalonia.VisualTree;

using FracturingFog.UI.Avalonia.Services;

namespace FracturingFog.UI.Avalonia.Controls;

internal sealed class WhatsThisOverlay : Control, ICustomHitTest
{
    private static readonly ConditionalWeakTable<TopLevel, WhatsThisOverlay> s_active = new();
    private static readonly IPen s_pen = new Pen(new SolidColorBrush(Color.FromRgb(0xFF, 0xCC, 0x00)), 1.5,
                                                 new DashStyle(new double[] { 2, 2 }, 0));
    private static readonly IBrush s_tint = new SolidColorBrush(Color.FromArgb(0x30, 0, 0, 0));

    private readonly TopLevel _top;
    private readonly Visual _root;
    private readonly AdornerLayer _layer;
    private readonly List<(Rect Rect, Control Control)> _targets;

    private WhatsThisOverlay(TopLevel top, Visual root, AdornerLayer layer, List<(Rect, Control)> targets)
    {
        _top = top;
        _root = root;
        _layer = layer;
        _targets = targets;
        Cursor = new Cursor(StandardCursorType.Help);
        Focusable = false;
    }

    /// <summary>Starts "What's this?" in <paramref name="top"/>; a second Shift+F1 cancels.</summary>
    public static void Start(TopLevel top)
    {
        if (Cancel(top)) return;
        if (top.Content is not Visual root || AdornerLayer.GetAdornerLayer(root) is not { } layer) return;

        var targets = new List<(Rect, Control)>();
        foreach (var c in root.GetVisualDescendants().OfType<Control>().Prepend(root as Control).OfType<Control>())
        {
            if (Help.GetTopic(c) is not { Length: > 0 } topic || !c.IsEffectivelyVisible) continue;
            if (ContextHelpService.Resolve(topic) == null) continue;
            var p = c.TranslatePoint(default, root);
            if (p == null || c.Bounds.Width < 2 || c.Bounds.Height < 2) continue;
            targets.Add((new Rect(p.Value, c.Bounds.Size), c));
        }

        var overlay = new WhatsThisOverlay(top, root, layer, targets);
        AdornerLayer.SetAdornedElement(overlay, root);
        layer.Children.Add(overlay);
        s_active.AddOrUpdate(top, overlay);
    }

    /// <summary>Ends "What's this?" in <paramref name="top"/>; false when it wasn't on.</summary>
    public static bool Cancel(TopLevel top)
    {
        if (!s_active.TryGetValue(top, out var o)) return false;
        s_active.Remove(top);
        o._layer.Children.Remove(o);
        return true;
    }

    public bool HitTest(Point point) => true;

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(s_tint, new Rect(Bounds.Size));
        foreach (var (r, _) in _targets) context.DrawRectangle(null, s_pen, r.Deflate(1));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        e.Handled = true;
        var p = e.GetPosition(_root);
        Cancel(_top);
        var hit = _targets.Where(t => t.Rect.Contains(p))
                          .OrderBy(t => t.Rect.Width * t.Rect.Height)
                          .Select(t => t.Control)
                          .FirstOrDefault();
        if (hit != null) ContextHelpService.Open(ContextHelpService.Describe(hit, _top));
    }
}
