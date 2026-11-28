// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System.Runtime.CompilerServices;

using Avalonia.Controls;
using Avalonia.Media;

using FracturingFog.UI.Avalonia.Services;
using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>
/// Phase D shared launcher for the markdown-backed contextual Help viewer.
/// Each dialog's `?` button raises a (docId, anchor, title) request; the
/// view code-behind calls <see cref="Show(Window?, string, string?, string)"/>
/// so we don't repeat the HelpViewerView + host wiring across every dialog.
/// Modeless — opens above the dialog without blocking it. Hybrid-shell: the
/// viewer is a UserControl wrapped in a <see cref="PanelHostWindow"/> here.
///
/// #2090: one viewer window per owner. A second help request from the same
/// dialog navigates the open viewer (adding a Back entry) and brings it to
/// the front, instead of stacking another window.
/// </summary>
internal static class HelpViewerLauncher
{
    private sealed class Open
    {
        public required PanelHostWindow Host { get; init; }
        public required HelpViewerViewModel Vm { get; init; }
    }

    // Keyed weakly by owner so a closed dialog doesn't stay alive through us.
    private static readonly ConditionalWeakTable<Window, Open> s_byOwner = new();
    private static Open? s_ownerless;

    public static void Show(Window? owner, string docId, string? anchor, string title)
    {
        Open? existing = null;
        if (owner != null) s_byOwner.TryGetValue(owner, out existing);
        else existing = s_ownerless;
        if (existing != null)
        {
            existing.Vm.Navigate(docId, anchor, string.IsNullOrEmpty(title) ? null : title);
            if (!string.IsNullOrEmpty(title)) existing.Host.Title = title;
            existing.Host.Activate();
            return;
        }

        var vm = new HelpViewerViewModel(docId, anchor, title);
        var host = new PanelHostWindow(
            new HelpViewerView { DataContext = vm },
            new PanelHostOptions(
                string.IsNullOrEmpty(vm.Title) ? "Help" : vm.Title,
                Width: 820, Height: 640, MinWidth: 480, MinHeight: 320,
                SizeToContentHeight: false, CanResize: true, ShowInTaskbar: true,
                StartupLocation: WindowStartupLocation.CenterOwner,
                Background: new SolidColorBrush(Color.FromRgb(0x28, 0x28, 0x28))));
        // VM's Close button (parameterless Action) closes the host window.
        vm.CloseRequested += () => host.Close();

        var entry = new Open { Host = host, Vm = vm };
        if (owner != null) s_byOwner.AddOrUpdate(owner, entry);
        else s_ownerless = entry;
        host.Closed += (_, _) =>
        {
            if (owner != null)
            {
                if (s_byOwner.TryGetValue(owner, out var cur) && ReferenceEquals(cur, entry)) s_byOwner.Remove(owner);
            }
            else if (ReferenceEquals(s_ownerless, entry)) s_ownerless = null;
        };

        if (owner != null) host.Show(owner);
        else host.Show();
    }
}
