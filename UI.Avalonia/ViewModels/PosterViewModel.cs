// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2085 — the Poster form (UI redesign board 30): Poster Print and Poster
// Preview (Ctrl+Shift+P) merged into one form with one Save path.
//
//   * Paper: one-click sizes (PaperSizes), W / H in in / cm / px with a ratio
//     lock, Portrait / Landscape swaps W and H, a "turn the picture" option.
//   * Print quality: 150 / 300 / 600 / custom DPI (stamped into the file).
//   * When the shapes differ: Fill (crop) / Show more / Fit with bars — the
//     PosterAspectMode values (#610), labelled by what they do.
//   * Preview: the real render runs only on "Render preview" (capped size, the
//     same request the export makes, framing mode included); the paper outline,
//     screen frame and cut bands are drawn live from PosterFraming.
//   * Read-out: pixels, megapixels, memory and (after a preview) time.
//
// The host (AvaloniaShellBootstrap) supplies the render, estimate and save
// delegates through PosterFormServices; UI.Avalonia does not reference Engine.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Reactive;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using FracturingFog.Imaging;
using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>A rendered preview: BGRA pixels as the file will look (turned when
/// the job turns), plus how long the render took.</summary>
public sealed record PosterPreviewPixels(uint[] Bgra, int Width, int Height, long ElapsedMs);

/// <summary>What the host provides the Poster form (#2085).</summary>
public sealed class PosterFormServices
{
    /// <summary>The on-screen size the poster is framed against.</summary>
    public Func<(int W, int H)> ScreenSize { get; init; } = () => (1920, 1080);
    /// <summary>Render a (small) job through the export path.</summary>
    public Func<PosterJob, CancellationToken, Task<PosterPreviewPixels?>>? RenderPreview { get; init; }
    /// <summary>Peak memory estimate for a job, in bytes.</summary>
    public Func<PosterJob, long>? EstimateBytes { get; init; }
    /// <summary>Memory available to the process, in bytes (0 = unknown).</summary>
    public Func<long>? AvailableBytes { get; init; }
    public IReadOnlyList<string> WatermarkNames { get; init; } = Array.Empty<string>();
    /// <summary>The saved watermark in use live, or null for the default.</summary>
    public string? WatermarkDefault { get; init; }
    public Action? EditWatermark { get; init; }
    /// <summary>Save picker + full render (the form closes first).</summary>
    public Action<PosterJob>? Render { get; init; }
    /// <summary>Seed the Command panel with this poster.</summary>
    public Action<PosterJob>? CopyCommand { get; init; }
    /// <summary>Turn preview pixels into an image (default: a WriteableBitmap).</summary>
    public Func<PosterPreviewPixels, Bitmap?> ToImage { get; init; } = p => FractalParamsViewModel.ToBitmap(p.Bgra, p.Width, p.Height);
}

/// <summary>One paper / screen size chip.</summary>
public sealed class PosterPresetItem : ViewModelBase
{
    private readonly PosterViewModel _owner;
    public PosterPresetItem(PosterViewModel owner, PaperPreset? preset)
    {
        _owner = owner;
        Preset = preset;
    }
    public PaperPreset? Preset { get; }
    public string Label => Preset?.Name ?? "Custom";
    public string Tip => Preset switch
    {
        null => "Your own size: type the width and height below.",
        { IsScreen: true } p => $"{p.W:0} × {p.H:0} px (a screen size; the DPI only sets the print size recorded in the file)",
        { Unit: PaperUnit.Cm } p => $"{p.W * 10:0} × {p.H * 10:0} mm",
        var p => $"{p.W:0.##} × {p.H:0.##} in",
    };
    public bool IsChecked
    {
        get => ReferenceEquals(_owner.SelectedPreset, Preset) && (Preset != null || _owner.IsCustomSize);
        set { if (value) _owner.ApplyPreset(Preset); Refresh(); }
    }
    internal void Refresh() => this.RaisePropertyChanged(nameof(IsChecked));
}

/// <summary>One "when the shapes differ" card.</summary>
public sealed class PosterModeItem : ViewModelBase
{
    private readonly PosterViewModel _owner;
    public PosterModeItem(PosterViewModel owner, PosterAspectMode mode)
    {
        _owner = owner;
        Mode = mode;
    }
    public PosterAspectMode Mode { get; }
    public string Label => PosterFraming.Label(Mode);
    public string Description => PosterFraming.Describe(Mode);
    public string Tip => Mode switch
    {
        PosterAspectMode.View => "View (#610): the zoom is lowered so your whole on-screen view fits; the longer side shows more fractal. Batch: --fit more.",
        PosterAspectMode.Letterbox => "Letterbox (#610 / #615): exactly your on-screen view, centred; the rest of the paper is the theme's out-of-bounds colour. Batch: --fit bars.",
        _ => "Aspect (#610): your zoom is carried over as it is; the paper's long side spans what your screen's long side spans. Batch: --fit crop (the default).",
    };
    public bool IsChecked
    {
        get => _owner.Mode == Mode;
        set { if (value) _owner.Mode = Mode; this.RaisePropertyChanged(); }
    }
    /// <summary>The screen frame on this card's thumbnail (paper-relative).</summary>
    public double FrameW => _owner.FrameFor(Mode).W;
    public double FrameH => _owner.FrameFor(Mode).H;
    public double PaperAspect => _owner.PaperAspect;
    internal void Refresh()
    {
        this.RaisePropertyChanged(nameof(IsChecked));
        this.RaisePropertyChanged(nameof(FrameW));
        this.RaisePropertyChanged(nameof(FrameH));
        this.RaisePropertyChanged(nameof(PaperAspect));
    }
}

public sealed class PosterViewModel : ViewModelBase, IClosableDialog
{
    /// <summary>The preview's longest side, in pixels.</summary>
    public const int PreviewCap = 1600;
    /// <summary>Above this share of the available memory the form warns.</summary>
    public const double MemoryWarnShare = 0.5;
    public const string DefaultWatermarkLabel = "Default (region + program)";

    private readonly PosterFormServices _services;
    private double _wIn = 24, _hIn = 36;   // canonical size, inches (portrait 24 × 36)
    private int _dpi = 300;
    private bool _customDpi;
    private PaperUnit _unit = PaperUnit.Inch;
    private PaperPreset? _preset;
    private bool _isCustomSize;
    private bool _ratioLock;
    private PosterAspectMode _mode;
    private bool _rotate;
    private string _format = "png";
    private string _watermark = DefaultWatermarkLabel;
    private bool _flatten;               // #1283
    private uint _flattenColor = 0xFFFFFFFFu;
    private bool _showFrame = true;
    private bool _zoom100;
    private Bitmap? _previewImage;
    private PosterJob? _previewJob;
    private int _previewW, _previewH;
    private long _previewMs;
    private bool _isRendering;
    private string _previewStatus = "";
    private CancellationTokenSource? _previewCts;

    public event EventHandler<bool>? CloseRequested;

    public PosterViewModel(PosterFormServices services, PosterAspectMode mode = PosterAspectMode.Aspect)
    {
        _services = services ?? throw new ArgumentNullException(nameof(services));
        _mode = mode;
        _preset = PaperSizes.All.FirstOrDefault(p => p.Name == "24 × 36 in");

        Presets = new ObservableCollection<PosterPresetItem>(
            PaperSizes.All.Select(p => new PosterPresetItem(this, p)).Append(new PosterPresetItem(this, null)));
        Modes = new[] { PosterAspectMode.Aspect, PosterAspectMode.View, PosterAspectMode.Letterbox }
            .Select(m => new PosterModeItem(this, m)).ToArray();
        UnitItems = new[]
        {
            new CommandSegmentItem("in", () => _unit == PaperUnit.Inch, () => Unit = PaperUnit.Inch),
            new CommandSegmentItem("cm", () => _unit == PaperUnit.Cm, () => Unit = PaperUnit.Cm),
            new CommandSegmentItem("px", () => _unit == PaperUnit.Px, () => Unit = PaperUnit.Px),
        };
        OrientationItems = new[]
        {
            new CommandSegmentItem("▯ Portrait", () => IsPortrait, () => IsPortrait = true),
            new CommandSegmentItem("▭ Landscape", () => !IsPortrait, () => IsPortrait = false),
        };
        DpiItems = new[]
        {
            new CommandSegmentItem("150", () => !_customDpi && _dpi == 150, () => SetDpi(150, false)),
            new CommandSegmentItem("300", () => !_customDpi && _dpi == 300, () => SetDpi(300, false)),
            new CommandSegmentItem("600", () => !_customDpi && _dpi == 600, () => SetDpi(600, false)),
            new CommandSegmentItem("Custom", () => _customDpi, () => SetDpi(_dpi, true)),
        };
        FormatItems = PosterJob.Formats
            .Select(f => new CommandSegmentItem(f.ToUpperInvariant(), () => _format == f, () => Format = f)).ToArray();
        ZoomItems = new[]
        {
            new CommandSegmentItem("Fit", () => !_zoom100, () => Zoom100 = false),
            new CommandSegmentItem("100%", () => _zoom100, () => Zoom100 = true),
        };

        WatermarkChoices = new[] { DefaultWatermarkLabel }.Concat(services.WatermarkNames).ToArray();
        if (!string.IsNullOrEmpty(services.WatermarkDefault) && WatermarkChoices.Contains(services.WatermarkDefault))
            _watermark = services.WatermarkDefault!;

        RenderPreviewCommand = ReactiveCommand.CreateFromTask(RenderPreviewAsync);
        RenderCommand = ReactiveCommand.Create(Render);
        CopyCommandCommand = ReactiveCommand.Create(() => _services.CopyCommand?.Invoke(Job()));
        CancelCommand = ReactiveCommand.Create(() => { CancelPreview(); CloseRequested?.Invoke(this, false); });
        EditWatermarkCommand = ReactiveCommand.Create(() => _services.EditWatermark?.Invoke());
        SwapCommand = ReactiveCommand.Create(() => { IsPortrait = !IsPortrait; });
    }

    // ── Collections ─────────────────────────────────────────────────────────
    public ObservableCollection<PosterPresetItem> Presets { get; }
    public IReadOnlyList<PosterModeItem> Modes { get; }
    public IReadOnlyList<CommandSegmentItem> UnitItems { get; }
    public IReadOnlyList<CommandSegmentItem> OrientationItems { get; }
    public IReadOnlyList<CommandSegmentItem> DpiItems { get; }
    public IReadOnlyList<CommandSegmentItem> FormatItems { get; }
    public IReadOnlyList<CommandSegmentItem> ZoomItems { get; }
    public IReadOnlyList<string> WatermarkChoices { get; }

    // ── Commands ────────────────────────────────────────────────────────────
    public ReactiveCommand<Unit, Unit> RenderPreviewCommand { get; }
    public ReactiveCommand<Unit, Unit> RenderCommand { get; }
    public ReactiveCommand<Unit, Unit> CopyCommandCommand { get; }
    public ReactiveCommand<Unit, Unit> CancelCommand { get; }
    public ReactiveCommand<Unit, Unit> EditWatermarkCommand { get; }
    public ReactiveCommand<Unit, Unit> SwapCommand { get; }

    // ── Paper ───────────────────────────────────────────────────────────────
    public PaperPreset? SelectedPreset => _preset;
    public bool IsCustomSize => _isCustomSize;

    /// <summary>Pick a size chip (null = Custom: keep the size, mark it custom).
    /// Paper keeps the current orientation; a screen size is landscape.</summary>
    public void ApplyPreset(PaperPreset? preset)
    {
        _preset = preset;
        _isCustomSize = preset == null;
        if (preset != null)
        {
            if (preset.IsScreen)
            {
                _wIn = preset.W / _dpi;
                _hIn = preset.H / _dpi;
                if (_unit != PaperUnit.Px) _unit = PaperUnit.Px;
            }
            else
            {
                var (w, h) = preset.Inches;
                bool portrait = IsPortrait;
                (_wIn, _hIn) = portrait ? (Math.Min(w, h), Math.Max(w, h)) : (Math.Max(w, h), Math.Min(w, h));
                if (_unit == PaperUnit.Px) _unit = preset.Unit;
            }
        }
        RaiseAllChanged();
    }

    public PaperUnit Unit
    {
        get => _unit;
        set { if (_unit == value) return; _unit = value; RaiseAllChanged(); }
    }

    public string UnitSuffix => _unit switch { PaperUnit.Cm => "cm", PaperUnit.Px => "px", _ => "in" };
    public string ValueFormat => _unit == PaperUnit.Px ? "0" : "0.##";
    public decimal ValueIncrement => _unit switch { PaperUnit.Px => 100m, PaperUnit.Cm => 1m, _ => 0.5m };

    private double ToUnit(double inches) => _unit switch
    {
        PaperUnit.Cm => Math.Round(inches * PaperSizes.CmPerInch, 2),
        PaperUnit.Px => Math.Round(inches * _dpi),
        _ => Math.Round(inches, 2),
    };

    private double FromUnit(double v) => _unit switch
    {
        PaperUnit.Cm => v / PaperSizes.CmPerInch,
        PaperUnit.Px => v / _dpi,
        _ => v,
    };

    /// <summary>The width box, in the current unit.</summary>
    public decimal? WidthValue
    {
        get => (decimal)ToUnit(_wIn);
        set => SetSide(value, width: true);
    }

    /// <summary>The height box, in the current unit.</summary>
    public decimal? HeightValue
    {
        get => (decimal)ToUnit(_hIn);
        set => SetSide(value, width: false);
    }

    private void SetSide(decimal? value, bool width)
    {
        if (value is not { } v || v <= 0) return;
        double inches = FromUnit((double)v);
        double old = width ? _wIn : _hIn;
        if (Math.Abs(ToUnit(old) - (double)v) < 1e-9) return;   // echo of our own value
        if (_ratioLock && old > 0)
        {
            double k = inches / old;
            if (width) { _wIn = inches; _hIn *= k; } else { _hIn = inches; _wIn *= k; }
        }
        else if (width) _wIn = inches;
        else _hIn = inches;
        _preset = null;
        _isCustomSize = true;
        RaiseAllChanged();
    }

    public bool RatioLock
    {
        get => _ratioLock;
        set => this.RaiseAndSetIfChanged(ref _ratioLock, value);
    }

    /// <summary>Taller than wide (a square counts as portrait).</summary>
    public bool IsPortrait
    {
        get => _hIn >= _wIn;
        set
        {
            if (value == IsPortrait || Math.Abs(_wIn - _hIn) < 1e-9) return;
            (_wIn, _hIn) = (_hIn, _wIn);
            RaiseAllChanged();
        }
    }

    /// <summary>Turn the picture 90° clockwise (render landscape, save portrait or
    /// the reverse): the legacy Portrait rotate (#190). Batch: --rotate.</summary>
    public bool Rotate
    {
        get => _rotate;
        set { if (_rotate == value) return; _rotate = value; RaiseAllChanged(); }
    }

    // ── Print quality ──────────────────────────────────────────────────────
    public int Dpi => _dpi;
    public bool IsCustomDpi => _customDpi;

    /// <summary>The custom DPI box (also shows the preset DPI).</summary>
    public decimal? DpiValue
    {
        get => _dpi;
        set
        {
            if (value is not { } v) return;
            int d = (int)Math.Clamp(Math.Round(v), 1, 9600);
            if (d == _dpi) return;
            SetDpi(d, d is not (150 or 300 or 600));
        }
    }

    /// <summary>Change the DPI. Paper keeps its physical size (more or fewer
    /// pixels); a screen size keeps its pixels (the print size changes).</summary>
    public void SetDpi(int dpi, bool custom)
    {
        dpi = Math.Clamp(dpi, 1, 9600);
        if (_preset is { IsScreen: true } || _unit == PaperUnit.Px)
        {
            int pw = PixelWidth, ph = PixelHeight;
            _dpi = dpi;
            _wIn = pw / (double)dpi;
            _hIn = ph / (double)dpi;
        }
        else _dpi = dpi;
        _customDpi = custom;
        RaiseAllChanged();
    }

    // ── Framing ─────────────────────────────────────────────────────────────
    public PosterAspectMode Mode
    {
        get => _mode;
        set { if (_mode == value) return; _mode = value; RaiseAllChanged(); }
    }

    // ── Output ──────────────────────────────────────────────────────────────
    public int PixelWidth => Math.Max(1, (int)Math.Round(_wIn * _dpi));
    public int PixelHeight => Math.Max(1, (int)Math.Round(_hIn * _dpi));
    public double Megapixels => (double)PixelWidth * PixelHeight / 1e6;

    public string Format
    {
        get => _format;
        set { if (_format == value || !PosterJob.Formats.Contains(value)) return; _format = value; RaiseAllChanged(); }
    }

    public string Watermark
    {
        get => _watermark;
        set { if (value == null || _watermark == value) return; _watermark = value; RaiseAllChanged(); }
    }

    /// <summary>#1283: flatten see-through pixels over <see cref="FlattenHex"/>. Batch: --flatten.</summary>
    public bool Flatten
    {
        get => _flatten;
        set { if (_flatten == value) return; _flatten = value; RaiseAllChanged(); }
    }

    /// <summary>The flatten colour as "RRGGBB" (white to start with).</summary>
    public string FlattenHex
    {
        get => (_flattenColor & 0xFFFFFF).ToString("X6", CultureInfo.InvariantCulture);
        set
        {
            // The picker writes "" for its default colour (HexColorConverter).
            uint c = 0xFFFFFFFFu;
            if (!string.IsNullOrWhiteSpace(value) && !FracturingFog.Batch.BatchOptions.TryParseHexColor(value, out c)) return;
            c |= 0xFF000000u;
            if (c == _flattenColor) return;
            _flattenColor = c;
            RaiseAllChanged();
        }
    }

    /// <summary>The job these settings describe.</summary>
    public PosterJob Job()
    {
        var (sw, sh) = _services.ScreenSize();
        return new PosterJob(PixelWidth, PixelHeight, _rotate, _mode, sw, sh,
            _watermark == DefaultWatermarkLabel ? null : _watermark, _format, _dpi,
            _flatten ? _flattenColor : null);
    }

    public string OutputText => FormattableString.Invariant($"{PixelWidth:N0} × {PixelHeight:N0} px · {Megapixels:0.0} MP")
        + (_rotate ? FormattableString.Invariant($" (rendered {PixelHeight:N0} × {PixelWidth:N0}, turned)") : "");

    public string PrintSizeText => _unit == PaperUnit.Cm
        ? FormattableString.Invariant($"{_wIn * PaperSizes.CmPerInch:0.#} × {_hIn * PaperSizes.CmPerInch:0.#} cm at {_dpi} DPI")
        : FormattableString.Invariant($"{_wIn:0.##} × {_hIn:0.##} in at {_dpi} DPI");

    public long EstimatedBytes => _services.EstimateBytes?.Invoke(Job()) ?? 0;

    public string MemoryText
    {
        get
        {
            long b = EstimatedBytes;
            if (b <= 0) return "unknown";
            long avail = _services.AvailableBytes?.Invoke() ?? 0;
            string s = FormattableString.Invariant($"≈ {b / 1073741824.0:0.0} GB working set");
            return avail > 0 ? s + FormattableString.Invariant($" (of ~{avail / 1073741824.0:0.0} GB free)") : s;
        }
    }

    /// <summary>From the last preview: its time scaled by the pixel count.</summary>
    public string TimeText
    {
        get
        {
            if (_previewJob == null || _previewMs <= 0 || _previewW <= 0) return "render a preview to estimate";
            double scale = (double)PixelWidth * PixelHeight / ((double)_previewW * _previewH);
            double sec = _previewMs / 1000.0 * scale;
            string t = sec < 90 ? FormattableString.Invariant($"{sec:0} s") : sec < 5400 ? FormattableString.Invariant($"{sec / 60:0} min") : FormattableString.Invariant($"{sec / 3600:0.0} h");
            return "≈ " + t + " at this iteration count (scaled from the preview)";
        }
    }

    public bool HasMemoryWarning
    {
        get
        {
            long b = EstimatedBytes, avail = _services.AvailableBytes?.Invoke() ?? 0;
            return b > 0 && avail > 0 && b > MemoryWarnShare * avail;
        }
    }

    public string MemoryWarning => HasMemoryWarning
        ? FormattableString.Invariant($"⚠ {Megapixels:0} MP may need about {EstimatedBytes / 1073741824.0:0.0} GB, more than half the memory free. ")
          + "Lower the print quality (300 DPI is plenty for a wall poster) or the size; tiled rendering for very large posters is #191."
        : "";

    // ── Preview ─────────────────────────────────────────────────────────────
    /// <summary>The paper's width / height (saved orientation).</summary>
    public double PaperAspect => (double)PixelWidth / PixelHeight;

    /// <summary>The screen frame for a mode, relative to the paper (1 = the paper's
    /// side). Larger than 1 = that part of the view is cut.</summary>
    public (double W, double H) FrameFor(PosterAspectMode mode)
    {
        var (sw, sh) = _services.ScreenSize();
        var (rw, rh) = PosterFraming.RenderSize(PixelWidth, PixelHeight, _rotate);
        var (fw, fh) = PosterFraming.ScreenFrame(sw, sh, rw, rh, mode);
        double nx = fw / rw, ny = fh / rh;
        return _rotate ? (ny, nx) : (nx, ny);   // the turn rotates the frame with the picture
    }

    public double FrameW => FrameFor(_mode).W;
    public double FrameH => FrameFor(_mode).H;

    public string FrameLabel
    {
        get
        {
            var (sw, sh) = _services.ScreenSize();
            return $"your screen ({AspectName(sw, sh)})";
        }
    }

    internal static string AspectName(int w, int h)
    {
        if (w <= 0 || h <= 0) return "?";
        int g = Gcd(w, h);
        int a = w / g, b = h / g;
        if (a <= 32 && b <= 32) return $"{a}:{b}";
        return ((double)w / h).ToString("0.00", CultureInfo.InvariantCulture) + ":1";
    }

    private static int Gcd(int a, int b) { while (b != 0) (a, b) = (b, a % b); return a; }

    public bool ShowFrame
    {
        get => _showFrame;
        set => this.RaiseAndSetIfChanged(ref _showFrame, value);
    }

    public bool Zoom100
    {
        get => _zoom100;
        set
        {
            if (_zoom100 == value) return;
            this.RaiseAndSetIfChanged(ref _zoom100, value);
            foreach (var z in ZoomItems) z.Refresh();
        }
    }

    public Bitmap? PreviewImage
    {
        get => _previewImage;
        private set => this.RaiseAndSetIfChanged(ref _previewImage, value);
    }

    public int PreviewPixelWidth => _previewW;
    public int PreviewPixelHeight => _previewH;
    public bool HasPreview => _previewImage != null || _previewJob != null;

    public bool IsRendering
    {
        get => _isRendering;
        private set => this.RaiseAndSetIfChanged(ref _isRendering, value);
    }

    /// <summary>True when the paper, turn, framing or screen changed since the
    /// preview was rendered (the watermark, DPI and format don't change pixels).</summary>
    public bool IsPreviewStale
    {
        get
        {
            if (_previewJob is not { } p) return false;
            var j = Job();
            var (pw, ph) = PreviewSize(j);
            return pw != p.Width || ph != p.Height || j.Rotate != p.Rotate || j.Fit != p.Fit
                   || j.FrameW != p.FrameW || j.FrameH != p.FrameH || j.Flatten != p.Flatten;
        }
    }

    public string PreviewStatus
    {
        get => _previewStatus;
        private set => this.RaiseAndSetIfChanged(ref _previewStatus, value);
    }

    public string StaleText => _previewJob == null
        ? "No preview yet: ⟳ Render preview draws the real export at up to 1600 px."
        : IsPreviewStale
            ? FormattableString.Invariant($"Preview {_previewW} × {_previewH} · settings changed since — ⟳ to refresh")
            : FormattableString.Invariant($"Preview {_previewW} × {_previewH} · {_previewMs / 1000.0:0.0} s · up to date");

    /// <summary>The capped preview size for a job (saved orientation).</summary>
    public static (int W, int H) PreviewSize(PosterJob job)
    {
        double s = Math.Min(1.0, PreviewCap / (double)Math.Max(job.Width, job.Height));
        return (Math.Max(16, (int)Math.Round(job.Width * s)), Math.Max(16, (int)Math.Round(job.Height * s)));
    }

    /// <summary>Render the preview through the export path, at the capped size.</summary>
    public async Task RenderPreviewAsync()
    {
        if (_services.RenderPreview is not { } render || IsRendering) return;
        var job = Job();
        var (pw, ph) = PreviewSize(job);
        var small = job with { Width = pw, Height = ph };
        CancelPreview();
        var cts = new CancellationTokenSource();
        _previewCts = cts;
        IsRendering = true;
        PreviewStatus = FormattableString.Invariant($"Rendering {pw} × {ph}…");
        try
        {
            var px = await render(small, cts.Token);
            if (px == null || cts.IsCancellationRequested) { PreviewStatus = "Preview cancelled."; return; }
            PreviewImage = _services.ToImage(px);
            _previewJob = small;
            _previewW = px.Width;
            _previewH = px.Height;
            _previewMs = px.ElapsedMs;
            PreviewStatus = "";
        }
        catch (OperationCanceledException) { PreviewStatus = "Preview cancelled."; }
        catch (Exception ex) { PreviewStatus = "Preview failed: " + ex.Message; }
        finally
        {
            if (ReferenceEquals(_previewCts, cts)) _previewCts = null;
            cts.Dispose();
            IsRendering = false;
            RaisePreview();
        }
    }

    /// <summary>Record a preview made elsewhere (tests, or a host that renders
    /// before the form opens).</summary>
    public void SetPreview(PosterJob smallJob, int w, int h, long ms, Bitmap? image)
    {
        _previewJob = smallJob;
        _previewW = w;
        _previewH = h;
        _previewMs = ms;
        PreviewImage = image;
        RaisePreview();
    }

    private void CancelPreview()
    {
        try { _previewCts?.Cancel(); } catch (ObjectDisposedException) { }
    }

    private void Render()
    {
        CancelPreview();
        var job = Job();
        CloseRequested?.Invoke(this, true);
        _services.Render?.Invoke(job);
    }

    private void RaisePreview()
    {
        this.RaisePropertyChanged(nameof(HasPreview));
        this.RaisePropertyChanged(nameof(IsPreviewStale));
        this.RaisePropertyChanged(nameof(StaleText));
        this.RaisePropertyChanged(nameof(TimeText));
        this.RaisePropertyChanged(nameof(PreviewPixelWidth));
        this.RaisePropertyChanged(nameof(PreviewPixelHeight));
    }

    /// <summary>Raise everything that depends on the settings.</summary>
    private void RaiseAllChanged()
    {
        foreach (var n in new[]
                 {
                     nameof(WidthValue), nameof(HeightValue), nameof(Unit), nameof(UnitSuffix), nameof(ValueFormat),
                     nameof(ValueIncrement), nameof(IsPortrait), nameof(Rotate), nameof(Dpi), nameof(DpiValue),
                     nameof(IsCustomDpi), nameof(Mode), nameof(PixelWidth), nameof(PixelHeight), nameof(Megapixels),
                     nameof(Format), nameof(Watermark), nameof(Flatten), nameof(FlattenHex), nameof(OutputText), nameof(PrintSizeText), nameof(MemoryText),
                     nameof(TimeText), nameof(HasMemoryWarning), nameof(MemoryWarning), nameof(PaperAspect),
                     nameof(FrameW), nameof(FrameH), nameof(IsPreviewStale), nameof(StaleText), nameof(IsCustomSize),
                 })
            this.RaisePropertyChanged(n);
        foreach (var p in Presets) p.Refresh();
        foreach (var m in Modes) m.Refresh();
        foreach (var s in UnitItems) s.Refresh();
        foreach (var s in OrientationItems) s.Refresh();
        foreach (var s in DpiItems) s.Refresh();
        foreach (var s in FormatItems) s.Refresh();
    }
}
