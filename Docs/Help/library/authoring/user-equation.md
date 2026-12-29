---
id: library/authoring/user-equation
title: User Equation
aliases: [MathUserEquationText, User Equation]
category: library/authoring
contexts: [type.UserEquation, equation.problems#the-equation-studio, equation.derived#derived-maths, equation.iteration#orbit-controls, equation.view#view-and-rendering, equation.rendering#view-and-rendering, equation.random#many-runs-of-a-random-equation, equation.newton#real-2d-newton-basins-newton-φ]
related: [Help/reference/equation-grammar.md, User/CalcGen-UserGuide.md]
types: [UserEquation]
order: 1
---

# User Equation

## User Equations — Overview

Type your own escape-time map as an equation; Fracturing Fog
iterates it per pixel:

```text
        z = z₀                           (z₀ seed; blank = 0)
        for n in 0 … MaxIterations:
            if |z| ≥ Escape r or "Bail if" is true: stop
            z = <your equation>
```

The safe interpreter renders every edit live (about two seconds
after you stop typing).  It has no access to files, the network
or .NET — equations are safe to share and import.

Open via:  Type → User Equation, then Params.

## The Equation Studio

The window that opens is the **Equation Studio** (#2492): the equation on the left, with its problems below it, and
everything that is set beside the equation on the right. From 1500 px wide the live render sits between them.

| Control | What it does |
|---|---|
| Name list | Opens one of your saved equations with its settings. |
| Examples… | The [Examples picker](#examples-picker). Save then asks for a name, so an example never replaces a saved equation. |
| Save (Ctrl+S) | Saves over the selected equation without asking. An unsaved equation asks for a name. |
| Save as… (Ctrl+Shift+S) | Always asks for a name. |
| Revert | Back to the equation as it was saved or opened, with the settings that are saved with it. |
| Morph… | A video or a picture sequence [from one equation to another](../../guide/other-windows.md#equation-morph). |
| ⋯ | Import, Delete, Paste LaTeX, Paste MathML, Tidy brackets, Compile + Save, Generate via CalcGen and the guides. |
| In fractal list | Shows the saved equation in the fractal list. |
| CalcGen | See [CalcGen toggle](#calcgen-toggle). |
| Auto-apply | On: an edit renders when you stop typing. Off: it is only checked, and a line above the equation says that the render is older than the text. |
| Apply (Ctrl+Enter) | Renders the equation now. With CalcGen on it also compiles and loads it; this is what 'Compile & Load' below stands for. |

The settings are in sections that open and close: Iteration, Random numbers (only for an equation that draws some),
View, Rendering and Newton. A closed section shows its values on one line, a changed setting has a yellow label, and
'Changed only' leaves out the others. The line below each section names the `--param` keys for a batch run.

**Problems**, below the equation, lists what is wrong with line and column. Click one to go there; Apply fix (Ctrl+.)
puts the suggestion in place. In a window under 560 px wide the equation and the settings take turns.

### Examples picker

**Examples…** lists ready-made equations in groups, and your saved equations below them. Search finds names, equations
and notes; Ctrl+F marks a favourite. A click, or ↑ and ↓, selects one and shows a small picture of it at its own view, in
the colours of the render. Nothing else changes until you use it: with **Use**, Enter or a double click.

- An example replaces the equation, *Bail if*, the escape radius and the start value, and moves the view.
- A saved equation opens with its settings, as from the name list, and keeps the view.
- **Open as Morph A** and **Open as Morph B** put it into the Equation Morph panel instead.

Pin the picker to keep it open. Lambda and Newton start at 1/2 and at the pixel: from 0 they draw nothing. Only the
interpreter knows a start value, so CalcGen stays off for them.

### Derived maths

The Derived tab below the equation shows what FF works out from it: the typeset equation, the parsed form, LaTeX and
MathML to copy, both derivatives, and whether series approximation, deep zoom and surface normals are available. With
CalcGen on it also says what CalcGen accelerates, or why it cannot compile the equation. While a text does not parse,
the last good one stays there.

## CalcGen toggle

Turn on CalcGen to compile the equation to a native calculator:

```text
  Compile & Load        compile in the background and swap it onto
                        the live render (SIMD, GPU, deep zoom)
  Compile + Save        the same, and reload it on the next launch
  Generate via CalcGen  write Calculators\Generated\{Name}Calculator.cs
```

The state line reads Not compiled → Compiling… → Compiled (or
Compile failed).  The report line says what CalcGen accelerates for
THIS equation: perturbation (deep zoom), series approximation and
DE / normals — or why it can't compile it.  Bail if is compiled in;
the z₀ seed is interpreter-only.  An edit, also of Bail if, returns
the view to the interpreter.

C#-style text (return Complex.Pow(z, 2) + c;) is still accepted and
translated; Ctrl+. converts it to the equation language.

The equation language (variables, operators, functions and statements) is described once, on the [Equation language](../../reference/equation-grammar.md) page.

## Orbit controls

```text
  Escape r   bailout radius; 0 = auto (interpreter 32, CalcGen 512)
  z₀ seed    start value, e.g. c for a Julia-style seed
  Bail if    stop early when true, e.g. abs(z - prev) < 0.0001
             (converge: Newton / Magnet / Nova)
```

The condition is tested from the first iterate on, where `z` and `prev` are both 0 unless a z₀ seed is set. In an
equation that starts at 0, write `n > 0 && abs(z - prev) < 0.0001`, or every pixel stops at once.

### View and rendering

- **Rotation** turns the picture only; the equation stays as it is. Batch: `--param UserEquationRotationDegrees=30`.
- **Colour interior** colours pixels in the set by their orbit, with an orbit-aware theme such as Orbit Trap.
  Batch: `--param UserEquationColorInterior=true`.
- **Skip Jacobian** leaves out the surface normals: about twice as fast, and flat under a 3D theme. A saved region
  and the batch command keep it since #2492: `--param UserEquationSkipJacobian=true`.

### Smoothing

The smooth count is what colours the space between two iterations; the surface normals of 3D themes follow it.
The usual formula assumes that each step squares `z`. On an equation that grows faster or slower than that, the
bands meet with a jump.

| Smoothing | What it does |
|---|---|
| Auto (default) | Measured degree for an equation whose exponent changes from step to step, such as `cos(3*z + 1)^(2*n) + c`. Degree 2 for every other equation. |
| Degree 2 | The usual formula. |
| Measured degree | Takes the growth from the last two values of the orbit itself, so the count and the normals join from band to band, at any Escape r. |

- Choose Measured degree for maps such as `sin(z) + c`, `exp(z) + c` or `z^5 + c` when you see rings that do not
  meet. It moves the colours, so Auto leaves these equations as they were.
- A picture saved earlier with a changing exponent is now drawn with the measured degree. Degree 2 brings its
  colours back.
- A jump that stays is in the picture itself: the last value inside the radius would not have left at the next
  step either.
- With 'Bailout replaces modulus' the radius plays no part, and the count is always the degree 2 one.
- In a deep zoom only the last value of an orbit is known. A polynomial then uses its own degree; other compiled
  equations use degree 2.
- Batch: `--param UserEquationSmoothing=Measured` (or `Quadratic`). The setting also applies to the Sandbox type.

A step may be too large for a number, as `cos(3*z + 1)^40` soon is. FF then works that step out again from its
logarithm, so the pixel keeps its size, direction and normal.

The measured degree is David Makin's method (Fractal Forums, 2010); the smooth count itself is Linas Vepstas'.

### Chaos early-out

For Newton and Nova style equations with a Bail if that tests for convergence. When it is on, a pixel that
has not converged stops once its orbit's multiplier, the product of |f′(z)| along the orbit, passes 10 to the
Threshold (default 200). It is coloured as in set.

- It helps where orbits are chaotic and Iterations is high: about three times faster on a map whose orbits
  never settle, at 8,000 iterations. Elsewhere it costs time, up to twice as much, so it is off by default.
- It can stop a pixel that would have converged after a long chaotic stretch.
- It is not used on escape-time equations such as `z*z + c`, or without a Bail if. The line under the switch
  says why. Frames are then unchanged.
- Batch: `--param ChaosEarlyOut=true` and `--param ChaosEarlyOutLog10=200`.

The idea is pauldelbrot's (fractalforums.org).

## Real 2D Newton basins (Newton Φ)

Fill 'Newton Φ' with a real potential Φ(x, y) and the User Equation
stops being an escape-time map. The equation box is then ignored.
Each pixel (x across, y up) runs multivariate Newton-Raphson on
∇Φ = 0:

```text
  (x, y) ← (x, y) − H⁻¹ ∇Φ        H = the Hessian of Φ
```

FF works out ∇Φ and H symbolically from what you type. You never
write a derivative.
Very large formulas are refused with the reason in the status
bar: more than 1000 levels of nesting (group long sums in
parentheses, or name parts with let) or more than 20000 distinct
operations once repeated parts are merged. Repeated parts are
computed once per step, so naming them with let is free.
A start converges when a step is shorter than 1e-12. It is
coloured by the root it ends within 1e-6 of. Starts that
never converge take the interior colour. Iterations cap the Newton
steps. Newton and billiard themes colour the roots themselves. Any
other theme uses the Okabe-Ito root colours, darkened by the steps
taken. This is the same colouring as the Three-Body Lagrange view.

```text
  Roots   'x, y; x, y; ...', in colour order. Listed roots keep
          their colours while you pan. Leave it blank and FF finds
          the roots from a coarse 48 x 27 pass over the frame,
          sorted by x then y. Those colours can change as the frame
          moves.

The language is the real one used by User Potential: x, y,
numbers, + - * / ^, sqrt, exp, log, sin, cos, tan, the hyperbolic
and inverse functions, pow, abs, min, max and 'let a = ... in ...'.
Double precision only. Both fields reach the batch as --param
UserEquationPotential=... and --param UserEquationNewtonRoots=....
```

The preset 'User Equation - Lagrange Basins (Newton on a
potential)' rebuilds 'Three-Body - Lagrange Basins'. Its Φ is the
equal-mass rotating-frame potential, and its roots are L1-L5 in
Three-Body order. Two simpler fields to try:

```text
  (x^2 - 1)^2 + y^2               two minima and a saddle
  x^3 - 3*x*y^2 - 0.5*x           a monkey-saddle family
```

Six presets, 'User Equation - Manev Copenhagen, 5 / 7 / 9 / 11 / 13 Points' and '9 Points on the Axes' (#2284), add
a Manev-type term eps/r² to the pull of each of two equal masses, after Suraj, Zotos, Kaur, Aggarwal and Mittal 2018
([source](../../../Resources-Bibliography.md#suraj-2018)):

```text
  (1/r1 + eps/r1^2 + 1/r2 + eps/r2^2)/(2 + 4*eps) + 0.5*(x^2 + y^2)

  eps                      points     eps                      points
  0 and up                   5        -0.23334 .. -0.457853      9
  -0.173395 .. 0            13        -0.457853 .. -0.46671     13
  -0.19526 .. -0.173395     11        -0.46671 .. -0.5           9
  -0.23334 .. -0.19526       7        -0.5 and below            not defined
```

The number of points follows from eps; there is no setting for it. To try another value, change eps in Newton Φ and
clear Roots. The Manev term is a model, an approximate correction to Newton's gravity, not established physics. The
colours are basins of Newton's method: they show which point the solver ends on, not where a body would fly.

The status bar shows the number of equilibria. With a root list it says how many of them the view reaches, and it
warns when starts end on points the list does not have, for example after you changed a constant. From the eighth root
on, the root colours are paler versions of the first seven.

In Relief 3D, set **Height from** to **Physical** (#2282) and the ground is your Φ(x, y). The
roots are the places where it is level: hilltops, well bottoms and passes. **Time** makes the
ground the Newton iterations. **Upside down** turns wells into hills. More: [Relief 3D guide, Physical height](../../../User/Relief3D-Guide.md#physical-height-2282).

## Examples — Drop-in Snippets

Each block below is a complete equation — paste it into the editor.

```text
  --- Mandelbrot ---
  z*z + c

  --- Julia (constant baked; set z₀ seed = c) ---
  z*z + (-0.7 + 0.27015*i)

  --- Burning Ship ---
  fold(z)^2 + c

  --- Tricorn / Mandelbar ---
  conj(z)^2 + c

  --- Multibrot (any power) ---
  z^5 + c

  --- Phoenix (uses the previous iterate) ---
  z*z + c + 0.56667*prev

  --- Newton (z³ − 1; set z₀ seed = c) ---
  z - (z^3 - 1) / (3*z^2)

  --- Nova (z³ − 1 with c offset; set z₀ seed = 1) ---
  z - (z^3 - 1) / (3*z^2) + c

  --- Magnet-1 (Lord Kelvin) ---
  ((z*z + c - 1) / (2*z + c - 2))^2

  --- Exponential map ---
  exp(z) + c

  --- Sine map (Devaney; set z₀ seed = c) ---
  c * sin(z)

  --- Lambda map (set z₀ seed = 0.5) ---
  c * z * (1 - z)

  --- Celtic Mandelbrot ---
  abs(re(z*z)) + im(z*z)*i + c

  --- Buffalo ---
  let w = fold(z) in w*w - w + c

  --- Branch on the iterate ---
  if norm(z) < 1 then z*z + c else z*z - c

  --- Time-varying twist ---
  var k = 0.005 * n;
  (cos(k) + sin(k)*i) * z*z + c

  --- Heron step (set z₀ seed = c) ---
  0.5 * (z + c / z)
```

### Random iteration

Draw one of two formulas at each iteration. The draw is shared by all pixels, so the picture is a fractal and not
noise. The number in `rand` is the seed: change it to draw another list of formulas, and another picture.

```text
  --- Random iteration of z^-2 + c and z^6 + c (coin toss) ---
  let r = rand(7) in r < 0.5 ? z^-2 + c : z^6 + c

  --- Mandelbrot and cubic Mandelbrot, mixed 50 : 50 ---
  rand(3) < 0.5 ? z^2 + c : z^3 + c

  --- Mostly Mandelbrot, sometimes Tricorn (30 %) ---
  rand(2) < 0.3 ? conj(z)^2 + c : z^2 + c

  --- A random scale at each step ---
  z^2 * (0.7 + 0.6*rand(1)) + c
```

- For a third formula, test the same number again: `r < 0.3 ? A : r < 0.6 ? B : C`.
- Replace `rand(7)` by `hash(c, n)` to let every pixel toss its own coin. The result is grain, until
  [Samples](#many-runs-of-a-random-equation) averages it.
- More iterations use more of the list. A pixel that escapes after five iterations has seen five draws.
- Such an equation takes the direct route when it is compiled, at every depth: the deep zoom shortcuts need a
  formula that stays the same.

[Random numbers](../../reference/equation-grammar.md#random-numbers) describes both functions. Random iteration of
rational maps is studied by Fornæss and Sibony.

### Many runs of a random equation

An equation with `hash` or `rand` brings a row with three more settings: Random seed, Samples and Colour by.

Samples is the number of times each pixel is run, each time with other random numbers. The picture then shows what
the runs of a pixel did together, and grain becomes a smooth map. Try it on a rule that draws for every pixel:

```text
  --- A push of random size at every step ---
  z^2 + c + 0.5*(hash(c, n) - 0.5)
```

With Samples at 1 this is grain. At 64 or more it shows how likely each point is to escape.

| Colour by | What a pixel shows |
|---|---|
| Escape fraction (default) | How many of its runs escaped, from 0 to 100 percent. The theme sees the percentage as an iteration count out of 100. |
| Mean smooth count | How fast it escaped: the average over the runs that did. |
| Spread of the count | How much that differed from run to run: the standard deviation. |

- A pixel none of whose runs escaped is in the set. A run that meets the Bail if counts as one that escaped.
- The error of the escape fraction halves when Samples goes up four times: typically up to 6 percentage points at 64
  runs, 3 at 256.
- The time grows with Samples. Compile & Load is faster. While the view moves, 8 runs are drawn; the rest
  follow when it stops.
- Samples goes from 1 (off, the default) to 4096. It changes nothing in an equation without random numbers, or
  whose only `hash` reads constants.
- `rand` works as well: every run then has its own list of formulas, shared by all pixels. The picture is the
  average of that many fractals.
- Relief height and the surface normals of 3D themes follow the mean smooth count. Normals flatten where the
  runs differ too much to tell the slope. Themes that colour by the orbit itself have no single orbit to show.
- With a theme that repeats its colours, 0 and 100 percent can look alike. A theme that runs once from dark to
  light reads best.

Random seed draws another set of numbers for every `hash` and `rand`, without changing the equation, also at one
sample. 0 gives the numbers as the text has them.

Batch: `--param UserEquationSamples=64`, `--param UserEquationRunColour=Spread` (or `Fraction`, `MeanSmooth`) and
`--param UserEquationRandomSeed=3`. All three are saved with the equation and with a region.

Averaging many random orbits into one picture is an old idea: Scott Draves' flames and Melinda Green's Buddhabrot
do it over the plane. Here it is done over the runs of one pixel.

## Save / Load

```text
  Save…    Name + persist.  The CalcGen toggle, Escape r, z₀ seed,
           Bail if and Colour interior are saved with it.
  Import…  Add equations from a JSON file (one or many).
  Delete   Remove the selected saved equation.
  Combo    Pick a saved equation to load it (and its settings).

Saved equations live in %APPDATA%\FracturingFog\userequations.json.
Regions refer to them by name, so editing one updates every region.
```

## Limitations

- The interpreter takes most equations past 1e13 by itself. A z₀ seed, a Bail if or an orbit-aware theme keeps it in double precision, useful to about 1e13. Turn on CalcGen and Compile & Load for a faster deep zoom.
- CalcGen ignores the z₀ seed.
- With a Bail if, a compiled equation iterates every pixel at every depth: the condition has to be tested on each iterate, so perturbation, series approximation and solid regions are off. Deep views are slower, not wrong.
- Compile + Save keeps the Bail if beside the calculator, in `{Name}Calculator.bail.txt`.
- A compiled equation uses the view's adaptive anti-aliasing and interior alpha settings, like the interpreter.
- An equation whose value is real on some pixels and complex on others can't be compiled; wrap it in re(), im(), abs() or norm().

## See also

- [CalcGen UserGuide](../../../User/CalcGen-UserGuide.md)

How fractal the Newton basins are, as figures or as a picture: *Basin boundaries* below the potential ([Basin boundaries, entropy and dimension](../../guide/basin-measures.md)).
