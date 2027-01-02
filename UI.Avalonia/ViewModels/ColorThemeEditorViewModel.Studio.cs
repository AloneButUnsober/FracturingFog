// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2068 — state for the redesigned Color Theme Editor: the gradient bar's
// colour strip (sampled through the real colour map, so it shows the chosen
// space / curve / transfer), add-a-stop-at-a-position, the theme library list
// and header labels.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive;
using System.Threading.Tasks;

using Avalonia.Threading;

using FracturingFog.Models;
using FracturingFog.Pickers;

using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

public sealed partial class ColorThemeEditorViewModel
{
    /// <summary>Samples in <see cref="GradientStrip"/>.</summary>
    public const int StripSamples = 256;

    private DispatcherTimer? _stripTimer;
    private uint[]? _gradientStrip;
    private IReadOnlyList<ThemeInfo>? _library;

    /// <summary>ARGB colours along the gradient (0 → 1), from the host's colour
    /// map for the theme as edited; a plain blend of the stops when the host
    /// cannot build one. Raises on change.</summary>
    public uint[]? GradientStrip
    {
        get => _gradientStrip;
        private set => this.RaiseAndSetIfChanged(ref _gradientStrip, value);
    }

    /// <summary>#2266 — side of <see cref="TwoChannelSquare"/>, in samples.</summary>
    public const int SquareSamples = 48;
    private uint[]? _twoChannelSquare;
    /// <summary>#2266 — the Bivariate kind's 2D palette as edited (<see cref="SquareSamples"/> squared, top
    /// row first); null for the other kinds. Raises on change.</summary>
    public uint[]? TwoChannelSquare
    {
        get => _twoChannelSquare;
        private set => this.RaiseAndSetIfChanged(ref _twoChannelSquare, value);
    }

    /// <summary>Raised after a theme (or a new / copied one) is loaded: the
    /// editor's state now matches its source, so the A side of A | B compare
    /// can be taken from the next frame.</summary>
    public event EventHandler? ThemeLoaded;

    /// <summary>Header chip text for the kind ("Gradient", "Phong3D", …).</summary>
    public string KindLabel => Kind switch
    {
        ColorThemeKindDef.OrbitTrap => "Orbit Trap",
        ColorThemeKindDef.PrimeBands => "Prime Bands",
        ColorThemeKindDef.Bivariate => "Two Channels",
        _ => Kind.ToString(),
    };

    /// <summary>"Stop n of N" for the selected stop (stops in position order).</summary>
    public string SelectedStopLabel
    {
        get
        {
            if (_selectedStop == null) return $"{Stops.Count} stops";
            var ordered = Stops.OrderBy(s => s.Position).ToList();
            return $"Stop {ordered.IndexOf(_selectedStop) + 1} of {Stops.Count}";
        }
    }

    /// <summary>Every library theme (built-in + user) with kind, category and swatch.</summary>
    public IReadOnlyList<ThemeInfo> LibraryThemes
    {
        get
        {
            if (_library != null) return _library;
            try { _library = _service.EnumerateThemeInfos(null); }
            catch { _library = Array.Empty<ThemeInfo>(); }
            return _library;
        }
    }

    /// <summary>Raised when <see cref="LibraryThemes"/> changed (after a Save or a delete).</summary>
    public event EventHandler? LibraryChanged;

    /// <summary>Name of the theme the editor was loaded from (null for a new / copied theme).</summary>
    public string? LoadedThemeName => _loadedSourceName;

    // ── Favourites (#2515): those of the toolbar's theme gallery, kept by family name ──

    /// <summary>A test for "is this theme a favourite", reading the store once.</summary>
    public static Func<string, bool> Favourites()
    {
        var fav = PickerStateStore.Shared.Favourites(ThemeGalleryViewModel.PickerId);
        return name => fav.Contains(ThemeFamilies.Split(name).Family);
    }

    /// <summary>Star or unstar the theme's family. Returns the new state.</summary>
    public static bool ToggleFavourite(string name) => PickerStateStore.Shared.ToggleFavourite(ThemeGalleryViewModel.PickerId, ThemeFamilies.Split(name).Family);

    // ── Delete (#2515) ──────────────────────────────────────────────────────

    /// <summary>The open theme is one of the user's own.</summary>
    public bool CanDelete => _loadedSourceName is { Length: > 0 } n && _service.ThemeExistsInLibrary(n);

    /// <summary>Ask the library again (the menu is about to open).</summary>
    public void RefreshCanDelete() => this.RaisePropertyChanged(nameof(CanDelete));

    /// <summary>Raised after a theme was deleted (its name).</summary>
    public event EventHandler<string>? ThemeDeleted;

    /// <summary>Ask, then take the open theme out of the user's library. Its colours stay in the editor as a new theme.</summary>
    public ReactiveCommand<Unit, Unit> DeleteCommand { get; private set; } = null!;

    private async Task DeleteAsync()
    {
        if (!CanDelete) return;
        string name = _loadedSourceName!;
        var ask = new ThemeMessageEventArgs("Delete Theme",
            $"Delete \"{name}\" from your theme library?\n\nIts colours stay in this editor until you open another theme; Save puts it back.",
            MessageSeverity.Question) { ExpectsConfirmation = true };
        await RaiseMessageAsync(ask);
        if (!ask.Confirmed || !_service.DeleteTheme(name)) return;
        _loadedSourceName = null;
        TitleText = "Color Theme Editor — new theme";
        _library = null;
        _suppressChange = true;
        ThemeNames.Clear();
        foreach (var n in _service.EnumerateThemeNames(_themeSort, _themeKind, _themeEditableOnly)) ThemeNames.Add(n);
        SelectedTheme = null;
        _suppressChange = false;
        LibraryChanged?.Invoke(this, EventArgs.Empty);
        ThemeDeleted?.Invoke(this, name);
    }

    // ── Small previews (#2515) ──────────────────────────────────────────────

    /// <summary>The theme as it stands in the editor changed: an edit (a moment after the last one) or another theme.</summary>
    public event EventHandler? ThemeEdited;

    /// <summary>A copy of the theme as it stands in the editor.</summary>
    public ColorThemeDef CurrentTheme() => BuildDef();

    /// <summary>The host's theme and region library.</summary>
    internal IColorThemeService Service => _service;

    /// <summary>Take the render to a region, as "Preview on" does; again if that is the region picked last.</summary>
    public void PreviewOn(string region)
    {
        if (RegionNames.Contains(region))
        {
            _suppressChange = true;
            SelectedRegion = region;
            _suppressChange = false;
        }
        RegionRequested?.Invoke(this, region);
    }

    /// <summary>Open a library theme (same unsaved-changes guard as the old Theme combo).</summary>
    public void OpenTheme(string name) => SelectedTheme = name;

    private void InitStudio()
    {
        DeleteCommand = ReactiveCommand.CreateFromTask(DeleteAsync);
        ThemeSavedToLibrary += (_, _) => { _library = null; LibraryChanged?.Invoke(this, EventArgs.Empty); };
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Kind)) this.RaisePropertyChanged(nameof(KindLabel));
            if (e.PropertyName == nameof(SelectedStop)) this.RaisePropertyChanged(nameof(SelectedStopLabel));
        };
        Stops.CollectionChanged += (_, _) => this.RaisePropertyChanged(nameof(SelectedStopLabel));
        RebuildStrip();
    }

    /// <summary>Called after a load (from LoadDef) and on every edit.</summary>
    private void ScheduleStrip()
    {
        if (!Dispatcher.UIThread.CheckAccess()) { Dispatcher.UIThread.Post(ScheduleStrip); return; }
        _stripTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(60), DispatcherPriority.Background, (_, _) =>
        {
            _stripTimer!.Stop();
            RebuildStrip();
        });
        _stripTimer.Stop();
        _stripTimer.Start();
    }

    private void OnLoadedDef()
    {
        RebuildStrip();
        ThemeLoaded?.Invoke(this, EventArgs.Empty);
    }

    private void RebuildStrip()
    {
        var def = BuildDef();
        try { TwoChannelSquare = def.Kind == ColorThemeKindDef.Bivariate ? _service.SampleThemeSquare(def, SquareSamples) : null; }
        catch { TwoChannelSquare = null; }
        // Sample the stops as a plain gradient (0 → 1 once) so the strip lines
        // up with the stop handles for every kind: a cycling map repeats the
        // palette along the iterations and 3D kinds shade it.
        def.Kind = ColorThemeKindDef.Gradient;
        uint[]? strip = null;
        if (def.Stops is { Count: >= 2 })
        {
            try { strip = _service.SampleThemeStrip(def, StripSamples); }
            catch { strip = null; }
            strip ??= BlendStops(def.Stops, StripSamples);
        }
        GradientStrip = strip;
        ThemeEdited?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Plain sRGB blend of the stops with each segment's midpoint bias
    /// (the fallback when the host cannot sample the real colour map).</summary>
    public static uint[] BlendStops(IReadOnlyList<ColorStopDef> stops, int samples)
    {
        var s = stops.OrderBy(x => x.Position).ToList();
        var outp = new uint[Math.Max(2, samples)];
        for (int i = 0; i < outp.Length; i++)
        {
            double t = i / (double)(outp.Length - 1);
            outp[i] = ColourAt(s, t);
        }
        return outp;
    }

    private static uint ColourAt(List<ColorStopDef> s, double t)
    {
        if (s.Count == 0) return 0xFF000000u;
        if (t <= s[0].Position) return Argb(s[0]);
        for (int k = 0; k < s.Count - 1; k++)
        {
            var a = s[k];
            var b = s[k + 1];
            if (t > b.Position) continue;
            double span = b.Position - a.Position;
            double f = span <= 1e-9 ? 1 : (t - a.Position) / span;
            double mid = a.Midpoint is > 0f and < 1f ? a.Midpoint : 0.5;
            // Midpoint bias: f' = f^(log 0.5 / log mid) puts the half-way colour at "mid".
            if (Math.Abs(mid - 0.5) > 1e-6) f = Math.Pow(f, Math.Log(0.5) / Math.Log(mid));
            byte L(byte x, byte y) => (byte)Math.Round(x + (y - x) * f);
            return 0xFF000000u | ((uint)L(a.R, b.R) << 16) | ((uint)L(a.G, b.G) << 8) | L(a.B, b.B);
        }
        return Argb(s[^1]);
    }

    private static uint Argb(ColorStopDef c) => 0xFF000000u | ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;

    /// <summary>Add a stop at <paramref name="position"/> with the colour the
    /// gradient has there, and select it.</summary>
    public ColorStopRowVm AddStopAt(double position)
    {
        position = Math.Clamp(position, 0, 1);
        uint c = 0xFFFFFFFFu;
        var strip = GradientStrip;
        if (strip is { Length: > 1 })
            c = strip[(int)Math.Round(position * (strip.Length - 1))];
        var row = new ColorStopRowVm(new ColorStopDef
        {
            Position = (float)position,
            R = (byte)(c >> 16), G = (byte)(c >> 8), B = (byte)c, A = 255, Midpoint = 0.5f,
        }, this);
        Stops.Add(row);
        SelectedStop = row;
        FieldChanged();
        return row;
    }

    /// <summary>Re-read "Stop n of N" (after a stop moved past another).</summary>
    public void RefreshStopLabel() => this.RaisePropertyChanged(nameof(SelectedStopLabel));

    /// <summary>Remove the selected stop, keeping at least two.</summary>
    public bool RemoveSelectedStop()
    {
        if (_selectedStop == null || Stops.Count <= 2) return false;
        RemoveStop(_selectedStop);
        SelectedStop = null;
        return true;
    }
}

/// <summary>
/// #2068: "is this write a real change?" for the editor's setters. Controls
/// write their value back when they attach (a NumericUpDown round-trips a
/// double through decimal; values loaded from a theme file are floats), which
/// used to mark a just-opened theme as edited. Doubles within a relative 1e-9
/// count as the same value.
/// </summary>
internal static class EditorValue
{
    public static bool Same<T>(T a, T b)
    {
        if (a is double x && b is double y)
            return x == y || Math.Abs(x - y) <= 1e-9 * Math.Max(1.0, Math.Max(Math.Abs(x), Math.Abs(y)));
        if (a is float f && b is float g)
            return f == g || Math.Abs(f - g) <= 1e-6f * Math.Max(1f, Math.Max(Math.Abs(f), Math.Abs(g)));
        return EqualityComparer<T>.Default.Equals(a, b);
    }
}
