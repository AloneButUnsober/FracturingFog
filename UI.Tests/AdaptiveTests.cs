// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Styling;

using FracturingFog.UI.Avalonia.Controls;

using Xunit;

namespace FracturingFog.UI.Tests;

/// <summary>#2460: what the app relies on in Avalonia's container queries.</summary>
public class AdaptiveTests
{
    [Fact]
    public void A_query_uses_the_offered_width_so_the_layout_cannot_switch_itself_back() => Ui.Run(() =>
    {
        var grid = new Grid { Name = "G", Children = { new Border { Name = "Big", Height = 20 } } };
        var panel = new Border { Child = grid, HorizontalAlignment = HorizontalAlignment.Left };
        Container.SetName(panel, "p");
        Container.SetSizing(panel, ContainerSizing.Width);
        // Wide: the content asks for only 100. Narrow: for 700. By its own size it would flip for ever.
        panel.Styles.Add(new Style(x => x.OfType<Border>().Name("Big")) { Setters = { new Setter(Layoutable.WidthProperty, 700.0) } });
        panel.Styles.Add(new ContainerQuery(q => q.Width(StyleQueryComparisonOperator.GreaterThanOrEquals, 400), "p")
        {
            Children =
            {
                new Style(x => x.OfType<Border>().Name("Big")) { Setters = { new Setter(Layoutable.WidthProperty, 100.0) } },
                new Style(x => x.OfType<Grid>().Name("G")) { Setters = { new Setter(Adaptive.ColumnsProperty, "Auto,*,*") } },
            },
        });
        var w = new Window { Width = 390, Height = 100, Content = panel };
        w.Show();
        Ui.Pump();
        Assert.Equal((null, 700.0), (Adaptive.GetColumns(grid), ((Border)grid.Children[0]).Width));
        int changes = 0;
        grid.PropertyChanged += (_, e) => { if (e.Property == Adaptive.ColumnsProperty) changes++; };
        for (double x = 390; x <= 410; x++)
        {
            w.Width = x;
            Ui.Pump();
            Assert.Equal((x, x >= 400 ? "Auto,*,*" : null), (x, Adaptive.GetColumns(grid)));
        }
        // A container takes the width it is offered, whatever its content asks for.
        Assert.Equal((1, 410.0), (changes, panel.Bounds.Width));
        for (double x = 410; x >= 390; x--) { w.Width = x; Ui.Pump(); }
        Assert.Equal(2, changes);
        w.Close();
    });
}
