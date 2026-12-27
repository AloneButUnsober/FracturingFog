// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.ComponentModel;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

using FracturingFog.UI.Avalonia.Services;
using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>
/// The Control Center (main menu). #2062: a grouped, searchable section rail +
/// the selected section built on demand (cached per section) into a
/// TransitioningContentControl. The rail collapses to icons when the window
/// is narrow. Hosted modeless by MainWindow.SyncControlCenter (PanelHostWindow).
/// <see cref="OnDetachRequested"/> pops a second instance of a section into its
/// own PanelHostWindow bound to the same VM, so docked + detached stay in step.
/// </summary>
public sealed partial class ControlCenterView : UserControl
{
    private const double CompactBelow = 720;

    private ControlCenterViewModel? _wired;
    private readonly Dictionary<ControlCenterSection, Control> _views = new();

    public ControlCenterView()
    {
        AvaloniaXamlLoader.Load(this);
        // #2112: board 9 look (cards, caps headers, buttons) for every section.
        FracturingFog.UI.Avalonia.Themes.RedesignTheme.Apply(this);
        DataContextChanged += (_, _) => Rewire();
        // Enter in the rail search hands the text to Quick Switch.
        this.FindControl<TextBox>("NavSearchBox")!.KeyUp += (_, e) =>
        {
            if (e.Key == Key.Enter && _wired != null && _wired.HasNavSearch)
            {
                _wired.SearchEverythingCommand.Execute().Subscribe();
                e.Handled = true;
            }
        };
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        // Narrow window (e.g. a workspace panel): rail shows icons only.
        bool open = e.NewSize.Width >= CompactBelow;
        var split = this.FindControl<SplitView>("Split")!;
        if (split.IsPaneOpen != open)
        {
            split.IsPaneOpen = open;
            this.FindControl<Control>("RailTitle")!.IsVisible = open;
            this.FindControl<Control>("SearchBlock")!.IsVisible = open;
            this.FindControl<Control>("RailHint")!.IsVisible = open;
        }
    }

    private void Rewire()
    {
        if (_wired != null)
        {
            _wired.DetachRequested -= OnDetachRequested;
            _wired.PropertyChanged -= OnVmPropertyChanged;
        }
        _views.Clear();
        _wired = DataContext as ControlCenterViewModel;
        if (_wired != null)
        {
            _wired.DetachRequested += OnDetachRequested;
            _wired.PropertyChanged += OnVmPropertyChanged;
            ShowSection(_wired.SelectedSection);
        }
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ControlCenterViewModel.SelectedSection) && _wired != null)
            ShowSection(_wired.SelectedSection);
    }

    private void ShowSection(ControlCenterSection section)
    {
        if (!_views.TryGetValue(section, out var view))
        {
            view = ControlCenterDetachService.NewSectionView(section);
            view.Margin = new Thickness(24, 18);
            ControlCenterCards.AddDetachButtons(view, section);   // #2111
            view.Loaded += (_, _) => FracturingFog.UI.Avalonia.Themes.RedesignTheme.CapsSectionHeaders(view);
            _views[section] = view;
        }
        this.FindControl<TransitioningContentControl>("SectionHost")!.Content = view;
        this.FindControl<ScrollViewer>("ContentScroll")!.Offset = default;
    }

    private void OnDetachRequested(object? sender, ControlCenterSection section)
    {
        if (DataContext is ControlCenterViewModel vm)
            ControlCenterDetachService.Open(section, vm);
    }
}
