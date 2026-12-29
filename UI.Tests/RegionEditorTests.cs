// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.VisualTree;

using FracturingFog.Hosting;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.Rendering.Lighting;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.UI.Avalonia.Views;
using FracturingFog.ViewState;

using Xunit;

namespace FracturingFog.UI.Tests;

/// <summary>#2496: the Region Editor.</summary>
public class RegionEditorTests
{
    private static readonly string? Pictures = Environment.GetEnvironmentVariable("FF_LAB_PICTURE");

    private sealed class Editor : IDisposable
    {
        public readonly FractalViewState Live = new() { FractalType = FractalType.Mandelbrot, CenterX = -0.7, CenterY = 0.1, Zoom = 50 };
        public readonly HostColorThemeService Service;
        public readonly RegionEditorViewModel Vm;
        public readonly RegionEditorView View = new();
        public readonly Window Window;
        public readonly List<string> Asked = [];
        public readonly List<(string From, string Name, bool Copy)> Saves = [];
        public bool Yes;
        private readonly FractalRenderHost _host;
        private readonly List<string> _mine = [];

        public Editor(Action<FractalRegion>? shape = null, string? builtIn = null, double width = 1180, double height = 720)
        {
            _host = new(new PanelWidthTests.NullRenderer(), Live, 320, 200, ColorPalette.BuiltIns[0]);
            Service = new HostColorThemeService(_host);
            string name = builtIn ?? Add("Spiral arm", shape);
            Vm = new RegionEditorViewModel(Service, Service.GetRegionForEdit(name)!, () => Live) { LiveTheme = () => ColorPalette.GetStaticName(ColorPalette.BuiltIns[0]) };
            Vm.MessageRequested += (_, a) => { Asked.Add(a.Body); a.Confirmed = Yes; a.Completion.TrySetResult(true); };
            Vm.RegionSaved += (from, to, copy) => { Saves.Add((from, to, copy)); _mine.Add(to); Vm.LibraryChanged(); };
            Window = new Window { Width = width, Height = height, Content = View, DataContext = Vm };
            Window.Show();
            Ui.Pump();
        }

        public string Add(string name, Action<FractalRegion>? shape = null)
        {
            var r = new FractalRegion { Name = name, CenterX = -0.743643887037151, CenterXLo = 1.2345e-17, CenterY = 0.13182590420533, Zoom = 12345, Iterations = 1777, FractalType = FractalType.Mandelbrot, Description = "before" };
            shape?.Invoke(r);
            FractalRegionLibrary.Instance.RemoveUserRegion(name);
            Assert.True(FractalRegionLibrary.Instance.AddUserRegion(r));
            _mine.Add(name);
            return name;
        }

        public FractalRegion Stored(string name) => FractalRegionLibrary.Instance.FindByName(name)!;

        public void Dispose()
        {
            Window.Close();
            foreach (var n in _mine) FractalRegionLibrary.Instance.RemoveUserRegion(n);
            _host.Dispose();
        }
    }

    private static T[] All<T>(Visual v) where T : Visual => v.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible).ToArray();
    private static string[] Texts(Visual v) => All<TextBlock>(v).Where(t => t.Bounds.Height > 0).Select(t => t.Text ?? "").ToArray();
    private static T Named<T>(Visual v, string name) where T : Control => All<T>(v).Single(c => global::Avalonia.Automation.AutomationProperties.GetName(c) == name);
    private static void Shot(Window w, string name) { if (Pictures is { Length: > 0 }) w.CaptureRenderedFrame()!.Save(Path.Combine(Pictures, name + ".png")); }

    private static void Wait(Func<bool> until)
    {
        for (int i = 0; i < 400 && !until(); i++) { Thread.Sleep(20); Ui.Pump(); }
        Assert.True(until(), "it did not happen in 8 seconds");
    }

    [Fact]
    public void It_Shows_The_Stored_View_Beside_The_Current_One() => Ui.Run(() =>
    {
        using var e = new Editor();
        Wait(() => e.Vm.Picture != null);
        Assert.Equal(["Centre x", "Centre y", "Zoom", "Iterations"], e.Vm.View.Where(r => r.Differs).Select(r => r.Label));
        Assert.Contains("-0.743643887", e.Vm.View[1].Stored);
        Assert.Equal("12345", e.Vm.View[3].Stored);
        Assert.Contains(Texts(e.View), t => t == "● 50");

        // At the region nothing differs, down to the smallest part of the centre.
        Assert.True(e.Service.ApplyRegion("Spiral arm", e.Live));
        e.Vm.RefreshCurrent();
        Assert.False(e.Vm.ViewDiffers);
        e.Live.CenterXLo = 0;
        e.Vm.RefreshCurrent();
        Assert.Equal(["Centre x"], e.Vm.View.Where(r => r.Differs).Select(r => r.Label));
    });

    [Fact]
    public void A_Captured_View_Is_The_One_At_The_Click_And_Revert_Drops_It() => Ui.Run(() =>
    {
        using var e = new Editor();
        e.Vm.CaptureCurrentViewCommand.Execute().Subscribe();
        Assert.Equal("1 change", e.Vm.ChangeText);
        Assert.Equal("50", e.Vm.View[3].Stored);
        e.Vm.RevertCommand.Execute().Subscribe();
        Assert.False(e.Vm.HasChanges);
        Assert.Equal("12345", e.Vm.View[3].Stored);

        e.Vm.CaptureCurrentViewCommand.Execute().Subscribe();
        e.Live.Zoom = 900;   // the user goes on before saving
        Assert.True(e.Vm.Save(null));
        Assert.Equal(50, e.Stored("Spiral arm").Zoom);
        Assert.Equal("before", e.Stored("Spiral arm").Description);
    });

    [Fact]
    public void Save_Stays_Open_Renames_And_A_Copy_Leaves_The_Original() => Ui.Run(() =>
    {
        using var e = new Editor();
        Named<TextBox>(e.View, "Name").Text = "Spiral arm 2";
        Named<TextBox>(e.View, "Description").Text = "after";
        Assert.Equal("2 changes", e.Vm.ChangeText);
        Assert.True(e.Vm.Save(null));
        Ui.Pump();
        Assert.Null(FractalRegionLibrary.Instance.FindByName("Spiral arm"));
        Assert.Equal(("Spiral arm", "Spiral arm 2", false), e.Saves[0]);
        Assert.Equal("Spiral arm 2", Named<ComboBox>(e.View, "Region").SelectedItem);
        Assert.Equal((false, "Saved."), (e.Vm.HasChanges, e.Vm.Status));
        Assert.Contains("--region \"Spiral arm 2\"", Texts(e.View));

        Assert.False(e.Vm.Save("Spiral arm 2"));   // a copy needs a name of its own
        Assert.True(e.Vm.StatusIsWarning);
        Assert.True(e.Vm.Save("Spiral arm 3"));
        Assert.Equal((12345.0, 12345.0), (e.Stored("Spiral arm 2").Zoom, e.Stored("Spiral arm 3").Zoom));
        Assert.Equal("Spiral arm 3", e.Vm.SelectedRegion);
    });

    [Fact]
    public void A_BuiltIn_Region_Is_Saved_As_A_Copy() => Ui.Run(() =>
    {
        string built = FractalRegionLibrary.Instance.All.First(r => r.IsBuiltIn && r.FractalType == FractalType.Mandelbrot).Name;
        using var e = new Editor(builtIn: built);
        Assert.False(e.Vm.HasChanges);
        Assert.Contains(Texts(e.View), t => t.StartsWith("A built-in region"));
        e.Vm.Name = built;
        Assert.False(e.Vm.Save(null));   // the built-in has that name
        e.Vm.Name = "My own copy";
        Assert.True(e.Vm.Save(null));
        Assert.True(e.Stored(built).IsBuiltIn);
        Assert.False(e.Stored("My own copy").IsBuiltIn);
    });

    [Fact]
    public void Another_Region_Is_Taken_Only_After_A_Yes() => Ui.Run(() =>
    {
        using var e = new Editor();
        e.Add("Elsewhere");
        e.Vm.LibraryChanged();
        var pick = Named<ComboBox>(e.View, "Region");
        e.Vm.Description = "typed";
        pick.SelectedItem = "Elsewhere";
        Ui.Pump();
        Assert.Single(e.Asked);
        Assert.Equal(("Spiral arm", "typed"), (pick.SelectedItem, e.Vm.Description));
        e.Yes = true;
        pick.SelectedItem = "Elsewhere";
        Ui.Pump();
        Assert.Equal(("Elsewhere", "before"), (e.Vm.SelectedRegion, e.Vm.Description));
        pick.SelectedItem = "Spiral arm";   // nothing to lose: no question
        Ui.Pump();
        Assert.Equal(2, e.Asked.Count);
    });

    [Fact]
    public void Lighting_Is_One_Choice_With_The_Outcomes_Of_The_Two_Boxes() => Ui.Run(() =>
    {
        using var e = new Editor(r => { r.LightingOverride = LightingFxPresetData.FromFx(LightingFxData.CreateDefault()); r.LightingIsAuthoritative = true; });
        Assert.Equal(3, e.Vm.LightingChoices.Count);
        Assert.Equal(RegionEditorViewModel.SavedLighting, e.Vm.Lighting);
        Assert.True(e.Vm.Save(null));
        Assert.True(e.Stored("Spiral arm") is { LightingOverride: not null, LightingIsAuthoritative: true });   // untouched

        e.Vm.Lighting = RegionEditorViewModel.StockLighting;
        Assert.Contains("removes the lighting", e.Vm.LightingNote);
        Assert.True(e.Vm.Save(null));
        Ui.Pump();
        Assert.True(e.Stored("Spiral arm") is { LightingOverride: null, LightingIsAuthoritative: true });
        Assert.Equal([RegionEditorViewModel.LeaveLighting, RegionEditorViewModel.StockLighting], e.Vm.LightingChoices);
        Assert.Contains(All<RadioButton>(e.View), b => b.Content as string == RegionEditorViewModel.StockLighting && b.IsChecked == true);

        e.Vm.Lighting = RegionEditorViewModel.LeaveLighting;
        Assert.True(e.Vm.Save(null));
        Assert.True(e.Stored("Spiral arm") is { LightingOverride: null, LightingIsAuthoritative: false });
    });

    [Fact]
    public void Chosen_Themes_Keep_Their_Order_And_One_Can_Be_Put_First() => Ui.Run(() =>
    {
        using var e = new Editor();
        var names = e.Service.EnumerateThemeInfos(null).Select(i => i.Name).OrderByDescending(n => n, StringComparer.Ordinal).Take(3).ToArray();
        foreach (var n in names) e.Vm.Choose(n, true);
        e.Vm.ThemeUse = RegionEditorViewModel.OnlyChosen;
        Assert.Contains(names[0], e.Vm.ThemeNote);
        e.Vm.MakeFirstCommand.Execute(names[2]).Subscribe();
        e.Vm.RemoveThemeCommand.Execute(names[1]).Subscribe();
        Assert.True(e.Vm.Save(null));
        Ui.Pump();
        Assert.Equal([names[2], names[0]], e.Stored("Spiral arm").CuratedThemes!);
        Assert.True(e.Service.TryGetRegionCuratedThemeToApply("Spiral arm", out var set));
        Assert.Equal(names[2], set);

        // The filter finds a theme in a closed group; ticking it adds a chip.
        var other = e.Vm.Themes.First(r => r.IsHeader && !r.IsOpen).Group;
        e.Vm.ThemeFilter = other;
        Ui.Pump();
        var box = All<CheckBox>(e.View).First(c => c.DataContext is RegionThemeRow { IsChosen: false });
        string added = ((RegionThemeRow)box.DataContext!).Text;
        e.Vm.Choose(added, true);
        Ui.Pump();
        Assert.True(box.IsChecked);
        Assert.Contains(e.Vm.Chosen, c => c.Name == added);
    });

    [Fact]
    public void Auto_Start_Is_Offered_With_An_Animation_And_Written_Only_When_Off() => Ui.Run(() =>
    {
        using var e = new Editor(r => r.AnimationName = "Some motion");
        var box = Named<CheckBox>(e.View, "Starts by itself");
        Assert.True(box is { IsEnabled: true, IsChecked: true });
        Assert.True(e.Vm.Save(null));
        Assert.Null(e.Stored("Spiral arm").AutoStartAnimation);
        box.IsChecked = false;
        Assert.True(e.Vm.Save(null));
        Assert.False(e.Stored("Spiral arm").AutoStartAnimation);
        Assert.False(e.Service.GetRegionAutoStartAnimation("Spiral arm"));
        e.Vm.SelectedAnimation = "None";
        Ui.Pump();
        Assert.False(box.IsEnabled);
    });

    [Fact]
    public void A_Narrow_Window_Adds_A_Theme_From_The_Gallery() => Ui.Run(() =>
    {
        using var e = new Editor(width: 520);
        var overlay = new RenderOverlay { Usable = true };
        var main = new Window { Width = 1200, Height = 800, Content = overlay };
        main.Show();
        var panels = PickerPanels.Current = new PickerPanels(main, overlay, () => null, () => null, () => null);
        try
        {
            RegionThemesPicker.Attach(e.View, e.Service, () => FractalType.Mandelbrot);
            var add = All<Button>(e.View).Single(b => b.Content as string == "+ Add…");
            add.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Ui.Pump();
            var panel = panels.Away(PickerKind.RegionThemes, () => null);
            Assert.True(panel.IsOpen);
            var gallery = (ThemeGalleryViewModel)panel.Frame!.Page.DataContext!;
            string name = gallery.Cards[3].Selected.ThemeName, before = e.Service.GetActiveThemeName() ?? "";
            gallery.Apply(name);
            Ui.Pump();
            Assert.Equal([name], e.Vm.Chosen.Select(c => c.Name));
            Assert.Equal(before, e.Service.GetActiveThemeName() ?? "");   // the render keeps its theme
            Assert.False(panel.IsOpen);
        }
        finally { panels.Dispose(); PickerPanels.Current = null; main.Close(); }
    });

    [Theory]
    [InlineData(1180, 720)]
    [InlineData(920, 640)]
    [InlineData(520, 860)]
    [InlineData(340, 700)]
    public void Nothing_Is_Cut_Off(double width, double height) => Ui.Run(() =>
    {
        using var e = new Editor(r => { r.LightingOverride = LightingFxPresetData.FromFx(LightingFxData.CreateDefault()); r.EmbeddedWatermark = new WatermarkDef(); }, width: width, height: height);
        foreach (var n in e.Service.EnumerateThemeInfos(null).Select(i => i.Name).Take(4)) e.Vm.Choose(n, true);
        Wait(() => e.Vm.Picture != null);
        Ui.Pump();
        Shot(e.Window, "region-" + width);
        bool narrow = width < RegionEditorView.NarrowBelow;
        Assert.Equal(narrow, All<Button>(e.View).Any(b => b.Content as string == "+ Add…"));
        Assert.Equal(!narrow, All<TextBox>(e.View).Any(t => t.PlaceholderText == "Filter themes…"));
        foreach (var c in All<Control>(e.View).Where(c => c is Button or CheckBox or ComboBox or TextBox or SegChoice && c.FindAncestorOfType<ScrollBar>() == null))
        {
            double left = c.TranslatePoint(default, e.Window)!.Value.X;
            Assert.True(left >= -0.5 && left + c.Bounds.Width <= width + 0.5, $"{c} {(c as ContentControl)?.Content} {left}+{c.Bounds.Width}");
        }
        foreach (var t in All<TextBlock>(e.View).Where(t => t.TextTrimming == global::Avalonia.Media.TextTrimming.None && t.FindAncestorOfType<TextBox>() == null))
            Assert.True(t.DesiredSize.Width <= t.Bounds.Width + t.Margin.Left + t.Margin.Right + 1, $"\"{t.Text}\" needs {t.DesiredSize.Width}, has {t.Bounds.Width}");
    });
}
