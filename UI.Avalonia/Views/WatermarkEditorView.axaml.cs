// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>
/// Avalonia Watermark Editor. Modeless floating editor for user-defined
/// watermarks. Hybrid-shell: a UserControl hosted modeless by
/// MainWindow.SyncWatermarkEditor; the host + shell flag own chrome + close =>
/// hide, and ShellViewModel wires the VM events (PreviewRequested,
/// WatermarkSavedToLibrary, WatermarkDeletedFromLibrary, HelpRequested,
/// CloseRequested, MessageRequested).
/// </summary>
public sealed partial class WatermarkEditorView : UserControl
{
    public WatermarkEditorView()
    {
        AvaloniaXamlLoader.Load(this);
    }

    // #1546: put the clicked data field into the top text at its cursor.
    private void OnInsertFieldClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: string field } || DataContext is not ViewModels.WatermarkEditorViewModel vm) return;
        var box = this.FindControl<TextBox>("TopTextBox");
        int caret = vm.InsertField(field, box?.CaretIndex ?? vm.Text.Length);
        if (box == null) return;
        box.CaretIndex = caret;
        box.Focus();
    }

    private void OnHelpClick(object? sender, RoutedEventArgs e)
        => HelpViewerLauncher.Show(
            TopLevel.GetTopLevel(this) as Window,
            "User/Avalonia-UserGuide.md",
            "Watermark",
            "Watermark Editor — Help");
}
