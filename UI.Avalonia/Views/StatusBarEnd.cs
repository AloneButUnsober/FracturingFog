// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// The right-hand end of the status line: diagnostics, an offline render with Cancel, the local render server.
// One control for the docked bar, the floating panel (StatusBarView) and the line on the picture (StatusPill),
// so that none of them lacks a part.
// The server is a button because a button takes the press: the bar around it starts a window move on a press,
// and the system's move loop then takes the release, so that a tap never comes.
// DataContext: ShellViewModel.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;

using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Views;

public sealed class StatusBarEnd : StackPanel
{
    private static readonly FontFamily Mono = new("Consolas, Menlo, monospace");

    public StatusBarEnd()
    {
        Orientation = Orientation.Horizontal;
        Spacing = 12;
        Margin = new Thickness(12, 0, 0, 0);
        VerticalAlignment = VerticalAlignment.Center;

        // #2504: a deep-zoom bypass is on (Control Center, Performance, Diagnostics).
        const string menu = nameof(ShellViewModel.FloatingMenu) + ".";
        var diagnostics = Words("DiagnosticsText", BadgeChip.Warn);
        diagnostics.Text = "Diagnostics on";
        Controls.Help.SetTopic(diagnostics, "cc.performance#diagnostics");
        diagnostics.Bind(IsVisibleProperty, new Binding(menu + nameof(FloatingMenuViewModel.DiagnosticsOn)));
        diagnostics.Bind(ToolTip.TipProperty, new Binding(menu + nameof(FloatingMenuViewModel.DiagnosticsText)));

        // Scene export, poster prints, server jobs and so on.
        var job = Words("RenderBusyText", BadgeChip.Warn);
        job.Bind(TextBlock.TextProperty, new Binding(nameof(ShellViewModel.RenderBusyText)));
        ToolTip.SetTip(job, "An offline render is running");
        var cancel = new Button { Name = "RenderBusyCancel", Content = "Cancel", FontSize = 11 };
        BadgeChip.Style(cancel);
        ToolTip.SetTip(cancel, "Cancel the running render");
        cancel.Bind(IsVisibleProperty, new Binding(nameof(ShellViewModel.RenderBusyCancellable)));
        cancel.Bind(Button.CommandProperty, new Binding(nameof(ShellViewModel.CancelRenderBusyCommand)));
        var busy = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { job, cancel } };
        busy.Bind(IsVisibleProperty, new Binding(nameof(ShellViewModel.IsRenderBusy)));

        var state = Words(null, BadgeChip.Dim);
        state.Bind(TextBlock.TextProperty, new Binding(nameof(ShellViewModel.LocalServerIndicator)));
        state.Bind(TextBlock.ForegroundProperty, new Binding(nameof(ShellViewModel.LocalServerBrush)) { Converter = BrushOf });
        var server = new Button { Name = "ServerButton", Content = state };
        BadgeChip.Style(server);
        ToolTip.SetTip(server, "The render server of this computer. Click to open it in the Control Center.");
        server.Click += (_, _) => (DataContext as ShellViewModel)?.ActionOf("server")?.Command.Run();

        Children.AddRange([diagnostics, busy, server]);
    }

    private static readonly global::Avalonia.Data.Converters.FuncValueConverter<string?, IBrush?> BrushOf =
        new(s => s is null ? null : Brush.Parse(s));

    private static TextBlock Words(string? name, IBrush colour) => new()
    {
        Name = name, FontSize = 12, FontFamily = Mono, Foreground = colour, VerticalAlignment = VerticalAlignment.Center,
    };
}
