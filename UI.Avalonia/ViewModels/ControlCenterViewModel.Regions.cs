// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// ViewModels/ControlCenterViewModel.Regions.cs
//
// #2111 — Navigate ▸ Regions as a gallery of cards. It shows the names of the
// menu's Region list (so "All types" and the toolbar combo's sort keep working),
// narrowed by the ★ Favourites and Mine chips. The region commands by name are
// the cards' right-click menu.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reactive;

using FracturingFog.Models;

using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

public sealed partial class ControlCenterViewModel
{
    private RegionThumbnailQueue _regionPictures = null!;
    private readonly Dictionary<string, RegionInfo> _regionInfos = new(StringComparer.Ordinal);
    private List<RegionCard> _regionCards = new();
    private List<RegionCard> _shownRegions = new();
    private int _regionColumns = 2;
    private bool _regionsFavouritesOnly, _regionsMineOnly;

    /// <summary>The gallery, one entry per row of cards.</summary>
    public ObservableCollection<RegionCardRow> RegionRows { get; } = new();

    public ReactiveCommand<RegionCard, Unit> OpenRegionCommand { get; private set; } = null!;
    public ReactiveCommand<RegionCard, Unit> ToggleRegionFavouriteCommand { get; private set; } = null!;
    public ReactiveCommand<RegionCard, Unit> EditRegionCommand { get; private set; } = null!;
    public ReactiveCommand<RegionCard, Unit> ExportRegionCommand { get; private set; } = null!;
    public ReactiveCommand<RegionCard, Unit> DeleteRegionByNameCommand { get; private set; } = null!;

    private void InitRegions()
    {
        _regionPictures = new RegionThumbnailQueue(name => Shell.ThemeService.GetRegionThumbnailPng(name));
        OpenRegionCommand = ReactiveCommand.Create<RegionCard>(c => Menu.SelectedRegion = c.Name);
        ToggleRegionFavouriteCommand = ReactiveCommand.Create<RegionCard>(c =>
        {
            bool on = !c.IsFavourite;
            RegionFavourites.Set(c.Name, on);
            c.IsFavourite = on;
            foreach (var card in _regionCards) if (card.Name == c.Name) card.IsFavourite = on;
            if (_regionsFavouritesOnly) FilterRegions();
        });
        EditRegionCommand = ReactiveCommand.Create<RegionCard>(c => Shell.ShowRegionEditor(c.Name));
        ExportRegionCommand = ReactiveCommand.Create<RegionCard>(c => Shell.RequestExportRegion(c.Name));
        DeleteRegionByNameCommand = ReactiveCommand.Create<RegionCard>(c => { if (c.IsMine) Shell.RequestDeleteRegion(c.Name); });

        // A refresh means the library or the type filter changed: new cards, so an edited region's picture is
        // asked for again (the cache is keyed by content, so an unchanged one comes straight from disk).
        Menu.RegionsRefreshed += (_, _) => { RebuildRegions(); LoadRecentPlaces(); };
        RebuildRegions();
    }

    /// <summary>Only starred regions (★ Favourites chip).</summary>
    public bool RegionsFavouritesOnly
    {
        get => _regionsFavouritesOnly;
        set
        {
            if (_regionsFavouritesOnly == value) return;
            this.RaiseAndSetIfChanged(ref _regionsFavouritesOnly, value);
            // A star may have been set in the Library or Quick Switch since the cards were made.
            var fav = RegionFavourites.Snapshot();
            foreach (var c in _regionCards) c.IsFavourite = fav(c.Name);
            FilterRegions();
        }
    }

    /// <summary>Only regions the user saved (Mine chip).</summary>
    public bool RegionsMineOnly
    {
        get => _regionsMineOnly;
        set
        {
            if (_regionsMineOnly == value) return;
            this.RaiseAndSetIfChanged(ref _regionsMineOnly, value);
            FilterRegions();
        }
    }

    /// <summary>Cards per row, set by the view from its width.</summary>
    public int RegionColumns
    {
        get => _regionColumns;
        set
        {
            int v = Math.Max(1, value);
            if (v == _regionColumns) return;
            _regionColumns = v;
            LayoutRegions();
        }
    }

    /// <summary>The regions shown now, in order.</summary>
    public IReadOnlyList<RegionCard> ShownRegions => _shownRegions;

    public bool HasNoRegions => _shownRegions.Count == 0;

    /// <summary>Why the gallery is empty.</summary>
    public string NoRegionsText
        => _regionsFavouritesOnly ? "No favourite here yet. Click ☆ on a card to add one" + (Menu.RegionsAllTypes ? "." : ", or turn on All types.")
         : _regionsMineOnly ? "You have not saved a region of this kind yet. + Save this view as a region adds one."
         : "No region for this fractal type. Turn on All types to see the rest.";

    private void RebuildRegions()
    {
        IReadOnlyList<RegionInfo> infos;
        try { infos = Shell.ThemeService.EnumerateRegionInfos(); }
        catch { infos = Array.Empty<RegionInfo>(); }
        _regionInfos.Clear();
        foreach (var i in infos) _regionInfos[i.Name] = i;

        var fav = RegionFavourites.Snapshot();
        _regionCards = Menu.RegionNames.Where(n => !string.IsNullOrEmpty(n) && !ComboSort.IsHeader(n))
            .Select(n => NewCard(n, fav(n))).ToList();
        FilterRegions();
    }

    private RegionCard NewCard(string name, bool favourite)
    {
        var info = _regionInfos.GetValueOrDefault(name);
        return new(name, info == null ? "" : FractalTypeCatalog.LabelOf(info.Type), info?.IsBuiltIn ?? true, favourite, _regionPictures);
    }

    private void FilterRegions()
    {
        _shownRegions = _regionCards.Where(c => (!_regionsFavouritesOnly || c.IsFavourite) && (!_regionsMineOnly || c.IsMine)).ToList();
        LayoutRegions();
        this.RaisePropertyChanged(nameof(ShownRegions));
        this.RaisePropertyChanged(nameof(HasNoRegions));
        this.RaisePropertyChanged(nameof(NoRegionsText));
    }

    private void LayoutRegions()
    {
        RegionRows.Clear();
        for (int i = 0; i < _shownRegions.Count; i += _regionColumns)
            RegionRows.Add(new RegionCardRow(_shownRegions.Skip(i).Take(_regionColumns).ToList()));
        MarkSelectedRegion();
    }

    private void MarkSelectedRegion()
    {
        foreach (var c in _regionCards) c.IsSelected = c.Name == Menu.SelectedRegion;
    }
}
