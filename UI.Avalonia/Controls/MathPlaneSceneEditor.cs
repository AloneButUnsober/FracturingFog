// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// UI.Avalonia/Controls/MathPlaneSceneEditor.cs
//
// #2220 — the scene text of Math Plane 2D and 3D in the shared code editor: one
// statement per line, checked while typing, applied when the box is left or with
// Ctrl+Enter. The stored text keeps its one-line form (statements separated by ';'),
// so a region, --param MathPlaneScene and the Command panel see what they always saw.

using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FracturingFog.Models;
using FracturingFog.UI.Avalonia.Services;

namespace FracturingFog.UI.Avalonia.Controls;

public sealed class MathPlaneSceneEditor : UserControl
{
    public const string PrefsKey = "MathPlaneScene";
    /// <summary>The height the user has dragged, shared by 2D and 3D.</summary>
    public const string HeightKey = PrefsKey + ".Height";

    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<MathPlaneSceneEditor, string?>(nameof(Text), defaultBindingMode: BindingMode.TwoWay);
    public static readonly StyledProperty<bool> Is3DProperty =
        AvaloniaProperty.Register<MathPlaneSceneEditor, bool>(nameof(Is3D));

    public static readonly StyledProperty<bool> GripBelowProperty =
        AvaloniaProperty.Register<MathPlaneSceneEditor, bool>(nameof(GripBelow));

    /// <summary>The grip for the height is under the box. Else above it, for a box at the bottom of its panel.</summary>
    public bool GripBelow { get => GetValue(GripBelowProperty); set => SetValue(GripBelowProperty, value); }

    /// <summary>The stored scene text. Written when an edit is applied, not while typing.</summary>
    public string? Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }
    /// <summary>The Math Plane 3D grammar.</summary>
    public bool Is3D { get => GetValue(Is3DProperty); set => SetValue(Is3DProperty, value); }

    /// <summary>The code editor inside.</summary>
    public DslCodeEditor Editor { get; }

    /// <summary>Drag it to size the box; a double click makes the box as tall as its text again.</summary>
    public Border Grip { get; }

    private readonly TextBlock _error, _pending;
    private readonly StackPanel _rows;
    private (double Y, double Height, double Low)? _drag;
    private readonly DispatcherTimer _check = new() { Interval = TimeSpan.FromMilliseconds(1200) };
    private bool _loading;

    public MathPlaneSceneEditor()
    {
        Editor = new DslCodeEditor
        {
            Language = DslLanguage.MathPlaneScene, PrefsKey = PrefsKey, WordWrap = true,
            FontFamily = new FontFamily("Consolas, Menlo, monospace"), FontSize = 12, Height = MinHeightPx,
            Background = new SolidColorBrush(Color.Parse("#151515")), Foreground = Brushes.White,
        };
        _error = new TextBlock { Foreground = new SolidColorBrush(Color.Parse("#FFCC00")), TextWrapping = TextWrapping.Wrap, IsVisible = false };
        _pending = new TextBlock
        {
            Text = "Not applied yet: press Ctrl+Enter or leave the box.", FontSize = 11, TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(Color.Parse("#9B9B9B")), IsVisible = false,
        };
        Grip = new Border
        {
            Height = 10, Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.SizeNorthSouth),
            Child = new Border { Width = 44, Height = 3, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(Color.Parse("#7A7A7A")), IsHitTestVisible = false },
        };
        ToolTip.SetTip(Grip, "Drag to make the box taller or shorter. Double-click: as tall as the text.");
        Grip.PointerPressed += OnGripPressed;
        Grip.PointerMoved += OnGripMoved;
        Grip.PointerReleased += (_, _) => EndDrag();
        Grip.PointerCaptureLost += (_, _) => EndDrag();
        Content = _rows = new StackPanel
        {
            Spacing = 4,
            Children = { Grip, new Border { Child = Editor, BorderBrush = new SolidColorBrush(Color.Parse("#3A3A3A")), BorderThickness = new Thickness(1) }, _error, _pending },
        };

        Editor.PropertyChanged += (_, e) =>
        {
            if (e.Property != DslCodeEditor.TextProperty) return;
            SyncHeight();
            if (_loading) return;
            IsPending = true;
            _check.Stop();
            _check.Start();
        };
        _check.Tick += (_, _) => Check();
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        AttachedToVisualTree += (_, _) => { DslEditorPrefsService.KeptSizeChanged += OnSize; SyncHeight(); };
        DetachedFromVisualTree += (_, _) => { DslEditorPrefsService.KeptSizeChanged -= OnSize; _check.Stop(); };
    }

    private const double MinHeightPx = 140, MaxHeightPx = 420, LineHeightPx = 17, SmallestPx = 60;

    // What the user has dragged; else as tall as the text with a line to spare, and past the limit the box scrolls.
    private void SyncHeight()
        => Editor.Height = DslEditorPrefsService.GetSize(HeightKey) ?? Math.Clamp(((Editor.Text ?? "").AsSpan().Count('\n') + 2) * LineHeightPx + 6, MinHeightPx, MaxHeightPx);

    private void OnSize(string key) { if (key == HeightKey && _drag == null) SyncHeight(); }

    private void OnGripPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(Grip).Properties.IsLeftButtonPressed || TopLevel.GetTopLevel(this) is not { } top) return;
        e.Handled = true;
        if (e.ClickCount == 2) { DslEditorPrefsService.SetSize(HeightKey, null); SyncHeight(); return; }
        _drag = (e.GetPosition(top).Y, Editor.Bounds.Height, LowerEdge(this.FindAncestorOfType<ScrollViewer>()));
        e.Pointer.Capture(Grip);
    }

    private void OnGripMoved(object? sender, PointerEventArgs e)
    {
        if (_drag is not { } d || TopLevel.GetTopLevel(this) is not { } top) return;
        double scale = this.TransformToVisual(top)?.M22 ?? 1;   // the UI scale
        double by = (e.GetPosition(top).Y - d.Y) / scale;
        double most = Math.Max(200, top.ClientSize.Height / scale - 120);   // the grip stays in reach
        Editor.Height = Math.Clamp(d.Height + (GripBelow ? by : -by), SmallestPx, most);
        // Above the box: its lower edge stays, and the panel scrolls by what the box has grown.
        if (GripBelow || this.FindAncestorOfType<ScrollViewer>() is not { } panel) return;
        UpdateLayout();
        panel.Offset += new Vector(0, LowerEdge(panel) - d.Low);
    }

    private double LowerEdge(Visual? of) => of == null ? 0 : Editor.TranslatePoint(new Point(0, Editor.Bounds.Height), of)?.Y ?? 0;

    private void EndDrag()
    {
        if (_drag is not { } d) return;
        _drag = null;
        if (Editor.Height != d.Height) DslEditorPrefsService.SetSize(HeightKey, Editor.Height);
    }

    /// <summary>The box holds an edit that is not applied yet.</summary>
    public bool IsPending
    {
        get => _pending.IsVisible;
        private set => _pending.IsVisible = value;
    }

    /// <summary>What the message under the box says, or null.</summary>
    public string? Error => _error.IsVisible ? _error.Text : null;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextProperty) Load();
        else if (change.Property == GripBelowProperty) _rows.Children.Move(_rows.Children.IndexOf(Grip), GripBelow ? 1 : 0);
        else if (change.Property == Is3DProperty)
        {
            Editor.Language = Is3D ? DslLanguage.MathPlane3DScene : DslLanguage.MathPlaneScene;
            Check();
        }
        // Leaving the box applies the text, as the plain box always did.
        else if (change.Property == IsKeyboardFocusWithinProperty && !IsKeyboardFocusWithin) Apply();
    }

    // Show the stored text. An edit of ours that comes back leaves the box alone (its line
    // breaks and the caret stay).
    private void Load()
    {
        string stored = Text ?? "";
        if (MathPlaneSceneLanguage.ToStored(Editor.Text) != MathPlaneSceneLanguage.ToStored(stored) || string.IsNullOrEmpty(Editor.Text))
        {
            _loading = true;
            try { Editor.Text = stored.Contains('\n') ? stored : MathPlaneSceneLanguage.ToLines(stored); }
            finally { _loading = false; }
        }
        IsPending = false;
        Check();
    }

    /// <summary>Store the text of the box now.</summary>
    public void Apply()
    {
        if (!IsPending) return;
        SetCurrentValue(TextProperty, MathPlaneSceneLanguage.ToStored(Editor.Text));
        IsPending = false;
        Check();
    }

    /// <summary>Mark the first error of the text in the box (runs 1200 ms after the last key).</summary>
    public void Check()
    {
        _check.Stop();
        string text = Editor.Text ?? "";
        var error = MathPlaneSceneLanguage.Check(text, Is3D);
        _error.Text = error == null ? null : MathPlaneSceneLanguage.Describe(text, error);
        _error.IsVisible = error != null;
        if (error != null && MathPlaneSceneLanguage.ErrorSpan(text, error) is { } span) Editor.ShowError(span.Start, span.Length, error.Message);
        else Editor.ClearError();
    }

    /// <summary>Put the caret on script step <paramref name="index"/> (the order of the steps list).</summary>
    public void GoToStep(int index)
    {
        var steps = MathPlaneSceneLanguage.StepsIn(Editor.Text);
        if (index >= 0 && index < steps.Count) Editor.GoTo(steps[index].Start);
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || e.KeyModifiers != KeyModifiers.Control) return;
        Apply();
        e.Handled = true;
    }
}
