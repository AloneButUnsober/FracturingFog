// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.VisualTree;

using FracturingFog.Hosting;
using FracturingFog.Imaging;
using FracturingFog.Input;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.Rendering;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.UI.Avalonia.Views;
using FracturingFog.ViewState;

using Xunit;

namespace FracturingFog.UI.Tests;

/// <summary>#2497: the Watermark Editor.</summary>
public class WatermarkEditorTests
{
    private static readonly string? Pictures = Environment.GetEnvironmentVariable("FF_LAB_PICTURE");
    private static UserWatermarkStore Store => UserWatermarkStore.Instance;

    private sealed class Screen : IFractalRenderer
    {
        public uint[] Shown = [];
        public void UpdateTexture(uint[] colorBuffer, int width, int height) => Shown = colorBuffer.AsSpan(0, width * height).ToArray();
        public void Render() { }
        public void Resize(int width, int height) { }
        public string RendererDescription => "test";
        public bool VSync { get; set; }
        public void Dispose() { }
    }

    private sealed class Editor : IDisposable
    {
        public readonly Screen Screen = new();
        public readonly FractalRenderHost Host;
        public readonly ShellViewModel Shell;
        public readonly WatermarkEditorView View = new();
        public readonly Window Window;
        public readonly List<string> Asked = [];
        public bool Yes;
        public WatermarkEditorViewModel Vm => Shell.WatermarkEditor!;

        public Editor(double width = 1120, double height = 680)
        {
            Store.Watermarks.Clear();
            Store.SaveWatermark(new WatermarkDef { Name = "Signature", Text = "Made with fog", HighlightColor = new RgbaDef(10, 20, 30, 200) });
            Store.SaveWatermark(new WatermarkDef { Name = "Facts", Text = "{region}, zoom {zoom}, {size}", Placement = WatermarkPlacement.Left, Justify = WatermarkJustify.Center, BackgroundColor = new RgbaDef(0x12, 0x12, 0x1E, 160) });
            Store.SaveWatermark(new WatermarkDef { Name = "Plain" });
            var vs = new FractalViewState { FractalType = FractalType.Mandelbrot, CenterX = -0.745, CenterY = 0.11, Zoom = 60 };
            Host = new(Screen, vs, 640, 360, ColorPalette.BuiltIns[0]);
            Shell = new ShellViewModel(Host, new FractalInputController(vs), new HostColorThemeService(Host), new HostHelpContentProvider(), assetSources: FracturingFog.Assets.AssetSourceRegistry.All());
            Shell.MessageRequested += (_, a) => { Asked.Add(a.Body); a.Confirmed = Yes; a.Completion.TrySetResult(true); };
            Host.Trigger();
            Wait(() => Host.SnapshotFrame(out _, out _).Length > 0 && Host.IsQuiescent);
            Shell.Main.SelectedCustomWatermarkName = "Signature";
            Shell.ShowWatermarkEditor();
            Window = new Window { Width = width, Height = height, Content = View, DataContext = Vm };
            Window.Show();
            Ui.Pump();
        }

        public void Dispose()
        {
            Window.Close();
            Shell.IsWatermarkEditorVisible = false;
            Host.Dispose();
            Store.Watermarks.Clear();
            Store.Save();
        }
    }

    private static T[] All<T>(Visual v) where T : Visual => v.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible).ToArray();
    private static T Named<T>(Visual v, string name) where T : Control => All<T>(v).Single(c => AutomationProperties.GetName(c) == name);

    private static void Wait(Func<bool> until)
    {
        for (int i = 0; i < 400 && !until(); i++) { Thread.Sleep(20); Ui.Pump(); }
        Assert.True(until(), "it did not happen in 8 seconds");
    }

    [Fact]
    public void The_List_Searches_And_Opens_Asking_Before_It_Drops_Changes() => Ui.Run(() =>
    {
        using var e = new Editor();
        var list = Named<ListBox>(e.View, "Saved watermarks");
        Assert.Equal(("Signature", "Made with fog"), (((WatermarkRow)list.SelectedItem!).Name, e.Vm.Text));
        e.Vm.Search = "zoom";   // the text counts too
        Assert.Equal(["Facts"], e.Vm.Rows.Select(r => r.Name));
        list.SelectedIndex = 0;
        Ui.Pump();
        Assert.Equal(("Facts", WatermarkPlacement.Left), (e.Vm.Name, e.Vm.Placement));
        e.Vm.Search = "";
        Assert.Equal("Facts", ((WatermarkRow)list.SelectedItem!).Name);

        e.Vm.Text = "typed";
        list.SelectedIndex = 0;
        Ui.Pump();
        Assert.Equal("Drop 1 change to \"Facts\"?", e.Asked.Single());
        Assert.Equal(("Facts", "typed"), (((WatermarkRow)list.SelectedItem!).Name, e.Vm.Text));
        e.Yes = true;
        list.SelectedIndex = 0;
        Ui.Pump();
        Assert.Equal("Made with fog", e.Vm.Text);
        Assert.Equal("", e.Vm.ChangeText);
    });

    [Fact]
    public void Another_Name_Renames_And_A_Copy_Leaves_The_Original() => Ui.Run(() =>
    {
        using var e = new Editor();
        Named<TextBox>(e.View, "Name").Text = "Autograph";
        Named<TextBox>(e.View, "Top text").Text = "after";
        Assert.Equal("2 changes", e.Vm.ChangeText);
        Assert.True(e.Vm.Save(null));
        Ui.Pump();
        Assert.Equal(["Autograph", "Facts", "Plain"], Store.EnumerateNames().Order());
        Assert.Equal("Autograph", e.Shell.Main.SelectedCustomWatermarkName);
        Assert.Equal("--watermark-name \"Autograph\"", e.Vm.CommandText);
        Assert.Equal("Autograph", ((WatermarkRow)Named<ListBox>(e.View, "Saved watermarks").SelectedItem!).Name);

        Assert.False(e.Vm.Save("plain"));      // taken, whatever the case of the letters
        Assert.True(e.Vm.StatusIsWarning);
        e.Vm.Name = "Facts";
        Assert.False(e.Vm.Save(null));
        Assert.Contains("{region}", Store.GetByName("Facts")!.Text);
        Assert.True(e.Vm.Save("Second"));
        Assert.Equal(("after", "after"), (Store.GetByName("Autograph")!.Text, Store.GetByName("Second")!.Text));

        // A new one takes a free name, and is not a batch argument before it is saved.
        e.Vm.NewBlankCommand.Execute().Subscribe();
        Assert.Equal(("My Watermark", "", false), (e.Vm.Name, e.Vm.CommandText, e.Vm.HasChanges));
        Assert.True(e.Vm.Save(null));
        e.Vm.NewBlankCommand.Execute().Subscribe();
        Assert.Equal("My Watermark 2", e.Vm.Name);
    });

    [Fact]
    public void An_Entry_That_Leaves_The_Library_Is_Kept_In_The_Form() => Ui.Run(() =>
    {
        using var e = new Editor();
        Store.Remove("Signature");
        e.Vm.RefreshWatermarkNames();
        Assert.Contains("no longer in the library", e.Vm.ChangeText);
        Assert.Equal(("Made with fog", ""), (e.Vm.Text, e.Vm.CommandText));
        Assert.True(e.Vm.Save(null));
        Assert.Equal("Made with fog", Store.GetByName("Signature")!.Text);

        // Changed elsewhere, untouched here: the form follows.
        Store.SaveWatermark(new WatermarkDef { Name = "Signature", Text = "elsewhere" });
        e.Vm.RefreshWatermarkNames();
        Assert.Equal("elsewhere", e.Vm.Text);

        e.Yes = true;
        e.Vm.DeleteCommand.Execute().Subscribe();
        Assert.False(Store.Exists("Signature"));
        Assert.Null(e.Vm.SelectedWatermark);
    });

    [Fact]
    public void Colours_Are_Typed_Or_Picked() => Ui.Run(() =>
    {
        using var e = new Editor();
        void Type(string field, string text)
        {
            var box = Named<TextBox>(e.View, field);
            box.Focus();
            box.Text = text;
            e.Window.KeyPressQwerty(global::Avalonia.Input.PhysicalKey.Enter, global::Avalonia.Input.RawInputModifiers.None);
        }
        Assert.Equal("#C80A141E", Named<TextBox>(e.View, "Highlight colour").Text);
        Type("Highlight colour", "e0f285");
        Assert.Equal((Color.FromRgb(0xE0, 0xF2, 0x85), "#E0F285"), (e.Vm.HighlightColor, Named<TextBox>(e.View, "Highlight colour").Text));
        Type("Text colour", "#80FFFFFF");       // the text has no opacity
        Assert.Equal("#FFFFFF", Named<TextBox>(e.View, "Text colour").Text);
        Type("Text colour", "blue-ish");
        Assert.Equal(("#FFFFFF", Colors.White), (Named<TextBox>(e.View, "Text colour").Text, e.Vm.TextColor));
        Assert.False(Named<TextBox>(e.View, "Background colour").IsEffectivelyEnabled);
        Named<CheckBox>(e.View, "Background").IsChecked = true;
        Assert.NotNull(e.Vm.BuildDef().BackgroundColor);
        Named<CheckBox>(e.View, "Highlight").IsChecked = false;
        Assert.Null(e.Vm.BuildDef().HighlightColor);
    });

    [Fact]
    public void Every_Edge_And_Justify_Can_Be_Chosen() => Ui.Run(() =>
    {
        using var e = new Editor();
        foreach (var edge in Enum.GetValues<WatermarkPlacement>())
        {
            Named<RadioButton>(e.View, edge + " edge").IsChecked = true;
            Ui.Pump();
            Assert.Equal(edge, e.Vm.Placement);
            var before = e.Vm.Justify;
            string[] words = edge is WatermarkPlacement.Left or WatermarkPlacement.Right ? ["Top", "Middle", "Bottom"] : ["Left", "Center", "Right"];
            var seg = Named<SegChoice>(e.View, "Justify");
            Assert.Equal(words, All<RadioButton>(seg).Select(b => b.Content as string));
            Assert.Equal(words[(int)before], All<RadioButton>(seg).Single(b => b.IsChecked == true).Content);   // kept over the other words
            for (int i = 0; i < 3; i++)
            {
                All<RadioButton>(seg)[i].IsChecked = true;
                Assert.Equal((WatermarkJustify)i, e.Vm.Justify);
            }
        }
    });

    // The picture on the screen, from the renderer itself, against the preview of the same watermark.
    [Fact]
    public void The_Preview_Is_What_The_Screen_Shows() => Ui.Run(() =>
    {
        using var e = new Editor();
        var seen = new List<uint[]>();
        foreach (var name in new[] { "Signature", "Facts", "Plain" })
        {
            Assert.True(e.Vm.OpenAsync(name).Result);
            Wait(() => e.Host.IsQuiescent);
            var on = e.Host.RenderWatermarkPreview(e.Vm.BuildDef(), WatermarkPreview.Screen, 4000, 4000, out int w, out int h)!;
            Assert.Equal((640, 360), (w, h));
            Wait(() => on.Zip(e.Screen.Shown).All(p => (p.First & 0xFFFFFF) == (p.Second & 0xFFFFFF)));
            Assert.True(seen.All(p => !p.SequenceEqual(on)));   // each has its own look
            seen.Add(on);
        }
        Assert.Equal((960, 540), Size(WatermarkPreview.Saved));
        Assert.Equal((960, 600), Size(WatermarkPreview.Sample));
        (int, int) Size(WatermarkPreview on) { e.Host.RenderWatermarkPreview(e.Vm.BuildDef(), on, 960, 600, out int w, out int h); return (w, h); }

        // In the form: another watermark and another frame give another picture.
        Wait(() => e.Vm.Picture != null);
        var picture = e.Vm.Picture;
        e.Vm.Text = "other";
        Wait(() => !ReferenceEquals(picture, e.Vm.Picture));
    });

    [Fact]
    public void The_Overlay_Is_Off_Again_When_Only_The_Editor_Turned_It_On() => Ui.Run(() =>
    {
        using var e = new Editor();
        Assert.True(e.Shell.Main.ShowWatermark);
        e.Vm.LivePreview = false;
        Assert.False(e.Shell.Main.ShowWatermark);
        e.Vm.LivePreview = true;
        Assert.Equal("Made with fog", e.Shell.Main.DraftWatermark?.Text);
        e.Shell.IsWatermarkEditorVisible = false;
        Assert.Equal((false, null), (e.Shell.Main.ShowWatermark, e.Shell.Main.DraftWatermark));

        e.Shell.Main.ShowWatermark = true;   // the user's own
        e.Shell.ShowWatermarkEditor();
        e.Shell.IsWatermarkEditorVisible = false;
        Assert.True(e.Shell.Main.ShowWatermark);

        e.Shell.Main.ShowWatermark = false;  // switched off while editing: typing does not turn it on again
        e.Shell.ShowWatermarkEditor();
        e.Shell.Main.ShowWatermark = false;
        e.Vm.Text = "more";
        Assert.False(e.Shell.Main.ShowWatermark);
    });

    [Theory]
    [InlineData(1120, 740)]
    [InlineData(880, 600)]
    [InlineData(520, 860)]
    [InlineData(340, 760)]
    public void Nothing_Is_Cut_Off(double width, double height) => Ui.Run(() =>
    {
        using var e = new Editor(width, height);
        Assert.True(e.Vm.OpenAsync("Facts").Result);
        e.Vm.Text = "Seahorse, zoom {zoom}";
        Wait(() => e.Vm.Picture != null);
        Ui.Pump();
        if (Pictures is { Length: > 0 }) e.Window.CaptureRenderedFrame()!.Save(Path.Combine(Pictures, $"watermark-{width}.png"));
        Assert.Equal(width >= WatermarkEditorView.NarrowBelow, All<ListBox>(e.View).Length == 1);
        foreach (var c in All<Control>(e.View).Where(c => c is Button or CheckBox or ComboBox or TextBox or SegChoice or RadioButton && c.FindAncestorOfType<ScrollBar>() == null))
        {
            double left = c.TranslatePoint(default, e.Window)!.Value.X;
            Assert.True(left >= -0.5 && left + c.Bounds.Width <= width + 0.5, $"{c} {(c as ContentControl)?.Content} {left}+{c.Bounds.Width}");
        }
        foreach (var t in All<TextBlock>(e.View).Where(t => t.TextTrimming == TextTrimming.None && t.FindAncestorOfType<TextBox>() == null))
            Assert.True(t.DesiredSize.Width <= t.Bounds.Width + t.Margin.Left + t.Margin.Right + 1, $"\"{t.Text}\" needs {t.DesiredSize.Width}, has {t.Bounds.Width}");
    });
}
