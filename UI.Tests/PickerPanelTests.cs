// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

using FracturingFog.Hosting;
using FracturingFog.Input;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Pickers;
using FracturingFog.Rendering;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.Services;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.UI.Avalonia.Views;
using FracturingFog.ViewState;

using Xunit;

namespace FracturingFog.UI.Tests;

/// <summary>#2479: the pickers on the picture and in windows of their own.</summary>
public class PickerPanelTests
{
    private static readonly string Places = Path.Combine(FracturingFog.Abstractions.AppDataPaths.Root, "picker-places.json");

    private sealed class Undo : IBrowseUndo
    {
        public int Before_, Forgot, Restored;
        public void Before(PickerEntry? entry, string? theme = null) => Before_++;
        public void Forget() => Forgot++;
        public void Restore() => Restored++;
    }

    private sealed class Main : IDisposable
    {
        public readonly Border Sponge = new() { Background = Brushes.Transparent, Focusable = true };
        public readonly RenderOverlay Overlay = new() { Usable = true };
        public readonly Button Left = new() { Content = "Type", Width = 200, Height = 40 }, Right = new() { Content = "Theme", Width = 200, Height = 40 };
        public readonly Window Window;
        public readonly PickerPanels Panels;
        public readonly PickerViewModel Type, Quick;
        public readonly ThemeGalleryViewModel Theme;
        public string[] Themes = ["Alpha", "Beta", "Gamma", "Delta"];
        public readonly Undo TypeUndo = new();
        public readonly List<string> Chosen = [];
        public string ThemeSet = "Beta", ThemeSeen = "Beta";
        public int Ran, Pressed;

        // The picture is 1400 x 860 under a toolbar of 40.
        public Main(double width = 1400, double height = 900, bool forget = true)
        {
            if (forget) Forget();
            PickerViewModel.SettleTime = TimeSpan.FromMilliseconds(30);
            Type = new PickerViewModel("t", [new PickerChip("", "All")], ["G"]) { Undo = TypeUndo };
            Type.SetEntries(Enumerable.Range(0, 40).Select(i => new PickerEntry("k" + i, "Entry " + i, "about " + i, "G", "entry " + i, [], i)).ToList());
            Type.CurrentKey = "k3";
            Type.Chosen += e => Chosen.Add(e.Key);
            Quick = new PickerViewModel("q", [new PickerChip("", "All")], ["G"]) { Compact = true, CanBrowse = e => e.Key != "run" };
            Quick.SetEntries([new PickerEntry("a", "Alpha", "", "G", "alpha", []), new PickerEntry("run", "Run", "", "G", "run", []), new PickerEntry("b", "Beta", "", "G", "beta", [])]);
            Quick.Chosen += e => { if (e.Key == "run") Ran++; else Chosen.Add(e.Key); };
            ThemeInfo T(string n) => new(n, "GradientLinear", "Cat", "", true, [0xFF000000, 0xFFFFFFFF]);
            Theme = new ThemeGalleryViewModel(_ => Themes.Select(T).ToList(), () => FractalType.Mandelbrot, () => ThemeSet,
                t => ThemeSeen = t, t => ThemeSet = ThemeSeen = t, null);
            var bar = new Panel { Height = 40, Children = { Left, Right } };
            Left.HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Left;
            Right.HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Right;
            DockPanel.SetDock(bar, Dock.Top);
            Window = new Window { Width = width, Height = height, WindowDecorations = WindowDecorations.None, Content = new DockPanel { Children = { bar, new Panel { Children = { Sponge, Overlay } } } } };
            Sponge.PointerPressed += (_, _) => Pressed++;
            Overlay.KeyboardFree += (_, _) => Sponge.Focus();
            Panels = new PickerPanels(Window, Overlay, () => Type, () => Quick, () => Theme);
            Left.Click += (_, _) => Panels.Type.Toggle(Left);
            Right.Click += (_, _) => Panels.Theme.Toggle(Right);
            Window.Show();
            Window.Position = new PixelPoint(200, 100);
            Sponge.Focus();
            Ui.Pump();
        }

        public static void Forget() { File.Delete(Places); PickerPlaces.Reload(); }

        public Point At(Visual v) => v.TranslatePoint(new Point(v.Bounds.Width / 2, v.Bounds.Height / 2), TopLevel.GetTopLevel(v)!)!.Value;
        public void Click(Visual v)
        {
            var (w, p) = ((Window)TopLevel.GetTopLevel(v)!, At(v));
            w.MouseMove(p); w.MouseDown(p, MouseButton.Left); w.MouseUp(p, MouseButton.Left);
            Ui.Pump();
        }

        /// <summary>By the header or the corner; the pointer stays with the window it was pressed in.</summary>
        public void Drag(Control handle, Vector by, Action? before = null)
        {
            var w = (Window)TopLevel.GetTopLevel(handle)!;
            var p = At(handle) - (handle.Name == "PickerHeader" ? new Vector(60, 0) : default);
            w.MouseMove(p); w.MouseDown(p, MouseButton.Left);
            // A window that is moved takes the pointer's place in it along.
            for (int i = 1; i <= 8; i++)
            {
                var at = w.Position;
                w.MouseMove(w == Window || handle.Name == "PickerCorner" ? p + by * i / 8 : p + by / 8, RawInputModifiers.LeftMouseButton);
                if (w != Window && handle.Name == "PickerHeader") Assert.NotEqual(at, w.Position);
            }
            before?.Invoke();
            w.MouseUp(w == Window ? p + by : p, MouseButton.Left);
            Ui.Pump();
        }

        public void Key(PhysicalKey key, Window? w = null) { (w ?? Window).KeyPressQwerty(key, RawInputModifiers.None); (w ?? Window).KeyReleaseQwerty(key, RawInputModifiers.None); Ui.Pump(); }
        // Timers need the dispatcher's own loop.
        public void Wait(int ms)
        {
            var frame = new DispatcherFrame();
            using var stop = new Timer(_ => frame.Continue = false, null, ms, Timeout.Infinite);
            Dispatcher.UIThread.PushFrame(frame);
            Ui.Pump();
        }
        public Rect Placed(PickerPanelHost h) => new(h.Frame!.TranslatePoint(default, Overlay)!.Value, h.Frame.Bounds.Size);

        public void Dispose() { Panels.Dispose(); Window.Close(); Ui.Pump(); }
    }

    private static bool Shown(Visual root, string list) => root.GetVisualDescendants().OfType<ListBox>().Any(l => l.Name == list && l.IsEffectivelyVisible);

    [Fact]
    public void It_Opens_Full_Where_There_Is_Room_And_Narrow_Where_Not() => Ui.Run(() =>
    {
        using (var m = new Main(1800, 1000))
        {
            m.Click(m.Left);
            Assert.True(m.Panels.Type.OnPicture);
            Assert.Equal(new Size(980, 646), m.Placed(m.Panels.Type).Size);
            Assert.True(Shown(m.Window, "RowsList") && Shown(m.Window, "RailList") && !Shown(m.Window, "CompactList"));
            Assert.IsType<TextBox>(m.Window.FocusManager!.GetFocusedElement());
            Assert.True(m.Overlay.FloatHasKeyboard);
        }
        using (var m = new Main())
        {
            m.Click(m.Left);
            var r = m.Placed(m.Panels.Type);
            Assert.Equal((0, 400), (r.X, r.Width));
            Assert.True(!Shown(m.Window, "RowsList") && !Shown(m.Window, "RailList") && Shown(m.Window, "CompactList"));
            m.Key(PhysicalKey.Escape);
            m.Click(m.Right);
            r = m.Placed(m.Panels.Theme);
            Assert.Equal((1400, 400), (r.Right, r.Width));      // more room to its left
            Assert.Equal(2, m.Window.GetVisualDescendants().OfType<CardPanel>().First(p => p.IsEffectivelyVisible).Columns);
            m.Click(m.Panels.Theme.Frame!.Fit);
            Assert.True(m.Placed(m.Panels.Theme).Width > 1000 && Shown(m.Window, "RailList"));
            m.Click(m.Panels.Theme.Frame!.Fit);
            Assert.Equal(400, m.Placed(m.Panels.Theme).Width);
            m.Key(PhysicalKey.Escape);
            m.Panels.Quick.Toggle();
            Ui.Pump();
            Assert.Equal(new Point(700, 430), m.Placed(m.Panels.Quick).Center);
        }
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_Arrow_Keys_Move_Between_The_Cards_From_The_Search_Box(bool pinned) => Ui.Run(() =>
    {
        Main.Forget();
        using var m = new Main();
        m.Themes = [.. Enumerable.Range(0, 30).Select(i => "Theme" + (char)('A' + i / 26) + (char)('A' + i % 26))];
        m.ThemeSet = "ThemeAA";
        m.Click(m.Right);
        m.Wait(80);
        if (pinned) { m.Theme.Browsing = true; m.Wait(50); }
        var box = m.Window.GetVisualDescendants().OfType<TextBox>().Single(b => b.Name == "SearchBox");
        box.Focus();
        Ui.Pump();
        int At() => m.Theme.Cards.IndexOf(m.Theme.Highlighted!);
        void Type(string s) { m.Window.KeyTextInput(s); Ui.Pump(); }

        // Nothing typed: the arrows are the cards'.
        int was = Math.Max(0, At());
        m.Key(PhysicalKey.ArrowRight); m.Key(PhysicalKey.ArrowRight);
        Assert.Equal(was + 2, At());
        m.Key(PhysicalKey.ArrowLeft);
        Assert.Equal(was + 1, At());
        Assert.True(box.IsFocused);

        // A text is typed: the cursor moves in it, and to the right of its end are the cards.
        Type("The");
        Assert.Equal("The", box.Text);
        int at = At();
        m.Key(PhysicalKey.ArrowLeft);
        Assert.Equal((2, at), (box.CaretIndex, At()));
        m.Key(PhysicalKey.ArrowRight);
        Assert.Equal((3, at), (box.CaretIndex, At()));
        m.Key(PhysicalKey.ArrowRight);
        Assert.NotEqual(at, At());
        // Now they are the cards', until the next letter.
        at = At();
        m.Key(PhysicalKey.ArrowRight);
        m.Key(PhysicalKey.ArrowLeft);
        Assert.Equal((3, at), (box.CaretIndex, At()));
        m.Key(PhysicalKey.Digit1);
        Assert.Equal("The", box.Text);
        Type("m");
        Assert.Equal("Them", box.Text);
        m.Key(PhysicalKey.ArrowLeft);
        Assert.Equal(3, box.CaretIndex);
    });

    [Fact]
    public void The_Gallery_Builds_Only_The_Cards_In_View() => Ui.Run(() =>
    {
        using var m = new Main();
        m.Themes = Enumerable.Range(0, 300).Select(i => "T" + (char)('A' + i / 26) + (char)('A' + i % 26)).ToArray();
        m.Click(m.Right);
        var frame = m.Panels.Theme.Frame!;
        List<ThemeCardViewModel> Built() => frame.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("card")).Select(b => (ThemeCardViewModel)b.DataContext!).ToList();
        IEnumerable<ThemeCardViewModel> Rows() => frame.GetVisualDescendants().OfType<ItemsControl>().Single(i => i.Name == "CardsHost").ItemsSource!.Cast<ThemeCardRow>().SelectMany(r => r.Cards);
        int Across() => frame.GetVisualDescendants().OfType<CardPanel>().First(p => p.Name == "Ruler").Columns;
        void Whole(int cards, int columns)
        {
            Assert.Equal((cards, columns), (m.Theme.Cards.Count, Across()));
            Assert.Equal(m.Theme.Cards, Rows());
            Assert.All(frame.GetVisualDescendants().OfType<CardPanel>().Where(p => p.Name != "Ruler"), p => Assert.True(p.Children.Count <= columns));
            Assert.InRange(Built().Count, 1, 60);
        }
        Whole(300, 2);
        m.Click(frame.Fit); Ui.Pump();
        Whole(300, 3);

        // Down to the last card, which is then in view.
        for (int i = 0; i < 110; i++) m.Key(PhysicalKey.ArrowDown);
        Ui.Pump();
        Assert.Same(m.Theme.Cards[^1], m.Theme.Highlighted);
        var last = frame.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("card") && b.DataContext == m.Theme.Cards[^1]);
        var list = frame.GetVisualDescendants().OfType<ScrollViewer>().Single(s => s.Name == "CardScroller");
        double y = last.TranslatePoint(default, list)!.Value.Y;
        Assert.True(y >= 0 && y + last.Bounds.Height <= list.Bounds.Height + 1, $"{y}, {last.Bounds.Height} of {list.Bounds.Height}");

        m.Theme.Search = "TA"; Ui.Pump();
        Whole(m.Themes.Count(t => t.Contains("TA")), 3);
        m.Theme.Search = ""; Ui.Pump();
        Whole(300, 3);
    });

    [Fact]
    public void Not_Pinned_A_Pick_Or_A_Press_Beside_It_Closes_It() => Ui.Run(() =>
    {
        using var m = new Main();
        m.Click(m.Left);
        m.Window.MouseDown(new Point(1200, 700), MouseButton.Left);
        m.Window.MouseUp(new Point(1200, 700), MouseButton.Left);
        Ui.Pump();
        Assert.False(m.Panels.Type.IsOpen);
        Assert.Equal(0, m.Pressed);                          // the press only closes it
        Assert.True(m.Sponge.IsFocused);
        m.Click(m.Left);
        m.Click(m.Left);
        Assert.False(m.Panels.Type.IsOpen);                  // its button closes it too
        m.Click(m.Left);
        m.Key(PhysicalKey.ArrowDown);
        m.Wait(80);
        Assert.Empty(m.Chosen);
        m.Key(PhysicalKey.Enter);
        Assert.Equal(["k4"], m.Chosen);
        Assert.False(m.Panels.Type.IsOpen);
        Assert.Equal(0, m.TypeUndo.Before_);
        m.Panels.Theme.Open(m.Right); Ui.Pump();
        m.Theme.Hover("Gamma"); m.Wait(250);
        Assert.Equal(("Beta", "Gamma"), (m.ThemeSet, m.ThemeSeen));
        m.Key(PhysicalKey.Escape);
        Assert.Equal(("Beta", "Beta"), (m.ThemeSet, m.ThemeSeen));
    });

    [Fact]
    public void Pinned_The_Arrow_Keys_Show_Enter_Keeps_And_Esc_Goes_Back() => Ui.Run(() =>
    {
        using var m = new Main();
        m.Click(m.Left);
        m.Click(m.Panels.Type.Frame!.Pin);
        Assert.True(m.Panels.Type.IsPinned);
        for (int i = 0; i < 5; i++) m.Key(PhysicalKey.ArrowDown);
        m.Wait(100);
        Assert.Equal(["k8"], m.Chosen);                      // where it came to rest
        m.Key(PhysicalKey.Enter);
        Assert.Equal((1, 1), (m.TypeUndo.Before_, m.TypeUndo.Forgot));
        Assert.True(m.Panels.Type.IsOpen);
        Assert.Equal("k8", m.Type.RecentEntries[0].Key);

        m.Key(PhysicalKey.ArrowDown); m.Wait(100);
        m.Click(m.Window.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == "Entry 11" && t.IsEffectivelyVisible));
        Assert.Equal(["k8", "k9", "k11"], m.Chosen);
        Assert.True(m.Type.Rows.Single(r => r.Entry?.Key == "k11").IsCurrent);
        m.Type.Search = "entry 2";
        m.Panels.Type.Open(); Ui.Pump();
        m.Key(PhysicalKey.Escape);                           // first the search
        Assert.Equal((true, ""), (m.Panels.Type.IsOpen, m.Type.Search));
        m.Key(PhysicalKey.Escape);
        Assert.False(m.Panels.Type.IsOpen);
        Assert.Equal((1, "k8"), (m.TypeUndo.Restored, m.Type.CurrentKey));
        Assert.True(m.Sponge.IsFocused);

        // Pinned next time as well; closing it keeps what is shown.
        m.Click(m.Left);
        Assert.True(m.Panels.Type.IsPinned);
        m.Window.MouseDown(new Point(1200, 700), MouseButton.Left);
        m.Window.MouseUp(new Point(1200, 700), MouseButton.Left);
        Ui.Pump();
        Assert.True(m.Panels.Type.IsOpen && m.Pressed == 1);
        m.Panels.Type.Open(); Ui.Pump();
        m.Key(PhysicalKey.ArrowUp); m.Wait(100);
        m.Click(m.Panels.Type.Frame!.CloseButton);
        Assert.Equal((1, 2), (m.TypeUndo.Restored, m.TypeUndo.Forgot));
        Assert.Equal("k7", m.Type.CurrentKey);
        Assert.False(m.Type.Browsing);
    });

    [Fact]
    public void Browsing_Passes_Over_Commands_And_The_Gallery_Sets_Themes() => Ui.Run(() =>
    {
        using var m = new Main();
        PickerPlaces.Set("quick", new PickerPlace { Pinned = true });
        PickerPlaces.Set("theme", new PickerPlace { Pinned = true });
        m.Panels.Quick.Toggle(); Ui.Pump();
        m.Key(PhysicalKey.ArrowDown); m.Wait(100);
        Assert.Equal((0, "run"), (m.Ran, m.Quick.Highlighted!.Entry!.Key));
        m.Key(PhysicalKey.ArrowDown); m.Wait(100);
        Assert.Equal(["b"], m.Chosen);
        m.Key(PhysicalKey.ArrowUp); m.Key(PhysicalKey.Enter);
        Assert.Equal((1, true), (m.Ran, m.Panels.Quick.IsOpen));
        m.Panels.Quick.Close();

        var undo = new Undo();
        m.Theme.Undo = undo;
        m.Click(m.Right);
        m.Key(PhysicalKey.ArrowDown); m.Wait(250);           // two in a row: Beta, then Gamma
        Assert.Equal(("Gamma", "Gamma", 1), (m.ThemeSet, m.ThemeSeen, undo.Before_));
        Assert.Equal("Gamma", m.Theme.Cards.Single(c => c.IsCurrent).Name);
        m.Theme.Hover("Alpha"); m.Wait(250);
        Assert.Equal(("Gamma", "Alpha"), (m.ThemeSet, m.ThemeSeen));
        m.Theme.PointerLeft();
        Assert.Equal("Gamma", m.ThemeSeen);
        m.Key(PhysicalKey.Escape);
        Assert.Equal(1, undo.Restored);
    });

    [Fact]
    public void It_Is_Dragged_Out_Of_The_Picture_And_Back() => Ui.Run(() =>
    {
        using (var m = new Main())
        {
            var h = m.Panels.Type;
            m.Click(m.Left);
            m.Drag(h.Frame!.Header, new Vector(300, 100));
            Assert.True(h.OnPicture);
            Assert.Equal(300, m.Placed(h).X, 1);
            double y = m.Placed(h).Y;
            m.Drag(h.Frame.Header, new Vector(-320, 0));     // a little too far: it stops at the edge
            Assert.Equal((0.0, y), (m.Placed(h).X, m.Placed(h).Y));
            m.Drag(h.Frame.Corner, new Vector(100, -200));
            Assert.Equal(500, m.Placed(h).Width, 1);
            m.Drag(h.Frame.Corner, new Vector(-900, -900));
            Assert.Equal(new Size(320, 300), m.Placed(h).Size);

            PixelPoint before = default;
            m.Drag(h.Frame.Header, new Vector(1300, 200), before: () => before = h.Window!.Position);
            Assert.False(h.OnPicture);
            Assert.Equal(before, h.Window!.Position);
            Assert.InRange(before.X, 1498, 1502);
            Assert.Equal(320, h.Window.Bounds.Width, 1);
            m.Key(PhysicalKey.ArrowDown, h.Window);
            Assert.Equal("k4", m.Type.Highlighted!.Entry!.Key);
            h.Close();
            m.Click(m.Left);
            Assert.False(h.OnPicture);                       // out there next time as well
            Assert.Equal(before, h.Window!.Position);

            m.Drag(h.Frame!.Header, new Vector(-190, 0));    // 30 pixels beyond the edge
            Assert.True(h.OnPicture);
            Assert.Equal(1080, m.Placed(h).X, 1);
            m.Drag(h.Frame!.Header, new Vector(-380, 0));
            Assert.Equal(700, m.Placed(h).X, 2);
        }
        // Another run of the program.
        PickerPlaces.Reload();
        using (var m = new Main(forget: false))
        {
            m.Click(m.Left);
            Assert.True(m.Panels.Type.OnPicture);
            Assert.Equal(700, m.Placed(m.Panels.Type).X, 2);
            Assert.Equal(new Size(320, 300), m.Placed(m.Panels.Type).Size);
            m.Window.Width = 900; Ui.Pump();
            Assert.Equal(580, m.Placed(m.Panels.Type).X, 1);
            m.Window.Width = 1400; Ui.Pump();
            Assert.Equal(700, m.Placed(m.Panels.Type).X, 2);
        }
        PickerPlaces.Set("type", new PickerPlace { Own = true, ScreenX = 50000, ScreenY = -9000 });
        using (var m = new Main(forget: false))
        {
            m.Click(m.Left);
            var w = m.Panels.Type.Window!;
            Assert.Contains(w.Screens.All, s => s.WorkingArea.Contains(w.Position));
        }
        Main.Forget();
    });

    [Fact]
    public void Without_The_Overlay_It_Has_A_Window_And_A_Pinned_One_Comes_Back() => Ui.Run(() =>
    {
        using var m = new Main();
        m.Overlay.Usable = false; Ui.Pump();
        var h = m.Panels.Type;
        m.Click(m.Left);
        Assert.True(h.IsOpen && !h.OnPicture);
        Assert.Equal(400, h.Window!.Bounds.Width, 1);        // as narrow as on the picture
        m.Key(PhysicalKey.Escape, h.Window);
        Assert.False(h.IsOpen);

        m.Click(m.Left);
        m.Click(h.Frame!.Pin);
        var window = h.Window;
        m.Overlay.Usable = true; Ui.Pump();
        Assert.True(h.OnPicture && h.HasKeyboard && !window!.IsVisible);
        m.Overlay.Usable = false; Ui.Pump();                 // Mini Mode, or the native window took over
        Assert.True(h.IsOpen && !h.OnPicture);
        m.Overlay.Usable = true; Ui.Pump();
        Assert.True(h.OnPicture);
        m.Click(h.Frame!.Pin);
        m.Overlay.Usable = false; Ui.Pump();
        Assert.False(h.IsOpen);
        Assert.True(m.Sponge.IsFocused);
        m.Overlay.Usable = true;
        m.Click(m.Left);
        m.Panels.Type.Window?.Close();
        m.Panels.CloseAll();
        Assert.Empty(m.Window.OwnedWindows);
    });

    [Fact]
    public void Pinned_It_Fades_While_The_Pointer_Is_On_The_Picture() => Ui.Run(() =>
    {
        using var m = new Main();
        var h = m.Panels.Type;
        m.Click(m.Left);
        m.Window.MouseMove(new Point(1200, 700));
        Assert.Equal(1, h.Frame!.Opacity);
        m.Click(h.Frame.Pin);
        double Now() { m.Wait(300); return h.Frame!.Opacity; }
        m.Window.MouseMove(new Point(1200, 700));
        Assert.Equal(PickerPanelHost.Faded, Now(), 2);
        m.Key(PhysicalKey.ArrowDown);
        Assert.Equal(1, Now(), 2);
        m.Window.MouseMove(new Point(1201, 700));
        Assert.Equal(PickerPanelHost.Faded, Now(), 2);
        m.Window.MouseMove(m.At(h.Frame));
        Assert.Equal(1, Now(), 2);
        m.Window.MouseMove(new Point(700, 20));              // the toolbar
        Assert.Equal(1, Now(), 2);
    });

    /// <summary>With the real shell: everything a region changes is as before after Esc.</summary>
    [Fact]
    public void Esc_Puts_The_Whole_Picture_Back() => Ui.Run(() =>
    {
        var vs = new FractalViewState { FractalType = FractalType.Julia, CenterX = 0.1, CenterY = 0.2, Zoom = 3 };
        using var host = new FractalRenderHost(new PanelWidthTests.NullRenderer(), vs, 64, 36, ColorPalette.BuiltIns[0]);
        var themes = new HostColorThemeService(host);
        var shell = new ShellViewModel(host, new FractalInputController(vs), themes, new HostHelpContentProvider());
        shell.Main.SetFractalTypeSilent(FractalType.Julia);
        var p = vs.FractalParameters;
        p.JuliaC = new System.Numerics.Complex(0.321, -0.2);
        p.Relief2DEnabled = true;
        string theme = ColorPalette.GetStaticName(ColorPalette.BuiltIns[1]), other = ColorPalette.GetStaticName(ColorPalette.BuiltIns[4]);
        shell.FloatingMenu.SelectedTheme = theme;
        shell.Main.IterLocked = true;
        string Now() => System.Text.Json.JsonSerializer.Serialize(new
        {
            vs.CenterX, vs.CenterY, vs.Zoom, vs.FractalType, Quality = vs.Quality?.Name, vs.IterLocked, vs.PreferredIterations, p,
            shell.FloatingMenu.SelectedTheme, Region = shell.Main.SelectedRegion, Type = shell.Main.SelectedFractalType, Map = themes.GetActiveThemeName(),
            shell.Main.PaletteCycleEnabled,
        });
        shell.RefreshQuickSwitch();
        var q = shell.QuickSwitch;
        string before = Now();
        q.Browsing = true;
        var all = q.Rows.Where(r => r.Entry != null).Select(r => r.Entry!).ToList();
        var regions = all.Where(e => e.Group == "Regions").ToList();
        Assert.True(regions.Count > 1);
        foreach (var e in regions.Concat(all.Where(e => e.Group == "Themes").Take(2)).Concat(all.Where(e => e.Group == "Fractal types" || e.Group == "Types").Take(3)))
            q.Choose(e);
        Assert.NotEqual(before, Now());
        q.Revert();
        Assert.Equal(before, Now());
        Assert.Same(p, vs.FractalParameters);

        // Kept, Backspace goes to the view from before browsing.
        q.Choose(regions[0]); q.Choose(regions[1]);
        q.Keep();
        Assert.Equal(regions[1].Title, shell.Main.SelectedRegion);
        Assert.True(shell.GoBack());
        Assert.Equal((0.1, 3.0, FractalType.Julia), (vs.CenterX, vs.Zoom, vs.FractalType));

        // A theme leaves the place alone, also on the way back.
        var g = shell.ThemeGallery;
        g.Browsing = true;
        g.Opening();
        g.Apply(other);
        Assert.Equal(other, shell.FloatingMenu.SelectedTheme);
        vs.CenterX = 0.7;
        g.Revert();
        Assert.Equal((theme, theme, 0.7), (shell.FloatingMenu.SelectedTheme, themes.GetActiveThemeName(), vs.CenterX));
        g.Closed();
    });
}
