// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System.Text.Json;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;

using FracturingFog.Abstractions;
using FracturingFog.UI.Avalonia.Services;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.UI.Avalonia.Views;

using Xunit;

namespace FracturingFog.UI.Tests;

/// <summary>#2471: the title bar of the tool windows, what it does to their sizes, and #825, sizes across a
/// change of the UI scale. What Windows itself makes of the bar is measured by --toolwindowprobe.</summary>
public class ToolWindowTests
{
    private static PanelHostWindow Make(Control? panel = null, double w = 900, double h = 500, bool resize = true, bool taskbar = true,
        bool compact = false, bool toContent = false)
        => new(panel ?? new Border(), new PanelHostOptions("Tool", Width: w, Height: toContent ? double.NaN : h, MinWidth: 100, MinHeight: 80,
            SizeToContentHeight: toContent, CanResize: resize, ShowInTaskbar: taskbar, CompactWidth: compact ? PanelHostWindow.CompactPanel : double.NaN));

    private static List<Button> Bar(Window w) => w.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("bar") && b.IsVisible).ToList();
    private static string[] Names(Window w) => Bar(w).Select(b => AutomationProperties.GetName(b)!).ToArray();

    private static void Press(Window w, string name)
    {
        var b = Bar(w).Single(x => AutomationProperties.GetName(x) == name);
        var at = b.TranslatePoint(new Point(b.Bounds.Width / 2, b.Bounds.Height / 2), w)!.Value;
        w.MouseMove(at); w.MouseDown(at, MouseButton.Left); w.MouseUp(at, MouseButton.Left);
        Ui.Pump();
    }

    private static void At(double scale, Action test) => Ui.Run(() =>
    {
        UiScaleService.Set(scale);
        try { test(); }
        finally { UiScaleService.Reset(); }
    });

    private static void Near(double expected, double actual) => Assert.InRange(actual, expected - 1, expected + 1);

    [Theory]
    [InlineData(0.8)]
    [InlineData(1)]
    [InlineData(2)]
    public void The_panel_gets_the_height_it_asked_for(double scale) => At(scale, () =>
    {
        var panel = new Border();
        var w = Make(panel, h: 300);
        w.Show(); Ui.Pump();
        try
        {
            Near(300, panel.Bounds.Height);   // the panel's own units, before the UI scale
            Near(900, panel.Bounds.Width);
            Near(300 * scale, w.ClientSize.Height - w.TitleBarHeight);
            Near(32 * scale, w.TitleBarHeight);
            Near(32 * scale, w.ExtendClientAreaTitleBarHeightHint);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void A_window_as_tall_as_its_panel_has_room_for_the_bar() => Ui.Run(() =>
    {
        var panel = new Border { Height = 140 };
        var w = Make(panel, toContent: true);
        w.Show(); Ui.Pump();
        try { Near(140, panel.Bounds.Height); Near(172, w.ClientSize.Height); }
        finally { w.Close(); }
    });

    [Fact]
    public void Each_window_has_the_buttons_it_can_use() => Ui.Run(() =>
    {
        void Has(PanelHostWindow w, params string[] names)
        {
            w.Show(); Ui.Pump();
            try { Assert.Equal(names, Names(w)); } finally { w.Close(); }
        }
        Has(Make(compact: true), "Compact", "Pin", "Help", "Minimise", "Maximise", "Close");
        Has(Make(), "Pin", "Help", "Minimise", "Maximise", "Close");
        Has(Make(resize: false), "Pin", "Help", "Minimise", "Close");
        Has(Make(taskbar: false), "Pin", "Help", "Maximise", "Close");
        Has(Make(new HelpCentreView { DataContext = new HelpCentreViewModel(null, "", null) }), "Pin", "Minimise", "Maximise", "Close");

        var owner = new Window(); owner.Show();
        var dialog = Make(compact: true);
        _ = dialog.ShowDialog(owner); Ui.Pump();
        try { Assert.Equal(["Close"], Names(dialog)); } finally { dialog.Close(); owner.Close(); }
    });

    [Theory]
    [InlineData(1)]
    [InlineData(1.5)]
    public void Compact_goes_to_the_narrow_layout_and_back(double scale) => At(scale, () =>
    {
        var w = Make(compact: true);
        w.Show(); Ui.Pump();
        try
        {
            var button = (ToggleButton)Bar(w)[0];
            Assert.False(button.IsChecked);
            w.Width = 1000 * scale; w.Height = 600 * scale; Ui.Pump();
            Press(w, "Compact");
            Near(PanelHostWindow.CompactPanel * scale, w.ClientSize.Width);
            Near(600 * scale, w.ClientSize.Height);
            Assert.True(button.IsChecked);
            w.Height = 700 * scale; Ui.Pump();
            Press(w, "Compact");
            Near(1000 * scale, w.ClientSize.Width);
            Near(600 * scale, w.ClientSize.Height);
            Assert.False(button.IsChecked);

            // Made narrow by hand: the button shows it, and leads to a full window all the same.
            w.Width = 400 * scale; Ui.Pump();
            Assert.True(button.IsChecked);
            Press(w, "Compact");
            Assert.True(w.ClientSize.Width >= 900 * scale - 1);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Compact_without_a_size_to_go_back_to_opens_at_the_windows_own_width() => Ui.Run(() =>
    {
        var w = Make(compact: true);
        w.Width = 420;   // as a saved size would
        w.Show(); Ui.Pump();
        try { Press(w, "Compact"); Near(900, w.ClientSize.Width); Near(532, w.ClientSize.Height); }
        finally { w.Close(); }
    });

    [Fact]
    public void Pin_minimise_maximise_and_close() => Ui.Run(() =>
    {
        PanelHostWindow a = Make(), b = Make();
        a.Show(); b.Show(); Ui.Pump();
        try
        {
            Press(a, "Pin");
            Assert.True(a.Pinned); Assert.True(a.Topmost); Assert.False(b.Topmost);
            a.Hide(); a.Show(); Ui.Pump();
            Assert.True(a.Topmost);
            Press(a, "Pin");
            Assert.False(a.Pinned); Assert.False(a.Topmost);

            Press(a, "Maximise");
            Assert.Equal(WindowState.Maximized, a.WindowState);
            Press(a, "Restore");
            Assert.Equal(WindowState.Normal, a.WindowState);
            Press(a, "Minimise");
            Assert.Equal(WindowState.Minimized, a.WindowState);
            bool closed = false; b.Closed += (_, _) => closed = true;
            Press(b, "Close");
            Assert.True(closed);
        }
        finally { a.Close(); b.Close(); }
    });

    [Fact]
    public void The_name_in_the_bar_follows_the_window() => Ui.Run(() =>
    {
        var w = Make();
        w.Show(); Ui.Pump();
        try
        {
            w.Title = "Another name"; Ui.Pump();
            Assert.Contains(w.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Another name");
        }
        finally { w.Close(); }
    });

    [Fact]
    public void F1_in_the_bar_opens_the_help_of_the_panel() => Ui.Run(() =>
    {
        var panel = new Border();
        FracturingFog.UI.Avalonia.Controls.Help.SetTopic(panel, "cc.advanced");
        var w = Make(panel);
        w.Show(); Ui.Pump();
        try
        {
            Press(w, "Help");
            Assert.Contains(w.OwnedWindows, o => o.Title!.StartsWith("Help", StringComparison.Ordinal));
        }
        finally { w.Close(); Ui.Pump(); }
    });

    [Fact]
    public void The_keyboard_starts_in_the_panel_and_reaches_every_button() => Ui.Run(() =>
    {
        var first = new TextBox();
        var w = Make(new StackPanel { Children = { first, new TextBox() } }, compact: true);
        w.Show(); w.Activate(); Ui.Pump();
        try
        {
            var order = new List<IInputElement?>();
            for (int i = 0; i < 8; i++)
            {
                w.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null); Ui.Pump();
                order.Add(w.FocusManager!.GetFocusedElement());
            }
            Assert.Same(first, order[0]);
            Assert.Equal(Bar(w), order.Skip(2).Cast<Button>());
        }
        finally { w.Close(); }
    });

    [Theory]
    [InlineData(1)]
    [InlineData(1.25)]
    public void Saved_sizes_are_those_of_the_panel(double scale) => At(scale, () =>
    {
        string key = "test-" + scale;
        var w = Make();
        WindowSizeMemory.Attach(w, key);
        w.Show(); w.Width = 700; w.Height = 400 + w.TitleBarHeight; Ui.Pump();
        w.Close();
        using (var json = JsonDocument.Parse(File.ReadAllText(AppDataPaths.Combine("window-sizes.json"))))
        {
            // The number a version without the bar wrote for the same panel, and will read.
            Assert.Equal(400, json.RootElement.GetProperty(key).GetProperty("Height").GetDouble());
            Assert.Equal(700, json.RootElement.GetProperty(key).GetProperty("Width").GetDouble());
        }
        var panel = new Border();
        w = Make(panel);
        WindowSizeMemory.Attach(w, key);
        w.Show(); Ui.Pump();
        try { Near(400 / scale, panel.Bounds.Height); Near(700 / scale, panel.Bounds.Width); }
        finally { w.Close(); }
    });

    // ── #825 ─────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("tool")]
    [InlineData("status")]
    [InlineData("toolbar")]
    public void A_size_given_by_hand_goes_with_the_UI_scale(string kind) => At(1, () =>
    {
        Window w = kind switch { "status" => new StatusPanelWindow(), "toolbar" => new ToolbarWindow(), _ => Make() };
        w.Show(); Ui.Pump();
        try
        {
            var own = w.ClientSize;
            UiScaleService.Set(1.5); Ui.Pump();
            Near(own.Width * 1.5, w.ClientSize.Width);   // never resized: from the size it was made with
            Near(own.Height * 1.5, w.ClientSize.Height);
            UiScaleService.Set(1); Ui.Pump();
            Near(own.Width, w.ClientSize.Width);

            w.Width = own.Width + 80; Ui.Pump();         // what the grip of the two panels does
            UiScaleService.Set(1.5); Ui.Pump();
            Near((own.Width + 80) * 1.5, w.ClientSize.Width);
            Near(own.Height * 1.5, w.ClientSize.Height);
            w.Height = 300; Ui.Pump();
            UiScaleService.Set(0.8); Ui.Pump();
            Near((own.Width + 80) * 0.8, w.ClientSize.Width);
            Near(300 / 1.5 * 0.8, w.ClientSize.Height);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void A_window_the_screen_has_no_room_for_gets_its_own_size_back() => At(1, () =>
    {
        var w = Make(w: 900, h: 500);
        w.MaxWidth = 1200; w.MaxHeight = 700;   // what WindowService.Prepare sets for a small screen
        w.Show(); Ui.Pump();
        try
        {
            UiScaleService.Set(2); Ui.Pump();
            Near(1200, w.ClientSize.Width); Near(700, w.ClientSize.Height);
            UiScaleService.Set(1.5); Ui.Pump();
            UiScaleService.Set(1); Ui.Pump();
            Near(900, w.ClientSize.Width); Near(532, w.ClientSize.Height);
        }
        finally { w.Close(); }

        // The same when it is opened that way, with a saved size.
        UiScaleService.Set(2);
        w = Make(w: 900, h: 500);
        w.MaxWidth = 1200; w.MaxHeight = 700;
        w.Width = 1600;
        w.Show(); Ui.Pump();
        try
        {
            Near(1200, w.ClientSize.Width);
            UiScaleService.Set(1); Ui.Pump();
            Near(800, w.ClientSize.Width); Near(532, w.ClientSize.Height);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void A_maximised_window_does_not_take_the_size_of_the_screen_for_its_own() => At(1, () =>
    {
        var w = Make(w: 900, h: 500);
        w.Show(); Ui.Pump();
        try
        {
            w.WindowState = WindowState.Maximized; Ui.Pump();
            w.WindowState = WindowState.Normal; Ui.Pump();
            UiScaleService.Set(1.5); Ui.Pump();
            Near(1350, w.ClientSize.Width);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void The_small_windows_keep_square_corners() => Ui.Run(() =>
    {
        foreach (Window w in new Window[] { new MiniMapWindow(), new MiniDepthWindow(), new PostFxHudWindow(), new SceneDebugHudWindow(),
                                            new BilliardRayInsetWindow(), new StatusPanelWindow(), new ToolbarWindow() })
            Assert.Equal(Win32Properties.WindowCornerPreference.DoNotRound, Win32Properties.GetWindowCornerPreference(w));
        Assert.Equal(Win32Properties.WindowCornerPreference.Default, Win32Properties.GetWindowCornerPreference(Make()));
    });
}
