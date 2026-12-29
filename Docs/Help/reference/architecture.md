---
id: reference/architecture
title: Architecture
aliases: [ArchitectureText, Architecture]
category: reference/contributors
contexts: []
related: [Technical/Architecture-Overview.md]
types: []
---

# Architecture

## Architecture Overview

Fracturing Fog is structured as a layered .NET 10 solution:

```text
  FracturingFog.Abstractions (cross-platform, UI-free)
    • Models, ViewState, interfaces (IFractalRenderer / IGpuSurface /
      IFractalCalculator / IColorMap / IFractalRenderHost /
      IFractalInputController / IColorThemeService / IHelpContent-
      Provider / IPaletteExtractionService / IVideoZoomController).
    • HelpTextBundle (this file).
    • POCO DTOs: ColorThemeDef, LightSourceDef, PbrMaterialBandDef,
      FractalViewState, Region, etc.

  FracturingFog.UI.Avalonia (cross-platform Avalonia 12 shell)
    • App / Views (axaml) / ViewModels / Controls / Slideshow / Input.
    • Pure MVVM — no System.Drawing, no Vortice, no Win32.
    • GpuSurfaceControl is a NativeControlHost wrapping an
      IGpuSurface (HWND on Windows; CAMetalLayer / VkSurface
      placeholders for future ports).

  FracturingFog.Rendering (DirectX 11) + Rendering.Skia / Silk
    • Vortice DXGI swap-chain on Windows.
    • Skia is a pure-managed cross-platform fallback (no GPU yet).
    • Silk.NET shells reserved for Vulkan / OpenGL back-ends.

  Rendering.Silk.Smoke + Rendering.Skia (smoke / portable paths)

  Server + ServerHost (the headless --server worker)
    • Mutual-TLS framed protocol.
    • Per-job sandbox: 32 concurrent connections, per-IP rate limit,
      configurable timeout, queue depth, work-dir auto-sweep.
    • Forbidden fractals (UserEquation / Sandbox / UserBulb) blocked
      at the protocol layer to prevent remote code execution.

  Client (the in-shell remote driver)
    • Sealed connection vault (AES-GCM under user master password,
      PBKDF2-SHA256 200k iterations, per-entry salt).
    • Render presets — image OR video — saved separately from
      connections.

  Calculators (per-family compute kernels)
    • IFractalCalculator implementations: Mandelbrot, Julia, Burning
      Ship, Tricorn, Multibrot, Phoenix, Newton, Buddhabrot, IFS,
      L-System, Strange Attractor, Mandelbulb, User Equation
      (equation language), Sandbox (equation language), User Bulb 3D (raymarch),
      Tear Drop, plus the CalculatorGen-emitted Generated family.

  CalculatorGen (compile-time code generator)
    • AST + lexer + parser + symbolic differentiator + simplifier +
      Taylor expander + scalar / AVX2 / perturbation emitters.
    • Emits five execution paths per generated calculator: scalar
      reference, AVX2+FMA, ILGPU GPU, perturbation, BLA.
    • Self-test scaffolding for path agreement.

  ColorGen (algorithmic palette generator)
    • Tiny DSL parser + Roslyn emitter for IColorMap implementations.
    • Live "Compile & Load" path keeps maps in memory; "Generate
      via ColorGen" writes permanent .cs to the source tree.

  Imaging / Audio / Export / Batch
    • BMP / PNG / TIFF writers + multi-tile poster compositor.
    • NAudio-based capture + spectral-flux beat detector.
    • CLI parser (Batch.CommandLine) for headless renders.
```

Since #2439 `RenderSurfaceView` holds both ways to show a finished frame: `GpuSurfaceControl` (the
native window above) and a visual that Avalonia's render thread draws from the frame in memory.
`SurfaceRenderer` stands in front of the native renderer and passes each frame to the one in use.

## Build

```text
  dotnet build FracturingFogCLD.sln
  dotnet run --project Server.Tests
```

The solution targets .NET 10. The Avalonia shell uses ReactiveUI for
property change notification and ReactiveCommand for commands.

## Entry points

```text
  • UI shell:        FracturingFog.exe
  • Headless render: FracturingFog.exe --batch [opts]
  • Render server:   FracturingFog.exe --server [opts]
  • Remote batch:    FracturingFog.exe --batch --remote …
```

## Where things live

```text
  Abstractions\Models\          shared DTOs + view state
  Abstractions\Help\            this Help bundle
  UI.Avalonia\Views\            .axaml files
  UI.Avalonia\ViewModels\       VM logic
  Hosting\                      host services (IColorThemeService,
                                IHelpContentProvider, palette etc.)
  Calculators\                  every per-family kernel
  Calculators\Generated\        CalcGen output
  Models\ColorSchemes\          built-in IColorMap implementations
  Models\ColorSchemes\Generated\ ColorGen output
  Server\                       --server worker + protocol DTOs
  Client\                       Client dialog + vault
  Resources\                    bundled icons + JSON seeds + ffmpeg
```

## See also

```text
  PHASE2_AVALONIA_MIGRATION.md       Migration history
  Docs\Avalonia-UserGuide.md         Full UX walkthrough
  Docs\Architecture-Overview.md      Module-by-module deep dive
  Docs\CalculatorGen-Architecture.md Generator internals
  Docs\ServerAdmin-Guide.md          Deployment + cert PKI
```

## See also

- [Architecture Overview](../../Technical/Architecture-Overview.md)
