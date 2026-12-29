// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;

using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.UI.Avalonia.Views;
using FracturingFog.ViewState;

using Xunit;

namespace FracturingFog.UI.Tests;

/// <summary>#2484: the drawer under the code, the section names that follow the scroll, and "Changed only".</summary>
public class LongInspectorTests
{
    private static readonly string SavedFile = Path.Combine(FracturingFog.Abstractions.AppDataPaths.Root, "drawers.json"), SavedSections = Path.Combine(FracturingFog.Abstractions.AppDataPaths.Root, "sections.json");

    private const string Pendulum = "state x v\nparam k = 0.5 [0, 2]\nparam c = 0.2 [0, 1]\nx' = v\nv' = -k*x - c*v\nattractor rest at 0 0 radius 0.1\n";

    private sealed class Lab : IDisposable
    {
        public readonly FractalParameters P = new();
        public readonly PhysicsLabViewModel Vm;
        public readonly FractalParamsViewModel Sections;
        public readonly PhysicsLabView View;
        public readonly Window Window;

        /// <param name="open">Every section open; false: as the program has them.</param>
        public Lab(double width = 1000, double height = 700, bool forget = true, bool open = true)
        {
            if (forget) { File.Delete(SavedFile); File.Delete(SavedSections); }
            BottomDrawer.Reload();
            UserSystemSectionsView.Reload();
            View = new PhysicsLabView();
            P.UserSysText = Pendulum;
            P.ResetUserSysSlots();
            Sections = new FractalParamsViewModel(FractalType.UserSystemBasins, P);
            Vm = new PhysicsLabViewModel(P, () => FractalType.UserSystemBasins) { SectionsFactory = () => (Sections, () => { }) };
            Vm.RefreshSections();
            Vm.Validate();
            View.DataContext = Vm;
            Window = new Window { Width = width, Height = height, WindowDecorations = WindowDecorations.None, Content = View };
            Window.Show();
            View.ApplyRenderMode(DockedRenderLayout.ModeFor(width, DockPreference.Auto) is var m && m == DockedRenderMode.Docked ? DockedRenderMode.Floating : m);
            Ui.Pump();
            if (open) { Cards.OpenAll(true); Ui.Pump(); }
        }

        public BottomDrawer Drawer => View.GetVisualDescendants().OfType<BottomDrawer>().Single();
        public SectionScroll Inspector => View.GetVisualDescendants().OfType<SectionScroll>().Single();
        public UserSystemSectionsView Cards => View.GetVisualDescendants().OfType<UserSystemSectionsView>().Single();
        public ScrollViewer Scroll => Inspector.GetVisualDescendants().OfType<ScrollViewer>().First();
        public ToggleButton Chip(string name) => Inspector.GetVisualDescendants().OfType<ToggleButton>().Single(b => b.Classes.Contains("chip") && Name(b) == name);
        public ToggleButton Tab(string name) => Drawer.GetVisualDescendants().OfType<ToggleButton>().Single(b => b.Classes.Contains("drawertab") && Name(b) == name);
        public Button Hide => Drawer.GetVisualDescendants().OfType<Button>().Single(b => b.Content is "▾ Hide" or "▴ Show");
        public string[] Open => Cards.Sections.Where(Cards.IsOpen).Select(s => s.Title).ToArray();
        public string Summary(string title) => ((SectionHeader)Card(title).Header).Summary;
        public CheckBox Only => Inspector.GetVisualDescendants().OfType<CheckBox>().Single(b => b.Content is "Changed only");
        public PanelSection Card(string title) => Cards.Sections.Single(s => s.Title == title);
        private static string? Name(Control c) => global::Avalonia.Automation.AutomationProperties.GetName(c);

        /// <summary>The texts that can be read, in the drawer or the inspector.</summary>
        public static string[] Texts(Control c)
            => c.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && t.Bounds.Height > 0).Select(t => t.Text ?? "").ToArray();

        public void Click(Visual v)
        {
            var p = v.TranslatePoint(new Point(v.Bounds.Width / 2, v.Bounds.Height / 2), Window)!.Value;
            Window.MouseMove(p); Window.MouseDown(p, MouseButton.Left); Window.MouseUp(p, MouseButton.Left);
            Ui.Pump();
        }

        public void ScrollTo(double y) { Scroll.Offset = new Vector(0, y); Ui.Pump(); }
        public double Y(Control c) => c.TranslatePoint(default, Scroll)!.Value.Y;
        public void Dispose() { Window.Close(); Ui.Pump(); }
    }

    [Fact]
    public void The_Drawer_Holds_What_Is_Only_Read() => Ui.Run(() =>
    {
        using var lab = new Lab();
        // Symbols and Reliability are no longer in the inspector.
        Assert.DoesNotContain(lab.Inspector.GetVisualDescendants(), v => v is ReliabilityView);
        Assert.Contains("No problems.", Lab.Texts(lab.Drawer));

        lab.Click(lab.Tab("Symbols"));
        Assert.Contains("State", Lab.Texts(lab.Drawer));
        Assert.DoesNotContain("What FF will integrate", Lab.Texts(lab.Drawer));
        lab.Click(lab.Tab("Derived"));
        Assert.Contains("What FF will integrate", Lab.Texts(lab.Drawer));
        Assert.Contains("x' =", Lab.Texts(lab.Drawer));
        lab.Click(lab.Tab("Basins"));
        Assert.Contains("rest", Lab.Texts(lab.Drawer));
        Assert.Contains("Basin boundaries", Lab.Texts(lab.Drawer));
        Assert.Contains(lab.Drawer.GetVisualDescendants(), v => v is ReliabilityView);
        Assert.Equal(["Basins"], lab.Drawer.GetVisualDescendants().OfType<ToggleButton>().Where(b => b.Classes.Contains("drawertab") && b.IsChecked == true)
            .Select(b => global::Avalonia.Automation.AutomationProperties.GetName(b)));
        // A second click on the tab in front changes nothing.
        lab.Click(lab.Tab("Basins"));
        Assert.True(lab.Tab("Basins").IsChecked);
        Assert.True(lab.Drawer.IsOpen);
    });

    [Fact]
    public void Hidden_Only_The_Tabs_Are_Left_And_The_Next_Window_Has_It_Alike() => Ui.Run(() =>
    {
        double open, share;
        using (var lab = new Lab())
        {
            var box = lab.View.GetVisualDescendants().OfType<DslCodeEditor>().Single();
            open = box.Bounds.Height;
            // Dragged up by 100.
            var split = lab.Drawer.GetVisualDescendants().OfType<Thumb>().Single(t => global::Avalonia.Automation.AutomationProperties.GetName(t) == "Height of the drawer");
            var at = split.TranslatePoint(new Point(50, 2), lab.Window)!.Value;
            lab.Window.MouseMove(at); lab.Window.MouseDown(at, MouseButton.Left);
            lab.Window.MouseMove(at - new Point(0, 100)); lab.Window.MouseUp(at - new Point(0, 100), MouseButton.Left);
            Ui.Pump();
            Assert.InRange(box.Bounds.Height, open - 101, open - 99);
            split.Focus();
            lab.Window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
            Ui.Pump();
            Assert.InRange(box.Bounds.Height, open - 81, open - 79);
            // The code keeps some room.
            at = split.TranslatePoint(new Point(50, 2), lab.Window)!.Value;
            lab.Window.MouseMove(at); lab.Window.MouseDown(at, MouseButton.Left);
            lab.Window.MouseMove(at - new Point(0, 900));
            Ui.Pump();
            Assert.InRange(box.Bounds.Height, 79, 82);
            lab.Window.MouseMove(at + new Point(0, 30)); lab.Window.MouseUp(at + new Point(0, 30), MouseButton.Left);
            Ui.Pump();
            Assert.InRange(box.Bounds.Height, open - 52, open - 48);
            share = box.Bounds.Height;
            lab.Click(lab.Tab("Derived"));
            Assert.InRange(box.Bounds.Height, share - 1, share + 1);
        }
        using (var lab = new Lab(forget: false))
        {
            var box = lab.View.GetVisualDescendants().OfType<DslCodeEditor>().Single();
            Assert.InRange(box.Bounds.Height, share - 1.5, share + 1.5);
            Assert.True(lab.Drawer.Shows("derived"));
            lab.Click(lab.Hide);
            Assert.False(lab.Drawer.IsOpen);
            Assert.True(box.Bounds.Height > open + 100);
            Assert.InRange(lab.Tab("Derived").Bounds.Height, 20, 40);
            Assert.InRange(lab.Hide.Bounds.Height, 15, 40);
            Assert.DoesNotContain("What FF will integrate", Lab.Texts(lab.Drawer));
        }
        using (var lab = new Lab(forget: false))
        {
            Assert.False(lab.Drawer.IsOpen);
            lab.Click(lab.Tab("Symbols"));   // a tab opens it
            Assert.True(lab.Drawer.Shows("symbols"));
        }
    });

    [Fact]
    public void A_Broken_File_Is_No_Reason_Not_To_Open() => Ui.Run(() =>
    {
        foreach (var text in new[] { "{", "null", "{\"PhysicsLab\":null}", "{\"PhysicsLab\":{\"Open\":true,\"Tab\":\"gone\",\"Share\":7}}" })
        {
            File.WriteAllText(SavedFile, text);
            using var lab = new Lab(forget: false);
            Assert.True(lab.Drawer.Shows("problems"));
            Assert.InRange(lab.View.GetVisualDescendants().OfType<DslCodeEditor>().Single().Bounds.Height, 200, 500);
        }
    });

    [Fact]
    public void A_Problem_And_Its_Fix_Are_In_View_Wherever_The_Drawer_Is() => Ui.Run(() =>
    {
        using var lab = new Lab();
        void Text(string t) { lab.Vm.Text = t; lab.Vm.Validate(); Ui.Pump(); }
        string bad = Pendulum.Replace("-k*x", "-k*sinn(x)");
        Text(bad);
        Assert.Single(lab.Vm.Problems);
        Assert.Contains("1", Lab.Texts(lab.Tab("Problems")));
        string message = lab.Vm.Problems[0].Message;
        int Seen() => Lab.Texts(lab.Drawer).Count(t => t == message);
        Assert.Equal(1, Seen());          // in the tab, and not a second time under the tabs
        double at = lab.Hide.TranslatePoint(default, lab.Window)!.Value.Y;
        lab.Click(lab.Tab("Symbols"));
        Assert.Equal(1, Seen());
        // The line does not push the tabs away: a second click must not land on "Apply fix".
        Assert.Equal(at, lab.Hide.TranslatePoint(default, lab.Window)!.Value.Y, 1.0);
        lab.Click(lab.Hide);
        Assert.False(lab.Drawer.IsOpen);
        Assert.Equal(1, Seen());
        // Each control of the tab row has the room it asked for.
        foreach (var c in lab.Drawer.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && c.FindAncestorOfType<Button>(true) is { } b && (b == lab.Hide || b.Classes.Contains("drawertab"))))
            Assert.True(c.Bounds.Width + 0.5 >= c.DesiredSize.Width - c.Margin.Left - c.Margin.Right, $"{c} has {c.Bounds.Width}, wants {c.DesiredSize.Width}");
        var fix = lab.Drawer.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && b.Content is string s && s.StartsWith("Apply fix"));
        lab.Click(fix);
        lab.Vm.Validate(); Ui.Pump();
        Assert.Empty(lab.Vm.Problems);
        Assert.Equal(Pendulum.Replace("-k*x", "-k*sin(x)"), lab.Vm.Text);
        Assert.Equal(0, Seen());
        Assert.DoesNotContain("1", Lab.Texts(lab.Tab("Problems")));
    });

    [Fact]
    public void The_Names_Follow_The_Scroll_And_The_Header_Stays() => Ui.Run(() =>
    {
        using var lab = new Lab();
        Assert.Equal("Params", lab.Inspector.Current);
        double end = lab.Scroll.Extent.Height - lab.Scroll.Viewport.Height;
        Assert.True(end > 300, $"the inspector scrolls only {end}");
        double top = lab.Y(lab.Scroll);
        var seen = new List<string>();
        for (double y = 0; ; y = Math.Min(end, y + 40))
        {
            lab.ScrollTo(y);
            string at = lab.Inspector.Current!;
            if (seen.LastOrDefault() != at) seen.Add(at);
            Assert.True(lab.Chip(at).IsChecked);
            Assert.Equal(1, lab.Cards.Sections.Count(s => lab.Chip(s.Title).IsChecked == true));
            foreach (var s in lab.Cards.Sections)
            {
                double card = lab.Y(s.Card), header = lab.Y(s.Header), h = s.Header.Bounds.Height;
                // Never above its card, never under its end; on top while the card goes on.
                Assert.InRange(header, card, card + s.Card.Bounds.Height - h);
                if (card < top && card + s.Card.Bounds.Height - h > top + 2) Assert.InRange(header, top - 0.5, top + 1);
            }
            if (y >= end) break;
        }
        Assert.Equal(["Params", "Launch", "Outcomes", "Colouring", "Integrator"], seen);

        // A header that stays is the thing under the mouse, not the row below it.
        var c = lab.Card("Colouring");
        lab.ScrollTo(lab.Scroll.Offset.Y + lab.Y(c.Card) + 100);
        var hit = lab.Window.InputHitTest(c.Header.TranslatePoint(new Point(60, 15), lab.Window)!.Value) as Visual;
        Assert.True(hit != null && (hit == c.Header || c.Header.IsVisualAncestorOf(hit)), $"{hit}");
    });

    [Fact]
    public void A_Name_Jumps_To_Its_Section() => Ui.Run(() =>
    {
        using var lab = new Lab();
        foreach (var name in new[] { "Colouring", "Launch", "Integrator", "Params" })
        {
            lab.Click(lab.Chip(name));
            Assert.Equal(name, lab.Inspector.Current);
            Assert.True(lab.Chip(name).IsChecked);
            double y = lab.Y(lab.Card(name).Card);
            bool atEnd = lab.Scroll.Offset.Y >= lab.Scroll.Extent.Height - lab.Scroll.Viewport.Height - 1;
            Assert.True(atEnd || Math.Abs(y) < 1.5, $"{name} is at {y}");
        }
    });

    [Fact]
    public void Tab_To_A_Row_Above_Does_Not_End_Under_The_Header() => Ui.Run(() =>
    {
        using var lab = new Lab();
        var integrator = lab.Card("Integrator");
        var c = lab.Card("Colouring");
        var first = c.Card.GetVisualDescendants().OfType<RadioButton>().First();
        lab.ScrollTo(lab.Scroll.Offset.Y + lab.Y(c.Card) + 150);
        first.BringIntoView();
        Ui.Pump();
        Assert.True(lab.Y(first) >= lab.Y(c.Header) + c.Header.Bounds.Height - 1, $"row at {lab.Y(first)}, header to {lab.Y(c.Header) + c.Header.Bounds.Height}");
    });

    [Fact]
    public void Changed_Only_Leaves_Out_What_Is_At_Its_Default() => Ui.Run(() =>
    {
        using var lab = new Lab(height: 900);
        string[] Shown() => lab.Cards.Sections.Where(s => s.Card.IsVisible).Select(s => s.Title).ToArray();
        string[] Dots() => lab.Cards.Sections.Where(s => s.Dot.IsVisible).Select(s => s.Title).ToArray();
        Assert.Empty(Dots());

        lab.Sections.UserSysMaxStep = 0.05;
        lab.Sections.UserSysSliders.Single(r => r.Name == "c").Value = 0.4;
        Ui.Pump();
        Assert.Equal(["Params", "Integrator"], Dots());
        Assert.Equal(5, Shown().Length);

        lab.Click(lab.Only);
        Assert.Equal(["Params", "Integrator"], Shown());
        Assert.False(lab.Chip("Launch").IsVisible);
        var texts = Lab.Texts(lab.Cards);
        Assert.Contains("c", texts);
        Assert.Contains("Max step", texts);
        foreach (var gone in new[] { "k", "Tolerance", "Method", "Max time" }) Assert.DoesNotContain(gone, texts);
        Assert.DoesNotContain(texts, t => t.StartsWith("From the text's param lines"));

        // Back at its default it is not marked, and stays while the filter is on: it may be under the mouse.
        lab.Sections.UserSysMaxStep = new FractalParameters().UserSysMaxStep;
        Ui.Pump();
        Assert.Equal(["Params"], Dots());
        Assert.Contains("Max step", Lab.Texts(lab.Cards));
        // Another one changed comes in, also in a section that was not there.
        lab.Sections.UserSysFates[0].SetColour("#123456");
        Ui.Pump();
        Assert.Equal(["Params", "Outcomes", "Integrator"], Shown());
        Assert.Contains("rest", Lab.Texts(lab.Cards));

        lab.Click(lab.Only);
        Assert.Equal(5, Shown().Length);
        Assert.Contains("Tolerance", Lab.Texts(lab.Cards));
        // What the settings themselves hide stays hidden.
        Assert.DoesNotContain("Palette scale", Lab.Texts(lab.Cards));
        lab.Click(lab.Only);
        Assert.Equal(["Params", "Outcomes"], Shown());
    });

    // ── #2486 — sections that open and close ────────────────────────────────────────────────────

    [Fact]
    public void A_Header_Opens_And_Closes_Its_Section_And_The_Next_Window_Has_It_Alike() => Ui.Run(() =>
    {
        using (var lab = new Lab(open: false))
        {
            Assert.Equal(["Params", "Colouring"], lab.Open);
            var texts = Lab.Texts(lab.Cards);
            Assert.Contains("k", texts);
            Assert.DoesNotContain("Tolerance", texts);
            Assert.Contains(texts, t => t.StartsWith("--param UserSysP0"));
            Assert.DoesNotContain(texts, t => t.StartsWith("--param UserSysTolerance"));

            lab.Click(lab.Card("Params").Header);
            Assert.Equal(["Colouring"], lab.Open);
            Assert.DoesNotContain("k", Lab.Texts(lab.Cards));
            // By keyboard.
            lab.Card("Launch").Header.Focus(NavigationMethod.Tab);
            lab.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            lab.Window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Ui.Pump();
            Assert.Equal(["Launch", "Colouring"], lab.Open);
            Assert.True(lab.Card("Launch").Header.IsFocused);
            Assert.Contains("Time span", Lab.Texts(lab.Cards));
        }
        using (var lab = new Lab(forget: false, open: false))
        {
            Assert.Equal(["Launch", "Colouring"], lab.Open);
            // The Params form has its own.
            Assert.Equal(["Params", "Colouring"], new UserSystemSectionsView() is var v ? v.Sections.Where(v.IsOpen).Select(s => s.Title) : []);
        }
    });

    [Fact]
    public void A_Closed_Section_Has_Its_Values_On_One_Line() => Ui.Run(() =>
    {
        using var lab = new Lab(open: false);
        lab.Cards.OpenAll(false);
        Ui.Pump();
        Assert.Equal("k 0.5 · c 0.2", lab.Summary("Params"));
        Assert.Equal("x ↔ · v ↕ · t ≤ 200", lab.Summary("Launch"));
        Assert.Equal("rest", lab.Summary("Outcomes"));
        Assert.Equal($"DP5(4) · tol 1e-8 · step ≤ {NumText.Short((decimal)lab.P.UserSysMaxStep, NumKind.Sci)} · budget 2e5", lab.Summary("Integrator"));
        Assert.StartsWith("Fate · shade ", lab.Summary("Colouring"));
        // Every header has one line, in the window, and the headers are all there is.
        foreach (var s in lab.Cards.Sections)
        {
            Assert.InRange(s.Card.Bounds.Height, s.Header.Bounds.Height, s.Header.Bounds.Height + 2.5);
            Assert.InRange(s.Header.Bounds.Height, 26, 40);
            Assert.True(s.Header.TranslatePoint(new Point(s.Header.Bounds.Width, 0), lab.Window)!.Value.X <= lab.Window.Bounds.Width);
        }

        // They follow the values, with the rows never built.
        lab.Sections.UserSysSliders.Single(r => r.Name == "c").Value = 0.4;
        lab.Sections.UserSysTolerance = 1e-6;
        lab.Sections.UserSysMaxTime = 45;
        lab.Sections.UserSysColourBy = UserSystemColourBy.Steps;
        Ui.Pump();
        Assert.Equal("k 0.5 · c 0.4", lab.Summary("Params"));
        Assert.True(lab.Card("Params").Dot.IsVisible);
        Assert.Contains("tol 1e-6", lab.Summary("Integrator"));
        Assert.EndsWith("t ≤ 45", lab.Summary("Launch"));
        Assert.StartsWith("Steps · scale ", lab.Summary("Colouring"));
        // Another writer: a region, an undo.
        lab.P.UserSysMaxTime = 60; lab.P.UserSysP0 = 1.25;
        lab.Sections.ReloadUserSystem();
        Ui.Pump();
        Assert.EndsWith("t ≤ 60", lab.Summary("Launch"));
        Assert.StartsWith("k 1.25", lab.Summary("Params"));
        lab.Sections.UserSysText = "state x v w\nparam a = 3 [0, 9]\nx' = v\nv' = -a*x\nw' = 0\nlaunch v w\ninit x = 0.5\nmethod verlet step 0.05\nexit if x > 2\nattractor rest at 0 0 0 radius 0.1\n";
        Ui.Pump();
        Assert.Equal("a 3", lab.Summary("Params"));
        Assert.Equal("v ↔ · w ↕ · t ≤ 60 · x = 0.5", lab.Summary("Launch"));
        Assert.StartsWith("Verlet · step", lab.Summary("Integrator"));
        Assert.Contains("exit", lab.Summary("Outcomes"));
        lab.Sections.UserSysText = "state x v\nx' = v\nv' = -x\n";
        Ui.Pump();
        Assert.Equal(("none in the text", "none in the text"), (lab.Summary("Params"), lab.Summary("Outcomes")));
    });

    [Fact]
    public void A_Name_Opens_Its_Section_And_Closing_Leaves_The_Header_In_View() => Ui.Run(() =>
    {
        using var lab = new Lab(height: 600, open: false);
        lab.Click(lab.Chip("Integrator"));
        Assert.Equal(["Params", "Colouring", "Integrator"], lab.Open);
        Assert.Equal("Integrator", lab.Inspector.Current);
        Assert.InRange(lab.Y(lab.Card("Integrator").Header), 0, lab.Scroll.Viewport.Height - 100);

        // Closed from a header that stays at the top while its rows go by.
        lab.Cards.OpenAll(true);
        Ui.Pump();
        var c = lab.Card("Colouring");
        lab.ScrollTo(lab.Scroll.Offset.Y + lab.Y(c.Card) + 80);
        Assert.InRange(lab.Y(c.Header), -0.5, 1);
        lab.Click(c.Header);
        Assert.DoesNotContain("Colouring", lab.Open);
        Assert.InRange(lab.Y(c.Header), -0.5, lab.Scroll.Viewport.Height - c.Header.Bounds.Height);
    });

    [Fact]
    public void Changed_Only_Shows_Rows_Of_Closed_Sections_And_Leaves_Them_Closed() => Ui.Run(() =>
    {
        using var lab = new Lab(open: false);
        lab.Cards.OpenAll(false);
        lab.Sections.UserSysTolerance = 1e-6;
        lab.Sections.UserSysSliders.Single(r => r.Name == "c").Value = 0.4;
        lab.Click(lab.Only);
        var texts = Lab.Texts(lab.Cards);
        Assert.Contains("Tolerance", texts);
        Assert.Contains("c", texts);
        Assert.DoesNotContain("k", texts);
        Assert.DoesNotContain(texts, t => t.StartsWith("--param"));
        // The header has nothing to close here.
        lab.Click(lab.Card("Integrator").Header);
        Assert.Contains("Tolerance", Lab.Texts(lab.Cards));
        lab.Click(lab.Only);
        Assert.Empty(lab.Open);
        Assert.DoesNotContain("Tolerance", Lab.Texts(lab.Cards));
    });

    [Fact]
    public void The_Colourings_Are_Names_And_One_Text_Says_What_The_Chosen_One_Shows() => Ui.Run(() =>
    {
        using var lab = new Lab();
        var chips = lab.Card("Colouring").Card.GetVisualDescendants().OfType<RadioButton>().Where(r => r.Classes.Contains("chip")).ToList();
        Assert.Equal(FractalParamsViewModel.UserSysColourings.Select(c => c.Label), chips.Select(c => c.Content as string));
        foreach (var c in FractalParamsViewModel.UserSysColourings)
        {
            var chip = chips.Single(x => (string)x.Content! == c.Label);
            chip.BringIntoView(); Ui.Pump();
            lab.Click(chip);
            Assert.Equal(c.By, lab.Sections.UserSysColourBy);
            Assert.Same(chip, chips.Single(x => x.IsChecked == true));
            string tail = c.Description[1..];
            Assert.Single(Lab.Texts(lab.Cards), t => FractalParamsViewModel.UserSysColourings.Any(o => t.Contains(o.Description[1..])));
            Assert.Contains(Lab.Texts(lab.Cards), t => t.Contains(tail));
        }
        // From outside.
        lab.Sections.UserSysColourBy = UserSystemColourBy.EnergyDrift;
        Ui.Pump();
        Assert.Equal("Energy drift", chips.Single(x => x.IsChecked == true).Content);
        Assert.Contains(Lab.Texts(lab.Cards), t => t.StartsWith("This system declares no energy"));
    });

    [Fact]
    public void The_Params_Form_Opens_And_Closes_All() => Ui.Run(() =>
    {
        File.Delete(SavedSections);
        UserSystemSectionsView.Reload();
        var view = new UserSystemSectionsView { DataContext = new FractalParamsViewModel(FractalType.UserSystemBasins, new FractalParameters()) };
        var w = new Window { Width = 460, Height = 900, WindowDecorations = WindowDecorations.None, Content = new ScrollViewer { Content = view } };
        w.Show();
        Ui.Pump();
        void Press(string name)
        {
            var b = view.GetVisualDescendants().OfType<Button>().Single(x => x.Content as string == name);
            var p = b.TranslatePoint(new Point(5, 5), w)!.Value;
            w.MouseMove(p); w.MouseDown(p, MouseButton.Left); w.MouseUp(p, MouseButton.Left);
            Ui.Pump();
        }
        Press("Collapse all");
        Assert.DoesNotContain(view.Sections, view.IsOpen);
        Assert.InRange(view.DesiredSize.Height, 150, 300);
        Press("Expand all");
        Assert.All(view.Sections, s => Assert.True(view.IsOpen(s)));
        w.Close();
        // The Lab has the names for that.
        using var lab = new Lab(forget: false, open: false);
        Assert.DoesNotContain("Collapse all", lab.View.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible).Select(b => b.Content as string));
        Assert.Equal(["Params", "Colouring"], lab.Open);
    });

    [Theory]
    [InlineData(FractalType.UserSystemBasins)]
    [InlineData(FractalType.UserSystemVolume)]
    public void The_Params_Form_Has_Launch_And_Integrator_On_The_Launch_Tab(FractalType type) => Ui.Run(() =>
    {
        File.Delete(SavedSections);
        UserSystemSectionsView.Reload();
        var p = new FractalParameters();
        var vm = new FractalParamsViewModel(type, p);
        var form = new FractalParamsView { DataContext = vm };
        var w = form as object as Window ?? new Window { Content = form };
        (w.Width, w.Height) = (560, 1400);
        w.DataContext = vm;
        w.Show();
        Ui.Pump();
        UserSystemSectionsView Seen() => w.GetVisualDescendants().OfType<UserSystemSectionsView>().Single(v => v.IsEffectivelyVisible);
        void Tab(string name)
        {
            var b = w.GetVisualDescendants().OfType<ToggleButton>().Single(t => t.IsEffectivelyVisible && t.Content as string == name);
            var at = b.TranslatePoint(new Point(8, 8), w)!.Value;
            w.MouseMove(at); w.MouseDown(at, MouseButton.Left); w.MouseUp(at, MouseButton.Left);
            Ui.Pump();
        }
        Assert.Equal("Params,Outcomes,Colouring", Seen().Only);
        Tab("Launch");
        var launch = Seen();
        Assert.Equal("Launch,Integrator", launch.Only);
        launch.OpenAll(true);
        Ui.Pump();
        var texts = Lab.Texts(launch);
        foreach (var once in new[] { "X axis ↔", "Time span", "Tolerance", "Max step", "Step cap" }) Assert.Single(texts, once);
        Assert.DoesNotContain("Max time", texts);
        Assert.DoesNotContain(texts, t => t.StartsWith("--param UserSysTolerance") && t.Contains("UserSysMaxTime"));
        vm.UserSysMaxTime = 45;
        Ui.Pump();
        Assert.True(launch.Sections[0].Dot.IsVisible || launch.IsChanged(launch.Sections[0]));
        Assert.False(launch.IsChanged(launch.Sections[1]));
        if (Environment.GetEnvironmentVariable("FF_LAB_PICTURE") is { Length: > 0 } folder) w.CaptureRenderedFrame()!.Save(Path.Combine(folder, $"launch-{type}.png"));
        // Each tab keeps its own cards, and leaves the other's as they were.
        Tab("System");
        Assert.Equal(["Params", "Colouring"], Seen().Sections.Where(Seen().IsOpen).Select(s => s.Title));
        Seen().OpenAll(false);
        w.Close();
        UserSystemSectionsView.Reload();
        var again = new UserSystemSectionsView();
        Assert.Equal(["Launch", "Integrator"], again.Sections.Where(again.IsOpen).Select(s => s.Title));
        // The Lab has all five, and the time limit in both.
        using var lab = new Lab(forget: false);
        Assert.Equal(5, lab.Cards.Sections.Count);
        Assert.Contains("Max time", Lab.Texts(lab.Cards));
    });

    [Fact]
    public void Another_System_Keeps_Its_Launch_Line_And_A_Pick_Rewrites_It() => Ui.Run(() =>
    {
        using var lab = new Lab(height: 900);
        ComboBox[] Axes() => lab.Card("Launch").Card.GetVisualDescendants().OfType<ComboBox>().ToArray();
        string[] Shown() => Axes().Select(c => (string)c.SelectedItem!).ToArray();
        foreach (var (state, launch, init) in new[] { ("x v w", "v w", "x"), ("x v", "v x", ""), ("x v u", "x v", "u"), ("a x v", "a v", "x"), ("p q", "p q", "") })
        {
            string text = $"state {state}\n" + string.Concat(state.Split(' ').Select(s => $"{s}' = 0\n")) + $"launch {launch}\n" + (init == "" ? "" : $"init {init} = 0.5\n");
            lab.Sections.UserSysText = text;
            Ui.Pump();
            Assert.Equal(text, lab.Sections.UserSysText);
            Assert.Equal(launch.Split(' '), Shown());
        }
        Axes()[0].SelectedItem = "q";
        Ui.Pump();
        Assert.Contains("launch q p", lab.Sections.UserSysText);
        Assert.Equal(["q", "p"], Shown());
    });

    [Fact]
    public void With_Nothing_Changed_It_Says_So_And_Another_Text_Starts_Again() => Ui.Run(() =>
    {
        using var lab = new Lab();
        lab.Click(lab.Only);
        Assert.Contains("Every setting is as the text and the defaults have it.", Lab.Texts(lab.Cards));
        lab.Sections.UserSysSliders[0].Value = 1.5;
        Ui.Pump();
        Assert.Contains("k", Lab.Texts(lab.Cards));
        lab.Sections.UserSysText = "state x v\nparam w = 1 [0, 2]\nx' = v\nv' = -w*x\nattractor rest at 0 0 radius 0.1\n";
        Ui.Pump();
        Assert.Contains("Every setting is as the text and the defaults have it.", Lab.Texts(lab.Cards));
        lab.Sections.UserSysSliders[0].Value = 1.5;
        Ui.Pump();
        Assert.Contains("w", Lab.Texts(lab.Cards));
    });

    [Fact]
    public void Every_Width_Has_The_Drawer_And_The_Inspector() => Ui.Run(() =>
    {
        using var lab = new Lab(width: 420);
        Assert.Contains("Params", Lab.Texts(lab.Inspector));
        lab.Click(lab.View.GetVisualDescendants().OfType<Button>().Single(b => b.Content is "✎ Edit…"));
        Assert.Empty(lab.View.GetVisualDescendants().OfType<SectionScroll>());
        foreach (var t in new[] { "Problems", "Symbols", "Derived", "Basins" }) Assert.True(lab.Tab(t).IsEffectivelyVisible);
        // "Hide" is in the window also when the tabs are not all.
        var p = lab.Hide.TranslatePoint(new Point(lab.Hide.Bounds.Width, 0), lab.Window)!.Value;
        Assert.InRange(p.X, 0, 420);
        lab.Click(lab.View.GetVisualDescendants().OfType<Button>().Single(b => b.Content is "‹ Inspector"));
        Assert.Contains("Params", Lab.Texts(lab.Inspector));
    });

    [Fact]
    public void Docked_And_Back_Keeps_The_Drawer_The_Filter_And_The_Section() => Ui.Run(() =>
    {
        using var lab = new Lab();
        var vs = new FractalViewState { FractalType = FractalType.UserSystemBasins, Zoom = 1 };
        using var host = new FractalRenderHost(new PanelWidthTests.NullRenderer(), vs, 64, 36, ColorPalette.BuiltIns[0]);
        lab.Window.Content = null;
        var frame = new DockedRenderFrame(lab.View, Guid.NewGuid().ToString("N"), host, null, () => null);
        lab.Window.Content = frame;
        lab.Window.Width = 1700;
        Ui.Pump();
        Assert.Equal(DockedRenderMode.Docked, frame.Mode);
        double X(Control c) => c.TranslatePoint(default, lab.Window)!.Value.X;
        Assert.InRange(lab.Drawer.Bounds.Width, CodeEditorShell.CodeWidth - 2, CodeEditorShell.CodeWidth);
        Assert.InRange(lab.Inspector.Bounds.Width, CodeEditorShell.InspectorWidth - 2, CodeEditorShell.InspectorWidth);
        Assert.True(X(frame.Mirror) >= CodeEditorShell.CodeWidth && X(lab.Inspector) >= X(frame.Mirror) + frame.Mirror.Bounds.Width);

        lab.Click(lab.Tab("Derived"));
        lab.Sections.UserSysMaxStep = 0.05;
        lab.Click(lab.Chip("Colouring"));
        foreach (double width in new[] { 420.0, 1000, 1700 })
        {
            lab.Window.Width = width;
            Ui.Pump();
            if (width > 500) Assert.True(lab.Drawer.Shows("derived"));
            Assert.Equal("Colouring", lab.Inspector.Current);
            Assert.True(lab.Card("Integrator").Dot.IsVisible);
        }
        lab.Click(lab.Only);
        lab.Window.Width = 420;
        Ui.Pump();
        Assert.Equal(["Integrator"], lab.Cards.Sections.Where(s => s.Card.IsVisible).Select(s => s.Title));
        lab.Window.Content = null;
        frame.Content = null;
    });

    [Fact]
    public void Picture_For_The_Eye() => Ui.Run(() =>
    {
        if (Environment.GetEnvironmentVariable("FF_LAB_PICTURE") is not { Length: > 0 } folder) return;
        using var lab = new Lab(height: 760);
        lab.Sections.UserSysMaxStep = 0.05;
        lab.Click(lab.Tab("Derived"));
        void Save(string n) { Ui.Pump(); lab.Window.CaptureRenderedFrame()!.Save(Path.Combine(folder, n + ".png")); }
        Save("lab-derived");
        lab.Click(lab.Tab("Basins"));
        lab.ScrollTo(420);
        Save("lab-basins");
        lab.Click(lab.Only);
        lab.Sections.UserSysSliders[0].Value = 1; lab.Vm.Text = Pendulum.Replace("-k*x", "-k*sinn(x)"); lab.Vm.Validate();
        lab.Click(lab.Hide);
        Save("lab-changed");
        using var fresh = new Lab(height: 760, open: false);
        fresh.Sections.UserSysMaxStep = 0.05;
        Ui.Pump(); fresh.Window.CaptureRenderedFrame()!.Save(Path.Combine(folder, "lab-fresh.png"));
        fresh.Cards.OpenAll(false);
        Ui.Pump(); fresh.Window.CaptureRenderedFrame()!.Save(Path.Combine(folder, "lab-closed.png"));
    });
}
