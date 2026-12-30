// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System.Windows.Input;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;

using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.UI.Avalonia.Views;
using FracturingFog.ViewState;

using Xunit;

namespace FracturingFog.UI.Tests;

/// <summary>#2498: the ColorGen Editor on the code-editor shell.</summary>
public class ColorGenEditorTests
{
    private const string Red = "return rgb(1, 0, 0);", Blue = "return rgb(0, 0, 1);";

    private sealed class Rig : IDisposable
    {
        public readonly ColorGenEditorViewModel Vm;
        public readonly ColorGenEditorView View = new();
        public readonly Window Window;
        /// <summary>What went to the render, and the name that had to go.</summary>
        public readonly List<(ColorGenTheme Theme, string? Before)> Loads = new();
        public readonly List<string> Asked = new();
        public bool Answer = true;

        public Rig(double width = 1000)
        {
            File.Delete(Path.Combine(FracturingFog.Abstractions.AppDataPaths.Root, "sections.json"));
            File.Delete(Path.Combine(FracturingFog.Abstractions.AppDataPaths.Root, "drawers.json"));
            SectionsPanel.Reload();
            BottomDrawer.Reload();
            UserColorGenStore.Instance.Entries.Clear();
            UserColorGenStore.Instance.Save();
            Vm = new ColorGenEditorViewModel
            {
                SampleTheme = t => FracturingFog.Assets.ColorMapStrip.SampleArgb(InterpretedColorMap.TryCreate(t.Source, null, out _), 96),
                LoadTheme = (t, before) => { Loads.Add((t, before)); return null; },
                OtherThemeHas = n => n == "Fire",
                KnownCategories = ["Nature", "Ocean"],
            };
            Vm.ConfirmRequested += q => { Asked.Add(q); return Task.FromResult(Answer); };
            Window = new Window { Width = width, Height = 700, WindowDecorations = WindowDecorations.None, Content = View, DataContext = Vm };
            Window.Show();
            Ui.Pump();
        }

        public T[] All<T>() where T : Visual => ColorGenEditorTests.All<T>(Window);
        public string[] Texts() => All<TextBlock>().Where(t => t.Bounds.Height > 0).Select(t => t.Text ?? "").ToArray();

        public void Dispose() { Window.Close(); UserColorGenStore.Instance.Entries.Clear(); UserColorGenStore.Instance.Save(); }
    }

    private static T[] All<T>(Visual v) where T : Visual => v.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible).ToArray();

    [Fact]
    public void Every_Command_Has_A_Place() => Ui.Run(() =>
    {
        using var r = new Rig();
        var placed = r.All<Button>().Select(b => b.Command).Concat(r.View.More().Items.OfType<MenuItem>().Select(m => m.Command)).ToHashSet();
        var missing = typeof(ColorGenEditorViewModel).GetProperties().Where(x => typeof(ICommand).IsAssignableFrom(x.PropertyType))
            .Where(x => x.Name != nameof(r.Vm.ApplyFixCommand) && !placed.Contains((ICommand?)x.GetValue(r.Vm))).Select(x => x.Name).ToArray();
        Assert.True(missing.Length == 0, "no button or menu item: " + string.Join(", ", missing));
        Assert.Equal(DslLanguage.ColorGen, r.All<DslCodeEditor>().Single().Language);
    });

    [Fact]
    public void Nothing_Goes_To_The_Render_Until_An_Edit_Or_Apply() => Ui.Run(() =>
    {
        using var r = new Rig();
        Assert.Contains(r.Texts(), t => t.StartsWith("Not on the render yet"));
        Assert.Equal(96, r.Vm.Strip!.Length);   // but its colours show
        Thread.Sleep(600);
        Ui.Pump();
        Assert.Empty(r.Loads);

        r.Vm.Source = Red;
        for (int i = 0; i < 60 && r.Loads.Count == 0; i++) { Thread.Sleep(50); Ui.Pump(); }
        Assert.Equal((Red, null), (r.Loads.Single().Theme.Source, r.Loads[0].Before));
        Assert.Equal("", r.Vm.Banner);
        Assert.All(r.Vm.Strip!, c => Assert.Equal(0xFFFF0000, c));

        // Another name is the same theme: the list does not keep both.
        r.Vm.ThemeName = "Other";
        ((ICommand)r.Vm.ApplyCommand).Execute(null);
        Assert.Equal(("Other", "My Theme"), (r.Loads[^1].Theme.Name, r.Loads[^1].Before));
    });

    [Fact]
    public void A_Text_With_A_Problem_Stays_Here_And_Is_Mended() => Ui.Run(() =>
    {
        using var r = new Rig();
        r.Vm.AutoApply = false;
        var editor = r.All<DslCodeEditor>().Single();
        editor.Text = "let hue = smoth * 0.1;\nreturn hsv(hue, 1, clam(hue, 0, 1));";
        All<TextBox>(editor).First().Focus();
        r.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.Control);
        Ui.Pump();
        Assert.Empty(r.Loads);
        Assert.Contains("1:11", r.Texts());
        Assert.DoesNotContain(r.Texts(), t => t.Contains("Inputs: smooth"));   // the Language tab has them
        r.Window.KeyPressQwerty(PhysicalKey.Period, RawInputModifiers.Control);
        Ui.Pump();
        Assert.Contains("2:20", r.Texts());
        r.Window.KeyPressQwerty(PhysicalKey.Period, RawInputModifiers.Control);
        r.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.Control);
        Ui.Pump();
        Assert.Equal("let hue = smooth * 0.1;\nreturn hsv(hue, 1, clamp(hue, 0, 1));", r.Loads.Single().Theme.Source);
        Assert.Empty(r.Vm.Problems);

        // A name of the text itself is offered too, and every error has a place or none.
        Assert.Equal("hue", ColorGenEditorViewModel.ProblemOf("let hue = 1;\nreturn hsv(hur, 1, 1);", "Unknown identifier 'hur' at line 2, col 12. Inputs: x").Suggestion);
        r.Vm.Source = "let a = 1;";
        ((ICommand)r.Vm.ApplyCommand).Execute(null);
        Assert.Equal((0, "Program has no 'return' statement."), (r.Vm.Problems.Single().Line, r.Vm.Problems[0].Message));
        Assert.Contains("keeps the last theme", r.Vm.Banner);
        Assert.NotNull(r.Vm.Strip);
    });

    [Fact]
    public void Save_Rename_Copy_And_Open() => Ui.Run(() =>
    {
        using var r = new Rig();
        var store = UserColorGenStore.Instance;
        var renamed = new List<(string, string)>();
        r.Vm.Renamed += (a, b) => renamed.Add((a, b));
        r.Vm.AutoApply = false;
        r.Vm.Source = Red;
        r.Vm.ThemeName = "A";
        r.Vm.TrapShape = OrbitTrapShapeDef.Star;
        r.Vm.UseOutOfBounds = true;
        r.Vm.OutOfBoundsColor = Color.Parse("#202020");
        var category = r.All<ComboBox>().Single(c => c.IsEditable);
        category.Text = "Deep Sea";
        Ui.Pump();
        Assert.True(r.Vm.IsDirty);
        All<TextBox>(r.All<DslCodeEditor>().Single()).First().Focus();
        r.Window.KeyPressQwerty(PhysicalKey.S, RawInputModifiers.Control);
        Ui.Pump();
        var a = store.GetByName("A")!;
        Assert.Equal((Red, "Star", "FF202020", "Deep Sea"), (a.Source, a.TrapShape, a.OutOfBoundsColorArgb, a.Category));
        Assert.Equal(("A", false), (r.Vm.SelectedSavedName, r.Vm.IsDirty));
        Assert.Contains("Deep Sea", r.Vm.Categories);
        Assert.Empty(r.Loads);   // saving is not applying

        r.Vm.ThemeName = "B";
        Assert.Null(r.Vm.Save(null));
        Assert.Equal(["B"], store.Entries.Select(e => e.Name));
        Assert.Equal(("A", "B"), renamed.Single());

        Assert.Null(r.Vm.Save("C"));
        r.Vm.Source = Blue;
        Assert.Null(r.Vm.Save(null));
        Assert.Equal((Red, Blue), (store.GetByName("B")!.Source, store.GetByName("C")!.Source));
        r.Vm.ThemeName = "b";
        Assert.Equal("There is already a theme named \"B\".", r.Vm.Save(null));
        Assert.Equal(Red, store.GetByName("B")!.Source);

        // Another one: asked first, and "No" keeps the change and the name in the list.
        var names = r.All<ComboBox>().First(c => !c.IsEditable && ReferenceEquals(c.ItemsSource, r.Vm.SavedNames));
        r.Asked.Clear();
        r.Answer = false;
        names.SelectedItem = "B";
        Ui.Pump();
        Assert.Equal(("Drop the changes to \"C\"?", "C", "b"), (r.Asked.Single(), names.SelectedItem as string, r.Vm.ThemeName));
        r.Answer = true;
        names.SelectedItem = "B";
        Ui.Pump();
        Assert.Equal(("B", Red, "Deep Sea", false), (r.Vm.ThemeName, r.Vm.Source, category.Text, r.Vm.IsDirty));
        Assert.Equal(((int)OrbitTrapShapeDef.Star, true, Color.Parse("#202020")), (r.Vm.TrapShapeIndex, r.Vm.UseOutOfBounds, r.Vm.OutOfBoundsColor));

        ((ICommand)r.Vm.DeleteCommand).Execute(null);
        Ui.Pump();
        Assert.Equal(["C"], store.Entries.Select(e => e.Name));
        Assert.Null(names.SelectedItem);
        ((ICommand)r.Vm.NewCommand).Execute(null);
        Ui.Pump();
        Assert.Equal(("My Theme", "User", OrbitTrapShapeDef.Point, false), (r.Vm.ThemeName, r.Vm.Category, r.Vm.TrapShape, r.Vm.UseOutOfBounds));
    });

    [Fact]
    public void The_Form_Says_What_A_Setting_Cannot_Do() => Ui.Run(() =>
    {
        using var r = new Rig();
        Assert.Contains(r.Texts(), t => t.Contains("CPU only"));
        Assert.NotEqual("", r.Vm.TrapNote);
        r.Vm.Source = "return hsv(trap, 1, 1);";
        ((ICommand)r.Vm.ApplyCommand).Execute(null);
        Ui.Pump();
        Assert.Equal("", r.Vm.TrapNote);
        Assert.Contains(r.Texts(), t => t.Contains("which are 0 here"));
        Assert.Contains(r.Texts(), t => t.Contains("Warp turns the hue"));   // #523
        r.Vm.Source = "return hsv(smooth * 0.03 + warp, 1, 1);";
        ((ICommand)r.Vm.ApplyCommand).Execute(null);
        Ui.Pump();
        Assert.Contains(r.Texts(), t => t.Contains("reads warp"));
        r.Vm.ThemeName = "Fire";
        Ui.Pump();
        Assert.Contains(r.Texts(), t => t.StartsWith("Another theme has this name"));
    });

    [Fact]
    public void Every_Width_Shows_The_Source_And_The_Colours() => Ui.Run(() =>
    {
        using var r = new Rig();
        using var host = new FractalRenderHost(new PanelWidthTests.NullRenderer(), new FractalViewState { FractalType = FractalType.Mandelbrot, Zoom = 1 }, 64, 36, ColorPalette.BuiltIns[0]);
        r.Window.Content = null;
        var frame = new DockedRenderFrame(r.View, Guid.NewGuid().ToString("N"), host, null, () => null) { DataContext = r.Vm };
        r.Window.Content = frame;
        r.Vm.Source = "let hue = smooth * 0.02;\nreturn hsv(hue, 0.8, isInSet > 0.5 ? 0.2 : 1);";
        ((ICommand)r.Vm.ApplyCommand).Execute(null);
        try
        {
            Ui.Pump();
            r.All<BottomDrawer>().Single().Show("language");
            foreach (double width in new[] { 1700.0, 1080, 700, 380 })
            {
                r.Window.Width = width;
                Ui.Pump();
                if (Environment.GetEnvironmentVariable("FF_LAB_PICTURE") is { Length: > 0 } folder) r.Window.CaptureRenderedFrame()!.Save(Path.Combine(folder, $"colorgen-{width}.png"));
                Assert.True(r.All<DslCodeEditor>().Single().Bounds.Height > 100, $"no room for the source at {width}");
                var strip = r.All<Border>().Single(b => global::Avalonia.Automation.AutomationProperties.GetName(b) == "Colours of the theme");
                Assert.True(strip.Bounds.Width > 200 && strip.Background is LinearGradientBrush, $"no colours at {width}");
                foreach (var b in r.All<Button>().Where(b => b.Content is string).Cast<Control>().Concat(r.All<CheckBox>()).Concat(r.All<ComboBox>()))
                {
                    double x = b.TranslatePoint(default, r.Window)!.Value.X;
                    Assert.True(x >= -0.5 && x + b.Bounds.Width <= width + 0.5, $"{(b as ContentControl)?.Content} at {width}: {x:0} + {b.Bounds.Width:0}");
                }
            }
            if (Environment.GetEnvironmentVariable("FF_LAB_PICTURE") is { Length: > 0 } f)
            {
                All<Button>(r.View).Single(b => b.Content as string == "‹ Inspector").RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Ui.Pump();
                r.Window.CaptureRenderedFrame()!.Save(Path.Combine(f, "colorgen-380-theme.png"));
            }
        }
        finally { r.Window.Content = null; frame.Content = null; }
    });
}
