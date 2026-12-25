// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2076: the Special template's tabs and the Julibrot Pair field gallery. Julibrot
// Pair gets Field · Seeds & map · Overlays · Quality; the other Special types
// (Math Plane, Precision Field, …) keep one Settings tab. The Field tab shows the
// 41 DualOrbitField values as tiles in six groups, each tile the field rendered
// small with the current view (the host's off-screen renderer, one tile at a time,
// only for the group on screen), then the colour mode and the settings the chosen
// field reads.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

using Avalonia.Media.Imaging;
using Avalonia.Threading;

using FracturingFog.Models;

using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>One group of Julibrot Pair fields in the gallery (#2076).</summary>
public sealed record DualOrbitFieldGroup(string Name, IReadOnlyList<DualOrbitField> Fields)
{
    public override string ToString() => $"{Name} · {Fields.Count}";
}

/// <summary>One Julibrot Pair field as a gallery tile, with its thumbnail once rendered (#2076).</summary>
public sealed class DualOrbitFieldTile : ReactiveObject
{
    public DualOrbitFieldTile(DualOrbitField field) => Field = field;

    public DualOrbitField Field { get; }
    public string Name => Field.ToString();

    private Bitmap? _thumbnail;
    /// <summary>The field rendered small; null until the background render finishes
    /// (or when the host has no renderer).</summary>
    public Bitmap? Thumbnail { get => _thumbnail; set => this.RaiseAndSetIfChanged(ref _thumbnail, value); }

    public override string ToString() => Name;
}

public sealed partial class FractalParamsViewModel
{
    // ── Special tabs ────────────────────────────────────────────────────────

    public bool SpFieldTab => IsDualOrbitEscape;
    public bool SpSeedsTab => IsDualOrbitEscape;
    public bool SpOverlaysTab => IsDualOrbitEscape;
    public bool SpQualityTab => IsDualOrbitEscape;

    /// <summary>#1814: Julibrot Pair's adaptive anti-aliasing rows (its Quality tab).</summary>
    public bool SpQualityAdaptiveAa => SpQualityTab && IsAdaptiveAa2D;

    /// <summary>The other Special types keep their rows on one Settings tab.</summary>
    public bool SpSettingsTab => Template == ParamsTemplate.Special && !IsDualOrbitEscape;

    /// <summary>Interior alpha for a Special type other than Julibrot Pair (the
    /// equation editors' types, should their form be opened here).</summary>
    public bool SpSettingsInteriorAlpha => SpSettingsTab && IsInteriorAlphaApplicable;
    public bool SpSettingsAdaptiveAa => SpSettingsTab && IsAdaptiveAa2D;

    /// <summary>A Special type with nothing on its Settings tab (it says so).</summary>
    public bool SpSettingsEmpty => SpSettingsTab && !IsMathPlane && !IsPrecisionField
        && !SpSettingsInteriorAlpha && !SpSettingsAdaptiveAa;

    // ── Julibrot Pair: field groups ─────────────────────────────────────────

    /// <summary>The gallery groups. A first pass on board 20, checked against the field
    /// definitions (Enums.cs): GreenRatio and MidpointResidual read the escape
    /// potentials / escape points, so they sit with escape and timing; ItineraryAgreement
    /// and BinaryXor read which side of the real axis each orbit is on, so they sit with
    /// the angle fields. Every field is in exactly one group.</summary>
    public static readonly IReadOnlyList<DualOrbitFieldGroup> DualOrbitFieldGroups = new DualOrbitFieldGroup[]
    {
        new("Escape & timing", new[]
        {
            DualOrbitField.EscapeSeparation, DualOrbitField.DeltaN, DualOrbitField.EscapeTimeZ,
            DualOrbitField.EscapeTimeC, DualOrbitField.GreenRatio, DualOrbitField.MidpointResidual,
            DualOrbitField.DivergenceTime, DualOrbitField.ClosestApproach, DualOrbitField.ClosestApproachIndex,
        }),
        new("Angles & winding", new[]
        {
            DualOrbitField.DualOrbitAngle, DualOrbitField.ExternalAngleDelta, DualOrbitField.FinalAngleDelta,
            DualOrbitField.PairWinding, DualOrbitField.ItineraryAgreement, DualOrbitField.BinaryXor,
            DualOrbitField.PhaseLag, DualOrbitField.PhaseLagFraction, DualOrbitField.CyclePeriod,
        }),
        new("Stability", new[]
        {
            DualOrbitField.SecantLyapunov, DualOrbitField.MidpointPerturbation, DualOrbitField.Ftle,
            DualOrbitField.JacobianAnisotropy, DualOrbitField.UncertaintyExponent, DualOrbitField.BasinEntropy,
        }),
        new("Traps & stripes", new[]
        {
            DualOrbitField.TrapZ, DualOrbitField.TrapC, DualOrbitField.TrapDelta,
            DualOrbitField.StripeZ, DualOrbitField.StripeC, DualOrbitField.StripeInterference,
            DualOrbitField.TiaZ, DualOrbitField.TiaC,
        }),
        new("Themes & outlines", new[]
        {
            DualOrbitField.OrbitThemeZ, DualOrbitField.OrbitThemeC, DualOrbitField.DistanceZ,
            DualOrbitField.DistanceC, DualOrbitField.DualOutline,
        }),
        new("Path interference", new[]
        {
            DualOrbitField.PathInterference, DualOrbitField.PathInterferencePhase,
            DualOrbitField.PathInterferenceDomain, DualOrbitField.PathInterferenceDetections,
        }),
    };

    public IReadOnlyList<DualOrbitFieldGroup> FieldGroups => DualOrbitFieldGroups;

    public static DualOrbitFieldGroup GroupOf(DualOrbitField f)
        => DualOrbitFieldGroups.First(g => g.Fields.Contains(f));

    private DualOrbitFieldGroup? _fieldGroup;

    /// <summary>The group on screen; at first the one holding the current field.</summary>
    public DualOrbitFieldGroup SelectedFieldGroup
    {
        get => _fieldGroup ??= GroupOf(DualOrbitField);
        set
        {
            if (value == null || ReferenceEquals(value, SelectedFieldGroup)) return;
            _fieldGroup = value;
            _fieldTiles = null;
            this.RaisePropertyChanged();
            this.RaisePropertyChanged(nameof(FieldTiles));
            this.RaisePropertyChanged(nameof(SelectedFieldTile));
        }
    }

    private IReadOnlyList<DualOrbitFieldTile>? _fieldTiles;

    /// <summary>The tiles of the group on screen (built, and their thumbnails queued,
    /// when the group is first shown).</summary>
    public IReadOnlyList<DualOrbitFieldTile> FieldTiles
    {
        get
        {
            if (_fieldTiles != null) return _fieldTiles;
            _fieldTiles = SelectedFieldGroup.Fields.Select(f => new DualOrbitFieldTile(f)).ToList();
            QueueFieldThumbnails();
            return _fieldTiles;
        }
    }

    /// <summary>The tile of the current field (null when the field is in another group);
    /// setting it measures that field.</summary>
    public DualOrbitFieldTile? SelectedFieldTile
    {
        get => FieldTiles.FirstOrDefault(t => t.Field == DualOrbitField);
        set
        {
            if (value == null || value.Field == DualOrbitField) return;
            DualOrbitField = value.Field;
            this.RaisePropertyChanged();
        }
    }

    // ── Julibrot Pair: what the Field tab shows for the chosen field ─────────

    /// <summary>Ratio span is read by GreenRatio only (DualOrbitEscapeCalculator).</summary>
    public bool IsDualOrbitGreenRatioField => IsDualOrbitEscape && IsDualOrbitFieldMode
        && DualOrbitField == DualOrbitField.GreenRatio;

    /// <summary>The chosen field has rows of its own on the Field tab.</summary>
    public bool HasDualOrbitFieldSettings => IsDualOrbitEscape && (IsDualOrbitGreenRatioField
        || IsDualOrbitLyapunovField || IsDualOrbitDivergenceField || IsDualOrbitCategoricalField
        || IsDualOrbitTrapField || IsDualOrbitStripeField || IsDualOrbitDistanceField
        || IsDualOrbitInterferenceField || IsDualOrbitEnsembleField || IsDualOrbitUncertaintyField
        || IsDualOrbitFtleField || IsDualOrbitAnisotropyField || IsDualOrbitSmoothableField);

    /// <summary>The chosen field draws lines or dots set on the Overlays tab.</summary>
    public bool IsDualOrbitOverlayField => IsDualOrbitEscape && (IsDualOrbitOutline
        || IsDualOrbitInterferenceDomain || IsDualOrbitInterferenceDetections);

    /// <summary>The colour mode does not read the field.</summary>
    public bool IsDualOrbitNotFieldMode => IsDualOrbitEscape && !IsDualOrbitFieldMode;

    /// <summary>A line under the field settings: where else to look, or that there is nothing.</summary>
    public string DualOrbitFieldNote
    {
        get
        {
            if (!IsDualOrbitEscape) return "";
            if (!IsDualOrbitFieldMode)
                return $"Colour mode {DualOrbitColorMode} does not read the field. Choose Field under How to colour it to colour by {DualOrbitField}.";
            if (IsDualOrbitOverlayField)
                return $"{DualOrbitField} draws lines or dots: their settings are on the Overlays tab.";
            return HasDualOrbitFieldSettings ? "" : $"{DualOrbitField} has no settings of its own.";
        }
    }

    public bool HasDualOrbitFieldNote => DualOrbitFieldNote.Length > 0;

    /// <summary>The colour mode has rows of its own (layers, domain, bivariate, phase).</summary>
    public bool HasDualOrbitColourModeSettings => IsDualOrbitLayers || IsDualOrbitDomain
        || IsDualOrbitPalette2DMode || IsDualOrbitBivariateScaled || IsDualOrbitPhaseMod;

    /// <summary>Both c-seed coordinates are free (neither is an image axis, c ≠ s), so
    /// the map picker can move the seed.</summary>
    public bool DualOrbitCSeedPickable => IsDualOrbitEscape && DualOrbitCXEditable && DualOrbitCYEditable;

    private static readonly string[] s_pairFlags =
    {
        nameof(IsDualOrbitGreenRatioField), nameof(HasDualOrbitFieldSettings), nameof(IsDualOrbitOverlayField),
        nameof(IsDualOrbitNotFieldMode), nameof(DualOrbitFieldNote), nameof(HasDualOrbitFieldNote),
        nameof(HasDualOrbitColourModeSettings), nameof(DualOrbitCSeedPickable), nameof(SelectedFieldTile),
    };

    private void RaisePairDerived()
    {
        if (!IsDualOrbitEscape) return;
        foreach (var n in s_pairFlags) this.RaisePropertyChanged(n);
        // A field picked elsewhere (combo, preset, paste) brings its group on screen.
        if (_fieldGroup != null && !_fieldGroup.Fields.Contains(DualOrbitField))
            SelectedFieldGroup = GroupOf(DualOrbitField);
        ScheduleFieldThumbnailRefresh();
    }

    // ── Julibrot Pair: field thumbnails ─────────────────────────────────────

    public const int FieldThumbWidth = 120, FieldThumbHeight = 80;

    /// <summary>The live parameters measuring <paramref name="field"/> in Field mode, with
    /// the per-pixel budgets cut for a thumbnail (ensemble seeds, uncertainty levels,
    /// extra paths, detections) and the overlays a tile has no room for turned off.</summary>
    public FractalParameters FieldThumbnailParameters(DualOrbitField field)
    {
        var p = _p.Clone();
        p.DualOrbitColorMode = DualOrbitColorMode.Field;
        p.DualOrbitField = field;
        p.DualOrbitSplitHeight = false;
        p.DualOrbitLicSource = DualOrbitLicSource.Off;
        p.DualOrbitEnsembleN = Math.Min(p.DualOrbitEnsembleN, 16);
        p.DualOrbitUncertaintyLevels = Math.Min(p.DualOrbitUncertaintyLevels, 3);
        p.DualOrbitInterferencePaths = Math.Min(p.DualOrbitInterferencePaths, 4);
        p.DetectionCount = Math.Min(p.DetectionCount, 4000);
        return p;
    }

    /// <summary>What a field thumbnail depends on besides the field: the seeds, the map,
    /// the slice and the bailout (the view and theme are read by the host).</summary>
    private string PairSignature() => string.Join("|",
        _p.DualOrbitMap, _p.DualOrbitSliceAxes, _p.DualOrbitCEqualsS,
        _p.DualOrbitCSeedX.ToString("R", CultureInfo.InvariantCulture),
        _p.DualOrbitCSeedY.ToString("R", CultureInfo.InvariantCulture),
        _p.DualOrbitCSeedZ.ToString("R", CultureInfo.InvariantCulture),
        _p.DualOrbitSZ.ToString("R", CultureInfo.InvariantCulture),
        _p.DualOrbitSX.ToString("R", CultureInfo.InvariantCulture),
        _p.DualOrbitSY.ToString("R", CultureInfo.InvariantCulture),
        _p.DualOrbitBailout.ToString("R", CultureInfo.InvariantCulture));

    // Per form: thumbnails show this form's view, so they are not kept across opens.
    private readonly Dictionary<DualOrbitField, (string Sig, Bitmap Bmp)> _fieldThumbs = new();
    private readonly Queue<(DualOrbitFieldTile Tile, FractalParameters P, string Sig)> _thumbQueue = new();
    private bool _thumbWorkerRunning;
    private string? _queuedSig;
    private int _thumbDebounce;

    /// <summary>Show cached thumbnails for the tiles on screen and queue the rest (one
    /// render at a time on a background thread; a new group replaces the queue).</summary>
    private void QueueFieldThumbnails()
    {
        if (_fieldTiles == null || PresetThumbnailProvider is not { } render) return;
        string sig = PairSignature();
        _queuedSig = sig;
        lock (_thumbQueue)
        {
            _thumbQueue.Clear();
            foreach (var t in _fieldTiles)
            {
                if (_fieldThumbs.TryGetValue(t.Field, out var c) && c.Sig == sig) t.Thumbnail = c.Bmp;
                else _thumbQueue.Enqueue((t, FieldThumbnailParameters(t.Field), sig));
            }
            if (_thumbQueue.Count == 0 || _thumbWorkerRunning) return;
            _thumbWorkerRunning = true;
        }
        _ = Task.Run(() => RunThumbnailQueue(render));
    }

    private void RunThumbnailQueue(Func<FractalType, FractalParameters, int, int, uint[]?> render)
    {
        while (true)
        {
            (DualOrbitFieldTile Tile, FractalParameters P, string Sig) job;
            lock (_thumbQueue)
            {
                if (_thumbQueue.Count == 0) { _thumbWorkerRunning = false; return; }
                job = _thumbQueue.Dequeue();
            }
            uint[]? px;
            try { px = render(FractalType.JulibrotPair, job.P, FieldThumbWidth, FieldThumbHeight); }
            catch { px = null; }
            if (px == null || px.Length < FieldThumbWidth * FieldThumbHeight) continue;
            Dispatcher.UIThread.Post(() =>
            {
                var bmp = ToBitmap(px, FieldThumbWidth, FieldThumbHeight);
                _fieldThumbs[job.Tile.Field] = (job.Sig, bmp);
                job.Tile.Thumbnail = bmp;
            });
        }
    }

    /// <summary>After the seeds, map, slice or bailout change, re-render the tiles on
    /// screen once the edits pause (1.5 s), so a drag does not queue a render per step.</summary>
    private void ScheduleFieldThumbnailRefresh()
    {
        if (_fieldTiles == null || PresetThumbnailProvider == null || PairSignature() == _queuedSig) return;
        int ticket = ++_thumbDebounce;
        _ = Task.Delay(1500).ContinueWith(_ => Dispatcher.UIThread.Post(() =>
        {
            if (ticket == _thumbDebounce) QueueFieldThumbnails();
        }), TaskScheduler.Default);
    }
}
