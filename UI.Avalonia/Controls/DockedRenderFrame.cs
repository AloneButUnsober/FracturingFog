// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2067: wraps an editor window's content so the render can sit inside it.
//
//   ≥ 1500 px  Docked   — editor controls | splitter | live render mirror
//                         (RenderMirrorView: pill bar, bottom strip, corner stats)
//   560–1500   Floating — editor controls with a slim strip on top:
//                         "Render: own window · Snap beside me · Dock here"
//   < 560      Compact  — editor controls only (workspace panel, #2066)
//
// The docked view draws the same pictures as the render window (see RenderMirrorView and
// Docs/Technical/Docked-Render-Host-Spike-2067.md), at its own size, and the render window can be put
// away meanwhile (#2467, Services/RenderStage). "Float" in the pill bar keeps the editor floating at any
// width for the rest of the session.

using System;
using System.Collections.Generic;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

using FracturingFog.Input;
using FracturingFog.Render;
using FracturingFog.UI.Avalonia.Services;
using FracturingFog.UI.Avalonia.Themes;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>
/// #2068: an editor that lays the render out itself (e.g. the Color Theme
/// Editor's studio: library | render | inspector). The frame then does not
/// place the mirror or show its own strip; it tells the editor the mode and
/// offers its actions (Snap beside me, Dock here, Float).
/// </summary>
public interface IDockedRenderClient
{
    /// <summary>Called once, before the first <see cref="ApplyRenderMode"/>.</summary>
    void AttachFrame(DockedRenderFrame frame);

    /// <summary>The layout for the current width. In Docked mode the editor puts
    /// <see cref="DockedRenderFrame.Mirror"/> where it wants it.</summary>
    void ApplyRenderMode(DockedRenderMode mode);
}

/// <summary>Editor content plus a docked / floating render (#2067).</summary>
public sealed class DockedRenderFrame : UserControl
{
    private static readonly Dictionary<string, DockPreference> s_preference = new();
    private static readonly IBrush Dim = new SolidColorBrush(Color.Parse("#9B9B9B"));

    private readonly string _key;
    private readonly Func<Window?> _renderWindow;
    private readonly Control _editor;
    private readonly RenderMirrorView _mirror;
    private readonly Grid _grid = new();
    private readonly GridSplitter _splitter = new() { Width = 5, Background = new SolidColorBrush(Color.Parse("#2A2A2A")), ResizeDirection = GridResizeDirection.Columns };
    private readonly Border _strip;
    private readonly TextBlock _stats = new() { FontSize = 11, Foreground = Dim };
    private DockedRenderMode _mode = (DockedRenderMode)(-1);
    private readonly IDockedRenderClient? _client;
    private readonly IFractalRenderHost _host;
    private readonly IFractalInputController? _input;

    /// <param name="editor">The editor's own content.</param>
    /// <param name="key">Remembers Float / Dock per editor for the session.</param>
    /// <param name="host">Render host to mirror.</param>
    /// <param name="input">Input controller shared with the render window (orbit / zoom / pan).</param>
    /// <param name="renderWindow">The render window (for Snap beside me and Show).</param>
    public DockedRenderFrame(Control editor, string key, IFractalRenderHost host, IFractalInputController? input, Func<Window?> renderWindow)
    {
        _editor = editor ?? throw new ArgumentNullException(nameof(editor));
        _key = key;
        _renderWindow = renderWindow;
        _host = host;
        _input = input;
        _client = editor as IDockedRenderClient;

        _mirror = new RenderMirrorView(host, input, PictureMailbox.Rank.Docked)
        {
            TopOverlay = PillBar(),
            CornerOverlay = Glass.Pill(_stats),
        };
        _mirror.FrameShown += (_, _) => UpdateStats();

        _strip = FloatingStrip();
        // Theme only the frame's own parts: the editor keeps its own styles.
        RedesignTheme.Apply(_mirror);
        RedesignTheme.Apply(_strip);

        _grid.ColumnDefinitions = new ColumnDefinitions("*,Auto,0");
        _grid.RowDefinitions = new RowDefinitions("Auto,*");
        Grid.SetRow(_strip, 0);
        Grid.SetColumnSpan(_strip, 3);
        Grid.SetRow(_editor, 1);
        Grid.SetRow(_splitter, 1);
        Grid.SetColumn(_splitter, 1);
        Grid.SetRow(_mirror, 1);
        Grid.SetColumn(_mirror, 2);
        _grid.Children.Add(_strip);
        _grid.Children.Add(_editor);
        if (_client == null)
        {
            _grid.Children.Add(_splitter);
            _grid.Children.Add(_mirror);
        }
        Content = _grid;
        _client?.AttachFrame(this);

        SizeChanged += (_, e) => { if (_top == null) Apply(e.NewSize.Width); };
        Apply(0);
    }

    // Decide from the window's width, not from this control's own bounds: a
    // layout with a large minimum (e.g. the theme editor's floating three
    // columns) is arranged at its desired width inside the UI-scale wrapper,
    // so it would hold the frame wide enough never to switch to compact (#2068).
    private double _offered;
    private TopLevel? _top;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _top = TopLevel.GetTopLevel(this);
        if (_top != null) { _top.SizeChanged += OnTopSized; _top.PropertyChanged += OnTopChanged; }
        OnTopSized(null, null);
        _stage = RenderStage.Of(_renderWindow());
        _stage?.Enter(this);
        PlaceLayer();
        ShowAwayChoice();
        RenderStage.ChoiceChanged += OnAwayChoice;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_top != null) { _top.SizeChanged -= OnTopSized; _top.PropertyChanged -= OnTopChanged; }
        RenderStage.ChoiceChanged -= OnAwayChoice;
        var window = Window;
        PlaceLayer(leaving: true);
        _top = null;
        _stage?.Leave(this, window);
        _stage = null;
    }

    // ── The render window meanwhile (#2467) ─────────────────────────────────

    private RenderStage? _stage;
    private CheckBox? _away;

    /// <summary>The editor's window; null while the frame is in none.</summary>
    public Window? Window => _top as Window;

    private void ShowAwayChoice()
    {
        if (_stage == null || _mirror.TopRightOverlay != null) return;
        _away = new CheckBox { Content = "Minimise render window", IsChecked = RenderStage.PutAwayWhileDocked, FontSize = 11, MinHeight = 0, Padding = new Thickness(6, 0, 0, 0) };
        Help.SetTopic(_away, "render.docked");
        ToolTip.SetTip(_away, "Keep the render window minimised while the render is docked in an editor. It comes back when you float the render, close the editor or press F7, and by its taskbar button. Open tool windows stay open.");
        _away.IsCheckedChanged += (_, _) => { if (_away.IsChecked is { } on && on != RenderStage.PutAwayWhileDocked) _stage?.Choose(on); };
        _mirror.TopRightOverlay = Glass.Pill(_away);
    }

    private void OnAwayChoice(object? s, EventArgs e) { if (_away != null) _away.IsChecked = RenderStage.PutAwayWhileDocked; }

    private void OnTopSized(object? sender, SizeChangedEventArgs? e)
    {
        if (_top == null) return;
        double scale = FracturingFog.UI.Avalonia.Services.UiScaleService.Scale;
        _offered = _top.ClientSize.Width / (scale > 0 ? scale : 1);
        Apply(_offered);
    }

    /// <summary>Current layout.</summary>
    public DockedRenderMode Mode => _mode;

    /// <summary>The mirror (editors put their own overlays in its slots, #2068 / #2069).</summary>
    public RenderMirrorView Mirror => _mirror;

    /// <summary>The render host being mirrored (for editors that read frames, e.g. a histogram).</summary>
    public IFractalRenderHost Host => _host;

    /// <summary>A further mirror of the same render (e.g. a small live preview in the floating layout).</summary>
    public RenderMirrorView CreateMirror(bool withInput = false)
    {
        var m = new RenderMirrorView(_host, withInput ? _input : null);
        RedesignTheme.Apply(m);
        return m;
    }

    /// <summary>"Snap render window beside me".</summary>
    public void SnapBeside() => SnapRenderBeside();

    /// <summary>"Dock render here".</summary>
    public void Dock() => DockHere();

    /// <summary>"Float": keep the render in its own window.</summary>
    public void Float()
    {
        Preference = DockPreference.Floating;
        Reapply();
        ShowRenderWindow();
    }

    /// <summary>Bring the render window forward.</summary>
    public void ShowRender() => ShowRenderWindow();

    private DockPreference Preference
    {
        get => s_preference.TryGetValue(_key, out var v) ? v : DockPreference.Auto;
        set => s_preference[_key] = value;
    }

    private void Apply(double width)
    {
        var mode = DockedRenderLayout.ModeFor(width, Preference);
        if (mode == _mode) return;
        _mode = mode;
        if (_client != null)
        {
            _strip.IsVisible = false;
            Grid.SetColumnSpan(_editor, 3);
            _client.ApplyRenderMode(mode);
            PlaceLayer();
            _stage?.Update();
            return;
        }
        bool docked = mode == DockedRenderMode.Docked;
        _strip.IsVisible = mode == DockedRenderMode.Floating;
        _splitter.IsVisible = docked;
        _mirror.IsVisible = docked;
        Grid.SetColumnSpan(_editor, docked ? 1 : 3);
        _grid.ColumnDefinitions[0] = new ColumnDefinition(docked ? new GridLength(0.42, GridUnitType.Star) : new GridLength(1, GridUnitType.Star))
        {
            MinWidth = docked ? DockedRenderLayout.EditorMinWidth : 0,
        };
        _grid.ColumnDefinitions[2] = new ColumnDefinition(docked ? new GridLength(0.58, GridUnitType.Star) : new GridLength(0))
        {
            MinWidth = docked ? DockedRenderLayout.RenderMinWidth : 0,
        };
        _stage?.Update();
    }

    // ── On the render window's picture (#2472) ──────────────────────────────

    private RenderLayer? _layer;

    /// <summary>What the editor lays on the picture of the render window while the render is not docked
    /// here; it is there while the editor is open and the picture has room (<see cref="RenderLayer.IsShown"/>).
    /// Null: nothing.</summary>
    public RenderLayer? OnRenderWindow
    {
        get => _layer;
        set
        {
            if (ReferenceEquals(_layer, value)) return;
            PlaceLayer(leaving: true);
            _layer = value;
            PlaceLayer();
        }
    }

    private void OnTopChanged(object? s, AvaloniaPropertyChangedEventArgs e) { if (e.Property == IsVisibleProperty) PlaceLayer(); }

    private void PlaceLayer(bool leaving = false)
    {
        if (_layer == null || _stage?.Overlay is not { } on) return;
        if (!leaving && _mode != DockedRenderMode.Docked && _top is { IsVisible: true }) on.Add(_layer);
        else on.Remove(_layer);
    }

    // ── Overlays ────────────────────────────────────────────────────────────

    private Control PillBar()
    {
        var live = new TextBlock { Text = "● Live render", FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Foreground = new SolidColorBrush(Color.Parse("#FFCC00")) };
        var floatBtn = new Button { Content = "⧉ Float", Classes = { "pill" }, Padding = new Thickness(8, 1) };
        ToolTip.SetTip(floatBtn, "Show the render in its own window instead (stays floating until you dock it again)");
        floatBtn.Click += (_, _) => Float();
        var renderBtn = new Button { Content = "Render window", Classes = { "pill" }, Padding = new Thickness(8, 1) };
        ToolTip.SetTip(renderBtn, "Bring the render window to the front (toolbar, status bar, recording)");
        renderBtn.Click += (_, _) => ShowRenderWindow();
        return Glass.Pill(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { live, floatBtn, renderBtn } });
    }

    private Border FloatingStrip()
    {
        var text = new TextBlock { Text = "The render is in its own window.", Foreground = Dim, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        var snap = new Button { Content = "Snap render window beside me", Classes = { "pill" } };
        ToolTip.SetTip(snap, "Move the render window next to this editor, at the same height, without overlapping it");
        snap.Click += (_, _) => SnapRenderBeside();
        var dock = new Button { Content = "Dock render here", Classes = { "pill", "dock" } };
        ToolTip.SetTip(dock, $"Show the render inside this editor (widens the window to {DockedRenderLayout.DockWidth:0} px when the screen allows)");
        dock.Click += (_, _) => DockHere();
        return new Border
        {
            Padding = new Thickness(10, 6),
            Background = new SolidColorBrush(Color.Parse("#1A1A1A")),
            BorderBrush = new SolidColorBrush(Color.Parse("#333333")),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 10, LineSpacing = 6, Children = { text, snap, dock } },
        };
    }

    private void UpdateStats()
    {
        var s = _mirror.FrameSize;
        _stats.Text = $"{s.Width}×{s.Height} · {_mirror.MirrorFps} fps";
    }

    // ── Actions ─────────────────────────────────────────────────────────────

    private void Reapply()
    {
        _mode = (DockedRenderMode)(-1);
        Apply(_offered > 0 ? _offered : Bounds.Width);
    }

    private void ShowRenderWindow()
    {
        var w = _renderWindow();
        if (w == null) return;
        if (_stage != null && w.WindowState == WindowState.Minimized) _stage.CallBack();
        else if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
        w.Activate();
    }

    private void DockHere()
    {
        Preference = DockPreference.Docked;
        var win = TopLevel.GetTopLevel(this) as Window;
        double width = _offered > 0 ? _offered : Bounds.Width;
        if (win != null && width < DockedRenderLayout.DockedFrom && win.WindowState == WindowState.Normal)
        {
            var screen = win.Screens.ScreenFromWindow(win);
            double scale = screen?.Scaling ?? 1;
            double avail = screen != null ? screen.WorkingArea.Width / scale : DockedRenderLayout.DockWidth;
            double extra = Math.Max(0, win.Bounds.Width - width);   // window chrome around the frame
            double want = Math.Min(DockedRenderLayout.DockWidth + extra, avail);
            win.Width = want;
            if (screen != null)
            {
                double left = screen.WorkingArea.X / scale, right = left + avail;
                double x = win.Position.X / scale;
                if (x + want > right) win.Position = new PixelPoint((int)((right - want) * scale), win.Position.Y);
                else if (x < left) win.Position = new PixelPoint((int)(left * scale), win.Position.Y);
            }
        }
        Dispatcher.UIThread.Post(Reapply, DispatcherPriority.Background);
    }

    private void SnapRenderBeside()
    {
        var editorWin = TopLevel.GetTopLevel(this) as Window;
        var render = _renderWindow();
        if (editorWin == null || render == null) return;
        var screen = editorWin.Screens.ScreenFromWindow(editorWin);
        if (screen == null) return;
        double scale = screen.Scaling;
        var wa = screen.WorkingArea;
        var work = new ScreenRect(wa.X / scale, wa.Y / scale, wa.Width / scale, wa.Height / scale);
        var ed = new ScreenRect(editorWin.Position.X / scale, editorWin.Position.Y / scale, editorWin.Bounds.Width, editorWin.Bounds.Height);
        _stage?.CallBack();
        if (render.WindowState != WindowState.Normal) render.WindowState = WindowState.Normal;
        var place = DockedRenderLayout.SnapBeside(ed, work, render.Bounds.Width, render.Bounds.Height);
        render.Width = place.Width;
        render.Height = place.Height;
        render.Position = new PixelPoint((int)Math.Round(place.X * scale), (int)Math.Round(place.Y * scale));
        render.Activate();
        editorWin.Activate();
    }
}
