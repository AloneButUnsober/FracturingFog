// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System.ComponentModel;
using System.Text.Json;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.VisualTree;

using FracturingFog.Inspector;
using FracturingFog.Models;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.UI.Avalonia.Views;

using Xunit;

namespace FracturingFog.UI.Tests;

/// <summary>#2436: number fields under Num.Kind, with real focus, keys and mouse.</summary>
public class NumFieldTests
{
    /// <summary>Counts every write that a field makes.</summary>
    private sealed class Model(double v) : INotifyPropertyChanged
    {
        private double _v = v;
        public int Writes;
        public double V { get => _v; set { Writes++; _v = value; PropertyChanged?.Invoke(this, new(nameof(V))); } }
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    private sealed class Form : IDisposable
    {
        public readonly Model M;
        public readonly NumericUpDown Field;
        public readonly TextBlock Label = new() { Text = "A label", Width = 120, HorizontalAlignment = HorizontalAlignment.Left };
        public readonly Button Other = new() { Content = "Other" };
        public readonly Window Window;
        public TextBox Box => Field.GetVisualDescendants().OfType<TextBox>().Single(b => b.Name == "PART_NumBox");
        public string? Text => Box.Text;

        public Form(double value, NumKind kind, string? format = null, double min = -1e20, double max = 1e20, double step = 1, bool exact = true)
        {
            M = new Model(value);
            Field = new NumericUpDown { Minimum = (decimal)min, Maximum = (decimal)max, Increment = (decimal)step };
            if (format != null) Field.FormatString = format;
            Num.SetKind(Field, kind);
            Num.SetScrub(Label, Field);
            Field.Bind(NumericUpDown.ValueProperty, new Binding(nameof(Model.V)) { Mode = BindingMode.TwoWay, Converter = exact ? Num.Exact : null });
            Window = new Window
            {
                Width = 500, Height = 200, DataContext = M,
                Content = new StackPanel { Children = { Label, Field, Other } },
            };
            Window.Show();
            Ui.Pump();
        }

        public void Focus(Control c) { c.Focus(NavigationMethod.Tab); Ui.Pump(); }
        public void Leave() => Focus(Other);
        public void Type(string text) { Focus(Box); Box.SelectAll(); Window.KeyTextInput(text); Ui.Pump(); }
        public void Key(PhysicalKey k, RawInputModifiers m = RawInputModifiers.None) { Window.KeyPressQwerty(k, m); Window.KeyReleaseQwerty(k, m); Ui.Pump(); }
        public void Dispose() { Window.Close(); Ui.Pump(); }
    }

    public static TheoryData<NumKind, string> KindsAndCultures()
    {
        var d = new TheoryData<NumKind, string>();
        foreach (var k in Enum.GetValues<NumKind>()) if (k != NumKind.None) { d.Add(k, "en-US"); d.Add(k, "de-DE"); }
        return d;
    }

    [Theory, MemberData(nameof(KindsAndCultures))]
    public void Looking_at_a_value_never_changes_it(NumKind kind, string culture) => Ui.Run(() =>
    {
        foreach (double v in new[] { 0.12345678901234567, -0.86602540378443865, 1.0 / 3, 32123456.789012345, 123456789, 1.2345678901234567e-9, 200000, 0 })
            foreach (bool exact in new[] { true, false })
            {
                using var f = new Form(v, kind, exact: exact);
                f.Focus(f.Box);
                f.Key(PhysicalKey.Enter);
                f.Leave();
                f.Focus(f.Box);
                f.Key(PhysicalKey.Escape);
                f.Window.MouseMove(f.Field.TranslatePoint(new Point(20, 10), f.Window)!.Value);
                f.Leave();
                Assert.Equal(0, f.M.Writes);
                Assert.Equal(v, f.M.V);
            }
    }, culture);

    [Theory, MemberData(nameof(KindsAndCultures))]
    public void Typing_back_the_full_text_gives_the_same_double(NumKind kind, string culture) => Ui.Run(() =>
    {
        foreach (double v in new[] { 0.12345678901234567, 1.2345678901234567e-9, 32123456.789012345 })
        {
            using var f = new Form(v, kind);
            f.Focus(f.Box);
            string full = f.Text!;
            f.Type("7");
            f.Key(PhysicalKey.Enter);
            Assert.Equal(7, f.M.V);
            f.Type(full);
            f.Leave();
            Assert.Equal(v, f.M.V);
        }
    }, culture);

    [Fact]
    public void Short_text_outside_and_every_digit_inside() => Ui.Run(() =>
    {
        using var f = new Form(32123456.5, NumKind.Sci);
        Assert.Equal("3.212e7", f.Text);
        f.Focus(f.Box);
        Assert.Equal("32123456.5", f.Text);
        f.Leave();
        Assert.Equal("3.212e7", f.Text);
        using var g = new Form(200000, NumKind.Big, "0");
        Assert.Equal("200 000", g.Text);
        g.M.V = 1.5e9;
        Ui.Pump();
        Assert.Equal("1.5e9", g.Text);
    });

    [Fact]
    public void Typing_is_taken_over_on_Enter_or_on_leaving_and_not_before() => Ui.Run(() =>
    {
        using var f = new Form(1, NumKind.Sci);
        f.Type("1e-8");
        Assert.Equal(0, f.M.Writes);
        f.Key(PhysicalKey.Enter);
        Assert.Equal((1, 1e-8), (f.M.Writes, f.M.V));
        f.Type("200 000");
        f.Leave();
        Assert.Equal((2, 200000.0), (f.M.Writes, f.M.V));
        f.Type("rubbish");
        f.Leave();
        f.Type(" ");
        f.Leave();
        f.Focus(f.Box); f.Box.SelectAll(); f.Key(PhysicalKey.Delete);
        Assert.Equal("", f.Text ?? "");
        f.Leave();
        Assert.Equal((2, 200000.0, "200 000"), (f.M.Writes, f.M.V, f.Text));
    });

    [Fact]
    public void Esc_brings_the_value_back_and_does_not_close_the_form() => Ui.Run(() =>
    {
        using var f = new Form(0.5, NumKind.Unit);
        int down = 0, up = 0;
        f.Window.KeyDown += (_, e) => { if (e.Key == Key.Escape && !e.Handled) down++; };
        f.Window.KeyUp += (_, e) => { if (e.Key == Key.Escape && !e.Handled) up++; };
        f.Type("0.9");
        f.Key(PhysicalKey.Escape);
        Assert.Equal(("0.5", 0, 0, 0), (f.Text, down, up, f.M.Writes));
        f.Key(PhysicalKey.Escape);   // nothing to undo: the form gets it
        Assert.Equal(1, up);
    });

    [Fact]
    public void Keys_and_wheel_step_and_stop_at_the_ends() => Ui.Run(() =>
    {
        using var f = new Form(5, NumKind.Short, min: 0, max: 20, step: 0.5);
        f.Focus(f.Box);
        f.Key(PhysicalKey.ArrowUp); Assert.Equal(5.5, f.M.V);
        f.Key(PhysicalKey.ArrowDown, RawInputModifiers.Shift); Assert.Equal(0.5, f.M.V);
        f.Key(PhysicalKey.ArrowUp, RawInputModifiers.Control); Assert.Equal(0.55, f.M.V);
        f.Key(PhysicalKey.ArrowDown, RawInputModifiers.Shift); Assert.Equal(0, f.M.V);
        var p = f.Field.TranslatePoint(new Point(20, 10), f.Window)!.Value;
        f.Window.MouseWheel(p, new Vector(0, 1)); Ui.Pump(); Assert.Equal(0.5, f.M.V);
        f.Window.MouseWheel(p, new Vector(0, 1), RawInputModifiers.Shift); Ui.Pump(); Assert.Equal(5.5, f.M.V);
        f.Leave();
        f.Window.MouseWheel(p, new Vector(0, 1)); Ui.Pump(); Assert.Equal(5.5, f.M.V);   // not in the field: the form scrolls
        f.Type("7"); f.Key(PhysicalKey.ArrowUp); Assert.Equal(7.5, f.M.V);
        f.Type("99"); f.Key(PhysicalKey.Enter); Assert.Equal(20, f.M.V);
    });

    [Fact]
    public void A_value_outside_the_range_is_not_pulled_in_by_a_step_away() => Ui.Run(() =>
    {
        using var f = new Form(50, NumKind.Short, min: 0, max: 20);
        f.Focus(f.Box);
        f.Key(PhysicalKey.ArrowUp);
        Assert.Equal((0, 50.0), (f.M.Writes, f.M.V));
        f.Key(PhysicalKey.ArrowDown);
        Assert.Equal(49, f.M.V);
    });

    [Fact]
    public void Dragging_the_label_changes_the_value_and_a_click_does_not() => Ui.Run(() =>
    {
        using var f = new Form(10, NumKind.Short, min: 0, max: 100);
        var p = f.Label.TranslatePoint(new Point(50, 5), f.Window)!.Value;
        f.Window.MouseDown(p, MouseButton.Left); f.Window.MouseMove(p + new Point(2, 0), RawInputModifiers.LeftMouseButton); f.Window.MouseUp(p + new Point(2, 0), MouseButton.Left); Ui.Pump();
        Assert.Equal(0, f.M.Writes);
        f.Window.MouseDown(p, MouseButton.Left); f.Window.MouseMove(p + new Point(40, 0), RawInputModifiers.LeftMouseButton); Ui.Pump();
        Assert.Equal(20, f.M.V);
        f.Window.MouseMove(p + new Point(-20, 90), RawInputModifiers.LeftMouseButton); Ui.Pump();   // back past the start, off the label
        Assert.Equal(5, f.M.V);
        f.Window.MouseUp(p + new Point(-20, 90), MouseButton.Left);
        f.Window.MouseMove(p + new Point(60, 0)); Ui.Pump();
        Assert.Equal(5, f.M.V);
    });

    [Fact]
    public void Widths_grow_to_one_and_a_half_and_then_the_text_gets_shorter() => Ui.Run(() =>
    {
        foreach (var (kind, width) in new[] { (NumKind.Unit, 64), (NumKind.Short, 84), (NumKind.Port, 84), (NumKind.Count, 96), (NumKind.Big, 120), (NumKind.Sci, 104) })
        {
            using var f = new Form(1, kind);
            Assert.Equal(width, f.Field.Bounds.Width);
            Assert.Equal(kind == NumKind.Count ? 2 : 0, f.Field.GetVisualDescendants().OfType<RepeatButton>().Count(b => b.IsEffectivelyVisible));
            f.Focus(f.Box);
            f.M.V = -0.12345678901234567;
            Ui.Pump();
            Assert.InRange(f.Field.Bounds.Width, width * 1.4, width * 1.5);
        }
        using var u = new Form(-123456.75, NumKind.Unit, "0.0000");
        Assert.True(u.Field.Bounds.Width <= 96);
        Assert.Contains("e5", u.Text);
        using var c = new Form(1, NumKind.Coord);
        Assert.True(c.Field.Bounds.Width > 400);
    });

    [Fact]
    public void Spinner_buttons_step_a_count() => Ui.Run(() =>
    {
        using var f = new Form(5, NumKind.Count, min: 0, max: 6);
        foreach (double y in new[] { 0.25, 0.25, 0.75 })
        {
            var p = f.Field.TranslatePoint(new Point(f.Field.Bounds.Width - 10, f.Field.Bounds.Height * y), f.Window)!.Value;
            f.Window.MouseDown(p, MouseButton.Left); f.Window.MouseUp(p, MouseButton.Left); Ui.Pump();
        }
        Assert.Equal((2, 5.0), (f.M.Writes, f.M.V));
    });

    [Fact]
    public void A_text_typed_for_one_object_does_not_go_to_the_next() => Ui.Run(() =>
    {
        using var f = new Form(5, NumKind.Short);
        f.Type("9");
        var next = new Model(1);
        f.Window.DataContext = next;
        Ui.Pump();
        f.Leave();
        Assert.Equal((0, 0, "1"), (f.M.Writes, next.Writes, f.Text));
    });

    [Fact]
    public void Unit_is_shown_and_left_out_while_editing() => Ui.Run(() =>
    {
        using var f = new Form(45, NumKind.Short);
        Num.SetUnit(f.Field, "°");
        Assert.Equal("45°", f.Text);
        f.Focus(f.Box);
        Assert.Equal("45", f.Text);
        f.Type("90°");
        f.Leave();
        Assert.Equal((90, "90°"), (f.M.V, f.Text));
    });
}

/// <summary>#2436: the views that already follow the rule, on the app's own settings.</summary>
public class NumFieldViewTests
{
    public static TheoryData<string, double> Views()
    {
        var d = new TheoryData<string, double>();
        foreach (var v in new[] { "user system", "lighting", "relief" }) { d.Add(v, 1000); d.Add(v, 520); }
        return d;
    }

    [Theory, MemberData(nameof(Views))]
    public void Every_number_follows_the_rule_and_visiting_it_changes_no_setting(string view, double width) => Ui.Run(() =>
    {
        var type = view switch { "user system" => FractalType.UserSystemBasins, "lighting" => FractalType.Mandelbulb, _ => FractalType.Mandelbrot };
        var p = new FractalParameters();
        var vm = new FractalParamsViewModel(type, p);
        Control form = view switch { "user system" => new ScrollViewer { Content = new UserSystemSectionsView() }, "lighting" => new LightingFxDialog(), _ => new Relief3DDialog() };
        var w = form as Window ?? new Window { Content = form };
        (w.Width, w.Height, w.DataContext) = (width, 900, vm);
        w.Show();
        Ui.Pump();
        w.GetVisualDescendants().OfType<UserSystemSectionsView>().FirstOrDefault()?.OpenAll(true);
        Ui.Pump();
        string before = JsonSerializer.Serialize(p);
        int seen = 0;
        var inspector = w.GetVisualDescendants().OfType<InspectorView>().FirstOrDefault();
        var sections = view switch { "lighting" => InspectorSchemas.LightingFx, "relief" => InspectorSchemas.Relief3D, _ => null };
        foreach (string key in sections?.Select(s => s.Key) ?? [""])
        {
            inspector?.RestorePanel(key, 0);
            Ui.Pump();
            foreach (var n in w.GetVisualDescendants().OfType<NumericUpDown>().Where(n => n.IsEffectivelyVisible).ToList())
            {
                seen++;
                Assert.NotEqual(NumKind.None, Num.GetKind(n));
                Assert.InRange(n.Bounds.Width, n.MinWidth, n.MaxWidth);
                var box = n.GetVisualDescendants().OfType<TextBox>().Single(b => b.Name == "PART_NumBox");
                Assert.True(NumText.TryParse(box.Text, out var v, Num.GetUnit(n)), $"{key}: {box.Text}");
                Assert.True(Math.Abs(v - n.Value!.Value) <= Math.Max(Math.Abs(n.Value.Value) * 0.01m, n.Increment), $"{key}: {n.Value} shows as {box.Text}");
                box.Focus(NavigationMethod.Tab);
                Ui.Pump();
                w.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            }
        }
        w.Close();
        Ui.Pump();
        Assert.True(seen >= (sections == null ? 6 : 30), $"{seen} fields");
        Assert.Equal(before, JsonSerializer.Serialize(p));
    }, "de-DE");
}
