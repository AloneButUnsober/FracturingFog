// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;

using Avalonia.Controls;
using Avalonia.Media;

using FracturingFog.UI.Avalonia.Services;
using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>
/// Opens contextual help. Each dialog's <c>?</c> button raises a (docId,
/// anchor, title) request and its code-behind calls
/// <see cref="Show(Window?, string, string?, string)"/>.
///
/// #2092: every request goes to the one Help Centre. The main window sets
/// <see cref="Opener"/> when the shell attaches, so a request opens (or
/// reuses) the Help Centre at that page and section and adds a history step.
/// Without a main window (a tool run on its own) the launcher keeps a Help
/// Centre window of its own.
/// </summary>
internal static class HelpViewerLauncher
{
    /// <summary>Opens the shell's Help Centre at (docId, anchor); set by MainWindow.</summary>
    public static Action<string, string?>? Opener { get; set; }

    /// <summary>#2093: F1 in the main window — opens the Help Centre at (docId,
    /// anchor), or closes it when it is already showing that page (F1 toggled
    /// the Help window before contextual help); set by MainWindow.</summary>
    public static Action<string, string?>? Toggler { get; set; }

    public static void Toggle(Window? owner, string docId, string? anchor)
    {
        if (Toggler is { } t) t(docId, anchor);
        else Show(owner, docId, anchor, "Help");
    }

    private static PanelHostWindow? s_host;
    private static HelpCentreViewModel? s_vm;

    public static void Show(Window? owner, string docId, string? anchor, string title)
    {
        if (Opener is { } open)
        {
            open(docId, anchor);
            return;
        }

        if (s_host != null && s_vm != null)
        {
            s_vm.Navigate(docId, anchor);
            s_host.Activate();
            return;
        }

        var vm = new HelpCentreViewModel(content: null, docId, anchor);
        var host = new PanelHostWindow(
            new HelpCentreView { DataContext = vm },
            new PanelHostOptions(
                "Help (F1)",
                Width: 1180, Height: 760, MinWidth: 340, MinHeight: 360,
                SizeToContentHeight: false, CanResize: true, ShowInTaskbar: true,
                StartupLocation: WindowStartupLocation.CenterOwner,
                Background: new SolidColorBrush(Color.FromRgb(0x16, 0x16, 0x16))));
        vm.CloseRequested += () => host.Close();
        s_host = host;
        s_vm = vm;
        host.Closed += (_, _) => { s_host = null; s_vm = null; };
        if (owner != null) host.Show(owner);
        else host.Show();
    }
}
