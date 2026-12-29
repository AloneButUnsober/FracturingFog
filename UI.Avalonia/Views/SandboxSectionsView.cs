// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;

using Avalonia.Controls;

using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>#2493 — the inspector of the Sandbox editor. The Sandbox render always read these settings, which it shares with
/// the User Equation, but its window did not show them. DataContext: <see cref="SandboxViewModel"/>.</summary>
public sealed class SandboxSectionsView : EquationRowsPanel
{
    public SandboxSectionsView() : base("sandbox")
    {
        Section("Iteration", "--param UserEquationEscapeRadius · UserEquationBailoutCondition · UserEquationBailoutReplacesModulus", Iteration, "equation.iteration");
        Section("Rendering", "--param UserEquationSmoothing", Rendering, "equation.rendering");
        Follow();
    }

    protected override bool OpensAtFirst(string title) => true;

    protected override (string Separator, (string Text, uint? Colour)[] Parts)? SummaryOf(string title)
        => Settings is not { } s ? null
            : (" · ", Array.ConvertAll(title == "Iteration" ? StopSummary(s) : [s.SmoothingChoices[s.SmoothingIndex]], p => (p, (uint?)null)));

    private Control Iteration()
    {
        var stack = new StackPanel { Spacing = 4 };
        stack.Children.Add(EscapeRadiusRow("Escape radius |z| (0 = auto: 32). Raise it for slow-escaping maps to reduce banding; lower it for fast ones. Shared with the User Equation type."));
        stack.Children.Add(BailIfRow("Optional: a condition over z, prev, c, n, iter that stops the orbit early. abs(z - prev) < 0.0001 colours maps that converge by their speed. z and prev are both 0 at the first step: write n > 0 && abs(z - prev) < 0.0001, or every pixel stops at once. Blank = only the radius counts. Shared with the User Equation type."));
        stack.Children.Add(Small(nameof(SandboxViewModel.BailoutProblem), Warn));
        stack.Children.Add(ReplacesRadiusRow());
        return stack;
    }

    private Control Rendering()
    {
        var stack = new StackPanel { Spacing = 4 };
        stack.Children.Add(SmoothingRow());
        return stack;
    }
}
