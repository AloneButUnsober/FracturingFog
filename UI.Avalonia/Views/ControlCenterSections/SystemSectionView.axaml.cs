// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace FracturingFog.UI.Avalonia.Views.ControlCenterSections;

/// <summary>Control Center "System" section: app settings, FFmpeg, denoiser, data folder (#2504).</summary>
public sealed partial class SystemSectionView : UserControl
{
    public SystemSectionView() => AvaloniaXamlLoader.Load(this);
}
