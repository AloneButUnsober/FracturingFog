# Third-Party Notices

Fracturing Fog is licensed under the GNU Affero General Public License v3.0
(see [`LICENSE`](LICENSE)). It incorporates, references, or depends on the
third-party components and prior-art algorithms listed below. Each remains
under its own license; this file is provided for attribution and compliance.

This document is informational. In case of conflict, the individual component's
own license text (as distributed with that component) governs.

---

## 1. Runtime & build dependencies (NuGet)

All packages below are referenced as external NuGet dependencies (not vendored
into this repository). All are permissive (MIT / Apache-2.0 / BSD / NCSA) and
impose attribution-in-distribution only — none impose copyleft on Fracturing
Fog.

| Package | License | Project(s) |
|---------|---------|------------|
| Avalonia, Avalonia.Desktop, Avalonia.Themes.Fluent, Avalonia.Fonts.Inter, Avalonia.Controls.ColorPicker | MIT | UI.Avalonia, PaletteBuilder |
| Avalonia.AvaloniaEdit | MIT | UI.Avalonia |
| Avalonia.Headless, Avalonia.Skia | MIT | Tools/FormRegression, UI.Tests |
| Tmds.DBus.Protocol | MIT | Hosting (Linux colour picker) |
| ReactiveUI.Avalonia | MIT | UI.Avalonia, PaletteBuilder |
| SkiaSharp | MIT | Engine, Rendering.Skia, FracturingFog.Win, PaletteBuilder.Lib |
| Silk.NET.* (Core, OpenGL, Windowing, Input, GLFW extensions) | MIT | Rendering.Silk |
| Vortice.* (Direct3D11/12, DirectX, DXGI, D3DCompiler, Mathematics) | MIT | Rendering.D3D, FracturingFogCLD |
| NAudio | MIT | Audio, Audio.Win, FracturingFogCLD |
| MathNet.Numerics | MIT | Audio, PaletteBuilder.Lib |
| Microsoft.CodeAnalysis.CSharp / .Scripting (Roslyn) | MIT | Engine, CalculatorGen.*, ColorGen.Lib |
| BenchmarkDotNet | MIT | FracturingFogCLD, Benchmarks |
| Markdig | BSD-2-Clause | Tools/DocSiteGen |
| xunit.v3, xunit.runner.visualstudio | Apache-2.0 / MIT | Server.Tests |
| Microsoft.NET.Test.Sdk | MIT | Server.Tests |
| System.Drawing.Common | MIT | FracturingFog.Win |
| ILGPU | NCSA (University of Illinois/NCSA Open Source License) | Engine, Compute.Smoke, FracturingFogCLD |
| ILGPU.Algorithms | NCSA (University of Illinois/NCSA Open Source License) | Engine |
| ZXing.Net | Apache-2.0 | Engine (decode-only verifier for fractal QR codes, #1305) |
| **QuestPDF** | **QuestPDF Community License** (see note below) | PaletteBuilder.Lib |

### QuestPDF — dual-license note

QuestPDF is distributed under the **QuestPDF Community License**: free (MIT-like)
for individuals and for companies/organizations with annual gross revenue below
USD $1,000,000; a paid Professional/Enterprise license is required above that
threshold. This obligation is independent of Fracturing Fog's own AGPL-3.0
license and applies to the *user/distributor* of QuestPDF.

QuestPDF is used only in `PaletteBuilder.Lib` for PDF export of palette sheets.
The Fracturing Fog maintainer's use currently falls under the free Community
tier. Downstream distributors or forks that exceed the revenue threshold are
responsible for obtaining a commercial QuestPDF license, isolating, or removing
the dependency.

See <https://www.questpdf.com/license/> for current terms.

---

## 2. Prior-art algorithms & techniques

The following are **algorithms, mathematical methods, and rendering techniques**
described in academic papers, technical reports, or public articles. Algorithms
and mathematical methods are not themselves copyrightable; the implementations
in this repository are original code written for Fracturing Fog. These entries
are provided as scholarly attribution, not because any code was copied.

- **Double-Double / Quad-Double arithmetic**
  Y. Hida, X. S. Li, D. H. Bailey — *"Algorithms for Quad-Double Precision
  Floating Point Arithmetic"*, Lawrence Berkeley National Laboratory Technical
  Report (2000/2007), and the accompanying `qd` reference library.
  Implemented independently in `Abstractions/Math/DoubleDouble.cs` and
  `Abstractions/Math/QuadDouble.cs`.

- **QR Code symbology + halftone QR**
  ISO/IEC 18004 (QR Code Model 2) for the symbol, Reed-Solomon and mask
  rules; the encoder layout follows the structure of Project Nayuki's
  "QR Code generator library" (MIT). H.-K. Chu, C.-S. Chang, R.-R. Lee,
  N. J. Mitra — *"Halftone QR Codes"*, ACM SIGGRAPH Asia 2013, for the 3x3
  sub-module halftone style. Russ Cox — *"QArt Codes"* (research.swtch.com/qart,
  2012), for shaping the free data bits by GF(2) elimination (#1402).
  Implemented independently in `Engine/Imaging/Qr/` (#1305).

- **Perturbation-theory Mandelbrot rendering (arbitrary-precision deep zoom)**
  K. I. Martin — *SuperFractalThing* method, as described at
  <https://www.fractalforums.com/announcements-and-news/superfractalthing-arbitrary-precision-mandelbrot-set-rendering-in-java/>.
  Provides the reference-orbit + per-pixel delta approach used in the deep-zoom
  calculators.

- **Bilinear Approximation (BLA) for perturbation acceleration**
  Method popularized on fractalforums.com and in the Imagina / Kalles Fraktaler
  lineage. Implemented independently in `Engine/Math/Bla.cs`.

- **Analytic surface normals & exterior distance estimation, soft shadows**
  Techniques after Inigo Quilez (`z · conj(dz/dc)` normals; soft-shadow
  sharpness), from his public articles on distance-estimated fractals and
  lighting. Used in the CalculatorGen shading templates and lighting pipeline.

- **Parallel PNG encoding (pigz technique) + zlib's adler32_combine**
  Mark Adler — *pigz* (<https://zlib.net/pigz/>), for compressing independent
  sync-flushed chunks on several threads and concatenating them. The Adler-32
  combine step in `Engine/Imaging/ParallelPngWriter.cs` (`Adler32Combine`) is a
  C# rewrite, altered from the original, of `adler32_combine` in zlib's
  `adler32.c` by Jean-loup Gailly and Mark Adler, used under the zlib licence
  (<https://zlib.net/zlib_license.html>). No other pigz or zlib code is copied;
  deflate itself is .NET's `System.IO.Compression` (#1640).

- **Milnor / Hubbard derivative recurrences** for exterior distance, referenced
  in the CalculatorGen differentiator.

- **Acid Warp palette-cycling pattern field**
  Inspired by Noah Spurrier's 1992 DOS *Acid Warp* demo (modern SDL/Emscripten
  port by Boris Gjenero / dreamlayers). The upstream acidwarp is **GPL-licensed**
  (a GPL-2.0-only upstream would *not* be license-compatible with AGPL-3.0). The
  Fracturing Fog implementation is a **clean-room** reimplementation of the
  *mathematics only* — the closed-form pattern maps (plasma sums, radial/angular
  sine interference, XOR fields) reimplemented fresh in C#. **No acidwarp source
  code, precomputed lookup tables (`lut_sin` / `lut_dist` / `lut_angle`), or
  palette data were copied.** Pattern equations and math are not copyrightable,
  so the upstream GPL does not attach to this original code. Implemented in
  `Engine/Calculators/AcidWarpCalculator.cs` (see also
  `Engine/Models/ColorSchemes/AcidWarpSpectrum.cs` and
  `Docs/Technical/AcidWarp-Mode-Design.md` §0 licensing gate). Credit to Noah
  Spurrier (original concept) and Boris Gjenero (modern port) is given as a
  courtesy.

---

## 3. Code derived from other projects

Unlike section 2, these files contain code translated from another project's
source, not only its published method. Each upstream project's licence is
compatible with AGPL-3.0, and its copyright holder is named in the files' SPDX
headers.

- **Imagina** — period-synchronised linear approximation (LA stages + the
  approximation transform, AT).
  - **Upstream:** <https://github.com/5E-324/Imagina>, `HInfLAEvaluator.h` /
    `HInfLAEvaluator.cpp` at commit `cd046377` (2024-01-23), read 2026-11-03.
    **AGPL-3.0** (its `LICENSE.txt`), the same licence as Fracturing Fog.
  - **Copyright holder:** GitHub user 5E-324, whose GitHub profile gives the name
    "Yu, Zhuoran" (commits authored as "Zhuoran"; read 2026-11-03). Imagina's
    source files carry no copyright line of their own.
  - **`Engine/Math/LaStageTable.cs`** (#1625): the stage builders `Stage0` /
    `NextStage` are a C# translation of `CreateLAFromOrbit` / `CreateNewLAStage`
    (same branches, length caps, look-ahead and next-index bookkeeping). `La.Step`
    / `La.Compose` / `La.DetectPeriod` translate `LAInfo::Step` / `Composite` /
    `DetectPeriod`.
  - **`Probes/LaProbe.cs`** (#1624): the evaluator and the AT translate
    `EvaluateLA` / `EvaluatePT` / `EvaluateAT`, `LAInfo::CreateAT` and
    `CreateATFromLA`.
  - **`Engine/Calculators/MandelbrotCalculator.La.cs`** (#1626): the engine's
    per-pixel evaluator. Its stage loop translates `EvaluateLA` and its derivative
    update `LAInfo::EvaluateDzdc`; the plain tail is FF's own rebased loop.
  - **`Engine/Math/LaAt.cs`** (#1627): `Create` / `Usable` / `Select` translate
    `LAInfo::CreateAT`, `ATInfo::Usable` and `CreateATFromLA`; the AT block of
    `EvaluateLa` translates the AT part of `HInfLAEvaluationTask::Evaluate` and
    `EvaluateAT`.
  - **`Rendering.D3D/LaKernelSource.cs`** (#1630): the GPU LA kernel, HLSL for both
    the D3D11 and the Vulkan backends. Its AT and stage loop are the HLSL form of the
    engine's translations above (`RunLaAt`, `LaRunStages`), so they derive from
    `EvaluateAT` / `EvaluateLA` / `LAInfo::EvaluateDzdc`; the plain tail is FF's own.
    #1664 adds `BuildFloatExp` (`CSPerturbLAFX`), the same kernel in float-exp arithmetic
    (FF's #1331 number format), so it derives from the same functions.
  - **`Engine/Math/LaStageTableFx.cs`** (#1847) and **`Engine/Calculators/MandelbrotCalculator.LaFx.cs`**
    (#1847): line-for-line FloatExp ports of `LaStageTable.cs`'s builders and of the engine's
    evaluator (`EvaluateLa` / `LaRunStages`), so they derive from `CreateLAFromOrbit` /
    `CreateNewLAStage` / `LAInfo::Step` / `Composite` / `DetectPeriod` and `EvaluateLA` /
    `LAInfo::EvaluateDzdc` as those do. *(Listed here in #1886: #1847 shipped them without
    this entry or the upstream SPDX line, both added then.)* #1886 adds the AT block to
    `EvaluateLaFx`, from the AT part of `HInfLAEvaluationTask::Evaluate` and `EvaluateAT` as
    in `MandelbrotCalculator.La.cs`.
  - **`Engine/Math/LaAtFx.cs`** (#1886): `LaAt.cs`'s `Create` / `Usable` / `Select` over the
    float-exp table, so it derives from `LAInfo::CreateAT`, `ATInfo::Usable` and
    `CreateATFromLA`.
  - **`LaPeriodTest.MinMagnitude`** in `Engine/Math/LaStageTable.cs` (#1626)
    translates the `PERIOD_DETECTION_METHOD2` branches of `LAInfo::Step` /
    `Composite` / `DetectPeriod` (the `MinMag` field and its 2⁻⁶ / 2⁻³ factors).
  - **Changes from upstream:** the function-by-function mapping and every change
    (a different default period test, composite δc bound, per-step δc check, climbing
    back to the top stage, FF's bailout and rebase rule, double precision only, no
    step past the iteration cap, a stricter AT precision margin; #1614: climbing back a
    stage at shared step boundaries and 3 "stage bits" in place of the log16 length rule
    above stage 0) are in `Docs/Technical/Period-Synchronised-LA-DesignPlan.md` §2.6–2.7.

- **FDLIBM 5.3** (Freely Distributable LIBM, Sun Microsystems) — software double
  elementary functions for the GPU ODE kernels.
  - **Upstream:** <https://www.netlib.org/fdlibm/> (FDLIBM version 5.3), read
    2026-12-15: `e_exp.c`, `e_log.c`, `e_pow.c`, `k_sin.c`, `k_cos.c`, `s_sin.c`,
    `s_cos.c`, `e_rem_pio2.c`, `k_rem_pio2.c`, `s_atan.c`, `e_atan2.c`.
  - **Copyright holder and licence:** Sun Microsystems, Inc. (Copyright 1993 for the
    SunSoft files, 2004 for `e_exp.c` and `e_pow.c`). Notice, preserved verbatim in the
    file header as the licence asks:

    > Copyright (C) 1993 by Sun Microsystems, Inc. All rights reserved.
    >
    > Developed at SunSoft, a Sun Microsystems, Inc. business.
    > Permission to use, copy, modify, and distribute this
    > software is freely granted, provided that this notice
    > is preserved.

    (`e_exp.c` and `e_pow.c`: "Copyright (C) 2004 by Sun Microsystems, Inc. All rights
    reserved." with the same permission sentence.)
  - **`Rendering.D3D/SoftDoubleSource.cs`** (#2163, Physics DSL P4): HLSL ports of
    `__ieee754_exp`, `__ieee754_log`, `__ieee754_pow`, `__kernel_sin`, `__kernel_cos`,
    `sin`, `cos`, `__ieee754_rem_pio2`, `__kernel_rem_pio2`, `atan` and
    `__ieee754_atan2` (same constants, branches and order of operations), compiled by FXC
    (D3D11) and DXC (Vulkan, linked into `Rendering.Vulkan`).
  - **Changes from upstream:** listed in the file header (word access by bit casts,
    the divide and int ↔ double conversions in software, special results built from bits,
    no floating-point flags, one shared reduction for sin and cos, `pow(±1, y)` as .NET's
    `Math.Pow`). Bibliography: `Docs/Resources-Bibliography.md#fdlibm`.

---

## 4. External binaries (not compiled in)

- **FFmpeg** — invoked as an external executable for video/frame encoding, and
  optionally bundled with Windows releases. FFmpeg is distributed under the
  **GPL** (or LGPL depending on build). AGPL-3.0 is GPLv3-compatible, so shipping
  an unmodified FFmpeg binary alongside Fracturing Fog is a compatible aggregate
  ("mere aggregation"), not a derivative work. On Linux/macOS the user's
  apt/brew install is governed by their distribution's packaging. Bundlers must
  ship FFmpeg's own license and, for GPL builds, its corresponding source offer.
  See <https://ffmpeg.org/legal.html>.

- **Intel Open Image Denoise (OIDN) 2.5.1** and **oneTBB** — optional learned
  denoiser (#1338), never bundled: the in-app installer (Control Center →
  Advanced → Denoiser (Intel OIDN)…) downloads the official release from
  <https://github.com/RenderKit/oidn/releases>, checks its pinned SHA-256, and
  keeps only the CPU runtime (`OpenImageDenoise`, its core and CPU device
  modules, oneTBB) plus the release's `LICENSE.txt` and `third-party-programs*.txt`
  in the user data folder. Both are licensed under the **Apache License 2.0**,
  which is compatible with AGPL-3.0 (GPLv3 accepts Apache-2.0 code). Loaded at
  runtime through its C API; nothing of it is compiled into Fracturing Fog.

- **Microsoft DirectX Shader Compiler (DXC) v1.9.2609** — the HLSL → SPIR-V
  compiler the Vulkan GPU compute kernels run at run time (#1455). The Linux
  x86-64 AppImage bundles the official release binaries (`dxc` and its `lib/`
  libraries) from <https://github.com/microsoft/DirectXShaderCompiler/releases>,
  checked against a pinned SHA-256 (`Tools/Packaging/fetch-dxc.sh`), in
  `usr/bin/dxc/` together with the release's licence files. DXC is licensed under
  the **University of Illinois/NCSA Open Source License** (the LLVM release
  licence), a permissive licence compatible with AGPL-3.0. It runs as a separate
  process; nothing of it is compiled into Fracturing Fog.

## 5. Fonts

- **Inter** (bundled via `Avalonia.Fonts.Inter`) — SIL Open Font License 1.1.

## 6. Test data

- **fractadyne bench-kit locations** (WindySnowOwl, <https://github.com/WindySnowOwl/fractadyne/tree/main/bench-kit>):
  the repository is licensed under the **Apache License 2.0**, which permits redistribution with
  attribution. `Server.Tests/S2032ApPeriodTests.cs` embeds the centre and zoom of two of its ladder scenes:
  `44-mini-p14416-1e1001.kfr` and `52-path-1e1000.kfr`. Each test uses a shorter iteration cap than the
  scene file. Nothing of the kit is compiled into Fracturing Fog. Bibliography: `#fractadyne-bench-kit`.

---

*Maintainers: when adding or removing a dependency, update this file. When
adapting an algorithm from a published source, add a scholarly attribution
entry to Section 2.*
