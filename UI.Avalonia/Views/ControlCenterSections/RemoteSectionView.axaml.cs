// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace FracturingFog.UI.Avalonia.Views.ControlCenterSections;

/// <summary>Control Center "Remote" section: the local render server and the client (#2504).</summary>
public sealed partial class RemoteSectionView : UserControl
{
    public RemoteSectionView() => AvaloniaXamlLoader.Load(this);
}
