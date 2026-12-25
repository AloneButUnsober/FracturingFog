---
id: reference/equation-grammar
title: Equation language
aliases: [EquationGrammarText, Equation language]
category: reference
contexts: [equation.grammar]
related: [Technical/Equation-Language.md, User/CalcGen-UserGuide.md]
types: [UserEquation, Sandbox]
---

# Equation language

## The equation language

One language for the User Equation editor, the Sandbox editor,
the z₀ seed and the Bail if condition, and CalcGen (#937).  You
write the NEXT iterate, z_(n+1), as an expression.

```text
  Variables   z      the current iterate (starts at z₀; 0 by default)
              c      the pixel (constant per pixel)
              n      iteration index, a real (alias: iter)
              prev   the previous iterate z_(n−1); 0 before step 1
  Constants   pi  e  i
```

## Operators (loosest first)

```text
  let x = a in b          local name (also: x = a; on its own line)
  if cond then a else b   conditional (also: cond ? a : b)
  ||   &&   !             logic; 0 is false, anything else true
  <  >  <=  >=  ==  !=    compare REAL values; project a complex
                          value first with re/im/abs/norm/arg
  +  −                    add, subtract
  *  /                    multiply, divide
  unary −                 −z^2 means −(z^2); write (−z)^2 for the other
  ^                       any exponent, right-associative: z^2.5, z^−1

  Comments:  // to end of line,  /* block */.  One trailing ; is fine.
```

## Functions

```text
  sin cos tan  sinh cosh tanh  asin acos atan  asinh acosh atanh
  exp  log  sqrt  sqr  pow(a, b)  conj
  re(x)  im(x)  arg(x)  atan2(y, x)           real-valued
  abs(x)    the magnitude |x|  (everywhere, conditions included)
  norm(x)   the squared magnitude |x|² — the cheap bailout-style test:
            if norm(z) > 4 … is |z| > 2
  fold(x)   (|Re x|, |Im x|)  — the Burning Ship fold
  floor ceil round trunc fract sign    per component
  min(a, b)  max(a, b)  mod(x, p)  clamp(x, lo, hi)
  hash(x)  hash(x, y)  rand(seed)             see Random numbers

  Before #1088, -x^y meant (-x)^y and a condition abs(x) meant |x|².
  Saved equations were rewritten automatically so they look the same;
  the old files were kept beside them as *.equation-language-v2.bak.
```

## Random numbers

`hash` and `rand` give a number from 0 up to, but not including, 1. It looks random, and it is always the same for
the same arguments: every render, the live view, Compile & Load and the batch draw the same picture.

| Function | Who shares the number |
|---|---|
| `rand(seed)` | Every pixel, at one iteration. Each iteration draws a new number. The same as `hash(n, seed)`. |
| `hash(c, seed)` | Nobody: each pixel has its own number, the same at every iteration. |
| `hash(c, n)` | Nobody: each pixel draws its own number at each iteration. |
| `hash(x)`, `hash(x, y)` | Whatever has the same `x` and `y`. Both parts of a complex value count. |

- A random choice between formulas needs `rand`. All pixels then follow the same list of formulas, so the picture is
  a clean fractal. With `hash(c, n)` neighbouring pixels follow different lists, and the picture is grain.
- In the User Equation editor, Samples runs every pixel many times with other numbers and shows the average, and
  Random seed draws another set of numbers. See
  [Many runs of a random equation](../library/authoring/user-equation.md#many-runs-of-a-random-equation). A `hash`
  of constants alone stays the same.
- Use whole numbers as seeds. An argument that is not exact, such as `0.1*n`, can round differently on another
  machine, and any difference gives an unrelated number.
- `-0` counts as 0. Something that is not a number gives something that is not a number.
- `rand` and `hash` of the step number keep the exact surface normals of the live view. A hash of `z`, `c` or `prev`
  uses the estimated ones, and jumps from pixel to pixel.
- User Bulb and the Physics Lab have neither function. The Math Plane has `hash` only. The `hash` of a ColorGen
  theme is another function.

The mixing function is pcg4d by Mark Jarzynski and Marc Olano (2020).

## Statements

Longer equations can use statements; the last line is the value:

```text
    var w = fold(z);
    return w*w + c;

  if (n == 0) z = c;      seeds z on the first step
  if (cond) return a;     early value
```

Errors name the spot:  Unknown function 'sni' at line 1, col 7.
Did you mean 'sin'?  — the editor highlights it and Ctrl+. fixes it.

## See also

- [Equation Language](../../Technical/Equation-Language.md)
- [CalcGen UserGuide](../../User/CalcGen-UserGuide.md)
