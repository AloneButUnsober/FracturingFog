// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;

using Avalonia.Controls;
using Avalonia.Markup.Xaml;

using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Views.ControlCenterSections;

/// <summary>Remote › Cluster: the master, its workers and its jobs (#2508).</summary>
public sealed partial class RemoteClusterView : UserControl
{
    public RemoteClusterView() => AvaloniaXamlLoader.Load(this);

    // The master's values, read afresh each time the settings are opened.
    private void OnMasterOpened(object? sender, EventArgs e) { if (DataContext is ClusterViewModel vm) _ = vm.Master.LoadAsync(); }
}
