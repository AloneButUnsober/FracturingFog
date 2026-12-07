// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading.Tasks;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Threading;

using FracturingFog.Render;
using FracturingFog.UI.Avalonia.Controls.CameraPathEditor;
using FracturingFog.UI.Avalonia.Input;
using FracturingFog.UI.Avalonia.Themes;
using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>#2079 — the camera path editor (design board 23). Hosts the drawn
/// top / side / timing views, renders the camera view at the playhead off-screen
/// (debounced, newest wins) and picks the look-at target from a click on it.
/// Apply returns the track through the VM's <c>Result</c>.</summary>
public sealed partial class CameraPathEditorWindow : Window
{
    private const int CamW = 384, CamH = 216;

    private static readonly IBrush Warn = new SolidColorBrush(Color.Parse("#FFCC00"));
    private static readonly IBrush Normal = new SolidColorBrush(Color.Parse("#DCDCDC"));

    private readonly DispatcherTimer _camDebounce = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private int _camGeneration;
    private bool _camBusy;
    private CameraPathEditorViewModel? _vm;

    public CameraPathEditorWindow()
    {
        AvaloniaXamlLoader.Load(this);
        RedesignTheme.Apply(this);
        EscapeCloseBehavior.Attach(this);
        Services.WindowService.AttachUiScale(this);
        _camDebounce.Tick += (_, _) => { _camDebounce.Stop(); RenderCamera(); };
        if (this.FindControl<Image>("CameraImage") is { } img) img.PointerPressed += OnCameraPressed;
        DataContextChanged += (_, _) => Attach();
        Closed += (_, _) => _camDebounce.Stop();
    }

    private void Attach()
    {
        if (_vm != null)
        {
            _vm.PropertyChanged -= OnVmChanged;
            _vm.PlayheadChanged -= OnPlayhead;
        }
        _vm = DataContext as CameraPathEditorViewModel;
        foreach (var name in new[] { "TopView", "SideView", "TimingView" })
            if (this.FindControl<CameraPathViewBase>(name) is { } v) v.Vm = _vm;
        if (_vm == null) return;
        _vm.PropertyChanged += OnVmChanged;
        _vm.PlayheadChanged += OnPlayhead;
        _vm.CloseRequested += (_, _) => Close();
        SyncStatus();
        _camDebounce.Start();
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(CameraPathEditorViewModel.StatusWarn) or nameof(CameraPathEditorViewModel.Status))
            SyncStatus();
    }

    private void SyncStatus()
    {
        if (this.FindControl<TextBlock>("StatusText") is { } t && _vm != null)
            t.Foreground = _vm.StatusWarn ? Warn : Normal;
    }

    private void OnPlayhead(object? sender, EventArgs e)
    {
        _camDebounce.Stop();
        _camDebounce.Start();
    }

    // Off-screen render of the camera at the playhead; one at a time, newest wins.
    private void RenderCamera()
    {
        if (_vm is not { HasCameraView: true } vm) return;
        if (_camBusy) { _camDebounce.Start(); return; }
        var p = vm.ParametersAt(vm.Playhead);
        if (p == null) return;
        int gen = ++_camGeneration;
        _camBusy = true;
        Task.Run(() =>
        {
            var sw = Stopwatch.StartNew();
            uint[]? px = null;
            try { px = vm.RenderCameraView(p, CamW, CamH); }
            catch (Exception ex) { Console.Error.WriteLine($"[CameraPathEditor] camera view failed: {ex.Message}"); }
            long ms = sw.ElapsedMilliseconds;
            Dispatcher.UIThread.Post(() =>
            {
                _camBusy = false;
                if (gen != _camGeneration || px == null || px.Length < CamW * CamH) return;
                if (this.FindControl<Image>("CameraImage") is { } img)
                    img.Source = FractalParamsViewModel.ToBitmap(px, CamW, CamH);
                if (this.FindControl<TextBlock>("CameraMs") is { } t) t.Text = $"{ms} ms";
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
        if (_vm.PickTarget(new OverlayPoint(x, y), (double)CamW / CamH)) _camDebounce.Start();
        e.Handled = true;
    }
}
