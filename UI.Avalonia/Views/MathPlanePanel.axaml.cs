// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2087 — code-behind of the Math Studio panel: the tab / switcher swap by width,
// drag-to-reorder on the object list, drag-to-scrub on the property card labels,
// insert chips, Examples ▾, Open my scene ▾ and the scene text pane.

using System;
using System.Linq;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.VisualTree;

using FracturingFog.Models;
using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Views;

public sealed partial class MathPlanePanel : UserControl
{
    /// <summary>Below this width the tab row becomes the ‹ section › switcher.</summary>
    public const double CompactWidth = 560;
    /// <summary>Pixels of horizontal drag per increment when scrubbing a label.</summary>
    public const double ScrubPixels = 6;

    public static readonly StyledProperty<bool> ShowToolRowProperty =
        AvaloniaProperty.Register<MathPlanePanel, bool>(nameof(ShowToolRow));
    public static readonly StyledProperty<bool> ShowScriptStripProperty =
        AvaloniaProperty.Register<MathPlanePanel, bool>(nameof(ShowScriptStrip), true);
    public static readonly StyledProperty<bool> InStudioProperty =
        AvaloniaProperty.Register<MathPlanePanel, bool>(nameof(InStudio));

    /// <summary>Show the tools above the tabs (the render is not beside this panel).</summary>
    public bool ShowToolRow { get => GetValue(ShowToolRowProperty); set => SetValue(ShowToolRowProperty, value); }
    /// <summary>Show the script strip above the tabs (off when it sits under a docked render).</summary>
    public bool ShowScriptStrip { get => GetValue(ShowScriptStripProperty); set => SetValue(ShowScriptStripProperty, value); }
    /// <summary>The panel is inside Math Studio: ⋯ hides "Open Math Studio".</summary>
    public bool InStudio { get => GetValue(InStudioProperty); set => SetValue(InStudioProperty, value); }

    private readonly RadioButton[] _tabs;
    private readonly Border _tabBar, _toolRow, _sceneTextPane;
    private readonly Grid _switcher;
    private readonly TextBlock _switcherTitle;
    private readonly TextBox _exprBox, _exprBox2;
    private readonly ListBox _objectList;
    private MathPlaneSectionViewModel? _vm;
    private TextBox? _lastExprBox;
    private bool _sceneTextWanted;

    // Row drag.
    private int _dragFrom = -1;
    // Label scrub.
    private MathPlaneFieldItem? _scrub;
    private double _scrubX, _scrubSteps;

    public MathPlanePanel()
    {
        AvaloniaXamlLoader.Load(this);
        _tabs = new[] { "TabStart", "TabObjects", "TabTransform", "TabExplore", "TabDisplay" }
            .Select(n => this.FindControl<RadioButton>(n)!).ToArray();
        _tabBar = this.FindControl<Border>("TabBar")!;
        _toolRow = this.FindControl<Border>("ToolRow")!;
        _sceneTextPane = this.FindControl<Border>("SceneTextPane")!;
        _switcher = this.FindControl<Grid>("Switcher")!;
        _switcherTitle = this.FindControl<TextBlock>("SwitcherTitle")!;
        _exprBox = this.FindControl<TextBox>("ExprBox")!;
        _exprBox2 = this.FindControl<TextBox>("ExprBox2")!;
        _objectList = this.FindControl<ListBox>("ObjectList")!;

        foreach (var t in _tabs) t.IsCheckedChanged += (_, _) => SyncSwitcherTitle();
        this.FindControl<Button>("PrevTab")!.Click += (_, _) => StepTab(-1);
        this.FindControl<Button>("NextTab")!.Click += (_, _) => StepTab(+1);
        this.FindControl<MenuItem>("MenuSceneText")!.Click += (_, _) => { _sceneTextWanted = true; SyncSceneText(); };
        this.FindControl<Button>("CloseSceneText")!.Click += (_, _) => { _sceneTextWanted = false; SyncSceneText(); };
        this.FindControl<Button>("OpenMySceneButton")!.Click += OnOpenMyScene;
        this.FindControl<Button>("ExamplesButton")!.Click += OnExamples;

        // Expression boxes: Enter or leaving the box commits; chips insert into the last one used.
        foreach (var box in new[] { _exprBox, _exprBox2 })
        {
            var b = box;
            b.GotFocus += (_, _) => _lastExprBox = b;
            b.LostFocus += (_, _) => _vm?.CommitExpression();
            b.KeyDown += (_, e) => { if (e.Key == Key.Enter) { _vm?.CommitExpression(); e.Handled = true; } };
        }
        this.FindControl<ItemsControl>("ChipList")!.AddHandler(Button.ClickEvent, OnChip);

        // Object list: drag the ⋮⋮ grip to reorder.
        _objectList.AddHandler(PointerPressedEvent, OnRowPressed, RoutingStrategies.Tunnel);
        _objectList.AddHandler(PointerMovedEvent, OnRowMoved, RoutingStrategies.Tunnel);
        _objectList.AddHandler(PointerReleasedEvent, OnRowReleased, RoutingStrategies.Tunnel);

        // Property card: drag a label left / right to scrub its number.
        var card = this.FindControl<ItemsControl>("CardItems")!;
        card.AddHandler(PointerPressedEvent, OnScrubPressed, RoutingStrategies.Tunnel);
        card.AddHandler(PointerMovedEvent, OnScrubMoved, RoutingStrategies.Tunnel);
        card.AddHandler(PointerReleasedEvent, OnScrubReleased, RoutingStrategies.Tunnel);

        DataContextChanged += (_, _) =>
        {
            if (_vm != null) _vm.PropertyChanged -= OnVm;
            _vm = DataContext as MathPlaneSectionViewModel;
            if (_vm != null) _vm.PropertyChanged += OnVm;
            SyncSceneText();
            SyncToolRow();
        };
        SizeChanged += (_, e) => SyncCompact(e.NewSize.Width);
        PropertyChanged += (_, e) =>
        {
            if (e.Property == ShowToolRowProperty) SyncToolRow();
            else if (e.Property == ShowScriptStripProperty) this.FindControl<MathPlaneScriptStrip>("PanelScript")!.IsVisible = ShowScriptStrip;
            else if (e.Property == InStudioProperty) this.FindControl<MenuItem>("MenuOpenStudio")!.IsVisible = !InStudio;
        };
        SyncSwitcherTitle();
    }

    /// <summary>Show a tab by index (0 Start … 4 Display).</summary>
    public void ShowTab(int index) => _tabs[Math.Clamp(index, 0, _tabs.Length - 1)].IsChecked = true;

    private int CurrentTab => Array.FindIndex(_tabs, t => t.IsChecked == true);

    private void StepTab(int delta)
    {
        int i = CurrentTab < 0 ? 0 : CurrentTab;
        ShowTab((i + delta + _tabs.Length) % _tabs.Length);
    }

    private void SyncSwitcherTitle()
    {
        int i = CurrentTab;
        if (i >= 0) _switcherTitle.Text = _tabs[i].Content as string;
    }

    private void SyncCompact(double width)
    {
        bool compact = width > 0 && width < CompactWidth;
        _tabBar.IsVisible = !compact;
        _switcher.IsVisible = compact;
    }

    private void SyncToolRow() => _toolRow.IsVisible = ShowToolRow && _vm?.IsActive == true;

    private void SyncSceneText()
        => _sceneTextPane.IsVisible = _vm?.IsActive == true && (_sceneTextWanted || _vm.SceneError != null);

    private void OnVm(object? s, System.ComponentModel.PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MathPlaneSectionViewModel.SceneError):
                SyncSceneText();
                break;
            case nameof(MathPlaneSectionViewModel.IsActive):
                SyncSceneText();
                SyncToolRow();
                break;
            case nameof(MathPlaneSectionViewModel.SelectedIndex):
                // Selecting an object on the render opens its card.
                if (_vm?.HasSelection == true && CurrentTab == 0 && _vm.ObjectRows.Count > 0 && _vm.CanvasEditing) ShowTab(1);
                break;
        }
    }

    // ── Menus ──

    private void OnOpenMyScene(object? sender, RoutedEventArgs e)
    {
        if (_vm == null || sender is not Control anchor) return;
        var menu = new MenuFlyout();
        if (_vm.MyScenes.Count == 0) menu.Items.Add(new MenuItem { Header = "(no saved scenes)", IsEnabled = false });
        foreach (var s in _vm.MyScenes)
            menu.Items.Add(new MenuItem { Header = s.Name, Command = _vm.OpenMySceneCommand, CommandParameter = s });
        menu.ShowAt(anchor);
    }

    private void OnExamples(object? sender, RoutedEventArgs e)
    {
        if (_vm == null || sender is not Control anchor) return;
        var menu = new MenuFlyout();
        foreach (var x in _vm.ExprExamples)
        {
            string text = x.Label + ":  " + string.Join(" ; ", x.Sources);
            menu.Items.Add(new MenuItem { Header = text, Command = _vm.PickExampleCommand, CommandParameter = x });
        }
        menu.ShowAt(anchor);
    }

    private void OnChip(object? sender, RoutedEventArgs e)
    {
        if (e.Source is not Button { Tag: MathPlaneChip chip }) return;
        var box = _lastExprBox is { IsEffectivelyVisible: true } ? _lastExprBox : _exprBox;
        string text = box.Text ?? "";
        int caret = Math.Clamp(box.CaretIndex, 0, text.Length);
        box.Text = text.Insert(caret, chip.Insert);
        box.CaretIndex = caret + chip.Insert.Length - chip.CaretBack;
        box.Focus();
        e.Handled = true;
    }

    // ── Object list drag-to-reorder ──

    private static T? Up<T>(object? source) where T : class
        => (source as Visual)?.GetSelfAndVisualAncestors().OfType<T>().FirstOrDefault();

    private void OnRowPressed(object? sender, PointerPressedEventArgs e)
    {
        if (Up<Border>(e.Source) is not { } b || !b.Classes.Contains("grip")) return;
        if (b.DataContext is not MathPlaneObjectRow row) return;
        _dragFrom = row.Index;
        e.Pointer.Capture(_objectList);
        e.Handled = true;
    }

    private void OnRowMoved(object? sender, PointerEventArgs e)
    {
        if (_dragFrom < 0) return;
        int to = RowAt(e.GetPosition(_objectList));
        if (to >= 0) _objectList.SelectedIndex = to;   // shows where it will land
    }

    private void OnRowReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_dragFrom < 0) return;
        int from = _dragFrom;
        _dragFrom = -1;
        e.Pointer.Capture(null);
        int to = RowAt(e.GetPosition(_objectList));
        if (to >= 0 && to != from) _vm?.MoveObject(from, to);
        else if (_vm != null) _vm.SelectedIndex = from;
        e.Handled = true;
    }

    private int RowAt(Point p)
    {
        int last = -1;
        foreach (var item in _objectList.GetVisualDescendants().OfType<ListBoxItem>())
        {
            if (item.DataContext is not MathPlaneObjectRow row) continue;
            var top = item.TranslatePoint(new Point(0, 0), _objectList);
            if (top == null) continue;
            if (p.Y < top.Value.Y + item.Bounds.Height) return row.Index;
            last = Math.Max(last, row.Index);
        }
        return last;
    }

    // ── Label scrub ──

    private void OnScrubPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source is not TextBlock { DataContext: MathPlaneFieldItem item } tb || !tb.Classes.Contains("scrub")) return;
        _scrub = item;
        _scrubX = e.GetPosition(this).X;
        _scrubSteps = 0;
        e.Pointer.Capture(tb);
        e.Handled = true;
    }

    private void OnScrubMoved(object? sender, PointerEventArgs e)
    {
        if (_scrub == null) return;
        double steps = Math.Truncate((e.GetPosition(this).X - _scrubX) / ScrubPixels);
        if (steps == _scrubSteps) return;
        _scrub.Nudge(steps - _scrubSteps);
        _scrubSteps = steps;
    }

    private void OnScrubReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_scrub == null) return;
        _scrub = null;
        e.Pointer.Capture(null);
    }
}
