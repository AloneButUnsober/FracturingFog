// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2088 — code-behind of the Math Studio 3D panel: the tab / switcher swap by width,
// Open my scene ▾, the scene text pane and the fractal object's Params form host.

using System;
using System.Linq;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.UI.Avalonia.Views.ParamForms;

namespace FracturingFog.UI.Avalonia.Views;

public sealed partial class MathPlane3DPanel : UserControl
{
    /// <summary>Below this width the tab row becomes the ‹ section › switcher.</summary>
    public const double CompactWidth = 560;

    public static readonly StyledProperty<bool> ShowToolRowProperty =
        AvaloniaProperty.Register<MathPlane3DPanel, bool>(nameof(ShowToolRow));
    public static readonly StyledProperty<bool> InStudioProperty =
        AvaloniaProperty.Register<MathPlane3DPanel, bool>(nameof(InStudio));
    public static readonly StyledProperty<bool> ShowScriptStripProperty =
        AvaloniaProperty.Register<MathPlane3DPanel, bool>(nameof(ShowScriptStrip), true);

    /// <summary>Show the tools above the tabs (the render is not beside this panel).</summary>
    public bool ShowToolRow { get => GetValue(ShowToolRowProperty); set => SetValue(ShowToolRowProperty, value); }
    /// <summary>The panel is inside Math Studio 3D: ⋯ hides "Open Math Studio 3D".</summary>
    public bool InStudio { get => GetValue(InStudioProperty); set => SetValue(InStudioProperty, value); }
    /// <summary>#2217 — show the script strip at the top (off when the studio shows it under the render).</summary>
    public bool ShowScriptStrip { get => GetValue(ShowScriptStripProperty); set => SetValue(ShowScriptStripProperty, value); }

    private readonly RadioButton[] _tabs;
    private readonly Border _tabBar, _toolRow, _sceneTextPane;
    private readonly Grid _switcher;
    private readonly TextBlock _switcherTitle;
    private readonly ContentControl _formHost;
    private MathPlane3DSectionViewModel? _vm;
    private bool _sceneTextWanted;

    public MathPlane3DPanel()
    {
        AvaloniaXamlLoader.Load(this);
        _tabs = new[] { "TabStart", "TabObjects", "TabTransform", "TabDisplay" }
            .Select(n => this.FindControl<RadioButton>(n)!).ToArray();
        _tabBar = this.FindControl<Border>("TabBar")!;
        _toolRow = this.FindControl<Border>("ToolRow")!;
        _sceneTextPane = this.FindControl<Border>("SceneTextPane")!;
        _switcher = this.FindControl<Grid>("Switcher")!;
        _switcherTitle = this.FindControl<TextBlock>("SwitcherTitle")!;
        _formHost = this.FindControl<ContentControl>("FractalFormHost")!;
        foreach (var t in _tabs) t.IsCheckedChanged += (_, _) => SyncSwitcherTitle();
        this.FindControl<Button>("PrevTab")!.Click += (_, _) => StepTab(-1);
        this.FindControl<Button>("NextTab")!.Click += (_, _) => StepTab(+1);
        this.FindControl<MenuItem>("MenuSceneText")!.Click += (_, _) => { _sceneTextWanted = true; SyncSceneText(); };
        this.FindControl<Button>("CloseSceneText")!.Click += (_, _) => { _sceneTextWanted = false; SyncSceneText(); };
        this.FindControl<Button>("OpenMySceneButton")!.Click += OnOpenMyScene;

        DataContextChanged += (_, _) =>
        {
            if (_vm != null) _vm.PropertyChanged -= OnVm;
            _vm = DataContext as MathPlane3DSectionViewModel;
            if (_vm != null) _vm.PropertyChanged += OnVm;
            SyncSceneText();
            SyncToolRow();
            SyncForm();
        };
        SizeChanged += (_, e) => SyncCompact(e.NewSize.Width);
        PropertyChanged += (_, e) =>
        {
            if (e.Property == ShowToolRowProperty) SyncToolRow();
            else if (e.Property == InStudioProperty) this.FindControl<MenuItem>("MenuOpenStudio")!.IsVisible = !InStudio;
            else if (e.Property == ShowScriptStripProperty) this.FindControl<MathPlaneScriptStrip>("PanelScript")!.IsVisible = ShowScriptStrip;
        };
        SyncSwitcherTitle();
    }

    /// <summary>Show a tab by index (0 Start … 3 Display).</summary>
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

    // The fractal's Params form: the family's #2072 template, bound to the form's VM.
    // The card has no tab bar, so the form's pages are stacked (they overlapped before);
    // Mesh export is the main render's and has no place on an object card.
    internal static readonly string[] CardSkipPages = { "MeshPage" };

    private void SyncForm()
    {
        if (_vm?.FractalForm is not { } form) { _formHost.Content = null; return; }
        if (_formHost.Content is Control { DataContext: var dc } && ReferenceEquals(dc, form)) return;
        var view = ParamsForms.Unpage(ParamsForms.Create(_vm.FractalFormTemplate), _vm.FractalFormTemplate, CardSkipPages);
        view.DataContext = form;
        _formHost.Content = view;
    }

    private void OnVm(object? s, System.ComponentModel.PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MathPlane3DSectionViewModel.SceneError):
                SyncSceneText();
                break;
            case nameof(MathPlane3DSectionViewModel.IsActive):
                SyncSceneText();
                SyncToolRow();
                break;
            case nameof(MathPlane3DSectionViewModel.FractalForm):
                SyncForm();
                break;
            case nameof(MathPlane3DSectionViewModel.SelectedIndex):
                // Selecting an object on the render opens its card.
                if (_vm?.HasSelection == true && CurrentTab == 0 && _vm.Rows.Count > 0) ShowTab(1);
                break;
        }
    }

    private void OnOpenMyScene(object? sender, RoutedEventArgs e)
    {
        if (_vm == null || sender is not Control anchor) return;
        var menu = new MenuFlyout();
        if (_vm.MyScenes.Count == 0) menu.Items.Add(new MenuItem { Header = "(no saved scenes)", IsEnabled = false });
        foreach (var s in _vm.MyScenes)
            menu.Items.Add(new MenuItem { Header = s.Name, Command = _vm.OpenMySceneCommand, CommandParameter = s });
        menu.ShowAt(anchor);
    }
}
