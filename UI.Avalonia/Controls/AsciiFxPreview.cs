// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2514 — the effects of the ASCII FX panel on a small copy of the picture, for when the picture is not shown as ASCII.
// The effects have to be calculated for every step, so a timer on the UI thread drives it as it drives the live view,
// on some 600 cells. It runs only while it can be seen and an effect moves.

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

using FracturingFog.Render;
using FracturingFog.UI.Avalonia.Services;
using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Controls;

public sealed class AsciiFxPreview : Decorator
{
    private const int Columns = 48;

    private readonly AsciiView _view = new(9.0);
    private readonly DispatcherTimer _tick, _calm;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly SeenWatch _watch;
    private AsciiFxPanelViewModel? _vm;
    private IFractalRenderHost? _host;
    private IAsciiFxPreview? _source;
    private double _revealFrom;
    private bool _reveals;
    private int _told;

    public AsciiFxPreview()
    {
        Child = _view;
        ClipToBounds = true;
        IsHitTestVisible = false;
        _tick = new DispatcherTimer(TimeSpan.FromMilliseconds(66), DispatcherPriority.Background, (_, _) => Draw());
        _tick.Stop();
        // A new picture is taken when it has stood still for a moment: not once per frame of a drag.
        _calm = new DispatcherTimer(TimeSpan.FromMilliseconds(300), DispatcherPriority.Background, (_, _) => { _calm!.Stop(); Take(); });
        _calm.Stop();
        _watch = new SeenWatch(this, Follow);
    }

    /// <summary>An effect moves in it.</summary>
    public bool Runs => _tick.IsEnabled;

    /// <summary>What it shows; empty before there is a picture.</summary>
    internal AsciiFrame Shown { get; private set; }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Follow();
    }

    private void Follow()
    {
        var vm = _watch.Seen ? DataContext as AsciiFxPanelViewModel : null;
        if (!ReferenceEquals(vm, _vm))
        {
            if (_vm != null) _vm.SettingsChanged -= OnSettings;
            if (_host != null) _host.FrameBufferChanged -= OnFrame;
            _vm = vm;
            _host = vm?.PreviewHost?.Invoke();
            _source = _host?.NewAsciiFxPreview();
            _calm.Stop();
            if (_vm != null) _vm.SettingsChanged += OnSettings;
            if (_host != null) _host.FrameBufferChanged += OnFrame;
            if (_source != null) Take();
        }
        Run();
    }

    private void OnSettings(object? s, EventArgs e) { Run(); Draw(); }

    // From a render thread, for every frame.
    private void OnFrame(object? s, EventArgs e)
    {
        if (Interlocked.Exchange(ref _told, 1) == 1) return;
        Dispatcher.UIThread.Post(() =>
        {
            Volatile.Write(ref _told, 0);
            if (_source == null) return;
            _calm.Stop();
            _calm.Start();
        }, DispatcherPriority.Background);
    }

    private void Take()
    {
        if (_source?.Take(Columns, _view.CellAspect, rampFromColor: false) == true) Draw();
    }

    private void Run()
    {
        var fx = _source == null ? null : _vm?.Snapshot();
        bool reveals = fx is { Typewriter: true } or { Dissolve: true };
        if (reveals && !_reveals) _revealFrom = _clock.Elapsed.TotalSeconds;
        _reveals = reveals;
        bool run = fx is { AnyAnimated: true } && !MotionPreference.Reduced;
        if (run && !_tick.IsEnabled) _tick.Start();
        else if (!run) _tick.Stop();
    }

    private void Draw()
    {
        if (_source == null || _vm == null) return;
        double now = _clock.Elapsed.TotalSeconds;
        var fx = _vm.Snapshot(now);
        // A reveal plays again and again; standing still it is done.
        fx.TransitionTimeSeconds = MotionPreference.Reduced ? fx.TransitionSeconds : (now - _revealFrom) % (fx.TransitionSeconds + 1.5);
        if (_source.Play(fx) is not { } f) return;
        _view.Update(Shown = f);
        // The grid has whole cells: the preview is as high as its picture.
        double high = f.Rows * _view.CellHeight;
        if (Math.Abs(Height - high) > 0.5 || double.IsNaN(Height)) Height = high;
        Width = f.Cols * _view.CellHeight / _view.CellAspect;
    }
}
