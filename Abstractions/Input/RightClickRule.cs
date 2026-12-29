// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

namespace FracturingFog.Input;

/// <summary>When a right button press and release on the picture was a drag (turn the camera, draw a zoom
/// box) and not a click that asks for the menu. The same for every way the mouse reaches FF.</summary>
public static class RightClickRule
{
    public const double HoldMs = 1000;
    public const int MovePx = 5;

    public static bool WasDrag(double heldMs, int dx, int dy) => heldMs > HoldMs || dx * dx + dy * dy > MovePx * MovePx;
}
