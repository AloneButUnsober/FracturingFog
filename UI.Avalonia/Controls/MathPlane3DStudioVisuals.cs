// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2088 (Math Studio 3D, board 33) — the 3D studio's drawn controls:
//
//   MathPlane3DToolStrip   Select, Orbit, Point, Vector, Segment, Polyline, Curve,
//                          Surface ▸ (z = f(x, y) / F(x, y, z) = 0), Fractal.
//   MathPlane3DMoveInBar   the visible "Move in: View plane | x | y | z" segmented control.
//   MathPlane3DViewCube    a cube turned like the camera: click a face to look at it,
//                          or Front / Side / Top / Iso / Reset under it.
//   MathPlane3DScenePreview  a wire preview of a demo for the Start tab: axes, points,
//                          vectors, segments, polylines, orbit starts; surfaces and
//                          fractals are named in the corner (meshing them is the renderer's job).
//
// Axis colours are Okabe-Ito (x orange #E69F00, y sky blue #56B4E9, z bluish green
// #009E73), as the demos' basis vectors; the user is red/green colour-blind.
// DataContext of each: MathPlane3DSectionViewModel (the preview takes a Preset).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

using FracturingFog.Models;
using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Controls;

internal static class MathPlane3DColors
{
    public static readonly Color X = Color.Parse("#E69F00");
    public static readonly Color Y = Color.Parse("#56B4E9");
    public static readonly Color Z = Color.Parse("#009E73");
    public static readonly IBrush On = new SolidColorBrush(Color.Parse("#C8C864"));
    public static readonly IBrush OnText = new SolidColorBrush(Color.Parse("#161616"));
    public static readonly IBrush OffText = new SolidColorBrush(Color.Parse("#DCDCDC"));
    public static Color Argb(uint c) => Color.FromArgb((byte)(c >> 24), (byte)(c >> 16), (byte)(c >> 8), (byte)c);
}

/// <summary>#2088 — the 3D tool strip (vertical on the docked render, horizontal above the panel).</summary>
public sealed class MathPlane3DToolStrip : UserControl
{
    public static readonly StyledProperty<Orientation> OrientationProperty =
        AvaloniaProperty.Register<MathPlane3DToolStrip, Orientation>(nameof(Orientation), Orientation.Vertical);

    public Orientation Orientation { get => GetValue(OrientationProperty); set => SetValue(OrientationProperty, value); }

    private MathPlane3DSectionViewModel? _vm;
    private readonly StackPanel _panel = new() { Spacing = 2 };
    private Button? _surface, _fractal;

    public MathPlane3DToolStrip()
    {
        Content = _panel;
        DataContextChanged += (_, _) => Build();
        PropertyChanged += (_, e) => { if (e.Property == OrientationProperty) Build(); };
    }

    private void Build()
    {
        if (_vm != null) _vm.PropertyChanged -= OnVm;
        _vm = DataContext as MathPlane3DSectionViewModel;
        _panel.Children.Clear();
        _panel.Orientation = Orientation;
        if (_vm == null) return;
        _vm.PropertyChanged += OnVm;
        foreach (var t in _vm.ToolItems)
        {
            var item = t;
            var b = Tool(item.Glyph, item.Tip);
            b.Tag = item;
            b.Click += (_, _) => _vm.ActiveTool = item.Tool;
            _panel.Children.Add(b);
        }
        _surface = Tool("◒", "Surface ▸: click on the render to add z = f(x, y), or an implicit surface F(x, y, z) = 0");
        var menu = new MenuFlyout { Placement = Orientation == Orientation.Vertical ? PlacementMode.Right : PlacementMode.Bottom };
        var vm = _vm;
        var explicitItem = new MenuItem { Header = "Surface z = f(x, y)" };
        explicitItem.Click += (_, _) => vm.ActiveTool = MathPlane3DTool.Surface;
        var implicitItem = new MenuItem { Header = "Implicit F(x, y, z) = 0" };
        implicitItem.Click += (_, _) => vm.ActiveTool = MathPlane3DTool.Implicit;
        menu.Items.Add(explicitItem);
        menu.Items.Add(implicitItem);
        _surface.Flyout = menu;
        _panel.Children.Add(_surface);
        _fractal = Tool("❋", "Fractal: click on the render to add a 3D fractal mesh (a Mandelbulb; pick the type and settings on the Objects tab)");
        _fractal.Click += (_, _) => vm.ActiveTool = MathPlane3DTool.Fractal;
        _panel.Children.Add(_fractal);
        Sync();
    }

    private static Button Tool(string glyph, string tip)
    {
        var b = new Button
        {
            Content = new TextBlock { Text = glyph, FontSize = 15, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            Width = 34, Height = 32, Padding = new Thickness(0), CornerRadius = new CornerRadius(6),
            Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
        };
        ToolTip.SetTip(b, tip);
        return b;
    }

    private void OnVm(object? s, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MathPlane3DSectionViewModel.ActiveTool)) Sync();
    }

    private static void Light(Button b, bool on)
    {
        b.Background = on ? MathPlane3DColors.On : Brushes.Transparent;
        if (b.Content is TextBlock tb) tb.Foreground = on ? MathPlane3DColors.OnText : MathPlane3DColors.OffText;
    }

    private void Sync()
    {
        foreach (var c in _panel.Children)
            if (c is Button { Tag: MathPlane3DToolItem t } b) Light(b, t.IsActive);
        if (_vm == null) return;
        if (_surface != null) Light(_surface, _vm.SurfaceToolActive);
        if (_fractal != null) Light(_fractal, _vm.FractalToolActive);
    }
}

/// <summary>#2088 — "Move in: View plane | x | y | z".</summary>
public sealed class MathPlane3DMoveInBar : UserControl
{
    private MathPlane3DSectionViewModel? _vm;
    private readonly RadioButton[] _buttons;
    private bool _syncing;

    public MathPlane3DMoveInBar()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        row.Children.Add(new TextBlock { Text = "Move in", VerticalAlignment = VerticalAlignment.Center, Foreground = new SolidColorBrush(Color.Parse("#B4B4B4")) });
        var seg = new StackPanel { Orientation = Orientation.Horizontal };
        string group = "MoveIn" + Guid.NewGuid().ToString("N");
        _buttons = new[]
        {
            Seg("View plane", "Drag handles in the plane facing you (Alt keeps the nearest axis; Shift snaps)", group, null),
            Seg("x", "Drag handles along x only", group, MathPlane3DColors.X),
            Seg("y", "Drag handles along y only", group, MathPlane3DColors.Y),
            Seg("z", "Drag handles along z only", group, MathPlane3DColors.Z),
        };
        for (int i = 0; i < _buttons.Length; i++)
        {
            var mode = (MathPlane3DMoveIn)i;
            _buttons[i].IsCheckedChanged += (_, _) =>
            {
                if (_syncing || _vm == null || _buttons[(int)mode].IsChecked != true) return;
                _vm.MoveIn = mode;
            };
            seg.Children.Add(_buttons[i]);
        }
        row.Children.Add(new Border { Classes = { "segbar" }, Child = seg });
        Content = row;
        DataContextChanged += (_, _) =>
        {
            if (_vm != null) _vm.PropertyChanged -= OnVm;
            _vm = DataContext as MathPlane3DSectionViewModel;
            if (_vm != null) _vm.PropertyChanged += OnVm;
            Sync();
        };
    }

    private static RadioButton Seg(string text, string tip, string group, Color? colour)
    {
        var b = new RadioButton { Classes = { "seg" }, GroupName = group, Content = text };
        if (colour is { } c) b.Foreground = new SolidColorBrush(c);
        ToolTip.SetTip(b, tip);
        return b;
    }

    private void OnVm(object? s, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MathPlane3DSectionViewModel.MoveIn)) Sync();
    }

    private void Sync()
    {
        _syncing = true;
        try { _buttons[(int)(_vm?.MoveIn ?? MathPlane3DMoveIn.ViewPlane)].IsChecked = true; }
        finally { _syncing = false; }
    }
}

/// <summary>#2088 — the view cube: a unit cube turned like the camera. Click a face to look
/// straight at it; Front / Side / Top / Iso / Reset buttons sit under it.</summary>
public sealed class MathPlane3DViewCube : UserControl
{
    private readonly CubeCanvas _cube = new() { Width = 96, Height = 96 };
    private MathPlane3DSectionViewModel? _vm;

    public MathPlane3DViewCube()
    {
        var root = new StackPanel { Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center };
        root.Children.Add(_cube);
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 200 };
        foreach (var (label, view, tip) in new[]
        {
            ("Front", "Front", "Look along +y: x to the right, z up"),
            ("Side", "Side", "Look along −x: y to the right, z up"),
            ("Top", "Top", "Look down the z axis: x to the right, y up the screen"),
            ("Iso", "Iso", "Look along (−1, −1, −1): the three axes equally foreshortened"),
        })
        {
            var b = new Button { Content = label, Padding = new Thickness(6, 1), Margin = new Thickness(0, 0, 3, 3), FontSize = 11 };
            ToolTip.SetTip(b, tip);
            string v = view;
            b.Click += (_, _) => _vm?.SetViewCommand.Execute(v).Subscribe(_ => { });
            buttons.Children.Add(b);
        }
        var reset = new Button { Content = "Reset", Padding = new Thickness(6, 1), Margin = new Thickness(0, 0, 3, 3), FontSize = 11 };
        ToolTip.SetTip(reset, "Back to the default orbit: distance 9, looking at the origin");
        reset.Click += (_, _) => _vm?.ResetViewCommand.Execute().Subscribe(_ => { });
        buttons.Children.Add(reset);
        root.Children.Add(buttons);
        Content = root;
        _cube.FacePicked = v => _vm?.SetView(v);
        DataContextChanged += (_, _) =>
        {
            if (_vm != null) _vm.PropertyChanged -= OnVm;
            _vm = DataContext as MathPlane3DSectionViewModel;
            if (_vm != null) _vm.PropertyChanged += OnVm;
            _cube.Angles = _vm?.CameraAngles ?? (0.9, 1.1);
        };
    }

    private void OnVm(object? s, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MathPlane3DSectionViewModel.CameraAngles) && _vm != null) _cube.Angles = _vm.CameraAngles;
    }

    private sealed class CubeCanvas : Control
    {
        private (double Theta, double Phi) _angles = (0.9, 1.1);
        public (double Theta, double Phi) Angles { get => _angles; set { _angles = value; InvalidateVisual(); } }
        public Action<MathPlane3DViewPreset>? FacePicked;

        // Face: outward normal, the preset that looks at it, its label.
        private static readonly ((double X, double Y, double Z) N, MathPlane3DViewPreset View, string Label)[] Faces =
        {
            ((0, -1, 0), MathPlane3DViewPreset.Front, "Front"),
            ((0, 1, 0), MathPlane3DViewPreset.Back, "Back"),
            ((1, 0, 0), MathPlane3DViewPreset.Side, "Side"),
            ((-1, 0, 0), MathPlane3DViewPreset.OtherSide, "−x"),
            ((0, 0, 1), MathPlane3DViewPreset.Top, "Top"),
            ((0, 0, -1), MathPlane3DViewPreset.Bottom, "−z"),
        };

        private readonly List<(Point[] Poly, MathPlane3DViewPreset View)> _hit = new();

        public CubeCanvas()
        {
            Cursor = new Cursor(StandardCursorType.Hand);
            ToolTip.SetTip(this, "Click a face to look straight at it");
        }

        private MathPlane3DCamera Cam => MathPlane3DCamera.For(6, _angles.Theta, _angles.Phi, (0, 0, 0), 1, 96, 96);

        private Point Screen(MathPlane3DCamera cam, double x, double y, double z)
        {
            var v = cam.View(x, y, z);   // orthographic: drop the depth
            double s = Math.Min(Bounds.Width, Bounds.Height) * 0.26;
            return new Point(Bounds.Width / 2 + s * v.X, Bounds.Height / 2 - s * v.Y);
        }

        public override void Render(DrawingContext ctx)
        {
            _hit.Clear();
            ctx.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
            var cam = Cam;
            var face = new SolidColorBrush(Color.Parse("#2A2A2A"));
            var edge = new Pen(new SolidColorBrush(Color.Parse("#6A6A6A")), 1);
            var text = new SolidColorBrush(Color.Parse("#DCDCDC"));
            foreach (var (n, view, label) in Faces)
            {
                // Visible when the normal points back at the camera.
                double facing = -(n.X * cam.Forward.X + n.Y * cam.Forward.Y + n.Z * cam.Forward.Z);
                if (facing <= 0.02) continue;
                var poly = Corners(n).Select(c => Screen(cam, c.X, c.Y, c.Z)).ToArray();
                var geo = new StreamGeometry();
                using (var g = geo.Open())
                {
                    g.BeginFigure(poly[0], true);
                    for (int i = 1; i < 4; i++) g.LineTo(poly[i]);
                    g.EndFigure(true);
                }
                ctx.DrawGeometry(face, edge, geo);
                _hit.Add((poly, view));
                if (facing > 0.35)
                {
                    var ft = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, 10, text);
                    var c = Screen(cam, n.X, n.Y, n.Z);
                    ctx.DrawText(ft, new Point(c.X - ft.Width / 2, c.Y - ft.Height / 2));
                }
            }
            // The axes from the (−, −, −) corner, Okabe-Ito coloured.
            var o = Screen(cam, -1, -1, -1);
            ctx.DrawLine(new Pen(new SolidColorBrush(MathPlane3DColors.X), 2), o, Screen(cam, 1.5, -1, -1));
            ctx.DrawLine(new Pen(new SolidColorBrush(MathPlane3DColors.Y), 2), o, Screen(cam, -1, 1.5, -1));
            ctx.DrawLine(new Pen(new SolidColorBrush(MathPlane3DColors.Z), 2), o, Screen(cam, -1, -1, 1.5));
        }

        private static (double X, double Y, double Z)[] Corners((double X, double Y, double Z) n)
        {
            // Two axes spanning the face, then its four corners in order.
            var u = n.X != 0 ? (0.0, 1.0, 0.0) : (1.0, 0.0, 0.0);
            var w = (n.Y * u.Item3 - n.Z * u.Item2, n.Z * u.Item1 - n.X * u.Item3, n.X * u.Item2 - n.Y * u.Item1);
            (double, double, double) P(double a, double b) => (n.X + a * u.Item1 + b * w.Item1, n.Y + a * u.Item2 + b * w.Item2, n.Z + a * u.Item3 + b * w.Item3);
            return new[] { P(-1, -1), P(1, -1), P(1, 1), P(-1, 1) };
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            var p = e.GetPosition(this);
            foreach (var (poly, view) in _hit)
                if (Inside(poly, p)) { FacePicked?.Invoke(view); e.Handled = true; return; }
        }

        private static bool Inside(Point[] poly, Point p)
        {
            bool inside = false;
            for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
                if ((poly[i].Y > p.Y) != (poly[j].Y > p.Y)
                    && p.X < (poly[j].X - poly[i].X) * (p.Y - poly[i].Y) / (poly[j].Y - poly[i].Y) + poly[i].X)
                    inside = !inside;
            return inside;
        }
    }
}

/// <summary>#2088 — a wire preview of a 3D demo or saved scene for the Start tab.</summary>
public sealed class MathPlane3DScenePreview : Control
{
    public static readonly StyledProperty<MathPlane3DPreset?> PresetProperty =
        AvaloniaProperty.Register<MathPlane3DScenePreview, MathPlane3DPreset?>(nameof(Preset));

    public MathPlane3DPreset? Preset { get => GetValue(PresetProperty); set => SetValue(PresetProperty, value); }

    static MathPlane3DScenePreview() => AffectsRender<MathPlane3DScenePreview>(PresetProperty);

    public override void Render(DrawingContext ctx)
    {
        ctx.FillRectangle(new SolidColorBrush(Color.Parse("#141414")), new Rect(Bounds.Size));
        int w = Math.Max(1, (int)Bounds.Width), h = Math.Max(1, (int)Bounds.Height);
        var d = Preset;
        if (d == null || !MathPlane3DScene.TryParse(d.Scene, out var scene, out _)) return;
        var cam = MathPlane3DCamera.For(d.Distance, d.Theta, d.Phi, (d.TargetX, d.TargetY, d.TargetZ), d.Zoom, w, h);
        var m = d.MapOn ? MathPlane3DMap.At(d.M, d.T, d.Interpolation) : Mat3.Identity;
        Point? P(double x, double y, double z)
        {
            var (a, b, c) = m.Apply(x, y, z);
            return cam.Project(a, b, c) is { } q ? new Point(q.X, q.Y) : null;
        }
        void Line(Color col, double width, (double, double, double) a, (double, double, double) b)
        {
            if (P(a.Item1, a.Item2, a.Item3) is { } p && P(b.Item1, b.Item2, b.Item3) is { } q)
                ctx.DrawLine(new Pen(new SolidColorBrush(col), width), p, q);
        }
        if (scene.ShowAxes)
        {
            var dim = (byte)0x90;
            Line(Color.FromArgb(dim, MathPlane3DColors.X.R, MathPlane3DColors.X.G, MathPlane3DColors.X.B), 1, (-3, 0, 0), (3, 0, 0));
            Line(Color.FromArgb(dim, MathPlane3DColors.Y.R, MathPlane3DColors.Y.G, MathPlane3DColors.Y.B), 1, (0, -3, 0), (0, 3, 0));
            Line(Color.FromArgb(dim, MathPlane3DColors.Z.R, MathPlane3DColors.Z.G, MathPlane3DColors.Z.B), 1, (0, 0, -3), (0, 0, 3));
        }
        var named = new List<string>();
        foreach (var o in scene.Objects.Where(o => o.Visible))
        {
            var col = MathPlane3DColors.Argb(o.Color | 0xFF000000u);
            var k = o.Coords;
            switch (o.Kind)
            {
                case MathPlaneObjectKind.Point when k.Count >= 3:
                    if (P(k[0], k[1], k[2]) is { } pt) ctx.DrawEllipse(new SolidColorBrush(col), null, pt, 3, 3);
                    break;
                case MathPlaneObjectKind.Vector when k.Count >= 3:
                {
                    var f = o.HasFrom && k.Count >= 6 ? (k[3], k[4], k[5]) : (0.0, 0.0, 0.0);
                    Line(col, 2, f, (f.Item1 + k[0], f.Item2 + k[1], f.Item3 + k[2]));
                    break;
                }
                case MathPlaneObjectKind.Segment when k.Count >= 6:
                    Line(col, 1.5, (k[0], k[1], k[2]), (k[3], k[4], k[5]));
                    break;
                case MathPlaneObjectKind.Polyline:
                    for (int i = 0; i + 5 < k.Count; i += 3) Line(col, 1.5, (k[i], k[i + 1], k[i + 2]), (k[i + 3], k[i + 4], k[i + 5]));
                    break;
                case MathPlaneObjectKind.Curve when MathPlane3DScene.IsOrbit(o) && k.Count >= 3:
                    if (P(k[0], k[1], k[2]) is { } st) ctx.DrawEllipse(new SolidColorBrush(col), null, st, 3, 3);
                    named.Add("orbit " + o.Name);
                    break;
                default:
                    named.Add(o.Kind == MathPlaneObjectKind.Surface && o.CurveKind == MathPlaneCurveKind.Fractal
                        ? "fractal " + (o.Expressions.Count > 0 ? o.Expressions[0] : o.Name)
                        : o.Kind.ToString().ToLowerInvariant() + " " + o.Name);
                    break;
            }
        }
        if (named.Count > 0)
        {
            var ft = new FormattedText(string.Join(" · ", named.Distinct().Take(4)), CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                                       Typeface.Default, 10, new SolidColorBrush(Color.Parse("#9A9A9A")))
            { MaxTextWidth = Math.Max(10, Bounds.Width - 8) };
            ctx.DrawText(ft, new Point(4, Bounds.Height - ft.Height - 3));
        }
    }
}
