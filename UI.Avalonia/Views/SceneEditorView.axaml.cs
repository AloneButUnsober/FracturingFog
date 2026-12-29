// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2078 — Scene Editor timeline (design board 22). The XAML declares each
// section once as a named part; this code places the parts by the editor's
// width (DockedRenderFrame decides the mode, #2067):
//
//   Docked    header / Add to timeline | preview (camera path + safe frame
//             over the live render) · transport · timeline | inspector
//   Floating  header / Add to timeline | small live preview + Snap / Dock ·
//             transport · timeline | inspector
//   Compact   header / transport · timeline / inspector
//
// Render video… opens SceneRenderVideoView in its own window.

using System;
using System.Linq;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.VisualTree;

using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.Controls.SceneTimeline;
using FracturingFog.UI.Avalonia.Themes;
using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>
/// Avalonia Scene Editor (Scene Engine Roadmap S5, timeline redesign #2078).
/// Hosted modeless by MainWindow.SyncSceneEditor inside a
/// <see cref="DockedRenderFrame"/>; ShellViewModel wires the VM events
/// (SceneSavedToLibrary, PreviewShotRequested, PlayFromRequested,
/// SeekRequested, …).
/// </summary>
public sealed partial class SceneEditorView : UserControl, IDockedRenderClient
{
    private static readonly IBrush Rule = new SolidColorBrush(Color.Parse("#2E2E2E"));
    private static readonly IBrush Dim = new SolidColorBrush(Color.Parse("#8C8C8C"));

    private SceneEditorViewModel? _vm;
    private DockedRenderFrame? _frame;
    private DockedRenderMode _mode = (DockedRenderMode)(-1);

    private readonly ContentControl _host;
    private readonly Control _header, _library, _toolbar, _transport, _timelineArea, _inspector;
    private readonly SceneTimelineCanvas _timeline;
    private readonly ScrollBar _scroll;
    private readonly ScenePreviewOverlay _overlay = new();
    private RenderMirrorView? _preview;   // floating layout's small live copy
    private RenderMirrorView? _overlayMirror;
    private Window? _renderVideoWindow;
    private bool _syncingScroll;

    public SceneEditorView()
    {
        AvaloniaXamlLoader.Load(this);
        RedesignTheme.Apply(this);
        _host = this.FindControl<ContentControl>("LayoutHost")!;
        _header = Part("HeaderBar");
        _library = Part("LibraryPanel");
        _toolbar = Part("PreviewToolbar");
        _transport = Part("TransportBar");
        _timelineArea = Part("TimelineArea");
        _inspector = Part("Inspector");
        _timeline = this.FindControl<SceneTimelineCanvas>("Timeline")!;
        _scroll = this.FindControl<ScrollBar>("TimelineScroll")!;

        _timeline.ViewChanged += (_, _) => SyncScrollBar();
        _timeline.SizeChanged += (_, _) => SyncScrollBar();
        _scroll.ValueChanged += (_, e) =>
        {
            if (_syncingScroll) return;
            _timeline.SetScroll(e.NewValue);
        };

        SizeChanged += (_, e) =>
        {
            if (_mode == DockedRenderMode.Floating && _narrow != e.NewSize.Width < ThreeColumnsFrom) Build();
        };

        DataContextChanged += (_, _) =>
        {
            if (_vm != null)
            {
                _vm.DrawCameraPathRequested -= OnDrawCameraPath;
                _vm.EditZoomPathRequested -= OnEditZoomPath;
                _vm.RenderVideoRequested -= OnRenderVideo;
                _vm.TimelineChanged -= OnTimelineChanged;
            }
            _vm = DataContext as SceneEditorViewModel;
            if (_vm != null)
            {
                _vm.DrawCameraPathRequested += OnDrawCameraPath;
                _vm.EditZoomPathRequested += OnEditZoomPath;
                _vm.RenderVideoRequested += OnRenderVideo;
                _vm.TimelineChanged += OnTimelineChanged;
            }
            _overlay.Attach(_vm, _overlayMirror);
            SyncScrollBar();
        };

        // Space plays / pauses unless a text box or a number box has the keyboard.
        AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);

        Loaded += (_, _) =>
        {
            if (_mode == (DockedRenderMode)(-1)) ApplyRenderMode(DockedRenderLayout.ModeFor(Bounds.Width, DockPreference.Auto));
        };
    }

    private Control Part(string name) => this.FindControl<Control>(name)!;

    // ── IDockedRenderClient ─────────────────────────────────────────────────

    public void AttachFrame(DockedRenderFrame frame) => _frame = frame;

    public void ApplyRenderMode(DockedRenderMode mode)
    {
        if (mode == _mode) return;
        _mode = mode;
        Build();
    }

    /// <summary>#2462: beside the library and the inspector the timeline has room from this width on. Narrower, it
    /// takes the whole width, with the two side by side under it.</summary>
    public const double ThreeColumnsFrom = 1000;
    private bool _narrow;

    private void Build()
    {
        DetachAll();
        _narrow = _mode == DockedRenderMode.Floating && Bounds.Width > 0 && Bounds.Width < ThreeColumnsFrom;
        // They draw on the live copy, which has no room there.
        Part("PathChip").IsVisible = Part("SafeChip").IsVisible = !_narrow;
        _host.Content = _mode switch
        {
            DockedRenderMode.Docked => BuildDocked(),
            DockedRenderMode.Compact => BuildCompact(),
            _ => _narrow ? BuildNarrow() : BuildFloating(),
        };
    }

    private void DetachAll()
    {
        foreach (var c in new[] { _header, _library, _toolbar, _transport, _timelineArea, _inspector })
            Detach(c);
        if (_frame != null)
        {
            Detach(_frame.Mirror);
            _frame.Mirror.TopOverlay = null;
            _frame.Mirror.BottomOverlay = null;
            _frame.Mirror.CornerOverlay = null;
            _frame.Mirror.FrameOverlay = null;
        }
        if (_preview != null)
        {
            Detach(_preview);
            _preview.FrameOverlay = null;
        }
        SetOverlayMirror(null);
    }

    private static void Detach(Control c)
    {
        switch (c.Parent)
        {
            case Panel p: p.Children.Remove(c); break;
            case ContentControl cc when ReferenceEquals(cc.Content, c): cc.Content = null; break;
            case Decorator d when ReferenceEquals(d.Child, c): d.Child = null; break;
            case global::Avalonia.Controls.Presenters.ContentPresenter cp when ReferenceEquals(cp.Content, c): cp.Content = null; break;
        }
    }

    private void SetOverlayMirror(RenderMirrorView? mirror)
    {
        if (_overlayMirror != null && !ReferenceEquals(_overlayMirror, mirror)) _overlayMirror.FrameOverlay = null;
        _overlayMirror = mirror;
        if (mirror != null) mirror.FrameOverlay = _overlay;
        _overlay.Attach(_vm, mirror);
    }

    private static Border Pane(Control child, Thickness border, Thickness padding)
        => new() { Child = child, BorderBrush = Rule, BorderThickness = border, Padding = padding };

    // The row of the splitter is 5 high; neither row beside it can be pushed out of view.
    private static RowDefinitions SplitRows(string heights)
    {
        var rows = new RowDefinitions(heights);
        int split = rows.IndexOf(rows.Single(r => r.Height.IsAbsolute && r.Height.Value == 5));
        rows[split - 1].MinHeight = rows[split + 1].MinHeight = 120;
        return rows;
    }

    private Control BuildDocked()
    {
        var root = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(_header, Dock.Top);
        root.Children.Add(_header);

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("238,*,312") };
        grid.Children.Add(Pane(_library, new Thickness(0, 0, 1, 0), new Thickness(12, 10)));

        // Centre: toolbar / render and transport / splitter / timeline. A splitter resizes the rows right beside it, so the
        // transport is in one row with the render (#2489).
        var centre = new Grid { RowDefinitions = SplitRows("Auto,*,5,320") };
        var picture = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        Grid.SetRow(picture, 1);
        centre.Children.Add(picture);
        var tb = new Border { Child = _toolbar, Padding = new Thickness(12, 8) };
        centre.Children.Add(tb);
        if (_frame != null)
        {
            var m = _frame.Mirror;
            m.IsVisible = true;
            Grid.SetRow(m, 0);
            picture.Children.Add(m);
            SetOverlayMirror(m);
        }
        Grid.SetRow(_transport, 1);
        picture.Children.Add(_transport);
        var split = new GridSplitter { Height = 5, Background = new SolidColorBrush(Color.Parse("#2A2A2A")), ResizeDirection = GridResizeDirection.Rows };
        Grid.SetRow(split, 2);
        centre.Children.Add(split);
        Grid.SetRow(_timelineArea, 3);
        centre.Children.Add(_timelineArea);
        Grid.SetColumn(centre, 1);
        grid.Children.Add(centre);

        var ib = Pane(_inspector, new Thickness(1, 0, 0, 0), new Thickness(12, 6));
        Grid.SetColumn(ib, 2);
        grid.Children.Add(ib);
        root.Children.Add(grid);
        return root;
    }

    private Control BuildFloating()
    {
        var root = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(_header, Dock.Top);
        root.Children.Add(_header);

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("236,*,320") };
        grid.Children.Add(Pane(_library, new Thickness(0, 0, 1, 0), new Thickness(10, 10)));

        var centre = new DockPanel { LastChildFill = true };
        var top = new DockPanel { LastChildFill = true, Margin = new Thickness(12, 8) };
        var side = new StackPanel { Spacing = 8, Width = 210, Margin = new Thickness(10, 0, 0, 0) };
        side.Children.Add(new TextBlock
        {
            Text = "The render is in its own window; this is a live copy with the camera path and safe frame on it.",
            Foreground = Dim, FontSize = 11, TextWrapping = TextWrapping.Wrap,
        });
        var (snap, dock) = RenderButtons();
        side.Children.Add(snap);
        side.Children.Add(dock);
        DockPanel.SetDock(side, Dock.Right);
        top.Children.Add(side);
        var stack = new StackPanel { Spacing = 6 };
        stack.Children.Add(_toolbar);
        if (_frame != null)
        {
            _preview ??= _frame.CreateMirror();
            _preview.Height = 220;
            stack.Children.Add(new Border { Child = _preview, CornerRadius = new CornerRadius(4), ClipToBounds = true, BorderBrush = new SolidColorBrush(Color.Parse("#3A3A3A")), BorderThickness = new Thickness(1) });
            SetOverlayMirror(_preview);
        }
        top.Children.Add(stack);
        DockPanel.SetDock(top, Dock.Top);
        centre.Children.Add(top);
        DockPanel.SetDock(_transport, Dock.Top);
        centre.Children.Add(_transport);
        centre.Children.Add(_timelineArea);
        Grid.SetColumn(centre, 1);
        grid.Children.Add(centre);

        var ib = Pane(_inspector, new Thickness(1, 0, 0, 0), new Thickness(10, 6));
        Grid.SetColumn(ib, 2);
        grid.Children.Add(ib);
        root.Children.Add(grid);
        return root;
    }

    private (Button Snap, Button Dock) RenderButtons()
    {
        var snap = new Button { Classes = { "action", "neutral" }, Content = "Snap render window beside me", HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
        ToolTip.SetTip(snap, "Move the render window next to this editor, the same height, without overlapping it");
        snap.Click += (_, _) => _frame?.SnapBeside();
        var dock = new Button { Classes = { "pill", "dock" }, Content = "Dock render here", HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
        ToolTip.SetTip(dock, "Show the render inside this editor (widens the window when the screen allows)");
        dock.Click += (_, _) => _frame?.Dock();
        return (snap, dock);
    }

    // #2462: 560 to 1000 px.
    private Control BuildNarrow()
    {
        var root = new Grid { RowDefinitions = SplitRows("Auto,Auto,Auto,240,5,*") };
        root.Children.Add(_header);
        var tools = new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Margin = new Thickness(12, 8) };
        var (snap, dock) = RenderButtons();
        tools.Children.Add(_toolbar);
        tools.Children.Add(snap);
        tools.Children.Add(dock);
        Grid.SetRow(tools, 1);
        root.Children.Add(tools);
        Grid.SetRow(_transport, 2);
        root.Children.Add(_transport);
        Grid.SetRow(_timelineArea, 3);
        root.Children.Add(_timelineArea);
        var split = new GridSplitter { Height = 5, Background = new SolidColorBrush(Color.Parse("#2A2A2A")), ResizeDirection = GridResizeDirection.Rows };
        Grid.SetRow(split, 4);
        root.Children.Add(split);
        var low = new Grid { ColumnDefinitions = new ColumnDefinitions("236,*") };
        low.Children.Add(Pane(_library, new Thickness(0, 0, 1, 0), new Thickness(10, 10)));
        var ib = new Border { Child = _inspector, Padding = new Thickness(10, 6) };
        Grid.SetColumn(ib, 1);
        low.Children.Add(ib);
        Grid.SetRow(low, 5);
        root.Children.Add(low);
        return root;
    }

    private Control BuildCompact()
    {
        var root = new Grid { RowDefinitions = SplitRows("Auto,Auto,260,5,*") };
        root.Children.Add(_header);
        Grid.SetRow(_transport, 1);
        root.Children.Add(_transport);
        Grid.SetRow(_timelineArea, 2);
        root.Children.Add(_timelineArea);
        var split = new GridSplitter { Height = 5, Background = new SolidColorBrush(Color.Parse("#2A2A2A")), ResizeDirection = GridResizeDirection.Rows };
        Grid.SetRow(split, 3);
        root.Children.Add(split);
        var ib = new Border { Child = _inspector, Padding = new Thickness(10, 4) };
        Grid.SetRow(ib, 4);
        root.Children.Add(ib);
        return root;
    }

    // ── Timeline scroll bar ─────────────────────────────────────────────────

    private void OnTimelineChanged(object? sender, EventArgs e) => SyncScrollBar();

    private void SyncScrollBar()
    {
        if (_vm == null) return;
        var s = _timeline.Scale;
        double visible = Math.Max(0, (_timeline.Bounds.Width - 2 * TimelineScale.Pad) / s.PixelsPerSecond);
        double total = _vm.TotalSeconds;
        _syncingScroll = true;
        try
        {
            _scroll.Maximum = Math.Max(0, total - visible);
            _scroll.ViewportSize = visible;
            _scroll.SmallChange = Math.Max(0.1, visible / 20);
            _scroll.LargeChange = Math.Max(0.5, visible * 0.8);
            _scroll.Value = Math.Clamp(s.ScrollSeconds, 0, _scroll.Maximum);
            _scroll.IsVisible = _scroll.Maximum > 1e-6;
        }
        finally { _syncingScroll = false; }
    }

    // ── Keyboard ────────────────────────────────────────────────────────────

    private void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (_vm == null || e.Key != Key.Space || e.KeyModifiers != KeyModifiers.None) return;
        if (e.Source is TextBox or NumericUpDown || (e.Source as Visual)?.FindAncestorOfType<TextBox>() != null) return;
        _vm.PlayPauseCommand.Execute().Subscribe();
        e.Handled = true;
    }

    // ── Library cards: click / drag onto the timeline ───────────────────────

    private PointerPressedEventArgs? _cardPress;
    private SceneLibraryItem? _cardItem;
    private Point _cardStart;

    private void OnCardPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control { DataContext: SceneLibraryItem item } c || !e.GetCurrentPoint(c).Properties.IsLeftButtonPressed) return;
        if (e.ClickCount >= 2)
        {
            _cardPress = null;
            _vm?.ActivateLibraryItem(item);
            e.Handled = true;
            return;
        }
        _cardPress = e;
        _cardItem = item;
        _cardStart = e.GetPosition(this);
    }

    private async void OnCardMoved(object? sender, PointerEventArgs e)
    {
        if (_cardPress == null || _cardItem == null) return;
        var p = e.GetPosition(this);
        if (Math.Abs(p.X - _cardStart.X) < 4 && Math.Abs(p.Y - _cardStart.Y) < 4) return;
        var press = _cardPress;
        var item = _cardItem;
        _cardPress = null;
        _cardItem = null;
        try
        {
            var data = new DataTransfer();
            data.Add(DataTransferItem.Create(SceneTimelineCanvas.AssetFormat, $"{item.Tab}|{item.Name}"));
            await DragDrop.DoDragDropAsync(press, data, DragDropEffects.Copy);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[SceneEditorView] Library drag failed: {ex.Message}");
        }
    }

    private void OnCardReleased(object? sender, PointerReleasedEventArgs e)
    {
        _cardPress = null;
        _cardItem = null;
    }

    // ── Lane label buttons ──────────────────────────────────────────────────

    private void OnAddGlobalTrack(object? sender, RoutedEventArgs e)
        => _timeline.ShowAddGlobalMenu(sender as Control);

    private void OnRemoveGlobalTrack(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: SceneTimelineLane { Item: SceneGlobalTrackRowViewModel track } })
            _vm?.RemoveGlobalTrack(track);
    }

    // ── Render video… window ────────────────────────────────────────────────

    private void OnRenderVideo(object? sender, EventArgs e)
    {
        if (_vm == null) return;
        if (_renderVideoWindow != null)
        {
            _renderVideoWindow.Activate();
            return;
        }
        var owner = TopLevel.GetTopLevel(this) as Window;
        var win = new Window
        {
            Title = "Render video",
            Width = 620,
            Height = 520,
            MinWidth = 420,
            MinHeight = 360,
            Background = new SolidColorBrush(Color.Parse("#1C1C1C")),
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new SceneRenderVideoView { DataContext = _vm },
        };
        win.Closed += (_, _) => _renderVideoWindow = null;
        _renderVideoWindow = win;
        if (owner != null) win.Show(owner);
        else win.Show();
    }

    // #1056 / #2079 — the camera path editor (modal) for one shot.
    private async void OnDrawCameraPath(object? sender, SceneShotRowViewModel row)
    {
        try
        {
            // #2079 — the camera path editor (board 23) replaces the #1056 draw dialog.
            if (_vm == null) return;
            _vm.CameraPathPreviewRenderer ??= FractalParamsViewModel.PresetThumbnailProvider;
            var vm = new CameraPathEditorViewModel(_vm.CameraPathEditorContextFor(row));
            var win = new CameraPathEditorWindow { DataContext = vm };
            await Services.WindowService.ShowDialogAsync(win, TopLevel.GetTopLevel(this) as Window);
            if (vm.Result != null) row.ReplaceCameraTrack(vm.Result);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[SceneEditorView] Camera path editor failed: {ex.Message}");
        }
    }

    // #2193 — the camera path editor's Zoom path mode (modal) for a 2D shot.
    private async void OnEditZoomPath(object? sender, SceneShotRowViewModel row)
    {
        try
        {
            if (_vm == null) return;
            var vm = new ZoomPathEditorViewModel(_vm.ZoomPathEditorContextFor(row));
            var win = new ZoomPathEditorWindow { DataContext = vm };
            await Services.WindowService.ShowDialogAsync(win, TopLevel.GetTopLevel(this) as Window);
            if (vm.Result != null) row.ReplaceView2DTrack(vm.Result);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[SceneEditorView] Zoom path editor failed: {ex.Message}");
        }
    }
}
