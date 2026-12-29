// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.ComponentModel;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data.Converters;
using Avalonia.Layout;
using Avalonia.Media;

using FracturingFog.Models;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.ViewModels;

using AvBinding = Avalonia.Data.Binding;
using AvBindingMode = Avalonia.Data.BindingMode;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>#2492 (design board 63): the inspector of the Equation Studio, all that is set beside the equation.
/// DataContext: <see cref="UserEquationViewModel"/>.</summary>
public sealed class EquationSectionsView : SectionsPanel
{
    private static readonly FractalParameters Default = new();
    private UserEquationViewModel? _vm;

    public EquationSectionsView() : base("equation", "Every setting is at its default.")
    {
        Section("Iteration", "--param UserEquationEscapeRadius · UserEquationSeed · UserEquationBailoutCondition · UserEquationBailoutReplacesModulus · ChaosEarlyOut · ChaosEarlyOutLog10",
            Iteration, "equation.iteration");
        Section("Random numbers", "--param UserEquationRandomSeed · UserEquationSamples · UserEquationRunColour", RandomNumbers, "equation.random");
        Section("View", "--param UserEquationRotationDegrees", Rotation, "equation.view");
        Section("Rendering", "--param UserEquationSmoothing · UserEquationColorInterior · UserEquationSkipJacobian", Rendering, "equation.rendering");
        Section("Newton", "--param UserEquationPotential · UserEquationNewtonRoots", Newton, "equation.newton");
        RestoreOpen();
        DataContextChanged += (_, _) =>
        {
            if (_vm != null) _vm.PropertyChanged -= OnVmChanged;
            _vm = DataContext as UserEquationViewModel;
            if (_vm != null) _vm.PropertyChanged += OnVmChanged;
            ForgetKept();
            SyncChanged();
        };
        SyncChanged();
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e) => SyncChanged();

    protected override bool OpensAtFirst(string title) => title != "Newton";

    /// <summary>Random numbers only for an equation that draws some.</summary>
    protected override bool Applies(string title) => title != "Random numbers" || _vm?.DrawsNumbers == true;

    protected override (string Separator, (string Text, uint? Colour)[] Parts)? SummaryOf(string title)
    {
        if (_vm is not { } vm) return null;
        static string Or(string? text, string blank) => string.IsNullOrWhiteSpace(text) ? blank : text.Trim();
        string[] parts = title switch
        {
            "Iteration" => [vm.EscapeRadius > 0 ? $"r {vm.EscapeRadius:0.######}" : "r auto", "z₀ " + Or(vm.SeedExpression, "0"), .. vm.BailoutCondition is { } b ? new[] { "if " + b } : []],
            "Random numbers" => [$"seed {vm.RandomSeed}", vm.Samples == 1 ? "1 run" : $"{vm.Samples} runs"],
            "View" => [$"{vm.RotationDegrees:0.###}°"],
            "Rendering" => [vm.SmoothingChoices[vm.SmoothingIndex], .. vm.ColorInterior ? new[] { "interior" } : [], .. vm.SkipJacobian ? new[] { "no Jacobian" } : []],
            _ => [Or(vm.RealNewtonPotential, "not used")],
        };
        return (" · ", Array.ConvertAll(parts, p => (p, (uint?)null)));
    }

    private T Can<T>(T row, Func<UserEquationViewModel, bool> changed) where T : Control => Can(row, () => _vm is { } vm && changed(vm));

    private static CheckBox Check(string text, string path, string tip)
    {
        var c = new CheckBox { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap } };
        c.Bind(ToggleButton.IsCheckedProperty, new AvBinding(path) { Mode = AvBindingMode.TwoWay });
        ToolTip.SetTip(c, tip);
        return c;
    }

    private static TextBox Text(string path, string placeholder)
    {
        var t = new TextBox { PlaceholderText = placeholder, FontFamily = Mono, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1) };
        t.Bind(TextBox.TextProperty, new AvBinding(path) { Mode = AvBindingMode.TwoWay });
        return t;
    }

    private static ComboBox Pick(string items, string index)
    {
        var c = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 1) };
        c.Bind(ItemsControl.ItemsSourceProperty, new AvBinding(items));
        c.Bind(SelectingItemsControl.SelectedIndexProperty, new AvBinding(index) { Mode = AvBindingMode.TwoWay });
        return c;
    }

    private static T ShownWith<T>(T c, string path, IValueConverter? converter = null) where T : Control
    {
        c.Bind(IsVisibleProperty, new AvBinding(path) { Converter = converter });
        return c;
    }

    private static TextBlock Small(string path)
    {
        var t = Bound(path);
        t.FontSize = 11;
        return ShownWith(t, path, StringConverters.IsNotNullOrEmpty);
    }

    private Control Iteration()
    {
        var stack = new StackPanel { Spacing = 4 };
        stack.Children.Add(Can(Row("Escape radius", Number(nameof(UserEquationViewModel.EscapeRadius), 0, 100000, 0.5, NumKind.Short),
            "Escape radius |z| (0 = auto: interpreter r=32, generated r=512). Fractional values allowed. Raise for slow-escaping transcendental maps like log(sin(…)) to reduce banding (with Smoothing on Measured degree the bands join at any radius); lower (e.g. 1.5) for fast, near-convergent, or tan/sin maps."),
            vm => vm.EscapeRadius != Default.EscapeRadius));
        stack.Children.Add(Can(Row("z₀ seed", Text(nameof(UserEquationViewModel.SeedExpression), "0;  c = Julia"),
            "Iteration start value z₀, as a bare DSL expression over c (the pixel) and constants. Blank ⇒ z₀=0 (classic Mandelbrot). c ⇒ z₀=pixel: pair with a literal constant in the equation for a Julia set, e.g. log(sin(abs(1/z))) + (-1.55*i). A critical-point expression gives the correct Mandelbrot for non-polynomial maps."),
            vm => vm.SeedExpression != null));
        stack.Children.Add(Can(Row("Bail if", Text(nameof(UserEquationViewModel.BailoutCondition), "blank = escape only"),
            "Optional bailout: a boolean DSL condition over z, prev, c, n, iter. When true the orbit stops early. Converge form abs(z - prev) < 0.0001 (Newton / Magnet / Nova) colours by convergence speed. Non-modulus form abs(im(z)) > 50 or re(z) > 50 escapes entire transcendental maps (needs 'Replaces the radius' below). Without a z₀ seed z and prev are both 0 at the first step: write n > 0 && abs(z - prev) < 0.0001, or every pixel stops at once. CalcGen compiles the condition too. Blank = escape-radius test only."),
            vm => vm.BailoutCondition != null));
        stack.Children.Add(Can(Check("Replaces the radius (non-modulus / transcendental)", nameof(UserEquationViewModel.BailoutReplacesModulus),
            "When on (and a condition is set) the condition is the SOLE escape test: the |z| modulus bailout is disabled. Author entire transcendental maps like sin(z)+c with 'Bail if' abs(im(z)) > 50, or exp(z)+c with re(z) > 50, without cranking the escape radius. The condition-trigger is coloured through the full smooth+normal+3D theme path."),
            vm => vm.BailoutReplacesModulus));
        stack.Children.Add(Can(Check("Chaos early-out", nameof(UserEquationViewModel.ChaosEarlyOut),
            "For Newton / Nova style equations with a convergence 'Bail if'. Stops a pixel that has not converged once its orbit's multiplier |product of f'(z)| passes 10^threshold, and colours it as in set. Much faster where orbits are chaotic and the iteration count is high; can stop a pixel that would have converged later. Not used on escape-time equations such as z^2 + c. Off = unchanged frames."),
            vm => vm.ChaosEarlyOut));
        var threshold = Row("Threshold", Number(nameof(UserEquationViewModel.ChaosEarlyOutLog10), 10, 300, 10, NumKind.Short), "The multiplier at which a pixel stops, as a power of ten (default 200).");
        stack.Children.Add(Can(ShownWith(threshold, nameof(UserEquationViewModel.ChaosEarlyOut)), vm => vm.ChaosEarlyOut && vm.ChaosEarlyOutLog10 != Default.ChaosEarlyOutLog10));
        stack.Children.Add(Small(nameof(UserEquationViewModel.ChaosStatus)));
        return stack;
    }

    // #2129 — an equation with hash or rand: other numbers, and several runs of each pixel.
    private Control RandomNumbers()
    {
        var stack = new StackPanel { Spacing = 4 };
        stack.Children.Add(Can(Row("Random seed", Number(nameof(UserEquationViewModel.RandomSeed), 0, int.MaxValue, 1, NumKind.Big),
            "Another number draws another set of random numbers for every hash and rand, without changing the equation. 0 = the numbers as the text gives them."),
            vm => vm.RandomSeed != Default.UserEquationRandomSeed));
        stack.Children.Add(Can(Row("Samples", Number(nameof(UserEquationViewModel.Samples), 1, FractalParameters.MaxUserEquationSamples, 1, NumKind.Count),
            "How often each pixel is run, each time with other random numbers. The pixel then shows an average over its runs instead of one of them. 1 = off. 64 or more turns the grain of a rule that draws per pixel into a smooth map. The time grows with it; while the view moves 8 runs are drawn."),
            vm => vm.Samples != Default.UserEquationSamples));
        var colour = Row("Colour by", Pick(nameof(UserEquationViewModel.RunColourChoices), nameof(UserEquationViewModel.RunColourIndex)),
            "Escape fraction: how many of the runs escaped, 0 to 100 percent of the theme's first 100 iterations. Mean smooth count: how fast the runs that escaped did so. Spread of the count: how much that differed between runs (standard deviation). A pixel none of whose runs escaped is in the set.");
        stack.Children.Add(Can(ShownWith(colour, nameof(UserEquationViewModel.HasRuns)), vm => vm.HasRuns && vm.RunColourIndex != (int)Default.UserEquationRunColour));
        return stack;
    }

    private Control Rotation()
    {
        var stack = new StackPanel { Spacing = 4 };
        var number = Number(nameof(UserEquationViewModel.RotationDegrees), -360, 360, 1, NumKind.Short);
        Num.SetUnit(number, "°");
        Button Turn(string text, string command, string tip)
        {
            var b = new Button { Classes = { "pill" }, Content = text, VerticalAlignment = VerticalAlignment.Center };
            b.Bind(Button.CommandProperty, new AvBinding(command));
            ToolTip.SetTip(b, tip);
            return b;
        }
        var value = new WrapPanel { ItemSpacing = 6, LineSpacing = 4, Children =
        {
            number,
            Turn("-90°", nameof(UserEquationViewModel.RotMinus90Command), "A quarter turn back"),
            Turn("+90°", nameof(UserEquationViewModel.RotPlus90Command), "A quarter turn on"),
            Turn("Reset", nameof(UserEquationViewModel.RotResetCommand), "No rotation"),
        } };
        stack.Children.Add(Can(Row("Rotation", value), vm => vm.RotationDegrees != Default.UserEquationRotationDegrees));
        return stack;
    }

    private Control Rendering()
    {
        var stack = new StackPanel { Spacing = 4 };
        stack.Children.Add(Can(Row("Smoothing", Pick(nameof(UserEquationViewModel.SmoothingChoices), nameof(UserEquationViewModel.SmoothingIndex)),
            "How the smooth count between two iterations is worked out. Degree 2 fits z^2 maps; on other maps the bands meet with a jump. Measured degree takes the growth from the orbit's own last step, so colours and 3D shading join from band to band for any degree. Auto measures only equations whose exponent changes from step to step, such as cos(3*z + 1)^(2*n) + c, and keeps degree 2 elsewhere."),
            vm => vm.SmoothingIndex != (int)Default.UserEquationSmoothing));
        stack.Children.Add(Can(Check("Colour interior (orbit)", nameof(UserEquationViewModel.ColorInterior),
            "Colour in-set (non-escaping) pixels by their orbit instead of a flat fill. Only affects orbit-aware themes (Orbit Trap / Stripe / TIA); pair with one of those to fill bounded regions with lace, Fragmentarium-style. No effect on other themes."),
            vm => vm.ColorInterior));
        stack.Children.Add(Can(Check("Skip Jacobian (≈2× faster, flat 3D)", nameof(UserEquationViewModel.SkipJacobian),
            "Drop the parallel-perturbation trajectory used to compute Hubbard–Douady surface normals. Doubles throughput on slow equations at the cost of flat 3D Phong shading."),
            vm => vm.SkipJacobian));
        return stack;
    }

    // #1989 — real 2D Newton basins on a potential Φ(x, y).
    private Control Newton()
    {
        var stack = new StackPanel { Spacing = 4 };
        stack.Children.Add(Note("Basins of Newton's method on a real potential Φ(x, y). While Φ is set, the equation is not used."));
        stack.Children.Add(Can(Row("Newton Φ", Text(nameof(UserEquationViewModel.RealNewtonPotential), "(x^2 - 1)^2 + y^2"),
            "When set, the equation is not used: each pixel (x, y up) runs Newton-Raphson on grad Phi = 0 with the symbolic Hessian and is coloured by the root it reaches, as the Three-Body Lagrange view does. Iterations cap the Newton steps. Real functions: sqrt, exp, log, sin, cos, pow, abs, ...; 'let a = ... in ...' works."),
            vm => vm.IsRealNewton));
        var roots = Row("Roots", Text(nameof(UserEquationViewModel.RealNewtonRoots), "x, y; x, y; …"),
            "The roots to colour by, in order (index 0 takes the first colour). Listed roots keep their colours while you pan; blank finds them from a coarse pass over the frame, sorted by x then y. A start must end within 1e-6 of a root to count.");
        stack.Children.Add(Can(ShownWith(roots, nameof(UserEquationViewModel.IsRealNewton)), vm => vm.IsRealNewton && vm.RealNewtonRoots != null));
        stack.Children.Add(Small(nameof(UserEquationViewModel.RealNewtonStatus)));
        var basins = new BasinMeasuresView();
        basins.Bind(DataContextProperty, new AvBinding(nameof(UserEquationViewModel.Basins)));
        stack.Children.Add(ShownWith(new Border { Child = basins }, nameof(UserEquationViewModel.IsRealNewton)));
        return stack;
    }
}
