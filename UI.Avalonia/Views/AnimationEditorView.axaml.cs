// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;

using Avalonia.Controls;
using Avalonia.Markup.Xaml;

using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.Controls.AnimationEditor;
using FracturingFog.UI.Avalonia.Themes;
using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>
/// Avalonia Animation Editor (#2080 redesign, board 24). Modeless floating editor
/// for user-defined procedural animation assets (Animation Roadmap Phase 3c).
/// Hybrid-shell: a UserControl hosted modeless by MainWindow.SyncAnimationEditor;
/// the host + shell flag own chrome + close => hide, and ShellViewModel wires the
/// VM events (AnimationSavedToLibrary, AnimationDeletedFromLibrary,
/// CloseRequested, MessageRequested). The curves chart and the complex-c path
/// redraw on the VM's CurvesChanged.
/// </summary>
public sealed partial class AnimationEditorView : UserControl
{
    private AnimationEditorViewModel? _vm;

    public AnimationEditorView()
    {
        AvaloniaXamlLoader.Load(this);
        RedesignTheme.Apply(this);
        DataContextChanged += (_, _) => Attach();
    }

    private void Attach()
    {
        if (_vm != null) _vm.CurvesChanged -= OnCurvesChanged;
        _vm = DataContext as AnimationEditorViewModel;
        if (this.FindControl<AnimationCurvesView>("Curves") is { } curves) curves.Vm = _vm;
        if (_vm != null) _vm.CurvesChanged += OnCurvesChanged;
        SyncPath();
    }

    private void OnCurvesChanged(object? sender, EventArgs e) => SyncPath();

    // The selected complex track's path (one repeat) and where c is at the playhead.
    private void SyncPath()
    {
        if (this.FindControl<ComplexPlanePicker>("PathPicker") is not { } picker) return;
        if (_vm?.SelectedTrack is { IsComplex: true } row)
        {
            picker.Path = _vm.ComplexPath(row);
            var c = _vm.ValueAt(row, _vm.Playhead);
            picker.PathHead = (c.Real, c.Imaginary);
        }
        else
        {
            picker.Path = null;
            picker.PathHead = null;
        }
    }
}
