// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Controls/TileMapView.cs
// #2508 (board 50) — the tiles of a cluster job, each in the colour of the worker that has it. A tile that
// is still being rendered is paler than a finished one, one nobody has yet is dark. An image's tiles lie
// where they are in the picture; the parts of a video or a slideshow lie in reading order.

using System;
using System.Collections.Generic;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>One tile. <see cref="At"/> is its place as a part of the whole (0..1); null when it has none.</summary>
public sealed record MapTile(Rect? At, Color? Worker, bool Done, string Words);

/// <summary>The tiles of a job and the shape of the picture they make (width / height).</summary>
public sealed record TileMap(IReadOnlyList<MapTile> Tiles, double Aspect);

public sealed class TileMapView : Control
{
    public static readonly StyledProperty<TileMap?> MapProperty = AvaloniaProperty.Register<TileMapView, TileMap?>(nameof(Map));

    static TileMapView()
    {
        AffectsMeasure<TileMapView>(MapProperty);
        AffectsRender<TileMapView>(MapProperty);
    }

    public TileMap? Map { get => GetValue(MapProperty); set => SetValue(MapProperty, value); }

    internal static readonly IBrush Pending = Brush.Parse("#333333");
    private static readonly IBrush Ground = Brush.Parse("#0E0E0E");

    // As wide as offered, as high as the picture's shape makes it, within MaxHeight.
    protected override Size MeasureOverride(Size available)
    {
        if (Map is not { Tiles.Count: > 0 } m) return default;
        double w = double.IsInfinity(available.Width) ? 320 : available.Width;
        double most = Math.Min(available.Height, 420), h = w / Math.Clamp(m.Aspect, 0.2, 8);
        return h > most ? new Size(most * m.Aspect, most) : new Size(w, h);
    }

    /// <summary>Where tile <paramref name="i"/> is drawn in an area of <paramref name="size"/>.</summary>
    internal static Rect Place(TileMap m, int i, Size size)
    {
        if (m.Tiles[i].At is { } r) return new Rect(r.X * size.Width, r.Y * size.Height, r.Width * size.Width, r.Height * size.Height);
        int columns = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(m.Tiles.Count * m.Aspect)));
        int rows = (m.Tiles.Count + columns - 1) / columns;
        double w = size.Width / columns, h = size.Height / rows;
        return new Rect(i % columns * w, i / columns * h, w, h);
    }

    public override void Render(DrawingContext g)
    {
        if (Map is not { } m) return;
        g.FillRectangle(Ground, new Rect(Bounds.Size));
        for (int i = 0; i < m.Tiles.Count; i++)
        {
            var t = m.Tiles[i];
            var r = Place(m, i, Bounds.Size);
            if (r.Width > 4 && r.Height > 4) r = r.Deflate(1);
            g.FillRectangle(t.Worker is { } c ? new SolidColorBrush(c, t.Done ? 1 : 0.45) : Pending, r);
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        string? words = WordsAt(e.GetPosition(this));
        if (!Equals(ToolTip.GetTip(this), words)) ToolTip.SetTip(this, words);
    }

    internal string? WordsAt(Point p)
    {
        if (Map is not { } m) return null;
        for (int i = 0; i < m.Tiles.Count; i++)
            if (Place(m, i, Bounds.Size).Contains(p)) return m.Tiles[i].Words;
        return null;
    }
}
