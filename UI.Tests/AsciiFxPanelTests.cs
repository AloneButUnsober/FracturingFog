// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System.Text.Json;
using System.Windows.Input;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

using FracturingFog.Hosting;
using FracturingFog.Imaging;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.Services;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.UI.Avalonia.Views;
using FracturingFog.ViewState;

using Xunit;

namespace FracturingFog.UI.Tests;

/// <summary>#2499: the ASCII FX panel and its presets.</summary>
public class AsciiFxPanelTests
{
    private static string StoreFile => Path.Combine(FracturingFog.Abstractions.AppDataPaths.Root, AsciiFxPresetStore.FileName);

    private sealed class Rig : IDisposable
    {
        public readonly AsciiFxPanelViewModel Vm;
        public readonly PanelHostWindow Window;

        public Rig(double width = 400)
        {
            File.Delete(StoreFile);
            AsciiFxPresetStore.Instance.Load();
            Vm = new AsciiFxPanelViewModel();
            Window = AsciiFxPanelView.CreateWindow(Vm);
            Window.Width = width;
            Window.Show();
            Ui.Pump();
        }

        public T[] All<T>() where T : Visual => Window.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible).ToArray();
        public string[] Texts() => All<TextBlock>().Where(t => t.Bounds.Height > 0).Select(t => t.Text ?? "").ToArray();
        public AsciiFxRow Row(string name) => Vm.Groups.SelectMany(g => g.Rows).Single(r => r.Effect.Name == name);
        public string[] Shown() => Vm.Groups.SelectMany(g => g.Rows).Where(r => r.IsShown).Select(r => r.Effect.Name).ToArray();
        public T Named<T>(string name) where T : Control => All<T>().Single(c => AutomationProperties.GetName(c) == name);
        public void Dispose() { Window.Close(); File.Delete(StoreFile); AsciiFxPresetStore.Instance.Load(); }
    }

    private static string Json(AsciiFxSettings fx) => JsonSerializer.Serialize(fx);

    [Fact]
    public void Every_Setting_Of_The_Panel_Has_A_Row_That_Moves_It() => Ui.Run(() =>
    {
        using var r = new Rig();
        Assert.Equal(28, AsciiFxCatalog.EffectCount);
        // Precondition: the table names every switch there is.
        var switches = typeof(AsciiFxSettings).GetProperties().Where(p => p.PropertyType == typeof(bool) && p.CanWrite && p.Name != "TransitionLoop").Select(p => p.Name);
        Assert.Equal(switches.Order(), AsciiFxCatalog.Rows.Where(x => x.Switch != null).Select(x => x.Switch!).Order());
        foreach (var row in r.Vm.Groups.SelectMany(g => g.Rows))
        {
            string before = Json(r.Vm.Snapshot());
            if (row.HasSwitch) { row.IsOn = true; Assert.True(row.Effect.IsOn(r.Vm.Snapshot())); }
            if (row.HasValue)
            {
                row.Value = row.Effect.Max;
                Assert.Equal(row.Effect.Max, Convert.ToDouble(typeof(AsciiFxSettings).GetProperty(row.Effect.Value!)!.GetValue(r.Vm.Snapshot())), 9);
            }
            Assert.NotEqual(before, Json(r.Vm.Snapshot()));
        }
        Assert.Equal("ASCII FX · 28 of 28 on", r.Window.Title);
        ((ICommand)r.Vm.ClearCommand).Execute(null);
        Assert.Equal(Json(new AsciiFxPanelViewModel().Snapshot()), Json(r.Vm.Snapshot()));
        Assert.False(r.Vm.Snapshot().AnyEnabled);
    });

    [Fact]
    public void A_Preset_Reaches_The_Effects_Whole() => Ui.Run(() =>
    {
        using var r = new Rig();
        foreach (var p in AsciiFxPresets.All)
        {
            var fx = new AsciiFxSettings();
            p.Apply(fx);
            r.Vm.SelectedPreset = p.Name;
            Assert.Equal(Json(fx), Json(r.Vm.Snapshot()));   // Amber Terminal was green
            Assert.Equal(p.Name, r.Vm.SelectedPreset);
        }
    });

    [Fact]
    public void The_List_Says_Whose_Effects_These_Are() => Ui.Run(() =>
    {
        using var r = new Rig();
        var box = r.Named<ComboBox>("Preset");
        box.SelectedItem = "Matrix";
        Ui.Pump();
        Assert.True(r.Vm.MatrixRain);
        r.Vm.MatrixRainDensity = 0.5;
        Ui.Pump();
        Assert.Equal((null, null), (r.Vm.SelectedPreset, box.SelectedItem));   // Custom
        Assert.True(r.Vm.MatrixRain);   // the empty list did not clear it
        box.SelectedItem = "Matrix";    // can be chosen again
        Ui.Pump();
        Assert.Equal((0.9, "Matrix"), (r.Vm.MatrixRainDensity, r.Vm.SelectedPreset));
        r.All<Button>().Single(b => b.Content as string == "All off").Command!.Execute(null);
        Ui.Pump();
        Assert.Equal("None", box.SelectedItem);
    });

    [Fact]
    public void Own_Presets_Are_Saved_Replaced_And_Deleted() => Ui.Run(() =>
    {
        using var r = new Rig();
        var box = r.Named<ComboBox>("Preset");
        r.Vm.SelectedPreset = "Amber Terminal";
        r.Vm.Bloom = true;
        Assert.Equal("", r.Vm.SuggestedPresetName);
        Assert.Contains("needs a name", r.Vm.SavePreset(" "));
        Assert.Contains("built-in", r.Vm.SavePreset("matrix"));
        Assert.Null(r.Vm.SavePreset(" Amber glow "));
        Ui.Pump();
        Assert.Equal(("Amber glow", "Amber glow"), (box.SelectedItem, r.Vm.SuggestedPresetName));
        Assert.Contains(r.All<Button>(), b => b.Content as string == "Delete…");

        // From the file, with the colour that has no control.
        ((ICommand)r.Vm.ClearCommand).Execute(null);
        AsciiFxPresetStore.Instance.Load();
        var again = new AsciiFxPanelViewModel { SelectedPreset = "Amber glow" };
        Assert.Equal((true, (byte)255, (byte)176, (byte)0), (again.Snapshot().Bloom, again.Snapshot().MonochromeR, again.Snapshot().MonochromeG, again.Snapshot().MonochromeB));

        r.Vm.SelectedPreset = "Amber glow";
        r.Vm.BloomStrength = 1.5;
        Assert.Null(r.Vm.SavePreset("amber GLOW"));
        Assert.Equal(("Amber glow", 1.5), (AsciiFxPresetStore.Instance.Own.Single().Name, AsciiFxPresetStore.Instance.Own[0].Settings.BloomStrength));

        Ui.Pump();
        string look = Json(r.Vm.Snapshot());
        ((ICommand)r.Vm.DeletePresetCommand).Execute(null);
        Ui.Pump();
        Assert.Empty(AsciiFxPresetStore.Instance.Own);
        Assert.Equal((null, look), (box.SelectedItem, Json(r.Vm.Snapshot())));
        Assert.DoesNotContain("Amber glow", r.Vm.PresetNames);
        Assert.DoesNotContain(r.All<Button>(), b => b.Content as string == "Delete…");
    });

    [Fact]
    public void Find_And_Only_On() => Ui.Run(() =>
    {
        using var r = new Rig();
        r.Named<TextBox>("Find effect").Text = "ripple";
        Ui.Pump();
        Assert.Equal(["Wave / ripple"], r.Shown());
        Assert.Contains("Wave / ripple", r.Texts());      // its group was closed
        r.Vm.Find = "colour";
        Assert.Equal(10, r.Shown().Length);                // a group: its effects and their settings
        r.Vm.Find = "xyz";
        Ui.Pump();
        Assert.Contains("No effect has \"xyz\" in its name.", r.Texts());
        r.Vm.Find = "";
        r.Vm.OnlyOn = true;
        Ui.Pump();
        Assert.Contains("No effect is on.", r.Texts());

        r.Vm.Quantize = true;
        r.Vm.Crt = true;
        Ui.Pump();
        Assert.Equal(["Quantize", "Snap to ANSI-16", "CRT scanlines"], r.Shown());
        Assert.Contains("CRT scanlines", r.Texts());
        Assert.Contains("Only on (2)", r.All<ToggleButton>().Select(b => b.Content));
        r.Vm.Crt = false;
        Assert.Contains("CRT scanlines", r.Shown());       // not from under the mouse
        r.Vm.OnlyOn = false;
        r.Vm.OnlyOn = true;
        Assert.DoesNotContain("CRT scanlines", r.Shown());
        r.Vm.OnlyOn = false;
        Ui.Pump();
        Assert.Equal((true, false), (r.Vm.Groups[1].IsOpen, r.Vm.Groups[3].IsOpen));   // as before
    });

    [Fact]
    public void A_Row_Has_A_Switch_A_Slider_And_A_Field() => Ui.Run(() =>
    {
        using var r = new Rig();
        r.Vm.Groups[4].IsOpen = true;
        Ui.Pump();
        var snap = r.Named<ToggleSwitch>("Snap to ANSI-16");
        Assert.False(snap.IsEffectivelyEnabled);
        r.Named<ToggleSwitch>("Quantize").IsChecked = true;
        Ui.Pump();
        Assert.True(snap.IsEffectivelyEnabled && r.Vm.Quantize);
        Assert.Contains("1 on · 9", r.Texts());

        r.Named<UnclampedSlider>("Quantize, posterize, levels").Value = 6.4;
        Ui.Pump();
        Assert.Equal((6.0, 6m), (r.Vm.QuantizeLevels, r.Named<NumericUpDown>("Quantize, posterize, levels").Value!.Value));
        r.Named<NumericUpDown>("Hue cycle, degrees per second").Value = 33;
        Ui.Pump();
        Assert.Equal((33.0, 33.0), (r.Vm.HueCycleDegPerSec, r.Named<UnclampedSlider>("Hue cycle, degrees per second").Value));

        // One reveal time for both.
        Assert.False(r.Named<NumericUpDown>("Reveal time, seconds").IsEffectivelyEnabled);
        r.Vm.Typewriter = true;
        Ui.Pump();
        Assert.True(r.Named<NumericUpDown>("Reveal time, seconds").IsEffectivelyEnabled);

        // The glyph list follows the glyphs.
        var glyphs = r.Named<ComboBox>("Glyph set");
        glyphs.SelectedItem = "Dots";
        Assert.Equal(" ·:•●", r.Vm.SwapRamp);
        r.Vm.SwapRamp = "ab";
        Ui.Pump();
        Assert.Equal("Custom…", glyphs.SelectedItem);
        r.Named<TextBox>("Glyphs from dark to light").Text = " 01";
        Ui.Pump();
        Assert.Equal("Binary", glyphs.SelectedItem);
        glyphs.SelectedItem = "Custom…";
        Ui.Pump();
        Assert.Equal((" 01", "Custom…"), (r.Vm.SwapRamp, glyphs.SelectedItem));
    });

    [Fact]
    public void The_Toolbar_Has_The_Same_Switches_And_Presets() => Ui.Run(() =>
    {
        File.Delete(StoreFile);
        AsciiFxPresetStore.Instance.Load();
        var vs = new FractalViewState { FractalType = FractalType.Mandelbrot, Zoom = 1 };
        using var host = new FractalRenderHost(new PanelWidthTests.NullRenderer(), vs, 64, 36, ColorPalette.BuiltIns[0]);
        var shell = new ShellViewModel(host, new FracturingFog.Input.FractalInputController(vs), new HostColorThemeService(host), new HostHelpContentProvider());
        var raised = new List<string?>();
        shell.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        shell.AsciiFxHue = true;
        Assert.True(shell.FxPanel.HueCycle);
        shell.FxPanel.Clear();
        Assert.False(shell.AsciiFxHue);
        Assert.Null(shell.BuildAsciiFxSettings(0));
        shell.SelectedAsciiFxPreset = "CRT Monitor";
        Assert.Equal(0.14, shell.BuildAsciiFxSettings(0)!.CrtBarrel);
        Assert.Contains(nameof(shell.AsciiFxHue), raised);
        Assert.Contains(nameof(shell.SelectedAsciiFxPreset), raised);
        Assert.Same(shell.FxPanel.PresetNames, shell.AsciiFxPresetNames);
    });

    [Fact]
    public void Every_Width_Shows_Every_Control() => Ui.Run(() =>
    {
        using var r = new Rig();
        r.Vm.SelectedPreset = "Neon Bloom";
        r.Vm.Crt = r.Vm.Quantize = r.Vm.QuantizeTerminal16 = true;
        Assert.Null(r.Vm.SavePreset("Neon tube"));
        foreach (var g in r.Vm.Groups) g.IsOpen = true;
        foreach (double width in new[] { 360.0, 400, 760 })
        {
            r.Window.Width = width;
            r.Window.Height = 1240;
            Ui.Pump();
            if (Environment.GetEnvironmentVariable("FF_LAB_PICTURE") is { Length: > 0 } folder) r.Window.CaptureRenderedFrame()!.Save(Path.Combine(folder, $"asciifx-{width}.png"));
            foreach (var c in r.All<Control>().Where(c => c is Button or ComboBox or NumericUpDown or Slider or TextBox))
            {
                double x = c.TranslatePoint(default, r.Window)!.Value.X;
                Assert.True(x >= -0.5 && x + c.Bounds.Width <= width + 0.5, $"{AutomationProperties.GetName(c)} {(c as ContentControl)?.Content} at {width}: {x:0} + {c.Bounds.Width:0}");
            }
            foreach (var t in r.All<TextBlock>().Where(t => t.Classes.Contains("name")))
                Assert.True(t.Bounds.Width > 0 && t.Bounds.Height < 40 && t.TextLayout.WidthIncludingTrailingWhitespace <= t.Bounds.Width + 1, $"{t.Text} at {width}: {t.Bounds}");
            Assert.All(r.All<Slider>(), s => Assert.Equal(width >= 560 ? 150 : 76, s.GetVisualDescendants().OfType<Track>().Single().Bounds.Width, 8.0));
            foreach (var s in r.All<Slider>())
            {
                // The thumb whole, on the line of the field.
                var thumb = s.GetVisualDescendants().OfType<Thumb>().Single();
                var field = r.Named<NumericUpDown>(AutomationProperties.GetName(s)!);
                double Middle(Control c) => c.TranslatePoint(new Point(0, c.Bounds.Height / 2), r.Window)!.Value.Y;
                Assert.Equal(Middle(field), Middle(thumb), 1.5);
                double top = thumb.TranslatePoint(default, s)!.Value.Y;
                Assert.True(top >= 0 && top + thumb.Bounds.Height <= s.Bounds.Height, $"{AutomationProperties.GetName(s)}: thumb cut off");
            }
            Assert.All(r.All<Border>().Where(b => b.Classes.Contains("fxRow")), b => Assert.True(b.Bounds.Height < 40, $"row of {b.Bounds.Height}"));
            Assert.Equal(width >= 560, r.Texts().Contains("0.5 … 12"));
        }
        r.Vm.OnlyOn = true;
        r.Window.Width = 360; r.Window.Height = 480;
        Ui.Pump();
        if (Environment.GetEnvironmentVariable("FF_LAB_PICTURE") is { Length: > 0 } f) r.Window.CaptureRenderedFrame()!.Save(Path.Combine(f, "asciifx-only-on.png"));
    });
}
