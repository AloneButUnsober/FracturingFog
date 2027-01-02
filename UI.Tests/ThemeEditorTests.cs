// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System.Diagnostics;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

using FracturingFog.Hosting;
using FracturingFog.Models;
using FracturingFog.Pickers;
using FracturingFog.Render;
using FracturingFog.Rendering;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.Services;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.UI.Avalonia.Views;
using FracturingFog.ViewState;

using Xunit;

namespace FracturingFog.UI.Tests;

/// <summary>#2515: the theme editor's previews, favourites, delete and columns; the buttons on the User Bulb's picture.</summary>
public class ThemeEditorTests
{
    private static T[] All<T>(Visual v) where T : Visual => v.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible).ToArray();
    private static void Picture(Window w, string name) { if (Environment.GetEnvironmentVariable("FF_LAB_PICTURE") is { Length: > 0 } f) w.CaptureRenderedFrame()!.Save(Path.Combine(f, name + ".png")); }

    private sealed class Editor : IDisposable
    {
        public readonly FractalRenderHost Host = new(new PanelWidthTests.NullRenderer(), new FractalViewState { FractalType = FractalType.Mandelbrot, CenterX = -0.5, Zoom = 1 }, 320, 200, ColorPalette.BuiltIns[0]);
        public readonly HostColorThemeService Service;
        public readonly ColorThemeEditorViewModel Vm;
        public readonly Window Window;
        public readonly List<string> Went = [];

        public Editor(double width, string? theme = null)
        {
            Service = new HostColorThemeService(Host);
            Vm = new ColorThemeEditorViewModel(Service, theme, null);
            Vm.RegionRequested += (_, r) => Went.Add(r);
            var view = new ColorThemeEditorView();
            Window = new Window { Width = width, Height = 900, Content = new DockedRenderFrame(view, Guid.NewGuid().ToString("N"), Host, null, () => null), DataContext = Vm };
            Window.Show(); Ui.Pump();
        }

        public ThemePreviews Previews => All<ThemePreviews>(Window).Single();
        public void Dispose() { Window.Close(); Host.Dispose(); }
    }

    // Runs the timers as well, which Ui.Pump does not.
    private static void Until(Func<bool> done, double seconds = 20)
    {
        var clock = Stopwatch.StartNew();
        while (!done())
        {
            Assert.True(clock.Elapsed.TotalSeconds < seconds, "took too long");
            var frame = new DispatcherFrame();
            DispatcherTimer.RunOnce(() => frame.Continue = false, TimeSpan.FromMilliseconds(20));
            Dispatcher.UIThread.PushFrame(frame);
        }
        Ui.Pump();
    }

    // ── columns (#525) ──────────────────────────────────────────────────────

    [Theory]
    [InlineData(570)] [InlineData(700)] [InlineData(899)] [InlineData(900)] [InlineData(1200)] [InlineData(1500)] [InlineData(1700)]
    public void Nothing_Of_The_Settings_Is_Cut_At_Any_Width(int width) => Ui.Run(() =>
    {
        using var e = new Editor(width);
        foreach (bool lit in new[] { false, true })
        {
            e.Vm.IsPhong = lit; e.Vm.IsGradient = !lit; Ui.Pump();
            Picture(e.Window, $"theme-{width}-{(lit ? "phong" : "gradient")}");
            foreach (var t in All<TextBlock>(e.Window).Where(t => t.TextWrapping == global::Avalonia.Media.TextWrapping.NoWrap && t.TextTrimming == global::Avalonia.Media.TextTrimming.None && !string.IsNullOrEmpty(t.Text)))
                Assert.True(t.TextLayout.Width <= t.Bounds.Width + 1, $"'{t.Text}' is {t.TextLayout.Width:0} wide in {t.Bounds.Width:0}");
            // No box or button reaches over the edge of its column.
            foreach (var c in All<Control>(e.Window).Where(c => c is NumericUpDown or Button or ComboBox or TextBox && c.FindAncestorOfType<NumericUpDown>() is null && c.FindAncestorOfType<ComboBox>() is null))
            {
                var column = c.FindAncestorOfType<ScrollViewer>() as Control;
                if (column == null) continue;
                double right = c.TranslatePoint(new Point(c.Bounds.Width, 0), column)!.Value.X;
                Assert.True(right <= column.Bounds.Width + 1, $"{c.GetType().Name} {(c as ContentControl)?.Content} ends {right - column.Bounds.Width:0} past its column");
            }
        }
        // Under 900 the previews are under the settings.
        bool under = width < ColorThemeEditorView.ThreeColumnsFrom;
        if (width < 1500)
        {
            var kind = All<Control>(e.Window).Single(c => c.Name == "KindSection");
            Assert.Equal(under, Math.Abs(e.Previews.TranslatePoint(default, e.Window)!.Value.X - kind.TranslatePoint(default, e.Window)!.Value.X) < 1);
        }
    });

    [Fact]
    public void A_Dragged_Column_Keeps_Its_Width_And_Gives_Way_In_A_Narrow_Window() => Ui.Run(() =>
    {
        const string key = "ThemeEditor.LibraryFloating";
        double Library(Editor e) => All<Control>(e.Window).Single(c => c.Name == "LibraryPanel").FindAncestorOfType<Grid>()!.ColumnDefinitions[0].ActualWidth;
        try
        {
            using (var e = new Editor(1300))
            {
                Assert.Equal(250, Library(e));
                var split = All<GridSplitter>(e.Window).First();
                var at = split.TranslatePoint(new Point(2, 200), e.Window)!.Value;
                e.Window.MouseDown(at, MouseButton.Left); e.Window.MouseMove(at + new Point(60, 0), RawInputModifiers.LeftMouseButton); e.Window.MouseMove(at + new Point(120, 0), RawInputModifiers.LeftMouseButton);
                e.Window.MouseUp(at + new Point(120, 0), MouseButton.Left); Ui.Pump();
                Assert.InRange(Library(e), 360, 380);
                Assert.Equal(Library(e), DslEditorPrefsService.GetSize(key)!.Value, 1);
            }
            using (var e = new Editor(1300)) Assert.InRange(Library(e), 360, 380);
            using (var e = new Editor(570)) Assert.InRange(Library(e), 170, 240);   // the settings keep 330
        }
        finally { DslEditorPrefsService.SetSize(key, null); }
    });

    // ── previews ────────────────────────────────────────────────────────────

    [Fact]
    public void Three_Regions_Show_The_Edited_Theme_And_A_Click_Goes_There() => Ui.Run(() =>
    {
        using var e = new Editor(1200);
        Assert.NotNull(e.Previews.Live);
        var regions = e.Service.ThemePreviewRegions(e.Vm.CurrentTheme());
        Assert.True(regions.Count > 6);
        RegionFavourites.Set(regions[5], true);
        try
        {
            Until(() => !e.Previews.IsBusy);
            var shown = e.Previews.Shown;
            Assert.Equal(3, shown.Distinct().Count());
            e.Previews.OtherRegions();
            Until(() => !e.Previews.IsBusy);
            Assert.Equal(3, e.Previews.Shown.Count);
            Assert.NotEqual(shown, e.Previews.Shown);

            // An edit: the same regions in new colours.
            shown = e.Previews.Shown;
            object?[] before = [.. All<Image>(e.Previews).Select(i => i.Source)];
            foreach (var stop in e.Vm.Stops) stop.StopColor = global::Avalonia.Media.Colors.Gold;
            Until(() => !e.Previews.IsBusy && !All<Image>(e.Previews).Select(i => i.Source).SequenceEqual(before));
            Assert.Equal(shown, e.Previews.Shown);
            Picture(e.Window, "theme-previews");

            var button = All<Button>(e.Previews).First(b => b.IsEnabled);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));   // again, after the user has moved on
            Assert.Equal([shown[0], shown[0]], e.Went);
        }
        finally { RegionFavourites.Set(regions[5], false); }
    });

    [Fact]
    public void Starred_Regions_Come_First_And_A_Slow_One_Is_Left_Out() => Ui.Run(() =>
    {
        string star;
        using (var probe = new Editor(560 - 60)) star = probe.Service.ThemePreviewRegions(probe.Vm.CurrentTheme())[20];
        RegionFavourites.Set(star, true);
        var patience = ThemePreviews.Patience;
        try
        {
            using (var e = new Editor(1200))
            {
                Until(() => !e.Previews.IsBusy);
                Assert.Equal(star, e.Previews.Shown[0]);
            }
            ThemePreviews.Patience = TimeSpan.Zero;
            using (var e = new Editor(1200))
            {
                Until(() => !e.Previews.IsBusy);
                Assert.Empty(e.Previews.Shown);   // none is ready in no time; it ends all the same
            }
        }
        finally { ThemePreviews.Patience = patience; RegionFavourites.Set(star, false); }
    });

    [Fact]
    public void Previews_Rest_While_They_Cannot_Be_Seen() => Ui.Run(() =>
    {
        using var e = new Editor(1200);
        Until(() => !e.Previews.IsBusy);
        var p = e.Previews;
        e.Window.WindowState = WindowState.Minimized; Ui.Pump();
        e.Vm.Stops[0].StopColor = global::Avalonia.Media.Colors.Navy;
        var clock = Stopwatch.StartNew();
        Until(() => clock.ElapsedMilliseconds > 500);
        Assert.False(p.IsBusy);
        e.Window.WindowState = WindowState.Normal; Ui.Pump();
        Assert.True(p.IsBusy);   // what was missed is made now
    });

    // ── favourites ──────────────────────────────────────────────────────────

    [Fact]
    public void The_Star_Is_The_One_Of_The_Theme_Gallery() => Ui.Run(() =>
    {
        using var e = new Editor(1200);
        var toggle = All<ToggleButton>(e.Window).Single(t => t.Name == "FilterStar");
        var theme = e.Vm.LibraryThemes.First(t => ThemeFamilies.Split(t.Name).Marker != null);
        string family = ThemeFamilies.Split(theme.Name).Family;
        int kinds = e.Vm.LibraryThemes.Count(t => ThemeFamilies.Split(t.Name).Family == family);
        TextBlock[] Stars() => All<TextBlock>(e.Window).Where(t => t.Text is "★" or "☆" && t.FindAncestorOfType<StackPanel>()?.Name == "LibraryList").ToArray();
        try
        {
            Assert.DoesNotContain(Stars(), s => s.Text == "★");
            var search = All<TextBox>(e.Window).Single(t => t.Name == "LibrarySearch");
            search.Text = theme.Name; Ui.Pump();
            var star = Stars()[0];
            e.Window.MouseDown(star.TranslatePoint(new Point(8, 8), e.Window)!.Value, MouseButton.Left); Ui.Pump();
            Assert.Contains(family, PickerStateStore.Shared.Favourites(ThemeGalleryViewModel.PickerId));
            Assert.NotEqual(theme.Name, e.Vm.LoadedThemeName);   // the click did not open the theme
            search.Text = ""; toggle.IsChecked = true; toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Ui.Pump();
            Assert.Equal(kinds, Stars().Length);
            Assert.All(Stars(), s => Assert.Equal("★", s.Text));
        }
        finally { if (PickerStateStore.Shared.IsFavourite(ThemeGalleryViewModel.PickerId, family)) PickerStateStore.Shared.ToggleFavourite(ThemeGalleryViewModel.PickerId, family); }
    });

    // ── delete ──────────────────────────────────────────────────────────────

    [Fact]
    public void Only_An_Own_Theme_Is_Deleted_After_A_Yes_And_Its_Colours_Stay() => Ui.Run(() =>
    {
        using var e = new Editor(1200);
        bool yes = false; int asked = 0; var deleted = new List<string>();
        e.Vm.MessageRequested += (_, m) => { if (m.ExpectsConfirmation) asked++; m.Confirmed = yes; m.Completion.TrySetResult(true); };
        e.Vm.ThemeDeleted += (_, n) => deleted.Add(n);

        e.Vm.OpenTheme(e.Service.EnumerateThemeInfos(null)[0].Name); Ui.Pump();
        Assert.False(e.Vm.CanDelete);
        e.Vm.DeleteCommand.Execute().Subscribe(); Ui.Pump();
        Assert.Equal(0, asked);

        e.Vm.NewBlankCommand.Execute().Subscribe();
        e.Vm.Name = "Mine 2515";
        e.Vm.Stops[0].StopColor = global::Avalonia.Media.Colors.Teal;
        e.Vm.SaveCommand.Execute().Subscribe(); Ui.Pump();
        Assert.True(e.Vm.CanDelete);
        e.Vm.DeleteCommand.Execute().Subscribe(); Ui.Pump();
        Assert.Equal(1, asked);
        Assert.True(e.Service.ThemeExistsInLibrary("Mine 2515"));
        yes = true;
        e.Vm.DeleteCommand.Execute().Subscribe(); Ui.Pump();
        Assert.False(e.Service.ThemeExistsInLibrary("Mine 2515"));
        Assert.Equal(["Mine 2515"], deleted);
        Assert.DoesNotContain(e.Vm.LibraryThemes, t => t.Name == "Mine 2515");
        Assert.False(e.Vm.CanDelete);
        Assert.Equal(global::Avalonia.Media.Colors.Teal, e.Vm.Stops[0].StopColor);
        // Save puts it back.
        e.Vm.SaveCommand.Execute().Subscribe(); Ui.Pump();
        Assert.True(e.Service.ThemeExistsInLibrary("Mine 2515"));
        e.Service.DeleteTheme("Mine 2515");
    });

    // ── User Bulb ───────────────────────────────────────────────────────────

    [Fact]
    public void The_Buttons_On_The_Bulb_Show_And_Hide_And_Are_Remembered() => Ui.Run(() =>
    {
        using var host = new FractalRenderHost(new PanelWidthTests.NullRenderer(), new FractalViewState { FractalType = FractalType.UserBulb }, 320, 200, ColorPalette.BuiltIns[0]);
        Window Open(FractalParameters p)
        {
            var w = new Window { Width = 1600, Height = 900, Content = new DockedRenderFrame(new UserBulbView(), Guid.NewGuid().ToString("N"), host, null, () => null), DataContext = new UserBulbViewModel(p) };
            w.Show(); Ui.Pump();
            return w;
        }
        var p = new FractalParameters();
        var w = Open(p);
        ToggleButton Button(Window of, string text) => All<ToggleButton>(of).Single(t => t.Content as string == text);
        Assert.Empty(All<PointPad>(w));
        Assert.NotEmpty(All<AngleCompass>(w));
        Button(w, "Julia c").IsChecked = true; Button(w, "Light").IsChecked = false; Ui.Pump();
        Assert.Empty(All<AngleCompass>(w));
        var pad = All<PointPad>(w).Single();
        Assert.False(pad.IsEffectivelyEnabled);
        All<CheckBox>(w).Single(c => c.Content as string == "Julia mode (fix c)" && c.FindAncestorOfType<RenderMirrorView>() != null).IsChecked = true; Ui.Pump();
        Assert.True(p.UserBulbJuliaMode);
        var at = pad.TranslatePoint(pad.HandleAt(1, -0.5), w)!.Value;
        w.MouseDown(at, MouseButton.Left); w.MouseUp(at, MouseButton.Left); Ui.Pump();
        Assert.Equal(1, p.UserBulbJuliaCX, 1);
        Assert.Equal(-0.5, p.UserBulbJuliaCY, 1);
        double x = p.UserBulbJuliaCX;
        w.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None); Ui.Pump();
        Assert.Equal(x + 0.01, p.UserBulbJuliaCX, 6);
        Picture(w, "bulb-tools");
        // The timeline does not lie under the panel in the corner, docked, floating and docked again.
        var mirror = All<RenderMirrorView>(w).Single();
        for (int i = 0; i < 2; i++)
        {
            var timeline = (Control)mirror.BottomOverlay!;
            Assert.NotNull(((Border)timeline).Child);
            Assert.True(timeline.TranslatePoint(new Point(timeline.Bounds.Width, 0), w)!.Value.X < pad.FindAncestorOfType<Border>()!.TranslatePoint(default, w)!.Value.X);
            w.Width = 1000; Ui.Pump();
            Assert.Empty(All<RenderMirrorView>(w));
            w.Width = 1600; Ui.Pump();
        }
        w.Close();
        w = Open(new FractalParameters { UserBulbJuliaCX = 5 });
        Assert.Single(All<PointPad>(w));
        Assert.Empty(All<AngleCompass>(w));
        Assert.Equal(5, All<PointPad>(w).Single().X);   // out of the square: left as it is
        Button(w, "Julia c").IsChecked = false; Button(w, "Light").IsChecked = true;
        w.Close();
    });

    [Fact]
    public void The_Statistics_Have_A_Second_Line_When_Steps_Were_Counted() => Ui.Run(() =>
    {
        Assert.Equal("12 ms · 640×400 · 30 fps", UserBulbView.StatsText(12, 640, 400, 30, null));
        Assert.Equal("12 ms · 640×400 · 30 fps\n11.5 steps a ray · 2.5 % ran out of steps", UserBulbView.StatsText(12, 640, 400, 30, new MarchStats(1000, 11500, 25)));
    }, "de-DE");
}
