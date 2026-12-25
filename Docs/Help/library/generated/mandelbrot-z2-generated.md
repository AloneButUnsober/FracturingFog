---
id: library/generated/mandelbrot-z2-generated
title: Mandelbrot Z² (Generated)
aliases: [MathGeneratedZ2Text, Mandelbrot Z² (Generated)]
category: library/generated
contexts: [type.GeneratedMandelbrotZ2, type.GeneratedMandelbrotZ3, type.GeneratedMandelbrotZ4, type.GeneratedMandelbrotZ5, type.GeneratedTricorn, type.GeneratedBurningShip]
related: []
types: [GeneratedMandelbrotZ2, GeneratedMandelbrotZ3, GeneratedMandelbrotZ4, GeneratedMandelbrotZ5, GeneratedTricorn, GeneratedBurningShip]
---

# Mandelbrot Z² (Generated)

## Mandelbrot Z² (Generated)

A drop-in z² + c calculator emitted by the in-tree CalculatorGen tool
from a single-line equation, NOT hand-written. Same recurrence and
visual output as the standard Mandelbrot set, but the entire C# class
— scalar reference loop, AVX2 lane loop, ILGPU GPU kernel, perturbation
deep-zoom path, and BLA acceleration — is mechanically generated from
the source string

```text
    z*z + c
```

This tab documents what the generator produces and how to drive it.
For the math of the Mandelbrot set itself, see the Mandelbrot tab.

The other generated types work the same way from their own one-line
sources: **Mandelbrot Z³, Z⁴, Z⁵** (z³ + c and up), **Tricorn
(Generated)** (`conj(z)*conj(z) + c`, see [Tricorn](../2d-escape-time/tricorn.md))
and **Burning Ship (Generated)** (`fold(z)*fold(z) + c`, absolute values before squaring, see
[Burning Ship](../2d-escape-time/burning-ship.md)). Each draws the same set as
its hand-written sibling.

## Why a generator?

- Stop hand-writing one ~500-line C# file per fractal family.
- Guarantee scalar / AVX2 / GPU / perturbation / BLA paths stay in lock-step — they are all derived from the same AST.
- Make adding new polynomial fractals (z^3 + c, z^16 + c, custom polynomials) a one-line invocation instead of an LLM session.

## Five execution paths

The generator emits these in a single class. All five are validated
against the scalar reference path by the auto-generated SelfTest.cs.

```text
  1. Scalar           Reference path. Plain `double` arithmetic.
                      One pixel at a time. Used as the ground truth.

  2. AVX2 + FMA       Vector256<double>, four pixels per lane.
                      Complex multiply via Fma.MultiplyAdd /
                      MultiplyAddNegated. Per-lane bailout via
                      Avx.BlendVariable so escaped lanes freeze.

  4. Perturbation     Reference orbit at view centre + per-pixel δ
                      iteration using the symbolic Taylor expansion
                      of p(Z+δ, C+ε) - p(Z, C). For z²+c the
                      expansion is exact: ε + 2Zδ + δ². Used when
                      Zoom ≥ PerturbZoomThreshold (default 1e12).

  5. BLA              Bilinear approximation. Pre-computes
                      A_n = ∂p/∂z(Z_n) and B_n = ∂p/∂c(Z_n) along
                      the reference orbit. At each iter, takes a
                      linear step δ_new = A·δ + B·ε if validity
                      holds (|δ| ≤ 1e-3·|Z|); else falls back to
                      the full perturbation step.

  6. ILGPU GPU        Lazy-init ILGPU Context + Accelerator. One
                      work item per pixel. Reads back a struct of
                      (iter, zr, zi, dr, di) per pixel and runs the
                      colour map on the CPU so themes work.
```

Toggle paths via calculator properties:

```text
    UseGpu                = true | false   (opt-in)
    UsePerturbation       = true | false   (opt-in)
    PerturbZoomThreshold  = 1e12           (gate)
    UseBla                = true | false   (requires UsePerturbation)
```

## Selecting in the UI

Toolbar Type combo →  "Mandelbrot Z² (Generated)"

The entry sits next to the hand-tuned "Mandelbrot" so direct A/B
comparisons against the legacy implementation are one click apart.
Default centre and zoom match the standard Mandelbrot view. Pan,
zoom, region jumps, theme switches, capture, and video all work
unchanged — the generated class implements the same
IFractalCalculator contract every other engine uses.

## Speed and anti-aliasing settings

The generated types take these rows from the parameters panel, like their
hand-written siblings:

- **Adaptive anti-aliasing** (Speed & accuracy tab, all six types). With the
  High, Ultra or Extreme quality preset, only the pixels where the image
  changes take the extra samples. Batch: `--param AdaptiveAa=true`.
- **Skip solid in-set regions** (Speed & accuracy tab, Z² to Z⁵). Fills a tile
  whose whole border is inside the set without iterating its middle. Batch:
  `--param SolidRegionSkip=true`. Deep views that lie inside the set gain most
  (20 to 30 times faster measured). A view of the whole set gains up to 20 % at
  1920 x 1080 and nothing at small sizes, because the inside of the set is
  already cheap there.
- **Interior alpha** (Interior & domain tab, all six types).

The generated Burning Ship and Tricorn have no solid-region row, as the
hand-written ones have none. The fill is only safe where the inside has no
holes, which holds for a polynomial in z and c. On 60 boundary views of the
Burning Ship it would have filled ten times as many escaping pixels per filled
pixel as on Z², up to 252 of them in one frame.

An equation you compile yourself (Equation Builder, Compile & Load) takes the
adaptive anti-aliasing and interior alpha settings too.

## Self-test

Every --selftest invocation writes a sibling validator. Running

```text
    FracturingFog --gentest MandelbrotZ2
```

renders a 64×64 grid through all five paths and reports drift:

```text
    MandelbrotZ2CalculatorSelfTest — scalar ↔ AVX2 ↔ GPU agreement
      grid:           64×64 = 4096 pixels
      max iterations: 256
      mismatches:     0 (0.00%)
      mean |Δit|:     0.0000
      max  |Δit|:     0  (tolerance: 1)
      gpu in-set:     cpu=523  gpu=523  diff=0  → PASS
      perturbation:   cpu=523  pt=523  diff=0  → PASS
      bla:            cpu=523  bla=523  diff=0  → PASS
      result:         PASS

Tolerances:
  • Scalar ↔ AVX2:    maxAbsDiff ≤ 1 (one ULP shift in bailout test)
  • Scalar ↔ GPU:     ≤ 4 boundary pixels   (FMA / device math drift)
  • Scalar ↔ Perturb: ≤ 4 boundary pixels   (round-off in ref orbit)
  • Scalar ↔ BLA:     ≤ 8 boundary pixels   (linearised δ² omission)
```

Output is also mirrored to gentest.out next to the exe (the program
runs WinExe so stdout is detached from the parent console).

## Adding more generated calculators

The repo ships one demo (Mandelbrot Z²). To generate another:

```text
    dotnet run --project CalculatorGen -c Release -- ^
        --equation "z*z*z + c" ^
        --name MandelbrotZ3 ^
        --out Calculators\Generated ^
        --selftest

Grammar accepted:
    z, c                          complex variables
    real literals (incl. 1e-3)    treated as (n, 0) complex
    + - *                         complex arithmetic
    ^N                             integer power 0..16, base = z or c
    ( )                           grouping
    unary -                       complex negation

Not yet supported:
    /  sin  cos  exp  log  |z|  conj  conditional branches
```

Once generated, add a FractalType enum value, plumb through the four
FractalRenderHost touchpoints (field / ctor / colour map / Resize /
SelectAltCalculator dispatch), add a FractalTypeCatalog entry
(Abstractions/Models/FractalTypeCatalog.cs: label, category, one-line
description), and the new calc appears in the Type picker under CalcGen
alongside Mandelbrot Z².

## Where this lives

```text
  CalculatorGen\                       — generator project (console exe)
  CalculatorGen\Parser\                — AST nodes, lexer, parser,
                                         symbolic differentiator,
                                         simplifier, Taylor expander
                                         for perturbation
  CalculatorGen\Emitters\              — scalar, AVX2, perturbation
                                         emitters (each subclasses
                                         EmitterBase)
  CalculatorGen\Templates\             — Calculator.template.cs +
                                         SelfTest.template.cs (emit
                                         placeholders)
  CalculatorGen\SampleOutput\          — reference outputs for diffing
  Calculators\Generated\               — actively built generated calcs

Full authoring guide:
    Docs\CalculatorGen-Authoring.md
```

Includes complete coverage of the AST node types, simplifier rules,
imag-zero optimisation, perturbation Taylor builder, BLA validity
criterion, the ILGPU lifecycle, and trade-offs / future work.

## Sources

The works this page draws on are credited in the bibliography:

- [Fractal geometry and complex dynamics](../../../Resources-Bibliography.md#fractal-geometry-and-complex-dynamics)
- [Specific fractal families](../../../Resources-Bibliography.md#specific-fractal-families)
