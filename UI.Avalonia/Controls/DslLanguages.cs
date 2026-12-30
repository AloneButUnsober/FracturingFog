// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// UI.Avalonia/Controls/DslLanguages.cs
//
// #2220 — what DslCodeEditor asks a language for: tokens, completion, signature
// help and hover text. The equation languages answer through DslTokenizer and
// DslCompletion, the Math Plane scene texts through MathPlaneSceneLanguage.

using System.Collections.Generic;
using FracturingFog.Models;
using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Controls;

internal static class DslLanguages
{
    /// <summary>The scene texts: true / false for 3D / 2D, null for an equation language.</summary>
    public static bool? Scene3D(DslLanguage language) => language switch
    {
        DslLanguage.MathPlaneScene => false,
        DslLanguage.MathPlane3DScene => true,
        _ => null,
    };

    public static List<DslToken> Tokenize(string text, DslLanguage language)
        => Scene3D(language) is { } d3 ? MathPlaneSceneLanguage.Tokenize(text, d3) : DslTokenizer.Tokenize(text, DslCodeEditor.DialectOf(language));

    /// <summary>The list for the caret, or null. <c>OpenEmpty</c>: worth opening before a letter is typed.</summary>
    public static (int Start, string Prefix, bool OpenEmpty, IReadOnlyList<DslCompletionItem> Items)? Complete(
        string text, int caret, DslLanguage language, IEnumerable<string>? hostNames)
    {
        if (Scene3D(language) is { } d3)
            return MathPlaneSceneLanguage.Complete(text, caret, d3, FamilyKeys) is { } s ? (s.Start, s.Prefix, s.OpenEmpty, s.Items) : null;
        var dialect = DslCodeEditor.DialectOf(language);
        if (DslCompletion.ContextAt(text, caret, dialect) is not { } ctx) return null;
        var items = DslCompletion.Items(text, caret, dialect, hostNames);
        return items.Count == 0 ? null : (ctx.Start, ctx.Prefix, ctx.IsMember, items);
    }

    public static (DslSignature Signature, int ArgIndex)? SignatureAt(string text, int caret, DslLanguage language)
        => Scene3D(language) is { } d3 ? MathPlaneSceneLanguage.SignatureAt(text, caret, d3)
                                       : DslCompletion.SignatureAt(text, caret, DslCodeEditor.DialectOf(language));

    public static string? DocAt(string text, int offset, IReadOnlyList<DslToken> tokens, DslLanguage language)
    {
        if (Scene3D(language) is { } d3) return MathPlaneSceneLanguage.DocAt(text, offset, d3, FamilyKeys);
        foreach (var t in tokens)
        {
            if (t.Start > offset) break;
            if (offset >= t.End) continue;
            return t.Kind is DslTokenKind.Function or DslTokenKind.Variable
                ? DslCompletion.DocFor(text.Substring(t.Start, t.Length), DslCodeEditor.DialectOf(language)) : null;
        }
        return null;
    }

    // The --param keys of a type with their defaults, from the host's region snapshot.
    private static IReadOnlyList<KeyValuePair<string, string>> FamilyKeys(FractalType type)
        => FamilyParamKeys.Of(type, FractalParamsViewModel.FamilyParamsSerializer);
}
