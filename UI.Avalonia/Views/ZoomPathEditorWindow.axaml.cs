// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading.Tasks;

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Threading;

using FracturingFog.Abstractions.Animation;
using FracturingFog.UI.Avalonia.Controls.CameraPathEditor;
using FracturingFog.UI.Avalonia.Input;
using FracturingFog.UI.Avalonia.Themes;
using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>#2193 — the camera path editor's Zoom path mode. Hosts the drawn plane /
/// depth views, renders the camera view at the playhead and the plane overview
/// off-screen (debounced, newest wins) and aims a key from a click on the camera view.
/// Apply returns the track through the VM's <c>Result</c>.</summary>
public sealed partial class ZoomPathEditorWindow : Window
{
    private const int W = ZoomPathEditorViewModel.ViewW, H = ZoomPathEditorViewModel.ViewH;

    private static readonly IBrush Warn = new SolidColorBrush(Color.Parse("#FFCC00"));
    private static readonly IBrush Normal = new SolidColorBrush(Color.Parse("#DCDCDC"));

    private readonly DispatcherTimer _camDebounce = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private readonly DispatcherTimer _overDebounce = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private int _camGen, _overGen;
    private bool _camBusy, _overBusy;
    private ZoomPathEditorViewModel? _vm;

    public ZoomPathEditorWindow()
    {
        AvaloniaXamlLoader.Load(this);
        RedesignTheme.Apply(this);
        EscapeCloseBehavior.Attach(this);
        Services.WindowService.AttachUiScale(this);
        _camDebounce.Tick += (_, _) => { _camDebounce.Stop(); RenderCamera(); };
        _overDebounce.Tick += (_, _) => { _overDebounce.Stop(); RenderOverview(); };
        if (this.FindControl<Image>("CameraImage") is { } img) img.PointerPressed += OnCameraPressed;
        DataContextChanged += (_, _) => Attach();
        Closed += (_, _) => { _camDebounce.Stop(); _overDebounce.Stop(); };
    }

    private void Attach()
    {
        if (_vm != null)
        {
            _vm.PropertyChanged -= OnVmChanged;
            _vm.PlayheadChanged -= OnPlayhead;
            _vm.OverviewChanged -= OnOverview;
        }
        _vm = DataContext as ZoomPathEditorViewModel;
        if (this.FindControl<ZoomPathPlaneView>("PlaneView") is { } pv) pv.Vm = _vm;
        if (this.FindControl<ZoomPathDepthView>("DepthView") is { } dv) dv.Vm = _vm;
        if (_vm == null) return;
        _vm.PropertyChanged += OnVmChanged;
        _vm.PlayheadChanged += OnPlayhead;
        _vm.OverviewChanged += OnOverview;
        _vm.CloseRequested += (_, _) => Close();
        SyncStatus();
        _camDebounce.Start();
        _overDebounce.Start();
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ZoomPathEditorViewModel.StatusWarn) or nameof(ZoomPathEditorViewModel.Status))
            SyncStatus();
    }

    private void SyncStatus()
    {
        if (this.FindControl<TextBlock>("StatusText") is { } t && _vm != null)
            t.Foreground = _vm.StatusWarn ? Warn : Normal;
    }

    private void OnPlayhead(object? sender, EventArgs e) { _camDebounce.Stop(); _camDebounce.Start(); }

    private void OnOverview(object? sender, EventArgs e) { _overDebounce.Stop(); _overDebounce.Start(); }

    // Off-screen render of the pose at the playhead; one at a time, newest wins.
    private void RenderCamera()
    {
        if (_vm is not { HasCameraView: true } vm) return;
        if (_camBusy) { _camDebounce.Start(); return; }
        if (vm.PoseAt(vm.Playhead) is not { } pose) return;
        int gen = ++_camGen;
        _camBusy = true;
        Task.Run(() =>
        {
            var sw = Stopwatch.StartNew();
            uint[]? px = null;
            try { px = vm.Render(pose, W, H); }
            catch (Exception ex) { Console.Error.WriteLine($"[ZoomPathEditor] camera view failed: {ex.Message}"); }
            long ms = sw.ElapsedMilliseconds;
            Dispatcher.UIThread.Post(() =>
            {
                _camBusy = false;
                if (gen != _camGen || px == null || px.Length < W * H) return;
                if (this.FindControl<Image>("CameraImage") is { } img)
                    img.Source = FractalParamsViewModel.ToBitmap(px, W, H);
                if (this.FindControl<TextBlock>("CameraMs") is { } t) t.Text = $"{ms} ms";
            });
        });
    }

    // The plane view's overview picture.
    private void RenderOverview()
    {
        if (_vm is not { HasCameraView: true } vm) return;
        if (_overBusy) { _overDebounce.Start(); return; }
        View2DPose pose = vm.OverviewPose;
        int gen = ++_overGen;
        _overBusy = true;
        Task.Run(() =>
        {
            uint[]? px = null;
            try { px = vm.Render(pose, W, H); }
            catch (Exception ex) { Console.Error.WriteLine($"[ZoomPathEditor] overview failed: {ex.Message}"); }
            Dispatcher.UIThread.Post(() =>
            {
                _overBusy = false;
                if (gen != _overGen || px == null || px.Length < W * H) return;
                if (this.FindControl<ZoomPathPlaneView>("PlaneView") is { } pv)
                    pv.Overview = FractalParamsViewModel.ToBitmap(px, W, H);
            });
        });
    }

    private void OnCameraPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_vm == null || sender is not Image { Source: { } src } img) return;
        // The picture is letterboxed (Stretch=Uniform): map to 0..1 over the picture.
        var b = img.Bounds;
        double scale = Math.Min(b.Width / src.Size.Width, b.Height / src.Size.Height);
        double w = src.Size.Width * scale, h = src.Size.Height * scale;
        var p = e.GetPosition(img);
        double x = (p.X - (b.Width - w) / 2) / w, y = (p.Y - (b.Height - h) / 2) / h;
        if (x < 0 || x > 1 || y < 0 || y > 1) return;
        if (_vm.AimAt(x, y)) _camDebounce.Start();
        e.Handled = true;
    }
}
