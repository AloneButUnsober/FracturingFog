// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Controls/ToolTitleBar.cs
//
// #2471 — the title bar of a tool window, drawn by FF in the place of the system's: name, then
// Compact, Pin, F1, Minimise, Maximise and Close. The system still sees a title bar there
// (WindowDecorationProperties.ElementRole), so moving, snapping, the double click, the right-click
// menu and Windows 11's snap layouts are its own and not imitated here.

using System;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

using FracturingFog.UI.Avalonia.Services;

namespace FracturingFog.UI.Avalonia.Controls;

internal sealed class ToolTitleBar : Border
{
    /// <summary>Height at 100 % UI scale.</summary>
    public const double BarHeight = 32;

    /// <summary>Whether tool windows draw their own bar. Tried on Windows only; elsewhere the system's bar
    /// stays. <c>FF_TOOL_TITLE_BAR</c> = own or system decides otherwise.</summary>
    public static bool Drawn { get; set; } = Environment.GetEnvironmentVariable("FF_TOOL_TITLE_BAR") switch
    {
        "own" => true,
        "system" => false,
        _ => OperatingSystem.IsWindows(),
    };

    // 12 x 12 drawings: characters would come from whatever symbol font the machine has.
    private const string CompactShape = "M0.5,1.5 H11.5 V10.5 H0.5 Z M7.5,1.5 V10.5";
    private const string PinShape = "M3.5,0.5 H8.5 M4.5,0.5 V5 L2.5,7.5 H9.5 L7.5,5 V0.5 M6,7.5 V11.5";
    private const string MinimiseShape = "M1,6 H11";
    private const string MaximiseShape = "M1.5,1.5 H10.5 V10.5 H1.5 Z";
    private const string RestoreShape = "M1.5,3.5 H8.5 V10.5 H1.5 Z M3.5,3.5 V1.5 H10.5 V8.5 H8.5";
    private const string CloseShape = "M1.5,1.5 L10.5,10.5 M10.5,1.5 L1.5,10.5";

    private static readonly IBrush Lit = new SolidColorBrush(Color.FromRgb(0xE6, 0xE6, 0xE6));
    private static readonly IBrush Dim = new SolidColorBrush(Color.FromRgb(0x9B, 0x9B, 0x9B));
    private static readonly IBrush On = new SolidColorBrush(Color.FromRgb(0xFF, 0xCC, 0x00));

    private readonly PanelHostWindow _window;
    private readonly TextBlock _title;
    private readonly Path _maximiseIcon;

    public ToggleButton Compact { get; }
    public ToggleButton Pin { get; }
    public Button Help { get; }
    public Button Minimise { get; }
    public Button Maximise { get; }
    public Button CloseButton { get; }

    public ToolTitleBar(PanelHostWindow window)
    {
        _window = window;
        Height = BarHeight;
        Background = new SolidColorBrush(Color.FromRgb(0x1A, 0x1A, 0x1A));
        BorderBrush = new SolidColorBrush(Color.FromRgb(0x3A, 0x3A, 0x3A));
        BorderThickness = new Thickness(0, 0, 0, 1);
        WindowDecorationProperties.SetElementRole(this, WindowDecorationsElementRole.TitleBar);
        AddStyles();

        _title = new TextBlock
        {
            Margin = new Thickness(12, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            FontSize = 12,
            FontWeight = FontWeight.SemiBold,
            IsHitTestVisible = false,   // the bar under it is what the window is moved by
        };

        Compact = Add(new ToggleButton(), Icon(CompactShape), "Compact", "Compact: the narrow layout, and back", WindowDecorationsElementRole.User);
        Pin = Add(new ToggleButton(), Icon(PinShape), "Pin", "Pin: keep this window above other programs", WindowDecorationsElementRole.User);
        Help = Add(new Button(), new TextBlock { Text = "F1", FontSize = 11 }, "Help", "Help for this window (F1)", WindowDecorationsElementRole.User);
        Minimise = Add(new Button(), Icon(MinimiseShape), "Minimise", "Minimise", WindowDecorationsElementRole.MinimizeButton);
        _maximiseIcon = Icon(MaximiseShape);
        Maximise = Add(new Button(), _maximiseIcon, "Maximise", "Maximise", WindowDecorationsElementRole.MaximizeButton);
        CloseButton = Add(new Button(), Icon(CloseShape), "Close", "Close", WindowDecorationsElementRole.CloseButton);

        Compact.Click += (_, _) => { _window.ToggleCompact(); Update(); };
        Pin.Click += (_, _) => _window.Pinned = Pin.IsChecked == true;
        Help.Click += (_, _) => ContextHelpService.OpenFor(_window.Panel);
        Minimise.Click += (_, _) => _window.WindowState = WindowState.Minimized;
        Maximise.Click += (_, _) => _window.WindowState = _window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        CloseButton.Click += (_, _) => _window.Close();

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Children = { Compact, Pin, Help, Minimise, Maximise, CloseButton } };
        Grid.SetColumn(buttons, 1);
        Child = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { _title, buttons } };
        Update();
    }

    /// <summary>Shows the window's state: name, which buttons it has, and what is on.</summary>
    public void Update()
    {
        bool dialog = _window.IsDialog;
        _title.Text = _window.Title;
        _title.Foreground = _window.IsActive ? Lit : Dim;
        Compact.IsVisible = !dialog && _window.HasCompact;
        Compact.IsChecked = _window.IsCompact;
        Pin.IsVisible = !dialog;
        Pin.IsChecked = _window.Pinned;
        Help.IsVisible = !dialog && !ContextHelpService.IsHelpWindow(_window);
        // Without a place in the taskbar a minimised window would be a stub in the corner of the screen.
        Minimise.IsVisible = !dialog && _window.ShowInTaskbar && _window.CanMinimize;
        Maximise.IsVisible = !dialog && _window.CanResize && _window.CanMaximize;
        bool full = _window.WindowState == WindowState.Maximized;
        _maximiseIcon.Data = Geometry.Parse(full ? RestoreShape : MaximiseShape);
        Describe(Maximise, full ? "Restore" : "Maximise", full ? "Restore" : "Maximise");
    }

    private static Path Icon(string shape)
    {
        var p = new Path { Data = Geometry.Parse(shape), Width = 12, Height = 12, StrokeThickness = 1 };
        // The button's text colour, so that hover and "on" colour the drawing too.
        p.Bind(Shape.StrokeProperty, p.GetObservable(TextElement.ForegroundProperty));
        return p;
    }

    private static T Add<T>(T button, Control face, string name, string tip, WindowDecorationsElementRole role) where T : Button
    {
        button.Content = face;
        button.Classes.Add("bar");
        Describe(button, name, tip);
        WindowDecorationProperties.SetElementRole(button, role);
        return button;
    }

    private static void Describe(Button button, string name, string tip)
    {
        AutomationProperties.SetName(button, name);
        ToolTip.SetTip(button, tip);
    }

    private void AddStyles()
    {
        Styles.Add(new Style(x => x.Is<Button>().Class("bar"))
        {
            Setters =
            {
                new Setter(WidthProperty, 38.0), new Setter(MinWidthProperty, 0.0), new Setter(MinHeightProperty, 0.0),
                new Setter(PaddingProperty, new Thickness(0)), new Setter(BorderThicknessProperty, new Thickness(0)),
                new Setter(CornerRadiusProperty, new CornerRadius(0)),
                new Setter(VerticalAlignmentProperty, VerticalAlignment.Stretch),
                new Setter(ContentControl.HorizontalContentAlignmentProperty, HorizontalAlignment.Center),
                new Setter(ContentControl.VerticalContentAlignmentProperty, VerticalAlignment.Center),
            },
        });
        void Face(string? state, uint back, IBrush front) => Styles.Add(new Style(x =>
        {
            var b = x.Is<Button>().Class("bar");
            foreach (var s in (state ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)) b = b.Class(s);
            return b.Template().OfType<ContentPresenter>();
        })
        {
            Setters =
            {
                new Setter(ContentPresenter.BackgroundProperty, new SolidColorBrush(Color.FromUInt32(back))),
                new Setter(ContentPresenter.ForegroundProperty, front),
            },
        });
        Face(null, 0x00000000, Lit);
        Face(":pointerover", 0xFF333333, Lit);
        Face(":pressed", 0xFF444444, Lit);
        Face(":checked", 0xFF2E2E22, On);
        Face(":checked :pointerover", 0xFF3E3E2E, On);
        Face(":checked :pressed", 0xFF4A4A36, On);
    }
}
