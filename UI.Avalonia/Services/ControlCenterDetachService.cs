// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// UI.Avalonia/Services/ControlCenterDetachService.cs
//
// Opens a Control Center section as its own floating (detached) window (#494).
//
// Previously this logic lived only in ControlCenterView code-behind, so a
// detached panel could not be reopened unless the Control Center view was alive
// and the user clicked detach. Workspaces need to reopen a saved detached panel
// on recall (possibly at app start, before the Control Center is ever shown), so
// the creation moves here — reachable by both the view's detach button and the
// workspace restore opener. Each detached window registers under its section's
// WindowRole so workspace capture/restore/reconcile see it like any satellite.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Media;

using FracturingFog.Models;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.UI.Avalonia.Views.ControlCenterSections;

namespace FracturingFog.UI.Avalonia.Services;

/// <summary>Creates/activates detached Control Center section windows, keyed by
/// <see cref="WindowRole"/> through the <see cref="WindowService"/> registry.</summary>
public static class ControlCenterDetachService
{
    /// <summary>The registry role for a section's detached window. Sections
    /// replaced in #2062 report the role of the section that replaced them.</summary>
    public static WindowRole RoleFor(ControlCenterSection section) => ControlCenterViewModel.Canonical(section) switch
    {
        ControlCenterSection.Home        => WindowRole.DetachedHomePanel,
        ControlCenterSection.Navigate    => WindowRole.DetachedNavigatePanel,
        ControlCenterSection.Discover    => WindowRole.DetachedDiscoverPanel,
        ControlCenterSection.ThisFractal => WindowRole.DetachedThisFractalPanel,
        ControlCenterSection.Look        => WindowRole.DetachedLookPanel,
        ControlCenterSection.Capture     => WindowRole.DetachedCapturePanel,
        ControlCenterSection.Make        => WindowRole.DetachedMakePanel,
        ControlCenterSection.Command     => WindowRole.DetachedCommandPanel,
        ControlCenterSection.Library     => WindowRole.DetachedLibraryPanel,
        ControlCenterSection.Windows     => WindowRole.DetachedWindowsPanel,
        ControlCenterSection.Remote      => WindowRole.DetachedRemotePanel,
        ControlCenterSection.Performance => WindowRole.DetachedPerformancePanel,
        ControlCenterSection.Environment => WindowRole.DetachedEnvironmentPanel,
        ControlCenterSection.System      => WindowRole.DetachedSystemPanel,
        _                                => WindowRole.DetachedHomePanel,
    };

    /// <summary>The section a detached-panel role opens (null for other roles).
    /// Roles of replaced sections open their replacement.</summary>
    public static ControlCenterSection? SectionFor(WindowRole role) => role switch
    {
        WindowRole.DetachedHomePanel        => ControlCenterSection.Home,
        WindowRole.DetachedNavigatePanel    => ControlCenterSection.Navigate,
        WindowRole.DetachedDiscoverPanel    => ControlCenterSection.Discover,
        WindowRole.DetachedThisFractalPanel => ControlCenterSection.ThisFractal,
        WindowRole.DetachedLookPanel        => ControlCenterSection.Look,
        WindowRole.DetachedCapturePanel     => ControlCenterSection.Capture,
        WindowRole.DetachedMakePanel        => ControlCenterSection.Make,
        WindowRole.DetachedCommandPanel     => ControlCenterSection.Command,
        WindowRole.DetachedLibraryPanel     => ControlCenterSection.Library,
        WindowRole.DetachedWindowsPanel     => ControlCenterSection.Windows,
        WindowRole.DetachedRemotePanel      => ControlCenterSection.Remote,
        WindowRole.DetachedPerformancePanel => ControlCenterSection.Performance,
        WindowRole.DetachedEnvironmentPanel => ControlCenterSection.Environment,
        WindowRole.DetachedSystemPanel      => ControlCenterSection.System,
        WindowRole.DetachedAdvancedPanel    => ControlCenterSection.Performance,
        WindowRole.DetachedViewPanel        => ControlCenterSection.Windows,
        WindowRole.DetachedExplorePanel     => ControlCenterSection.Navigate,
        WindowRole.DetachedColorLightPanel  => ControlCenterSection.Look,
        WindowRole.DetachedAssetsPanel      => ControlCenterSection.Library,
        WindowRole.DetachedMathPlanePanel   => ControlCenterSection.ThisFractal,
        WindowRole.DetachedMathPlane3DPanel => ControlCenterSection.ThisFractal,
        _                                   => null,
    };

    /// <summary>A fresh view for a section (docked host and detached windows).</summary>
    public static Control NewSectionView(ControlCenterSection section) => ControlCenterViewModel.Canonical(section) switch
    {
        ControlCenterSection.Home        => new HomeSectionView(),
        ControlCenterSection.Navigate    => new NavigateSectionView(),
        ControlCenterSection.Discover    => new DiscoverSectionView(),
        ControlCenterSection.ThisFractal => new ThisFractalSectionView(),
        ControlCenterSection.Look        => new LookSectionView(),
        ControlCenterSection.Capture     => new CaptureSectionView(),
        ControlCenterSection.Make        => new MakeSectionView(),
        ControlCenterSection.Command     => new CommandSectionView(),
        ControlCenterSection.Library     => new LibrarySectionView(),
        ControlCenterSection.Windows     => new WindowsSectionView(),
        ControlCenterSection.Remote      => new RemoteSectionView(),
        ControlCenterSection.Performance => new PerformanceSectionView(),
        ControlCenterSection.Environment => new EnvironmentSectionView(),
        ControlCenterSection.System      => new SystemSectionView(),
        _                                => new HomeSectionView(),
    };

    /// <summary>Open the section in its own window (or re-focus the existing one),
    /// bound to <paramref name="vm"/> so docked + detached stay in lock-step. The
    /// window is owned by the render MainWindow — not the Control Center window —
    /// so it survives the Control Center closing. Registered under its role for
    /// workspace capture/restore.</summary>
    public static void Open(ControlCenterSection section, ControlCenterViewModel vm)
    {
        if (vm == null) return;
        section = ControlCenterViewModel.Canonical(section);
        var role = RoleFor(section);

        var existing = WindowService.Find(role);
        if (existing != null)
        {
            try
            {
                if (!existing.IsVisible)
                {
                    WindowService.ShowTool(existing);
                }
                existing.Activate();
            }
            catch { }
            return;
        }

        var content = NewSectionView(section);
        content.DataContext = vm;
        // Inset on the content Margin (not ScrollViewer Padding) so the last
        // control can scroll fully into view — see ControlCenterView note.
        content.Margin = new Thickness(12);
        var scroller = new ScrollViewer
        {
            Content = content,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = new global::Avalonia.Media.SolidColorBrush(global::Avalonia.Media.Color.Parse("#141414")),
        };
        // #2112 — same board look as the docked copy.
        FracturingFog.UI.Avalonia.Themes.RedesignTheme.Apply(scroller);
        content.Loaded += (_, _) => FracturingFog.UI.Avalonia.Themes.RedesignTheme.CapsSectionHeaders(content);

        var host = new PanelHostWindow(
            scroller,
            new PanelHostOptions(
                "Control Center — " + ControlCenterViewModel.LabelFor(section),
                // #2086 — the Command panel opens full size (three columns).
                Width: section switch { ControlCenterSection.Command => 1320, ControlCenterSection.Remote => 900, _ => 520 }, MinWidth: 300,
                Height: section == ControlCenterSection.Command ? 860 : 620, MinHeight: 200,
                SizeToContentHeight: false, CanResize: true, ShowInTaskbar: true,
                StartupLocation: WindowStartupLocation.CenterOwner,
                Background: new SolidColorBrush(Color.FromRgb(0x1E, 0x1E, 0x1E))));

        WindowService.RegisterWindow(role, host);

        WindowService.ShowTool(host);
    }
}
