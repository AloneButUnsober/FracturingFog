// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System.Collections.Generic;
using System.ComponentModel;

using Avalonia.Controls;

using FracturingFog.Models;
using FracturingFog.UI.Avalonia.Controls;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>#2493 — the settings that a User Equation and a Sandbox equation share (the same fields of
/// <see cref="FractalParameters"/>).</summary>
public interface IEquationSettings : INotifyPropertyChanged
{
    double EscapeRadius { get; set; }
    string? BailoutCondition { get; set; }
    bool BailoutReplacesModulus { get; set; }
    IReadOnlyList<string> SmoothingChoices { get; }
    int SmoothingIndex { get; set; }
}

/// <summary>#2493 — an equation inspector: the rows of <see cref="IEquationSettings"/>, for the Equation Studio and the Sandbox.</summary>
public abstract class EquationRowsPanel(string host) : SectionsPanel(host, "Every setting is at its default.")
{
    protected static readonly FractalParameters Default = new();

    protected IEquationSettings? Settings { get; private set; }

    /// <summary>Called by the derived view after its last section.</summary>
    protected void Follow()
    {
        RestoreOpen();
        DataContextChanged += (_, _) =>
        {
            if (Settings != null) Settings.PropertyChanged -= OnChanged;
            Settings = DataContext as IEquationSettings;
            if (Settings != null) Settings.PropertyChanged += OnChanged;
            ForgetKept();
            SyncChanged();
        };
        SyncChanged();
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e) => SyncChanged();

    protected Control EscapeRadiusRow(string tip)
        => Can(Row("Escape radius", Number(nameof(IEquationSettings.EscapeRadius), 0, 100000, 0.5, NumKind.Short), tip),
            () => Settings is { } s && s.EscapeRadius != Default.EscapeRadius);

    protected Control BailIfRow(string tip)
        => Can(Row("Bail if", TextValue(nameof(IEquationSettings.BailoutCondition), "blank = escape only"), tip), () => Settings?.BailoutCondition != null);

    protected Control ReplacesRadiusRow()
        => Can(Check("Replaces the radius (non-modulus / transcendental)", nameof(IEquationSettings.BailoutReplacesModulus),
            "When on (and a condition is set) the condition is the SOLE escape test: the |z| modulus bailout is disabled. Author entire transcendental maps like sin(z)+c with 'Bail if' abs(im(z)) > 50, or exp(z)+c with re(z) > 50, without cranking the escape radius. The condition-trigger is coloured through the full smooth+normal+3D theme path."),
            () => Settings?.BailoutReplacesModulus == true);

    protected Control SmoothingRow()
        => Can(Row("Smoothing", Pick(nameof(IEquationSettings.SmoothingChoices), nameof(IEquationSettings.SmoothingIndex)),
            "How the smooth count between two iterations is worked out. Degree 2 fits z^2 maps; on other maps the bands meet with a jump. Measured degree takes the growth from the orbit's own last step, so colours and 3D shading join from band to band for any degree. Auto measures only equations whose exponent changes from step to step, such as cos(3*z + 1)^(2*n) + c, and keeps degree 2 elsewhere."),
            () => Settings is { } s && s.SmoothingIndex != (int)Default.UserEquationSmoothing);

    protected static string[] StopSummary(IEquationSettings s)
        => [s.EscapeRadius > 0 ? $"r {s.EscapeRadius:0.######}" : "r auto", .. s.BailoutCondition is { } b ? new[] { "if " + b } : []];
}
