---
id: library/authoring/user-bulb-3d
title: User Bulb 3D
aliases: [MathUserBulbText, User Bulb 3D]
category: library/authoring
contexts: [type.UserBulb]
related: [Help/reference/equation-grammar.md, User/UserBulb-Guide.md]
types: [UserBulb]
order: 3
---

# User Bulb 3D

## User Bulb (3D) — Overview

The User Bulb engine is the 3D analogue of User Equation.  You
write ONE STEP of the iteration — the next z — in the bulb
language (the equation language with 3D values, see below).  A
safe interpreter runs it (no file, network or .NET access), and
renders the resulting escape-time set as a real 3D surface
using Mandelbulb-style raymarching with an analytic distance
estimator (for recognized closed-form maps) or a numerical
Jacobian distance estimator (for arbitrary maps).

Where User Equation produces flat 2D images of complex maps, User
Bulb produces shaded 3D bulbs, foam, sponges, and shells in
genuine three-space — lit by up to three directional lights,
shaded by surface normals, drawn from any camera angle, optionally
animated by a global time parameter t, and exportable to OBJ
mesh files for printing or external 3D editors.

```text
Open via:  Fractal Type → "User Bulb (3D)"
           Floating Menu → gear icon (when User Bulb is active)
```

The dialog is modeless and re-compiles shortly after the last
keystroke.  Errors show in yellow below the editor, with the bad
name selected; when the message suggests a fix, Apply fix
(Ctrl+.) applies it — in the source box or in a chain step.  Camera,
lighting, iteration count, epsilon, bailout, Jacobian h, params,
animation, color driver, lighting weights, and all view knobs
update without recompiling — only changes to the source body,
algebra mode, chain steps, or param names trigger a fresh compile.

## Dialog Layout (two columns)

```text
Left column (top → bottom):
  Hint line + Saved row (combo + Save / Delete / Import / Export
    / Promote-to-fractal-list)
  Editor (the step equation)
  Error line + Apply fix (Ctrl+.)
  Camera        Distance, Theta°, Phi°, Light θ°/φ°, Reset cam
  Render        Iterations, Bailout, Max steps, Epsilon, Jac h,
                Cull r, DE mode, Backend, Algebra, Slice W
  Params        Named scalar sliders (Add / Remove)
  Animation     ▶/■ Play, Speed, t
  Julia mode    Enable + c.X/c.Y/c.Z/c.W

Right column (top → bottom):
  Color driver  Combo + trap XYZ + iter axis
  Lighting      L1 / L2 / L3 intensity, AO samples, fog density
  View          FOV°, Clip+Y, Supersample (1x/2x/4x)
  Chain         Named-output step list (+ Step / X)
  Export        Export mesh (OBJ)…
```

## How 3D Escape-Time Works

The 2D Mandelbrot maps each pixel to a complex c, runs
zₙ₊₁ = zₙ² + c starting from z₀ = 0, and asks "does |z| stay
bounded?"  Plot escape time → fractal.

3D escape-time generalises by replacing the complex value with a
3D vector v ∈ ℝ³.  Each point p in 3-space becomes c.  We iterate
some user-defined map vₙ₊₁ = f(vₙ, c, n) and again ask "does
|v| stay bounded?"  The SET of c-points that stay bounded is now
a 3D solid, not a 2D plane.

Rendering this solid as an image requires raymarching:

```text
  1. The CAMERA sits on a sphere around the origin (controlled
     by Distance, Theta, Phi).  Each pixel emits a RAY.
  2. A bounding-sphere clip skips rays that miss the cull radius.
  3. A cone-march tile prepass estimates a per-tile entry t-hint
     so per-pixel marches can start past empty space.
  4. The ray marches forward one "safe step" at a time.  Step
     length = DISTANCE ESTIMATE (DE) at the current point — a
     lower bound on how far we can move without hitting surface.
  5. When DE < ε, declare a HIT and record the surface position.
  6. SHADE the hit: surface normal (forward-difference of DE),
     three directional lights (L1/L2/L3 intensities), optional
     screen-space AO, optional fog mix to sky color.
  7. COLOR the pixel through the active IColorMap, modulated by
     the active Color Driver (StepDepth / OrbitTrap / etc.).
```

The user only writes f.  Everything else — raymarching, DE,
normals, lighting, color, AO, fog, supersampling — is handled
by the engine.

The equation language (variables, operators, functions and statements) is described once, on the [Equation language](../../reference/equation-grammar.md) page.

## The 3D language (what differs from 2D)

Values are real numbers, 3-vectors (Vec3 mode) or quaternions
(Quat mode).  z and c have the mode's type; n, t and params are
real.

```text
  Variables     z  c  n  t  pi  e,  plus one real per Params row
                (by name), and each earlier chain step's output
                name.  No prev / iter, no i (no complex numbers).
  Components    v.x  v.y  v.z   (and q.w in Quat mode)
  Build         vec(x, y, z)          qvec(x, y, z, w)

  Arithmetic    vec ± vec componentwise; vec * vec componentwise
                (Hadamard); vec * real, vec / real broadcast.
                In Quat mode q * q is the Hamilton product.
  Power  ^      vec ^ real is the TRIPLEX (Mandelbulb) power —
                z^8 + c is the canonical bulb.  quat ^ real is the
                quaternion power.  -z^2 means -(z^2).

  abs(v)        COMPONENTWISE on vectors and quaternions — the fold
                idiom (let v = abs(z) in …).  |x| on reals.
  length(v)     the magnitude |v|
  norm(v)       the squared length dot(v, v) (x² on reals)

  Vector        dot(a, b)  cross(a, b)  normalize(v)
                triplex(v, p)          triplex power (same as ^)
                rot(v, axis, angle)    Rodrigues rotation
                boxfold(v, limit)      Mandelbox box fold
                spherefold(v, rmin, rmax)   Mandelbox sphere fold
                absx(v) absy(v) absz(v)     one-axis folds
                mod(v, period)         tile space per axis
  Scalar        smin(a, b, k)  min  max  clamp  floor  sign  pow
  Elementwise   sin cos tan sinh cosh tanh exp log sqrt
                (on reals and vectors; not on quaternions)
  Quaternion    qmul qpow qconj qinv  qexp qlog qsqrt
                qsin qcos qtan qsinh qcosh qtanh
                qasin qacos qatan qasinh qacosh qatanh
                qcsc qsec qcot qcsch qsech qcoth
```

Also elementwise on reals and vectors: `asin acos atan`. `atan2(y, x)` is the
angle of the point (x, y), from -pi to pi (#2231).

## Algebra Mode (Vec3 vs Quat)

```text
  Vec3 (3D)    Default.  z and c are Vec3 (3 components).
               Slice W ignored.  Fastest.

  Quat (4D)    z and c are Quat (4 components).  c.W comes from
               the Slice W slider, NOT from the pixel.
               Julia mode's c.W field becomes active.
               Each algebra change triggers a recompile.
```

## Iteration Loop

The engine ALWAYS starts the orbit at z = Zero (Vec3 or Quat).
At each sample point P (a position in 3-space along the camera
ray):

```text
        c = (P.x, P.y, P.z)     // Vec3 mode
        c = (P.x, P.y, P.z, W)  // Quat mode (W = Slice W slider)
        z = Zero
        for n in 0 … Iterations:
            if |z| > Bailout: break
            z = Step(z, c, n, p)

In Julia mode, `c` is replaced with the fixed user-supplied
JuliaC for every iteration.  z is still seeded to Zero.
```

## Distance Estimation — DE mode

Four DE modes, chosen from the "DE mode" combo:

```text
  Auto       Engine attempts to detect a closed-form "power-N
             triplex" pattern in your source.  If matched, uses
             the fast Hubbard-Douady single-trajectory analytic
             DE.  Otherwise falls back to Numerical.  Default.

  Analytic   Forces Hubbard-Douady analytic DE:
                 DE(p) = 0.5 · ln(|z|) · |z| / dr
             where dr is updated analytically as
                 dr = p · r^(p−1) · dr + 1.
             ~4× faster than Numerical but only valid for triplex
             power maps.  Using it on the wrong map gives WRONG
             surfaces.  Pick this for vanilla Mandelbulb /
             z^N + c equations.

  Numerical  Always use the numerical Jacobian DE.  Four trajectories
             run in lockstep:
                 z_base   c
                 z_px     c + h·êx
                 z_py     c + h·êy
                 z_pz     c + h·êz
             dr = max(|z_px−z_base|, |z_py−z_base|, |z_pz−z_base|) / h.
             Works for ANY map; ~4× slower than Analytic.

  Non-       For maps whose orbit NEVER escapes — pseudo-Kleinian
  escaping   / lattice / double-periodic maps such as the Amoser
             complex-sine.  See the dedicated section below.  The
             escape-time estimators (Auto/Analytic/Numerical) all
             assume the orbit eventually leaves the bailout sphere;
             a non-escaping orbit sits inside it forever, so those
             modes read a nonsense DE and the surface is unreachable
             by tuning.  This mode swaps the escape test for a
             stability clamp and a running-derivative bound.
```

The "Jac h" slider sets the finite-difference perturbation:
1e-4 default.  Too small → cancellation noise; too large →
soft-edged surface.  (Non-escaping mode does not use Jac h when a
DE body is supplied; it uses your analytic dr instead.)

### Exact distance for quaternion polynomials

In **Quat** mode, **Analytic** is not limited to one pattern. When the equation (or the whole chain) is a polynomial in `z` and `c`, FF differentiates it and carries the exact derivative along with the orbit. The surface comes out smooth where the numerical distance leaves rings and grain, and it draws about two to nine times faster on the CPU. The mesh export and the GPU use the same distance.

- **What counts as a polynomial:** `+`, `-`, `*`, division by a number, whole powers from 0 to 32, `qmul`, `qconj`, `qpow`, `pow`, `qvec`, `norm`, the components (`z.x`), `vec(…)` as one summand, `let`, and your own sliders and `t`. For example `z^3 - 0.5*z + c`, `qmul(qmul(z, qvec(0.6, 0, 0, 0.8)), z) + c` or `qconj(z)^2 + c`.
- **What does not:** conditions, the iteration number `n`, `abs`, `qinv`, `qsin` and the other transcendental functions, and a power that a slider sets. These keep the Numerical distance, also with **Analytic** selected.
- **The estimate also has to hold.** It needs every point past the bailout to leave, with the same power of `|z|` in every direction. FF measures that with the current sliders. If it does not hold, for example with a bailout of 2 and points further out than 2, the picture uses the Numerical distance. Raise **Bailout** to 8 if that happens.
- The **DE detect** badge says *Exact with DE mode Analytic* and names the degree when all of this is true. **Auto** still takes the Numerical distance for these equations.

A bulb that was saved with **Quat** and **Analytic** and such an equation looks smoother now than when it was saved. Pick **Numerical** to get the old picture back.

*Sources: carrying one derivative per axis along with the orbit is forward automatic differentiation, described for distance-estimated 3D fractals by Mikael Hvidtfeldt Christensen (Syntopia), [Distance Estimated 3D Fractals (VII): Dual Numbers](http://blog.hvidtfeldts.net/index.php/2011/12/distance-estimated-3d-fractals-vii-dual-numbers/), 2011. The estimate itself is Douady and Hubbard's, and for quaternions Hart, Sandin and Kauffman's (1989).*

## Non-Escaping DE — maps that never escape

```text
Some of the most interesting 3D maps are NOT escape-time. Their
orbit is trapped forever inside a bounded slab (pseudo-Kleinian,
lattice, Kleinian-limit, the Amoser complex-sine
    z = ( sin(z.x)·cosh(z.y),
          cos(z.x)·cos(z.z)·sinh(z.y),
          sin(z.z)·cosh(z.y) ) + c ).
Because |z| never crosses the bailout, the escape-time DE modes
produce a blank or garbage surface no matter how you tune
Iterations / Bailout / Max steps / Epsilon.
```

Non-escaping DE replaces the escape test with a STABILITY CLAMP and
accumulates a distance bound from the running derivative dr:

```text
    de = ∞
    dr = 1
    for n in 0 … Iterations:
        z  = Step(z, c, n, p)           // your step map
        dr = DrBody(z, c, n, dr, …)     // your dr recurrence (or auto)
        de = min(de, 1 / dr)            // tightest bound so far
        if |z.axis| > StabilityLimit:   // clamp, not escape
            break
    return DEMultiplier · de

  Settings (visible only when DE mode = Non-escaping):

    DEMultiplier      Pure gain on the final distance.  0.5 is the
                      usual starting point (matches the reference
                      Fragmentarium renders).  Lower = the raymarch
                      takes smaller steps → crisper but slower; too
                      high → the surface is over-stepped and holes
                      appear.  Range ~0.1 … 2.0.

    Stability axis    Which component (x / y / z) the clamp watches.
                      Pick the axis the map grows along — for the
                      Amoser map that is y (the cosh / sinh axis).

    Stability limit   The clamp threshold on that axis.  When the
                      component exceeds it the inner loop stops for
                      that ray.  ~8 for the Amoser map.  Larger =
                      more interior detail but slower and noisier;
                      smaller = smoother but eats fine structure.
```

## Non-Escaping DE — the DE body editor

The "DE body" editor (shown in Non-escaping mode) lets you write
the running-derivative recurrence yourself, in the same safe DSL as
the step.  You write ONE scalar expression that returns the NEXT dr.
The engine owns the rest: it computes de = min(de, 1/dr) each
iteration and multiplies the result by DEMultiplier.  You never
write the min or the multiplier — only the dr growth.

The DE body box follows the source box's code view (colouring,
completion with dr / de, Shift+Alt+F to format). A DE-body error is
reported on the status line only; it is not underlined in the box.

```text
  In scope inside the DE body:
    z          the PRE-step position this iteration (Vec3)
    c          the constant / Julia c (Vec3)
    n          iteration index (scalar)
    t          animation time (scalar)
    <params>   every named param from the Params bank
    dr         the PREVIOUS iteration's dr (scalar)
    de         the PREVIOUS iteration's de (scalar)

  Rules of thumb:
    • The body is SCALAR — return a number, not a vec.
    • The classic shape is  dr = stretch · dr + offset  where
      "stretch" is the local magnitude of the map's derivative and
      "offset" is usually 1 (the seed ray's own length).
    • If the body fails to parse it does NOT break your step: the
      engine falls back to a two-trajectory numerical tangent and
      surfaces the error text, so the render still appears.

  Example 1 — constant growth (teaching example):
      dr*2
    Doubles dr every iteration regardless of z.  With N iterations
    de = 1/2^N.  Useless as a real fractal, handy to see the
    mechanism: bigger dr → smaller de → tighter surface.

  Example 2 — Amoser complex-sine stretch (the shipped preset):
      let ez = exp(z.z) in
      let s  = max(StretchMax, StretchScale*sqrt(0.5*(ez*ez + 1/(ez*ez)))) in
      drScale*s*dr + drOffset
    The map's dominant stretch is the cosh growth along the
    sinh/cosh axis; sqrt(0.5·(e^2z + e^-2z)) = sqrt(cosh(2·z.z)) is
    that magnitude.  StretchMax floors it so the bound never
    collapses to zero; StretchScale trims it; drScale / drOffset are
    the classic "stretch · dr + offset" gain and seed.  Params:
    StretchScale 0.81, StretchMax 1.04, drScale 1.0, drOffset 1.0.

  Example 3 — length-based stretch (generic non-escaping starter):
      max(1.0, length(z)) * dr + 1.0
    A crude but often-usable bound for an unknown non-escaping map:
    grow dr by how far the point has travelled, floored at 1 so it
    is monotone.  Tune the floor and add a scale param once you can
    see the surface.

  Example 4 — folded / periodic map with a per-axis stretch:
      let g = max(abs(cos(z.x)), abs(cosh(z.y))) in
      Scale*g*dr + 1.0
    When the step is a product of trig / hyperbolic factors, the
    stretch is the largest per-factor magnitude.  Expose Scale as a
    param so you can dial the bound tightness live.

  Leaving the DE body BLANK is valid: Non-escaping mode then uses an
  automatic two-trajectory numerical tangent for dr.  It works for
  any non-escaping map but is softer and ~2× the cost of a good
  analytic body — write the body once you know the map's stretch.

  One-click: the "Amoser complex-sine (non-escaping DE)" saved
  preset wires the step, the Example-2 dr body, the four params, and
  the Non-escaping settings together.  Load it, then edit from there.
```

### The `offset` variable

`offset` is 1 when c is the point being drawn and 0 in Julia mode, where c is
fixed and adds nothing to the derivative. Write the DE body as
`stretch*dr + offset` and it is right in both modes. If your bulb already has
a parameter called `offset`, that parameter is used instead.

### The distance body — what is measured at every step

Under the DE body there is a second box, **Distance body**. It returns this
step's distance; the engine keeps the smallest one over the orbit and
multiplies it by the DE multiplier. Leave it empty and the distance is
`1/dr`, as described above.

```text
  In scope inside the distance body:
    z          the position AFTER this step (Vec3)
    zPre       the position BEFORE this step (Vec3)
    dr         the running derivative, already updated for this step
    de         the smallest distance so far (starts at 1e20)
    offset     1, or 0 in Julia mode
    c, n, t and every named param, as in the DE body
```

Return a number, not a vec. A body that does not parse is reported on the
status line and left out; the picture then uses `1/dr`.

The **Shell** button writes the most useful body and adds its parameter:

```bulb
abs(length(z) - ShellRadius) / dr
```

It measures how far the orbit is from a sphere of radius `ShellRadius`, so
the surface is a copy of that shell wherever the map folds it. With
`ShellRadius` at 0 it is the distance to the origin.

### Distance at the end

Tick **Distance at the end** (next to the distance body) and the distance body
is worked out once, after the last step, instead of at every step (#2231). `z`,
`zPre`, `dr` and `n` are those of the last step, also when **|z| max** ended the
orbit early. This is how escape-time and kaleidoscopic IFS distances are
written, for example a power bulb's:

```bulb
0.5 * log(length(z)) * length(z) / dr
```

Leave it off for a shell or any other distance of which the smallest over the
orbit counts.

### Stopping the orbit

Two settings on the Quality tab can stop an orbit early:

- **Clamp** looks at one component before each step. It is there to keep
  growing functions such as `cosh` from overflowing. A limit of 0 turns it off.
- **|z| max** looks at the length of z after each step, once the step's
  distance has been taken. 0 turns it off.

### Example — Amazing Octahedron

The saved bulb **Amazing Octahedron (running shell DE)** puts all of this
together: a sphere inversion, a box fold, a scale and `+ c`, measured with
the shell body. The map and its distance rule are Pupukuusikko's
(fractalforums.org, topic 5705, December 2026), a variant of Tom Lowe's
Amazing Box. Try **Fold**, **Scale** and **ShellRadius** first, or turn on
Julia mode. This estimator runs on the CPU only.

The built-in type [Amazing Octahedron](../3d-4d/amazing-octahedron.md) draws the
same map without an equation, faster and also on the GPU.

Camera note: the User Bulb camera hard-codes world-up +Y, so the
reference Fragmentarium framing (Up = (0,0,1)) is not literally
reproducible; the preset sets a sensible default distance instead.

## Getting a crisp render AND a detailed mesh export

The DE quality drives BOTH the on-screen render and the exported
mesh.  The numerical Jacobian DE is smooth enough to raymarch but
is an APPROXIMATION — it reads as "rough", mottled, or shows faint
interference rings on screen, and marching-cubes export turns that
into a soft blob.  The analytic DE is exact and gives a crisp
surface + a faithful mesh.  To get the best result:

```text
  1. DE mode → Analytic (or Auto).  For recognised power maps
     (z^N + c, triplex(z, N) + c, the explicit square triplex,
     and the quaternion square z*z + c / qmul(z, z) + c in
     Quat mode) this uses the exact running-derivative DE.  Numerical
     mode always meshes softer — use it only for maps with no
     closed form.

  2. Quaternion fractals → Axis Mode = Quat + Julia mode on.  The
     "Quaternion Julia" saved preset now sets these for you.  A
     quaternion square (z*z + c) in Quat mode meshes as cleanly as
     the built-in Quaternion Julia fractal type.

  3. KIFS folds (Menger, Sierpinski, Mandelbox, kaleidoscopic) →
     set KIFS Scale to the fold's per-iteration scale (3 for Menger,
     2 for Sierpinski / Mandelbox).  Inserting a fold primitive or
     loading a fold hybrid now sets this automatically.  Without it
     the numerical DE cannot cross the fold discontinuities and the
     export produces ZERO triangles.

  4. Raise Iterations for geometry.  The render default (8) is low;
     native quaternion types use 11–14.  For export try 14–16.

  5. Export knobs (by the Export button): Grid = marching-cubes
     resolution (96 = native parity, 128 for fine detail, cost ~N³);
     Range = object-space half-extent, must ENCLOSE the fractal (too
     small clips it; a 0-triangle export usually means Range is off
     or a fold needs KIFS Scale).  Grid + Range + the panel's
     Iterations / Jac h all persist with a saved bulb.

  Reality check: User Bulb is a general interpreter — for an
  ARBITRARY novel equation it can only estimate the DE numerically,
  so its mesh is inherently softer than a hand-written analytic
  calculator.  For a faithful mesh of a KNOWN fractal (Quaternion
  Julia / Mandelbrot, Mandelbulb, Mandelbox, KIFS) prefer that
  concrete Fractal Type, whose exact DE meshes at full detail.
```

## Backend (CPU vs GPU)

```text
  CPU                   The interpreter (compiled to an expression
                        tree) via Parallel.For over rows.  Always
                        available; correct for every map.

  GPU (experimental)    ILGPU kernel.  z^N + c uses a pre-baked
                        triplex kernel; other equations are emitted
                        and compiled for the GPU (a product or
                        quotient mixing a vector and a quaternion,
                        and Vec3 Julia / numerical-DE renders, stay
                        on the CPU, silently).  5–20×
                        faster on stock z^N + c renders.
```

## Cull Radius

Each ray is clipped against a sphere of radius "Cull r" centered
at origin BEFORE marching.  Rays that miss the sphere render the
sky color directly — zero march cost.

- Default 2.0 fits the canonical Mandelbulb.
- Mandelbox / large folds need 4–8.
- Aggressive cull (1.5) speeds exploration of small bulbs.

## Camera, Lighting, Render Knobs

```text
  Camera (sphere around origin):
    Distance      orbit radius.  Smaller = closer.
    Theta°        azimuth (around Y).
    Phi°          elevation (1..179°).  90° = equator.
    Reset cam     Restore the canonical default view.

  Lighting (KEY direction):
    Light θ°, φ°  Direction of the primary light L1.

  Render:
    Iterations    DE inner-loop count.  4–12 sane range.
    Max steps     Raymarch step cap.  64–192 typical.
    Bailout       |z| escape threshold.  2.0–4.0 standard.
    Epsilon       Surface hit threshold.  0.0005–0.005.
    Jac h         Numerical-DE perturbation.  1e-4 default.
    Cull r        Bounding-sphere radius.

  Pan / Zoom (top-level toolbar):
    CenterX/Y     Screen-space pan in NDC units (drag canvas).
    Zoom          Scales Distance / Zoom → cam moves in/out.

Mouse:
    Mouse wheel             Zoom (smaller/larger Distance).
    Left-click drag         Pan in screen space.
    Right-click drag X      Orbit Theta (spin horizontally).
    Right-click drag Y      Orbit Phi.  Y is INVERTED in
                            User Bulb so drag-down → camera tips
                            UP, matching standard 3D editors.
    Middle-drag             Marquee zoom.  Hold the middle button
                            and drag a box, release to zoom into
                            it — the same outline-to-zoom as the
                            2D right-drag, on a different button so
                            right-drag stays camera orbit.  Esc
                            cancels before release.
```

## Params Bank (named scalar sliders)

Add arbitrary scalar params from the dialog's "Params" panel.
Each row gives Name, Value, Min, Max, and an X (remove) button.

In source code, reference a param BY NAME — the wrapper exposes
each as a real variable with its name:

```text
  Params:  k = 2.0, twist = 0.3, freq = 4.0

  Source:
    z^k + c + sin(z * freq) * twist
```

Changing a param VALUE re-renders only (no recompile).  Changing
a param NAME, adding, or removing one triggers a recompile.

## Animation (global t)

```text
The Animation bar plays a continuously increasing clock t (units
of seconds × Speed).  The "t" numeric directly drives a global
double named `t` available in your source.  Use it to morph or
spin maps:

    z^(4 + 2*sin(t)) + c
```

▶ starts the timer (~30 Hz updates).  ■ pauses.  Speed slider
multiplies the per-tick delta.  Setting t manually fires a render.

## Julia Mode

```text
Tick "Enable (fix c)" in the Julia group to swap the per-pixel
`c` with a single user-supplied constant for EVERY iteration.

  c.X / c.Y / c.Z   Vec3 mode: the constant in 3-space.
  c.W               Quat mode: 4th component of the constant.
                    Disabled when Algebra = Vec3.

Pixel coordinate still drives the raymarch position; only the
iteration's `c` is overridden.  This produces a 3D Julia set for
the chosen formula.
```

## Color Drivers

Selects what the IColorMap receives as input per pixel.

```text
  StepDepth         Number of march steps before hit (default).
                    Highlights silhouette depth.

  OrbitTrap         Min distance from orbit to the user-set trap
                    point (tx, ty, tz).  Reveals tendrils that
                    pass close to the trap.  "tx/ty/tz" numerics
                    set the trap location.

  EscapeAngle       Atan2 of the escape vector projected onto
                    user-chosen axis.  Highlights spiral structure.

  FinalMagnitude    Log of |z| at escape.  Smooth gradient
                    across the surface.

  IterComponent     Specific axis of the final iterate
                    (X / Y / Z chosen by the "axis" combo).
                    Anisotropic color across the bulb.

  Normal            Surface normal mapped to RGB.  Pure shading
                    debug.  No palette involvement.
```

What each driver hands to the theme, exactly:

| Driver | Value |
|---|---|
| OrbitTrap | 128 × the nearest distance between the orbit and the trap point |
| EscapeAngle | the angle of the last iterate in the XY plane, 0 to 256 for one turn |
| FinalMagnitude | 32 × the size of the last iterate that was tested, at most 255 |
| IterComponent | 64 × (the chosen component of the last iterate + 2), without a limit |
| Normal | 128 × (the normal's X + 1) |

**OrbitTrap does not count the start of the orbit** unless Julia mode is on. Without Julia mode
every orbit starts at 0, which is also the default trap point, so the nearest distance was 0
everywhere and the bulb had one flat colour. A bulb you saved earlier with this driver can
therefore look different now: at the default trap point it gains its colours, and with another
trap point the places change whose orbit never came nearer than the start. In Julia mode the start
is the surface point itself, and it counts. A map without `c` is always drawn in Julia mode.

**FinalMagnitude** is one flat colour on maps that overshoot, such as `z^8 + c` with few
iterations: the last iterate is then larger than 8 everywhere. It suits maps that stay bounded.

All six drivers run on the GPU, in the view and in batch renders. IterComponent takes a second GPU
pass, because its values have no limit; the picture is the same as the CPU's.

## Lighting (3-light + AO + fog)

The shader sums three directional-light contributions, an
optional ambient-occlusion term, and a fog mix to sky color.

```text
  L1 intensity     0..N.  Primary key light (uses dialog's
                   Light θ°/φ°).
  L2 intensity     Secondary fill light (fixed offset).
  L3 intensity     Tertiary rim light (back-light).
  AO               Cone-march AO sample count.  0 disables.
                   4–8 reveals concavities.
  Fog              Beer's-law density.  0 disables; 0.2–0.5
                   gives atmospheric depth.
```

**Same lights as Lighting & FX (#2307).** Light θ°/φ° and the
L1 / L2 / L3 intensities are Lights 1–3 of the Params panel's
Lighting & FX block: the dialog and the block edit the same
values, and the dialog re-reads them when its window comes to the
front. Light 2 and 3 are off (intensity 0) until raised; their
directions, every light's colour, point and spot lights, shadows
and the sky are set in that block. AO and Fog are the dialog's
own: when set they override the block's AO samples and fog
density (#536).

## View (FOV / clip / supersample)

```text
  FOV°             Perspective field of view.  60° default.
                   < 30° = telephoto (flat); > 90° = fisheye.
  Clip+Y           When ticked, half-space clip removes geometry
                   above the y=0 plane.  Useful for cross-section
                   views of solid bulbs.
  SS               Supersample: 1x, 2x, or 4x grid OGSS.
                   4x = render at 4× linear resolution and downsample.
                   Use for finished frames; SLOW.
```

## Chain (multi-step, named outputs)

When the Chain panel has ≥ 1 step, the single-source editor is
IGNORED.  Each chain step has:

```text
  Output name    Identifier added as a local Vec3 (or Quat)
                 available to subsequent steps and to the
                 "Output" expression of the chain.
  Source         A step equation (same language as the single
                 editor) that may use earlier steps' names.
```

The chain runs sequentially per iteration; the LAST step's
output becomes the new z.  Earlier steps' named outputs are
visible to later steps:

```text
  Step 1   name = pre
           source = rot(z, vec(0, 1, 0), t)

  Step 2   name = sq
           source = pre^8 + c

Iteration 0: z = Zero → step1 makes `pre` from Zero rotated;
step2 makes `sq` from pre^8 + c.  z ← sq.
```

To revert to the single-editor flow, delete every chain row.

## Save / Load and Promote

```text
Saved bulbs persist to
    %APPDATA%\FracturingFog\userbulbs.json

  Save…       Stores the current editor text under the typed
              name (replaces an existing entry of the same name).
  Delete      Removes the selected saved entry.
  Import…     Reads a single-entry .fbulb JSON file.  Renames
              on name collision.
  Export…     Writes the selected entry to a .fbulb JSON file.
  Promote to fractal list
              When ticked, the saved bulb appears in the main
              Fractal-Type dropdown as a first-class option.
```

The store ships 10 default presets seeded on first run.  Delete,
edit, and re-save freely — defaults are not protected.

**Import .frag…** (#2230, #2231) in the same menu reads a Fragmentarium script: its
distance function becomes the equation, its sliders become parameters, and a preset's
camera, light and quality become FF's settings. A report lists what was applied, what FF
has no setting for, and how well the translated distance agrees with the script's.
**Import .frag controls only…** leaves your equation alone. Details, what can be
translated and the table of controls:
[User Bulb guide, §15.1](../../../User/UserBulb-Guide.md#151-fragmentarium-scripts-frag).

## Mesh Export (OBJ)

Click "Export mesh (OBJ)…" to sample the DE field on a uniform
N³ grid inside a cube of side 2·Range centered on the origin.
Each grid cell with a surface crossing emits a voxel cube of
triangles.  Output is ASCII OBJ.

```text
  Grid N      8 … 256.  N=64 ≈ 32k voxels, fast; N=128 ≈ 256k,
              slow (10s+).
  Range       Half-extent of the sample cube.  2.0 fits most
              canonical bulbs.
```

The result is BLOCKY (voxel cubes, not interpolated triangles).
Adequate for 3D printing or external smoothing.  Marching-cubes
with the 256-entry triangulation table is a follow-up.

### Colour, loose pieces and file formats

The export now uses marching cubes, or dual contouring for sharp creases, and writes OBJ, STL,
glTF, PLY or 3MF. **Colour** puts the colour driver's colours on the vertices, unlit; STL has no
colour, and the Step + depth driver, which depends on the camera, becomes the orbit trap.
The other drivers give a vertex the value that the view gives that point.
**Pieces ≥** leaves out loose pieces with fewer triangles than the number, and **Largest only**
keeps one piece. A numerical distance estimate makes such bits; the largest piece always stays.

## Quick Reference

```text
  The language:   see "The equation language" and "The 3D
                  language" above.
  Globals:        t (animation clock), one real per Params row.
  Statements:     var v = boxfold(z, 1.0);
                  if (length(v) < 0.5) v = v * 4.0;
                  return v * 2.0 + c;
```

## Pitfalls

- NO-ESCAPE MAPS look BLANK.  Sin-only formulas or hyperbolic formulas that orbit forever never escape.  DE returns a flat value every step; the ray never converges to a surface. Raise Bailout substantially or rephrase so |z| grows.

- Z₀ = 0 FIXED POINTS.  Any f where f(0, 0) = 0 produces an all-in-set image when c = 0 is at the center.  Enable Julia mode (fixes c) or pre-rotate / pre-translate in source.

- EXPLODING MAPS.  z^z, double-exp, and similar grow to ∞ within one or two iterations.  Drop Iterations to 2–4, raise Bailout to 1e6 — or rescale inputs.

- NaN/INF.  log / sqrt of negatives and division by zero propagate as NaN through vector arithmetic silently.  Guard with + 1e-6 in denominators and max(r, 1e-12) before log.

- DE MODE MISMATCH.  Analytic DE on a non-triplex map gives WRONG surfaces.  Use Auto (the detector will fall back to Numerical for unknown shapes) or pick Numerical explicitly.  Quat mode is the exception: there Analytic checks the equation and falls back by itself (see [Exact distance for quaternion polynomials](#exact-distance-for-quaternion-polynomials)).

- TIGHT JAC h on DISCONTINUOUS MAPS.  Mandelbox-style folds have piecewise derivatives.  Raise Jac h to 1e-3 for folds.

- CULL R TOO SMALL.  If your fractal extends beyond Cull r, the bounding sphere clips silhouettes.  Mandelbox needs 4–8; canonical bulbs are happy with 2.

- GPU BACKEND FALLBACK.  A render the GPU route can't take (see Backend) falls back to CPU silently.  If GPU was expected and you don't see a speedup, that's why.

```text
  • PERF.  The interpreter is compiled to an expression tree;
    transcendental calls dominate.  Prefer x*x*x over pow(x, 3)
    and name repeated sub-expressions with let / var.
```

## Troubleshooting

```text
Black screen, no shape:
  • Status line green ✓ Compiled?  Yellow = a parse error.
  • Bump Bailout to 16 — your map may not escape at 4.
  • Drop Iterations to 4 — may be hitting NaN partway.
  • Spin Camera Theta — initial view may face empty side.
  • Raise Cull r — fractal may sit outside the bounding sphere.

Speckled normals / noisy shading:
  • Raise Jac h from 1e-4 → 1e-3.
  • Drop Epsilon to 0.0005.

Bulb looks "melted" / soft edges:
  • Lower Epsilon to 0.0008.
  • Raise Max steps to 192.

Banding / tile boundaries visible:
  • DE mode may be wrong.  Force Numerical and re-render.
  • Drop the temporal cache by toggling re-compile (edit source
    and revert) to flush stale tiles.

Render is unbearably slow:
  • Drop Iterations to 4, Max steps to 48 for exploration.
  • Switch Backend → GPU (z^N + c gets the fastest kernel).
  • Set SS back to 1x.  Resize window smaller.
```

## Limitations

- GPU: a product or quotient mixing a vector and a quaternion, a ternary whose branches have different kinds, and Vec3 Julia / numerical-DE renders run on the CPU.
- Mesh exporter is voxel-cube (blocky).  Real marching cubes with the 256-entry triangulation table is a follow-up.
- Numerical DE uses max column norm — a conservative spectral- radius proxy.  Some maps render with surfaces slightly inside the true set boundary.
- Region save/recall round-trips the saved bulb NAME, not the raw source.  Save your edits to the library first.

## Examples — Starting Points

Each Source block is a complete step equation.  Paste it into the editor
(or save with the Saved combo for re-use).  Each example lists a
suggested CONFIG block — adjust Distance / Cull / etc. from the
canonical defaults.

```text
────────────────────────────────────────────────────────────────
  1. SQUARE TRIPLEX  (the default — fast 3D Mandelbrot analogue)
────────────────────────────────────────────────────────────────
Source:
  vec(z.x*z.x - z.y*z.y - z.z*z.z,
      2*z.x*z.y,
      2*z.x*z.z) + c

Config:
  Algebra Vec3 · Backend CPU (or GPU)
  DE mode Auto (detects analytic pattern)
  Iterations 8 · Bailout 4 · Max steps 96
  Epsilon 0.0015 · Jac h 1e-4 · Cull r 2.0
  Camera Distance 3 · Theta 45° · Phi 63°

────────────────────────────────────────────────────────────────
  2. MANDELBULB p=8  (canonical Mandelbulb: triplex power ^)
────────────────────────────────────────────────────────────────
Source:
  z^8 + c

Config:
  Algebra Vec3 · Backend GPU (analytic kernel)
  DE mode Auto (analytic Hubbard-Douady)
  Iterations 8 · Bailout 2 · Max steps 128
  Epsilon 0.0008 · Cull r 1.5
  Camera Distance 2.8 · Phi 65°

────────────────────────────────────────────────────────────────
  3. POWER-12 RIDGED BULB  (deeper folds, more spines)
────────────────────────────────────────────────────────────────
Source:
  z^12 + c

Config:
  Algebra Vec3 · Backend GPU · DE mode Auto
  Iterations 10 · Bailout 2 · Max steps 160
  Epsilon 0.0006 · Cull r 1.5
  Lighting L1 1.0  L2 0.4  L3 0.3  AO 4  Fog 0.08

────────────────────────────────────────────────────────────────
  4. ANIMATED BREATHING BULB  (uses global t)
────────────────────────────────────────────────────────────────
Source:
  z^(4 + 2*sin(t)) + c

Config:
  Algebra Vec3 · Backend CPU · DE mode Numerical
  Iterations 6 · Bailout 4 · Max steps 64
  Epsilon 0.002 · Jac h 1e-4 · Cull r 1.5
  Animation ▶ Play  Speed 0.5
  SuperSample 1 (turn off SS for live playback)
  Power oscillates between 2 and 6 — bulb pulses on the beat.

  Notes:
  · Each tick is a full CPU raymarch. Analytic + GPU path requires
    the power to be a literal numeric constant (pattern-detected), so
    animated power always falls to numerical Jacobian.
  · Drop Iterations / Max steps / window size to keep frame time
    under ~2 s. At Iter 6 / Steps 64 / 600x400 expect ~1-3 s/frame
    on midrange CPUs. Status bar showing "calculating" between
    frames is expected.
  · Temporal cache now keys on t — earlier builds would freeze the
    first frame and skip subsequent ticks. Rebuild if you see that.

────────────────────────────────────────────────────────────────
  5. QUARTIC + SIN PERTURBATION  (power escape + trig folds)
────────────────────────────────────────────────────────────────
Source:
  z^4 + sin(z) * 0.5 + c

Config:
  Algebra Vec3 · Backend CPU · DE mode Numerical
  Iterations 8 · Bailout 4 · Max steps 128
  Epsilon 0.001 · Jac h 1e-4 · Cull r 1.5
  Camera Distance 2.8 · Phi 65°
  Color driver OrbitTrap  tx 0  ty 0  tz 0  (highlights folds)

  Why not plain sin(z)*k + c: pure sin is bounded (|sin|≤1)
  so |z| stays bounded → never crosses bailout → DE meaningless
  → blank or filled-sphere render. Same for Cos. Trig that GROWS
  (sinh / cosh / exp) can also explode to Inf in
  the numerical Jacobian and stall the raymarch. The reliable
  pattern is a power term (escapes) + a bounded trig perturbation
  (adds visual texture). For a pure bounded-trig look, switch
  Color driver to OrbitTrap or FinalMagnitude — escape-time has
  no meaning for non-escaping maps.

────────────────────────────────────────────────────────────────
  6. ABS-BULB p=8  (Burning-Ship-style fold before squaring)
────────────────────────────────────────────────────────────────
Source:
  abs(z)^8 + c

Config:
  Algebra Vec3 · DE mode Numerical
  Iterations 8 · Bailout 2 · Max steps 128
  Epsilon 0.001 · Cull r 1.5
  Distinctive flat-top + sharp ridge silhouette.

────────────────────────────────────────────────────────────────
  7. MANDELBOX  (Tglad box fold + sphere fold + scale)
────────────────────────────────────────────────────────────────
Source:
  var v = spherefold(boxfold(z, 1.0), 0.5, 1.0);
  v * 2.0 + c

Config:
  Algebra Vec3 · Backend CPU · DE mode Numerical
  Iterations 12 · Bailout 16 · Max steps 192
  Epsilon 0.0006 · Jac h 1e-3 · Cull r 6.0
  Camera Distance 8 · Phi 75°
  Lighting AO 6 · Fog 0.15  (cavities benefit from AO)
  Variants: try scale = −1.5 (negative Mandelbox).

────────────────────────────────────────────────────────────────
  8. QUATERNION JULIA  (4D quaternion squaring, sliced)
────────────────────────────────────────────────────────────────
Source (Quat algebra):
  z * z + c

Config:
  Algebra Quat (4D) · Backend CPU · DE mode Numerical
  Slice W 0.3  (try 0, 0.1, 0.5, −0.4)
  Iterations 10 · Bailout 4 · Max steps 128
  Epsilon 0.001 · Cull r 2.0
  Julia mode ON · c = (−0.2, 0.4, −0.4, 0.0)
  Each Slice W is a different 3D slice of the same 4D set.

────────────────────────────────────────────────────────────────
  9. VEC3 JULIA  (3D triplex with fixed c)
────────────────────────────────────────────────────────────────
Source:
  vec(z.x*z.x - z.y*z.y - z.z*z.z,
      2*z.x*z.y,
      2*z.x*z.z) + c

Config:
  Algebra Vec3 · DE mode Numerical
  Iterations 12 · Bailout 4 · Max steps 128
  Epsilon 0.001 · Cull r 2.5
  Julia mode ON · c = (0.30, 0.50, −0.20)
  Re-render and vary c.X/Y/Z to morph the dendrite topology.

────────────────────────────────────────────────────────────────
  10. ROTATED-TRIPLEX HELIX  (Rodrigues + animated t)
────────────────────────────────────────────────────────────────
Source:
  var sq = vec(z.x*z.x - z.y*z.y - z.z*z.z,
               2*z.x*z.y,
               2*z.x*z.z);
  rot(sq, vec(0, 1, 0), t * 0.3) + c

Config:
  Algebra Vec3 · DE mode Numerical
  Iterations 8 · Bailout 4 · Max steps 96
  Epsilon 0.0012 · Cull r 2.5
  Animation ▶ Play  Speed 0.4
  Bulb spins around Y; t-rotated input warps each iteration.

────────────────────────────────────────────────────────────────
  11. PERIODIC KALEIDO  (mod tiles a fractal across space)
────────────────────────────────────────────────────────────────
Source:
  var p = mod(z, 2.0);
  p^8 + c

Config:
  Algebra Vec3 · DE mode Numerical
  Iterations 6 · Bailout 4 · Max steps 192
  Epsilon 0.001 · Jac h 5e-4 · Cull r 5.0
  Camera Distance 6 · FOV 80°
  Creates infinite lattice of mini-bulbs.

────────────────────────────────────────────────────────────────
  12. CROSS-PRODUCT RIBBONS  (twisted square triplex)
────────────────────────────────────────────────────────────────
Source:
  var sq = vec(z.x*z.x - z.y*z.y - z.z*z.z,
               2*z.x*z.y,
               2*z.x*z.z);
  sq + c + cross(z, c) * 0.5

Config:
  Algebra Vec3 · DE mode Numerical
  Iterations 8 · Bailout 4 · Max steps 96
  Epsilon 0.0012 · Cull r 3.0
  Color driver EscapeAngle  axis Y  (highlights spiral flow)

────────────────────────────────────────────────────────────────
  13. TWO-STEP CHAIN  (one bulb power feeding another)
────────────────────────────────────────────────────────────────
Use Chain (right column) with TWO steps:

  Step 1   name = a
           source = z^8 + c
  Step 2   name = b
           source = z^4 + c

  Single editor (overridden by chain — used here as scratch).

Config:
  Algebra Vec3 · DE mode Numerical
  Iterations 8 · Bailout 4 · Max steps 128
  Epsilon 0.0012 · Cull r 2.5
  Chain runs sequentially; LAST step's output becomes new z.
  Try swapping powers (8/3, 12/6) to morph between bulbs.

────────────────────────────────────────────────────────────────
  14. PARAMETRIC TWIST-BULB  (uses named param sliders)
────────────────────────────────────────────────────────────────
Params (Add three rows):
  p     Value 8.0   Min 2    Max 16
  k     Value 0.3   Min 0    Max 2
  freq  Value 4.0   Min 1    Max 20

Source:
  var v = z^p;
  var twist = sin(z * freq) * k;
  v + c + twist

Config:
  Algebra Vec3 · DE mode Numerical
  Iterations 8 · Bailout 4 · Max steps 96
  Epsilon 0.001 · Jac h 5e-4 · Cull r 2.5
  Drag p slider 4→12: morph between cubic and high-order bulb.
  Drag freq 2→16: add fine high-frequency surface detail.
  Drag k 0→1: blend from clean bulb to twisted surface.
```

## Regions and the command line

A saved region keeps every setting that draws the bulb, with the parameters, the chain and both
non-escaping bodies, so a bulb you edited and never saved comes back too (#2318). Recall starts
from the saved bulb the region names and puts the region's own values on top. A region made before
this has only power, iterations and time of its own; the rest now comes from the saved bulb.

The Control Center **Command** builder writes the same settings, and the camera, as `--param` keys:
the setting's name with `UserBulb` in front. The parameters are one text,
`--param "UserBulbParams=Scale=1.2; Fold=0.56[0..2]"`, set by name over the saved bulb's. The full
list is in the UserBulb Guide.

## See also

- [UserBulb Guide](../../../User/UserBulb-Guide.md)
