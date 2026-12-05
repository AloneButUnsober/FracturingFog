// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Threading;

using FracturingFog.UI.Avalonia.Services;
using FracturingFog.UI.Avalonia.Themes;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.UI.Avalonia.Views.ParamForms;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>
/// #2072 — the Params host. Shows one form per fractal type: the
/// <see cref="ParamsFormRegistry"/> template's form (Views/ParamForms) inside a
/// shared frame (header, tabs, <c>--param</c> footer). A new DataContext (the
/// toolbar type changed) swaps the form in place and resizes the window to it.
/// Hybrid-shell: a UserControl hosted modeless by AvaloniaShellBootstrap
/// (PanelHostWindow). Live-edit — the host wires
/// <see cref="FractalParamsViewModel.ParamChanged"/> to a re-render.
/// </summary>
public sealed partial class FractalParamsView : UserControl
{
    /// <summary>Reset glyph colour: yellow while the reset is armed.</summary>
    public static readonly IValueConverter ArmedBrush =
        new FuncValueConverter<bool, IBrush>(armed => armed ? Brushes.Gold : new SolidColorBrush(Color.Parse("#DDDDDD")));

    private FractalParamsViewModel? _vm;
    private ParamsTemplate? _shownTemplate;

    public FractalParamsView()
    {
        AvaloniaXamlLoader.Load(this);
        RedesignTheme.Apply(this);
        DataContextChanged += (_, _) => Bind(DataContext as FractalParamsViewModel);
        // Detach from the visual tree = the host window closed (close-and-
        // destroy). Stop any Julia timers explicitly to avoid a leaked
        // DispatcherTimer ticking against a stale animation. The Lighting & FX
        // window is intentionally NOT closed here: it is owned by the main
        // window via WindowService, so it stays open (standalone) after this
        // panel closes.
        Unloaded += (_, _) =>
        {
            if (_vm != null) { _vm.StopAnimations(); _vm.FooterWanted = false; }
        };
    }

    private void Bind(FractalParamsViewModel? vm)
    {
        if (ReferenceEquals(vm, _vm)) return;
        if (_vm != null)
        {
            _vm.CloseRequested -= OnVmCloseRequested;
            _vm.FooterWanted = false;
        }
        _vm = vm;
        if (vm == null) return;
        vm.CloseRequested += OnVmCloseRequested;
        vm.FooterWanted = true;
        vm.RefreshFooter();

        // Swap the form only when the template changes; the forms are
        // IsVisible-gated per type, so one template form serves all its types.
        if (_shownTemplate != vm.Template)
        {
            var host = this.FindControl<ContentControl>("FormHost");
            _form = ParamsForms.Create(vm.Template);
            if (host != null) host.Content = _form;
            _shownTemplate = vm.Template;
            BuildFormTabs(vm.Template);
        }
        SelectFirstTab(vm);

        if (TopLevel.GetTopLevel(this) is Window w)
        {
            w.Title = vm.FormTitle + (vm.IsPinnedPanel ? " (panel)" : "");
            w.Width = ParamsFormRegistry.WidthOf(vm.Template);
        }
    }

    // #2073 — the tabs of a template with its own (ParamsFormRegistry.TabsOf):
    // one button per spec, shown while the view model's flag says the tab has
    // rows for the current type, each selecting one page of the form.
    private UserControl? _form;
    private readonly List<(ParamsTabSpec Spec, ToggleButton Button, Control? Page)> _formTabs = new();

    private void BuildFormTabs(ParamsTemplate template)
    {
        _formTabs.Clear();
        var bar = this.FindControl<StackPanel>("FormTabs");
        bar?.Children.Clear();
        var specs = ParamsFormRegistry.TabsOf(template);
        if (this.FindControl<ToggleButton>("TabSettings") is { } settings) settings.IsVisible = specs == null;
        if (specs == null || bar == null) return;
        foreach (var spec in specs)
        {
            var btn = new ToggleButton { Content = spec.Title };
            btn.Classes.Add("ptab");
            btn.Bind(IsVisibleProperty, new global::Avalonia.Data.Binding(spec.VisibleWhen));
            var page = _form?.FindControl<Control>(spec.PageName);
            btn.Click += (_, _) => SelectFormTab(spec);
            bar.Children.Add(btn);
            _formTabs.Add((spec, btn, page));
        }
    }

    private static bool TabHasRows(FractalParamsViewModel vm, ParamsTabSpec spec)
        => vm.GetType().GetProperty(spec.VisibleWhen)?.GetValue(vm) is true;

    // The first tab with rows for this type (a type change can hide the one
    // that was selected).
    private void SelectFirstTab(FractalParamsViewModel vm)
    {
        foreach (var t in _formTabs)
            if (TabHasRows(vm, t.Spec)) { SelectFormTab(t.Spec); return; }
        if (_formTabs.Count > 0 && vm.ShowRenderingTab) { SelectTab("TabRendering"); return; }
        if (_formTabs.Count > 0 && vm.HasAudioReactiveParams) { SelectTab("TabAudio"); return; }
        SelectTab("TabSettings");
    }

    private void SelectFormTab(ParamsTabSpec spec)
    {
        SelectTab("TabSettings");   // shows the page that hosts the form
        if (this.FindControl<ToggleButton>("TabSettings") is { } s) s.IsChecked = false;
        foreach (var t in _formTabs)
        {
            bool on = ReferenceEquals(t.Spec, spec);
            t.Button.IsChecked = on;
            if (t.Page != null) t.Page.IsVisible = on;
        }
    }

    private void OnTabClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control c && c.Name != null) SelectTab(c.Name);
    }

    private void SelectTab(string name)
    {
        void Set(string tab, string page)
        {
            bool on = tab == name;
            if (this.FindControl<ToggleButton>(tab) is { } t) t.IsChecked = on;
            if (this.FindControl<Control>(page) is { } p) p.IsVisible = on;
        }
        Set("TabSettings", "SettingsPage");
        Set("TabRendering", "RenderingPage");
        Set("TabAudio", "AudioPage");
        foreach (var t in _formTabs) t.Button.IsChecked = false;
        this.FindControl<ScrollViewer>("BodyScroll")?.ScrollToHome();
    }

    // ── Header ─────────────────────────────────────────────────────────────

    private void OnPresetClick(object? sender, RoutedEventArgs e)
    {
        if (_vm == null || sender is not Control anchor) return;
        var menu = new ContextMenu();
        foreach (var name in _vm.HeaderPresets)
        {
            var item = new MenuItem { Header = name };
            string n = name;
            item.Click += (_, _) => _vm?.ApplyHeaderPreset(n);
            menu.Items.Add(item);
        }
        menu.Open(anchor);
    }

    private void OnResetClick(object? sender, RoutedEventArgs e)
    {
        if (_vm?.ResetForm() == true) ShowToast("Settings reset to their defaults.");
    }

    private void OnMoreClick(object? sender, RoutedEventArgs e)
    {
        if (_vm == null || sender is not Control anchor) return;
        var copy = new MenuItem { Header = "Copy settings" };
        copy.Click += async (_, _) =>
        {
            if (_vm != null && await SetClipboard(_vm.CopySettingsText()))
                ShowToast("Settings copied.");
        };
        var paste = new MenuItem { Header = "Paste settings" };
        paste.Click += async (_, _) =>
        {
            var clip = TopLevel.GetTopLevel(this)?.Clipboard;
            if (_vm == null || clip == null) return;
            string? text;
            try { text = await clip.TryGetTextAsync(); }
            catch (Exception ex) { ShowToast("Clipboard read failed: " + ex.Message); return; }
            string? err = _vm.PasteSettings(text);
            ShowToast(err ?? "Settings pasted.");
        };
        var panel = new MenuItem
        {
            Header = "⧉ Open as panel",
            IsEnabled = !_vm.IsPinnedPanel,
        };
        ToolTip.SetTip(panel, "Open this form in its own window that stays on this fractal when the toolbar type changes");
        panel.Click += (_, _) => _vm?.RequestOpenAsPanel();
        var menu = new ContextMenu();
        menu.Items.Add(copy);
        menu.Items.Add(paste);
        menu.Items.Add(new Separator());
        menu.Items.Add(panel);
        menu.Open(anchor);
    }

    // ── Footer ─────────────────────────────────────────────────────────────

    private async void OnCopyLineClick(object? sender, RoutedEventArgs e)
    {
        if (_vm == null || string.IsNullOrEmpty(_vm.ParamLine)) return;
        if (await SetClipboard(_vm.ParamLine)) ShowToast("--param line copied.");
    }

    private async System.Threading.Tasks.Task<bool> SetClipboard(string text)
    {
        var clip = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clip == null) return false;
        try { await clip.SetValueAsync(DataFormat.Text, text); return true; }
        catch (Exception ex) { ShowToast("Copy failed: " + ex.Message); return false; }
    }

    private DispatcherTimer? _toastTimer;

    private void ShowToast(string text)
    {
        if (this.FindControl<TextBlock>("Toast") is not { } t) return;
        t.Text = text;
        _toastTimer?.Stop();
        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _toastTimer.Tick += (_, _) => { _toastTimer?.Stop(); t.Text = ""; };
        _toastTimer.Start();
    }

    /// <summary>Open (or re-focus) the standalone Relief 3D dialog (#147).
    /// Routed through the shell's <see cref="ShellViewModel.ShowRelief3DCommand"/>
    /// so the panel is owned by the shell, not this Params view.</summary>
    private void OnOpenRelief3DClick(object? sender, RoutedEventArgs e)
    {
        var main = (Application.Current?.ApplicationLifetime
            as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
        if (main?.DataContext is ShellViewModel shell)
            shell.ShowRelief3DCommand.Execute().Subscribe();
    }

    // The VM's Close button routes to the host window (a UserControl can't
    // close itself).
    private void OnVmCloseRequested(object? sender, EventArgs e)
        => (TopLevel.GetTopLevel(this) as Window)?.Close();

    private void OnHelpClick(object? sender, RoutedEventArgs e)
        => HelpViewerLauncher.Show(
            TopLevel.GetTopLevel(this) as Window,
            "User/Avalonia-UserGuide.md",
            "Params",
            "Fractal Params — Help");

    /// <summary>Open or re-focus the Lighting &amp; FX dialog, owned by the main
    /// window (closing Params leaves it open) and sharing this panel's VM.</summary>
    private void OnOpenLightingFxClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext != null)
            WindowService.ShowLightingFx(DataContext, "Volumetric Lighting & FX");
    }
}
