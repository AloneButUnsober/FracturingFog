// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;

using FracturingFog.Hosting;
using FracturingFog.Input;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.Tools.FormRegression;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.Services;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.UI.Avalonia.Views;
using FracturingFog.ViewState;

using PaletteBuilder.Services;
using PaletteBuilder.Views;

using Xunit;

namespace FracturingFog.UI.Tests;

/// <summary>#2516: names for screen readers, the order of Tab, texts that cannot be used, and the contrast matrix.</summary>
public class AccessibilityTests
{
    private static T[] All<T>(Visual v) where T : Visual => v.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible).ToArray();

    // ── names ───────────────────────────────────────────────────────────────

    /// <summary>Guard: give a new icon button a tooltip (its first sentence is read out), and a control
    /// with a help topic a text, a tooltip or a Help.Label.</summary>
    [Fact]
    public void Every_Button_And_Help_Target_Of_Every_Form_Has_A_Name()
    {
        Ui.Run(() =>
        {
            var shots = new FormShots(null, [], null);
            shots.DrawAll();
            Assert.True(shots.Forms.Count > 200);
            Assert.Empty(shots.Failures);
            Assert.True(shots.Unnamed.Count == 0, string.Join('\n', shots.Unnamed));
        }, seconds: 300);
    }

    [Fact]
    public void A_Name_Comes_From_Text_Label_Or_Tooltip_And_One_Set_By_Hand_Stays() => Ui.Run(() =>
    {
        Button B(object content, string? tip = null) { var b = new Button { Content = content }; if (tip != null) ToolTip.SetTip(b, tip); return b; }
        var dots = B("⋯", "Import or export. Or delete.\nMore");
        var words = B(new StackPanel { Children = { new TextBlock { Text = "●" }, new TextBlock { Text = "Record" } } }, "Tip");
        var hand = B("✕", "Tip"); AutomationProperties.SetName(hand, "Mine");
        var box = new CheckBox(); ToolTip.SetTip(box, "On = something else");
        Grid.SetColumn(box, 1);
        var row = B(new TextBlock { [!TextBlock.TextProperty] = new global::Avalonia.Data.Binding(".") });
        row.DataContext = "One";
        var plain = new Button { Content = "Save" };
        var w = new Window { Content = new StackPanel { Children = { dots, words, hand, row, plain, new Grid { ColumnDefinitions = new("*,*"), Children = { new TextBlock { Text = "Banded:" }, box } } } } };
        w.Show(); Ui.Pump();
        string? Name(Control c) => AutomationProperties.GetName(c);
        Assert.Equal(["Import or export", "Record", "Mine", "Banded", "One", null], new[] { dots, words, hand, box, row, plain }.Select(Name));
        ToolTip.SetTip(dots, "Something new"); row.DataContext = "Two"; Ui.Pump();
        Assert.Equal(["Something new", "Two"], new[] { dots, row }.Select(Name));
        w.Close();
    });

    // ── Tab ─────────────────────────────────────────────────────────────────

    // Where Tab goes from the first field until it comes round.
    private static List<(Control Control, Rect At)> Round(Window w)
    {
        var seen = new List<(Control, Rect)>();
        for (int i = 0; i < 60; i++)
        {
            w.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None); Ui.Pump();
            if (w.FocusManager?.GetFocusedElement() is not Control c || seen.Any(s => s.Item1 == c)) break;
            seen.Add((c, new Rect(c.TranslatePoint(default, w)!.Value, c.Bounds.Size)));
        }
        return seen;
    }

    [Theory]
    [InlineData("type", 980)] [InlineData("type", 400)] [InlineData("theme", 1040)] [InlineData("theme", 400)]
    public void Tab_Goes_Through_A_Picker_As_It_Is_Read(string which, double width) => Ui.Run(() =>
    {
        var vs = new FractalViewState { FractalType = FractalType.Mandelbrot, CenterX = -0.5, Zoom = 1 };
        using var host = new FractalRenderHost(new PanelWidthTests.NullRenderer(), vs, 64, 36, ColorPalette.BuiltIns[0]);
        var shell = new ShellViewModel(host, new FractalInputController(vs), new HostColorThemeService(host), new HostHelpContentProvider());
        shell.ThemeGallery.Open();
        var (kind, vm) = which switch { "type" => (PickerKind.Type, (object)shell.Main.TypePicker), "theme" => (PickerKind.Theme, shell.ThemeGallery), _ => throw new ArgumentException(which) };
        var w = new Window { Content = new PickerFrame(kind.Title, kind.Page()), Width = width, Height = kind.Full.Height, DataContext = vm };
        w.Show(); Ui.Pump();
        var round = Round(w);
        string list = string.Join('\n', round.Select(r => $"{r.Control.GetType().Name}#{r.Control.Name} {AutomationProperties.GetName(r.Control)} {(r.Control as ContentControl)?.Content} {r.At}"));
        w.Close();
        Assert.InRange(round.Count, 8, 25);   // not one stop for every card
        Assert.Equal("SearchBox", round[0].Control.Name);
        Assert.Equal(["PickerPin", "PickerFit", "PickerClose"], round.TakeLast(3).Select(r => r.Control.Name));
        // Each stop is to the right of the one before, or below it.
        for (int i = 1; i < round.Count - 3; i++)
            Assert.True(round[i].At.X >= round[i - 1].At.Right - 1 || round[i].At.Y >= round[i - 1].At.Bottom - 1, $"stop {i} goes back\n{list}");
    });

    // ── texts that cannot be used ───────────────────────────────────────────

    private static void Key(Window w, PhysicalKey k) { w.KeyPressQwerty(k, RawInputModifiers.None); w.KeyReleaseQwerty(k, RawInputModifiers.None); Ui.Pump(); }

    [Fact]
    public void A_Number_Field_Keeps_The_Focus_Until_The_Text_Is_A_Number_Or_Given_Up() => Ui.Run(() =>
    {
        var n = new NumericUpDown { Value = 1.5m, Minimum = 0, Maximum = 10 };
        Num.SetKind(n, NumKind.Short);
        var next = new Button { Content = "Next" };
        var w = new Window { Width = 400, Height = 200, Content = new StackPanel { Spacing = 20, Children = { n, next } } };
        bool closed = false;
        w.KeyUp += (_, e) => closed |= e.Key == global::Avalonia.Input.Key.Escape;
        w.Show(); Ui.Pump();
        var box = All<TextBox>(n).Single(t => t.Name == "PART_NumBox");
        void Type(string text) { n.Focus(); Ui.Pump(); box.Text = text; Ui.Pump(); }

        Type("1.5x");
        Key(w, PhysicalKey.Tab);
        Assert.True(box.IsFocused);
        Assert.Contains(InvalidInput.Class, box.Classes);
        Assert.Contains("Not a number", AutomationProperties.GetHelpText(box));
        Assert.Equal(1.5m, n.Value);
        if (Environment.GetEnvironmentVariable("FF_LAB_PICTURE") is { Length: > 0 } f) w.CaptureRenderedFrame()!.Save(Path.Combine(f, "invalid.png"));
        // Corrected: the mark goes, and so does the focus.
        box.Text = "2.5"; Ui.Pump();
        Assert.DoesNotContain(InvalidInput.Class, box.Classes);
        Key(w, PhysicalKey.Tab);
        Assert.True(next.IsFocused);
        Assert.Equal(2.5m, n.Value);
        // Esc: the old value, and the window does not take it for its own.
        Type("abc");
        Key(w, PhysicalKey.Tab); Key(w, PhysicalKey.Escape);
        Assert.False(closed);
        Assert.Equal("2.5", box.Text);
        Assert.DoesNotContain(InvalidInput.Class, box.Classes);
        Key(w, PhysicalKey.Tab);
        Assert.True(next.IsFocused);
        // The mouse is not held back; an empty field is not either.
        Type("abc");
        var at = next.TranslatePoint(new Point(5, 5), w)!.Value;
        w.MouseDown(at, MouseButton.Left); w.MouseUp(at, MouseButton.Left); Ui.Pump();
        Assert.True(next.IsFocused);
        Type("");
        Key(w, PhysicalKey.Tab);
        Assert.True(next.IsFocused);
        Assert.Equal(2.5m, n.Value);
        w.Close();
    });

    [Fact]
    public void A_Colour_Field_Does_The_Same() => Ui.Run(() =>
    {
        var c = new ColorField("Line", alpha: false) { Color = Colors.Teal };
        var next = new Button { Content = "Next" };
        var w = new Window { Width = 400, Height = 200, Content = new StackPanel { Children = { c, next } } };
        w.Show(); Ui.Pump();
        var box = All<TextBox>(c).Single();
        box.Focus(); box.Text = "#12"; Key(w, PhysicalKey.Tab);
        Assert.True(box.IsFocused);
        Key(w, PhysicalKey.Escape);
        Assert.Equal("#008080", box.Text);
        box.Text = "#123456"; Key(w, PhysicalKey.Tab);
        Assert.True(next.IsFocused);
        Assert.Equal(Color.Parse("#123456"), c.Color);
        w.Close();
    });

    // ── contrast matrix ─────────────────────────────────────────────────────

    [Fact]
    public void The_Contrast_Matrix_Is_Read_Without_Red_And_Green()
    {
        var all = Enum.GetValues<WcagPass>();
        foreach (var p in all)
        {
            var (back, text) = InspectorWindow.ContrastColours(p);
            var (b, t) = (Color.Parse(back), Color.Parse(text));
            // Blue for a pass, yellow (red and green alike) for a fail, no colour in between.
            Assert.True(p switch { WcagPass.Fail => b.R > b.B && b.R - b.G < 32, WcagPass.AALarge => b.R == b.G && b.G == b.B, _ => b.B > b.G && b.G > b.R });
            Assert.True(WcagContrast.RatioBetween(b.R, b.G, b.B, t.R, t.G, t.B) >= 4.5);
        }
        Assert.Equal(all.Length, all.Select(WcagContrast.Verdict).Distinct().Count());
    }
}
