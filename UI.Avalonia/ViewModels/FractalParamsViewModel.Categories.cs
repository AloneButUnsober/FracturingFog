// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// The category legend (#2267): the roots, gates, holes, exits, fates, openings, prime classes or periods
// of the frame on screen, each with its colour (editable), its name and its share. The rows come from the
// frame the host counted (CategoryFrame); the user systems have their own Outcomes section (#2257).

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Reactive;
using System.Reactive.Linq;

using FracturingFog.Models;

using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

public sealed partial class FractalParamsViewModel
{
    private IDisposable? _catSub;
    private CategoryFrame? _catFrame;
    private ReactiveCommand<Unit, Unit>? _catResetCmd, _catSharedCmd;
    private BasinMeasuresViewModel? _basins;

    /// <summary>#2285 — the basin field picker and the figures of the frame on screen.</summary>
    public BasinMeasuresViewModel Basins => _basins ??= new BasinMeasuresViewModel(() => FractalType, () => _p, Fire);

    private LyapunovReadoutViewModel? _lyapunov;

    /// <summary>#2234 — the Lyapunov spectrum of the launch at the centre of the view.</summary>
    public LyapunovReadoutViewModel LyapunovReadout => _lyapunov ??= new LyapunovReadoutViewModel(() => FractalType, () => _p);

    private ReliabilityViewModel? _reliability;

    /// <summary>#2235 — how the frame on screen was integrated, and the convergence check.</summary>
    public ReliabilityViewModel Reliability => _reliability ??= new ReliabilityViewModel(() => FractalType, () => _p);

    /// <summary>The legend rows, "none" last.</summary>
    public ObservableCollection<CategoryLegendRow> Categories { get; } = new();

    /// <summary>The frame on screen has categories to list.</summary>
    public bool HasCategories => Categories.Count > 0;

    /// <summary>What the legend lists and which key recolours it.</summary>
    public string CategoryCaption => _catFrame == null ? "" : $"Share of the {_catFrame.Unit} in the last frame. --param {_catFrame.Key}=#4881F2,…";

    /// <summary>The brightness slider applies: prime bands are flat already.</summary>
    public bool CategoryHasShade => _catFrame != null && _catFrame.Key != nameof(FractalParameters.PrimeBandColors);

    /// <summary>Follow the frames on screen (the legend's view was shown).</summary>
    public void HookCategories()
    {
        if (_catSub != null || IsUserSystemFamily) return;
        _catSub = Observable.FromEvent<CategoryFrame?>(h => CategoryFrame.Published += h, h => CategoryFrame.Published -= h)
            .Sample(TimeSpan.FromMilliseconds(250))
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .Subscribe(ShowCategories);
        CategoryFrame.Refresh?.Invoke();
    }

    public void UnhookCategories()
    {
        _catSub?.Dispose();
        _catSub = null;
    }

    /// <summary>List <paramref name="frame"/>'s categories; a frame of another type is not this form's.</summary>
    public void ShowCategories(CategoryFrame? frame)
    {
        if (frame != null && frame.Type != FractalType) return;
        _catFrame = frame;
        var rows = frame?.Rows ?? (IReadOnlyList<CategoryRow>)Array.Empty<CategoryRow>();
        // Same categories: update in place, so an open colour flyout keeps its row.
        if (!rows.Select(r => (r.Index, r.Name)).SequenceEqual(Categories.Select(r => (r.Index, r.Name))))
        {
            Categories.Clear();
            foreach (var r in rows) Categories.Add(new CategoryLegendRow(r.Index, r.Name, this));
        }
        for (int i = 0; i < rows.Count; i++) Categories[i].Show(rows[i].Colour, rows[i].Custom, frame!.ShareOf(rows[i]));
        foreach (var n in new[] { nameof(HasCategories), nameof(CategoryCaption), nameof(CategoryHasShade) }) this.RaisePropertyChanged(n);
    }

    /// <summary>How strongly the family's shading darkens the category colours (0 = flat).</summary>
    public double CategoryShade
    {
        get => _p.CategoryShade;
        set
        {
            double v = Clamp(value, 0.0, 1.0);
            if (v == _p.CategoryShade) return;
            _p.CategoryShade = v;
            this.RaisePropertyChanged();
            Fire();
        }
    }

    private string CategoryList
    {
        get => _catFrame?.Key switch
        {
            nameof(FractalParameters.PrimeBandColors) => _p.PrimeBandColors,
            nameof(FractalParameters.PeriodColors) => _p.PeriodColors,
            _ => _p.CategoryColorsFor(FractalType),
        } ?? "";
        set
        {
            switch (_catFrame?.Key)
            {
                case nameof(FractalParameters.PrimeBandColors): _p.PrimeBandColors = value; break;
                case nameof(FractalParameters.PeriodColors): _p.PeriodColors = value; break;
                default:
                    _p.CategoryColors = value;
                    _p.CategoryColorsFamily = CategoryColourFamilies.Of(FractalType);
                    break;
            }
        }
    }

    /// <summary>Set (or with null reset) a category's colour.</summary>
    public void SetCategoryColour(int index, string? hex)
    {
        if (index < 0) return;
        string list = UserSystemFatePalette.WithColour(CategoryList, index, hex);
        if (list == CategoryList) return;
        CategoryList = list;
        Fire();   // the finished frame repaints the swatches
    }

    /// <summary>Every category back to its default colour, and full shading.</summary>
    public ReactiveCommand<Unit, Unit> CategoryResetCommand => _catResetCmd ??= ReactiveCommand.Create(() =>
    {
        CategoryList = "";
        _p.CategoryShade = 1.0;
        this.RaisePropertyChanged(nameof(CategoryShade));
        Fire();
    });

    /// <summary>The shared palette (design board 43) on every listed category.</summary>
    public ReactiveCommand<Unit, Unit> CategorySharedPaletteCommand => _catSharedCmd ??= ReactiveCommand.Create(() =>
    {
        string list = CategoryList;
        foreach (var r in Categories.Where(r => r.Index >= 0))
            list = UserSystemFatePalette.WithColour(list, r.Index, UserSystemFatePalette.Hex(UserSystemFatePalette.DefaultFor(r.Index)));
        CategoryList = list;
        Fire();
    });
}

/// <summary>#2267 — one row of the category legend.</summary>
public sealed class CategoryLegendRow : ViewModelBase
{
    private readonly FractalParamsViewModel _owner;
    private uint _colour;
    private bool _custom;
    private string _share = "— %";

    public CategoryLegendRow(int index, string name, FractalParamsViewModel owner) { Index = index; Name = name; _owner = owner; }

    /// <summary>The category (−1: none, −2: the rest of a long list; neither has a colour to set).</summary>
    public int Index { get; }
    public string Name { get; }
    public uint Colour => _colour;
    public string Hex => UserSystemFatePalette.Hex(_colour);
    public bool IsCustom => _custom;
    public bool CanRecolour => Index >= 0;
    public string ShareText { get => _share; private set => this.RaiseAndSetIfChanged(ref _share, value); }

    public void SetColour(string? hex) => _owner.SetCategoryColour(Index, hex);

    internal void Show(uint colour, bool custom, double share)
    {
        if (_colour != colour || _custom != custom)
        {
            _colour = colour; _custom = custom;
            this.RaisePropertyChanged(nameof(Colour));
            this.RaisePropertyChanged(nameof(Hex));
            this.RaisePropertyChanged(nameof(IsCustom));
        }
        ShareText = double.IsFinite(share)
            ? (share * 100).ToString(share < 0.001 && share > 0 ? "0.00" : "0.0", CultureInfo.InvariantCulture) + " %" : "— %";
    }
}
