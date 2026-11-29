// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2069: small bool → text converters for editor labels.

using Avalonia.Data.Converters;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>Bool → label converters (#2069).</summary>
public static class BoolText
{
    /// <summary>QuatEnabled → the Step signature shown on the code tab.</summary>
    public static readonly IValueConverter QuatSig =
        new FuncValueConverter<bool, string>(q => q ? "Quat Step(z, c, n)" : "Vec3 Step(z, c, n)");
}
