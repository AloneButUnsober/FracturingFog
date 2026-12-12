// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Animation/SceneShotScript.cs
//
// #1700 (scripted scenes SS6, #1557) — a Scene Engine shot on a Math Plane region
// plays the region's script on shot-local time: MathPlaneScriptTime = the shot's
// local time, in the offline export (SceneVideoRenderer) and the live player
// (ShellViewModel's scene tick) alike. SceneShot.PlayScript turns it off. The
// shot's default length is the script's duration. Design:
// Docs/Technical/MathPlane-ScriptedScenes-Plan.md §3.7.
//
// #2217 — a Math Plane 3D region plays its script the same way, on MathPlane3DScriptTime.
// The FractalParameters overloads pick the family's scene text and clock; the string ones
// stay the 2D Math Plane's.

using FracturingFog.Models;

namespace FracturingFog.Abstractions.Animation;

public static class SceneShotScript
{
    /// <summary>The scene text has a script (one or more valid step / with lines).</summary>
    public static bool HasScript(string? sceneText)
        => MathPlaneScene.TryParse(sceneText, out var scene, out _) && scene.Steps.Count > 0;

    /// <summary>The script's duration in seconds; 0 without a (valid) script.</summary>
    public static double ScriptSeconds(string? sceneText)
        => MathPlaneScene.TryParse(sceneText, out var scene, out _) ? MathPlaneScript.Duration(scene) : 0;

    /// <summary>Whether <paramref name="shot"/>, rendering <paramref name="renderType"/> with
    /// <paramref name="sceneText"/>, plays the scene's script.</summary>
    public static bool Plays(SceneShot shot, FractalType renderType, string? sceneText)
        => shot.PlayScript && renderType == FractalType.MathPlane && HasScript(sceneText);

    /// <summary>The script time at shot-local <paramref name="localTime"/> (clamped to ≥ 0),
    /// or null when the shot doesn't play a script.</summary>
    public static double? TimeFor(SceneShot shot, FractalType renderType, string? sceneText, double localTime)
        => Plays(shot, renderType, sceneText) ? System.Math.Max(0, localTime) : null;

    /// <summary>#2217 — the families with a scene script.</summary>
    public static bool IsScripted(FractalType type) => type is FractalType.MathPlane or FractalType.MathPlane3D;

    /// <summary>#2217 — <paramref name="p"/>'s scene for <paramref name="type"/> has a script.</summary>
    public static bool HasScript(FractalType type, FractalParameters? p)
        => ScriptSeconds(type, p, out bool has) >= 0 && has;

    /// <summary>#2217 — the script's duration in seconds for <paramref name="type"/>; 0 without
    /// a (valid) script or for a family without scripts.</summary>
    public static double ScriptSeconds(FractalType type, FractalParameters? p) => ScriptSeconds(type, p, out _);

    private static double ScriptSeconds(FractalType type, FractalParameters? p, out bool has)
    {
        has = false;
        if (p == null) return 0;
        if (type == FractalType.MathPlane)
        {
            if (!MathPlaneScene.TryParse(p.MathPlaneScene, out var s2, out _) || s2.Steps.Count == 0) return 0;
            has = true;
            return MathPlaneScript.Duration(s2);
        }
        if (type == FractalType.MathPlane3D)
        {
            if (!MathPlane3DScene.TryParse(p.MathPlane3DScene, out var s3, out _) || s3.Steps.Count == 0) return 0;
            has = true;
            return MathPlane3DScript.Duration(s3);
        }
        return 0;
    }

    /// <summary>#2217 — whether <paramref name="shot"/>, rendering <paramref name="renderType"/>
    /// with <paramref name="p"/>, plays the scene's script (2D or 3D).</summary>
    public static bool Plays(SceneShot shot, FractalType renderType, FractalParameters? p)
        => shot.PlayScript && HasScript(renderType, p);

    /// <summary>#2217 — the script clock of <paramref name="type"/> in <paramref name="p"/>.</summary>
    public static double GetTime(FractalType type, FractalParameters p)
        => type == FractalType.MathPlane3D ? p.MathPlane3DScriptTime : p.MathPlaneScriptTime;

    /// <summary>#2217 — set the script clock of <paramref name="type"/> (clamped to ≥ 0); other
    /// families are left alone.</summary>
    public static void SetTime(FractalType type, FractalParameters p, double seconds)
    {
        double s = double.IsFinite(seconds) ? System.Math.Max(0, seconds) : 0;
        if (type == FractalType.MathPlane) p.MathPlaneScriptTime = s;
        else if (type == FractalType.MathPlane3D) p.MathPlane3DScriptTime = s;
    }
}
