// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2472: the status line and the frame's badges along the bottom of the picture (RenderOverlay.Bottom).
// Only the badges take the pointer: a drag or the wheel over the text still moves the view.
// DataContext: ShellViewModel.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Media;

using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Views;

public sealed class StatusPill : Panel
{
    public StatusPill()
    {
        Controls.Help.SetTopic(this, "toolbar#status-bar-bottom");
        Margin = new Thickness(10, 0, 10, 10);
        Children.Add(new Glass { IsHitTestVisible = false });
        var text = new TextBlock
        {
            IsHitTestVisible = false, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis,
            FontFamily = new FontFamily("Consolas, Menlo, monospace"), Foreground = BadgeChip.Text,
        };
        text.Bind(TextBlock.TextProperty, new Binding($"{nameof(ShellViewModel.Main)}.{nameof(ShellViewModel.Main.StatusText)}"));
        var strip = new FrameBadgeStrip();
        strip.Bind(DataContextProperty, new Binding(nameof(ShellViewModel.StatusBadges)));
        var diagnostics = new TextBlock
        {
            Text = "Diagnostics on", FontSize = 12, FontFamily = text.FontFamily, Foreground = BadgeChip.Warn,
            VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0),
        };
        diagnostics.Bind(IsVisibleProperty, new Binding($"{nameof(ShellViewModel.FloatingMenu)}.{nameof(FloatingMenuViewModel.DiagnosticsOn)}"));
        diagnostics.Bind(ToolTip.TipProperty, new Binding($"{nameof(ShellViewModel.FloatingMenu)}.{nameof(FloatingMenuViewModel.DiagnosticsText)}"));
        DockPanel.SetDock(diagnostics, Dock.Right);
        Children.Add(new DockPanel
        {
            Margin = new Thickness(10, 5),
            Children = { diagnostics, new StatusLinePanel { MinHeight = 21, Children = { text, strip } } },
        });
    }
}
