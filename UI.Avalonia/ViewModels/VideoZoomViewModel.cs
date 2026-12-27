// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// UI.Avalonia/ViewModels/VideoZoomViewModel.cs
//
// #2083 — the Video Zoom "From → To" form (Views/VideoZoomView.axaml). Replaces
// the dialog AvaloniaDialogs.ShowVideoAsync built in code. The host supplies
// the current view, the classic full view, the region list and (optionally) a
// thumbnail renderer; the form returns the same VideoZoomRequest as before, so
// the engine and --batch --mode video are unchanged.
//
// Layout (UI redesign pack, board 27): From card ⇄ To card with thumbnails, a
// log-scale depth bar, Timing (Slow / Medium / Fast / Custom + constant rate),
// Motion (+ 3D orbit), themes during the zoom, and the shared Output profile
// line (#2081). The ⇄ swap replaces the old Reverse checkbox: a reversed zoom
// starts at the target and ends at the classic full view, so the From side is
// locked to Classic while swapped.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reactive;
using System.Threading;
using System.Threading.Tasks;

using Avalonia.Media.Imaging;
using Avalonia.Threading;

using FracturingFog.Abstractions.Math;
using FracturingFog.Models;
using FracturingFog.Render;

using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>A view to zoom from or to: QD centre (hi, lo, x2, x3) + zoom.</summary>
public sealed record VideoZoomPoint(
    double CXHi, double CXLo, double CX2, double CX3,
    double CYHi, double CYLo, double CY2, double CY3,
    double Zoom, string FractalType);

/// <summary>A saved region the form can start or end at.</summary>
public sealed record VideoZoomRegion(string Name, VideoZoomPoint Point, int Iterations, string? QualityPresetName, bool HasMorphPath = false);

/// <summary>What a thumbnail shows: a region (by name, rendered with its own type and
/// parameters) or a point of the live fractal type.</summary>
public sealed record VideoZoomThumbRequest(string? RegionName, VideoZoomPoint Point);

/// <summary>Choices the form remembers for the rest of the session. Owned by the
/// shell (not statics, #2083) and passed in each time the form opens.</summary>
public sealed class VideoZoomChoices
{
    public int FromKind { get; set; }            // VideoZoomEndpointViewModel.OriginKinds index
    public string? FromRegion { get; set; }
    public int ToKind { get; set; }              // VideoZoomEndpointViewModel.TargetKinds index
    public string? ToRegion { get; set; }
    public bool Swapped { get; set; }
    public int SpeedIndex { get; set; } = 1;     // Medium
    public double CustomSeconds { get; set; } = 30;
    public bool ConstantRate { get; set; }
    public VideoMotionMode Motion { get; set; }
    public double OrbitDegrees { get; set; }
    public bool ThemeFade { get; set; }
    public int ThemesPerZoom { get; set; } = 3;
    public bool UseRegionWatermark { get; set; }
}

/// <summary>One side of the form (From or To): what kind of endpoint, which region
/// or which coordinates, and its thumbnail.</summary>
public sealed class VideoZoomEndpointViewModel : ViewModelBase
{
    public const int KindClassic = 0, KindCurrent = 1, KindRegion = 2, KindCoordinates = 3;

    /// <summary>From side choices (forward zoom).</summary>
    public static readonly IReadOnlyList<string> OriginKinds = new[] { "Classic full view", "Current view", "Region" };
    /// <summary>To side choices.</summary>
    public static readonly IReadOnlyList<string> TargetKinds = new[] { "Current view", "Region", "Coordinates…" };

    private readonly VideoZoomViewModel _owner;
    private readonly bool _isOrigin;
    private int _kindIndex;
    private string? _regionName;
    private string _cxText = "", _cyText = "", _zoomText = "";
    private bool _isLocked;
    private Bitmap? _thumbnail;

    internal VideoZoomEndpointViewModel(VideoZoomViewModel owner, bool isOrigin)
    {
        _owner = owner;
        _isOrigin = isOrigin;
    }

    public IReadOnlyList<string> Kinds => _isOrigin ? OriginKinds : TargetKinds;
    public IReadOnlyList<string> RegionNames => _owner.RegionNames;

    public int KindIndex
    {
        get => _kindIndex;
        set
        {
            if (value < 0 || value >= Kinds.Count) return;
            this.RaiseAndSetIfChanged(ref _kindIndex, value);
            if (IsRegion && _regionName == null && RegionNames.Count > 0) RegionName = RegionNames[0];
            RaiseShape();
        }
    }

    /// <summary>The endpoint kind in the shared numbering (KindClassic … KindCoordinates).</summary>
    public int Kind => _isOrigin ? _kindIndex : _kindIndex + 1;

    public bool IsRegion => Kind == KindRegion;
    public bool IsCoordinates => Kind == KindCoordinates;

    public string? RegionName
    {
        get => _regionName;
        set
        {
            this.RaiseAndSetIfChanged(ref _regionName, value);
            if (IsRegion) _owner.EndpointChanged(this);
        }
    }

    public string CXText { get => _cxText; set { this.RaiseAndSetIfChanged(ref _cxText, value ?? ""); if (IsCoordinates) _owner.EndpointChanged(this); } }
    public string CYText { get => _cyText; set { this.RaiseAndSetIfChanged(ref _cyText, value ?? ""); if (IsCoordinates) _owner.EndpointChanged(this); } }
    public string ZoomText { get => _zoomText; set { this.RaiseAndSetIfChanged(ref _zoomText, value ?? ""); if (IsCoordinates) _owner.EndpointChanged(this); } }

    /// <summary>True while the side is fixed (the From side of a swapped zoom
    /// always ends at the classic view).</summary>
    public bool IsLocked
    {
        get => _isLocked;
        internal set { this.RaiseAndSetIfChanged(ref _isLocked, value); this.RaisePropertyChanged(nameof(IsEditable)); RaiseShape(); }
    }

    public bool IsEditable => !_isLocked;

    /// <summary>Card title: what this side currently is.</summary>
    public string Summary
    {
        get
        {
            if (_isLocked) return "Classic full view";
            return Kind switch
            {
                KindClassic => "Classic full view",
                KindCurrent => "Current view",
                KindRegion => _regionName ?? "(pick a region)",
                _ => "Coordinates",
            };
        }
    }

    /// <summary>Zoom of the resolved point ("zoom 1.2e+05"), or why it can't resolve.</summary>
    public string Detail
    {
        get
        {
            var r = Resolve(out string? err);
            return r is not { } v ? err ?? "" : "zoom " + v.Point.Zoom.ToString("G3", CultureInfo.InvariantCulture);
        }
    }

    public Bitmap? Thumbnail
    {
        get => _thumbnail;
        internal set => this.RaiseAndSetIfChanged(ref _thumbnail, value);
    }

    /// <summary>Resolved endpoint: point + region details. Null with <paramref name="error"/> set
    /// when the coordinates don't parse or no region is picked.</summary>
    public (VideoZoomPoint Point, VideoZoomRegion? Region)? Resolve(out string? error)
    {
        error = null;
        int kind = _isLocked ? KindClassic : Kind;
        switch (kind)
        {
            case KindClassic: return (_owner.Classic, null);
            case KindCurrent: return (_isOrigin ? _owner.Current : _owner.CurrentAsTarget, null);
            case KindRegion:
                var region = _owner.FindRegion(_regionName);
                if (region == null) { error = "Pick a region"; return null; }
                return (region.Point, region);
            default:
                var ic = CultureInfo.InvariantCulture;
                if (!QdCoordCodec.TryParseCoordAny(_cxText, out double xh, out double xl, out double x2, out double x3))
                { error = "CX doesn't parse"; return null; }
                if (!QdCoordCodec.TryParseCoordAny(_cyText, out double yh, out double yl, out double y2, out double y3))
                { error = "CY doesn't parse"; return null; }
                if (!double.TryParse(_zoomText.Trim(), NumberStyles.Float, ic, out double z) || !(z > 0) || double.IsInfinity(z))
                { error = "Zoom must be a positive number"; return null; }
                return (new VideoZoomPoint(xh, xl, x2, x3, yh, yl, y2, y3, z, _owner.Current.FractalType), null);
        }
    }

    /// <summary>Fill CX / CY / Zoom from pasted text: three values separated by spaces,
    /// commas, semicolons or new lines, optionally labelled (<c>cx=… cy=… zoom=…</c>).
    /// CX / CY may use pipe limb notation (<c>hi|lo|x2|x3</c>). Returns false and changes
    /// nothing when the text doesn't hold all three.</summary>
    public bool PasteCoordinates(string? text)
    {
        if (!VideoZoomViewModel.TryParsePastedView(text, out string cx, out string cy, out string zoom)) return false;
        _cxText = cx; _cyText = cy; _zoomText = zoom;
        this.RaisePropertyChanged(nameof(CXText));
        this.RaisePropertyChanged(nameof(CYText));
        this.RaisePropertyChanged(nameof(ZoomText));
        if (!IsCoordinates) KindIndex = KindCoordinates - (_isOrigin ? 0 : 1);
        else _owner.EndpointChanged(this);
        return true;
    }

    /// <summary>Per-side thumbnail generation (debounce / stale-drop).</summary>
    internal int ThumbGen;

    internal void SetCoordinates(VideoZoomPoint p)
    {
        _cxText = QdCoordCodec.FormatCoordSingle(p.CXHi, p.CXLo, p.CX2, p.CX3);
        _cyText = QdCoordCodec.FormatCoordSingle(p.CYHi, p.CYLo, p.CY2, p.CY3);
        _zoomText = p.Zoom.ToString("G6", CultureInfo.InvariantCulture);
    }

    private void RaiseShape()
    {
        this.RaisePropertyChanged(nameof(Kind));
        this.RaisePropertyChanged(nameof(IsRegion));
        this.RaisePropertyChanged(nameof(IsCoordinates));
        _owner.EndpointChanged(this);
    }

    internal void RaiseResolved()
    {
        this.RaisePropertyChanged(nameof(Summary));
        this.RaisePropertyChanged(nameof(Detail));
    }
}

public sealed class VideoZoomViewModel : ViewModelBase, IClosableDialog
{
    public const double CustomSecondsMin = 0.5;
    public const double CustomSecondsMax = 300.0;
    public const int ThumbWidth = 192, ThumbHeight = 108;

    /// <summary>Preset speeds in seconds (index 0..2); index 3 = Custom.</summary>
    public static readonly double[] SpeedSeconds = { 15.0, 8.0, 4.0 };
    public static readonly IReadOnlyList<string> SpeedLabels = new[] { "Slow (15 s)", "Medium (8 s)", "Fast (4 s)", "Custom" };
    public static readonly IReadOnlyList<string> MotionLabels = new[]
    {
        "Auto (per fractal family)", "Zoom (3D: camera fly-in)", "Hold (static frame)",
        "Ken-Burns (pan + zoom the frame)", "Sweep (Logistic / Acid Warp / Billiard Rays)",
        "Julia morph (fly through a region's saved path)",   // #1438
    };

    private readonly Dictionary<string, VideoZoomRegion> _regions;
    private readonly VideoZoomChoices _choices;
    private readonly Func<VideoZoomThumbRequest, int, int, uint[]?>? _thumbs;
    private readonly double _zoomCap;
    private bool _swapped;
    private int _speedIndex;
    private string _customSecondsText;
    private bool _constantRate;
    private int _motionIndex;
    private decimal _orbit;
    private bool _themeFade;
    private decimal _themesPerZoom;
    private bool _useRegionWatermark;
    private string _error = "";

    public event EventHandler<bool>? CloseRequested;

    /// <param name="current">The live view (default target).</param>
    /// <param name="classic">The classic full view (default start, reverse end).</param>
    /// <param name="regions">Regions the form can use, in display order.</param>
    /// <param name="zoomCap">Deepest target zoom (Ultra); deeper targets are clamped.</param>
    /// <param name="choices">Session memory; the form writes its choices back on Start / Slideshow.</param>
    /// <param name="thumbnails">Off-screen renderer for the From / To cards (null = no thumbnails).</param>
    public VideoZoomViewModel(VideoZoomPoint current, VideoZoomPoint classic,
        IEnumerable<VideoZoomRegion> regions, double zoomCap, VideoZoomChoices? choices = null,
        Func<VideoZoomThumbRequest, int, int, uint[]?>? thumbnails = null)
    {
        Current = current ?? throw new ArgumentNullException(nameof(current));
        Classic = classic ?? throw new ArgumentNullException(nameof(classic));
        var list = (regions ?? Enumerable.Empty<VideoZoomRegion>()).ToList();
        _regions = new Dictionary<string, VideoZoomRegion>(StringComparer.Ordinal);
        foreach (var r in list) _regions.TryAdd(r.Name, r);
        RegionNames = _regions.Keys.ToList();
        _zoomCap = zoomCap > 0 ? zoomCap : double.MaxValue;
        _choices = choices ?? new VideoZoomChoices();
        _thumbs = thumbnails;

        Origin = new VideoZoomEndpointViewModel(this, isOrigin: true);
        Target = new VideoZoomEndpointViewModel(this, isOrigin: false);
        // Coordinates start as the current view, so switching To ▸ Coordinates
        // edits the live location instead of a blank form (QD limbs kept, #827).
        Target.SetCoordinates(current);
        Origin.SetCoordinates(current);

        _suspend = true;
        Origin.RegionName = ValidRegion(_choices.FromRegion);
        Target.RegionName = ValidRegion(_choices.ToRegion);
        Origin.KindIndex = Math.Clamp(_choices.FromKind, 0, VideoZoomEndpointViewModel.OriginKinds.Count - 1);
        Target.KindIndex = Math.Clamp(_choices.ToKind, 0, VideoZoomEndpointViewModel.TargetKinds.Count - 1);
        _swapped = _choices.Swapped;
        Origin.IsLocked = _swapped;
        _speedIndex = Math.Clamp(_choices.SpeedIndex, 0, SpeedLabels.Count - 1);
        _customSecondsText = _choices.CustomSeconds.ToString("0.##", CultureInfo.InvariantCulture);
        _constantRate = _choices.ConstantRate;
        _motionIndex = VideoMotionPlan.FormIndex(_choices.Motion);
        _orbit = (decimal)_choices.OrbitDegrees;
        _themeFade = _choices.ThemeFade;
        _themesPerZoom = Math.Clamp(_choices.ThemesPerZoom, 2, 12);
        _useRegionWatermark = _choices.UseRegionWatermark;
        _suspend = false;

        SwapCommand = ReactiveCommand.Create(Swap);
        StartCommand = ReactiveCommand.Create(() => Finish(slideshow: false));
        SlideshowCommand = ReactiveCommand.Create(() => Finish(slideshow: true));
        CancelCommand = ReactiveCommand.Create(() => CloseRequested?.Invoke(this, false));

        Refresh(Origin);
        Refresh(Target);
    }

    private bool _suspend;

    public VideoZoomPoint Current { get; }
    public VideoZoomPoint Classic { get; }

    /// <summary>The current view as a zoom target: floored at zoom 100 so "classic →
    /// current" from a near-classic view still zooms in (the old dialog's default, #827).</summary>
    public VideoZoomPoint CurrentAsTarget => Current.Zoom >= 100 ? Current : Current with { Zoom = 100 };
    public IReadOnlyList<string> RegionNames { get; }

    /// <summary>The start side of a forward zoom (Classic / Current / Region).</summary>
    public VideoZoomEndpointViewModel Origin { get; }
    /// <summary>The destination of a forward zoom (Current / Region / Coordinates).</summary>
    public VideoZoomEndpointViewModel Target { get; }

    /// <summary>Left card: where the video starts (the target when swapped).</summary>
    public VideoZoomEndpointViewModel StartCard => _swapped ? Target : Origin;
    /// <summary>Right card: where the video ends (the classic view when swapped).</summary>
    public VideoZoomEndpointViewModel EndCard => _swapped ? Origin : Target;

    /// <summary>⇄ — zoom out from the target to the classic full view (was "Reverse zoom").</summary>
    public bool IsSwapped
    {
        get => _swapped;
        set
        {
            if (_swapped == value) return;
            this.RaiseAndSetIfChanged(ref _swapped, value);
            Origin.IsLocked = value;
            this.RaisePropertyChanged(nameof(StartCard));
            this.RaisePropertyChanged(nameof(EndCard));
            RaiseDepth();
        }
    }

    public ReactiveCommand<Unit, Unit> SwapCommand { get; }
    public ReactiveCommand<Unit, Unit> StartCommand { get; }
    public ReactiveCommand<Unit, Unit> SlideshowCommand { get; }
    public ReactiveCommand<Unit, Unit> CancelCommand { get; }

    private void Swap() => IsSwapped = !IsSwapped;

    // ── Depth bar ────────────────────────────────────────────────────────

    /// <summary>log10 of the deepest target zoom (the bar's full width).</summary>
    public double MaxDecades => Math.Log10(Math.Max(10.0, _zoomCap));

    /// <summary>log10 zoom at the start / end of the video (null when unresolved).</summary>
    public double? StartDecade => Decade(StartCard);
    public double? EndDecade => Decade(EndCard);

    private double? Decade(VideoZoomEndpointViewModel side)
    {
        var r = side.Resolve(out _);
        if (r == null) return null;
        return Math.Log10(Math.Min(Math.Max(r.Value.Point.Zoom, 1e-300), _zoomCap));
    }

    /// <summary>"10^-1 → 10^14 · 15 powers of ten".</summary>
    public string DepthText
    {
        get
        {
            if (StartDecade is not double a || EndDecade is not double b) return "Depth: —";
            double span = Math.Abs(b - a);
            string dir = b >= a ? "in" : "out";
            return $"Depth: 10^{a:0.#} → 10^{b:0.#} · zoom {dir} {span:0.#} power{(Math.Abs(span - 1) < 0.05 ? "" : "s")} of ten";
        }
    }

    /// <summary>Yellow note when the target is deeper than the Ultra cap.</summary>
    public string CapNote
    {
        get
        {
            var t = Target.Resolve(out _);
            return t is { } r && r.Point.Zoom > _zoomCap
                ? $"Deeper than the Ultra limit ({_zoomCap:G3}): the zoom stops there."
                : "";
        }
    }

    public bool HasCapNote => CapNote.Length > 0;

    /// <summary>Yellow note when a start region's type differs from the target's (the engine
    /// falls back to the classic view).</summary>
    public string TypeNote
    {
        get
        {
            if (Motion == VideoMotionMode.JuliaMorph)   // #1438
                return Target.Resolve(out _)?.Region is { HasMorphPath: true }
                    ? "Julia morph flies from the full view through the layers saved with the To region; From is not used."
                    : "Julia morph needs a To region saved with its morph path (Discover ▸ Julia morph ▸ Save). Without one this is a plain zoom; the slideshow plays only regions that have one.";
            if (_swapped || Origin.Kind != VideoZoomEndpointViewModel.KindRegion) return "";
            var o = Origin.Resolve(out _);
            var t = Target.Resolve(out _);
            if (o is not { } os || t is not { } ts) return "";
            return string.Equals(os.Point.FractalType, ts.Point.FractalType, StringComparison.OrdinalIgnoreCase)
                ? ""
                : $"The start region is {os.Point.FractalType} but the target is {ts.Point.FractalType}: the zoom starts from the classic view.";
        }
    }

    public bool HasTypeNote => TypeNote.Length > 0;

    private void RaiseDepth()
    {
        this.RaisePropertyChanged(nameof(StartDecade));
        this.RaisePropertyChanged(nameof(EndDecade));
        this.RaisePropertyChanged(nameof(DepthText));
        this.RaisePropertyChanged(nameof(CapNote));
        this.RaisePropertyChanged(nameof(HasCapNote));
        this.RaisePropertyChanged(nameof(TypeNote));
        this.RaisePropertyChanged(nameof(HasTypeNote));
    }

    // ── Timing / motion / themes ────────────────────────────────────────

    public IReadOnlyList<string> SpeedOptions => SpeedLabels;
    public IReadOnlyList<string> MotionOptions => MotionLabels;

    public int SpeedIndex
    {
        get => _speedIndex;
        set { if (value >= 0 && value < SpeedLabels.Count) { this.RaiseAndSetIfChanged(ref _speedIndex, value); this.RaisePropertyChanged(nameof(IsCustomSpeed)); } }
    }

    public bool IsCustomSpeed => _speedIndex == 3;

    public string CustomSecondsText
    {
        get => _customSecondsText;
        set => this.RaiseAndSetIfChanged(ref _customSecondsText, value ?? "");
    }

    public bool IsConstantRate { get => _constantRate; set => this.RaiseAndSetIfChanged(ref _constantRate, value); }

    public int MotionIndex
    {
        get => _motionIndex;
        set
        {
            if (value < 0 || value >= MotionLabels.Count) return;
            this.RaiseAndSetIfChanged(ref _motionIndex, value);
            this.RaisePropertyChanged(nameof(TypeNote));
            this.RaisePropertyChanged(nameof(HasTypeNote));
        }
    }

    private VideoMotionMode Motion => VideoMotionPlan.FormModes[_motionIndex];

    public decimal OrbitDegrees { get => _orbit; set => this.RaiseAndSetIfChanged(ref _orbit, Math.Clamp(value, -720m, 720m)); }

    public bool ThemeFade { get => _themeFade; set => this.RaiseAndSetIfChanged(ref _themeFade, value); }

    public decimal ThemesPerZoom { get => _themesPerZoom; set => this.RaiseAndSetIfChanged(ref _themesPerZoom, Math.Clamp(value, 2m, 12m)); }

    public bool UseRegionWatermark { get => _useRegionWatermark; set => this.RaiseAndSetIfChanged(ref _useRegionWatermark, value); }

    public string ErrorText
    {
        get => _error;
        private set { this.RaiseAndSetIfChanged(ref _error, value); this.RaisePropertyChanged(nameof(HasError)); }
    }

    public bool HasError => _error.Length > 0;

    /// <summary>Paste found no "cx cy zoom" in the clipboard.</summary>
    public void ReportPasteFailed()
        => ErrorText = "The clipboard doesn't hold a view: paste three values (CX, CY, zoom) or cx=… cy=… zoom=….";

    /// <summary>The request on Start / Slideshow; null on Cancel.</summary>
    public VideoZoomRequest? Result { get; private set; }

    private bool TryGetSeconds(out double seconds, out bool custom)
    {
        custom = _speedIndex == 3;
        if (!custom) { seconds = SpeedSeconds[_speedIndex]; return true; }
        return double.TryParse(_customSecondsText.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out seconds)
            && seconds >= CustomSecondsMin && seconds <= CustomSecondsMax;
    }

    /// <summary>Build the request (also used by tests). Null with <see cref="ErrorText"/> set
    /// when the form is incomplete.</summary>
    public VideoZoomRequest? BuildRequest(bool slideshow)
    {
        if (!TryGetSeconds(out double seconds, out bool custom))
        {
            ErrorText = $"Custom duration must be between {CustomSecondsMin} and {CustomSecondsMax:F0} seconds.";
            return null;
        }

        var prof = OutputProfileStore.Current;   // #2081 — record + video quality
        var req = new VideoZoomRequest
        {
            IsSlideshow = slideshow,
            IsReverse = _swapped,
            Record = prof.Record,
            Motion = Motion,
            OrbitDegrees = (double)_orbit,
            TaaSmoothing = prof.TaaSmoothing,
            BandDither = prof.BandDither,
            BandDitherStrength = prof.BandDitherStrength,
            IterCapMode = prof.IterCapMode,
            ThemeFadeEnabled = _themeFade,
            ThemesPerLeg = (int)Math.Round(_themesPerZoom),
        };

        if (slideshow)
        {
            // The slideshow walks its own regions: only timing / motion / themes apply.
            req.SlideshowSecondsOverride = custom ? seconds : null;
            req.IsConstantRate = _constantRate;
            req.UseRegionWatermark = _useRegionWatermark;
            ErrorText = "";
            return req;
        }

        var target = Target.Resolve(out string? err);
        if (target is not { } t)
        {
            ErrorText = "To: " + err;
            return null;
        }
        var p = t.Point;
        req.TargetCXHi = p.CXHi; req.TargetCXLo = p.CXLo; req.TargetCX2 = p.CX2; req.TargetCX3 = p.CX3;
        req.TargetCYHi = p.CYHi; req.TargetCYLo = p.CYLo; req.TargetCY2 = p.CY2; req.TargetCY3 = p.CY3;
        req.TargetZoom = Math.Min(p.Zoom, _zoomCap);
        req.TargetIterations = t.Region?.Iterations ?? 0;
        req.TargetQualityPresetName = t.Region?.QualityPresetName;
        req.TargetRegionName = t.Region?.Name;
        req.Seconds = seconds;

        if (!_swapped)
        {
            int kind = Origin.Kind;
            if (kind == VideoZoomEndpointViewModel.KindCurrent) req.StartFromCurrentView = true;
            else if (kind == VideoZoomEndpointViewModel.KindRegion)
            {
                if (Origin.Resolve(out string? oerr) is not { } o) { ErrorText = "From: " + oerr; return null; }
                req.StartRegionName = o.Region?.Name;
            }
        }
        ErrorText = "";
        return req;
    }

    private void Finish(bool slideshow)
    {
        var req = BuildRequest(slideshow);
        if (req == null) return;
        Result = req;
        SaveChoices();
        CloseRequested?.Invoke(this, true);
    }

    /// <summary>Write the form's choices back to the session memory.</summary>
    public void SaveChoices()
    {
        _choices.FromKind = Origin.KindIndex;
        _choices.FromRegion = Origin.RegionName;
        _choices.ToKind = Target.KindIndex;
        _choices.ToRegion = Target.RegionName;
        _choices.Swapped = _swapped;
        _choices.SpeedIndex = _speedIndex;
        if (double.TryParse(_customSecondsText, NumberStyles.Float, CultureInfo.InvariantCulture, out double cs)
            && cs >= CustomSecondsMin && cs <= CustomSecondsMax)
            _choices.CustomSeconds = cs;
        _choices.ConstantRate = _constantRate;
        _choices.Motion = Motion;
        _choices.OrbitDegrees = (double)_orbit;
        _choices.ThemeFade = _themeFade;
        _choices.ThemesPerZoom = (int)Math.Round(_themesPerZoom);
        _choices.UseRegionWatermark = _useRegionWatermark;
    }

    // ── Endpoint plumbing ───────────────────────────────────────────────

    internal VideoZoomRegion? FindRegion(string? name)
        => name != null && _regions.TryGetValue(name, out var r) ? r : null;

    private string? ValidRegion(string? name) => FindRegion(name) != null ? name : null;

    internal void EndpointChanged(VideoZoomEndpointViewModel side)
    {
        if (_suspend) return;
        Refresh(side);
    }

    private void Refresh(VideoZoomEndpointViewModel side)
    {
        side.RaiseResolved();
        RaiseDepth();
        QueueThumbnail(side);
    }

    private void QueueThumbnail(VideoZoomEndpointViewModel side)
    {
        if (_thumbs == null) return;
        var r = side.Resolve(out _);
        if (r is not { } res) { side.Thumbnail = null; return; }
        var req = new VideoZoomThumbRequest(res.Region?.Name, res.Point);
        int gen = Interlocked.Increment(ref side.ThumbGen);
        var render = _thumbs;
        _ = Task.Run(async () =>
        {
            // Debounce typing in the coordinate boxes.
            await Task.Delay(150).ConfigureAwait(false);
            if (Volatile.Read(ref side.ThumbGen) != gen) return;
            uint[]? px;
            try { px = render(req, ThumbWidth, ThumbHeight); }
            catch { px = null; }
            if (px == null || px.Length < ThumbWidth * ThumbHeight) return;
            Dispatcher.UIThread.Post(() =>
            {
                // Drop a stale render (the side changed since it was queued).
                var now = side.Resolve(out _);
                if (now is not { } n || new VideoZoomThumbRequest(n.Region?.Name, n.Point) != req) return;
                side.Thumbnail = FractalParamsViewModel.ToBitmap(px, ThumbWidth, ThumbHeight);
            });
        });
    }

    /// <summary>Parse pasted "cx cy zoom" text (see <see cref="VideoZoomEndpointViewModel.PasteCoordinates"/>).</summary>
    public static bool TryParsePastedView(string? text, out string cx, out string cy, out string zoom)
    {
        cx = cy = zoom = "";
        if (string.IsNullOrWhiteSpace(text)) return false;
        var tokens = text.Split(new[] { ' ', '\t', '\r', '\n', ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
                         .Select(t => t.Trim()).Where(t => t.Length > 0).ToList();

        // Labelled: cx=… cy=… zoom=… (also "cx:" / "re=" / "im=" / "z=").
        string? lx = null, ly = null, lz = null;
        var loose = new List<string>();
        for (int i = 0; i < tokens.Count; i++)
        {
            string t = tokens[i];
            int sep = t.IndexOfAny(new[] { '=', ':' });
            string key = sep > 0 ? t[..sep].ToLowerInvariant() : "";
            string val = sep > 0 ? t[(sep + 1)..] : t;
            if (sep > 0 && val.Length == 0 && i + 1 < tokens.Count) val = tokens[++i];   // "cx: -0.75"
            switch (key)
            {
                case "cx": case "x": case "re": case "real": lx = val; break;
                case "cy": case "y": case "im": case "imag": ly = val; break;
                case "zoom": case "z": case "mag": lz = val; break;
                default: if (sep <= 0) loose.Add(val); break;
            }
        }
        foreach (var v in loose)
        {
            if (lx == null) lx = v;
            else if (ly == null) ly = v;
            else if (lz == null) lz = v;
        }
        if (lx == null || ly == null || lz == null) return false;
        if (!QdCoordCodec.TryParseCoordAny(lx, out _, out _, out _, out _)) return false;
        if (!QdCoordCodec.TryParseCoordAny(ly, out _, out _, out _, out _)) return false;
        if (!double.TryParse(lz, NumberStyles.Float, CultureInfo.InvariantCulture, out double z) || !(z > 0)) return false;
        cx = lx; cy = ly; zoom = lz;
        return true;
    }
}
