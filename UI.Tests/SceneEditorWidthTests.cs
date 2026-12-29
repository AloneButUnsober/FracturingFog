// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;

using FracturingFog.Inspector;
using FracturingFog.Hosting;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.Abstractions.Animation;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.Controls.SceneTimeline;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.UI.Avalonia.Views;
using FracturingFog.ViewState;

using Xunit;

namespace FracturingFog.UI.Tests;

/// <summary>#2461, #2462: controls in narrow windows. #2463: drags on the scene timeline.</summary>
public class SceneEditorWidthTests
{
    private static FractalRenderHost Host() => new(new PanelWidthTests.NullRenderer(), new FractalViewState { FractalType = FractalType.Mandelbrot, Zoom = 1 }, 64, 36, ColorPalette.BuiltIns[0]);

    private static readonly Type[] Leaves = [typeof(Button), typeof(ToggleButton), typeof(RadioButton), typeof(CheckBox), typeof(ComboBox), typeof(TextBox), typeof(NumericUpDown), typeof(TextBlock), typeof(HelpButton)];

    // Controls that take a click or are read, not parts of others; those scrolled out of a list do not count.
    private static void AssertNoneOverlapsOrLeaves(Window w, string at)
    {
        var all = w.GetVisualDescendants().OfType<Control>()
            .Where(c => Leaves.Contains(c.GetType()) && c.IsEffectivelyVisible && c.TemplatedParent == null && c.Bounds.Width > 0 && c.Bounds.Height > 0
                        && !c.GetVisualAncestors().OfType<Control>().Any(a => Leaves.Contains(a.GetType())))
            .Select(c =>
            {
                var r = new Rect(c.TranslatePoint(default, w)!.Value, c.Bounds.Size);
                bool scrolled = false;
                foreach (var s in c.GetVisualAncestors().OfType<ScrollContentPresenter>())
                {
                    var view = new Rect(s.TranslatePoint(default, w)!.Value, s.Bounds.Size);
                    if (r.Bottom > view.Bottom || r.Y < view.Y) scrolled = true;
                }
                return (C: c, R: r, Scrolled: scrolled);
            }).Where(x => !x.Scrolled).ToList();
        Assert.True(all.Count > 15, $"{at}: {all.Count} controls");
        string Name(Control c) => $"{c.GetType().Name} \"{(c as TextBlock)?.Text ?? (c as ContentControl)?.Content as string ?? c.Name}\"";
        foreach (var (c, r, _) in all)
            Assert.True(r.X >= -0.5 && r.Right <= w.Bounds.Width + 0.5, $"{at}: {Name(c)} from {r.X:0} to {r.Right:0} in a window of {w.Bounds.Width:0}");
        for (int i = 0; i < all.Count; i++)
            for (int j = i + 1; j < all.Count; j++)
            {
                var o = all[i].R.Intersect(all[j].R);
                Assert.True(o.Width <= 1 || o.Height <= 1, $"{at}: {Name(all[i].C)} {all[i].R} lies over {Name(all[j].C)} {all[j].R}");
            }
    }

    // The items of a wrapped bar stand beside each other, not spread over the line.
    private static void AssertBarsClose(Window w, string at)
    {
        foreach (var bar in w.GetVisualDescendants().OfType<FlexPanel>().Where(b => b.IsEffectivelyVisible && b.JustifyContent == FlexJustifyContent.FlexStart))
        {
            var items = bar.Children.Where(c => c.IsVisible).ToList();
            for (int i = 1; i < items.Count; i++)
                if (items[i].Bounds.X > items[i - 1].Bounds.X)
                    Assert.True(Math.Abs(items[i].Bounds.X - items[i - 1].Bounds.Right - bar.ColumnSpacing) <= 1.5, $"{at}: {items[i - 1].Bounds} then {items[i].Bounds}");
        }
    }

    private static readonly double[] Widths = [380, 420, 480, 540, 559, 560, 600, 640, 700, 760, 820, 860, 900, 960, 999, 1000, 1080, 1200, 1400];

    [Fact]
    public void The_Scene_Editor_fits_every_width() => Ui.Run(() =>
    {
        using var host = Host();
        var view = new SceneEditorView();
        var frame = new DockedRenderFrame(view, Guid.NewGuid().ToString("N"), host, null, () => null);
        var w = new Window { Content = frame, DataContext = new SceneEditorViewModel(new HostColorThemeService(host)), Width = 1400, Height = 1000 };
        w.Show();
        Ui.Pump();
        foreach (double x in Widths.Concat(Widths.Reverse()))
        {
            w.Width = x;
            Ui.Pump();
            AssertNoneOverlapsOrLeaves(w, $"{x} px");
            AssertBarsClose(w, $"{x} px");
            var line = w.GetVisualDescendants().OfType<SceneTimelineCanvas>().Single();
            Assert.True(line.Bounds.Width >= 200, $"{x} px: timeline {line.Bounds.Width:0}");
        }
        w.Close();
    });

    [Theory]
    [InlineData(1700)]
    [InlineData(800)]
    [InlineData(500)]
    public void The_divider_resizes_what_is_above_and_below_it(double width) => Ui.Run(() =>
    {
        using var host = Host();
        var view = new SceneEditorView();
        var frame = new DockedRenderFrame(view, Guid.NewGuid().ToString("N"), host, null, () => null);
        var w = new Window { Content = frame, DataContext = new SceneEditorViewModel(new HostColorThemeService(host)), Width = width, Height = 1000 };
        w.Show();
        Ui.Pump();
        bool docked = width >= DockedRenderLayout.DockedFrom;
        Assert.Equal(docked, frame.Mode == DockedRenderMode.Docked);
        var split = w.GetVisualDescendants().OfType<GridSplitter>().Single(s => s.IsEffectivelyVisible && s.ResizeDirection == GridResizeDirection.Rows);
        Rect Of(Control c) => new(c.TranslatePoint(default, w)!.Value, c.Bounds.Size);
        var play = w.GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("go") && b.Command == ((SceneEditorViewModel)w.DataContext!).PlayPauseCommand);
        var timeline = w.GetVisualDescendants().OfType<SceneTimelineCanvas>().Single();
        void Drag(double by)
        {
            var at = Of(split).Center;
            w.MouseMove(at); w.MouseDown(at, MouseButton.Left);
            for (int i = 1; i <= 10; i++) { w.MouseMove(at + new Vector(0, by * i / 10), RawInputModifiers.LeftMouseButton); Ui.Pump(); }
            w.MouseUp(at + new Vector(0, by), MouseButton.Left);
            Ui.Pump();
        }
        foreach (double by in new[] { 80.0, -150, 40, 2000, -3000, 200 })
        {
            Rect line = Of(split), mirror = docked ? Of(frame.Mirror) : default, button = Of(play), time = Of(timeline);
            Drag(by);
            double moved = Of(split).Y - line.Y;
            if (Math.Abs(by) <= 200) Assert.Equal(by, moved, 1.5);
            Assert.InRange(Of(split).Y, 120, w.Bounds.Height - 120);
            if (docked)
            {
                // The render keeps its top and takes the height; its controls stay between it and the divider.
                Assert.Equal(mirror.Y, Of(frame.Mirror).Y, 1.0);
                Assert.Equal(mirror.Height + moved, Of(frame.Mirror).Height, 1.5);
                Assert.Equal(button.Y + moved, Of(play).Y, 1.5);
                Assert.Equal(time.Y + moved, Of(timeline).Y, 1.5);
                Assert.True(Of(play).Bottom <= Of(split).Y && Of(play).Y >= Of(frame.Mirror).Bottom);
            }
            else
            {
                Assert.Equal(button, Of(play));
                Assert.Equal(time.Y, Of(timeline).Y, 1.0);
            }
        }
        w.Content = null;
        frame.Content = null;
        w.Close();
    });

    [Fact]
    public void The_Animation_Editor_fits_every_width() => Ui.Run(() =>
    {
        using var host = Host();
        var w = new Window { Content = new AnimationEditorView(), DataContext = new AnimationEditorViewModel(new HostColorThemeService(host), new FractalParameters()), Width = 1400, Height = 1000 };
        w.Show();
        foreach (double h in new[] { 1000.0, 640 })
        foreach (double x in Widths.Where(x => x >= 540))
        {
            (w.Width, w.Height) = (x, h);
            Ui.Pump();
            AssertNoneOverlapsOrLeaves(w, $"{x} px");
            AssertBarsClose(w, $"{x} px");
        }
        w.Close();
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Every_slider_of_the_inspectors_has_room(bool lighting) => Ui.Run(() =>
    {
        Control dialog = lighting ? new LightingFxDialog() : new Relief3DDialog();
        var w = dialog as Window ?? new Window { Content = dialog };
        (w.DataContext, w.SizeToContent, w.Height, w.MinWidth) = (new FractalParamsViewModel(lighting ? FractalType.Mandelbulb : FractalType.Mandelbrot, new FractalParameters()), SizeToContent.Manual, 900, 0);
        w.Width = 1200;
        w.Show();
        Ui.Pump();
        var view = w.GetVisualDescendants().OfType<InspectorView>().Single();
        int seen = 0;
        foreach (var section in lighting ? InspectorSchemas.LightingFx : InspectorSchemas.Relief3D)
            foreach (double x in new[] { 440, 560, 640, InspectorView.CompactBelow - 1, InspectorView.CompactBelow, 760, 900 })
            {
                w.Width = x;
                Ui.Pump();
                view.RestorePanel(section.Key, 0);
                Ui.Pump();
                foreach (var s in view.GetVisualDescendants().OfType<Slider>().Where(s => s.IsEffectivelyVisible))
                {
                    seen++;
                    Assert.True(s.Bounds.Width >= 60, $"{section.Key} at {x} px: a slider of {s.Bounds.Width:0} px");
                }
            }
        Assert.True(seen > 50, $"{seen} sliders");
        w.Close();
    });

    // ── The timeline ────────────────────────────────────────────────────────

    private sealed class Line : IDisposable
    {
        public readonly SceneEditorViewModel Vm;
        public readonly SceneTimelineCanvas Canvas;
        public readonly Window Window;
        private readonly FractalRenderHost _host = Host();

        public Line()
        {
            Vm = new SceneEditorViewModel(new HostColorThemeService(_host));
            while (Vm.Shots.Count < 2) Vm.AddShotCommand.Execute().Subscribe(_ => { });
            (Vm.Shots[0].DurationSeconds, Vm.Shots[1].DurationSeconds) = (7.25, 6);
            (Vm.Shots[1].Transition, Vm.Shots[1].TransitionSeconds) = (SceneTransitionKind.Crossfade, 2);
            Vm.SelectShot(Vm.Shots[0]);
            Canvas = new SceneTimelineCanvas { VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Top };
            Window = new Window { Content = Canvas, DataContext = Vm, Width = 900, Height = 700 };
            Window.Show();
            Ui.Pump();
        }

        public double LaneY(SceneLaneKind kind)
        {
            double y = 0;
            foreach (var l in Vm.Lanes) { if (l.Kind == kind) return y + l.Height / 2; y += l.Height; }
            throw new InvalidOperationException(kind.ToString());
        }

        public Point At(double seconds, SceneLaneKind lane) => new(Canvas.Scale.X(seconds), LaneY(lane));
        public void Move(Point p, bool pressed) { Window.MouseMove(p, pressed ? RawInputModifiers.LeftMouseButton : RawInputModifiers.None); Ui.Pump(); }
        public void Press(Point p) { Move(p, false); Window.MouseDown(p, MouseButton.Left); Ui.Pump(); }
        public void Release(Point p) { Window.MouseUp(p, MouseButton.Left); Ui.Pump(); }
        public void Dispose() { Window.Close(); _host.Dispose(); }
    }

    public static readonly TheoryData<string> Grips = ["clip edge", "transition", "camera key", "zoom key", "global key"];

    // Where to press, and the value the drag changes.
    private static (Point Press, Func<double> Value) Grip(Line l, string what)
    {
        var (first, second) = (l.Vm.Shots[0], l.Vm.Shots[1]);
        switch (what)
        {
            case "clip edge": return (l.At(7.25, SceneLaneKind.Shots) - new Vector(3, 0), () => first.DurationSeconds);
            case "transition":
                var slot = l.Vm.ShotSlots()[1];
                return (l.At(slot.Start + 2, SceneLaneKind.Shots), () => second.TransitionSeconds);
            case "camera key":
                first.FractalType = FractalType.Mandelbulb;
                l.Vm.SelectShot(first);
                Ui.Pump();
                l.Vm.AddCameraKeyAt(first, 3);
                Ui.Pump();
                var cam = first.CameraKeys[^1];
                cam.Time = 3.03;
                Ui.Pump();
                return (l.At(3.03, SceneLaneKind.Camera), () => cam.Time);
            case "zoom key":
                first.AddView2DKeyCommand.Execute().Subscribe(_ => { });
                Ui.Pump();
                var key = first.Camera2DKeys[^1];
                key.Time = 3.03;
                Ui.Pump();
                return (l.At(3.03, SceneLaneKind.Camera), () => key.Time);
            default:
                var track = l.Vm.AddGlobalTrack(l.Vm.AvailableGlobalTargets[0]);
                var g = l.Vm.AddGlobalKeyAt(track, 4, (track.Range.Item1 + track.Range.Item2) / 2);
                Ui.Pump();
                return (l.At(4, SceneLaneKind.Global), () => g.Time);
        }
    }

    [Theory, MemberData(nameof(Grips))]
    public void A_drag_moves_and_a_shaking_click_does_not(string what) => Ui.Run(() =>
    {
        using (var click = new Line())
        {
            var (at, held) = Grip(click, what);
            double before = held();
            click.Press(at);
            click.Move(at + new Vector(2, 1), true);
            click.Release(at + new Vector(2, 1));
            Assert.Equal(before, held());
        }
        using var l = new Line();
        var (p, value) = Grip(l, what);
        double was = value();
        l.Press(p);
        for (int i = 1; i <= 10; i++) l.Move(p + new Vector(i * 6, 0), true);
        l.Release(p + new Vector(60, 0));
        // As far as the mouse went, wherever in the grip it was pressed.
        Assert.Equal(was + 60 / l.Canvas.Scale.PixelsPerSecond, value(), 0.11);
        double now = value();
        l.Move(p, false);
        Assert.Equal(now, value());
    });

    [Theory, MemberData(nameof(Grips))]
    public void A_drag_that_loses_the_mouse_ends_and_puts_the_value_back(string what) => Ui.Run(() =>
    {
        foreach (bool leaves in new[] { true, false })
        {
            using var l = new Line();
            var (p, value) = Grip(l, what);
            double was = value();
            l.Press(p);
            l.Move(p + new Vector(40, 0), true);
            Assert.NotEqual(was, value());
            if (leaves)
            {
                // As when the layout of the editor changes.
                l.Window.Content = null;
                Ui.Pump();
                Assert.Equal(was, value());
                l.Window.Content = l.Canvas;
                Ui.Pump();
            }
            l.Move(p + new Vector(70, 0), false);
            l.Move(p + new Vector(90, 0), false);
            Assert.Equal(was, value());
        }
    });
}
