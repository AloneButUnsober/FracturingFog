// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.VisualTree;

using FracturingFog.Models;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.UI.Avalonia.Views;

using Xunit;

namespace FracturingFog.UI.Tests;

/// <summary>#2485, #1214: the number fields of the forms converted to Num.Kind show their whole number.</summary>
public class NumRolloutTests
{
    // Every visible number has room in its own box, and the box is not cut off by what it lies in.
    internal static int AssertNumbersReadable(Visual root)
    {
        int n = 0;
        foreach (var box in root.GetVisualDescendants().OfType<TextBox>().Where(b => b.Name == "PART_NumBox" && b.IsEffectivelyVisible))
        {
            var field = box.FindAncestorOfType<NumericUpDown>()!;
            using var text = new TextLayout(box.Text ?? "", new Typeface(box.FontFamily, box.FontStyle, box.FontWeight), box.FontSize, null);
            double room = box.Bounds.Width - box.Padding.Left - box.Padding.Right - 2 - (field.ShowButtonSpinner ? 18 : 0);
            Assert.True(text.Width <= room + 0.5, $"\"{box.Text}\" needs {text.Width:0.0} and has {room:0.0}");
            for (Visual? p = field.GetVisualParent(); p != null; p = p.GetVisualParent())
            {
                if (!p.ClipToBounds) continue;
                double left = field.TranslatePoint(default, p)!.Value.X;
                Assert.True(left >= -0.5 && left + field.Bounds.Width <= p.Bounds.Width + 0.5, $"\"{box.Text}\" is cut off by {p.GetType().Name} {(p as Control)?.Name}: {left:0} + {field.Bounds.Width:0} of {p.Bounds.Width:0}");
            }
            n++;
        }
        return n;
    }

    [Fact]
    public void The_custom_spheres_of_a_Kleinian_group_can_be_read() => Ui.Run(() =>
    {
        var vm = new FractalParamsViewModel(FractalType.Kleinian, new FractalParameters()) { KleinianPreset = KleinianPreset.Custom };
        vm.KleinianSpheres[1].Cy = -12.345;
        var w = new Window { Content = new FractalParamsView(), DataContext = vm, Width = 420, Height = 900 };
        w.Show();
        Ui.Pump();
        Assert.True(AssertNumbersReadable(w) >= 16);
        // The columns of the table stay under each other when one number is longer.
        var rows = w.GetVisualDescendants().OfType<NumericUpDown>().Where(f => f.DataContext is KleinianSphereRow && f.IsEffectivelyVisible)
            .GroupBy(f => f.DataContext).Select(g => g.Select(f => f.TranslatePoint(default, w)!.Value.X).ToArray()).ToList();
        Assert.True(rows.Count > 1);
        Assert.All(rows, r => Assert.Equal(rows[0], r));
        w.Close();
    });

    [Theory]
    [InlineData(FractalType.BilliardRays)]
    [InlineData(FractalType.ChaoticBilliard)]
    [InlineData(FractalType.AmazingOctahedron)]
    [InlineData(FractalType.MirrorSpheres)]
    public void The_numbers_of_a_params_form_can_be_read(FractalType type) => Ui.Run(() =>
    {
        var w = new Window { Content = new FractalParamsView(), DataContext = new FractalParamsViewModel(type, new FractalParameters()), Width = 420, Height = 900 };
        w.Show();
        Ui.Pump();
        Assert.True(AssertNumbersReadable(w) > 0);
        w.Close();
    });

    [Fact]
    public void The_time_slider_of_the_User_Bulb_editor_has_room() => Ui.Run(() =>
    {
        var w = new Window { Content = new UserBulbView(), DataContext = new UserBulbViewModel(new FractalParameters()), Width = 1000, Height = 760 };
        w.Show();
        Ui.Pump();
        AssertNumbersReadable(w);
        var anim = w.GetVisualDescendants().OfType<Grid>().Single(g => g.Name == "AnimPart");
        Assert.True(anim.GetVisualDescendants().OfType<UnclampedSlider>().Single().Bounds.Width >= 150);
        w.Close();
    });
}
