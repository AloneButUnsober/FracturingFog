// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data.Converters;
using Avalonia.Layout;
using Avalonia.Media;

using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.Themes;
using FracturingFog.UI.Avalonia.ViewModels;

using AvBinding = Avalonia.Data.Binding;
using AvBindingMode = Avalonia.Data.BindingMode;
using FfHelp = FracturingFog.UI.Avalonia.Controls.Help;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>#2494 (board 65) — the Equation Morph panel: two equations, a strip of small frames, t, and the output.
/// Everything wraps, so a narrow window cuts nothing off (#532). DataContext: <see cref="EquationMorphViewModel"/>.</summary>
public sealed class EquationMorphView : UserControl
{
    private static readonly IBrush Dim = Brush.Parse("#9B9B9B"), Line = Brush.Parse("#2E2E2E"), Warn = Brush.Parse("#FFCC00"), Good = Brush.Parse("#80E080");
    private static readonly FontFamily Mono = new("Consolas, monospace");

    /// <summary>Asks for the Examples picker beside a button; true for A.</summary>
    public event Action<Control, bool>? ExamplesRequested;

    public EquationMorphView()
    {
        RedesignTheme.Apply(this);
        FfHelp.SetTopic(this, "form.equation-morph");

        var page = new StackPanel { Spacing = 8, Margin = new Thickness(12) };
        page.Children.Add(new CardPanel { CardMinWidth = 300, Children = { Side("A"), Side("B") } });
        page.Children.Add(Shown(Text(nameof(EquationMorphViewModel.Problem), Warn), nameof(EquationMorphViewModel.Problem)));
        page.Children.Add(Heading("Preview", "six frames at the live view; click one to go to its t"));
        page.Children.Add(BuildStrip());
        page.Children.Add(BuildT());
        page.Children.Add(Heading("Output", "frames are drawn beside the live render, with the settings of the Equation Studio"));
        page.Children.Add(BuildFrames());
        page.Children.Add(new OutputProfileLine());
        page.Children.Add(BuildFolder());

        var foot = BuildFoot();
        DockPanel.SetDock(foot, Dock.Bottom);
        Content = new DockPanel
        {
            Children = { foot, new ScrollViewer { Content = page, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled } },
        };
    }

    private Control Side(string side)
    {
        var name = new TextBlock { Text = side, FontWeight = FontWeight.Bold, FontSize = 14, VerticalAlignment = VerticalAlignment.Center };
        var pick = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, PlaceholderText = "Typed" };
        AutomationProperties.SetName(pick, "Equation " + side);
        pick.Bind(ItemsControl.ItemsSourceProperty, new AvBinding($"{side}.{nameof(MorphSide.Choices)}"));
        pick.Bind(SelectingItemsControl.SelectedItemProperty, new AvBinding($"{side}.{nameof(MorphSide.Choice)}") { Mode = AvBindingMode.TwoWay });
        ToolTip.SetTip(pick, "The current equation, an example or a saved equation");
        var examples = new Button { Classes = { "action", "neutral" }, Content = "Examples…" };
        ToolTip.SetTip(examples, "Choose it in the Examples picker, with a picture of each");
        examples.Click += (_, _) => ExamplesRequested?.Invoke(examples, side == "A");
        Grid.SetColumn(pick, 1);
        Grid.SetColumn(examples, 2);

        var text = new TextBox { FontFamily = Mono, FontSize = 13, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, MinHeight = 34, MaxHeight = 120, Margin = new Thickness(0, 6, 0, 0) };
        AutomationProperties.SetName(text, $"Equation {side}, as text");
        text.Bind(TextBox.TextProperty, new AvBinding($"{side}.{nameof(MorphSide.Text)}") { Mode = AvBindingMode.TwoWay });
        return new StackPanel
        {
            Children = { new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 8, Children = { name, pick, examples } }, text },
        };
    }

    private static Control Heading(string title, string note) => new WrapPanel
    {
        Margin = new Thickness(0, 8, 0, 0),
        Children =
        {
            new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 10, 0) },
            new TextBlock { Text = note, Foreground = Dim, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap },
        },
    };

    private Control BuildStrip()
    {
        var strip = new ItemsControl
        {
            ItemsPanel = new FuncTemplate<Panel?>(() => new CardPanel { CardMinWidth = 104 }),
            ItemTemplate = new FuncDataTemplate<MorphFrame>((f, _) =>
            {
                var picture = new Image { Stretch = Stretch.Uniform };
                picture.Bind(Image.SourceProperty, new AvBinding(nameof(MorphFrame.Picture)));
                var b = new Button
                {
                    Padding = new Thickness(2), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Content = new StackPanel
                    {
                        Children =
                        {
                            new Border { Background = Brush.Parse("#101010"), MinHeight = 58, Child = picture },
                            new TextBlock { Text = f?.Label, FontSize = 11, Foreground = Dim, HorizontalAlignment = HorizontalAlignment.Center },
                        },
                    },
                };
                b.Click += (_, _) => { if (DataContext is EquationMorphViewModel vm && f != null) vm.T = f.T; };
                return b;
            }),
        };
        strip.Bind(ItemsControl.ItemsSourceProperty, new AvBinding(nameof(EquationMorphViewModel.Strip)));
        return strip;
    }

    private static Control BuildT()
    {
        var slider = new Slider { Minimum = 0, Maximum = 1, SmallChange = 0.01, LargeChange = 0.1, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(slider, "t");
        slider.Bind(RangeBase.ValueProperty, new AvBinding(nameof(EquationMorphViewModel.T)) { Mode = AvBindingMode.TwoWay });
        var field = Number(nameof(EquationMorphViewModel.T), 0, 1, 0.01m, NumKind.Short);
        var show = new CheckBox { Content = "Show t on render", VerticalAlignment = VerticalAlignment.Center };
        show.Bind(ToggleButton.IsCheckedProperty, new AvBinding(nameof(EquationMorphViewModel.ShowOnRender)) { Mode = AvBindingMode.TwoWay });
        ToolTip.SetTip(show, "The live render draws the blend at t. Turn it off, or close this panel, and it draws the equation of the editor again.");
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 8, Children = { new TextBlock { Text = "t", VerticalAlignment = VerticalAlignment.Center }, slider, field } };
        Grid.SetColumn(slider, 1);
        Grid.SetColumn(field, 2);
        return new StackPanel { Spacing = 2, Children = { row, show } };
    }

    private static Control BuildFrames()
    {
        var frames = Number(nameof(EquationMorphViewModel.FrameCount), 2, 100000, 1, NumKind.Count);
        ToolTip.SetTip(frames, "The first frame is A and the last is B");
        var length = Text(nameof(EquationMorphViewModel.Length), Dim);
        length.VerticalAlignment = VerticalAlignment.Center;
        return new WrapPanel { ItemSpacing = 8, LineSpacing = 4, Children = { new TextBlock { Text = "Frames", VerticalAlignment = VerticalAlignment.Center }, frames, length } };
    }

    private static Control BuildFolder()
    {
        var box = new TextBox();
        AutomationProperties.SetName(box, "Folder");
        box.Bind(TextBox.TextProperty, new AvBinding(nameof(EquationMorphViewModel.Folder)) { Mode = AvBindingMode.TwoWay, UpdateSourceTrigger = global::Avalonia.Data.UpdateSourceTrigger.LostFocus });
        ToolTip.SetTip(box, "Where the video, or the folder with the PNG sequence, is written. The Output profile's folder, unless you choose another one here.");
        var browse = new Button { Classes = { "action", "neutral" }, Content = "Browse…" };
        browse.Bind(Button.CommandProperty, new AvBinding(nameof(EquationMorphViewModel.BrowseCommand)));
        Grid.SetColumn(box, 1);
        Grid.SetColumn(browse, 2);
        return new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 8, Children = { new TextBlock { Text = "Folder", VerticalAlignment = VerticalAlignment.Center }, box, browse } };
    }

    private static Control BuildFoot()
    {
        var bar = new ProgressBar { Minimum = 0, Maximum = 1, Height = 4, MinWidth = 0 };
        bar.Bind(RangeBase.ValueProperty, new AvBinding(nameof(EquationMorphViewModel.Progress)));
        var status = Text(nameof(EquationMorphViewModel.Status), Good);
        status.Bind(TextBlock.ForegroundProperty, new AvBinding(nameof(EquationMorphViewModel.StatusIsWarning)) { Converter = new FuncValueConverter<bool, IBrush>(w => w ? Warn : Good) });
        Shown(status, nameof(EquationMorphViewModel.Status));
        var buttons = new WrapPanel { ItemSpacing = 8, LineSpacing = 4, HorizontalAlignment = HorizontalAlignment.Right };
        foreach (var (text, command, tip, kind) in new[]
        {
            ("Copy as command", nameof(EquationMorphViewModel.CopyCommand), "Copy the batch command of the picture at t. A whole morph has no batch flag yet.", "neutral"),
            ("Stop", nameof(EquationMorphViewModel.StopCommand), "Ends the export; the frames drawn so far are written", "neutral"),
            ("▶ Start", nameof(EquationMorphViewModel.StartCommand), "Draw all frames and write them as the Output profile says", "go"),
        })
        {
            var b = new Button { Classes = { "action", kind }, Content = text };
            b.Bind(Button.CommandProperty, new AvBinding(command));
            ToolTip.SetTip(b, tip);
            buttons.Children.Add(b);
        }
        return new Border { BorderBrush = Line, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(12, 8), Child = new StackPanel { Spacing = 6, Children = { bar, status, buttons } } };
    }

    private static NumericUpDown Number(string path, decimal min, decimal max, decimal step, NumKind kind)
    {
        var n = new NumericUpDown { Minimum = min, Maximum = max, Increment = step, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(n, path == nameof(EquationMorphViewModel.T) ? "t" : "Frames");
        Num.SetKind(n, kind);
        n.Bind(NumericUpDown.ValueProperty, new AvBinding(path) { Mode = AvBindingMode.TwoWay, Converter = Num.Exact });
        return n;
    }

    private static TextBlock Text(string path, IBrush brush)
    {
        var t = new TextBlock { Foreground = brush, FontSize = 12, TextWrapping = TextWrapping.Wrap };
        t.Bind(TextBlock.TextProperty, new AvBinding(path));
        return t;
    }

    private static TextBlock Shown(TextBlock t, string path)
    {
        t.Bind(IsVisibleProperty, new AvBinding(path) { Converter = StringConverters.IsNotNullOrEmpty });
        return t;
    }
}
