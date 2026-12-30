// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System.Windows.Input;

using Avalonia;
using Avalonia.Controls;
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

using Xunit;

namespace FracturingFog.UI.Tests;

/// <summary>#2493: the Sandbox editor on the code-editor shell, in its own window.</summary>
public class SandboxEditorTests
{
    private static (Window Window, SandboxView View, SandboxViewModel Vm, FractalParameters P) Open(double width, FractalParameters? p = null)
    {
        File.Delete(Path.Combine(FracturingFog.Abstractions.AppDataPaths.Root, "sections.json"));
        File.Delete(Path.Combine(FracturingFog.Abstractions.AppDataPaths.Root, "drawers.json"));
        SectionsPanel.Reload();
        BottomDrawer.Reload();
        p ??= new FractalParameters();
        var vm = new SandboxViewModel(p);
        var view = new SandboxView();
        var w = new Window { Width = width, Height = 700, WindowDecorations = WindowDecorations.None, Content = view, DataContext = vm };
        w.Show();
        Ui.Pump();
        return (w, view, vm, p);
    }

    private static T[] All<T>(Visual v) where T : Visual => v.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible).ToArray();

    private static string[] Texts(Visual v) => All<TextBlock>(v).Where(t => t.Bounds.Height > 0).Select(t => t.Text ?? "").ToArray();

    [Fact]
    public void Every_Command_Has_A_Place() => Ui.Run(() =>
    {
        var (w, view, vm, _) = Open(1000);
        var placed = All<Button>(view).Select(b => b.Command).Concat(view.More().Items.OfType<MenuItem>().Select(m => m.Command)).ToHashSet();
        var missing = typeof(SandboxViewModel).GetProperties().Where(x => typeof(ICommand).IsAssignableFrom(x.PropertyType))
            .Where(x => x.Name != nameof(vm.ApplyFixCommand) && !placed.Contains((ICommand?)x.GetValue(vm))).Select(x => x.Name).ToArray();
        Assert.True(missing.Length == 0, "no button or menu item: " + string.Join(", ", missing));
        Assert.Contains("In fractal list", All<CheckBox>(view).Select(c => c.Content as string));
        w.Close();
    });

    [Fact]
    public void The_Hidden_Settings_Show_And_Draw() => Ui.Run(() =>
    {
        // Set in the User Equation editor before: they act here too, and now they can be seen.
        var (w, view, vm, p) = Open(1000, new FractalParameters { EscapeRadius = 7 });
        int renders = 0, compiles = 0;
        vm.RenderRequested += () => renders++;
        vm.CompileRequested += () => compiles++;
        var s = view.GetLogicalDescendants().OfType<SandboxSectionsView>().Single();
        Assert.Equal(["Iteration"], s.Sections.Where(s.IsChanged).Select(x => x.Title));
        Assert.Equal("r 7", ((SectionHeader)s.Sections[0].Header).Summary);

        var bail = All<TextBox>(s).Single(t => t.PlaceholderText?.StartsWith("blank") == true);
        bail.Text = "abs(z - prevv) < 0.1";
        Ui.Pump();
        Assert.Contains(Texts(s), t => t.StartsWith("Not used: ") && t.Contains("prevv"));
        bail.Text = "re(z) > 50";
        All<CheckBox>(s).Single(c => c.Content is TextBlock { Text: { } x } && x.StartsWith("Replaces")).IsChecked = true;
        All<ComboBox>(s).Single().SelectedIndex = (int)EquationSmoothing.Measured;
        Ui.Pump();
        Assert.DoesNotContain(Texts(s), t => t.StartsWith("Not used"));
        Assert.Equal(("re(z) > 50", true, EquationSmoothing.Measured), (p.UserEquationBailoutCondition, p.UserEquationBailoutReplacesModulus, p.UserEquationSmoothing));
        Assert.Equal((4, 0), (renders, compiles));
        w.Close();
    });

    [Fact]
    public void A_Text_With_A_Problem_Does_Not_Reach_The_Renderer() => Ui.Run(() =>
    {
        var (w, view, vm, p) = Open(1000);
        int compiles = 0;
        vm.CompileRequested += () => compiles++;
        vm.AutoApply = false;
        var editor = All<DslCodeEditor>(view).Single();
        editor.Text = "z^3 + cos(z) + sni(c)";
        Ui.Pump();
        Assert.Contains(Texts(view), t => t.StartsWith("Edited"));
        All<TextBox>(editor).First().Focus();
        w.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.Control);
        Ui.Pump();
        Assert.Equal((0, "z*z + c"), (compiles, p.SandboxSource));
        Assert.Contains("1:16", Texts(view));
        Assert.Contains(Texts(view), t => t.StartsWith("⚠ The render keeps"));
        w.KeyPressQwerty(PhysicalKey.Period, RawInputModifiers.Control);
        w.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.Control);
        Ui.Pump();
        Assert.Equal((1, "z^3 + cos(z) + sin(c)", ""), (compiles, p.SandboxSource, vm.Banner));
        Assert.Empty(vm.Problems);
        w.Close();
    });

    [Fact]
    public void Typing_Renders_By_Itself_As_Before() => Ui.Run(() =>
    {
        var (w, _, vm, p) = Open(1000);
        int compiles = 0;
        vm.CompileRequested += () => compiles++;
        vm.Source = "z^4 + c";
        for (int i = 0; i < 60 && compiles == 0; i++) { Thread.Sleep(50); Ui.Pump(); }
        Assert.Equal((1, "z^4 + c"), (compiles, p.SandboxSource));
        w.Close();
    });

    [Fact]
    public void Save_Writes_The_Selected_One_And_Revert_Goes_Back() => Ui.Run(() =>
    {
        var store = SandboxEquationStore.Instance;
        const string a = "S2493_A", b = "S2493_B";
        try
        {
            store.SaveEquation(a, "z^3 + c");
            store.SaveEquation(b, "z^5 + c");
            var (w, _, vm, p) = Open(1000, new FractalParameters { SandboxName = a, SandboxSource = "z^3 + 2*c" });
            int asked = 0;
            vm.NamePromptRequested += _ => { asked++; return Task.FromResult<string?>(null); };
            Assert.True(vm.IsDirty);   // opened on a changed copy
            vm.Revert();
            Assert.Equal(("z^3 + c", a, false), (p.SandboxSource, p.SandboxName, vm.IsDirty));

            vm.Source = "z^6 + c";
            ((ICommand)vm.SaveSelectedCommand).Execute(null);
            Ui.Pump();
            Assert.Equal((0, "z^6 + c", a, false), (asked, store.GetByName(a)!.Source, vm.SelectedSavedName, vm.IsDirty));

            vm.SelectedSavedName = b;
            Assert.Equal(("z^5 + c", b, false), (p.SandboxSource, p.SandboxName, vm.IsDirty));
            Assert.Equal("z^6 + c", store.GetByName(a)!.Source);
            w.Close();

            (w, _, vm, _) = Open(1000);   // nothing selected: Save asks
            vm.NamePromptRequested += _ => { asked++; return Task.FromResult<string?>(null); };
            ((ICommand)vm.SaveSelectedCommand).Execute(null);
            Ui.Pump();
            Assert.Equal(1, asked);
            w.Close();
        }
        finally { store.Remove(a); store.Remove(b); }
    });

    [Fact]
    public void Every_Width_Shows_The_Equation_First_And_Cuts_Nothing_Off() => Ui.Run(() =>
    {
        using var host = new FractalRenderHost(new PanelWidthTests.NullRenderer(), new FractalViewState { FractalType = FractalType.Mandelbrot, Zoom = 1 }, 64, 36, ColorPalette.BuiltIns[0]);
        var view = new SandboxView();
        var frame = new DockedRenderFrame(view, Guid.NewGuid().ToString("N"), host, null, () => null) { DataContext = new SandboxViewModel(new FractalParameters()) };
        var w = new Window { Width = 1700, Height = 760, WindowDecorations = WindowDecorations.None, Content = frame };
        w.Show();
        try
        {
            Ui.Pump();
            All<BottomDrawer>(view).Single().Show("language");
            foreach (double width in new[] { 1700.0, 1080, 700, 380 })
            {
                w.Width = width;
                Ui.Pump();
                if (Environment.GetEnvironmentVariable("FF_LAB_PICTURE") is { Length: > 0 } folder) w.CaptureRenderedFrame()!.Save(Path.Combine(folder, $"sandbox-{width}.png"));
                Assert.True(All<DslCodeEditor>(view).Length == 1, $"no equation at {width}");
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
