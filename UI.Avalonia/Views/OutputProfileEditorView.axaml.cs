// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Linq;

using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;

using FracturingFog.UI.Avalonia.Services;
using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>#2081 — the Output profile editor. OK writes every profile back
/// (<see cref="OutputProfileEditorViewModel.Commit"/>); Cancel discards.</summary>
public sealed partial class OutputProfileEditorView : UserControl, IClosableDialog
{
    public OutputProfileEditorView()
    {
        AvaloniaXamlLoader.Load(this);
    }

    /// <inheritdoc />
    public event EventHandler<bool>? CloseRequested;

    private void OnOkClicked(object? sender, RoutedEventArgs e)
    {
        // Commit synchronously before closing so the store is current when the
        // caller's profile line refreshes. Bad names keep the dialog open.
        if (DataContext is OutputProfileEditorViewModel vm && !vm.Commit()) return;
        CloseRequested?.Invoke(this, true);
    }

    private void OnCancelClicked(object? sender, RoutedEventArgs e)
        => CloseRequested?.Invoke(this, false);

    private async void OnBrowseFolder(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (DataContext is not OutputProfileEditorViewModel vm) return;
            var top = TopLevel.GetTopLevel(this);
            if (top?.StorageProvider is not { CanPickFolder: true } sp) return;
            var picked = await sp.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "Folder for saved recordings and exports",
                AllowMultiple = false,
            });
            string? path = picked.FirstOrDefault()?.TryGetLocalPath();
            if (!string.IsNullOrWhiteSpace(path)) vm.OutputFolder = path;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[OutputProfileEditor] folder pick failed: {ex.Message}");
        }
    }

    private void OnDefaultFolder(object? sender, RoutedEventArgs e)
    {
        if (DataContext is OutputProfileEditorViewModel vm) vm.OutputFolder = "";
    }

    private void OnHelpClick(object? sender, RoutedEventArgs e)
        => HelpViewerLauncher.Show(
            TopLevel.GetTopLevel(this) as Window,
            "User/Capture-Guide.md",
            "Output profile",
            "Output profile — Help");
}
