// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>#2087 — the Math Plane script strip (Play, Restart, Loop, timeline, Video command).</summary>
public sealed partial class MathPlaneScriptStrip : UserControl
{
    public MathPlaneScriptStrip() => AvaloniaXamlLoader.Load(this);
}
