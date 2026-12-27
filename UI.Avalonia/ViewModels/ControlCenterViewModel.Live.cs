// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// ViewModels/ControlCenterViewModel.Live.cs
//
// #2111 — what follows the live view while it is on screen: Home's picture of
// the current view and the Look cards' summary. A section view asks for updates
// while it is shown (docked or detached); with none shown nothing is copied.

using System;
using System.Reactive.Disposables;
using System.Threading;
using System.Threading.Tasks;

using Avalonia.Media.Imaging;
using Avalonia.Threading;

using FracturingFog.UI.Avalonia.Services;

using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

public sealed partial class ControlCenterViewModel
{
    /// <summary>Size of Home's picture of the view.</summary>
    public const int ViewPictureWidth = 256, ViewPictureHeight = 160;

    // The live picture is made again at most this often: a copy of a 4K frame is 32 MB.
    private const int LiveIntervalMs = 500;

    private int _homeWatchers, _lookWatchers, _liveQueued;

    /// <summary>Relief 3D and Lighting &amp; FX as the Look cards show them.</summary>
    public LookSummaryViewModel Look { get; private set; } = null!;

    private Bitmap? _viewPicture;

    /// <summary>A small picture of the current view, or null before the first frame.</summary>
    public Bitmap? ViewPicture { get => _viewPicture; private set => this.RaiseAndSetIfChanged(ref _viewPicture, value); }

    private void InitLook()
        => Look = new LookSummaryViewModel(
            () => (Shell.Main.ViewState.FractalType, Shell.Main.ViewState.FractalParameters),
            () => Shell.Main.RenderHost.Trigger());

    /// <summary>Keep <see cref="ViewPicture"/> current until the result is disposed.</summary>
    public IDisposable WatchView() => Watch(home: true);

    /// <summary>Keep <see cref="Look"/> current until the result is disposed.</summary>
    public IDisposable WatchLook()
    {
        Look.Refresh();
        return Watch(home: false);
    }

    private IDisposable Watch(bool home)
    {
        if (_homeWatchers + _lookWatchers == 0) Shell.Main.RenderHost.FrameBufferChanged += OnFrameChanged;
        if (home) { _homeWatchers++; OnFrameChanged(null, EventArgs.Empty); } else _lookWatchers++;
        return Disposable.Create(() =>
        {
            if (home) _homeWatchers--; else _lookWatchers--;
            if (_homeWatchers + _lookWatchers == 0) Shell.Main.RenderHost.FrameBufferChanged -= OnFrameChanged;
        });
    }

    // Render threads. Every new frame inside the wait is covered by the one update after it.
    private void OnFrameChanged(object? sender, EventArgs e)
    {
        if (Interlocked.Exchange(ref _liveQueued, 1) != 0) return;
        Task.Run(async () =>
        {
            await Task.Delay(sender == null ? 0 : LiveIntervalMs).ConfigureAwait(false);
            Interlocked.Exchange(ref _liveQueued, 0);
            uint[]? small = null;
            if (Volatile.Read(ref _homeWatchers) > 0)
            {
                try
                {
                    var frame = Shell.Main.RenderHost.SnapshotFrame(out int w, out int h);
                    small = FrameThumbnail.Shrink(frame, w, h, ViewPictureWidth, ViewPictureHeight);
                }
                catch { }
            }
            Dispatcher.UIThread.Post(() =>
            {
                if (small != null) ViewPicture = FractalParamsViewModel.ToBitmap(small, ViewPictureWidth, ViewPictureHeight);
                if (_lookWatchers > 0) Look.Refresh();
            });
        });
    }
}
