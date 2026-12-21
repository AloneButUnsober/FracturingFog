// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2316 (bug 1) — in the User Bulb dialog, on every tab except Params, moving a slider did not
// change its numeric field and typing a number did not move the slider. The dialog's setters go
// through SetRender / SetCam, which called RaiseAndSetIfChangedReturnsChanged without a name; that
// extension takes the name from [CallerMemberName], which inside the helper is "SetRender" /
// "SetCam". PropertyChanged named a property that does not exist, so the other control bound to
// the same property never heard of the change. (The Params tab rows bind UserBulbParamRow.)
//
// Independent check, from the view: every Slider / NumericUpDown Value binding in
// UserBulbView.axaml (and the combo / check box bindings that share the helpers) names a dialog
// property; setting that property to a new value must raise
// PropertyChanged with that property's own name (what both bound controls listen for). Not
// vacuous: the scan finds the dialog's slider rows, and each set really changes the value.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using FracturingFog.Models;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.ViewModels;
using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(FractalRegionLibraryCollection.Name)]
public sealed class S2316UserBulbSliderSyncTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "FracturingFogCLD.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("repo root not found");
    }

    /// <summary>Dialog properties a Slider or NumericUpDown Value, a ComboBox SelectedIndex or a
    /// CheckBox IsChecked binds, outside the Params tab's row template (whose Value / Min / Max
    /// belong to UserBulbParamRow).</summary>
    private static List<string> BoundProperties()
    {
        string axaml = File.ReadAllText(Path.Combine(RepoRoot(), "UI.Avalonia", "Views", "UserBulbView.axaml"));
        var names = new SortedSet<string>(StringComparer.Ordinal);
        foreach (Match m in Regex.Matches(axaml,
                     @"<(?:Slider|NumericUpDown)\b[^>]*?\bValue=""\{Binding (\w+)|<ComboBox\b[^>]*?\bSelectedIndex=""\{Binding (\w+)|<CheckBox\b[^>]*?\bIsChecked=""\{Binding (\w+)"))
        {
            string n = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value;
            if (n is "Value" or "Min" or "Max") continue;   // UserBulbParamRow (Params tab)
            names.Add(n);
        }
        return names.ToList();
    }

    [Fact]
    public void Every_Slider_And_Numeric_Field_Property_Raises_Its_Own_Name()
    {
        var names = BoundProperties();
        Assert.True(names.Count >= 25, $"precondition: the scan found the dialog's slider / numeric rows ({names.Count})");
        LibraryTestHost.EnsureRx();
        var vm = new UserBulbViewModel(new FractalParameters());
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        var failures = new List<string>();
        foreach (var name in names)
        {
            var pi = typeof(UserBulbViewModel).GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (pi is not { CanRead: true, CanWrite: true }) { failures.Add($"{name}: no public read/write property"); continue; }
            object before = pi.GetValue(vm)!;
            raised.Clear();
            if (!TrySetNew(vm, pi, before)) { failures.Add($"{name}: could not move the value off {before}"); continue; }
            if (!raised.Contains(name))
                failures.Add($"{name}: raised [{string.Join(", ", raised.Distinct())}], not its own name");
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    /// <summary>Set a value the setter keeps (it may clamp): one step up, else one step down.</summary>
    private static bool TrySetNew(object vm, PropertyInfo pi, object before)
    {
        IEnumerable<object> candidates = before switch
        {
            double d => new object[] { d + Math.Max(Math.Abs(d) * 0.1, 0.01), d - Math.Max(Math.Abs(d) * 0.1, 0.01) },
            int n => new object[] { n + 1, n - 1 },
            bool b => new object[] { !b },
            decimal m => new object[] { m + 1, m - 1 },
            _ => Array.Empty<object>(),
        };
        foreach (var c in candidates)
        {
            pi.SetValue(vm, c);
            if (!Equals(pi.GetValue(vm), before)) return true;
        }
        return false;
    }
}

/// <summary>#2316 — the same bug in the ASCII FX panel: its Set helper called RaiseAndSetIfChanged
/// without a name ("Set"), so "All off" (Clear) and LoadFrom left the panel's toggles and sliders
/// showing the old values. Every public read/write property must raise its own name.</summary>
public sealed class S2316AsciiFxPanelSyncTests
{
    [Fact]
    public void Every_Panel_Property_Raises_Its_Own_Name()
    {
        LibraryTestHost.EnsureRx();
        var vm = new AsciiFxPanelViewModel();
        var props = typeof(AsciiFxPanelViewModel).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && p.CanWrite && p.GetSetMethod() != null
                        && (p.PropertyType == typeof(bool) || p.PropertyType == typeof(double) || p.PropertyType == typeof(int)))
            .ToList();
        Assert.True(props.Count >= 10, $"precondition: found the panel's settings ({props.Count})");
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        var failures = new List<string>();
        foreach (var pi in props)
        {
            object before = pi.GetValue(vm)!;
            raised.Clear();
            object next = before switch { bool b => !b, double d => d + 0.25, int n => n + 1, _ => before };
            pi.SetValue(vm, next);
            if (Equals(pi.GetValue(vm), before)) { failures.Add($"{pi.Name}: value did not change"); continue; }
            if (!raised.Contains(pi.Name)) failures.Add($"{pi.Name}: raised [{string.Join(", ", raised.Distinct())}]");
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }
}

/// <summary>#2316 — a slider beside a number box with a wider range cut a value outside its own
/// span to its end and wrote that back through its TwoWay binding whenever the binding attached
/// (the view opening, a layout rebuild re-parenting it), so a saved bulb's Cull radius 20 came back
/// as 10 and a parameter of 500 as 100 (Value binds before Maximum, default 100). The write-back is
/// Avalonia's: a TwoWay binding pushes the coerced Value to the source (seen with a real binding on
/// the UI thread). These tests hold the cause, the coercion, with direct property sets, which do not
/// need the UI thread the suite's other tests may own: the dialog's sliders are UnclampedSlider,
/// which never coerces, so it has nothing to write back.</summary>
[Collection(FractalRegionLibraryCollection.Name)]
public sealed class S2316UnclampedSliderTests
{
    [Theory]
    [InlineData(20.0, 0.1, 10.0)]    // Cull radius 20, slider 0.1-10
    [InlineData(2.0, 0.0, 1.0)]      // Fog 2, slider 0-1
    [InlineData(-3.0, 0.0, 3.0)]     // Light -3, slider 0-3
    public void A_Value_Outside_The_Range_Is_Kept(double value, double min, double max)
    {
        // Precondition (the bug's cause): a plain Slider coerces it to the end.
        var plain = new Slider { Minimum = min, Maximum = max, Value = value };
        Assert.Equal(Math.Clamp(value, min, max), plain.Value);

        var s = new UnclampedSlider { Minimum = min, Maximum = max, Value = value };
        Assert.Equal(value, s.Value);
        s.Value = min + (max - min) / 2;   // an in-range value as before
        Assert.Equal(min + (max - min) / 2, s.Value);
    }

    [Fact]
    public void A_Value_Set_Before_Its_Range_Is_Kept()
    {
        // The Params rows: Value binds before Minimum / Maximum (defaults 0 / 100).
        var plain = new Slider { Value = 500 };
        plain.Minimum = 0; plain.Maximum = 1000;
        Assert.NotEqual(500, plain.Value);   // precondition: cut to the default maximum on the way

        var s = new UnclampedSlider { Value = 500 };
        s.Minimum = 0; s.Maximum = 1000;
        Assert.Equal(500, s.Value);
        var neg = new UnclampedSlider { Value = -0.5 };
        neg.Minimum = -1; neg.Maximum = 1;
        Assert.Equal(-0.5, neg.Value);
    }

    [Fact]
    public void Every_Dialog_Slider_Is_Unclamped()
    {
        string root = new DirectoryInfo(AppContext.BaseDirectory).FullName;
        var dir = new DirectoryInfo(root);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "FracturingFogCLD.sln"))) dir = dir.Parent;
        string axaml = File.ReadAllText(Path.Combine(dir!.FullName, "UI.Avalonia", "Views", "UserBulbView.axaml"));
        Assert.DoesNotMatch(@"<Slider[\s/>]", axaml);
        Assert.True(Regex.Matches(axaml, @"<ctrl:UnclampedSlider[\s/>]").Count >= 15, "precondition: the dialog's sliders are there");
    }
}
