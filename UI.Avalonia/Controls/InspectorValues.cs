// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;

using FracturingFog.Inspector;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>
/// The inspector's property access and its "changed from default" rule, shared by
/// the Lighting &amp; FX / Relief 3D inspectors and the Control Center's Look cards
/// (#2111), so both count the same settings.
/// </summary>
public static class InspectorValues
{
    private static PropertyInfo? Prop(object? o, string? name)
        => o == null || name == null ? null : o.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance);

    /// <summary>The value of a view-model property, or null.</summary>
    public static object? Read(object? o, string? name)
    {
        try { return Prop(o, name)?.GetValue(o); } catch { return null; }
    }

    /// <summary>Set a view-model property, converting the value to its type.</summary>
    public static void Write(object? o, string name, object? value)
    {
        var p = Prop(o, name);
        if (p == null || !p.CanWrite) return;
        try
        {
            object? v = value;
            if (v != null && p.PropertyType != v.GetType())
            {
                var t = Nullable.GetUnderlyingType(p.PropertyType) ?? p.PropertyType;
                v = t.IsEnum ? Enum.ToObject(t, v) : Convert.ChangeType(v, t, CultureInfo.InvariantCulture);
            }
            p.SetValue(o, v);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[Inspector] Could not set {name}: {ex.Message}");
        }
    }

    /// <summary>True when the row's setting differs from its default.</summary>
    public static bool IsChanged(InspectorRow row, object? vm, object? defaults)
        => row.HasValue && defaults != null && !ReliefQualityLadder.SameValue(Read(vm, row.Prop), Read(defaults, row.Prop));

    /// <summary>Settings changed from default in the given sections (the number in the inspector's footer).</summary>
    public static int CountChanged(IEnumerable<InspectorSection> sections, object? vm, object? defaults)
        => sections.Sum(s => s.Rows.Count(r => IsChanged(r, vm, defaults)));
}
