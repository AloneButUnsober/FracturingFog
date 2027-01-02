---
# Help.Topic keys that open this guide (#2093, contexts: key or key#section)
contexts: [form.user-bulb, form.user-bulb.fragmentarium#151-fragmentarium-scripts-frag]
---

# User Bulb 3D — Guide

Fracturing Fog's User Bulb engine is the 3D analogue of User Equation. Write one step of the iteration in the bulb language — the equation language with 3-D values (§2) — and the engine handles raymarching, distance estimation, lighting, AO, fog, and surface normals.

This guide covers the dialog, the Vec3 / Quat APIs, distance-estimation tradeoffs, the chain editor, mesh export, the Sandbox DSL grammar, and 15 ready-to-paste example bodies.

> Companion pages: [User Index](_Index.md) · [CalcGen User Guide](CalcGen-UserGuide.md) · [Fractal Equation Design Guide (Technical)](../Technical/FractalEquation-DesignGuide.md)

![Mandelbulb 3D distance-estimated render at p = 8 with the "New 3D" Phong palette — home view, 1600 × 1000.](../Images/fractals/mandelbulb.png)

---

## A friendly tour

The 2-D fractals you know — Mandelbrot, Julia, Burning Ship — all live in the complex plane: every
point has a *real* part and an *imaginary* part. The **User Bulb** moves that idea into three
dimensions, so every point has an `x`, a `y`, and a `z`. Run a recipe over and over on every point;
the points that stay close to home form a shape in space. Light it from a direction and you get a
sculpture.

The most famous shape of this kind is Daniel White's **Mandelbulb**, which uses what mathematicians
call *triplex* algebra. It looks like this:

$$
\vec{v}_{n+1} = \vec{v}_n^{\,p} + \vec{c}
\quad\text{where}\quad
\vec{v}^{\,p} = r^p \big(\sin(p\theta)\cos(p\varphi),\; \sin(p\theta)\sin(p\varphi),\; \cos(p\theta)\big)
$$

Power `p = 8` is the classic. Fracturing Fog ships that recipe as the default, *plus* a full editor
that lets you swap it for anything you want to try. You can write it in real C#, or in a tiny DSL
that protects you from making the app crash.

| ![Mandelbulb p = 4 — soft jelly silhouette.](../Images/fractals/mandelbulb-p4.png) | ![Mandelbulb p = 8 — classic spiked sphere.](../Images/fractals/mandelbulb.png) | ![Mandelbulb p = 12 — denser quill pattern.](../Images/fractals/mandelbulb-p12.png) |
|:--:|:--:|:--:|
| **p = 4** — soft, organic, jelly-like. | **p = 8** — the canonical look. | **p = 12** — finer detail, quill-like. |

### Worked example — "Spin a Mandelbulb on its axis for a video loop"

1. Switch the toolbar **Type** dropdown to **User Bulb (3D)**.
2. Press **`R`** to reset to the default Mandelbulb.
3. The default body is already correct — no editing needed.
4. Open Floating Menu → **Params** → scroll to **Animation**. Enable the animated `t` parameter,
   period `10` seconds.
5. In the **Camera** group, set **Theta animation** = `t * 360°` so the camera rotates around once
   per period.
6. Floating Menu → **Video** → duration `10` seconds, framerate `30 fps`, output `.mp4`.
7. Click **Render**.

The result is a perfectly looping spin of the bulb — drop it on a Discord channel as an animated
banner.

### Worked example — "Try the Burning Ship in 3-D"

1. Switch the toolbar **Type** to **User Bulb (3D)**.
2. Floating Menu → **Params** → editor opens.
3. Type this step:

```bulb
// 3-D Burning Ship: absolute-value all three components before the bulb-power step.
abs(z)^8 + c
```

4. The render switches a moment after you stop typing.

You will see a much rougher, almost rocky shape — sharp masts, jagged hulls — because the
absolute-value step makes the map non-smooth.

---

## Table of Contents

1. [Open the Editor](#1-open-the-editor)
2. [Step Language](#2-step-language)
3. [Values, operators and functions](#3-values-operators-and-functions)
4. [Quaternions (Quat mode)](#4-quaternions-quat-mode)
5. [Algebra Mode](#5-algebra-mode)
6. [DE Modes](#6-de-modes)
7. [Backends (CPU vs GPU)](#7-backends-cpu-vs-gpu)
8. [Camera + Lighting](#8-camera--lighting)
9. [Render Knobs](#9-render-knobs)
10. [Param Bank](#10-param-bank)
11. [Animation (global t)](#11-animation-global-t)
12. [Julia Mode](#12-julia-mode)
13. [Color Drivers](#13-color-drivers)
14. [Chain Editor](#14-chain-editor)
    - 14.1 [Hybrid primitives (Mandelbulber-style)](#141-hybrid-primitives-mandelbulber-style)
15. [Save / Load / Promote](#15-save--load--promote)
    - 15.1 [Fragmentarium scripts (.frag)](#151-fragmentarium-scripts-frag)
16. [Mesh Export (OBJ / STL)](#16-mesh-export-obj--stl)
    - 16.1 [Export knobs](#161-export-knobs)
    - 16.2 [Getting a detailed mesh (not a blob)](#162-getting-a-detailed-mesh-not-a-blob)
    - 16.3 [Recommended recipes](#163-recommended-recipes)
    - 16.4 [Mesh export troubleshooting](#164-mesh-export-troubleshooting)
17. [Example Gallery](#17-example-gallery)
18. [Pitfalls + Troubleshooting](#18-pitfalls--troubleshooting)
19. [Language Notes](#19-language-notes)

---

## 1. Open the Editor

Fractal Type → **User Bulb (3D)**, then press **P** (or right-click the render ▸ **Params**). Press P again to close it.

With no saved equation the editor starts from the square triplex,
`vec(z.x*z.x - z.y*z.y - z.z*z.z, 2*z.x*z.y, 2*z.x*z.z) + c`, and renders it straight away
(before #1405 it showed an older C# default but rendered nothing until the first edit).

Modeless window (#2069, design boards 14 / 15):

```
┌ [saved equation ▾] Save ⋯ · Algebra Vec3|Quat · DE Auto|Analytic|Numerical|NonEscaping ·
│ Backend CPU|GPU (exp.)                                   ☑ Auto-apply   ▶ Apply Ctrl+Enter ┐
│ Step · DE body · Chain   (hint) │  render (docked)            │ Params Shape Quality     │
│ 1  vec(z.x*z.x - z.y*z.y - …  │  Orbit: drag · Zoom: wheel   │ Colour & light Export    │
│ 2    …                         │                   light (L)  │ power  ───●──── 8.00  ⋯  │
│                                │  ▶ t ────●──── speed  loop  │ + Param                  │
│ ● Compiled   DE detect: …      │                              │                          │
└────────────────────────────────┴──────────────────────────────┴──────────────────────────┘
```

- **Header** — the saved-equation list, **Save** and **⋯** (*Import…*, *Import .frag…* (§15.1), *Export…*, *Delete*,
  *Promote to fractal list*, *Promote to primitive list*, *Help*); **Algebra**, **DE** and
  **Backend** as segmented buttons; **Auto-apply** and **▶ Apply (Ctrl+Enter)**. With Auto-apply
  off, edits wait (a yellow dot on Apply) until you press Apply or turn Auto-apply back on.
- **Code pane** — the code editor fills it. Tabs: **Step** (the equation; its signature is shown
  on the tab), **DE body** (NonEscaping only) and **Chain** (*n steps · overrides Step*). The
  **Problems** strip at the bottom shows the compile state, the *DE detect* badge, the error
  with its line, and **Apply fix (Ctrl+.)**; the error is also underlined in the editor (a
  chain-step error opens the Chain tab).
- **Tabs** — **Params** (one slider per param; its ends are the param's Min / Max, set from the
  row's **⋯**, which also removes it; click a name to rename it; **+ Param**), **Shape**
  (iterations, bailout, K-scale, Slice W, cull r, Julia mode and c), **Quality** (max steps,
  epsilon, Jac h, the NonEscaping DE mult / clamp, supersampling, FOV, clip at +Y),
  **Colour & light** (colour driver, axis, trap offset, light 1–3, AO, fog) and **Export** (mesh).
- **Docked** (≥ 1500 px, or *Dock render here*): the render sits between the code and the tabs.
  Orbit, zoom and pan in it as in the render window; the **t** timeline (play, scrub, speed, loop)
  runs along its bottom. Three buttons on the picture show or hide tools, and are remembered:
  - **Julia c** — a pad and sliders for the constant of [Julia mode](#12-julia-mode). Tick *Julia
    mode (fix c)*, then drag the point: c.x to the right, c.y up, from −2 to 2. The arrow keys move
    it by 0.01, with Shift by 0.001. Below it is c.z, and c.w in Quat mode.
  - **Light** — the **L** compass that aims the light.
  - **Stats** — the time and size of the last frame and the frames a second; with the CPU backend
    also the steps an average ray took and the share of rays that ran out of steps. When that share
    is high and the surface has holes, raise *Max steps*. The GPU backend does not count them.
- **Floating**: code | tabs, with a **View** tab (camera distance / θ / φ sliders, the light
  compass and *Reset camera*) and **Animation (t)** under the tabs, plus *Snap render window
  beside me* and *Dock render here*.
- **Compact** (< 560 px, a workspace panel): one section at a time — Params, Animation (t), View,
  Shape, Quality, Colour & light — with ▶ Apply; the code editor stays in the full window.

**Sliders and number boxes (#2316).** Each slider and the number box beside it show the same
value: move one and the other follows, on every tab. A slider covers the useful span; the number
box can go further (for example cull radius to 50, fog to 5, the lights from −10 to 10). A value
past a slider's end stays as typed or saved, with the slider's handle resting at that end; before
#2316 the slider cut such a value to its end when the editor opened or changed layout, which could
change a saved bulb.

**Picking a saved bulb (#2316).** A saved bulb brings its source, chain and the settings it was
saved with. A setting it does not carry goes back to its default: the built-in examples carry
only what they need, and before #2316 they kept the previous bulb's Algebra, DE mode, KIFS scale,
iterations, cull radius and parameters (the KIFS example's scale made every later bulb render as
colour-banded balls). Two settings stay as they are: the lights (Lighting & FX's Light 1–3) and
the CPU / GPU backend. The headless `--equation "<name>"` loads a saved bulb the same way.

**In regions and on the command line (#2318).** A saved region keeps every setting that draws the
bulb: Algebra, DE mode, KIFS scale, Julia mode and constant, slice W, the Quality tab, the colour
driver and trap, FOV, clip plane, supersampling, the parameters, the chain and both non-escaping
bodies. Recalling it starts from the saved bulb it names, then puts the region's own values on top,
so a bulb you edited and never saved comes back too. A region made before this carries only power,
iterations and time; it now shows the saved bulb's settings, where it used to keep whatever the
previous bulb had left.

The same settings are `--param` keys, and the Control Center **Command** builder writes the ones
that need saying: those off their default, and those you set back to the default on a saved bulb
that has something else. The keys are the setting's name with `UserBulb` in front:

| Keys | Value |
|---|---|
| `UserBulbAxisMode`, `UserBulbDEMode`, `UserBulbColorDriver` | the name or its number, e.g. `UserBulbDEMode=NonEscaping` |
| `UserBulbJuliaMode`, `UserBulbClipPlaneEnabled`, `UserBulbNonEscDistanceAtEnd` | `true` / `false` |
| `UserBulbJuliaCX` … `CW`, `UserBulbQuatSliceW`, `UserBulbKifsScale`, `UserBulbIterations`, `UserBulbMaxSteps`, `UserBulbEpsilon`, `UserBulbBailout`, `UserBulbCullRadius`, `UserBulbJacobianH`, `UserBulbOrbitTrapX` … `Z`, `UserBulbIterComponentAxis`, `UserBulbFovDegrees`, `UserBulbSuperSample`, `UserBulbClipPlaneNX` … `NZ`, `UserBulbClipPlaneD`, `UserBulbNonEscDEMultiplier`, `UserBulbNonEscStabilityAxis`, `UserBulbNonEscStabilityLimit`, `UserBulbNonEscBailout`, `UserBulbTime` | a number |
| `UserBulbCameraDistance`, `UserBulbCameraTheta`, `UserBulbCameraPhi` | a number; angles in radians |
| `UserBulbParams` | `Scale=1.2; Fold=0.56[0..2]`: value, and the slider's range if you want one. Set by name over the saved bulb's; `-Fold` removes one |
| `UserBulbChain` | `s0: boxfold(z, 1) \|> s1: s0*2 + c`: the steps in order, each with its output name. Empty = no chain |
| `UserBulbDeBody`, `UserBulbDistanceBody` | the body on one line, a new line as `\n`. Empty = none |

A long text can come from a file: `--param UserBulbChain=@C:\in\chain.txt`. For example, a saved
bulb with one parameter changed:

```
FracturingFog.exe --batch --fractal UserBulb ^
                  --equation "Amazing Octahedron (running shell DE)" ^
                  --param "UserBulbParams=ShellRadius=0.4" --out C:\out\octa.png
```

The CPU / GPU choice and temporal reuse are not carried: they change how the bulb is computed, not
what it is.

**Render inside the editor (#2067).** When the editor window is at least 1500 px wide, the live
render appears inside it, to the right of the controls (drag the divider to share the space). A pill
bar on top has **⧉ Float** (send the render back to its own window, and keep it there while you
work) and **Render window** (bring the main window forward for its toolbar, status bar and
recording); the corner shows the render size and how many frames a second the docked view is
showing. Drag, scroll and double-click on the docked render exactly as on the main window. In a
narrower window a strip at the top offers **Snap render window beside me** (moves the render window
next to the editor, the same height, without overlapping it) and **Dock render here** (widens the
editor when the screen allows, and docks the render from about 920 px). Below 560 px the editor is a
compact workspace panel without the strip. The docked view shows the one live render, calculated at
the docked view's own size (#2467); the main window shows the same picture, fitted. **Minimise render
window** (top right) or `F7` puts the main window away meanwhile, see the
[user guide](Avalonia-UserGuide.md#docked-render-size-2467).

Auto-compiles shortly after the last keystroke (unless Auto-apply is off). Errors show in the Problems strip under the editor, with the bad token selected (or, in code view, underlined). Camera, lighting, iter count, epsilon, bailout, Jacobian h, params, animation, color driver, lighting weights, and view knobs update without recompiling — only changes to source body / algebra / chain steps / param names trigger a fresh compile.

**Code view.** The **`{ }`** button at the top-right of the source box turns on a
code editor for the source, the DE body and every chain step at once (#1360):
line numbers, colouring, bracket matching (**Ctrl+]** jumps to the partner),
yellow error underlines with the message on hover, completion (**Ctrl+Space**)
that also offers your **params** and **chain-step output names**, `x y z w`
after a `.`, parameter hints inside function calls, hover help for built-ins,
and **Format** (**Shift+Alt+F**) / **( )** to tidy spacing or drop redundant
brackets without changing the equation. C#-style text (`return new Vec3(…)`,
`Math.Sqrt(…)`) is coloured too. The source text is identical with code view on
or off. Details: [Code view](Avalonia-UserGuide.md#code-view-all-three-editors).

---

## 2. Step Language

You write **one step** of the iteration: the next `z` as an expression. The
language is the safe User Bulb DSL. Since #1100 it follows the same rules as the
2D equation language ([Equation-Language.md](../Technical/Equation-Language.md));
the value types are real, vec3 and quaternion.

| Name | Meaning |
|---|---|
| `z` | Previous iterate (vec3, or quaternion in Quat mode). Starts at zero on iteration 0. |
| `c` | Per-pixel constant. Vec3 in 3D mode; (px.X, px.Y, px.Z, SliceW) in Quat mode. Replaced with JuliaC in Julia mode. |
| `n` | 0-based iteration index (real). |
| `t` | Global animation time (real). |
| param names | Each Params row is a real variable with its name. |
| `pi`, `e` | Constants. |
| `.x .y .z .w` | Components (`.w` in Quat mode). |

```bulb
z^8 + c
```

**Rules shared with the 2D language:**
- `-z^2` means `-(z^2)`; write `(-z)^2` for the other reading. Bulbs saved
  before #1100 were rewritten automatically to keep their meaning (backup:
  `userbulbs.json.<timestamp>.bulb-language-v2.bak`).
- `if … then … else` and the ternary `cond ? a : b`; `&& || !`; comparisons on
  reals (`z.x > 0`, `length(z) < 2`).
- `let name = value in body`, and statements:

```bulb
var v = boxfold(z, 1.0);
if (length(v) < 0.5) v = v * 4.0;
return v * 2.0 + c;
```

- Comments `//` and `/* */`; one trailing `;` is fine.
- Errors name the spot: `Unknown function 'sni' at line 1, col 7. Did you mean 'sin'?`

**3D differences:**
- `^` on a vector is the **triplex** (Mandelbulb) power; on a quaternion it is the
  quaternion power.
- `abs(v)` is **componentwise** on vectors and quaternions — the fold idiom
  (`let v = abs(z) in …`). The magnitude is `length(v)`, and `norm(v)` is the
  squared length `dot(v, v)` (on a real, `norm(x)` = `x²`).
- Functions: `vec triplex length norm dot cross normalize rot boxfold spherefold
  absx absy absz mod smin pow min max clamp floor sign sin cos tan asin acos atan
  atan2 sinh cosh tanh exp log sqrt abs`, and in Quat mode `qvec qmul qpow qconj qinv qexp qlog qsqrt
  qsin qcos qtan qsinh qcosh qtanh qasin qacos qatan qasinh qacosh qatanh qcsc
  qsec qcot qcsch qsech qcoth`.

Saved bulbs from the C# era that the startup migration couldn't translate stay
editable but don't render until rewritten in the language (#211).

---

## 3. Values, operators and functions

A value is one of three kinds — **real**, **vec** (3-vector) or **quat**
(quaternion). You never declare the kind: `vec(...)` makes a vec, `qvec(...)` and
every `q*` function make a quat, arithmetic widens to the widest operand, and the
result is projected to the mode's type (Vec3 or Quat) automatically.

Members: `.x .y .z` on a vec or quat, `.w` (the real part) on a quat. On a real,
`.x/.y/.z` repeat the value and `.w` is `0`.

| Op | vec, vec | vec, real | real, real | quat operand |
|---|---|---|---|---|
| `+` `-` | componentwise | real adds to `x` | scalar | componentwise (quat result) |
| `*` | componentwise (Hadamard) | broadcast | scalar | quat × quat = **Hamilton product**; × real = scale |
| `/` | componentwise | broadcast | scalar | quat / real = scale |
| `^` | — | **triplex** (Mandelbulb) power | real power | quaternion power (§4.1) |
| `&&` `\|\|` `!`, comparisons | operands reduced to a real (magnitude) | | | |

`-z^8` means `-(z^8)`; write `(-z)^8` for the other reading (§2).

**Functions**

| Group | Functions |
|---|---|
| Elementwise (real or vec) | `sin cos tan asin acos atan sinh cosh tanh exp log sqrt` — rejected on a quat: use the `q*` versions |
| Magnitude | `abs(x)` — **componentwise** on vec and quat (the fold idiom), \|x\| on a real · `length(v)` — the magnitude · `norm(x)` — the squared length `dot(v, v)` (`x²` on a real) |
| Vector | `vec(x, y, z)` `dot(a, b)` `cross(a, b)` `normalize(v)` `triplex(v, p)` (same as `v^p`) `rot(v, axis, angle)` (Rodrigues) `boxfold(v, limit)` `spherefold(v, rmin, rmax)` `absx(v)` `absy(v)` `absz(v)` (one-axis folds) `mod(v, period)` (tile space) |
| Scalar | `pow(a, b)` `min(a, b)` `max(a, b)` `clamp(x, lo, hi)` `floor(s)` `sign(s)` `smin(a, b, k)` (smooth min) `atan2(y, x)` (the angle of the point (x, y), from −π to π) |
| Quaternion | `qvec(x, y, z, w)` (imaginary parts first, real `w` last) `qmul(a, b)` (= `a * b`) `qconj` `qinv` `qpow(q, s)` (= `q^s`) `qexp qlog qsqrt` `qsin qcos qtan qsinh qcosh qtanh` `qasin qacos qatan qasinh qacosh qatanh` `qcsc qsec qcot qcsch qsech qcoth` |

```bulb
// Mandelbox: box fold, sphere fold, scale.
var v = spherefold(boxfold(z, 1.0), 0.5, 1.0);
v * 2.0 + c
```

---

## 4. Quaternions (Quat mode)

In Quat mode `z` and `c` are quaternions `(w, x, y, z)`: `w` is the real part,
`x, y, z` the `i, j, k` axes. The `q*` functions are **quaternion algebra** —
`qsin(q)` is the true quaternion sine, not `sin` applied to four numbers — which
is what makes these maps a genuine 4-D analogue of the complex plane.

### 4.1 `Pow` semantics

`qpow(q, s)` (and `q^s`) picks its algorithm from the exponent:

- **Non-negative integer** exponent → exact repeated Hamilton self-multiply. `qpow(q, 0)` is 1 and `qpow(0, n)` is 0 for `n > 0`. This is the fast, exact path — prefer integer powers when you can.
- **Fractional or negative** exponent → the analytic form `q^s = exp(s · log q)`, evaluated on `q`'s principal axis. This is what makes `qsqrt`, `qasin`, `qacos`, `qasinh` and `qacosh` work (they all route through the square root).

### 4.2 The escape contract — these ops never throw

The quaternion DE hot loop has **no** `try`/`catch` by design (it compiles once, smoke-tests the step with finite inputs, then trusts it). A throw whose trigger depended on a runtime value the smoke test never hit would crash the whole render. So every quaternion op returns a **non-finite quaternion** for undefined inputs (`qpow(0, -1)`, `qlog(0)`, `qinv` of a zero quaternion, …) instead of throwing. The loop's `!double.IsFinite` guard turns that non-finite result into a cleanly *escaped* pixel. You therefore never need to guard denominators inside a Quat-mode body the way you do in Vec3 mode — a bad value just paints as "outside the set."

> [!NOTE]
> The inverse-trig functions use the unit imaginary axis that makes `qasin`/`qacos`/`qatan` well-defined — it is the direction `q` "points" in the 3-space of `{i, j, k}`. When `q` is (numerically) a pure real number there is no natural axis, so the helper falls back to the `x`-axis by convention. If an inverse-trig map shows a hard seam along the x-axis, that fallback is the cause; rotate your input or add a small imaginary bias to avoid the pure-real degeneracy.

In Quat mode the raymarched 3-space slice comes from the camera ray's `(x, y, z)` plus the user-chosen **Slice W** coordinate. Changing Slice W explores different 3-D slices of the same 4-D set.

### 4.3 Worked snippets

```bulbs
// Quaternion Julia with a transcendental twist — sine of the square, plus c.
qsin(z * z) + c
// Fractional-power bulb (analytic power path). Non-integer exponent → exp(s·log q).
qpow(z, 2.5) + c
// Exponential map — bounded, so read it with Color driver = FinalMagnitude.
qexp(z) * 0.5 + c
```

More in the [quaternion cookbook](#193-quaternion-cookbook).

---

## 5. Algebra Mode

| Mode | Type | Slice W | Speed |
|---|---|---|---|
| Vec3 (3D) | Vec3 | ignored | Fast |
| Quat (4D) | Quat | active | Slower |

Algebra change triggers a recompile.

---

## 6. DE Modes

Four distance-estimation modes are chosen from the **DE mode** combo: **Auto** (the default; detects
triplex-power patterns, else falls back to Numerical), **Analytic** (Hubbard-Douady, ~4× faster but
exact only for triplex power maps), **Numerical** (slow, works for any escaping map) and
**Non-escaping** (maps that never escape, single trajectory with a stability clamp). The formulas,
the **Jac h** slider and when each mode is valid:
[User Bulb 3D → Distance Estimation — DE mode](../Help/library/authoring/user-bulb-3d.md#distance-estimation--de-mode).

In Quat mode, **Analytic** gives every polynomial map its exact distance (`z^3 - 0.5*z + c`, products with
fixed quaternions, conjugates, chains of such steps), not only triplex powers:
[User Bulb 3D → Exact distance for quaternion polynomials](../Help/library/authoring/user-bulb-3d.md#exact-distance-for-quaternion-polynomials).

### 6.1 Non-escaping DE (maps that never leave the bailout)

Pseudo-Kleinian, lattice and Amoser complex-sine maps, the stability clamp and its three settings:
[User Bulb 3D → Non-Escaping DE — maps that never escape](../Help/library/authoring/user-bulb-3d.md#non-escaping-de--maps-that-never-escape).

### 6.2 The DE body editor — write your own `dr`

What is in scope, the rules, four worked `dr` bodies and the one-click Amoser preset:
[User Bulb 3D → Non-Escaping DE — the DE body editor](../Help/library/authoring/user-bulb-3d.md#non-escaping-de--the-de-body-editor).

### 6.3 The distance body, `offset` and the |z| limit

The DE body tab has a second box, **Distance body**: the distance taken at each step, of which the
smallest counts (empty = `1/dr`). The **Shell** button writes `abs(length(z) - ShellRadius) / dr`.
With **Distance at the end** ticked, only the distance after the last step counts (#2231).
What is in scope, the `offset` variable, and the **Clamp** and **|z| max** settings:
[User Bulb 3D → The distance body](../Help/library/authoring/user-bulb-3d.md#the-distance-body--what-is-measured-at-every-step).

---

## 7. Backends (CPU vs GPU)

| Backend | Coverage | Speed |
|---|---|---|
| CPU | Every equation, both algebra modes, chains, KIFS. | Baseline |
| GPU | The equation is emitted and compiled for the GPU where it can be; anything else **silently falls back to CPU**. | 5–20× faster when matched |

| Route | What it covers |
|---|---|
| **Quat mode** | Quaternion equations. Runs the analytic power DE when a pattern is detected and Julia is off; otherwise a 5-trajectory numerical-Jacobian DE. **Julia mode is supported.** |
| **Vec3 mode** | Analytic-power equations (`z^K + c`, `triplex(z, K) + c` and the square triplex). Vec3 Julia / Vec3 numerical stay on CPU for now. |

Chains compile on the GPU too (each step is emitted and inlined). Scalar-KIFS distance fields are **CPU-only**. The GPU emitter matches the CPU interpreter's arithmetic exactly (checked by `BulbEmitterParityTests`, #1105); the only expressions it declines are a product or quotient mixing a vector and a quaternion, and a ternary whose branches have different kinds — those run on the CPU.

To check whether GPU translation succeeded: render at a known-fast resolution; if the frame time matches CPU at the same resolution, you fell back. The status line also surfaces the last GPU compile/JIT error when a fallback happens.

---

## 8. Camera + Lighting

### Camera (sphere around origin)

| Knob | Range | Default |
|---|---|---|
| Distance | 0.5 – 100 | 3.0 |
| Theta (azimuth) | 0 – 360° | 45° |
| Phi (elevation) | 1 – 179° | 63° |
| Reset camera | — | restores canonical view |

The camera sliders are on the **View** tab (floating / compact); docked, you move the camera in
the render itself.

### Lighting (key direction)

| Knob | Range | Default |
|---|---|---|
| Light theta | 0 – 360° | 45° |
| Light phi | 1 – 179° | 81° |

Drag the **L** handle on the light compass (View tab, or the render's corner when docked) to aim
the light: top-down, the centre is straight above and the rim is level; the handle keeps the
side (above / below) it is on.

L1 / L2 / L3 intensity sliders weight three directional contributions (key / fill / rim).

**These are the Lighting & FX lights (#2307).** The light direction is Light 1's direction, and
L1 / L2 / L3 are the intensities of Lights 1–3 in the **Lighting & FX** block of the Params panel.
The dialog and that block edit the same values, so a change in one shows in the other (the dialog
re-reads them when its window comes to the front). Light 2 and 3 are off (intensity 0) until you
raise them; their directions, every light's colour, point / spot lights, shadows and the sky are
set in the Lighting & FX block. The dialog's **AO** and **Fog** knobs are its own: when set they
override the block's AO samples and fog density (#536).

**Headless (#1313).** The dialog's lighting goes into a batch render as `--param` keys:
`UserBulbLightTheta`, `UserBulbLightPhi`, `UserBulbLight1Intensity` … `UserBulbLight3Intensity`,
`UserBulbLight1Color` … `UserBulbLight3Color`, `UserBulbLight2Theta` / `Phi`, `UserBulbLight3Theta` /
`Phi`, `UserBulbShadowSoft`, `UserBulbAOSamples`, `UserBulbAOStrength`, `UserBulbFogDensity`,
`UserBulbBgTopColor` and `UserBulbBgBottomColor` (angles in radians, colours as a 32-bit ARGB
number), e.g. `--param UserBulbFogDensity=1.5`. The Control Center **Command** builder writes the
ones that are off their default. They are not part of a region's User Bulb parameters: a region
brings its lights back through its Lighting & FX snapshot. Since #2307 every key changes the image:
the light, colour and direction keys set Lights 1–3 of the Lighting & FX block, `UserBulbBgTopColor`
/ `UserBulbBgBottomColor` its sky gradient (seen when its sky backdrop is on), and
`UserBulbShadowSoft` its shadow edge constant *k* (higher = harder; shadows need the block's shadow
steps on). Old saves keep their look: the dialog's separate light values in older files never
reached the image, so they are not loaded into the lights, and an older region's saved light
direction is not applied.

### Mouse

| Input | Action |
|---|---|
| Mouse wheel | Zoom (smaller/larger Distance) |
| Left-click drag | Pan in screen space |
| Right-click drag X | Orbit Theta |
| Right-click drag Y | Orbit Phi (inverted) |
| **Middle-drag** | **Marquee zoom** — hold the middle button, drag a box, release to recentre + zoom into it. Same outline-to-zoom as the 2D right-drag, on a different button so right-drag stays camera orbit. Esc cancels before release. |

---

## 9. Render Knobs

| Knob | Sane range | Notes |
|---|---|---|
| Iterations | 4 – 16 | DE inner-loop count |
| Max steps | 48 – 256 | Raymarch step cap |
| Bailout | 2 – 16 | `|z|` escape threshold |
| Epsilon | 0.0005 – 0.005 | Surface hit threshold |
| Jac h | 1e-5 – 1e-3 | Numerical-DE perturbation |
| Cull r | 1.5 – 8 | Bounding-sphere radius |

Cull radius gates ray entry — rays missing the bounding sphere render the sky color directly (zero march cost). Default 2.0 fits canonical Mandelbulb; Mandelbox needs 4–8.

---

## 10. Param Bank

Add arbitrary scalar params with **+ Param** on the Params tab. Each row: the name (click to
rename), a slider from Min to Max, the value (typeable, may go past the ends) and **⋯** (Min, Max,
Remove).

In the equation, use each param by its name (a real):

```bulb
// Params: k = 2.0, twist = 0.3, freq = 4.0
z^k + c + sin(z * freq) * twist
```

Changing a value (dragging its slider) re-renders without a recompile. Changing a NAME / adding /
removing triggers a recompile.

---

## 11. Animation (global t)

The **t** timeline (under the render when docked; *Animation (t)* otherwise) plays a continuously
increasing clock `t` (seconds × Speed); drag its slider to scrub (0 … the loop length, or 0 … 10 s
with no loop).

Use it by name in the equation:

```bulb
z^(4 + 2*sin(t)) + c
```

▶ starts (~30 Hz updates). ▮ pauses. Speed multiplies the per-tick delta. Setting `t` manually fires a render.

---

## 12. Julia Mode

Tick **Enable (fix c)** in the Julia group to replace the per-pixel `c` with a single user-supplied constant for EVERY iteration. With the render docked, **Julia c** on the picture has a pad to drag it.

| Field | Vec3 mode | Quat mode |
|---|---|---|
| c.X | active | active |
| c.Y | active | active |
| c.Z | active | active |
| c.W | disabled | active |

The pixel coordinate still drives the raymarch position; only the iteration's `c` is overridden. Produces a 3D (or 4D-sliced) Julia set.

---

## 13. Color Drivers

Selects what the IColorMap receives as input per pixel.

| Driver | Input |
|---|---|
| StepDepth | Number of march steps before hit. Highlights silhouette depth. Default. |
| OrbitTrap | Min distance from orbit to user-set trap point (tx, ty, tz). Reveals tendrils. |
| EscapeAngle | atan2 of escape vector projected onto user-chosen axis. Highlights spirals. |
| FinalMagnitude | log(|z|) at escape. Smooth gradient. |
| IterComponent | Specific axis of final iterate (X/Y/Z). Anisotropic. |
| Normal | Surface normal mapped to RGB. Pure shading debug; no palette involved. |

**OrbitTrap** leaves out the start of the orbit unless Julia mode is on (#2385). Without Julia mode
every orbit starts at 0, and 0 is also the default trap point: the nearest distance was 0
everywhere, and the bulb had one flat colour. Bulbs saved earlier with this driver can look
different now. In Julia mode the start is the surface point itself, and it counts; a map without
`c` is always drawn that way.

**FinalMagnitude** is `32 × |z|`, capped at 255, for the last iterate that was tested. A map that
overshoots, such as `z^8 + c`, is over the cap everywhere and gets one colour; use it for maps that
stay bounded.

All six drivers run on the GPU (#1202); before, the four that read the orbit (OrbitTrap, EscapeAngle,
FinalMagnitude, IterComponent) put the frame on the CPU, and the status bar said `[CPU: colour driver]`.

---

## 14. Chain Editor

The **Chain** tab of the code pane holds the chain. When it has ≥ 1 step, the Step equation is **ignored** (the tab says *n steps · overrides Step*). Each chain step:

| Field | Purpose |
|---|---|
| Output name | A name later steps can use for this step's value (a vec, or a quat in Quat mode). |
| Source | A step equation — the same language as the single editor. |

Steps run sequentially per iteration; the LAST step's output becomes the new `z`. Earlier outputs are visible to later steps.

```
Step 1   name = pre
         source = rot(z, vec(0, 1, 0), t)

Step 2   name = sq
         source = pre^8 + c
```

Editing a step re-renders shortly after you stop typing, like the source box. A parse error names the step (`Step 2 (sq): Unknown function 'sni' at line 1, col 1. Did you mean 'sin'?`), and **Apply fix (Ctrl+Period)** edits that step. In code view the error is underlined in that step's box, and completion offers the chain's output names.

Delete every chain row to revert to the single-editor flow.

### 14.1 Hybrid primitives (Mandelbulber-style)

Two toolbar buttons make composing 3D hybrids one click:

| Button | Action |
|---|---|
| **+ Primitive ▾** | Appends one named fold/power step to the chain. Built-in options: Mandelbox fold (box+sphere+scale), KIFS Menger fold, KIFS Sierpinski tetra fold, Mandelbulb power — plus any of your own equations promoted to the list (see below). |
| **Hybrid ▾** | Replaces the chain with a worked-example two-step hybrid: Mandelbox + Mandelbulb, or Menger + Mandelbulb. |

Each primitive is plain `Vec3` source you can edit after dropping it in — change the box-fold limit, the sphere-fold radii, the Mandelbulb power, or the KIFS scale to taste. Output names auto-uniquify on insertion so duplicate primitives compose cleanly.

**Promote your own equation to a primitive (#535).** Select a saved single-source equation, then tick **⋯ ▸ Promote to primitive list**. It then appears in the **+ Primitive ▾** menu (below the built-ins) so you can drop it into any chain. The editor validates suitability first — the equation must be single-source (not itself a chain), must parse, and must reference `z` so it can compose with the prior step. A chain-bearing entry disables the checkbox. Any saved KIFS scale is carried over, so a promoted fold still auto-engages the scalar-KIFS DE when inserted.

The two built-in hybrid examples (`Hybrid: Mandelbox + Mandelbulb` and `Hybrid: Menger + Mandelbulb`) are also seeded in the saved-equation dropdown, so you can recall them by name later.

---

## 15. Save / Load / Promote

Saved bulbs persist to `%APPDATA%\FracturingFog\userbulbs.json`.

**Save** is in the header; the rest is in the header's **⋯** menu (#2069).

| Button | Action |
|---|---|
| Save | Stores the current editor text under the typed name. Overwrite confirmation if name exists (v0.6.2+). |
| ⋯ ▸ Delete | Removes the selected saved entry. |
| ⋯ ▸ Import… | Reads a single-entry `.fbulb` JSON file. Renames on name collision. |
| ⋯ ▸ Import .frag… | Takes the fractal, the controls and a preset of a Fragmentarium script (§15.1). |
| ⋯ ▸ Import .frag controls only… | The same without the script's code: your equation stays (§15.1). |
| ⋯ ▸ Export… | Writes the selected entry to a `.fbulb` JSON. |
| ⋯ ▸ Promote to fractal list | When ticked, the saved bulb appears in the toolbar Type picker (under **User code**) as a first-class option. |

10 default presets ship pre-seeded on first run. Delete / edit / re-save freely.

### 15.1 Fragmentarium scripts (.frag)

[Fragmentarium](https://github.com/Syntopia/Fragmentarium) (Mikael Hvidtfeldt Christensen, Syntopia)
and its continuation [FragM](https://github.com/3Dickulus/FragM) keep a fractal's controls and its
saved views inside the script. **⋯ ▸ Import .frag…** (#2230, #2231) reads the script and sets up the
User Bulb with it: the script's distance function becomes the equation, its sliders become parameters,
and a preset's camera, light and quality become FF's own settings.

1. **⋯ ▸ Import .frag…** and choose the script. The script's default preset (the one whose name
   starts with *Default*, else the first) is applied at once, and the view goes back to no pan and
   zoom 1, which is what the script's camera is given for.
2. Pick another preset in the panel that opens under the header. Each choice starts again from
   the script's own defaults. If you changed the equation after the import, your text stays and only
   the preset's values come in.
3. Read the report in the panel. Every value of the script and the preset has a line: **applied**,
   **approximate** (with what differs), **parameter**, or in yellow **not imported** (with the
   reason). **Close** hides the panel and keeps the settings.

The file is only read. Nothing in it runs, and the files it includes are not opened; an `#include`
of a stock raytracer only tells FF which standard controls the script has. A file over 4 MB is refused.

**The distance function (#2231).** FF looks for `float DE(vec3 pos)`, finds its loop and writes it as
the three texts of the User Bulb: the step (what one pass does to the point), the DE body (what it does
to the derivative) and the distance body (what the function returns). These settings go with them:

| In the script | In FF |
|---|---|
| Number of passes (`i < Iterations`) | **Iterations**. The control itself is not a parameter then: use FF's setting. |
| `if (r > Bailout) break;` or the same test in the loop's condition | **\|z\| max**, for the values of the preset |
| `Julia ? JuliaC : pos` | **Julia mode** and its constant |
| `return ... /dr;` after the loop | **Distance at the end** on |
| `d = min(d, ...)` in the loop, `return d;` | **Distance at the end** off: the smallest distance of all steps |
| `FudgeFactor` | **DE multiplier**, with the same meaning |

DE mode becomes **NonEscaping**, which uses exactly these texts and runs on the CPU. All sliders of
the script that the distance uses go on working, because the texts use them by name. For a box or a
kaleidoscopic IFS you can set DE mode to **Numerical** afterwards: the same step, on the graphics card if
the backend allows it, with a softer surface. A bulb written with angles (`acos(z.z/r)`) needs
NonEscaping, because the other modes start its orbit at 0, where it has no angle. The first lines
of the step name the script and repeat its `#info` lines, so the author's name stays with the code
when you save the bulb.

FF then compares the two: it runs the script's function and the translation at 200 points around the
fractal, and the report's **DE** line says at how many the distance is the same. *The same distance at
all 200 test points* means that you see the script's own fractal. *Approximate* comes with the reason,
usually a loop that is left in the middle of a pass, where FF tests the length after the step.

**What can be translated.** `float`, `int`, `bool`, `vec2` to `vec4` and matrices; `if`, `? :`,
`for` and `while`; the script's own functions, also with `inout` parameters; `#define` constants,
globals and `init()`; swizzles; the usual GLSL functions; and `rotationMatrix3`, `rotationMatrix`,
`rotationMatrixXYZ`, `scale4` and `translate` of Fragmentarium's `MathUtils.frag`. The loop may carry
one point and one number from pass to pass, which covers escape-time bulbs, boxes and kaleidoscopic
IFS. A `vec4` whose `w` is the derivative counts as that point and number.

**What cannot.** The import then keeps the equation you had, takes the controls and the preset, and the
**DE** line gives the script's line and the reason:

| Message | Meaning |
|---|---|
| *DE has no loop* | One fixed shape. A User Bulb repeats a step. |
| *the loop changes more than one point* | It carries a second point, for example a dual-number derivative or the point of the pass before. |
| *the loop carries more than a point and one number* | For example a quaternion together with its derivative. |
| *the next point depends on ...* | The step of a User Bulb sees the point, not the number beside it. A full quaternion ends here too: write its step yourself in Quat mode, where DE mode Analytic finds the derivative (§6). |
| *a second loop* | Two loops one after the other. A loop with a fixed number of passes inside the main one is fine. |
| *neither GLSL that can be translated nor a function of the script* | The function comes from an included file, which FF does not open. Copy it into the script. |
| *a uniform without a control* | The program gives it a value, so FF has none. |
| *the array ...*, *the type ...*, *the statement ...* | Arrays, structures, textures, `do`, `switch` and bit operators are left out. |
| *within 5 % of the script's at only ... points* | The translation did not agree with the script, so it is not used. |

To bring in only the sliders and the preset, use **⋯ ▸ Import .frag controls only…**. Your equation, DE
mode and Julia settings stay. That is the way for a script that cannot be translated, or when you have
a saved bulb of the same fractal.

**The script's own controls** become parameters with their range, sorted by their group (shown
beside the range, under the slider). A checkbox becomes 0 or 1. A vector `Offset` becomes `OffsetX`, `OffsetY`,
`OffsetZ`; a colour `Tint` becomes `TintR`, `TintG`, `TintB`. A name the bulb language uses itself
(`z`, `c`, `n`, `t`, `dr`, `de`, `offset`, `pi`, …) gets an underscore: `z_`. An existing parameter of
the same name takes the script's value and range. With a translated script the list holds only what its
distance uses; with *controls only* every control comes in and your other parameters stay. A
whole-number control called `Iterations` sets **Iter**.

**The stock controls** go to these settings:

| Fragmentarium | FF | Notes |
|---|---|---|
| `Eye`, `Target`, `Up` | Camera orbit, look-at point, roll | The same view. Straight up or down is off by 0.0001 radian. |
| `FOV` | Field of view | `2 atan(FOV)`: Fragmentarium's number is the tangent of half the angle. |
| `FocalPlane`, `Aperture` | Depth of field: focus distance, aperture | FF blurs after the render, Fragmentarium moves the rays. |
| `Detail` | Epsilon and **Adaptive detail** | `10^Detail` times the distance, as in the script. |
| `MaxRaySteps` | Max steps | Up to 512. A lower number than FF's own 96 is not taken: a ray that runs out of steps shows the background. |
| `FudgeFactor` | DE multiplier | Used by the NonEscaping estimator only. |
| `BoundingSphere` | Cull radius | |
| `SpotLight`, `SpotLightDir` | Light 1 | |
| `CamLight` | Light 2 | Shines from the imported camera. It does not follow the camera when you move it. |
| `CamLightMin` | Ambient light | |
| `AO` | Ambient occlusion strength | FF's steps have another length, and the occlusion is black. |
| `Specular`, `SpecularExp` | Specular strength, roughness | Roughness is `(2 / (n + 2))^(1/4)` for exponent `n`. FF's highlight has a softer edge. |
| `HardShadow`, `ShadowSoft` | Shadow steps, softness | Softness is `ShadowSoft` squared. |
| `Fog` | Fog density | Equal at the look-at point; FF's fog is stronger before it and weaker behind it. |
| `Reflection` | Reflection strength | |
| `BackgroundColor` | Both sky colours, shown behind the bulb | |

**Not imported:** orbit-trap colours (`BaseColor`, `OrbitStrength`, `X`, `Y`, `Z`, `R`, `CycleColors`,
`Cycles`, and what the code writes to `orbitTrap`; choose a theme and a colour driver, §13), `Glow`, the floor, the 360-degree camera, dithering,
tone mapping and the other picture controls. They are listed in the report.

**Keeping the result.** Save it as a **region** to keep the whole look. **Save** in this dialog keeps
the equation, parameters, camera and quality, but not the light colours, fog and background, which
belong to **Lighting & FX**.

**Headless:** `--frag-import FILE` with `--frag-preset NAME` does the same; with `--equation` or
`--equation-source` it takes the controls only (see
[Capture Guide](Capture-Guide.md#fragmentarium-scripts-2230)); the report goes to the log. The Command
builder does not need the script: after an import it writes the settings themselves.

---

## 16. Mesh Export (OBJ / STL)

On the **Export** tab, click **Export mesh (OBJ)…** to sample the DE field on a uniform N³ grid inside a cube of side `2·Range` centred at origin and extract the surface with **marching cubes** (interpolated triangles, not blocky voxels). Choose the format in the save dialog: `.obj` (ASCII, smooth per-vertex normals), `.stl` (binary, faceted), `.glb` (glTF), `.ply` or `.3mf`. All but STL carry the bulb's colours.

The export runs on a **background thread** — the app stays responsive. A status-bar chip reads **"Exporting mesh…"** with a **Cancel** button; cancelling aborts the run and leaves any existing file untouched (no half-written stub). The export + Auto buttons disable while a run is in flight, so you can't launch two at once.

### 16.1 Export knobs

The knobs sit on their own row beneath the export button:

| Knob | Range | Default | What it does |
|---|---:|---:|---|
| **Grid** | 16 – 512 | 96 | Marching-cubes resolution per axis. Cost ~N³ DE evaluations (sampling is parallelised across CPU cores). Finer grid = more detail **and** smaller cells, which also tightens the fraction-mode Iso band. 256–384 for a detailed mesh. |
| **Range** | 0.25 – 64 | 2.0 | Object-space half-extent of the sampled cube. Must **enclose** the fractal — too small clips it; too large wastes resolution and can leave the mesh open where the surface exits the cube face. |
| **Auto** | — | — | Probes the DE along 64 rays from the centre, finds the fractal's extent, and sets **Range** to enclose it with a 20% margin. Use it first — removes the guess-and-clip loop and prevents boundary holes. |
| **Iso** | 0.005 – 2 | 0.5 | Iso-surface level. With **abs off** it is a *fraction of the cell size* (`iso = step·Iso`); the default 0.5 sits a half-cell **outside** the true surface, so at coarse grids thin filaments inflate into fat tubes and gaps fuse into a ball. Lower toward **0.1–0.25** to hug the surface and keep filament detail; raise it to bridge gaps if the mesh comes out shattered. |
| **abs** | on/off | off | When on, **Iso** is an *absolute object-space distance* (grid-independent). Set the surface level once and change Grid freely without re-tuning Iso. |
| **SS** | 1 – 4 | 1 | Supersampling. Box-averages an `s×s×s` stencil of DE samples per grid corner, antialiasing sub-cell filaments into **continuous arms** instead of broken tubes/dots. Cost is ~`s³×`, so keep it **1 at Grid ≥ 256** and reserve **2 for Grid ≤ 192**. |
| **Crease°** | 5 – 180 | 180 | Normal-smoothing threshold. 180 smooths **everything** (rounds off Mandelbox-style facets). Lower it (~**30**) to keep hard edges crisp — faces meeting at a sharper angle than this split into separate normals, so facets stay sharp while curved bulb arms still smooth. |
| **Colour** | on/off | on | Writes a colour per vertex (#275): the colour driver and theme of the view, without lights or shadows. See 16.5. |
| **Pieces ≥** | 0 – 10,000,000 | 0 | Leaves out loose pieces with fewer triangles than this (#274). 0 keeps every piece. A numerical distance estimate is noisy, and the noise makes small shells and bits of tube away from the body; try **200**. The largest piece is always written, whatever the number. |
| **Largest only** | on/off | off | Writes only the piece with the most triangles. A closed hollow inside the body is a piece of its own, so it is filled. |

DE **quality** (Iterations, Jac h, DE mode) comes from the **Render** knobs above — the export DE is the same kernel as the render. All export knobs (Grid, Range, Iso, abs, SS, Crease°, Colour, Pieces ≥, Largest only) **persist** with a saved bulb, along with the Render Iterations / Jac h.

### 16.2 Getting a detailed mesh (not a blob)

The exported mesh is only as good as the distance estimate:

- **DE mode → Analytic** (or Auto). The analytic running-derivative DE is exact and meshes crisply. The **numerical** Jacobian is an approximation — it renders acceptably but marching-cubes turns it into a soft blob. Analytic engages for recognised power maps (`z^N + c`, `triplex(z, N) + c`, the square triplex, and the quaternion square in Quat mode — §19.2).
- **Quaternion fractals → Axis Mode = Quat + Julia mode.** The *Quaternion Julia* saved preset sets these automatically; a `z*z + c` in Quat mode meshes like the built-in Quaternion Julia fractal type.
- **KIFS folds (Menger / Sierpinski / Mandelbox / kaleidoscopic) → set KIFS Scale** (3 for Menger, 2 for Sierpinski/Mandelbox). Inserting a fold primitive or loading a fold hybrid now sets this for you. Without it the numerical DE cannot cross the fold discontinuities and export yields **zero triangles**.
- **Raise Iterations** for geometry — the render default (8) is low; try 14–16 for export.
- **Drop Iso** — the single biggest lever against the "ball with tubes" look. Pair it with a higher Grid.

### 16.3 Recommended recipes

| Goal | Auto | Grid | Iso | SS | Crease° | Also |
|---|:--:|--:|--:|--:|--:|---|
| **Fast preview** | ✓ | 160 | 0.15 | 1 | 180 | — |
| **Detailed organic bulb** | ✓ | 320–384 | 0.12 | 1 | 180 | Iter 14–16, Jac h 1e-5, DE Analytic |
| **Filament close-up** | ✓ | 160–192 | 0.12 | 2 | 180 | SS antialiases thin arms |
| **Faceted hybrid** (Mandelbox + bulb) | ✓ | 256 | 0.15 | 1 | 30 | keeps box facets crisp |
| **3-D print (solid)** | ✓ | 192–256 | 0.30+ | 1 | 60 | higher Iso fuses thin filaments into a printable solid |

> **Reality check.** User Bulb is a general interpreter — for an *arbitrary* equation it can only estimate the DE numerically, so its mesh is inherently softer than a hand-written analytic calculator. For a faithful mesh of a *known* fractal (Quaternion Julia/Mandelbrot, Mandelbulb, Mandelbox, KIFS), prefer that concrete **Fractal Type**, whose exact DE meshes at full detail.

### 16.4 Mesh export troubleshooting

| Symptom | Cause | Fix |
|---|---|---|
| **Ball with tubes / cones** sticking out the ends | Iso too high for the grid — the half-cell offset inflates filaments and fuses gaps | Lower **Iso** to 0.1–0.2 and raise **Grid**; keep **SS 1** |
| **Blobby / soft**, no fine detail | Numerical DE + low iterations smooth the field | **DE mode → Analytic**, **Iterations 14–16**, **Jac h 1e-5** |
| **Broken filaments / dotty arms** | Sub-cell aliasing — arms thinner than a cell get point-sampled away | Raise **SS** to 2 (drop Grid to keep cost sane), or raise **Grid** |
| **Box facets look rounded** | Crease smoothing averages across the hard edges | Set **Crease° ~30** |
| **0 triangles exported** | Range doesn't enclose the set, or a fold needs its scale | Click **Auto**; for folds set **KIFS Scale** (3 Menger, 2 Sierpinski/Mandelbox) |
| **Mesh has holes / not watertight** | The surface reaches the cube face and marching cubes leaves it open | Click **Auto** (adds margin), or raise **Range** |
| **Floating bits around the body** | Noise of the numerical DE crosses the surface level | **Pieces ≥** 200 or **Largest only**; the export message says how much was left out |
| **Shattered / disconnected shell** | Iso so low the surface falls between grid cells | Raise **Iso** slightly, or raise **Grid**; turn **abs** on for a grid-independent level |
| **Export hangs / very slow** | Grid×SS is huge (millions of DE evals × s³) | Lower **Grid** or **SS**, or hit **Cancel**; use **SS 1** at Grid ≥ 256 |
| **File enormous** | High Grid (and Crease° < 180 splits extra vertices) | Lower **Grid**; export `.stl` if you don't need smooth normals |
| **Mesh comes in grey** | The program ignores colours in that format, or the file is STL | Turn on vertex colours in the program's viewport or material, or use `.glb` / `.ply` |

### 16.5 Colours in the mesh

With **Colour** on, each vertex gets what the colour driver and theme give at that point of the
surface, unlit. A vertex sits a fraction of a cell outside the surface, so its colour is taken
where a ray straight down would have landed. **Step + depth** counts the steps and distance of a
camera ray, which a mesh does not have; it uses the **orbit trap** instead (how near the orbit
comes to the trap point, not counting its start).

- **OBJ** writes `v x y z r g b` with the colour from 0 to 1. That is a common extension, not part of
  the format: Blender and MeshLab read it, and most other programs use the first three numbers.
- **glTF**, **PLY** and **3MF** have a place for it. **STL** has none.
- The **Export mesh** button of the other 3D types colours its OBJ files the same way, with that
  type's orbit trap where it has one.

A bulb whose map does not use `c` (a pure fold such as *Menger sponge step*) now exports the shape
it draws; before (#2384) its mesh was empty.

---

## 17. Example Gallery

Each example: the step equation + a suggested config. Paste into the editor (or save).

### 1. Square Triplex (default — fast 3D Mandelbrot)

```bulb
vec(z.x*z.x - z.y*z.y - z.z*z.z,
    2*z.x*z.y,
    2*z.x*z.z) + c
```

Config: Vec3 / Auto DE / Iter 8 / Bailout 4 / Steps 96 / Eps 0.0015 / Cull 2.0.

### 2. Mandelbulb p=8 (GPU-friendly)

```bulb
z^8 + c
```

Config: Vec3 / GPU / Auto DE / Iter 8 / Bailout 2 / Eps 0.0008 / Cull 1.5.

### 3. Power-12 Ridged Bulb

```bulb
z^12 + c
```

Config: Iter 10 / Steps 160 / Eps 0.0006 / AO 4 / Fog 0.08.

### 4. Animated Breathing Bulb

*Details: [User Bulb 3D → Animation (global t)](../Help/library/authoring/user-bulb-3d.md#animation-global-t); [User Bulb 3D → Examples — Starting Points](../Help/library/authoring/user-bulb-3d.md#examples--starting-points).*

### 5. Quartic + Sin Perturbation

```bulb
z^4 + sin(z) * 0.5 + c
```

Power escapes + bounded sin adds texture. Color driver OrbitTrap (0,0,0) highlights folds.

### 6. Abs-Bulb p=8 (Burning-Ship 3D)

```bulb
abs(z)^8 + c
```

Flat-top + sharp ridges.

### 7. Mandelbox

```bulb
var v = spherefold(boxfold(z, 1.0), 0.5, 1.0);
v * 2.0 + c
```

Iter 12 / Bailout 16 / Eps 0.0006 / Jac h 1e-3 / Cull 6.0 / Distance 8 / AO 6 / Fog 0.15.

The saved **Mandelbox** example carries its own settings (#2316): Iter 16 / Bailout 100 / Cull 8.5 /
Distance 18 / KIFS scale 2. The scale-2 box reaches about 7.7 from the centre, so a smaller cull
radius cuts it to a ball with the box showing on it; with too few iterations or too low a bailout,
outside points never escape and the render stops on the cull sphere.

### 8. Quaternion Julia

```bulb
z * z + c
```

Algebra Quat / Slice W 0.3 / Julia ON / c=(-0.2, 0.4, -0.4, 0.0).

Swap `z * z` for any quaternion function from §3 to explore relatives: `qpow(z, 3)` (cubic), `qsin(z * z)` (transcendental), `qexp(z) * 0.5` (exponential map). With DE mode **Analytic**, `z * z + c` uses the exact quaternion distance estimate, and so do `qpow(z, 3) + c` and every other polynomial (§6).

### 9. Vec3 Julia (3D triplex with fixed c)

*Details: [User Bulb 3D → Examples — Starting Points](../Help/library/authoring/user-bulb-3d.md#examples--starting-points).*

### 10. Rotated-Triplex Helix

*Details: [User Bulb 3D → Examples — Starting Points](../Help/library/authoring/user-bulb-3d.md#examples--starting-points).*

### 11. Periodic Kaleido

*Details: [User Bulb 3D → Examples — Starting Points](../Help/library/authoring/user-bulb-3d.md#examples--starting-points).*

### 12. Cross-Product Ribbons

*Details: [User Bulb 3D → Examples — Starting Points](../Help/library/authoring/user-bulb-3d.md#examples--starting-points).*

### 13. Two-Step Chain (Chain editor)

```
Step 1   name = a    source = z^8 + c
Step 2   name = b    source = a^4 + c
```

Last step's output is new z. Swap powers (8/3, 12/6) to morph.

### 14. Parametric Twist-Bulb (named params)

Params: p=8 / k=0.3 / freq=4.

```bulb
var v = z^p;
var twist = sin(z * freq) * k;
v + c + twist
```

Drag sliders to morph live (no recompile).

### 15. Amazing Octahedron (running shell DE)

DE = NonEscaping, Iterations 30, DE mult 0.5, Clamp 0. Params: Scale=1 / Fold=0.56 / MinR=1e-10 /
MaxR=1 / ShellRadius=0.32. Load it from the saved-bulb list, or paste the three boxes:

```bulb
let k = MaxR*MaxR/max(dot(z, z), MinR*MinR) in
boxfold(z*k, Fold)*Scale + c
```

DE body: `let k = MaxR*MaxR/max(dot(z, z), MinR*MinR) in abs(Scale)*k*dr + offset`

Distance body: `abs(length(z) - ShellRadius) / dr`

After Pupukuusikko's Amazing Octahedron, a variant of Tom Lowe's Amazing Box (see the
[bibliography](../Resources-Bibliography.md#pupukuusikko-amazing-octahedron)).

---

## 18. Pitfalls + Troubleshooting

**No-escape maps look blank.** Pure sin / cos / sinh that orbits forever never crosses bailout → DE meaningless → flat sphere or blank. Use Color driver = OrbitTrap or FinalMagnitude to visualise bounded maps.

**z₀ = 0 fixed points.** Any f with f(0,0) = 0 gives all-in-set when c=0 is centered. Enable Julia mode (fixes c) or rephrase the source so z₀ = 0 isn't a fixed point.

**Exploding maps.** `z^z`, double-exp grow to ∞ in 1–2 iterations. Drop Iterations to 2–4 / raise Bailout to 1e6 / rescale inputs.

**NaN / Inf.** `log` / `sqrt` of negatives, division by zero. Guard with `+ 1e-6` in denominators and `max(r, 1e-12)` before `log`.

**DE mode mismatch.** Analytic DE on non-triplex gives wrong surfaces. Use Auto (engine falls back to Numerical for unknown shapes) or pick Numerical explicitly.

**Tight Jac h on discontinuous maps.** Mandelbox-style folds have piecewise derivatives. Raise Jac h to 1e-3 for folds.

**Cull r too small.** Mandelbox extends beyond Cull r → bounding sphere clips silhouettes. Use 4–8 for Mandelbox; canonical bulbs are happy with 2.

**GPU backend fallback.** An equation the GPU route can't take falls back to CPU (§7). The status bar then shows `[CPU: reason]`, for example `[CPU: Vec3 numerical DE]` or `[CPU: Vec3 Julia]`. The perf HUD's `gpu` line has the full reason. A frame that did run on the GPU shows `[GPU]`.

**Perf.** Transcendental calls dominate the interpreter's cost. Prefer `x*x*x` over `pow(x, 3)`; name repeated sub-expressions with `let` / `var`.

**Black screen, no shape.** Check the status line (green ✓ vs a yellow error). Bump Bailout to 16. Drop Iterations to 4. Spin Camera Theta. Raise Cull r.

**Speckled normals / noisy shading.** Raise Jac h from 1e-4 → 1e-3. Drop Epsilon to 0.0005.

**""Melted"" soft edges.** Lower Epsilon to 0.0008. Raise Max steps to 192.

**Banding / tile boundaries.** DE mode may be wrong — force Numerical. Toggle re-compile (edit source and revert) to flush the temporal cache.

**Unbearably slow render.** Drop Iterations to 4, Max steps to 48 for exploration. Switch Backend → GPU (`z^N + c` gets the fastest kernel). Set SS back to 1. Resize window smaller.

---

## 19. Language Notes

The step language is described in §2–§4. This chapter collects the details that
matter when you go further: chains, the analytic-DE detector, limitations, and a
quaternion cookbook.

### 19.1 Chains

Each chain step is its own equation. Earlier steps' output names can be used in later steps.

```
step0 (output: folded)
    vec(abs(z.x), abs(z.y), abs(z.z))

step1 (output: out)
    triplex(folded, 8) + c
```

The above is a "Burning Bulb" variant — abs-fold each axis before the triplex power.

### 19.2 Analytic DE detection

When the equation compiles, its parse tree is walked to look for closed-form patterns the engine can render with a single trajectory instead of a four-trajectory numerical Jacobian. The detected pattern is shown in the **DE detect** badge (green when engaged, grey when numerical).

Currently recognised patterns:

| Pattern | Source shape | DE algorithm | Speedup |
|---|---|---|---|
| MandelbulbN | `triplex(z, K) + c` or `z^K + c` | Hubbard-Douady power-N | ~3-4× |
| Square | `vec(z.x*z.x - z.y*z.y - z.z*z.z, 2*z.x*z.y, 2*z.x*z.z) + c` | Hubbard-Douady N=2 | ~3-4× |
| Square (Quat mode) | `z*z + c`, `qmul(z, z) + c`, `qpow(z, 2) + c` or `z^2 + c` | exact quaternion DE, with DE mode = Analytic | crisp field |
| Quaternion polynomial (Quat mode) | any other polynomial in `z` and `c`, e.g. `z^3 - 0.5*z + c`; chains too | exact derivative along three axes, with DE mode = Analytic | ~2-9×, crisp field |

With DE mode Auto, a quaternion chain runs numerical; with Analytic it takes the exact distance when all its steps together are a polynomial.

### Limitations

- **No .NET** — only the built-in functions (§3) are in scope, which is what makes equations safe to share.
- **No plain transcendentals on a quaternion** — `sin`/`cos`/`exp`/`log`/`sqrt` are rejected on a quat (they would apply to four numbers, which is geometrically meaningless). Use `qsin`/`qcos`/… or project to a component first. `abs` is the exception (a per-axis fold).
- **GPU coverage is not total** — see §7.
- **C#-era bulbs** that the startup conversion couldn't translate stay editable but don't render until rewritten (#211).

### 19.3 Quaternion cookbook

Set **Algebra → Quat (4D)**, then paste any of these into the editor. Tick **Backend → GPU** for the speed-up; all of them are GPU-translatable. Use **Slice W** to slide through the 4-D set and **Julia → Enable (fix c)** where noted.

```bulb
// 1. Classic quaternion Julia — the "hello world" of 4-D fractals.
//    z * z is the Hamilton product; z^2 would mean the same thing here.
//    Julia ON, c = (-0.2, 0.4, -0.4, 0.0), Slice W ≈ 0.3.
z * z + c
```

```bulb
// 2. Cubic quaternion Mandelbrot — integer power uses the exact fast path.
qpow(z, 3) + c
```

```bulb
// 3. Transcendental quaternion — sine of the square. qsin is true quaternion
//    sine, NOT sin applied to four numbers. Read bounded maps like this with
//    Color driver = FinalMagnitude or OrbitTrap.
qsin(z * z) + c
```

```bulb
// 4. Fractional power — analytic exp(s·log q) branch. Non-integer exponent.
qpow(z, 2.5) + c
```

```bulb
// 5. Build a quaternion by hand and fold it. qvec order is (x, y, z, w).
let q = qvec(z.x, z.y, z.z, z.w * 0.5) in
qmul(q, q) + c
```

```bulb
// 6. Exponential map, damped so it stays in frame.
qexp(z) * 0.5 + c
```

> [!TIP]
> `z * z` and `qmul(z, z)` compile to the same kernel — pick whichever reads better. When you mix reals and quaternions (`qpow(z, 3)`, `qexp(z) * 0.5`) the real operands broadcast automatically, so you rarely need `qvec` unless you are assembling a quaternion from separate scalar parts.

---

*User Bulb 3D Guide · Fracturing Fog · © 2026*
