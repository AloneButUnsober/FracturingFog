---
id: library/procedural/ifs
title: IFS
aliases: [MathIFSText, IFS]
category: library/procedural
contexts: [type.IFS]
related: []
types: [IFS]
order: 1
---

# IFS

## Iterated Function Systems (IFS)

Hutchinson (1981), popularized by Michael Barnsley.  A finite set
of CONTRACTIVE affine maps

```text
        T_i(x, y) = ( a_i·x + b_i·y + e_i ,
                      c_i·x + d_i·y + f_i )
```

has a unique compact attractor A satisfying

```text
        A = ⋃ T_i(A)
```

The attractor is rendered via the CHAOS GAME (Barnsley): pick a
random point, apply a randomly chosen map (weighted by w_i), and
plot the result.  After N iterations the plotted points fill the
attractor with arbitrary precision.

## Classic Examples

```text
  Sierpinski Triangle   3 half-scale maps to triangle corners
  Sierpinski Carpet     8 third-scale maps (excludes center)
  Barnsley Fern         4 maps with a single tiny stem map
  Koch Snowflake        4 third-scale maps, one rotated
  Dragon Curve          2 half-scale rotated maps
  Tree                  2 + branch maps
```

## Self-Similarity Dimension

For N maps each of contraction ratio r the similarity dimension
is

```text
        d = log N / log (1/r)

Sierpinski triangle (N=3, r=1/2):  log 3 / log 2 ≈ 1.585
Koch curve         (N=4, r=1/3):  log 4 / log 3 ≈ 1.262
```

## Parameters

```text
  IFSPresetName : string   "Sierpinski Triangle", "Barnsley Fern",
                           "Koch", "Dragon", "Tree", etc.
  IFSIterations : int      Total chaos-game iterations.  Default
                           2 000 000.  More iterations → smoother
                           coverage of fine attractor branches.
  IFSMaps       : List<AffineMap>?
                           Optional override.  Each AffineMap is
                           (A, B, C, D, E, F, Weight).  Picks are
                           weighted by Weight; the first 50
                           settle iterations are discarded.
```

## As a User Equation

IFS uses the chaos game, not per-pixel iteration — it cannot be
expressed through the User Equation kernel.

## Sources

The works this page draws on are credited in the bibliography:

- [Fractal geometry and complex dynamics](../../../Resources-Bibliography.md#fractal-geometry-and-complex-dynamics)
- [Specific fractal families](../../../Resources-Bibliography.md#specific-fractal-families)
