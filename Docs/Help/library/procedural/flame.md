---
id: library/procedural/flame
title: Flame
aliases: [MathFlameText, Flame]
category: library/procedural
contexts: [type.Flame]
related: []
types: [Flame]
order: 5
---

# Flame

## Flame Fractals (Apophysis-style)

Draves & Reckase, "The Fractal Flame Algorithm" (2003).  A flame
is an iterated function system (IFS) where each map is the
composition of an affine pre-transform and a single non-linear
"variation".  The result is tone-mapped through a log-density
histogram with gamma correction and per-map colour blending — the
visual signature of every Apophysis / Chaotica / Electric Sheep
flame ever rendered.

## Construction

```text
For each chaos-game step:
  1. Pick map i with probability w_i / Σ w_j.
  2. Apply the affine pre-transform
        p' = A · p + t
     (six coefficients per map: A is 2×2, t is 2-vector).
  3. Apply the non-linear variation v_i
        q = V_{v_i}(p', amount_i).
  4. Update the running per-point colour
        c ← (c + colorIndex_i) · 0.5
     (geometric blend of every map traversed so far).
  5. Splat the (q, c) sample into the per-pixel hit + colour
     histograms.

After 8 M (default) samples the histograms drive the tone-map:
  α     = log(hit + 1) / log(maxHit + 1)            density
  α_γ   = α ^ (1 / gamma)                            gamma-boost
  bright = vibrancy · α_γ + (1 − vibrancy) · α       blend
  rgb   = palette(avgColor) · bright                 modulate
```

## Variations (Slice 2)

Eight stock variations are wired:

```text
  Linear      identity
  Sinusoidal  (sin x, sin y)
  Spherical   (x, y) / (x² + y²)
  Swirl       rotate by r² about the origin
  Polar       (θ/π, r − 1)
  Heart       r · (sin θr, −cos θr)
  Disc        (θ/π) · (sin πr, cos πr)
  Julia       √r · (cos φ, sin φ), φ = θ/2 + nπ random
```

Apophysis ships ~49 variations; the eight here are the ones
that appear in essentially every gallery flame.  Adding more is
mechanical — extend FlameVariation + ApplyVariation in
FlameRenderer.cs.

## Your own maps

Under Own maps in the params panel, write equations instead of picking a preset. Each line is one map of the chaos
game: the next point is the value of the equation at the last point `z`. `c` is a constant that you set below the
text; it can be animated.

```text
  sqrt(z - c)
  -sqrt(z - c)
```

These two lines are the preset Julia Inverse. They run `z^2 + c` backwards, one of its two roots at a time, and the
points settle on the Julia set of `c`.

A weight in front of a line says how often it is picked. A second number, from 0 to 1, is its colour in the theme:

```text
  0.3, 0.9: 0.5*conj(z)^2 + 0.3
```

Without them every line has weight 1, and the lines share out the theme evenly. More to try:

```text
  --- Julia Coral (a preset): a third map that shrinks and folds ---
  sqrt(z - c)
  -sqrt(z - c)
  0.3: 0.5*conj(z)^2 + 0.3

  --- Spirals, with c = -0.8 + 0.156i ---
  sqrt(z - c)
  -sqrt(z - c)
  0.1: 0.4*z*i

  --- Sierpinski triangle ---
  0.5*z
  0.5*z + 0.5
  0.5*z + 0.25 + 0.433*i

  --- Toss a coin between two powers, with c = 0.6 + 0.3i: a cloud of points ---
  z^-2 + c
  z^6 + c
```

- The [equation language](../../reference/equation-grammar.md) is that of the User Equation type. `n`, `iter`, `prev`
  and `rand` are refused: a flame picks its maps at random by itself.
- The affine transform and the amount of a preset's map are written into the equation: `0.7*sin(0.5*z + 0.2)`.
- A flame of equations is drawn in the complex plane, with the imaginary part growing downwards as in the Julia type.
  The same view shows the same place in both. The other presets are fitted to the window.
- A point that grows past the largest number starts again at a random place and settles for 20 steps.
- A map that shrinks on average gives a shape. Maps that only grow give scattered points, or an empty picture.
- Own maps replace the preset; picking a preset removes them.
- Batch: `--param "FlameUserMaps=sqrt(z - c)\n-sqrt(z - c)"`, with `\n` between lines, and `--param FlameCRe=0.3`,
  `--param FlameCIm=0.5`. Regions save the maps and `c`.

The chaos game and its picking of maps by weight are Barnsley's. Inverse iteration is a standard way to draw Julia
sets; see Matteau and Rochon (2013) for a description.

## Parameters

```text
  FlamePresetName : string  Built-in map table name.
  FlameMaps       : list    Optional explicit map list (overrides
                            the preset when non-null).
  FlameIterations : int     Chaos-game sample count.  Default 8M;
                            density-quality scales with √N.
  FlameGamma      : double  Tone-map gamma exponent.  Default 2.2
                            (Apophysis default).
  FlameVibrancy   : double  Highlight saturation blend, 0..1.
                            0 = linear density (preserves filament
                            tint), 1 = full gamma-on-colour.
```

## Built-in presets

```text
  Sierpinski Linear     — Sierpinski IFS, Linear variation only.
                          Identical shape to the IFS preset but
                          routed through gamma + per-map colour.
  Sierpinski Variation  — Sinusoidal-warped Sierpinski.
  Spherical Pair        — 2-map spherical inversion.
  Swirl Gasket          — 3-leg gasket with r²-swirl rotation.
  Heart Sierpinski      — Concave Heart-warped Sierpinski.
  Polar Julia           — Polar + Julia + Disc three-map blend.
  Julia Inverse         — The Julia set of c, from two equations.
  Julia Coral           — The same with a third, folding equation.
```

## Implementation notes

Spherical clamps to the origin inside a 1e-20 safety bubble to
avoid NaN at the inversion pole.  Julia's two-branch random
rotation uses a thread-local Random so the main chaos-game RNG
stays deterministic across slices.  The attractor-bbox pass
discards samples whose coordinates have already gone NaN /
infinity, so a sampler that lands inside a singular pole during
its 30 k-sample fit doesn't squash the rest of the set into a
single pixel.

Themes that work on density / smooth-iter palettes feed directly
through this renderer — average colour index sits in [0, 1] and
is fed to IColorMap.Map in the same [0, 256) range escape-time
fractals use.

## Sources

The works this page draws on are credited in the bibliography:

- [Fractal geometry and complex dynamics](../../../Resources-Bibliography.md#fractal-geometry-and-complex-dynamics)
- [Specific fractal families](../../../Resources-Bibliography.md#specific-fractal-families)
