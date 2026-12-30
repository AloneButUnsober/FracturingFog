// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System.Threading.Tasks;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Input.Platform;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;

using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Views.ControlCenterSections;

/// <summary>Remote › This computer as server (#2508).</summary>
public sealed partial class RemoteServerView : UserControl
{
    public RemoteServerView()
    {
        AvaloniaXamlLoader.Load(this);
        // The view the pointer is over asks: the card can be open in a window of its own as well.
        PointerEntered += (_, _) => Hook();
        GotFocus += (_, _) => Hook();
    }

    private void Hook() { if (DataContext is ServerAdminViewModel vm) vm.FolderRequested = PickFolderAsync; }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) { base.OnAttachedToVisualTree(e); Hook(); }

    private async Task<string?> PickFolderAsync(string title)
    {
        if (TopLevel.GetTopLevel(this) is not { } top) return null;
        var picked = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title });
        return picked is { Count: > 0 } ? picked[0].Path.LocalPath : null;
    }

    private async void OnCopyProblem(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ServerAdminViewModel { HasProblem: true } vm && TopLevel.GetTopLevel(this)?.Clipboard is { } clip)
            await clip.SetTextAsync(vm.Problem);
    }
}
