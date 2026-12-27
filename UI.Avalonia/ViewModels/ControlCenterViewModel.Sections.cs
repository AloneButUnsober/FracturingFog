// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// ViewModels/ControlCenterViewModel.Sections.cs
//
// #2062-#2065 — state for the task-based Control Center sections: Home's
// "Now showing" / recent places, the pickers' Change… buttons (Quick Switch,
// #2059), Discover's per-type applicability (dim what doesn't apply), This
// fractal's summary, and Library counts. Everything else binds to the existing
// Menu / Shell commands.

using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reactive;
using System.Reactive.Linq;

using FracturingFog;
using FracturingFog.Models;
using FracturingFog.Pickers;
using FracturingFog.ViewState;

using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>A recently visited region (Home ▸ Recent places), with its picture (#2111).</summary>
public sealed record RecentPlace(string Name, string TypeLabel, RegionCard Card);

public sealed partial class ControlCenterViewModel
{
    private const string PlacesPicker = "place";
    private const double DimOpacity = 0.45;

    public ReactiveCommand<Unit, Unit> BrowseTypesCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> BrowseRegionsCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> BrowseThemesCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> SearchEverythingCommand { get; private set; } = null!;
    public ReactiveCommand<string, Unit> GoToPlaceCommand { get; private set; } = null!;

    /// <summary>Regions visited most recently (any type).</summary>
    public ObservableCollection<RecentPlace> RecentPlaces { get; } = new();

    public bool HasRecentPlaces => RecentPlaces.Count > 0;

    private void InitSections()
    {
        BrowseTypesCommand = ReactiveCommand.Create(() => Shell.RequestQuickSwitch("t: "));
        BrowseRegionsCommand = ReactiveCommand.Create(() => Shell.RequestQuickSwitch("r: "));
        BrowseThemesCommand = ReactiveCommand.Create(() => Shell.RequestQuickSwitch("th: "));
        SearchEverythingCommand = ReactiveCommand.Create(() => Shell.RequestQuickSwitch(_navSearch));
        GoToPlaceCommand = ReactiveCommand.Create<string>(name =>
        {
            if (!string.IsNullOrEmpty(name)) Menu.SelectedRegion = name;
        });

        Shell.Main.WhenAnyValue(m => m.SelectedFractalType).Subscribe(_ => RaiseTypeDependent());
        Menu.WhenAnyValue(m => m.SelectedRegion).Subscribe(OnRegionSelected);
        Menu.RegionNames.CollectionChanged += (_, _) => this.RaisePropertyChanged(nameof(RegionCount));
        Menu.ThemeNames.CollectionChanged += (_, _) => this.RaisePropertyChanged(nameof(ThemeCount));
        InitRegions();   // #2111
        InitLook();      // #2111
        LoadRecentPlaces();
    }

    // ── Home ────────────────────────────────────────────────────────────────

    /// <summary>The selected region, or a hint when none is.</summary>
    public string CurrentRegionLabel
        => string.IsNullOrEmpty(Menu.SelectedRegion) || ComboSort.IsHeader(Menu.SelectedRegion)
            ? "(free view — no region)" : Menu.SelectedRegion!;

    private void OnRegionSelected(string? name)
    {
        this.RaisePropertyChanged(nameof(CurrentRegionLabel));
        MarkSelectedRegion();
        if (string.IsNullOrEmpty(name) || ComboSort.IsHeader(name)) return;
        try { PickerStateStore.Shared.AddRecent(PlacesPicker, name); } catch { }
        LoadRecentPlaces();
    }

    private void LoadRecentPlaces()
    {
        RecentPlaces.Clear();
        var fav = RegionFavourites.Snapshot();
        foreach (var name in PickerStateStore.Shared.Recents(PlacesPicker)
                     .Where(n => _regionInfos.Count == 0 || _regionInfos.ContainsKey(n)).Take(6))   // not a deleted region
        {
            string typeName = "";
            try { typeName = Shell.ThemeService.GetRegionFractalTypeName(name); } catch { }
            string label = Enum.TryParse<FractalType>(typeName, out var t) ? FractalTypeCatalog.LabelOf(t) : typeName;
            RecentPlaces.Add(new RecentPlace(name, label, NewCard(name, fav(name))));
        }
        this.RaisePropertyChanged(nameof(HasRecentPlaces));
    }

    // ── Discover applicability (#2064) ──────────────────────────────────────

    private FractalType CurrentType => Shell.Main.SelectedFractalType;

    /// <summary>Zoom to minibrot / Snap to spiral / Julia morph: the types with
    /// an exact or general orbit finder (Mandelbrot, Multibrot, Burning Ship,
    /// Tricorn, User Equation).</summary>
    public bool MinibrotToolsApply => CurrentType is FractalType.Mandelbrot or FractalType.Multibrot
        or FractalType.BurningShip or FractalType.Tricorn or FractalType.UserEquation;

    /// <summary>Detect period: Mandelbrot z² + c only.</summary>
    public bool DetectPeriodApplies => CurrentType == FractalType.Mandelbrot;

    /// <summary>External angles: Mandelbrot and Multibrot (z² + c, z^d + c).</summary>
    public bool AnglesApply => CurrentType is FractalType.Mandelbrot or FractalType.Multibrot;

    /// <summary>Auto-explore: every 2D family.</summary>
    public bool AutoExploreApplies => !FractalViewState.IsThreeD(CurrentType);

    public double MinibrotToolsOpacity => MinibrotToolsApply ? 1 : DimOpacity;
    public double AnglesOpacity => AnglesApply ? 1 : DimOpacity;
    public double UserEquationOpacity => IsUserEquation ? 1 : DimOpacity;
    public double AutoExploreOpacity => AutoExploreApplies ? 1 : DimOpacity;

    // ── This fractal (#2065) ───────────────────────────────────────────────

    public string ThisFractalTitle
    {
        get
        {
            var info = FractalTypeCatalog.Find(CurrentType);
            return info == null ? CurrentType.ToString() : $"{info.Label}  ·  {FractalTypeCatalog.CategoryLabel(info.Category)}";
        }
    }

    /// <summary>The current type's short name, shown beside "This fractal" in the rail (board 9).</summary>
    public string CurrentTypeLabel => FractalTypeCatalog.Find(CurrentType)?.Label ?? CurrentType.ToString();

    public string ThisFractalDescription
        => FractalTypeCatalog.Find(CurrentType)?.Description ?? "";

    /// <summary>Math Plane or Math Plane 3D is the current type (its editor shows).</summary>
    public bool IsMathPlaneFamily => CurrentType is FractalType.MathPlane or FractalType.MathPlane3D;

    private void RaiseTypeDependent()
    {
        foreach (var n in new[]
                 {
                     nameof(MinibrotToolsApply), nameof(DetectPeriodApplies), nameof(AnglesApply), nameof(AutoExploreApplies),
                     nameof(MinibrotToolsOpacity), nameof(AnglesOpacity), nameof(UserEquationOpacity), nameof(AutoExploreOpacity),
                     nameof(ThisFractalTitle), nameof(ThisFractalDescription), nameof(IsMathPlaneFamily), nameof(CurrentTypeLabel),
                 })
            this.RaisePropertyChanged(n);
    }

    // ── Library counts ─────────────────────────────────────────────────────

    public int RegionCount => Menu.RegionNames.Count(n => !ComboSort.IsHeader(n));
    public int ThemeCount => Menu.ThemeNames.Count(n => !ComboSort.IsHeader(n));
}
