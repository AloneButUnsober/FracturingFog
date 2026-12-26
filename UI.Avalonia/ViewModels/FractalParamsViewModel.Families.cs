// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2075: tab flags of the 3D raymarched, Orbit density, Generative and Billiards
// Params templates (ParamsFormRegistry.TabsOf) and the data their special
// controls draw: the Nebulabrot iteration bands, the generative preset gallery
// with its thumbnails, and the billiard table diagram. Thumbnails and the
// billiard scene come from the engine through static providers set by the shell
// bootstrap (UI.Avalonia does not reference Engine).

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;

using FracturingFog.Models;

using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>One preset of a generative type, with its thumbnail once rendered (#2075).</summary>
public sealed class PresetTile : ReactiveObject
{
    public PresetTile(string name) => Name = name;

    public string Name { get; }

    private Bitmap? _thumbnail;
    /// <summary>The preset rendered small; null until the background render finishes
    /// (or when the host has no renderer).</summary>
    public Bitmap? Thumbnail { get => _thumbnail; set => this.RaiseAndSetIfChanged(ref _thumbnail, value); }

    public override string ToString() => Name;
}

public sealed partial class FractalParamsViewModel
{
    // ── 3D raymarched: Shape · 4D slice · Quality · Mesh export ───────────

    /// <summary>Shape: the formula's own parameters and the camera.</summary>
    public bool RmShapeTab => IsMandelbulb || IsMandelbox || IsKifs || IsQuatJulia || IsQuatMandelbrot
        || IsBicomplexMandelbrot || IsCoquaternion || IsDualOrbitVolume || IsMirrorSpheres || IsKleinian
        || IsAmazingOctahedron;   // #2229

    /// <summary>4D slice: where the 3D cut sits in the fourth dimension.</summary>
    public bool RmSliceTab => IsQuatJulia || IsQuatMandelbrot || IsBicomplexMandelbrot || IsCoquaternion
        || IsDualOrbitVolume;

    /// <summary>Quality: DE iterations, step factors, march relaxation, anti-aliasing.</summary>
    public bool RmQualityTab => Template == ParamsTemplate.Raymarch3D;

    /// <summary>Mesh export: the marching-cubes OBJ / STL export.</summary>
    public bool RmMeshTab => CanExportMesh;

    /// <summary>The 4D slice dial applies (a single w coordinate on [-2, 2]).</summary>
    public bool HasSliceDial => IsQuatJulia || IsQuatMandelbrot || IsCoquaternion || IsBicomplexMandelbrot;

    // ── Orbit density: Sampling · Channels · Colour ─────────────────────────

    public bool ObSamplingTab => IsBuddhaBrot;
    public bool ObChannelsTab => BuddhaUsesBands || IsDualBuddhabrot;
    public bool ObColourTab => IsDualBuddhabrot;

    /// <summary>Iter low / mid split the orbits into three bands: the Nebulabrot types
    /// (R below low, G below mid, B up to high: BuddhaFamilyCalculator), and Dual
    /// Buddhabrot's outcome Nebulabrot. The plain Buddhabrot types add the bands back
    /// together, so the two limits do nothing there.</summary>
    public bool BuddhaUsesBands => FractalType is FractalType.Nebulabrot or FractalType.AntiNebulabrot
        || (IsDualBuddhabrot && _p.DualBuddhaNebula != DualBuddhaNebula.Off);

    /// <summary>The band colours (ARGB): the image's R / G / B channels for the
    /// Nebulabrots, the three channel colours for Dual Buddhabrot.</summary>
    public uint[] IterationBandColours => IsDualBuddhabrot
        ? new[] { _p.DualBuddhaColorZ, _p.DualBuddhaColorCB, _p.DualBuddhaColorCE }
        : new[] { 0xFFFF5050u, 0xFF50D050u, 0xFF5A82FFu };

    /// <summary>Letters drawn on the bands, so they never rely on colour alone.</summary>
    public string[] IterationBandLabels => IsDualBuddhabrot ? new[] { "1", "2", "3" } : new[] { "R", "G", "B" };

    // ── Generative: Preset · Shape · Growth / seed ──────────────────────────

    public bool GnPresetTab => IsIFS || IsLSystem || IsStrangeAttractor || IsFlame || IsIndrasPearls;
    public bool GnShapeTab => IsStrangeAttractor || IsPlasma || IsAcidWarp || IsFlame || IsApollonian
        || IsRandomTile || IsIndrasPearls;
    public bool GnGrowthTab => Template == ParamsTemplate.Generative;

    // ── Billiards: Table · Launch / sweep · Colour ──────────────────────────

    public bool BiTableTab => IsBilliardScene;
    public bool BiLaunchTab => IsBilliardScene;
    public bool BiColourTab => IsBilliardScene;

    // ── Rendering tab rows a tabbed 3D form places itself ───────────────────

    public bool RenderingMarchRelaxation => UsesMarchRelaxation && !FormPlacesSharedRows;
    public bool RenderingRaymarch3DAa => IsRaymarch3DAdaptiveAa && !FormPlacesSharedRows;
    public bool RenderingMeshExport => CanExportMesh && !FormPlacesSharedRows;

    private static readonly string[] s_familyFlags =
    {
        nameof(ObChannelsTab), nameof(BuddhaUsesBands), nameof(IterationBandColours), nameof(IterationBandLabels),
        nameof(SelectedPresetTile),
    };

    /// <summary>Re-evaluate the flags and pictures that follow a value rather than the type.</summary>
    private void RaiseFamilyDerived()
    {
        if (Template is not (ParamsTemplate.OrbitDensity or ParamsTemplate.Generative or ParamsTemplate.Billiards))
            return;
        foreach (var n in s_familyFlags) this.RaisePropertyChanged(n);
        if (IsBilliardScene && _billiardTable is { IsDragging: false } t) t.Refresh();
    }

    // ── Preset gallery (provider: the host's off-screen renderer) ───────────

    /// <summary>Renders a type's parameters off-screen to ARGB pixels of the given size, or
    /// null (set by the bootstrap).</summary>
    public static Func<FractalType, FractalParameters, int, int, uint[]?>? PresetThumbnailProvider { get; set; }

    public const int ThumbnailWidth = 96, ThumbnailHeight = 72;

    // Thumbnails stay for the session: reopening the form or switching back is instant.
    private static readonly Dictionary<(FractalType, string), Bitmap> s_thumbs = new();

    private IReadOnlyList<PresetTile>? _presetTiles;

    /// <summary>The type's named presets as gallery tiles (empty for types without presets).</summary>
    public IReadOnlyList<PresetTile> PresetTiles => _presetTiles ??= BuildPresetTiles();

    private IReadOnlyList<string> PresetNames => FractalType switch
    {
        FractalType.IFS => IfsPresets,
        FractalType.LSystem => LSystemPresets,
        FractalType.StrangeAttractor => AttractorPresets,
        FractalType.Flame => FlamePresets,
        FractalType.IndrasPearls => IndrasPresets,
        _ => Array.Empty<string>(),
    };

    private string? CurrentPresetName => FractalType switch
    {
        FractalType.IFS => IfsPresetName,
        FractalType.LSystem => LSystemPresetName,
        FractalType.StrangeAttractor => AttractorPresetName,
        FractalType.Flame => string.IsNullOrWhiteSpace(_p.FlameUserMaps) ? FlamePresetName : null,   // #2130: own maps
        FractalType.IndrasPearls => SelectedIndrasPreset,
        _ => null,
    };

    /// <summary>The tile of the current preset; setting it applies that preset.</summary>
    public PresetTile? SelectedPresetTile
    {
        get => PresetTiles.FirstOrDefault(t => t.Name == CurrentPresetName);
        set
        {
            if (value == null || value.Name == CurrentPresetName) return;
            switch (FractalType)
            {
                case FractalType.IFS: IfsPresetName = value.Name; break;
                case FractalType.LSystem: LSystemPresetName = value.Name; break;
                case FractalType.StrangeAttractor: AttractorPresetName = value.Name; break;
                case FractalType.Flame: FlamePresetName = value.Name; break;
                case FractalType.IndrasPearls: SelectedIndrasPreset = value.Name; break;
            }
            this.RaisePropertyChanged();
        }
    }

    private IReadOnlyList<PresetTile> BuildPresetTiles()
    {
        var tiles = PresetNames.Select(n => new PresetTile(n)).ToList();
        if (tiles.Count == 0) return tiles;
        var type = FractalType;
        var todo = new List<(PresetTile Tile, FractalParameters P)>();
        lock (s_thumbs)
            foreach (var t in tiles)
            {
                if (s_thumbs.TryGetValue((type, t.Name), out var bmp)) t.Thumbnail = bmp;
                else todo.Add((t, PresetParameters(type, t.Name)));
            }
        if (todo.Count > 0 && PresetThumbnailProvider is { } render)
            _ = Task.Run(() => RenderThumbnails(type, todo, render));
        return tiles;
    }

    private static void RenderThumbnails(FractalType type, List<(PresetTile Tile, FractalParameters P)> todo,
                                         Func<FractalType, FractalParameters, int, int, uint[]?> render)
    {
        foreach (var (tile, p) in todo)
        {
            uint[]? px;
            try { px = render(type, p, ThumbnailWidth, ThumbnailHeight); }
            catch { px = null; }
            if (px == null || px.Length < ThumbnailWidth * ThumbnailHeight) continue;
            Dispatcher.UIThread.Post(() =>
            {
                var bmp = ToBitmap(px, ThumbnailWidth, ThumbnailHeight);
                lock (s_thumbs) s_thumbs[(type, tile.Name)] = bmp;
                tile.Thumbnail = bmp;
            });
        }
    }

    /// <summary>ARGB pixels (as the renderers write them) to a bitmap: in memory an ARGB
    /// uint is B, G, R, A, which is Bgra8888.</summary>
    public static WriteableBitmap ToBitmap(uint[] argb, int w, int h)
    {
        var bmp = new WriteableBitmap(new PixelSize(w, h), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        var bytes = MemoryMarshal.AsBytes(argb.AsSpan(0, w * h)).ToArray();
        for (int i = 3; i < bytes.Length; i += 4) bytes[i] = 255;
        using var fb = bmp.Lock();
        for (int y = 0; y < h; y++)
            Marshal.Copy(bytes, y * w * 4, fb.Address + y * fb.RowBytes, w * 4);
        return bmp;
    }

    /// <summary>The live parameters with preset <paramref name="name"/> applied, and the
    /// iteration budgets cut for a thumbnail.</summary>
    public FractalParameters PresetParameters(FractalType type, string name)
    {
        var p = _p.Clone();
        switch (type)
        {
            case FractalType.IFS:
                p.IFSPresetName = name; p.IFSMaps = null;
                p.IFSIterations = Math.Min(p.IFSIterations, 300_000);
                break;
            case FractalType.LSystem:
                p.LSystemPresetName = name;
                p.LSystemDepth = Math.Min(p.LSystemDepth, 6);
                break;
            case FractalType.StrangeAttractor:
                p.AttractorPresetName = name;
                if (_attractorDefaults is { } d)
                    (p.AttractorA, p.AttractorB, p.AttractorC, p.AttractorD) = d(name);
                p.AttractorIterations = Math.Min(p.AttractorIterations, 300_000);
                break;
            case FractalType.Flame:
                p.FlamePresetName = name; p.FlameMaps = null; p.FlameUserMaps = null;
                p.FlameIterations = Math.Min(p.FlameIterations, 400_000);
                break;
            case FractalType.IndrasPearls:
                WriteIndrasPreset(name, p);
                p.IndrasMaxWordDepth = Math.Min(p.IndrasMaxWordDepth, 9);
                break;
        }
        return p;
    }

    // ── Billiard table diagram (provider: Engine BilliardRayInspector) ──────

    /// <summary>The real-space scene of a parameter set (set by the bootstrap).</summary>
    public static Func<FractalParameters, BilliardInsetScene?>? BilliardSceneProvider { get; set; }

    private BilliardRayInsetViewModel? _billiardTable;

    /// <summary>The Table tab's editable diagram: the same editor as the ray-path inset
    /// (drag, wheel, double-click, right-click), drawing this form's parameters. The
    /// first edit makes the layout Custom, seeded from the current disks.</summary>
    public BilliardRayInsetViewModel? BilliardTable
    {
        get
        {
            if (!IsBilliardScene) return null;
            if (_billiardTable != null) return _billiardTable;
            var t = new BilliardRayInsetViewModel
            {
                GetScene = () => BilliardSceneProvider?.Invoke(_p),
                ApplyLayout = ApplyTableLayout,
                GetLayout = () => BilliardLayoutState.Of(_p),
                SetLayout = SetTableLayout,
                History = () => BilliardLayoutHistory.For(_p),
                NewDiskRadius = () => BilliardDiskRadius,
            };
            _billiardTable = t;
            t.InsetChanged += (_, _) => SyncDiskRows();
            t.Refresh();
            return t;
        }
    }

    // ── Typed disk positions (#1528) ────────────────────────────────────────

    private bool _billiardDisksShown;

    /// <summary>The typed table is open (its rows exist only then: a layout has up to 256 disks).</summary>
    public bool BilliardDisksShown
    {
        get => _billiardDisksShown;
        set { this.RaiseAndSetIfChanged(ref _billiardDisksShown, value); SyncDiskRows(); }
    }

    /// <summary>One row per disk of the layout shown, in the layout's order.</summary>
    public System.Collections.ObjectModel.ObservableCollection<BilliardDiskRow> BilliardDiskRows { get; } = new();

    private void SyncDiskRows()
    {
        var disks = _billiardDisksShown ? BilliardTable?.LayoutDisks : null;
        int n = disks?.Count ?? 0;
        while (BilliardDiskRows.Count > n) BilliardDiskRows.RemoveAt(BilliardDiskRows.Count - 1);
        for (int i = 0; i < n; i++)
            if (i < BilliardDiskRows.Count) BilliardDiskRows[i].Sync(disks![i]);
            else BilliardDiskRows.Add(new BilliardDiskRow(i, disks![i], (k, d) => BilliardTable?.ReplaceDisk(k, d)));
    }

    private void SetTableLayout(BilliardLayoutState s)
    {
        _p.BilliardCustomDisks = s.Disks;
        BilliardGeometry = s.Geometry;   // also re-renders and updates the warning
    }

    private void ApplyTableLayout(IReadOnlyList<BilliardDisk> disks, bool commit)
    {
        // During a drag only the parameters change (the diagram re-reads them); the
        // release re-renders and updates the rows.
        _p.BilliardCustomDisks = BilliardLayout.FormatCustomDisks(disks);
        _p.BilliardGeometry = BilliardGeometry.Custom;
        if (!commit) return;
        if (_billiardGeometry != BilliardGeometry.Custom) BilliardGeometry = BilliardGeometry.Custom;
        else Fire();
        this.RaisePropertyChanged(nameof(BilliardLayoutWarning));
        this.RaisePropertyChanged(nameof(HasBilliardLayoutWarning));
    }
}
