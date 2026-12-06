// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;

using FracturingFog.Audio;
using FracturingFog.UI.Avalonia.Services;
using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>#2084 — the shared audio binding editor card. While it is on
/// screen it listens to <see cref="AudioLiveFeed"/> and feeds each frame to its
/// <see cref="AudioBindingEditorViewModel"/> for the live sparkline / value.</summary>
public sealed partial class AudioBindingEditor : UserControl
{
    private bool _listening;

    public AudioBindingEditor() => AvaloniaXamlLoader.Load(this);

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (_listening) return;
        AudioLiveFeed.Frame += OnFrame;
        _listening = true;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (!_listening) return;
        AudioLiveFeed.Frame -= OnFrame;
        _listening = false;
    }

    private void OnFrame(object? sender, AudioModulationFrame frame)
    {
        if (DataContext is AudioBindingEditorViewModel vm && IsEffectivelyVisible) vm.Push(frame);
    }
}
