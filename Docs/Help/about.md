---
id: about
title: About Fracturing Fog
aliases: [AboutText, About Fracturing Fog]
category: about
contexts: []
related: [User/Avalonia-UserGuide.md]
types: []
---

# About Fracturing Fog

Fracturing Fog — real-time high-precision Mandelbrot & friends explorer.

Built for deep zoom: double → double-double (DD) → quad-double (QD)
auto-promotion with perturbation, series approximation, and bilinear
approximation past zoom 1e25. 74 built-in fractal types share the same
view-state, color pipeline, and capture suite.

```text
• UI:         Avalonia 12 MVVM shell. Cross-platform foundation;
              Windows ships first, macOS / Linux follow Skia / Metal /
              Vulkan renderer back-ends.
• Renderer:   DirectX 11 / 12 via Vortice on Windows. The render
              surface is hosted in a NativeControlHost so the DXGI
              swap-chain code path stays unchanged across UI shells.
• Calculator: SIMD-vectorized scalar / DD / QD CPU paths + perturbation
              + series approximation + BLA. ILGPU GPU path for the
              generated Mandelbrot family and User Bulb 3D.
• Themes:     200+ built-in palettes (gradient, cycling, Phong3D, PBR,
              distance estimation, orbit traps, domain coloring, …)
              plus an algorithmic ColorGen DSL and a live-preview
              theme editor. JSON import / export for sharing.
• Equations:  one safe equation language (User Equation + Sandbox),
              rendered live by an interpreter; User Equation's
              CalcGen toggle compiles it to scalar / AVX2 / GPU /
              perturbation calculators for speed and deep zoom.
• 3D:         Mandelbulb plus User Bulb 3D — Vec3 / Quat raymarched
              escape-time engine with analytic + numerical DE,
              animated time parameter, OBJ mesh export.
• Audio:      Fractured Waves Reactive Audio slideshow (loopback /
              file / microphone / fractal-synth) with on-beat region +
              theme transitions.
• Capture:    Single-frame PNG, multi-tile Poster, MP4 / lossless
              FFV1 / lossless H.264 video, PNG sequence.
• Client/Svr: Mutual-TLS render server + sealed-vault client. Render
              on a workstation, drive from a laptop.
```

Since #2439 the native window is only one of two ways to show the picture. On Windows with
Direct3D 11 Avalonia draws the finished frame itself, and the native window is what it goes back to. See
[Who shows the picture](guide/control-center.md#who-shows-the-picture).

## See also

- [Avalonia UserGuide](../User/Avalonia-UserGuide.md)

## Links

- [Mandelbrot set (Wikipedia)](https://en.wikipedia.org/wiki/Mandelbrot_set)
- [Benoit Mandelbrot (Wikipedia)](https://en.wikipedia.org/wiki/Benoit_Mandelbrot)
- [Mandelbulb (skytopia)](https://www.skytopia.com/project/fractal/2mandelbulb.html)
- [Perturbation theory (K.I. Martin)](https://www.fractalforums.com/announcements-and-news/superfractalthing-arbitrary-precision-mandelbrot-set-rendering-in-java/)
- [Avalonia UI](https://avaloniaui.net)
- [Vortice.Windows](https://github.com/amerkoleci/Vortice.Windows)
- [ffmpeg](https://ffmpeg.org)
- [ILGPU](https://www.ilgpu.net)
- [FFV1 (Wikipedia)](https://en.wikipedia.org/wiki/FFV1)

## Sources

The works this page draws on are credited in the bibliography:

- [Deep zoom: perturbation, approximation, extended precision](../Resources-Bibliography.md#deep-zoom-perturbation-approximation-extended-precision)
