// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.ComponentModel;

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

using FracturingFog.UI.Avalonia.Services;
using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>
/// The Help Centre window's content (#2092). Hosted in a
/// <see cref="FracturingFog.UI.Avalonia.Services.PanelHostWindow"/> by the
/// main window, which also docks it. Keys: Ctrl+F search, arrows + Enter in
/// the results, Esc closes them (on KeyUp — Avalonia swallows Escape's
/// KeyDown in some hosts), Alt+Left / Alt+Right and the mouse's side buttons
/// walk history.
/// </summary>
public sealed partial class HelpCentreView : UserControl, IWorkspacePanelState
{
    private readonly TextBox? _search;
    private readonly ListBox? _results;
    private readonly HelpViewerView? _page;
    private readonly Grid? _body;
    private HelpCentreViewModel? _vm;

    public HelpCentreView()
    {
        AvaloniaXamlLoader.Load(this);
        _search = this.FindControl<TextBox>("SearchBox");
        _results = this.FindControl<ListBox>("ResultsList");
        _page = this.FindControl<HelpViewerView>("Page");
        _body = this.FindControl<Grid>("Body");

        if (_search != null)
        {
            _search.KeyDown += OnSearchKeyDown;
            _search.KeyUp += OnSearchKeyUp;
        }
        if (_results != null)
        {
            _results.Tapped += (_, _) => _vm?.OpenResult();
            _results.KeyUp += OnSearchKeyUp;
        }
        if (_page != null) _page.ActiveSectionChanged += slug => { if (_vm != null) _vm.ActiveAnchor = slug; };

        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, OnKeyUp, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(PointerReleasedEvent, OnPointerReleased, RoutingStrategies.Bubble, handledEventsToo: true);
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_vm != null)
        {
            _vm.PropertyChanged -= OnVmPropertyChanged;
            _vm.CopyRequested -= OnCopyRequested;
        }
        _vm = DataContext as HelpCentreViewModel;
        if (_vm == null) return;
        _vm.PropertyChanged += OnVmPropertyChanged;
        _vm.CopyRequested += OnCopyRequested;
        _page?.SetTextScale(_vm.TextScale);
        ApplyDockLayout();
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_vm == null) return;
        switch (e.PropertyName)
        {
            case nameof(HelpCentreViewModel.TextScale):
                _page?.SetTextScale(_vm.TextScale);
                break;
            case nameof(HelpCentreViewModel.IsDocked):
                ApplyDockLayout();
                break;
            case nameof(HelpCentreViewModel.SelectedResult):
                if (_vm.SelectedResult != null) _results?.ScrollIntoView(_vm.SelectedResult);
                break;
        }
    }

    // Docked: a narrow panel — a slimmer tree, no right-hand column.
    private void ApplyDockLayout()
    {
        if (_body == null || _vm == null) return;
        _body.ColumnDefinitions[0].Width = new GridLength(_vm.IsDocked ? 190 : 270);
        _body.ColumnDefinitions[2].Width = new GridLength(_vm.IsDocked ? 0 : 230);
    }

    private async void OnCopyRequested(string text)
    {
        try
        {
            if (TopLevel.GetTopLevel(this)?.Clipboard is { } clip) await clip.SetValueAsync(DataFormat.Text, text);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[HelpCentre] Copy link failed: {ex.Message}");
        }
    }

    private void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (_vm == null) return;
        switch (e.Key)
        {
            case Key.Down: _vm.MoveResult(+1); e.Handled = true; break;
            case Key.Up: _vm.MoveResult(-1); e.Handled = true; break;
            case Key.Enter: _vm.OpenResult(); e.Handled = true; break;
        }
    }

    private void OnSearchKeyUp(object? sender, KeyEventArgs e)
    {
        if (_vm == null || e.Key != Key.Escape || !_vm.IsSearchOpen) return;
        _vm.IsSearchOpen = false;
        e.Handled = true;
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.F && (e.KeyModifiers & KeyModifiers.Control) != 0 && _search != null)
        {
            _search.Focus();
            _search.SelectAll();
            if (_vm != null && _vm.SearchResults.Count > 0) _vm.IsSearchOpen = true;
            e.Handled = true;
        }
    }

    private void OnKeyUp(object? sender, KeyEventArgs e)
    {
        if (_vm == null || (e.KeyModifiers & KeyModifiers.Alt) == 0) return;
        if (e.Key == Key.Left) { _vm.BackCommand.Execute().Subscribe(); e.Handled = true; }
        else if (e.Key == Key.Right) { _vm.ForwardCommand.Execute().Subscribe(); e.Handled = true; }
    }

    // ── Workspace (#2093) ────────────────────────────────────────────────
    // A workspace keeps the Help Centre as a panel: the page it shows, and
    // whether it is docked and following focus ("docked;follow;Help/x.md#a").

    public string? PanelSection
    {
        get
        {
            if (_vm == null) return null;
            return (_vm.IsDocked ? "docked" : "floating") + ";" + (_vm.FollowFocus ? "follow" : "still") + ";" + _vm.CurrentLink;
        }
    }

    public double PanelScroll => 0;

    public void RestorePanel(string? section, double scroll)
    {
        if (_vm == null || string.IsNullOrEmpty(section)) return;
        var parts = section.Split(';', 3);
        if (parts.Length < 3) return;
        _vm.IsDocked = parts[0] == "docked";
        _vm.FollowFocus = parts[1] == "follow";
        string link = parts[2];
        int hash = link.IndexOf('#');
        if (link.Length > 0)
            _vm.Navigate(hash < 0 ? link : link[..hash], hash < 0 ? null : link[(hash + 1)..]);
    }

    private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_vm == null) return;
        if (e.InitialPressMouseButton == MouseButton.XButton1) _vm.BackCommand.Execute().Subscribe();
        else if (e.InitialPressMouseButton == MouseButton.XButton2) _vm.ForwardCommand.Execute().Subscribe();
    }
}
