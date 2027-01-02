// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;

using FracturingFog.Hosting;
using FracturingFog.Input;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.Services;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.UI.Avalonia.Views;
using FracturingFog.ViewState;

using Xunit;

namespace FracturingFog.UI.Tests;

/// <summary>#2504: Remote, Performance, Environment and System in place of Advanced.</summary>
public class SystemSectionsTests
{
    private static ShellViewModel Shell()
    {
        var vs = new FractalViewState { FractalType = FractalType.Mandelbrot, CenterX = -0.5, Zoom = 1 };
        var host = new FractalRenderHost(new PanelWidthTests.NullRenderer(), vs, 64, 36, ColorPalette.BuiltIns[0]);
        return new ShellViewModel(host, new FractalInputController(vs), new HostColorThemeService(host), new HostHelpContentProvider());
    }

    private static Window Center(ShellViewModel shell, ControlCenterSection section, double width = 1000)
    {
        var cc = shell.EnsureControlCenter();
        cc.SelectedSection = section;
        var w = new Window { Width = width, Height = 700, Content = new ControlCenterView { DataContext = cc } };
        w.Show(); Ui.Pump();
        return w;
    }

    private static IEnumerable<T> All<T>(Visual v) where T : Visual => v.GetVisualDescendants().OfType<T>();

    [Theory]
    [InlineData(1000)]
    [InlineData(520)]   // the rail with icons only
    public void A_bypass_shows_a_dot_in_the_rail_and_words_in_the_status_bar(double width) => Ui.Run(() =>
    {
        var shell = Shell();
        var w = Center(shell, ControlCenterSection.Home, width);
        var bar = new Window { Width = 900, Height = 60, Content = new StatusBarView { DataContext = shell } };
        bar.Show(); Ui.Pump();
        try
        {
            Ellipse[] Dots() => All<Ellipse>(w).Where(e => e.Name == "DiagnosticsDot" && e.IsEffectivelyVisible).ToArray();
            var words = All<TextBlock>(bar).Single(t => t.Name == "DiagnosticsText");
            Assert.Empty(Dots());
            Assert.False(words.IsVisible);
            shell.FloatingMenu.BypassSeriesApproximation = true; Ui.Pump();
            var dot = Assert.Single(Dots());
            var at = dot.TranslatePoint(default, w)!.Value;
            Assert.InRange(at.X, 0, 51 - dot.Bounds.Width);   // inside the narrow rail too
            Assert.True(words.IsVisible);
            Assert.StartsWith("Diagnostics on: SA bypassed", ToolTip.GetTip(words)!.ToString());
            shell.FloatingMenu.BypassSeriesApproximation = false; Ui.Pump();
            Assert.Empty(Dots());
        }
        finally { w.Close(); bar.Close(); }
    });

    // ── File locations (#71) ──────────────────────────────────────────────

    [Theory]
    [InlineData(1000)]
    [InlineData(420)]
    public void The_folder_of_each_kind_of_file_can_be_chosen(double width) => Ui.Run(() =>
    {
        string good = System.IO.Directory.CreateTempSubdirectory("ff-71-").FullName, gone = System.IO.Path.Combine(good, "gone");
        var shell = Shell();
        var w = Center(shell, ControlCenterSection.System, width);
        var vm = shell.EnsureControlCenter().FileLocations;
        try
        {
            string? picked = null;
            vm.FolderRequested = _ => Task.FromResult(picked);
            var card = All<Border>(w).Single(b => b.Name == "LocationsCard");
            Assert.Equal(Enum.GetValues<FracturingFog.Abstractions.FileKind>().Length, All<Button>(card).Count(b => b.Content is "Choose…"));
            Assert.DoesNotContain(All<Button>(card), b => b.Content is "Usual place" && b.IsEffectivelyVisible);
            foreach (var c in All<Control>(card).Where(c => c.IsEffectivelyVisible && c is Button or TextBlock))
                Assert.True(c.TranslatePoint(new(c.Bounds.Width, 0), card)!.Value.X <= card.Bounds.Width + 1, c + " runs out of the card");

            var row = vm.Rows.Single(r => r.Name == "Videos");
            string usual = row.FolderText;
            void Choose() { ((System.Windows.Input.ICommand)row.ChooseCommand).Execute(null); Ui.Pump(); }
            Choose();
            Assert.False(row.IsChosen || row.HasProblem);   // cancelled
            picked = gone; Choose();
            Assert.Equal((false, true, usual), (row.IsChosen, row.HasProblem, row.FolderText));
            picked = good; Choose();
            Assert.Equal((true, false, good), (row.IsChosen, row.HasProblem, row.FolderText));
            Assert.Contains(All<Button>(card), b => b.Content is "Usual place" && b.IsEffectivelyVisible);
            Assert.Equal(good, FracturingFog.Abstractions.FileLocations.Current.Folder(FracturingFog.Abstractions.FileKind.Videos));

            System.IO.Directory.Delete(good);   // the drive went
            vm.Look(); Ui.Pump();
            Assert.Equal((true, true, usual), (row.IsChosen, row.HasProblem, row.FolderText));
            ((System.Windows.Input.ICommand)row.UsualCommand).Execute(null); Ui.Pump();
            Assert.Equal((false, false, usual), (row.IsChosen, row.HasProblem, row.FolderText));
        }
        finally { FracturingFog.Abstractions.FileLocations.Current.Choose(FracturingFog.Abstractions.FileKind.Videos, null); w.Close(); }
    });

    [Fact]
    public void Diagnostics_start_closed_unless_one_is_on() => Ui.Run(() =>
    {
        foreach (bool on in new[] { false, true })
        {
            var shell = Shell();
            shell.FloatingMenu.BypassRebasing = on;
            var w = Center(shell, ControlCenterSection.Performance);
            try { Assert.Equal(on, All<Expander>(w).Single(e => e.Name == "DiagnosticsBox").IsExpanded); }
            finally { w.Close(); }
        }
    });

    [Fact]
    public void The_preview_slider_keeps_a_target_set_in_the_number_field() => Ui.Run(() =>
    {
        var shell = Shell();
        shell.FloatingMenu.InteractiveTargetMs = 480;
        var w = Center(shell, ControlCenterSection.Performance);
        try { Assert.Equal(480, shell.FloatingMenu.InteractiveTargetMs); }
        finally { w.Close(); }
    });

    [Fact]
    public void The_bar_for_changes_stays_in_sight_while_the_list_scrolls() => Ui.Run(() =>
    {
        var shell = Shell();
        var env = shell.EnsureControlCenter().Environment;
        var w = Center(shell, ControlCenterSection.Environment);
        try
        {
            var bar = All<Border>(w).Single(b => b.Name == "PendingBar");
            var scroll = All<ScrollViewer>(w).Single(s => s.Name == "ContentScroll");
            Assert.False(bar.IsVisible);
            var seg = All<SegChoice>(w).First(s => s.IsEffectivelyVisible);
            Assert.Equal(0, seg.SelectedIndex);   // unset shows as default
            All<RadioButton>(seg).Last().IsChecked = true; Ui.Pump();
            Assert.True(bar.IsVisible);
            Assert.True(((EnvVarRowViewModel)seg.DataContext!).ToggleState);
            double Top() => bar.TranslatePoint(default, scroll)!.Value.Y;
            Assert.True(Top() > 50);
            scroll.Offset = new Vector(0, 2500); Ui.Pump();
            Assert.InRange(Top(), -0.5, 0.5);
            Assert.Same(bar, w.InputHitTest(bar.TranslatePoint(new Point(3, bar.Bounds.Height / 2), w)!.Value));   // over the rows
            scroll.Offset = default; Ui.Pump();
            Assert.True(Top() > 50);
        }
        finally { env.Revert(); w.Close(); }
    });

    [Theory]
    [InlineData("Advanced/Remote Rendering", ControlCenterSection.Remote)]
    [InlineData("Advanced/GPU / Performance", ControlCenterSection.Performance)]
    [InlineData("Advanced/System", ControlCenterSection.System)]
    [InlineData("Advanced/Diagnostics: deep zoom", ControlCenterSection.Performance)]
    [InlineData("Environment/Environment switches", ControlCenterSection.Environment)]
    [InlineData("Environment/Recipes", ControlCenterSection.Environment)]
    public void A_card_saved_in_a_workspace_still_opens(string key, ControlCenterSection section) => Ui.Run(() =>
    {
        Assert.True(ControlCenterCards.TryParse(key, out var s, out var title));
        Assert.Equal(section, s);
        Assert.NotNull(ControlCenterCards.NewCardView(s, title));
    });

    [Fact]
    public void Control_Q_closes_the_program_from_a_tool_window_and_Q_alone_does_not() => Ui.Run(() =>
    {
        int asked = 0;
        WindowService.CloseProgramKey = () => asked++;
        var w = new PanelHostWindow(new TextBox(), new PanelHostOptions("Tool"));
        w.Show(); w.Activate(); Ui.Pump();
        try
        {
            w.KeyPressQwerty(PhysicalKey.Q, RawInputModifiers.None);
            w.KeyPressQwerty(PhysicalKey.Q, RawInputModifiers.Control | RawInputModifiers.Shift);
            Assert.Equal(0, asked);
            w.KeyPressQwerty(PhysicalKey.Q, RawInputModifiers.Control);
            Assert.Equal(1, asked);
        }
        finally { WindowService.CloseProgramKey = null; w.Close(); }
    });
}
