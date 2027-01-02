// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2515 (board 13) — the theme editor's small pictures, two by two: the live copy of the render and
// three saved regions in the colours of the theme as edited. They are made one at a time off the UI
// thread, a moment after the last edit, and only while they can be seen.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

using FracturingFog.Models;
using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>The live copy of the render and three regions with the edited theme.</summary>
public sealed class ThemePreviews : Panel
{
    /// <summary>Regions shown beside the live copy.</summary>
    public const int Regions = 3;
    private const int PictureW = 256, PictureH = 160;
    private const double Gap = 6, Shape = (double)PictureH / PictureW;

    /// <summary>A region that takes longer is left out.</summary>
    internal static TimeSpan Patience = TimeSpan.FromSeconds(2.5);

    private sealed class Cell
    {
        public readonly Image Picture = new() { Stretch = Stretch.UniformToFill };
        public readonly Button Button;
        public string? Region;
        public Cell(Action<string> go)
        {
            Button = new Button { Classes = { "thumb" }, Padding = new Thickness(0), Content = Picture, IsEnabled = false,
                HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch,
                CornerRadius = new CornerRadius(4), ClipToBounds = true, BorderThickness = new Thickness(1),
                BorderBrush = new SolidColorBrush(Color.Parse("#3A3A3A")), Cursor = new Cursor(StandardCursorType.Hand) };
            ToolTip.SetTip(Button, "A saved region with this theme");
            Button.Click += (_, _) => { if (Region != null) go(Region); };
        }
    }

    private readonly Cell[] _cells;
    private readonly DispatcherTimer _wait;
    private readonly SeenWatch _watch;
    private readonly HashSet<string> _leftOut = new(StringComparer.Ordinal);   // too slow or not to be rendered
    private ColorThemeEditorViewModel? _editor;
    private CancellationTokenSource? _run;
    private Task _last = Task.CompletedTask;
    private bool _stale = true;
    private int _from;

    public ThemePreviews()
    {
        _cells = [.. Enumerable.Range(0, Regions).Select(_ => new Cell(r => _editor?.PreviewOn(r)))];
        foreach (var c in _cells) Children.Add(c.Button);
        _wait = new DispatcherTimer(TimeSpan.FromMilliseconds(200), DispatcherPriority.Background, (_, _) => { _wait!.Stop(); Start(); });
        _wait.Stop();
        _watch = new SeenWatch(this, () =>
        {
            if (!_watch!.Seen) Stop();
            else if (_stale && !_wait.IsEnabled) _wait.Start();
        });
    }

    /// <summary>The live copy of the render, in the first place. Null: the regions only.</summary>
    public Control? Live
    {
        get => Children.Count > Regions ? Children[0] : null;
        set
        {
            if (ReferenceEquals(Live, value)) return;
            if (Live is { } old) Children.Remove(old);
            if (value != null) Children.Insert(0, value);
        }
    }

    public ColorThemeEditorViewModel? Editor
    {
        get => _editor;
        set
        {
            if (ReferenceEquals(_editor, value)) return;
            if (_editor != null) _editor.ThemeEdited -= OnEdited;
            _editor = value;
            if (value != null) value.ThemeEdited += OnEdited;
            OnEdited(null, EventArgs.Empty);
        }
    }

    /// <summary>The regions on show.</summary>
    public IReadOnlyList<string> Shown => [.. _cells.Select(c => c.Region).OfType<string>()];

    /// <summary>A picture is being made or will be in a moment.</summary>
    internal bool IsBusy => _run != null || _wait.IsEnabled;

    /// <summary>The next three regions of the list.</summary>
    public void OtherRegions()
    {
        _from += Regions;
        foreach (var c in _cells) c.Region = null;
        OnEdited(null, EventArgs.Empty);
    }

    private void OnEdited(object? s, EventArgs e)
    {
        Stop();
        _stale = true;
        if (_watch.Seen) _wait.Start();
    }

    private void Stop()
    {
        _wait.Stop();
        if (_run == null) return;
        _run.Cancel();
        _run = null;
        _stale = true;
    }

    private void Start()
    {
        if (_editor is not { } vm) return;
        _stale = false;
        var run = _run = new CancellationTokenSource();
        var ct = run.Token;
        var service = vm.Service;
        var theme = vm.CurrentTheme();
        var star = RegionFavourites.Snapshot();
        string?[] shown = [.. _cells.Select(c => c.Region)];
        var leftOut = _leftOut.ToHashSet(StringComparer.Ordinal);
        int from = _from;
        var before = _last;
        _last = Task.Run(async () =>
        {
            await before.ConfigureAwait(false);   // never two at once
            try { if (!ct.IsCancellationRequested) Make(service, theme, star, shown, leftOut, from, ct); }
            catch (Exception ex) { Console.Error.WriteLine($"[ThemePreviews] {ex.Message}"); }
            Dispatcher.UIThread.Post(() => { if (ReferenceEquals(_run, run)) _run = null; run.Dispose(); });
        });
    }

    // Off the UI thread.
    private void Make(IColorThemeService service, ColorThemeDef theme, Func<string, bool> star, string?[] shown, HashSet<string> leftOut, int from, CancellationToken ct)
    {
        var all = theme.Stops is { Count: >= 2 } ? service.ThemePreviewRegions(theme).Where(r => !leftOut.Contains(r)).OrderBy(r => star(r) ? 0 : 1).ToList() : [];
        var known = all.ToHashSet(StringComparer.Ordinal);
        var used = shown.OfType<string>().Where(known.Contains).ToHashSet(StringComparer.Ordinal);
        int next = all.Count == 0 ? 0 : from % all.Count, tried = 0;
        for (int i = 0; i < shown.Length; i++)
        {
            // Keep the region of this place while the theme suits it.
            string? region = shown[i] is { } r && known.Contains(r) ? r : null;
            uint[]? px = null;
            while (true)
            {
                while (region == null && tried < all.Count)
                {
                    string candidate = all[(next + tried++) % all.Count];
                    if (used.Add(candidate)) region = candidate;
                }
                if (region == null) break;
                using (var limit = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    limit.CancelAfter(Patience);
                    px = service.RenderThemePreview(region, theme, PictureW, PictureH, limit.Token);
                }
                if (ct.IsCancellationRequested) return;
                if (px is { Length: >= PictureW * PictureH }) break;
                string bad = region;
                Dispatcher.UIThread.Post(() => _leftOut.Add(bad));
                region = null; px = null;
            }
            int at = i;
            Dispatcher.UIThread.Post(() => { if (!ct.IsCancellationRequested) Show(_cells[at], region, px); });
        }
    }

    private static void Show(Cell cell, string? region, uint[]? px)
    {
        var old = cell.Picture.Source as IDisposable;
        cell.Region = px == null ? null : region;
        cell.Picture.Source = px == null ? null : FractalParamsViewModel.ToBitmap(px, PictureW, PictureH);
        old?.Dispose();
        cell.Button.IsEnabled = px != null;
        string tip = cell.Region is { } r ? r + "\nClick: take the render there" : "No saved region suits this kind of theme";
        ToolTip.SetTip(cell.Button, tip);
        global::Avalonia.Automation.AutomationProperties.SetName(cell.Button, cell.Region ?? "No region");
    }

    // ── Layout: two columns, each picture 16 : 10 ───────────────────────────

    private static Rect Place(int i, double width)
    {
        double w = Math.Max(0, (width - Gap) / 2), h = Math.Round(w * Shape);
        return new Rect(i % 2 * (w + Gap), i / 2 * (h + Gap), w, h);
    }

    protected override Size MeasureOverride(Size available)
    {
        double width = double.IsInfinity(available.Width) ? 2 * PictureW : available.Width;
        for (int i = 0; i < Children.Count; i++) Children[i].Measure(Place(i, width).Size);
        return new Size(width, Place(Children.Count - 1, width).Bottom);
    }

    protected override Size ArrangeOverride(Size final)
    {
        for (int i = 0; i < Children.Count; i++) Children[i].Arrange(Place(i, final.Width));
        return final;
    }
}
