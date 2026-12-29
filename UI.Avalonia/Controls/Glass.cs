// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2472: the box behind controls that lie on the picture: dark, translucent, and with the picture behind
// it blurred, so that text stays readable over fine detail. Used on the render window and in the docked
// studios. Blur: Avalonia 12.2's backdrop effects (Docs/Resources-Bibliography.md#avalonia-12x-docs).

using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace FracturingFog.UI.Avalonia.Controls;

public sealed class Glass : Border
{
    /// <summary>FF_GLASS_BLUR: on, off, or auto = on until the graphics card is too slow for it.</summary>
    public const string Variable = "FF_GLASS_BLUR";

    private const double Radius = 12;
    private static readonly IBrush Thin = new SolidColorBrush(Color.FromArgb(0xA6, 0x14, 0x14, 0x14));
    private static readonly IBrush Thick = new SolidColorBrush(Color.FromArgb(0xE0, 0x1C, 0x1C, 0x1C));
    private static readonly IBrush Edge = new SolidColorBrush(Color.Parse("#3A3A3A"));

    private static string s_choice = Environment.GetEnvironmentVariable(Variable)?.Trim().ToLowerInvariant() ?? "";
    private static bool s_blur = s_choice != "off";
    private static event Action? BlurChanged;

    protected override Type StyleKeyOverride => typeof(Border);

    public Glass()
    {
        BorderBrush = Edge;
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(8);
        Padding = new Thickness(4);
        ClipToBounds = true;
        Look();
    }

    /// <summary>The rounder and lower form for a line of text or small buttons.</summary>
    public static Glass Pill(Control child) => new() { Child = child, CornerRadius = new CornerRadius(14), Padding = new Thickness(10, 4) };

    /// <summary>The picture behind the glass is blurred.</summary>
    public static bool Blur => s_blur;

    /// <summary>Drawing does not keep up: go without the blur from now on. False when there is none to
    /// give up, or the user asked for it.</summary>
    public static bool GiveUpBlur()
    {
        if (!s_blur || s_choice == "on") return false;
        Set(false);
        return true;
    }

    /// <summary>For tests and probes: as if FF_GLASS_BLUR were <paramref name="choice"/>.</summary>
    public static void Choose(string choice)
    {
        s_choice = choice;
        Set(choice != "off");
    }

    private static void Set(bool on)
    {
        if (s_blur == on) return;
        s_blur = on;
        BlurChanged?.Invoke();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        BlurChanged += Look;
        Look();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        BlurChanged -= Look;
        base.OnDetachedFromVisualTree(e);
    }

    private void Look()
    {
        BackdropEffect = s_blur ? new ImmutableBlurEffect(Radius) : null;
        Background = s_blur ? Thin : Thick;
    }
}
