// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2073: per-template tab flags (ParamsFormRegistry.TabsOf) and the Lyapunov
// A/B sequence chips. A tab is shown when the current type has rows on it.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive;

using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>One letter of the Lyapunov A/B sequence, as a clickable chip.</summary>
public sealed record LyapunovChip(int Index, string Letter, ReactiveCommand<Unit, Unit> Toggle);

public sealed partial class FractalParamsViewModel
{
    // ── Escape-time 2D tabs ────────────────────────────────────────────────

    /// <summary>Shape: the type's own parameters (c, p, exponent, map, …).</summary>
    public bool EscShapeTab => IsJulia || IsMultibrot || IsPhoenix || IsGlynn || IsSpider
        || IsTranscendentalJulia || IsNewtonOrNova || IsNova || IsSecant;

    /// <summary>Interior &amp; domain: interior alpha, domain warp, rotation domains.</summary>
    public bool EscInteriorTab => IsInteriorAlphaApplicable || SupportsDomainWarp || IsRotationDomainFamily;

    /// <summary>Speed &amp; accuracy: deep zoom, solid-region skip, chaos early-out, anti-aliasing.</summary>
    public bool EscSpeedTab => IsMandelbrot || HasSolidRegionSkip || IsChaosEarlyOutFamily || IsAdaptiveAa2D;

    // ── Chaos maps tabs ────────────────────────────────────────────────────

    /// <summary>Map: the logistic map's seed.</summary>
    public bool ChaosMapTab => IsLogistic;

    /// <summary>Sequence: the Lyapunov A/B schedule.</summary>
    public bool ChaosSequenceTab => IsLyapunov;

    /// <summary>Speed: burn-in / warm-up and anti-aliasing.</summary>
    public bool ChaosSpeedTab => IsLogistic || IsLyapunov || IsAdaptiveAa2D;

    // ── Rendering tab, with shared rows a tabbed template places itself ────

    /// <summary>True when the template's form shows the adaptive-AA and interior
    /// rows in its own tabs (templates with <see cref="ParamsFormRegistry.TabsOf"/>).</summary>
    public bool FormPlacesSharedRows => ParamsFormRegistry.TabsOf(Template) != null;

    public bool RenderingAdaptiveAa2D => IsAdaptiveAa2D && !FormPlacesSharedRows;
    public bool RenderingInteriorAlpha => IsInteriorAlphaApplicable && !FormPlacesSharedRows;

    /// <summary>The Rendering tab has rows the form does not show itself.</summary>
    public bool ShowRenderingTab => RenderingAdaptiveAa2D || RenderingInteriorAlpha
        || RenderingMarchRelaxation || RenderingRaymarch3DAa || RenderingMeshExport;

    // ── Lyapunov A/B chips ─────────────────────────────────────────────────

    private IReadOnlyList<LyapunovChip>? _chips;

    /// <summary>The sequence as chips: any letter other than A / a reads as B,
    /// as in the calculator.</summary>
    public IReadOnlyList<LyapunovChip> LyapunovChips => _chips ??= BuildChips();

    private IReadOnlyList<LyapunovChip> BuildChips()
        => (LyapunovSequence ?? "AB").Select((ch, i) =>
        {
            int idx = i;
            return new LyapunovChip(i, ch is 'A' or 'a' ? "A" : "B",
                ReactiveCommand.Create(() => ToggleLyapunovLetter(idx)));
        }).ToList();

    /// <summary>Flip one letter A ↔ B (the sequence is rewritten in A / B).</summary>
    public void ToggleLyapunovLetter(int index)
    {
        var letters = NormalisedSequence().ToCharArray();
        if (index < 0 || index >= letters.Length) return;
        letters[index] = letters[index] == 'A' ? 'B' : 'A';
        SetSequence(new string(letters));
    }

    /// <summary>Append a letter (A or B); at most 64 letters.</summary>
    public void AppendLyapunovLetter(char letter)
    {
        string s = NormalisedSequence();
        if (s.Length >= 64) return;
        SetSequence(s + (letter is 'A' or 'a' ? 'A' : 'B'));
    }

    /// <summary>Drop the last letter, keeping at least one.</summary>
    public void RemoveLyapunovLetter()
    {
        string s = NormalisedSequence();
        if (s.Length > 1) SetSequence(s[..^1]);
    }

    private string NormalisedSequence()
        => new((LyapunovSequence ?? "AB").Select(ch => ch is 'A' or 'a' ? 'A' : 'B').ToArray());

    private void SetSequence(string s) => LyapunovSequence = s;   // the setter rebuilds the chips

    /// <summary>Rebuild the chips (the sequence changed, here or in the text box).</summary>
    public void InvalidateChips()
    {
        _chips = null;
        this.RaisePropertyChanged(nameof(LyapunovChips));
    }
}
