---
id: library/procedural/l-system
title: L-System
aliases: [MathLSystemText, L-System]
category: library/procedural
contexts: [type.LSystem]
related: []
types: [LSystem]
order: 2
---

# L-System

## L-Systems

Aristid Lindenmayer (1968) — formal grammar for modelling plant
growth.  An L-system is

```text
  axiom    A finite starting string.
  rules    Productions "X → string"; rewrite every occurrence
           of X simultaneously each generation.
  alphabet Symbols.  Standard turtle interpretation:
              F   forward, draw line
              f   forward, no draw
              +   turn left by Δθ
              −   turn right by Δθ
              [   push state (position + heading)
              ]   pop state
```

After N generations the resulting string is walked as TURTLE
GRAPHICS, drawing the fractal curve.

## Classic Curves

```text
  Hilbert            Space-filling curve.  Axiom: A.
                     A → −BF+AFA+FB−, B → +AF−BFB−FA+
  Koch Snowflake     Axiom: F++F++F.   F → F−F++F−F
  Koch Curve         Open Koch.  Axiom: F.   F → F+F−−F+F   (60°)
  Dragon Curve       Axiom: FX.        X → X+YF+,   Y → −FX−Y
  Sierpinski Curve   Many variants — F + rotation rules
  Plant              Axiom: X.   X → F[+X][−X]FX,   F → FF
  Penrose            Sub-tiling rules over multiple symbols
  Pythagoras Tree    Branching binary tree (45°).  Axiom: A.
                     A → B[+A]−A,   B → BB
  Peano              Space-filling, 9-segment (90°).  Axiom: X.
                     X → XFYFX+F+YFXFY−F−XFYFX
                     Y → YFXFY−F−XFYFX+F+YFXFY
  Levy C Curve       Self-similar C (45°).  Axiom: F.   F → +F−−F+
  Pentigree          Five-fold McWorter (36°).  Axiom: F.
                     F → +F++F−−−−F−−F++F++F−
```

## Dimension

For self-similar curves the dimension matches the IFS formula:
log N / log (1/r).  The Hilbert curve has dimension 2 — it FILLS
the plane in the limit.

## Parameters

```text
  LSystemPresetName : string   Preset name ("Hilbert", "Koch",
                               "Dragon", "Plant", …).
  LSystemDepth      : int      Generation count N.  Default 5.
                               Clamped to [0, 12]; strings grow
                               exponentially with depth.
```

## As a User Equation

L-Systems use string-rewriting + turtle graphics — they cannot be
expressed through the User Equation per-pixel kernel.

## Sources

The works this page draws on are credited in the bibliography:

- [Fractal geometry and complex dynamics](../../../Resources-Bibliography.md#fractal-geometry-and-complex-dynamics)
- [Specific fractal families](../../../Resources-Bibliography.md#specific-fractal-families)
