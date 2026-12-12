// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using Avalonia.Controls;

using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Views.ParamForms;

/// <summary>#2072 — builds the form control for a <see cref="ParamsTemplate"/>
/// (the registry decides which template a fractal type uses).</summary>
public static class ParamsForms
{
    public static UserControl Create(ParamsTemplate t) => t switch
    {
        ParamsTemplate.ChaosMaps => new ChaosMapsForm(),
        ParamsTemplate.OrbitDensity => new OrbitDensityForm(),
        ParamsTemplate.Raymarch3D => new Raymarch3DForm(),
        ParamsTemplate.Generative => new GenerativeForm(),
        ParamsTemplate.Billiards => new BilliardsForm(),
        ParamsTemplate.PhysicsBasins => new PhysicsBasinsForm(),
        ParamsTemplate.GravityOptics => new GravityOpticsForm(),
        ParamsTemplate.PhysicsWaves => new PhysicsWavesForm(),
        ParamsTemplate.Special => new SpecialForm(),
        _ => new EscapeTime2DForm(),
    };

    /// <summary>
    /// For a host with no tab bar (the Math Plane 3D object card): a paged template form
    /// keeps all its pages in one <see cref="Panel"/>, so shown together they draw on top
    /// of each other — the Params window only ever shows one. This lays the pages out one
    /// under another, each under its tab's title, each shown while its tab's flag says it
    /// has rows for the type; pages named in <paramref name="skipPages"/> are dropped.
    /// A template without tabs is left as it is. Returns the form.
    /// </summary>
    public static UserControl Unpage(UserControl form, ParamsTemplate t, params string[] skipPages)
    {
        if (ParamsFormRegistry.TabsOf(t) is not { } specs || form.Content is not Panel root || root is StackPanel
            || NameScope.GetNameScope(form) is not { } scope) return form;
        // Detach everything first (a control has one parent), then lay it out again.
        var children = new System.Collections.Generic.List<Control>(root.Children);
        root.Children.Clear();
        var stack = new StackPanel { Spacing = 6 };
        var pages = new System.Collections.Generic.List<Control>();
        foreach (var spec in specs)
        {
            if (scope.Find<Control>(spec.PageName) is not { } page || !children.Contains(page)) continue;
            pages.Add(page);
            if (System.Array.IndexOf(skipPages, spec.PageName) >= 0) continue;
            var title = new TextBlock { Text = spec.Title, FontWeight = global::Avalonia.Media.FontWeight.SemiBold, Margin = new global::Avalonia.Thickness(0, 6, 0, 0) };
            title.Bind(global::Avalonia.Visual.IsVisibleProperty, new global::Avalonia.Data.Binding(spec.VisibleWhen));
            page.Bind(global::Avalonia.Visual.IsVisibleProperty, new global::Avalonia.Data.Binding(spec.VisibleWhen));
            stack.Children.Add(title);
            stack.Children.Add(page);
        }
        // Anything in the root that is not a page keeps its place after the pages.
        foreach (var c in children) if (!pages.Contains(c)) stack.Children.Add(c);
        form.Content = stack;
        return form;
    }
}
