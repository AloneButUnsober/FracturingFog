---
id: library/authoring/sandbox
title: Sandbox
aliases: [MathSandboxText, Sandbox]
category: library/authoring
contexts: [type.Sandbox]
related: [Help/reference/equation-grammar.md]
types: [Sandbox]
order: 2
---

# Sandbox

## Sandbox — Overview

The Sandbox is the light editor for the SAME equation language as
the User Equation editor (#937): one expression, rendered live by
the safe interpreter.  It has no CalcGen toggle and no z₀ seed or
Bail if fields — use User Equation for those.  The interpreter has
no access to files, the network or .NET, so Sandbox equations are
safe to share, import from JSON, or paste from a web page.

Open via:  Fractal Type → "Sandbox"  →  Params button
The editor re-renders shortly after each keystroke.  Errors show
in yellow below the editor.

Saved equations are persisted to:

```text
    %APPDATA%\FracturingFog\sandboxequations.json
```

When a Region is saved while Fractal Type = Sandbox, the name of
the active saved equation is recorded with the Region.  Recalling
the Region looks the source back up by name, so editing a saved
equation propagates to every Region that references it.

## The editor

Since #2493 the Sandbox editor looks and works like the [Equation Studio](user-equation.md#the-equation-studio), in a
window of its own. It has settings now, also *Bail if*; the CalcGen toggle and the z₀ seed are still only in the User
Equation editor.

- **Save** (Ctrl+S) saves over the selected equation without asking; an unsaved one asks for a name. **Save as…**
  (Ctrl+Shift+S) always asks. **Revert** goes back to the equation as it was saved or opened.
- **⋯** has Import, Export, Delete and this help. **In fractal list** shows the saved equation in the fractal list.
- **Auto-apply** renders an edit half a second after you stop typing. Off: an edit is only checked, and renders with
  **Apply** (Ctrl+Enter).
- **Problems**, below the equation, gives line and column, and Apply fix (Ctrl+.) corrects a typo. While the text has a
  problem, the render keeps the last equation that worked.
- **Language** is a short list of variables, functions and operators.
- From 1500 px wide the live render is docked between the equation and the settings. In a window under 560 px the two
  take turns.

The settings are **Escape radius** (0 = 32), **Bail if**, **Replaces the radius** and **Smoothing**. The Sandbox always
used them, but only the User Equation editor showed them. They are the same settings in both: a value set for one type
acts on the other too. They are not saved with a Sandbox equation; a saved region keeps them. Batch:
`--param UserEquationEscapeRadius=8`, `--param "UserEquationBailoutCondition=re(z) > 50"`,
`--param UserEquationBailoutReplacesModulus=true`, `--param UserEquationSmoothing=Measured`.

## Iteration Model

The runtime drives the standard escape-time loop:

```text
        z = 0
        for n in 0 … MaxIterations:
            if |z|² ≥ 1024: break
            z = <your expression>
```

Bailout (radius 32), smoothing, and color mapping mirror the
Mandelbrot path.

The smooth count follows the User Equation's [Smoothing](user-equation.md#smoothing) setting: Auto measures the
degree of an equation whose exponent changes from step to step, and keeps degree 2 for every other one. Batch:
`--param UserEquationSmoothing=Measured`.

The equation language (variables, operators, functions and statements) is described once, on the [Equation language](../../reference/equation-grammar.md) page.

## Type Rules

The parser tracks two value kinds — Real and Complex — and
promotes Real → Complex automatically whenever a binary op mixes
them.  A few consequences:

- Comparisons (< > <= >= == !=) require Real operands.  Wrap a complex value with abs(), re(), im(), or arg() to compare.
- Logical operators read any value's magnitude — 0 is false, everything else is true.
- The expression's final value is implicitly converted to Complex before being returned to the iterator.

## Reserved Names

You may not rebind:  z, c, n, iter, prev, pi, e, i, let, in, if,
then, else.

User let-bindings get their own slot — shadow-rebinding an outer
let with the same name in an inner let is allowed and follows
lexical scope.

## Save / Load

```text
  Save…    Prompts for a name; persists current source under it.
           Re-saving an existing name replaces.
  Delete   Removes the currently-selected saved equation.
  Combo    Picking a saved entry loads it into the editor and
           recompiles immediately.
```

Region recall:  the Region store records the SandboxName field
on save.  On Region select, the shell asks the SandboxEquationStore
for the entry by name and loads its source.  If the saved entry
has been deleted, the Region falls back to whatever source was
last typed.

## Examples — Drop-in Snippets

Each block below is a complete expression — paste it into the
editor and the renderer compiles + previews.  No trailing
semicolons; the expression IS the body.

```text
  --- Mandelbrot ---
  z*z + c

  --- Mandelbrot using pow ---
  pow(z, 2) + c

  --- Multibrot (cubic) ---
  z^3 + c

  --- Multibrot (degree d, baked in) ---
  z^5 + c

  --- Tricorn / Mandelbar ---
  conj(z)^2 + c

  --- Burning Ship ---
  // Build w with absolute-valued real + imaginary parts.
  let w = abs(re(z)) + abs(im(z)) * i in w*w + c

  --- Phoenix (uses the previous iterate) ---
  z*z + c + 0.56667 * prev

  --- z² + c with sine perturbation ---
  z*z + c + 0.1 * sin(z)

  --- Exponential map ---
  exp(z) + c

  --- Sine map ---
  // sin(0) = 0, so we need a non-zero seed on iteration 0.
  // Ternary swaps in c whenever n == 0.
  c * sin(n == 0 ? c : z)

  --- Cosine map ---
  c * cos(n == 0 ? c : z)

  --- Lambda / logistic map ---
  // Critical point z = 0.5 is the canonical start.
  let z0 = (n == 0 ? 0.5 : z) in c * z0 * (1 - z0)

  --- Heron iteration (Newton for √c) ---
  // Skip the c/0 singularity by seeding z = c on n == 0.
  let z0 = (n == 0 ? c : z) in 0.5 * (z0 + c / z0)

  --- Newton (z³ − 1) ---
  let z0 = (n == 0 ? c : z) in
    let z2 = z0*z0 in
      z0 - (z0*z2 - 1) / (3 * z2)

  --- Nova (z³ − 1 with c offset) ---
  let z0 = (n == 0 ? 1 : z) in
    let z2 = z0*z0 in
      z0 - (z0*z2 - 1) / (3 * z2) + c

  --- Magnet-1 (Lord Kelvin) ---
  let num = z*z + c - 1 in
    let den = 2*z + c - 2 in
      (num / den) ^ 2

  --- Time-varying twist on z² + c ---
  let k = 0.005 * n in
    (cos(k) + sin(k) * i) * z*z + c

  --- Celtic Mandelbrot ---
  // |Re(z²)| + i * Im(z²), then + c.
  let zr2 = re(z)*re(z) - im(z)*im(z) in
    let zi2 = 2 * re(z) * im(z) in
      abs(zr2) + zi2 * i + c

  --- Buffalo fractal ---
  let w = abs(re(z)) + abs(im(z)) * i in w*w - w + c

  --- Bird-of-prey (cubic Burning Ship) ---
  let w = abs(re(z)) + abs(im(z)) * i in w^3 + c

  --- Conditional kernel switch by n ---
  // Run z² + c for the first 8 iterations, then z³ + c.
  n < 8 ? z*z + c : z^3 + c

  --- Polar transform on c ---
  // Treat c in polar form, square the radius, rotate by phase.
  let r = abs(c) in
    let a = arg(c) in
      (r*r) * (cos(2*a) + sin(2*a) * i) + z*z

  --- Spiral perturbation ---
  z*z + c + 0.05 * (cos(n * 0.1) + sin(n * 0.1) * i)

  --- Mix two maps by n ---
  // Linear blend between z² + c and exp(z) + c over n.
  let t = n / 64 in
    (1 - t) * (z*z + c) + t * (exp(z) + c)

  --- Smooth "abs" via sqrt(z*conj(z)) ---
  // Just a demonstration of conj/sqrt; equivalent to abs(z).
  sqrt(z * conj(z)) + c

  --- Compare-driven branch ---
  // Diverge faster for pixels far from origin.
  abs(c) > 0.5 ? z*z + 2*c : z*z + c

  --- Squared-magnitude test (no square root) ---
  if norm(z) < 1 then z*z + c else z*z - c
```

## Performance Notes

- Pure-managed interpreter — no SIMD, no JIT-emitted IL.  The same interpreter renders User Equation; for speed and deep zoom use User Equation's CalcGen toggle.
- Each render thread allocates one environment array once (slots for z, c, n + every let-binding) and reuses it for every pixel.  No per-pixel allocation in the hot loop.
- Deep let-binding chains pay a small recursive-eval cost — flatten where you can.
- Real-only arithmetic stays in scalar mode internally and is cheaper than Complex arithmetic.  Use re()/im() projections when only a scalar is needed.

## Safety Model

The DSL parser only emits AST nodes for the operators, functions,
and identifiers documented here.  It cannot:

- Open, read, write, or enumerate files.
- Invoke methods on the .NET BCL or any user assembly.
- Allocate native memory, call P/Invoke, or use reflection.
- Spawn processes, open sockets, or talk to the GPU directly.
- Reach the file system or environment at all.

The only side effects an expression can have are:

- Returning a Complex value the iterator consumes.
- Throwing a runtime arithmetic exception (e.g. divide by 0, log of 0, sqrt of negative real), which the calculator catches per pixel and treats as "escaped".

User Equation runs the same interpreter with the same safety; only
its optional CalcGen compile generates code, from equations you
compile yourself.

## Limitations

- No high-precision (DD/QD) path — Sandbox is double only. Zoom usefully caps around ≈ 1e13.  For deep zoom use User Equation with CalcGen on.
- No perturbation theory acceleration.
- No user-defined functions yet.  Repeat sub-expressions stay expanded (or name them with let / statements).
