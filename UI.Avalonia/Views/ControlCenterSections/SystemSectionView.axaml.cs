// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System.Threading.Tasks;

using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;

using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Views.ControlCenterSections;

/// <summary>Control Center "System" section: app settings, FFmpeg, denoiser, data folder (#2504), and the
/// folders of each kind of file (#71).</summary>
public sealed partial class SystemSectionView : UserControl
{
    public SystemSectionView()
    {
        AvaloniaXamlLoader.Load(this);
        AttachedToVisualTree += (_, _) => Hook();
        DataContextChanged += (_, _) => Hook();
    }

    private void Hook()
    {
        if (DataContext is not ControlCenterViewModel vm || TopLevel.GetTopLevel(this) == null) return;
        vm.FileLocations.FolderRequested = PickAsync;
        vm.FileLocations.ShowRequested = ShowAsync;
        vm.FileLocations.Look();
    }

    private async Task<string?> PickAsync(string title)
    {
        if (TopLevel.GetTopLevel(this) is not { } top) return null;
        var picked = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title });
        return picked.Count > 0 ? picked[0].TryGetLocalPath() : null;
    }

    private async Task ShowAsync(string folder)
    {
        if (TopLevel.GetTopLevel(this) is { } top) await top.Launcher.LaunchDirectoryInfoAsync(new System.IO.DirectoryInfo(folder));
    }
}
