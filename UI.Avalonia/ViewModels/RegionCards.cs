// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2111 — region cards: the Navigate gallery and Home's recent places show each
// region as a small picture. Pictures come from the cache beside the region
// library (RegionThumbnails, #2070); a missing one is rendered off the UI
// thread, newest request first, so scrolling does not wait for cards that have
// already left the screen.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

using FracturingFog.Abstractions.Assets;
using FracturingFog.Pickers;

using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>One region as a card.</summary>
public sealed class RegionCard : ViewModelBase
{
    private static readonly IBrush FavBrush = new SolidColorBrush(Color.Parse("#FFCC00"));
    private static readonly IBrush PlainBrush = new SolidColorBrush(Color.Parse("#7A7A7A"));

    private readonly RegionThumbnailQueue? _queue;
    private Bitmap? _thumbnail;
    private bool _requested, _failed, _isFavourite, _isSelected;

    public RegionCard(string name, string typeLabel, bool isBuiltIn, bool isFavourite, RegionThumbnailQueue? queue)
    {
        Name = name; TypeLabel = typeLabel; IsBuiltIn = isBuiltIn; _isFavourite = isFavourite; _queue = queue;
    }

    public string Name { get; }
    public string TypeLabel { get; }
    public bool IsBuiltIn { get; }

    /// <summary>Saved by the user: can be exported and deleted.</summary>
    public bool IsMine => !IsBuiltIn;

    public string Subtitle => IsMine ? TypeLabel + " · mine" : TypeLabel;

    public bool IsFavourite
    {
        get => _isFavourite;
        set
        {
            if (_isFavourite == value) return;
            this.RaiseAndSetIfChanged(ref _isFavourite, value);
            this.RaisePropertyChanged(nameof(StarText));
            this.RaisePropertyChanged(nameof(StarBrush));
            this.RaisePropertyChanged(nameof(FavouriteMenuText));
        }
    }

    public string StarText => _isFavourite ? "★" : "☆";
    public IBrush StarBrush => _isFavourite ? FavBrush : PlainBrush;
    public string FavouriteMenuText => _isFavourite ? "Remove from favourites" : "Add to favourites";

    /// <summary>The region the view was last sent to.</summary>
    public bool IsSelected { get => _isSelected; set => this.RaiseAndSetIfChanged(ref _isSelected, value); }

    /// <summary>The picture, asked for on first display; null until it arrives.</summary>
    public Bitmap? Thumbnail
    {
        get
        {
            if (!_requested && _queue != null)
            {
                _requested = true;
                _queue.Request(this);
            }
            return _thumbnail;
        }
    }

    /// <summary>Text shown while there is no picture.</summary>
    public string Placeholder => _thumbnail != null ? "" : _failed ? "no picture" : "…";

    /// <summary>The queue gave this request up (too many newer ones); the next display asks again.</summary>
    internal void Dropped() => _requested = false;

    /// <summary>The picture arrived, or could not be made (null). UI thread.</summary>
    internal void Deliver(byte[]? png)
    {
        Bitmap? bmp = null;
        if (png is { Length: > 0 })
        {
            try { using var ms = new MemoryStream(png); bmp = new Bitmap(ms); }
            catch { }
        }
        _thumbnail = bmp;
        _failed = bmp == null;
        this.RaisePropertyChanged(nameof(Thumbnail));
        this.RaisePropertyChanged(nameof(Placeholder));
    }
}

/// <summary>A row of cards (the gallery is a virtualised list of rows, like the Library's grid).</summary>
public sealed record RegionCardRow(IReadOnlyList<RegionCard> Items);

/// <summary>Fetches card pictures on two background workers, newest request first.</summary>
public sealed class RegionThumbnailQueue
{
    /// <summary>Pictures made at the same time.</summary>
    public const int Workers = 2;

    /// <summary>Requests kept waiting; older ones are given up (their cards ask again when shown again).</summary>
    public const int MaxWaiting = 40;

    private readonly Func<string, byte[]?> _get;
    private readonly Action<Action> _post;
    private readonly LinkedList<RegionCard> _waiting = new();
    private int _running;

    /// <param name="get">Region name to PNG bytes; called on a background thread.</param>
    /// <param name="post">Runs an action on the UI thread (tests pass their own).</param>
    public RegionThumbnailQueue(Func<string, byte[]?> get, Action<Action>? post = null)
    {
        _get = get;
        _post = post ?? (a => Dispatcher.UIThread.Post(a));
    }

    public void Request(RegionCard card)
    {
        lock (_waiting)
        {
            _waiting.AddFirst(card);
            if (_waiting.Count > MaxWaiting)
            {
                _waiting.Last!.Value.Dropped();
                _waiting.RemoveLast();
            }
            if (_running >= Workers) return;
            _running++;
        }
        Task.Run(Work);
    }

    private void Work()
    {
        while (true)
        {
            RegionCard card;
            lock (_waiting)
            {
                if (_waiting.First == null) { _running--; return; }
                card = _waiting.First.Value;
                _waiting.RemoveFirst();
            }
            byte[]? png = null;
            try { png = _get(card.Name); } catch { }
            _post(() => card.Deliver(png));
        }
    }
}

/// <summary>
/// #2111 — favourite regions. A region can be starred in the Library
/// (library-favourites.json) and in the Quick Switch picker (picker-state.json);
/// both count here, and a star set or cleared here changes both, so the three
/// lists agree.
/// </summary>
public static class RegionFavourites
{
    private const string QuickPicker = "quick";
    private static string QuickKey(string name) => "qs:region:" + name;

    /// <summary>A test for "is this region a favourite", reading the stores once.</summary>
    public static Func<string, bool> Snapshot()
    {
        var library = LibraryFavourites.Load();
        var quick = PickerStateStore.Shared.Favourites(QuickPicker);
        return name => library.Contains(LibraryFavourites.Key(AssetKind.Region, name)) || quick.Contains(QuickKey(name));
    }

    public static void Set(string name, bool on)
    {
        LibraryFavourites.Set(AssetKind.Region, name, on);
        var store = PickerStateStore.Shared;
        if (store.IsFavourite(QuickPicker, QuickKey(name)) != on) store.ToggleFavourite(QuickPicker, QuickKey(name));
    }

    /// <summary>Keep the star when a region is renamed.</summary>
    public static void Renamed(string oldName, string newName)
    {
        if (!Snapshot()(oldName)) return;
        Set(oldName, false);
        Set(newName, true);
    }
}
