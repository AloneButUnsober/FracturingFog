// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

using FracturingFog.UI.Avalonia.Themes;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>
/// #2078 — the Scene Editor's "Render video…" window: export size, frame rate,
/// motion blur, debug overlay, the shared Output profile (encoder, folder) and
/// Preview first frame. Binds the same <see cref="ViewModels.SceneEditorViewModel"/>
/// as the editor, so the scene rendered is the one being edited.
/// </summary>
public sealed partial class SceneRenderVideoView : UserControl
{
    public SceneRenderVideoView()
    {
        AvaloniaXamlLoader.Load(this);
        RedesignTheme.Apply(this);
    }

    private void OnClose(object? sender, RoutedEventArgs e) => (TopLevel.GetTopLevel(this) as Window)?.Close();
}
