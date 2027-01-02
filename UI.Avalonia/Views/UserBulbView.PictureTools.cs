// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2515 (board 14) — what lies over the docked render of the User Bulb editor: the gestures, three buttons,
// and what they show or hide: Julia c (a pad and sliders), Light (the compass) and Stats.

using System;
using System.Globalization;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

using FracturingFog.Render;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.Services;
using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Views;

public sealed partial class UserBulbView
{
    /// <summary>The buttons on the docked picture and their panels.</summary>
    private sealed class PictureTools
    {
        private static readonly IBrush Text = new SolidColorBrush(Color.Parse("#DCDCDC"));
        private readonly DockedRenderFrame _frame;
        private readonly TextBlock _stats = new() { FontSize = 11, Foreground = Text, TextAlignment = TextAlignment.Center };
        private readonly Border _statsPill;
        private readonly ToggleButton? _showStats;
        private long _ms;

        /// <summary>The gestures and the buttons, with the statistics under them.</summary>
        public Control Top { get; }

        /// <summary>Julia c above the light compass, in the corner.</summary>
        public Control Panel { get; }

        /// <summary>The strip along the bottom, which leaves room for what is in the corner.</summary>
        public Border Bottom { get; } = new() { Classes = { "overlayPill" }, Padding = new Thickness(10, 6) };

        public PictureTools(DockedRenderFrame frame, AngleCompass light)
        {
            _frame = frame;
            var lightPill = new Border { Classes = { "overlayPill" }, CornerRadius = new CornerRadius(70), Padding = new Thickness(4), Child = light, HorizontalAlignment = HorizontalAlignment.Right };
            var julia = new Border { Classes = { "overlayPill" }, CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 6), Child = JuliaPanel(), HorizontalAlignment = HorizontalAlignment.Right };
            _statsPill = new Border { Classes = { "overlayPill" }, HorizontalAlignment = HorizontalAlignment.Center, Child = _stats };
            var gestures = new Border
            {
                Classes = { "overlayPill" },
                Child = new TextBlock { Text = "Orbit: drag · Zoom: wheel · Pan: right-drag", FontSize = 11, Foreground = Text, VerticalAlignment = VerticalAlignment.Center },
            };
            _statsPill.IsVisible = false;   // until there is something to say
            _showStats = Toggle("Stats", "Stats", true, "Show the time a frame takes, its size, and what the rays do: steps each takes, and how many run out of steps (raise Max steps when that leaves holes)", _ => ShowStats());
            void Room() => Bottom.Margin = new Thickness(0, 0, julia.IsVisible ? 198 : lightPill.IsVisible ? 150 : 0, 0);
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 6,
                Children =
                {
                    Toggle("Julia c", "JuliaC", false, "Show a pad to drag the constant c of Julia mode", on => { julia.IsVisible = on; Room(); }),
                    Toggle("Light", "Light", true, "Show the compass that aims the light", on => { lightPill.IsVisible = on; Room(); }),
                    _showStats,
                },
            };
            Top = new StackPanel
            {
                Spacing = 6,
                Children = { new WrapPanel { ItemSpacing = 8, LineSpacing = 6, HorizontalAlignment = HorizontalAlignment.Center, Children = { gestures, buttons } }, _statsPill },
            };
            Panel = new StackPanel { Spacing = 8, Children = { julia, lightPill } };

            frame.Mirror.FrameShown += (_, _) => ShowStats();
            frame.Mirror.AttachedToVisualTree += (_, _) => { frame.Host.FrameCompleted -= OnFrame; frame.Host.FrameCompleted += OnFrame; };
            frame.Mirror.DetachedFromVisualTree += (_, _) => frame.Host.FrameCompleted -= OnFrame;
        }

        private static ToggleButton Toggle(string label, string key, bool usual, string tip, Action<bool> show)
        {
            key = "UserBulb.Show." + key;
            var b = new ToggleButton { Classes = { "chip" }, Content = label, IsChecked = DslEditorPrefsService.GetShown(key, usual) };
            b.IsCheckedChanged += (_, _) => { bool on = b.IsChecked == true; show(on); DslEditorPrefsService.SetShown(key, on); };
            show(b.IsChecked == true);
            ToolTip.SetTip(b, tip);
            return b;
        }

        // ── Julia c ─────────────────────────────────────────────────────────

        private static Control JuliaPanel()
        {
            static Binding To(string path, BindingMode mode = BindingMode.TwoWay) => new(path) { Mode = mode };
            var on = new CheckBox { Content = "Julia mode (fix c)", FontSize = 11, MinHeight = 0, Padding = new Thickness(6, 0, 0, 0) };
            on.Bind(ToggleButton.IsCheckedProperty, To(nameof(UserBulbViewModel.JuliaMode)));

            var pad = new PointPad { Width = 130, Height = 130, HorizontalAlignment = HorizontalAlignment.Center };
            pad.Bind(PointPad.XProperty, To(nameof(UserBulbViewModel.JuliaCX)));
            pad.Bind(PointPad.YProperty, To(nameof(UserBulbViewModel.JuliaCY)));
            ToolTip.SetTip(pad, "Drag: c.x to the right, c.y up, from -2 to 2. Arrow keys: 0.01, with Shift 0.001.");
            global::Avalonia.Automation.AutomationProperties.SetName(pad, "c.x and c.y");

            TextBlock Value(string label, string path)
            {
                var t = new TextBlock { FontSize = 11, Foreground = Text, VerticalAlignment = VerticalAlignment.Center };
                t.Bind(TextBlock.TextProperty, new Binding(path) { StringFormat = label + " {0:0.000}", ConverterCulture = CultureInfo.InvariantCulture });
                return t;
            }
            Grid Row(string label, string path)
            {
                var slider = new UnclampedSlider { Minimum = -2, Maximum = 2, MinWidth = 90 };
                slider.Bind(RangeBase.ValueProperty, To(path));
                global::Avalonia.Automation.AutomationProperties.SetName(slider, "c." + label);
                var g = new Grid { ColumnDefinitions = new ColumnDefinitions("52,*"), Children = { Value(label, path), slider } };
                Grid.SetColumn(slider, 1);
                return g;
            }
            var w = Row("w", nameof(UserBulbViewModel.JuliaCW));
            w.Bind(IsVisibleProperty, To(nameof(UserBulbViewModel.QuatEnabled), BindingMode.OneWay));
            var body = new StackPanel
            {
                Spacing = 2,
                Children =
                {
                    pad,
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center, Children = { Value("x", nameof(UserBulbViewModel.JuliaCX)), Value("y", nameof(UserBulbViewModel.JuliaCY)) } },
                    Row("z", nameof(UserBulbViewModel.JuliaCZ)),
                    w,
                },
            };
            body.Bind(IsEnabledProperty, To(nameof(UserBulbViewModel.JuliaMode), BindingMode.OneWay));
            return new StackPanel { Spacing = 4, Width = 170, Children = { on, body } };
        }

        // ── Stats ───────────────────────────────────────────────────────────

        // On a render thread.
        private void OnFrame(object? sender, RenderFrameInfo info)
        {
            _ms = info.ElapsedMs;
            Dispatcher.UIThread.Post(ShowStats, DispatcherPriority.Background);
        }

        private void ShowStats()
        {
            var size = _frame.Mirror.FrameSize;
            _statsPill.IsVisible = _showStats?.IsChecked == true && size.Width > 0;
            if (!_statsPill.IsVisible) return;
            _stats.Text = StatsText(_ms, size.Width, size.Height, _frame.Mirror.MirrorFps, _frame.Host.LastMarch);
        }
    }

    /// <summary>The statistics on the picture; without a count of the steps (GPU, another type) one line.</summary>
    internal static string StatsText(long ms, int width, int height, int fps, MarchStats? march)
        => string.Create(CultureInfo.InvariantCulture, $"{ms} ms · {width}×{height} · {fps} fps")
         + (march is { Rays: > 0 } m ? string.Create(CultureInfo.InvariantCulture, $"\n{m.StepsPerRay:0.0} steps a ray · {m.OutOfStepsShare * 100:0.0} % ran out of steps") : "");
}
