// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System.Reactive;
using System.Windows.Input;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;

using FracturingFog.Hosting;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.UI.Avalonia.Views;
using FracturingFog.ViewState;

using ReactiveUI;

using Xunit;

namespace FracturingFog.UI.Tests;

/// <summary>#2492: the Equation Studio, the editor of the User Equation type on the code-editor shell.</summary>
public class EquationStudioTests
{
    private static (Window Window, UserEquationView View, UserEquationViewModel Vm, FractalParameters P) Open(double width, FractalParameters? p = null)
    {
        File.Delete(Path.Combine(FracturingFog.Abstractions.AppDataPaths.Root, "sections.json"));
        File.Delete(Path.Combine(FracturingFog.Abstractions.AppDataPaths.Root, "drawers.json"));
        SectionsPanel.Reload();
        BottomDrawer.Reload();
        p ??= new FractalParameters { UserEquationSource = "z*z + c" };
        var vm = new UserEquationViewModel(p);
        var view = new UserEquationView();
        var w = new Window { Width = width, Height = 900, WindowDecorations = WindowDecorations.None, Content = view, DataContext = vm };
        w.Show();
        Ui.Pump();
        return (w, view, vm, p);
    }

    private static T[] All<T>(Visual v) where T : Visual => v.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible).ToArray();

    private static string[] Texts(Visual v) => All<TextBlock>(v).Where(t => t.Bounds.Height > 0).Select(t => t.Text ?? "").ToArray();

    private static EquationSectionsView Sections(UserEquationView v) => v.GetLogicalDescendants().OfType<EquationSectionsView>().Single();

    [Fact]
    public void Every_Command_Of_The_Old_Window_Has_A_Place() => Ui.Run(() =>
    {
        var (w, view, vm, _) = Open(1000);
        Sections(view).OpenAll(true);
        Ui.Pump();
        var placed = All<Button>(view).Select(b => b.Command).Concat(view.More().Items.OfType<MenuItem>().Select(m => m.Command)).ToHashSet();
        // Apply runs Compile & Load when CalcGen is on; the problem list and Ctrl+. run Apply fix.
        string[] others = [nameof(vm.HotLoadViaCalcGenCommand), nameof(vm.ApplyFixCommand)];
        var missing = typeof(UserEquationViewModel).GetProperties().Where(x => typeof(ICommand).IsAssignableFrom(x.PropertyType))
            .Where(x => !others.Contains(x.Name) && !placed.Contains((ICommand?)x.GetValue(vm))).Select(x => x.Name).ToArray();
        Assert.True(missing.Length == 0, "no button or menu item: " + string.Join(", ", missing));
        w.Close();
    });

    [Fact]
    public void The_Inspector_Writes_The_Parameters_And_Marks_What_Changed() => Ui.Run(() =>
    {
        var (w, view, vm, p) = Open(1000);
        var s = Sections(view);
        Assert.Equal(["Iteration", "View", "Rendering", "Newton"], s.Sections.Where(x => x.Card.IsVisible).Select(x => x.Title));
        Assert.False(s.IsOpen(s.Sections.Single(x => x.Title == "Newton")));
        Assert.Equal("not used", ((SectionHeader)s.Sections[^1].Header).Summary);
        Assert.DoesNotContain(s.Sections, s.IsChanged);

        var seed = All<TextBox>(s).Single(t => t.PlaceholderText?.StartsWith("0;") == true);
        seed.Text = "c";
        Ui.Pump();
        Assert.Equal("c", p.UserEquationSeed);
        var checks = All<CheckBox>(s).ToDictionary(c => ((TextBlock)c.Content!).Text!);
        checks.Single(c => c.Key.StartsWith("Skip Jacobian")).Value.IsChecked = true;
        Ui.Pump();
        Assert.True(p.UserEquationSkipJacobian);
        Assert.Equal(["Iteration", "Rendering"], s.Sections.Where(s.IsChanged).Select(x => x.Title));

        // Only the two rows that were changed are left, and all come back.
        int before = All<Control>(s).Length;
        s.ChangedOnly = true;
        Ui.Pump();
        Assert.Equal(["Iteration", "Rendering"], s.Sections.Where(x => x.Card.IsVisible).Select(x => x.Title));
        Assert.Single(All<TextBox>(s));
        Assert.Single(All<CheckBox>(s));
        s.ChangedOnly = false;
        Ui.Pump();
        Assert.Equal(before, All<Control>(s).Length);
        w.Close();
    });

    [Fact]
    public void Random_Numbers_And_Roots_Are_There_When_They_Count() => Ui.Run(() =>
    {
        var (w, view, vm, p) = Open(1000);
        var s = Sections(view);
        bool Shown(string title) => s.Sections.Single(x => x.Title == title).Card.IsVisible;
        Assert.False(Shown("Random numbers"));
        vm.Source = "rand(3)*z^2 + c";
        vm.TriggerCompile();
        Ui.Pump();
        Assert.True(Shown("Random numbers"));
        Assert.DoesNotContain("Colour by", Texts(s));
        vm.Samples = 16;
        Ui.Pump();
        Assert.Contains("Colour by", Texts(s));

        s.Open(s.Sections.Single(x => x.Title == "Newton"));
        Ui.Pump();
        Assert.DoesNotContain("Roots", Texts(s));
        All<TextBox>(s).Single(t => t.PlaceholderText?.StartsWith("(x^2") == true).Text = "(x^2 - 1)^2 + y^2";
        Ui.Pump();
        Assert.Contains("Roots", Texts(s));
        Assert.False(Shown("Random numbers"));
        Assert.Contains(Texts(view), t => t.StartsWith("Newton Φ is set"));
        w.Close();
    });

    [Fact]
    public void Keys_And_The_Problem_List_Work_From_The_Code() => Ui.Run(() =>
    {
        var (w, view, vm, p) = Open(1000);
        int compiles = 0, asked = 0;
        vm.CompileRequested += () => compiles++;
        vm.NamePromptRequested += _ => { asked++; return Task.FromResult<string?>(null); };
        vm.AutoApply = false;
        var editor = All<DslCodeEditor>(view).Single();
        editor.Text = "z*z + sni(z)";
        Ui.Pump();
        Assert.Equal("z*z + sni(z)", vm.Source);
        Assert.Contains(Texts(view), t => t.StartsWith("Edited"));
        All<TextBox>(editor).First().Focus();
        w.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.Control);
        Ui.Pump();
        Assert.Equal(1, compiles);
        Assert.Contains("1:7", Texts(view));
        Assert.Contains(All<Button>(view), b => b.Content as string == "Apply fix: sin");
        w.KeyPressQwerty(PhysicalKey.Period, RawInputModifiers.Control);
        Ui.Pump();
        Assert.Equal("z*z + sin(z)", vm.Source);
        w.KeyPressQwerty(PhysicalKey.S, RawInputModifiers.Control);
        w.KeyPressQwerty(PhysicalKey.S, RawInputModifiers.Control | RawInputModifiers.Shift);
        Ui.Pump();
        Assert.Equal(2, asked);
        w.Close();
    });

    [Fact]
    public void Every_Width_Shows_The_Equation_First_And_Cuts_Nothing_Off() => Ui.Run(() =>
    {
        using var host = new FractalRenderHost(new PanelWidthTests.NullRenderer(), new FractalViewState { FractalType = FractalType.Mandelbrot, Zoom = 1 }, 64, 36, ColorPalette.BuiltIns[0]);
        var vm = new UserEquationViewModel(new FractalParameters { UserEquationSource = "z*z + c" });
        var view = new UserEquationView();
        var frame = new DockedRenderFrame(view, Guid.NewGuid().ToString("N"), host, null, () => null) { DataContext = vm };
        var w = new Window { Width = 1700, Height = 900, WindowDecorations = WindowDecorations.None, Content = frame };
        w.Show();
        try
        {
            // With the Derived tab in front.
            Ui.Pump();
            All<BottomDrawer>(view).Single().Show("derived");
            foreach (double width in new[] { 1700.0, 1280, 700, 380 })
            {
                w.Width = width;
                Ui.Pump();
                if (Environment.GetEnvironmentVariable("FF_LAB_PICTURE") is { Length: > 0 } folder) w.CaptureRenderedFrame()!.Save(Path.Combine(folder, $"equation-{width}.png"));
                Assert.True(All<DslCodeEditor>(view).Length == 1, $"no equation at {width}");
                Assert.True(All<SelectableTextBlock>(view).Any(x => x.Text == "z + z"), $"no derivative at {width}");
                foreach (var b in All<Button>(view).Where(b => b.Content is string).Cast<Control>().Concat(All<CheckBox>(view)).Concat(All<ComboBox>(view)))
                {
                    double x = b.TranslatePoint(default, w)!.Value.X;
                    Assert.True(x >= -0.5 && x + b.Bounds.Width <= width + 0.5, $"{(b as ContentControl)?.Content} at {width}: {x:0} + {b.Bounds.Width:0}");
                }
            }
        }
        finally { w.Content = null; frame.Content = null; w.Close(); }
    });
}
