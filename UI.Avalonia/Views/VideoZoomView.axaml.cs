// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>#2083 — the Video Zoom "From → To" form. Hosted by a PanelHostWindow
/// (AvaloniaDialogs.ShowVideoAsync); the view-model's CloseRequested closes it.</summary>
public sealed partial class VideoZoomView : UserControl
{
    public VideoZoomView() => AvaloniaXamlLoader.Load(this);

    private async void OnPasteClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not VideoZoomEndpointViewModel side) return;
        var clip = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clip == null) return;
        string? text;
        try { text = await clip.TryGetTextAsync(); }
        catch { text = null; }
        if (!side.PasteCoordinates(text) && DataContext is VideoZoomViewModel vm)
            vm.ReportPasteFailed();
    }
}
