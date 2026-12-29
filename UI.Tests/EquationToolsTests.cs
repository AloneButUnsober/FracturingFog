// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System.Windows.Input;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;

using FracturingFog.Export;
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

/// <summary>#2494: the Examples picker and the Equation Morph panel of the Equation Studio.</summary>
public class EquationToolsTests
{
    private static readonly string? Pictures = Environment.GetEnvironmentVariable("FF_LAB_PICTURE");

    /// <summary>A main window, a studio with its tools, and a render host that draws the small pictures.</summary>
    private sealed class Studio : IDisposable
    {
        public readonly FractalRenderHost Host = new(new PanelWidthTests.NullRenderer(), new FractalViewState { FractalType = FractalType.UserEquation, Zoom = 0.8 }, 320, 200, ColorPalette.BuiltIns[0]);
        public readonly RenderOverlay Overlay = new() { Usable = true };
        public readonly Window Main, Window;
        public readonly UserEquationViewModel Vm;
        public readonly FractalParameters P;
        public readonly UserEquationView View = new();
        public readonly EquationStudioTools Tools;
        public readonly PickerPanels Panels;
        public readonly List<string> Compiled = [];
        public readonly List<(double X, double Y, double Zoom)> Views = [];
        public string? CannotShow;

        public Studio(FractalParameters? p = null)
        {
            File.Delete(Path.Combine(FracturingFog.Abstractions.AppDataPaths.Root, "picker-places.json"));
            PickerPlaces.Reload();
            PickerViewModel.PictureRest = EquationMorphViewModel.Rest = TimeSpan.FromMilliseconds(5);
            Main = new Window { Width = 1400, Height = 900, WindowDecorations = WindowDecorations.None, Content = Overlay };
            Main.Show();
            PickerPanels.Current = Panels = new PickerPanels(Main, Overlay, () => null, () => null, () => null);
            Vm = new UserEquationViewModel(P = p ?? new FractalParameters());
            Vm.CompileRequested += () => Compiled.Add(P.UserEquationSource!);
            Vm.CookbookCentreRequested += (x, y, z) => Views.Add((x, y, z));
            var themes = new HostColorThemeService(Host);
            Tools = new EquationStudioTools(Vm,
                async (s, w, h, ct) => await Task.Run(() => themes.RenderEquationThumbnail(s.Parameters, s.CenterX, s.CenterY, s.Zoom, w, h, ct), ct) is { } px ? FractalParamsViewModel.ToBitmap(px, w, h) : null,
                () => "theme", m => m.Draw = async (source, ct) =>
                {
                    var req = EquationMorphVideo.Frame(Host.CreatePosterRequest(200, 124, false, "", ImageFileFormat.Png), source);
                    var px = await Task.Run(() => PosterRenderer.RenderDisplayPixels(req, ct, out _, out _), ct);
                    return FractalParamsViewModel.ToBitmap(px, 200, 124);
                }) { CannotShow = () => CannotShow };
            Window = new Window { Width = 1100, Height = 760, Content = View, DataContext = Vm };
            Tools.Attach(Window, View);
            Window.Show();
            Ui.Pump();
        }

        public PickerPanelHost Picker => Panels.Examples(() => null);
        public PickerViewModel PickerVm => (PickerViewModel)Picker.Frame!.Page.DataContext!;

        public void Dispose()
        {
            Window.Close();
            PickerPanels.Current = null;
            Panels.Dispose();
            Main.Close();
            Host.Dispose();
        }
    }

    private static T[] All<T>(Visual v) where T : Visual => v.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible).ToArray();
    private static string[] Texts(Visual v) => All<TextBlock>(v).Where(t => t.Bounds.Height > 0).Select(t => t.Text ?? "").ToArray();
    private static Button Named(Visual v, string text) => All<Button>(v).Single(b => b.Content as string == text);

    private static void Wait(Func<bool> until)
    {
        for (int i = 0; i < 400 && !until(); i++) { Thread.Sleep(20); Ui.Pump(); }
        Assert.True(until(), "it did not happen in 8 seconds");
    }

    private static void Click(Visual v, int times = 1)
    {
        var w = (Window)TopLevel.GetTopLevel(v)!;
        var p = v.TranslatePoint(new Point(v.Bounds.Width / 2, v.Bounds.Height / 2), w)!.Value;
        w.MouseMove(p);
        for (int i = 0; i < times && w.IsVisible; i++) { w.MouseDown(p, MouseButton.Left); if (w.IsVisible) w.MouseUp(p, MouseButton.Left); }
        Ui.Pump();
    }

    private static void Shot(Window w, string name) { if (Pictures is { Length: > 0 }) w.CaptureRenderedFrame()!.Save(Path.Combine(Pictures, name + ".png")); }

    [Fact]
    public void A_Click_Selects_An_Example_And_A_Double_Click_Uses_It() => Ui.Run(() =>
    {
        using var s = new Studio(new FractalParameters { UserEquationPotential = "x^2 + y^2" });
        Click(Named(s.View, "Examples…"));
        var win = s.Picker.Window!;
        Assert.False(s.Picker.OnPicture);
        Assert.Same(s.Window, win.Owner);
        Wait(() => s.PickerVm.DetailPicture != null);
        Shot(win, "examples");

        ListBoxItem Row(string title) => All<ListBoxItem>(win).Single(r => r.DataContext is PickerRowViewModel { Entry: { } e } && e.Title == title);
        s.PickerVm.Search = "ship";
        Ui.Pump();
        s.Compiled.Clear();
        Click(Row("Burning Ship"));
        Assert.Equal("Burning Ship", s.PickerVm.Detail!.Title);
        Assert.Empty(s.Compiled);
        Wait(() => s.PickerVm.DetailPicture != null);
        Shot(win, "examples-ship");
        var ship = EquationCookbook.Entries.Single(e => e.Name == "Burning Ship");
        Assert.Contains(ship.Description, Texts(win));
        Assert.Contains("Centre -0.45, -0.5 · zoom 0.7", Texts(win));

        Click(Row("Burning Ship"), 2);
        Assert.Equal((ship.DslSource, null), (s.P.UserEquationSource, s.P.UserEquationPotential));
        Assert.Equal([(-0.45, -0.5, 0.7)], s.Views);
        Assert.False(s.Picker.IsOpen);

        // An example that starts elsewhere than at 0 sets that too, and the next one takes it back.
        s.Vm.ApplyCookbookEntry(EquationCookbook.Entries.Single(e => e.Name.StartsWith("Newton")));
        Assert.Equal(("c", false), (s.P.UserEquationSeed, s.Vm.UseCalcGen));
        s.Vm.ApplyCookbookEntry(ship);
        Assert.Equal((null, true), (s.P.UserEquationSeed, s.Vm.UseCalcGen));
    });

    [Fact]
    public void A_Pinned_Picker_Changes_Nothing_While_You_Browse() => Ui.Run(() =>
    {
        using var s = new Studio();
        PickerPlaces.Set("examples", new PickerPlace { Pinned = true });
        Click(Named(s.View, "Examples…"));
        s.Compiled.Clear();
        for (int i = 0; i < 4; i++) s.PickerVm.MoveHighlight(1);
        for (int i = 0; i < 15; i++) { Thread.Sleep(20); Ui.Pump(); }
        Assert.Empty(s.Compiled);
        s.PickerVm.ChooseHighlighted();
        Ui.Pump();
        Assert.NotEmpty(s.Compiled);
        Assert.True(s.Picker.IsOpen);
        // Wanted for Morph now: it opens there, and fills in B instead of the editor.
        string before = s.P.UserEquationSource!;
        ((ICommand)s.Vm.OpenMorphCommand).Execute(null);
        Ui.Pump();
        var view = s.Window.OwnedWindows.SelectMany(w => w.GetVisualDescendants().OfType<EquationMorphView>()).Single();
        Click(All<Button>(view).Where(b => b.Content as string == "Examples…").Last());
        Assert.Same(TopLevel.GetTopLevel(view), s.Picker.Window!.Owner);
        s.PickerVm.Choose(ExampleEntry(s.PickerVm, "Tricorn (Mandelbar)"));
        Assert.Equal((EquationCookbook.Entries.Single(e => e.Name.StartsWith("Tricorn")).DslSource, before), (s.Tools.Morph!.B.Text, s.P.UserEquationSource));
    });

    private static FracturingFog.Pickers.PickerEntry ExampleEntry(PickerViewModel vm, string title) => vm.Rows.Single(r => r.Entry?.Title == title).Entry!;

    [Fact]
    public void Saved_Equations_Are_Examples_Too() => Ui.Run(() =>
    {
        const string name = "S2494_A";
        UserEquationStore.Instance.SaveEquation(name, "z^5 + 0.5*c");
        try
        {
            using var s = new Studio();
            Click(Named(s.View, "Examples…"));
            var e = ExampleEntry(s.PickerVm, name);
            Assert.Equal(ExamplesPicker.Saved, e.Group);
            s.PickerVm.Highlighted = s.PickerVm.Rows.Single(r => r.Entry == e);
            s.PickerVm.RunDetailAction(ExamplesPicker.MorphA);
            Ui.Pump();
            Assert.Equal("z^5 + 0.5*c", s.Tools.Morph!.A.Text);
            Assert.Equal("z*z + c", s.P.UserEquationSource);
            Click(Named(s.View, "Examples…"));
            s.PickerVm.Choose(ExampleEntry(s.PickerVm, name));
            Assert.Equal((name, "z^5 + 0.5*c", false), (s.Vm.SelectedSavedName, s.P.UserEquationSource, s.Vm.IsDirty));
            Assert.Empty(s.Views);   // a saved equation has no view of its own
        }
        finally { UserEquationStore.Instance.Remove(name); }
    });

    // The picture of each example shows something: more than one colour, and not one colour nearly everywhere.
    [Fact]
    public void Every_Example_Has_A_Picture()
    {
        using var host = new FractalRenderHost(new PanelWidthTests.NullRenderer(), new FractalViewState { FractalType = FractalType.UserEquation, Zoom = 1 }, 64, 36, ColorPalette.BuiltIns[0]);
        var themes = new HostColorThemeService(host);
        var flat = new List<string>();
        foreach (var e in EquationCookbook.Entries)
        {
            var p = new FractalParameters { UserEquationSource = e.DslSource, UserEquationSeed = e.Seed, EscapeRadius = e.EscapeRadius, UserEquationBailoutCondition = e.BailoutCondition, UserEquationBailoutReplacesModulus = e.BailoutReplacesModulus };
            var px = themes.RenderEquationThumbnail(p, e.CenterX, e.CenterY, e.Zoom, 184, 110, CancellationToken.None);
            Assert.NotNull(px);
            if (Pictures is { Length: > 0 }) Ui.Run(() => FractalParamsViewModel.ToBitmap(px, 184, 110).Save(Path.Combine(Pictures, "ex " + string.Concat(e.Name.Where(char.IsLetterOrDigit)) + ".png")));
            int most = px.GroupBy(x => x).Max(g => g.Count());
            if (most > px.Length * 0.9) flat.Add($"{e.Name}: {100.0 * most / px.Length:0} % in one colour");
        }
        Assert.True(flat.Count == 0, string.Join("; ", flat));
    }

    [Fact]
    public void Show_T_On_Render_Draws_The_Blend_And_Puts_The_Equation_Back() => Ui.Run(() =>
    {
        const string name = "S2494_B";
        UserEquationStore.Instance.SaveEquation(name, "z^3 + c");
        try
        {
            using var s = new Studio(new FractalParameters { UserEquationSource = "z^3 + c", UserEquationName = name, UserEquationPotential = "x^3" });
            ((ICommand)s.Vm.OpenMorphCommand).Execute(null);
            Ui.Pump();
            var m = s.Tools.Morph!;
            Assert.Equal("z^3 + c", m.A.Text);
            m.B.Text = "z^5 + c";
            m.T = 0.25;
            s.Compiled.Clear();

            s.CannotShow = "another type";
            m.ShowOnRender = true;
            Assert.Equal((false, "another type", 0), (m.ShowOnRender, m.Status, s.Compiled.Count));
            s.CannotShow = null;
            m.ShowOnRender = true;
            Assert.Equal(["(0.75) * (z^3 + c) + (0.25) * (z^5 + c)"], s.Compiled);
            Assert.Null(s.P.UserEquationPotential);   // it would hide the blend
            Assert.Equal("z^3 + c", s.Vm.Source);
            Assert.StartsWith("Morph is on the render", s.Vm.Banner);
            Assert.False(s.Vm.IsDirty);
            m.T = 1;
            Assert.Equal("z^5 + c", s.P.UserEquationSource);
            m.ShowOnRender = false;
            Assert.Equal(("z^3 + c", name, "x^3"), (s.P.UserEquationSource, s.P.UserEquationName, s.P.UserEquationPotential));

            // An edit in the Studio takes the render back.
            m.ShowOnRender = true;
            s.Vm.Source = "z^7 + c";
            s.Vm.TriggerCompile();
            Assert.Equal((false, "z^7 + c"), (m.ShowOnRender, s.P.UserEquationSource));

            // A region loaded meanwhile is not overwritten when the panel closes.
            m.ShowOnRender = true;
            s.P.UserEquationSource = "z^8 + c";
            s.Window.OwnedWindows.Single(w => w.Title == "Equation Morph").Close();
            Ui.Pump();
            Assert.Equal((null, "z^8 + c"), (s.Tools.Morph, s.P.UserEquationSource));
        }
        finally { UserEquationStore.Instance.Remove(name); }
    });

    [Fact]
    public void Morph_Checks_Its_Equations_Translates_CSharp_And_Exports() => Ui.Run(() =>
    {
        var m = new EquationMorphViewModel(() => "return z*z + c;");
        Assert.Equal(("", "Current equation"), (m.Problem, m.A.Choice!.Name));
        Assert.NotEqual(m.A.Text, m.B.Text);
        m.B.Text = "z*z + sni(c)";
        Assert.StartsWith("Equation B: ", m.Problem);
        Assert.Null(m.B.Choice);
        Assert.False(((ICommand)m.StartCommand).CanExecute(null));
        m.B.Text = "z^3 + c";

        var fps = OutputProfileStore.Current.OutputFps;
        m.FrameCount = fps * 90;
        Assert.Equal($"≈ 1:30.0 at {fps} fps", m.Length);

        MorphExport? sent = null;
        var ends = new TaskCompletionSource<(bool, string)>();
        CancellationToken stopped = default;
        m.Export = (what, _, stop, _) => { sent = what; stopped = stop; return ends.Task; };
        ((ICommand)m.StartCommand).Execute(null);
        Ui.Pump();
        Assert.True(m.Running);
        Assert.Equal(("z*z + c", "z^3 + c", fps * 90), (sent!.A.Trim('(', ')'), sent.B, sent.Frames));
        ((ICommand)m.StopCommand).Execute(null);
        Assert.True(stopped.IsCancellationRequested);
        ends.SetResult((false, "no room on the disk"));
        Ui.Pump();
        Assert.Equal((false, "no room on the disk", true), (m.Running, m.Status, m.StatusIsWarning));
        m.Closed();
    });

    // The live view is another type with a Newton function: the command draws the blend all the same.
    [Fact]
    public void The_Copied_Command_Draws_The_Blend() => Ui.Run(() =>
    {
        var vs = new FractalViewState { FractalType = FractalType.Mandelbrot, CenterX = -0.25, CenterY = 0.5, Zoom = 3 };
        vs.FractalParameters.UserEquationPotential = "x^3";
        using var host = new FractalRenderHost(new PanelWidthTests.NullRenderer(), vs, 64, 36, ColorPalette.BuiltIns[0]);
        var cc = new ShellViewModel(host, new FracturingFog.Input.FractalInputController(vs), new HostColorThemeService(host), new HostHelpContentProvider()).EnsureControlCenter();
        cc.FamilyParamsSerializer = (type, fp) => RegionFractalParams.CommandKeyValues(type, fp);
        var (command, gaps) = cc.MorphPictureCommand(320, 180, EquationMorph.Synthesize("z*z + c", "z^3 + c", 0.25), 0.25);
        Assert.Contains(gaps, g => g.StartsWith("Equation Morph") && g.Contains("0.25"));
        Assert.EndsWith("FracturingFog_Morph_t0.25.png", command.TrimEnd('\'', '"'));
        var seed = cc.BuildLiveSeed(320, 180, ("(0.75) * (z*z + c) + (0.25) * (z^3 + c)", 0.25));
        Assert.True(FracturingFog.Batch.BatchOptions.TryParse(["app.exe", "--batch", .. seed.Args, "--out", "o.png"], 2, out var o, out string? err), err);
        Assert.Equal((FractalType.UserEquation, "(0.75) * (z*z + c) + (0.25) * (z^3 + c)"), (o.FractalType, o.EquationSource));
        Assert.DoesNotContain(o.Params, p => p.Key.Contains("Potential"));
        Assert.Equal("x^3", vs.FractalParameters.UserEquationPotential);
    });

    [Fact]
    public void Morph_Cuts_Nothing_Off_At_Any_Width() => Ui.Run(() =>
    {
        using var s = new Studio();
        ((ICommand)s.Vm.OpenMorphCommand).Execute(null);
        Ui.Pump();
        var win = s.Window.OwnedWindows.Single(w => w.Title == "Equation Morph");
        Wait(() => s.Tools.Morph!.Strip.All(f => f.Picture != null));
        foreach (double width in new[] { 780.0, 560, 360 })
        {
            win.Width = width;
            Ui.Pump();
            Shot(win, $"morph-{width}");
            foreach (var b in All<Button>(win).Where(b => b.Content is string).Cast<Control>().Concat(All<CheckBox>(win)).Concat(All<ComboBox>(win)).Concat(All<NumericUpDown>(win)))
            {
                double x = b.TranslatePoint(default, win)!.Value.X, wide = (b.GetVisualParent() as Control)?.Bounds.Width ?? 0;
                Assert.True(x >= -0.5 && x + b.Bounds.Width <= win.ClientSize.Width + 0.5, $"{(b as ContentControl)?.Content} at {width}: {x:0} + {b.Bounds.Width:0}");
            }
        }
    });
}
