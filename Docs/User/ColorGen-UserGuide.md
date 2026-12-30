---
# Help.Topic keys that open this guide (#2093; moved here from Help/authoring/colorgen.md in #2226)
contexts: [form.colorgen]
---

# ColorGen — User Guide

ColorGen turns a short DSL program into a fully-functional algorithmic
colour theme. Every pixel's escape data is exposed as named inputs; the
DSL evaluates to a `Vec3` colour in `[0, 1]^3` and the runtime packs that
into ARGB.

**Apply** builds an **interpreted** colour map — the program is
parsed once and evaluated directly per pixel. There is **no compilation
step and no Roslyn/.NET code generation on the render path**, so it loads
instantly and is safe to share and open from other users' theme files.
**Generate via ColorGen** is the separate export path: it writes a
permanent C# file you can build into the app.

Open the editor from the render surface's **right-click → ColorGen
Editor…** menu.

> [!NOTE]
> ColorGen themes run on a pure interpreter (`InterpretedColorMap`). The
> older versions compiled each theme to a `.NET` assembly at runtime; that
> path was retired — nothing you type is ever compiled or executed as code.
> On the GPU, the same program is translated to an HLSL palette function
> (again, generated text, not compiled .NET), so GPU rendering is unaffected.

> Companion pages: [User Index](_Index.md) · [Color Theme Editor Guide](ColorThemeEditor-Guide.md)

![ColorGen editor — default seed DSL and live preview.](../Images/dialogs/colorgen-editor.png)

---

## A friendly tour

ColorGen is a tiny **programming language for palettes**. You write one short program; it produces
the same kind of theme the Color Theme Editor's *Gradient* / *Cycling* knobs produce, except you can
do things that no list of colour stops could ever express — like *"the colour depends on the angle
of the orbit at escape"* or *"every prime iteration count gets a different hue"*.

If you have written a CSS calc() expression, a Google Sheets formula, or a Discord-bot message
template, you already know enough to write a ColorGen palette.

Every program ends with `return <colour>;`. Everything before is up to you.

### The shortest possible palette

```cg
return rgb(1.0, 0.5, 0.0);
```

That is an orange palette. Every pixel is the same colour. Boring — but it *is* a valid theme, and
it loads. Useful for proving the editor works.

### A first useful palette — hue tracks escape speed

```cg
let h = smooth * 0.03;
let s = 0.85;
let v = isInSet > 0.5 ? 0.3 : 1.0;
return hsv(h, s, v);
```

What is happening:

| Line                                  | Plain meaning                                                                                  |
|---------------------------------------|-------------------------------------------------------------------------------------------------|
| `let h = smooth * 0.03;`              | Hue (`0..1`) = smoothed escape count, scaled so a full rainbow spans ~33 iterations.            |
| `let s = 0.85;`                       | Saturation a constant 85 % — colours are vivid but not eye-strain.                              |
| `let v = isInSet > 0.5 ? 0.3 : 1.0;`  | Inside the set, value is dim grey; outside, value is full brightness. Reads like Mathematica.   |
| `return hsv(h, s, v);`                | Final colour, expressed in HSV.                                                                 |

Click **Apply**. The render repaints with a rainbow that cycles every ~33 iterations.

### Worked example — "Match the colour to which direction the orbit escapes"

```cg
let angle = atan2(zi, zr);        // -pi .. +pi
let h     = (angle + 3.1415) / 6.2832;
let s     = 0.9;
let v     = isInSet > 0.5 ? 0.0 : 1.0;
return hsv(h, s, v);
```

The output is a *domain colouring*: the hue at each pixel matches the angle (argument) of the
final iterate. Pointing east is red, pointing north is green, west is cyan, south is purple. Try
it on Newton — the petals of each root get distinct hue zones automatically.

![PLACEHOLDER — Domain-colouring palette applied to the Newton fractal](../Images/_placeholders/placeholder.svg)

---

## 1. Quick start

In this guide **Compile & Load** is the **Apply** button of the editor (**Ctrl+Enter**), **Save…** is
**Save** or **Save as…**, and the **Theme name** is the **Name** under **Theme**. **Generate via ColorGen**
is in the **⋯** menu. With **Auto-apply** on, your edits are applied by themselves.

1. Open **ColorGen Editor…**.
2. Type a DSL program. The default seed:
   ```cg
   let h = smooth * 0.03;
   let s = 0.85;
   let v = isInSet > 0.5 ? 0.3 : 1.0;
   return hsv(h, s, v);
   ```
3. Set the **Theme name** and (optional) **Category** / **Description**.
4. **Compile & Load** — the live render switches to the new theme.
5. **Save…** to persist the source (under
   `%APPDATA%\FracturingFog\colorgen.json`).
6. **Generate via ColorGen** to emit a permanent class under
   `Models/ColorSchemes/Generated/{Name}Theme.cs` — rebuild to ship.

The editor enforces one rule: the program must end with **exactly one**
`return <vec3>;`. Use `rgb`, `hsv`, `hsl`, or `palette` to produce the
final vec3.

### The editor

| Part | What it does |
|------|--------------|
| **Name list** | Your saved themes. Choosing one opens it. The editor asks first when you have changes that are not saved. |
| **Save** (**Ctrl+S**) | Saves the theme. With another **Name** the saved theme is renamed, and the slideshows, scenes and workspaces that use it follow. A name that another saved theme has is refused. |
| **Save as…** | Saves a copy under a name you type. |
| **Revert** | Back to the theme as it was saved or opened. |
| **⋯** | **New theme**, **Generate via ColorGen**, **Delete…** and this guide. |
| **Auto-apply** | On: an edit goes to the render half a second after you stop typing. Off: edits are only checked, until you apply them. |
| **Apply** (**Ctrl+Enter**) | Puts the theme in the theme list and on the render. Older versions had *Compile & Load* here. |
| **Source** | The program. The **{ }** button turns on colours, line numbers, completion (**Ctrl+Space**) and a line about the name under the pointer. |
| **Problems** | What is wrong, with line and column. For a mistyped name **Apply fix** (**Ctrl+.**) puts the right one in. The render keeps the last theme that worked. |
| **Language** | Every input, constant and function with a line about it. |
| **Colours** | A strip with the colours of the theme by iteration, from 0 to 500. For a theme that reads the orbit or an outcome the strip has 0 for those, and says so. |
| **Theme** | **Name**, **Category** (pick one of the list or type a new one) and **Description**. |
| **Inputs** | **Trap shape** for the input `trap` (CPU only) and the **Out of bounds** colour, both described in [2.3](#23-inputs-read-only-built-ins). |

In a wide window the render is between the source and the settings; in a narrower one it has its own
window. Below 560 px the source and the settings take turns.

---

## 2. Language reference

### 2.1 Statements

```
let <name> = <expr>;       // bind a local (Scalar or Vec3)
return <vec3-expr>;        // last statement; must be Vec3
```

`let` names cannot shadow built-in inputs or constants. Comments use
`//` (line) or `/* … */` (block). The outcome inputs (#2261, ‖ in §2.3) are the
one exception, so that themes written before them keep working: `let time = …;`
is allowed, and from the next line on `time` is yours.

### 2.2 Types

| Type    | Meaning                  | Channel access |
|---------|--------------------------|----------------|
| Scalar  | `double`                 | n/a            |
| Vec3    | RGB triple, each `[0,1]` | `.r .g .b`     |

Binary `+ - * / % ^` auto-broadcast scalar↔vec3 (the result is Vec3
when either side is Vec3). Comparisons and logical ops require scalar
operands and yield `1.0` / `0.0`.

### 2.3 Inputs (read-only built-ins)

| Name        | Type   | Meaning                                              |
|-------------|--------|------------------------------------------------------|
| `smooth`    | scalar | Smooth iteration count at escape                     |
| `dist`      | scalar | Exterior distance estimate (0 inside set), in the same units as `pxScale` (see §3.6) |
| `iter`      | scalar | Iteration count at escape (or maxIter for in-set)    |
| `maxIter`   | scalar | Max iterations for this frame                       |
| `t`         | scalar | `smooth / maxIter` — convenience normalised [0, 1]   |
| `nx, ny`    | scalar | Surface-normal components in `[-1, 1]`               |
| `zr, zi`    | scalar | Final `z` at escape                                  |
| `dzr, dzi`  | scalar | Final `dz/dc` at escape (complex-plane units; for a theme that reads `pxScale`, in the same deep unit as `dist`, see §3.6) |
| `arg`       | scalar | `atan2(zi, zr)` (radians)                            |
| `mag`       | scalar | `hypot(zr, zi)` = `|z|`                              |
| `isInSet`   | scalar | `1.0` if `iter >= maxIter`, else `0.0`               |
| `pxScale`   | scalar | Width of one pixel (1.0 if unset), in complex-plane units; see §3.6 for themes that read it past zoom ~1e27 |
| `warp`      | scalar | How far the toolbar's Warp has turned, `0 … 1`; 0 when it is off. See §3.6a. CPU only (no GPU). |
| `trap`      | scalar | Orbit-trap distance measured against the **shape you pick under Trap shape** (same 20 shapes as the Color Theme Editor: Point, Cross, Circle, Line, Star, Square, Ring, Hyperbola, Lemniscate, Cardioid, DiagonalCross, Triangle, Hexagon, Heart, SineWave, Concentric, Grid, Pinwheel, PolarRose, GaussianPrime — the last at the built-in Gaussian Prime Trap's settings). Point (default) ⇒ identical to `trapMin`. †‡ |
| `trapMin`   | scalar | Orbit-trap distance: min `\|z_n\|` over the orbit (origin point-trap). †|
| `trapCross` | scalar | Orbit-trap distance to the nearer coordinate axis: min `min(\|Re\|,\|Im\|)`. †|
| `trapRing`  | scalar | Orbit-trap distance to a circle (r=0.3 at (-1,0)) — concentric ring filaments. †|
| `trapHyperbola` | scalar | Orbit-trap distance to the curve `\|Re·Im\|=1`. †|
| `trapHexagon` | scalar | Orbit-trap distance to a regular hexagon's edges. †|
| `stripeAvg` | scalar | Stripe average: mean of `0.5+0.5·sin(7·arg(z_n))` (classic SAC). †|
| `tiaAvg`    | scalar | Triangle-inequality average over the orbit. †|
| `curvature` | scalar | Mean `\|Δarg\|` between successive orbit segments (radians, ~`[0,π]`). †|
| `lyapunov`  | scalar | Mean `log\|2·z_n\|` — local divergence rate (unbounded; scale it). †|
| `gaussian`  | scalar | Mean distance to the nearest Gaussian integer (`~[0, 0.71]`). †|
| `expSmooth` | scalar | Mean `e^{−\|z_n\|}` (Kerry Mitchell) — weights orbits near the origin. †|
| `gateId`      | scalar | **Billiard** — index of the escape gate the trajectory left through (`0 … gateCount-1`); `-1` = trapped. §|
| `gateCount`   | scalar | **Billiard** — total number of escape gates this frame. §|
| `bounceCount` | scalar | **Billiard** — reflections before escape (or the bounce cap if trapped). §|
| `maxBounces`  | scalar | **Billiard** — bounce cap for the frame. §|
| `pathLength`  | scalar | **Billiard** — total path length travelled, normalised to ~`[0, 1]`. §|
| `waveIntensity` | scalar | **Wave** — intensity as a fraction of the largest possible, `[0, 1]` (Pair: I/N; Slit Cascade: \|A\|² over the on-axis peak; Talbot: \|ψ\|² over (Σ\|cₙ\|)²). ¶|
| `waveLevel`   | scalar | **Wave** — what the renderer's Intensity view shows, `[0, 1]`: log-scaled by the dynamic range on Slit Cascade and Talbot (0 = that many decades below the peak), linear (= `waveIntensity`) on the Pair. ¶|
| `wavePhase`   | scalar | **Wave** — phase of the summed amplitude, turns `[0, 1)`. ¶|
| `waveDeltaG`  | scalar | **Wave, Pair** — κ·(G_c − G_z): the cross-term phase of the two paths (radians); at γ = 0, ℓ = 0, N = 2 the intensity is ½(1 + (1 − η)·cos `waveDeltaG`). ¶|
| `waveDeltaTheta` | scalar | **Wave, Pair** — θ_c − θ_z, the external-angle difference, wrapped to `[−½, ½)` turns. ¶|
| `waveWhichPath`, `waveAngularMomentum`, `wavePaths` | scalar | **Wave, Pair** — the settings η, ℓ and N. ¶|
| `waveAlpha`, `waveFAlpha` | scalar | **Wave, Slit Cascade** — the pixel's Hölder exponent α and f(α) (as the α and f(α) views; 0 off the set). ¶|
| `waveAlphaMin`, `waveAlphaMax` | scalar | **Wave, Slit Cascade** — the cascade's α range, for `(waveAlpha − waveAlphaMin) / (waveAlphaMax − waveAlphaMin)`. ¶|
| `waveOnSet`   | scalar | **Wave, Slit Cascade** — `1` when the pixel lies on the aperture set, else `0`. ¶|
| `waveFirstChild`, `waveLastChild`, `waveChildren` | scalar | **Wave, Slit Cascade** — the child chosen at the first and the deepest level (`0 … waveChildren − 1`; `−1` off the set), and the number of children. ¶|
| `waveXi`, `waveZeta` | scalar | **Wave, Talbot** — the pixel's ξ (grating periods) and ζ (Talbot distances). ¶|
| `fate`, `fateCount` | scalar | **Outcome** — which outcome the trajectory reached (`0 … fateCount-1`; `-1` = none by the time limit or step cap), and how many the frame has. ‖|
| `time`        | scalar | **Outcome** — simulated time to that outcome (the time limit when there is none; the iteration number of a map; a black hole's extra light delay). ‖|
| `timeNorm`    | scalar | **Outcome** — `time` on a log scale, `[0, 1]`: 1 at the time limit. ‖|
| `steps`       | scalar | **Outcome** — accepted integrator steps. ‖|
| `classified`  | scalar | **Outcome, User System** — `1` when the fate came from the `classify` line at the time limit, else `0`. ‖|
| `s0` … `s7`, `stateCount` | scalar | **Outcome** — the final state (first eight variables, raw values) and how many variables there are. The order per type is in the table below. ‖|
| `m0` … `m7`   | scalar | **Outcome, User System** — the text's `monitor` lines, in order, at the final state. ‖|
| `energyDrift` | scalar | **Outcome, User System** — \|E_end − E_0\| / \|E_0\| of the `energy` line (`1` when it is not a number, `0` without an `energy` line). ‖|
| `rayDensity`  | scalar | **Billiard Rays** — how much ray length crosses the pixel, on a log scale, `[0, 1]`: 1 at the frame's densest pixel. ‖|
| `rayBounces`, `rayPath` | scalar | **Billiard Rays** — mean bounces (log scale) and mean path length of the pixel's rays, `[0, 1]`. ‖|
| `rayEntry`, `rayExit` | scalar | **Billiard Rays** — mean direction the rays came in and left with, as a fraction of a turn anticlockwise from +x. ‖|
| `rayGateShare` | scalar | **Billiard Rays** — how much of the pixel's ray length belongs to its dominant gate, `[0, 1]`. That gate is `fate`. ‖|
| `rayCrossings`, `rayCrossValue` | scalar | **Billiard Rays** — crossings in the pixel, and the mean of the value picked under **Crossing colour**. ‖|
| `rayDivergences`, `rayDivergeValue` | scalar | **Billiard Rays** — length of the parting legs in the pixel, in pixel widths, and the mean of the value picked under **Divergence colour**. ‖|
| `megno`, `fli`, `ftle` | scalar | **Outcome** — the chaos indicators (#2149), raw values: how fast launches next to each other part. `megno` is near 2 on regular motion and grows on chaotic motion; `fli` is the largest log growth, from 0 up; `ftle` is the growth per unit of time (negative when the gap shrank). A theme that reads one makes the trace two to four times as long. ‖|
| `ftleMax`     | scalar | **Outcome** — the fastest growth per unit of time over every direction in the picture (#2234); `0` where it was not measured. Traced on the CPU. ‖|
| `lyap1` … `lyap8`, `lyapSum` | scalar | **Outcome** — the Lyapunov exponents, largest first, and their sum over all the directions the motion has (#2234): above 0 launches part, below 0 they close in. `0` past the motion's last direction, `−1000000` for a direction a map folds away. Traced on the CPU; a theme that reads up to `lyap3` follows three directions, `lyapSum` all of them. ‖|
| `invariantDrift` | scalar | **Outcome, User System** — how far the text's `invariant` lines moved, the worst of them, over the size of their terms (#2234; `0` without one). ‖|
| `lagForward`, `lagBackward`, `lagSum` | scalar | **Outcome** — how much ground the orbit covers after the launch, before it, and both together, within *Window* (a Lagrangian descriptor, #2263). It grows with the window: divide it, or take `log`. `0` for a type that has none; a map has no backward part. For Hénon-Heiles, Three-Body, User Potential, User Hamiltonian and User System. ‖|

> **† Orbit inputs (F15).** These read the *whole orbit*, not just the
> escape point, so a program using any of them is rendered on the CPU
> orbit-sampling path. Both *Compile & Load* and *Generate via ColorGen* (C#
> export) support them — the exported class implements `IOrbitAwareColorMap` and
> samples the orbit itself. The one remaining caveat is the **GPU palette**: the
> escape-only shader can't compute these, so an orbit theme always renders on the
> CPU. Best on shallow zoom, like the built-in Orbit Trap / Stripe themes.
>
> **‡ `trap` (selectable shape, #611).** The **Trap shape** dropdown in the
> ColorGen editor picks the SDF the `trap` input is measured against — the same
> 20-shape list as the Color Theme Editor. The choice is saved with the theme.
> `trap` with the default **Point** shape is exactly `trapMin`. Because the 14
> non-legacy shapes have no GPU shader yet, a program using `trap` always renders
> on the CPU, and **C# export (*Generate via ColorGen*) of a `trap` theme is not
> supported yet** — use *Compile & Load* to render it live, or the fixed-shape
> inputs (`trapMin` / `trapCross` / `trapRing` / `trapHyperbola` / `trapHexagon`)
> when you need C# export.

> **§ Billiard inputs (#633).** These describe the outcome of a **Chaotic
> Billiard** trajectory — which escape gate it left through (`gateId`, `-1` when
> trapped), how many `bounceCount` reflections it took, and its `pathLength`.
> They are meaningful **only** for the Chaotic Billiard fractal; on any other
> fractal they read `0`. A program using any billiard input renders on the CPU
> interpreter path (there is no GPU/HLSL or escape-time representation for a
> billiard pixel), so **C# export (*Generate via ColorGen*) of a billiard theme
> is not supported** — use *Apply* to render it live and save it to your
> library. This mirrors the hand-written *Billiard - …* themes in the Color
> Theme Editor, but lets you author the mapping in the DSL.

> **¶ Wave inputs (#1593).** These are the per-pixel quantities of the three
> double-slit renderers: **Julibrot Pair** (on the *Path Interference* and *Path
> Interference Phase* fields), **Slit Cascade** and **Talbot Carpet** (on every
> view the theme colours: Intensity, Phase, and on the cascade Aperture, α and
> f(α)). The views that paint their own colours keep them: Domain, white light and
> Detections. Inputs a renderer doesn't have read `0`, and on any other fractal
> they all read `0`. A wave theme sees **every** pixel of those views, including
> the ones below the dynamic range (`waveLevel` = 0), so it decides how dark
> they are. The Relief 3D height still follows the view, not the theme. On the
> Slit Cascade every input is evaluated at the pixel's own coordinates, so a
> theme can mix the far field (`waveIntensity`, `wavePhase`) with the aperture
> (`waveAlpha`, `waveOnSet`); only the inputs the program uses are computed. Like
> the billiard inputs, wave themes run on the CPU interpreter only: no GPU
> palette and no C# export (*Generate via ColorGen* refuses them). Details:
> [DoubleSlit-Guide.md §5](DoubleSlit-Guide.md#5-your-own-colourings-colorgen).

> **‖ Outcome inputs (#2261).** Every physics type traces one trajectory per
> pixel and ends with an *outcome*: which fate it met, when, after how many
> steps and in what state. These inputs hand that to a theme. They work on User
> System, User System Volume, User Hamiltonian, User Potential, Hénon-Heiles
> Basins, Three-Body Basins, Spinning Binaries, Mixmaster Universe, Magnetised
> Black Hole, Black Hole Shadows and the fates view of Black Hole and Ring. On
> **Chaotic Billiard** and **Wada Mirror Spheres** `fate` is `gateId`, `steps`
> is `bounceCount` and `timeNorm` is `pathLength`. On any other fractal they
> read `0`.
>
> An outcome theme colours every launch itself, so it replaces the type's own
> colouring: the no-fate colour, *Shade by time*, *Colour by* and the hue = fate
> shading are not applied on top. (The starry sky of Black Hole Shadows still
> shows through where rays escape.) Points that are no launch at all keep the
> type's own colour.
>
> The final state per type:
>
> | Type | `s0 …` |
> |------|--------|
> | User System | the `state` line's variables, in order |
> | User Hamiltonian | the positions, then the momenta |
> | User Potential | x, y, vx, vy |
> | Hénon-Heiles Basins | x, y, px, py |
> | Three-Body Basins | x, y, vx, vy (Lagrange view: the point it converged to, x, y) |
> | Spinning Binaries | separation x, y, z, velocity x, y, z, first spin x, y |
> | Mixmaster Universe | ln a, ln b, ln c, then their rates |
> | Magnetised Black Hole | ρ, θ, pρ, pθ |
> | Black Hole and Ring | ρ, z, their rates u^ρ and u^z, Λ |
> | Black Hole Shadows | the ray's x, y, z, then its momentum |
>
> **Billiard Rays (#1525)** has no single outcome per pixel: many rays cross it.
> The `ray…` inputs are averages over those rays, each weighted by its length
> inside the pixel, on the scale the matching **Colour by** choice uses. `fate` is
> the gate with the most ray length in the pixel (`-1` when trapped rays have
> more), `fateCount` the number of gates and `timeNorm` is `rayPath`; the other
> outcome inputs read `0`. The theme takes the place of **Colour by**, and its
> colour is faded by the density as usual. A theme that reads `rayDensity`, a
> crossing or a divergence input is not faded: it paints the whole pixel, so it
> can turn the density into brightness its own way. Crossings and divergences
> are found in every **Draw** mode for a theme that reads them; the density and
> the averages come from the rays the mode draws (`Crossings` and `Divergence`
> draw none). Pixels no ray reaches keep the background. On any other fractal
> the `ray…` inputs read `0`.
>
> The chaos indicators read `0` on Black Hole Shadows, the Lagrange view of
> Three-Body Basins and a user system whose extra equations are too large
> ([Chaos indicators](../Help/guide/chaos-indicators.md)).
>
> On **User System Volume** a cell of the volume keeps only its fate and time, so
> `steps`, `s0…`, `m0…`, `energyDrift` and the chaos indicators read `0` there; the flat User System
> picture has them all. Outcome themes run on the CPU interpreter only (no GPU
> palette, no C# export). The trace itself still runs on the GPU when GPU render
> is on, except on Black Hole Shadows with a theme that reads the state.

> **Out-of-bounds colour (#615).** **Out of bounds** in the ColorGen editor (a
> switch, a swatch and a hex value) sets a dedicated colour for the beyond-escape-radius
> *surround* — the large flat disk you see when a 2D escape-time fractal is
> zoomed out far enough that the set shrinks to a dot. It colours that surround
> independently of the fractal, instead of leaving it as colour stop 0. Off by
> default (no change); the choice is saved with the theme and applies on
> *Apply*. It is not a DSL input — it's a per-theme surround fill, so it
> doesn't affect your `return` expression. See
> `Docs/Technical/OutOfBounds-Surround-DesignPlan.md`.

### 2.4 Constants

`pi`, `tau` (= `2π`), `e`, `phi` (golden ratio).

### 2.5 Operators (precedence high → low)

| Group        | Operators        | Notes                          |
|--------------|------------------|--------------------------------|
| Postfix      | `.r .g .b`       | Channel access on Vec3         |
| Unary        | `- + !`          | `!x` is `1.0` iff `x == 0`     |
| Power        | `^`              | Right-associative              |
| Multiplicative | `* / %`        | `%` is GLSL-style `mod`        |
| Additive     | `+ -`            |                                |
| Comparison   | `< <= > >= == !=`| Scalar; yield `1.0` / `0.0`    |
| Logical AND  | `&&`             | Scalar                         |
| Logical OR   | `\|\|`           | Scalar                         |
| Ternary      | `?:`             | Branches must match types      |

### 2.6 Built-in functions

#### Scalar → Scalar
`sin cos tan asin acos atan sinh cosh tanh exp log log2 log10 sqrt abs
sign floor ceil round fract saturate radians degrees`

#### Two-argument scalar
`atan2(y,x) hypot(x,y) min(a,b) max(a,b) mod(x,y) pow(x,e) step(edge,x)`

#### Three-argument scalar
`clamp(x, lo, hi) smoothstep(edge0, edge1, x)`

#### Scalar `mix`
`mix(a, b, t)` — linear interpolation.

#### Hash / noise
`hash(x)` — pseudo-random scalar in `[0,1)` from a single input.
`hash2(x, y)` — two-input version.

#### Vec3 constructors
| Form                  | Description                                    |
|-----------------------|------------------------------------------------|
| `rgb(r, g, b)`        | Direct linear RGB (each in `[0,1]`)            |
| `hsv(h, s, v)`        | Hue is cyclic (`fract` is applied for you)     |
| `hsl(h, s, l)`        | Same hue convention                            |
| `oklab(L, a, b)`      | Perceptual OkLab → sRGB. `L∈[0,1]`, `a`/`b`≈`[-0.4,0.4]` |
| `oklch(L, C, h)`      | OkLCh → sRGB. `C` = chroma, `h` = hue in **radians** |

#### Vec3 operations
| Form                          | Description                                 |
|-------------------------------|---------------------------------------------|
| `mix(va, vb, t)`              | Polymorphic — picks Vec3 form when args are |
| `mix_oklab(va, vb, t)`        | Blend two sRGB colours through OkLab — smooth mid-tones |
| `palette(t, c0, c1, c2, …)`   | Cyclic n-stop palette evaluated at `t`      |
| `cosine(t, a, b, c, d)`       | IQ cosine palette: `a + b·cos(τ·(c·t + d))`, a/b/c/d Vec3 |
| `brightness(v, s)`            | Add `s` to each channel                     |
| `contrast(v, s)`              | Around 0.5; `s` in `[-1, 1]`                |
| `gamma(v, g)`                 | `pow(channel, 1/g)`                         |

### 2.7 Output packing

Final `return <vec3>;` clamps each channel to `[0, 1]` and packs as
opaque ARGB. There is no separate alpha; the colour map's interior
override is handled by the host (via `isInSet`).

---

## 3. Examples

Every example below is a complete program — paste verbatim into the
editor and Apply.

### 3.1 Pure HSV cycler

```cg
return hsv(smooth * 0.04, 0.9, 1.0);
```

### 3.2 HSV with in-set override

```cg
let v = isInSet > 0.5 ? 0.3 : 1.0;
return hsv(smooth * 0.05, 0.85, v);
```

### 3.3 Sinusoidal RGB

```cg
let k = smooth * 0.1;
return rgb(
  0.5 + 0.5 * sin(k),
  0.5 + 0.5 * sin(k + tau / 3),
  0.5 + 0.5 * sin(k + 2 * tau / 3));
```

### 3.4 Cyclic palette

```cg
return palette(
  smooth * 0.02,
  rgb(0.05, 0.02, 0.10),
  rgb(0.40, 0.10, 0.55),
  rgb(0.95, 0.55, 0.10),
  rgb(1.00, 0.95, 0.70));
```

### 3.5 Banded gradient

```cg
let k = fract(t * 8.0);              // 8 bands across [0, 1]
return palette(k,
  rgb(0, 0, 0),
  rgb(1, 0.4, 0),
  rgb(1, 1, 0.7),
  rgb(0.2, 0.6, 1));
```

### 3.6 Distance-field glow

```cg
let d = tanh(dist / pxScale * 0.5);
let core = rgb(1.0, 0.95, 0.6);
let halo = rgb(0.1, 0.3, 0.9);
return mix(halo, core, smoothstep(0.0, 1.0, d));
```

`dist / pxScale` converts the raw distance estimate into pixel units, so the
halo width stays constant at every zoom level. A theme that reads `pxScale`
gets both `dist` and `pxScale` in a power-of-two unit near the pixel size past
zoom ~1e27 (a float in complex-plane units would underflow to 0 past ~1e45), so
use the ratio rather than either value on its own. A theme that doesn't read
`pxScale` gets `dist` in complex-plane units at every depth, as before (#1783). `tanh` gives a
smooth saturation curve — no hard edge where the glow flattens out.

### 3.6a Colours that move with Warp

```cg
let bands = smooth * 0.03;
let glow  = 0.5 + 0.5 * cos(tau * (bands - warp));
return hsv(bands, 0.8, 0.2 + 0.8 * glow);
```

The toolbar's **Warp** counts `warp` from 0 to 1 and starts again, so use it where a whole step changes
nothing: in a hue, or inside `sin` / `cos` of `tau * warp`. Here a band of light runs outwards while the
hues stay. A theme that does not read `warp` needs no change: Warp turns its hue (#523). A `let` of your
own called `warp` wins over the input from that line on, so older themes keep their colours.

### 3.7 Slope (Lambert) shading

```cg
// Light from upper-right; nx,ny are -1..1.
let lx = 0.4;
let ly = -0.4;
let lz = 0.8;
let nzNorm = 1.0;                         // implicit z component
let dotN = nx*lx + ny*ly + nzNorm*lz;
let lit = clamp(dotN, 0.0, 1.0);
let base = hsv(smooth * 0.03, 0.6, 1.0);
return brightness(base * lit, 0.05);
```

### 3.8 Argument coloring (domain coloring)

```cg
return hsv(arg / tau, 1.0, isInSet > 0.5 ? 0.3 : 1.0);
```

### 3.9 |z| chrome bands

```cg
let band = fract(log(mag) * 4.0);
let v = 0.4 + 0.6 * band;
return rgb(v, v, v);
```

### 3.10 Two-tone toon

```cg
let lit = nx*0.5 + ny*0.5 + 0.5;          // crude shade [0,1]
return lit > 0.6 ? rgb(1, 1, 1) : rgb(0.05, 0.05, 0.20);
```

### 3.11 Stripes from iter

```cg
let stripe = sin(smooth * pi / 4.0);
let base = palette(t,
  rgb(0.10, 0.10, 0.20),
  rgb(0.95, 0.25, 0.40),
  rgb(1.00, 0.85, 0.30));
return brightness(base, 0.10 * stripe);
```

### 3.12 Procedural noise

```cg
let n = hash2(floor(smooth), floor(t * 50.0));
let hue = fract(t * 3.0 + 0.1 * n);
return hsv(hue, 0.85, 0.9);
```

### 3.13 Field-line emphasis

```cg
let edge = smoothstep(0.0, 1.0, abs(sin(smooth * pi)));
let body = hsv(t * 3.0, 0.7, 0.9);
return brightness(body, -0.3 * edge);
```

### 3.14 Inside-set highlight

```cg
let outside = palette(smooth * 0.03,
  rgb(0,0,0), rgb(0.3,0.0,0.5), rgb(1,1,1));
let inside = rgb(0.0, 0.4, 0.6);
return isInSet > 0.5 ? inside : outside;
```

### 3.15 Phong-ish three light blend

```cg
let lit1 = clamp(nx*0.5 + ny*-0.5 + 0.7, 0.0, 1.0);
let lit2 = clamp(nx*-0.4 + ny*0.4 + 0.3, 0.0, 1.0);
let key = rgb(1, 0.95, 0.85);
let fill = rgb(0.2, 0.35, 0.7);
let c1 = key * lit1;
let c2 = fill * lit2 * 0.5;
let base = palette(t * 2,
  rgb(0.02, 0.02, 0.08),
  rgb(0.8, 0.6, 0.3),
  rgb(1, 1, 1));
return base * 0.5 + c1 + c2;
```

### 3.16 Cycling palette + lighting hybrid

```cg
let lit = clamp(nx*0.4 + ny*-0.4 + 0.5, 0.0, 1.0);
let p = palette(smooth * 0.015,
  rgb(0.00, 0.00, 0.05),
  rgb(0.10, 0.20, 0.60),
  rgb(0.95, 0.85, 0.30),
  rgb(1.00, 0.40, 0.20));
return brightness(p * lit, 0.04);
```

### 3.17 Power-law gamma

```cg
let base = palette(smooth * 0.02,
  rgb(0, 0, 0),
  rgb(1, 0.3, 0.1),
  rgb(1, 1, 1));
return gamma(base, 1.8);
```

### 3.18 Contrast-pumped grayscale

```cg
let g = saturate(smooth * 0.005);
return contrast(rgb(g, g, g), 0.6);
```

### 3.19 Hue-rotated escape phase

```cg
let phase = arg / tau + 0.5;             // [0, 1]
let hue = fract(phase + 0.15 * sin(t * tau));
return hsv(hue, 0.85, isInSet > 0.5 ? 0.3 : 1.0);
```

### 3.20 Layered psychedelia

```cg
let a = hsv(smooth * 0.04, 0.8, 1.0);
let b = hsv(smooth * 0.04 + 0.5, 0.8, 1.0);
let mixT = 0.5 + 0.5 * sin(t * tau * 3.0);
return mix(a, b, mixT);
```

### 3.21 Channel-shifted RGB

```cg
let k = smooth * 0.05;
let r = 0.5 + 0.5 * sin(k);
let g = 0.5 + 0.5 * sin(k + 1.0);
let b = 0.5 + 0.5 * cos(k * 1.3);
return rgb(r, g, b);
```

### 3.22 |dz/dc| highlight

```cg
let mag2 = sqrt(dzr*dzr + dzi*dzi);
let glow = saturate(log(1 + mag2) * 0.2);
let base = palette(smooth * 0.02,
  rgb(0.05, 0.05, 0.10),
  rgb(0.40, 0.20, 0.80),
  rgb(1.00, 0.95, 0.40));
return brightness(base, 0.3 * glow);
```

### 3.23 Threshold-banded posterise

```cg
let raw = saturate(smooth * 0.005);
let q = floor(raw * 6.0) / 5.0;
return hsv(q, 0.8, 1.0);
```

### 3.24 Interior cycle painter

```cg
let outside = palette(smooth * 0.03,
  rgb(0, 0, 0), rgb(0.5, 0, 0.5), rgb(1, 1, 1));
let inside = hsv(arg / tau, 0.7, 0.6);
return isInSet > 0.5 ? inside : outside;
```

### 3.25 Wood grain

```cg
let r = mag * 8.0;
let g = fract(r + sin(arg * 6.0) * 0.2);
let base = mix(
  rgb(0.30, 0.18, 0.08),
  rgb(0.78, 0.55, 0.25),
  g);
return base;
```

### 3.26 Holographic interference

```cg
let f1 = sin(smooth * 0.5);
let f2 = sin(smooth * 0.5 + arg * 3.0);
let mixT = 0.5 + 0.5 * (f1 * f2);
let a = rgb(0.10, 0.50, 1.00);
let b = rgb(1.00, 0.30, 0.70);
return mix(a, b, mixT);
```

### 3.27 Heatmap

```cg
let t01 = saturate(smooth * 0.003);
return palette(t01,
  rgb(0.00, 0.00, 0.10),
  rgb(0.30, 0.00, 0.50),
  rgb(0.90, 0.20, 0.00),
  rgb(1.00, 0.90, 0.20),
  rgb(1.00, 1.00, 1.00));
```

### 3.28 Aurora

```cg
let band1 = sin(t * tau * 4 + nx * 6);
let band2 = sin(t * tau * 7 + ny * 9);
let mixT = 0.5 + 0.25 * band1 + 0.25 * band2;
return mix(
  rgb(0.05, 0.10, 0.20),
  rgb(0.10, 1.00, 0.40),
  saturate(mixT));
```

### 3.29 Plasma

```cg
let p = sin(smooth * 0.05) + sin(arg * 4.0) + sin(mag * 3.0);
let q = fract((p + 3.0) * 0.16667);
return palette(q,
  rgb(0.05, 0.00, 0.30),
  rgb(0.80, 0.10, 0.50),
  rgb(1.00, 0.85, 0.40),
  rgb(0.95, 1.00, 0.95));
```

### 3.30 Vintage sepia

```cg
let g = saturate(smooth * 0.005);
let warm = rgb(g * 1.10, g * 0.95, g * 0.70);
return gamma(warm, 1.4);
```

---

## 4. Advanced gallery

The §3 gallery covers the everyday palette. This section pushes the DSL
harder — the tools that a fixed list of colour stops simply cannot express:
**perceptually-uniform colour** (`oklab`/`oklch`/`mix_oklab`), the
**cosine palette** (`cosine`), **derivative** and **orbit-geometry**
inputs (`dzr`/`dzi`, `zr`/`zi`), **whole-orbit accumulators** (§4.12+ — real
orbit traps, stripe/TIA average, curvature, Lyapunov, …), **channel
recombination** (`.r/.g/.b`), **boolean decision logic**, and **hash-built
noise**. Every program below is complete — paste verbatim and Apply.

### 4.1 Perceptual spectral cycler — `oklch`

```cg
let hue = smooth * 0.15;                 // radians; ~1 full loop / 42 iters
let L   = isInSet > 0.5 ? 0.30 : 0.72;   // constant lightness = no hot/dark bands
return oklch(L, 0.13, hue);
```

Only the hue rotates; lightness and chroma are pinned. The result steps
through the spectrum in **equal visual increments**, without the dark-blue /
blown-out-yellow banding that plagues a raw `hsv` hue sweep.

### 4.2 Inigo Quilez cosine gradient — `cosine`

```cg
let a = rgb(0.5, 0.5, 0.5);
let b = rgb(0.5, 0.5, 0.5);
let c = rgb(1.0, 1.0, 1.0);
let d = rgb(0.00, 0.33, 0.67);
return cosine(smooth * 0.02, a, b, c, d);
```

`a + b·cos(τ·(c·t + d))` per channel. Stop-free, infinitely cyclic, and
tuned entirely by four coefficient vectors — the standard palette form in
shader-fractal tools. Shift `d` to move where each channel peaks.

### 4.3 Distant-hue blend through OkLab — `mix_oklab`

```cg
let w    = 0.5 + 0.5 * sin(smooth * 0.06);
let cold = rgb(0.05, 0.25, 0.95);
let warm = rgb(1.00, 0.80, 0.10);
return mix_oklab(cold, warm, w);
```

A plain `mix` of blue and gold passes through a muddy grey at the midpoint
(the two colours cancel in sRGB). Blending through OkLab keeps the
mid-tones vivid the whole way across.

### 4.4 Value noise from the hash lattice

```cg
let x = smooth * 0.35;
let i = floor(x);
let f = fract(x);
let u = smoothstep(0.0, 1.0, f);         // fade curve between lattice points
let n = mix(hash(i), hash(i + 1.0), u);  // interpolated 1-D noise
return hsv(fract(t * 2.0 + 0.3 * n), 0.8, 0.95);
```

Raw `hash` flickers. Sampling it at integer lattice points and
smoothstep-interpolating between them yields continuous **value noise** — an
organic hue drift instead of static.

### 4.5 Cross orbit trap

```cg
let trap = min(abs(zr), abs(zi));        // distance to nearest coordinate axis
let glow = exp(-trap * 6.0);             // tight, bright filaments
let bg   = oklch(0.35, 0.10, smooth * 0.05);
let ink  = rgb(1.0, 0.95, 0.7);
return mix_oklab(bg, ink, saturate(glow));
```

Uses the escape point `(zr, zi)` directly. Distance to the nearest axis,
run through `exp`, lights up bright filaments that trace the fractal's
internal structure — a classic orbit-trap look.

> **This is a *single-point* trap** — it only sees `z` at escape, so it is a
> cheap imitation, not a true orbit trap. For the real thing (minimum over the
> **whole** orbit) use the **`trapCross`** input instead — and see
> [§4.12](#412-real-orbit-traps--trapmin--trapcross--shape-traps) below for the
> full orbit-accumulator family (F15).

### 4.6 Anti-aliased iso-contours

```cg
let band = fract(smooth * 0.25);
let line = smoothstep(0.0, 0.08, band) * smoothstep(0.0, 0.08, 1.0 - band);
let fill = oklch(0.65, 0.12, smooth * 0.03);
return brightness(fill, -0.5 * (1.0 - line));
```

Two back-to-back `smoothstep`s carve a thin dark line at every integer
crossing of the band coordinate. Because the edges are smoothstepped (not
hard `step`s), the contours stay clean at any zoom.

### 4.7 Boolean plaid material

```cg
let u    = floor(zr * 4.0);
let v    = floor(zi * 4.0);
let cell = mod(u + v, 2.0);                              // checker parity
let edge = (fract(mag * 3.0) < 0.15) || (fract(arg * 2.0) < 0.15);
let base = cell > 0.5 ? rgb(0.15, 0.20, 0.45) : rgb(0.85, 0.75, 0.35);
return edge ? brightness(base, 0.35) : base;
```

A checker parity from the orbit geometry, plus an `||` of two thin-stripe
tests overlaid as a glowing grid. Shows `&&`/`||`/`?:` composing into a
real material.

### 4.8 Derivative field direction — `dzr`/`dzi`

```cg
let ang = atan2(dzi, dzr);
let hue = fract(ang / tau + 0.5);
let m   = log(1.0 + hypot(dzr, dzi));
let v   = saturate(m * 0.15);
return isInSet > 0.5 ? rgb(0, 0, 0) : hsv(hue, 0.85, 0.3 + 0.7 * v);
```

Colours by the analytic derivative `dz/dc`: hue tracks the **angle** the
field points, brightness tracks its **log-magnitude** (how fast the field
stretches). Pure exterior structure, invisible to iteration-count colouring.

### 4.9 Multi-octave fBm

```cg
let x   = smooth * 0.4 + arg;
let o1  = hash(floor(x));
let o2  = hash(floor(x * 2.0)) * 0.5;
let o3  = hash(floor(x * 4.0)) * 0.25;
let fbm = (o1 + o2 + o3) / 1.75;         // normalise back toward [0,1]
return cosine(t + 0.4 * fbm,
  rgb(0.5, 0.5, 0.5), rgb(0.5, 0.5, 0.5),
  rgb(1.0, 1.0, 1.0), rgb(0.00, 0.10, 0.20));
```

Three octaves of hash noise at doubling frequency and halving weight stack
into a cloudy / marble field, which then modulates the phase of a cosine
palette. fBm — fractal noise colouring a fractal.

### 4.10 Nested-ternary elevation map

```cg
let h = saturate(smooth * 0.006);
let c =
  h < 0.30 ? rgb(0.02, 0.10, 0.35) :     // deep water
  h < 0.40 ? rgb(0.10, 0.35, 0.65) :     // shallows
  h < 0.50 ? rgb(0.85, 0.80, 0.55) :     // sand
  h < 0.72 ? rgb(0.15, 0.45, 0.15) :     // forest
  h < 0.88 ? rgb(0.45, 0.35, 0.25) :     // rock
             rgb(0.98, 0.98, 1.00);      // snow
return c;
```

A chain of thresholds paints biome bands from deep water up to snow — a
colour lookup table expressed as data-flow, with **hard steps** no
blended stop-list can reproduce.

### 4.11 Chromatic aberration — channel access

```cg
let k  = smooth * 0.02;
let ca = 0.015;
let rr = cosine(k - ca, rgb(0.5,0.5,0.5), rgb(0.5,0.5,0.5), rgb(1,1,1), rgb(0.0,0.33,0.67)).r;
let gg = cosine(k,      rgb(0.5,0.5,0.5), rgb(0.5,0.5,0.5), rgb(1,1,1), rgb(0.0,0.33,0.67)).g;
let bb = cosine(k + ca, rgb(0.5,0.5,0.5), rgb(0.5,0.5,0.5), rgb(1,1,1), rgb(0.0,0.33,0.67)).b;
return rgb(rr, gg, bb);
```

Samples the same palette at three slightly-offset positions and keeps only
`.r` / `.g` / `.b` from each, then recombines. The split fringes distant
colour edges the way a real lens does.

### 4.12 Real orbit traps — `trapMin` / `trapCross` / shape traps

Everything above (and §4.5) reads only the **escape point** `z`. The **orbit
inputs (F15)** read the *whole orbit* — the host samples `z` at every iteration
and hands you an accumulated value at escape. This is what makes a **true**
orbit trap possible: the minimum distance from the orbit to a shape, not just
the last point.

Trap inputs (each a **raw distance** — you scale + curve it):

| Input | Shape |
|---|---|
| `trapMin` | origin point (min `\|z\|`) |
| `trapCross` | nearer coordinate axis |
| `trapRing` | circle (r=0.3 at (-1,0)) |
| `trapHyperbola` | `\|Re·Im\| = 1` |
| `trapHexagon` | regular hexagon edges |

```cg
// True hexagon orbit trap: min over the whole orbit, response-curved.
let t = pow(saturate(trapHexagon * 1.5), 0.4);
return palette(t,
  rgb(0.02, 0.02, 0.06),
  rgb(0.80, 0.25, 0.10),
  rgb(1.00, 0.85, 0.40),
  rgb(1.00, 1.00, 0.95));
```

> **Orbit inputs render on the CPU.** A program that uses any of them renders on
> the CPU sampling path (no GPU palette). Both **Apply** and **Generate
> via ColorGen** (C# export) support them — the exported class implements
> `IOrbitAwareColorMap` and samples the orbit itself. They read the whole orbit,
> so they shine at shallow zoom — like the built-in Orbit Trap / Stripe /
> Statistical themes. Referencing an orbit input flips the theme onto the
> sampling path; only the inputs you actually use are computed per iteration.

### 4.13 Stripe Average Coloring (SAC) — `stripeAvg`

```cg
// stripeAvg is already in [0,1] — the silky Ultra-Fractal stripe look.
let v = saturate(stripeAvg);
return hsv(0.60 - 0.40 * v, 0.7, 0.3 + 0.7 * v);
```

The genuine article (mean of `0.5+0.5·sin(7·arg z_n)` over the orbit), not the
single-sample `sin(arg)` fake — smooth flowing bands instead of a flat wash.

### 4.14 Triangle-inequality average — `tiaAvg`

```cg
return palette(saturate(tiaAvg),
  rgb(0.05, 0.02, 0.10), rgb(0.50, 0.10, 0.40), rgb(1.00, 0.80, 0.30));
```

### 4.15 Curvature spirals — `curvature`

```cg
// Raw mean turn angle in radians (~0..pi); normalise by pi.
let c = saturate(curvature / 3.14159);
return hsv(fract(0.15 + c), 0.85, 0.30 + 0.70 * c);
```

Accumulated `|Δarg|` between successive orbit segments — reveals spiral
substructure that iteration count alone can't.

### 4.16 Lyapunov exponent — `lyapunov` (deep-zoom friendly)

```cg
// lyapunov is UNBOUNDED (mean log|2 z_n|); map a sensible window yourself.
let x = saturate((lyapunov + 1.0) / 5.5);
return palette(x, rgb(0.0, 0.0, 0.10), rgb(0.70, 0.20, 0.40), rgb(1.0, 0.9, 0.7));
```

### 4.17 Gaussian lattice + exponential glow — `gaussian` / `expSmooth`

```cg
let lat  = saturate(gaussian * 1.4);     // → 0 near a Gaussian integer
let glow = saturate(expSmooth * 1.5);    // bright where the orbit lingers near 0
let base = hsv(0.55, 0.5, 0.2 + 0.8 * lat);
return brightness(base, 0.4 * glow);
```

### 4.18 Two shape traps at once (independent channels)

```cg
// Each shape trap has its own accumulator, so they don't fight over one slot.
let a = exp(-trapRing * 10.0);
let b = exp(-trapHexagon * 8.0);
let ring = rgb(0.2, 0.6, 1.0) * a;
let hex  = rgb(1.0, 0.7, 0.2) * b;
return ring + hex;
```

### 4.19 Chaotic billiard — `gateId` / `bounceCount` / `pathLength`

For the **Chaotic Billiard** fractal only (§ inputs). Hue per escape gate,
darkened by how long the trajectory bounced; the trapped set (`gateId < 0`) goes
black. CPU interpreter only — *Apply* to render it live.

```cg
// gateId < 0 is the trapped set. Otherwise: hue per gate, dim with bounces.
let trapped = gateId < 0;
let hue = gateId / gateCount;
let shade = 1.0 - min(bounceCount / maxBounces * 4.0, 0.8);
return trapped ? rgb(0, 0, 0) : hsv(hue, 0.9, shade);
```

Swap the secondary drive by keying on `pathLength` instead — e.g.
`return hsv(gateId / gateCount, 0.9, 1.0) * (0.3 + 0.7 * pathLength);` glows the
long-wandering trajectories near the fractal set.

### 4.20 Double-slit waves — `waveLevel` / `wavePhase` / `waveAlpha`

For the **Julibrot Pair** (Path Interference fields), **Slit Cascade** and
**Talbot Carpet** (¶ inputs). Brightness from the intensity, a blue ↔ amber
swing from the phase (readable without red/green), so fringes and phase steps
show at once. CPU interpreter only — *Apply* to render it live.

```cg
// 1 at phase 0, 0 half a turn away: blue <-> amber, scaled by the intensity.
let swing = 0.5 + 0.5 * cos(tau * wavePhase);
return mix(rgb(0.15, 0.35, 1.0), rgb(1.0, 0.7, 0.1), swing) * waveLevel;
```

On the **Slit Cascade** the aperture inputs paint the multifractal itself: the
first-level child as a band of grey, brightened by the normalised α:

```cg
let a = (waveAlpha - waveAlphaMin) / max(waveAlphaMax - waveAlphaMin, 0.000001);
let band = (waveFirstChild + 1.0) / waveChildren;
return waveOnSet > 0.5 ? rgb(band, band, band) * (0.4 + 0.6 * a) : rgb(0, 0, 0);
```

On the **Julibrot Pair**, `0.5 + 0.5 * cos(waveDeltaG)` is the bare two-path
fringe (no which-path or damping): `return rgb(waveIntensity, 0.5 + 0.5 *
cos(waveDeltaG), 0.0)` shows where η and γ wash the fringes out.

### 4.21 Physics outcomes — `fate` / `s0` / `energyDrift` / `m0` / `rayDensity`

For the physics types (‖ inputs). Hue from the **final angle** of a pendulum,
bright for a quick fate and dark for a slow one. `oklch` gives every angle the
same lightness, so the brightness means time only. Try it on the *User System -
Driven Pendulum* region, whose `s0` is the angle θ:

```cg
let wheel = oklch(0.72, 0.13, s0);          // one turn of hue per turn of the pendulum
return wheel * (1.0 - 0.65 * timeNorm);
```

A Duffing basin by the energy it lost: blue and amber for the two wells, deeper
where the launch had to lose more on the way down (*User System - Duffing
Wells*):

```cg
let lost = energyDrift / (1.0 + energyDrift);
let well = fate < 0.5 ? rgb(0.25, 0.45, 1.0) : rgb(1.0, 0.7, 0.15);
return fate < 0.0 ? rgb(0.1, 0.1, 0.1) : well * (1.0 - 0.75 * lost);
```

Anything else worth seeing goes into the system text as a `monitor` line. With
`monitor spin = x*v` in the text, `m0` is that value at the end of the
trajectory:

```cg
let k = 0.5 + 0.5 * tanh(m0);
return mix(rgb(0.1, 0.2, 0.6), rgb(1.0, 0.8, 0.3), k);
```

On **Billiard Rays** the same names describe a pixel's bundle of rays. Hue by the
dominant gate, washed out where the gates mix, bright where the rays are dense
(*Billiard Rays - Three-Disk Gate Flow*):

```cg
let gate = oklch(0.75, 0.15 * rayGateShare, 1.2 + tau * fate / fateCount);
return fate < 0.0 ? rgb(0.2, 0.2, 0.2) * rayDensity : gate * rayDensity;
```

---

## 5. Compile & Load vs Generate via ColorGen

*Apply* is the button that older versions called *Compile & Load*.

| Path                       | What it does | When to use |
|----------------------------|--------------|-------------|
| **Compile & Load**         | Parses the program and loads it as an **interpreted** map — no compile step, instant | Iterative tuning. Theme lives until you close the app. |
| **Save…**                  | Persists the **DSL source** | Keep a theme between sessions. |
| **Generate via ColorGen**  | Emits a permanent **C# file** for the build | Promote a keeper you want to commit + ship. |

A loaded map joins the hot-loaded palettes (`ColorPalette.HotLoadedPalettes`) until the app closes;
running **Apply** again under the same name replaces it in place.

**Apply does not compile anything** to machine code — it
parses your program to an AST and runs it through the interpreter. That is
why it is instant and why an error there is always a *parse/type* error
(see [§7](#7-troubleshooting)), never a C# compiler error.

> **Orbit inputs export too.** A program that uses any orbit accumulator
> (§4.12+) works on **both** paths: *Apply* runs it on the interpreter,
> and *Generate via ColorGen* emits an orbit-aware C# class (it implements
> `IOrbitAwareColorMap` and samples the orbit itself). The only path that can't
> do orbit is the **GPU palette** — the escape-only shader has no per-iteration
> orbit, so an orbit theme always renders on the CPU.

> **Billiard inputs are interpreter-only.** A program that uses a billiard input
> (`gateId` / `gateCount` / `bounceCount` / `maxBounces` / `pathLength`, §2.3 §)
> runs on *Apply* only. There is no C# template or GPU/HLSL shape for a
> billiard pixel, so *Generate via ColorGen* refuses it with a clear message —
> *Save* the DSL source instead to keep the theme.

> **Wave inputs are interpreter-only too.** The double-slit wave inputs (`wave*`,
> §2.3 ¶) come from the renderer per pixel, exactly like the billiard outcome:
> *Apply* only, and *Generate via ColorGen* refuses them.

> **And so are the outcome inputs.** `fate`, `time`, `steps`, `s0…`, `m0…` and the
> other ‖ inputs of §2.3 come from the physics renderers per trajectory (`ray…` from
> Billiard Rays, per pixel): *Apply*
> only, and *Generate via ColorGen* refuses them.

> **Batch.** Command-line renders (`--batch --theme "<name>"`) load your **saved**
> ColorGen library (`colorgen.json`, #1684), so a theme you have saved renders
> headless by its name, with the same trap shape and out-of-bounds colour. A theme
> you only applied, or changed since saving, is not what batch reads: the
> Control Center **Command** builder warns until you save it under the same name.
> A saved theme that no longer parses is skipped with a message.

**Generate via ColorGen** is the only path that emits C#. The theme name is
sanitised into a valid class name (ending `Theme`), and the file lands at
`Models/ColorSchemes/Generated/{Name}Theme.cs`; a `dotnet build` of the main
project picks it up via the default glob, and the theme then appears in every
theme combo under its **Algorithmic** kind. That generated file *is* compiled
by the build (Roslyn), which is where a C# compiler error could surface — at
build time, never on the live render path. (An orbit theme emits a different
class shape — no GPU palette, plus `InitOrbit` / `Sample` — but it compiles and
loads the same way.)

---

## 6. Persistence

`%APPDATA%\FracturingFog\colorgen.json` stores each theme's name, source,
category, description, trap shape and out-of-bounds colour. Edit the file with any text editor — invalid
entries are silently dropped on load (no app crash). Use **Save** to
ensure the JSON regenerates cleanly.

---

## 7. Troubleshooting

| Message                                            | Cause                                                    |
|----------------------------------------------------|----------------------------------------------------------|
| `'return' must yield a Vec3 …`                     | Wrap the final value with `rgb` / `hsv` / `hsl` / `palette`.|
| `Stray tokens after 'return' …`                    | `return` must be the last statement.                     |
| `Unknown identifier 'foo' …`                       | Typo or unsupported name. Check input list.              |
| `Ternary branches must have matching types …`      | Both `?:` arms must be both Scalar or both Vec3.         |
| `palette() arg 1 must be scalar …`                 | First palette arg is `t`; stops come after.              |
| `palette() stops must be Vec3 …`                   | Use `rgb`/`hsv`/`hsl` for each stop.                     |
| `Channel access requires a Vec3 …`                 | `.r/.g/.b` only on Vec3 values.                          |
| A C# compiler error (`CSxxxx`)                     | Only from **Generate via ColorGen** at build time — never from Compile & Load (which is interpreted). Fix the DSL and regenerate. |
| Theme picks up but render unchanged                | Some calculators cache; pan/zoom once to force recolor.  |

---

## 8. Reference card

```
Inputs    smooth dist iter maxIter t nx ny zr zi dzr dzi arg mag isInSet pxScale
          trapMin trapCross trapRing trapHyperbola trapHexagon
          stripeAvg tiaAvg curvature lyapunov gaussian expSmooth
                                     // orbit inputs (F15): CPU only (no GPU); Compile & Load + C# export
          gateId gateCount bounceCount maxBounces pathLength
                                     // billiard inputs (#633): Chaotic Billiard only; interpreter only (no C# export)
          waveIntensity waveLevel wavePhase waveDeltaG waveDeltaTheta waveWhichPath
          waveAngularMomentum wavePaths waveAlpha waveFAlpha waveAlphaMin waveAlphaMax
          waveOnSet waveFirstChild waveLastChild waveChildren waveXi waveZeta
                                     // wave inputs (#1593): Julibrot Pair / Slit Cascade / Talbot; interpreter only
Const     pi tau e phi
Ctors     rgb(r,g,b) hsv(h,s,v) hsl(h,s,l) oklab(L,a,b) oklch(L,C,h)
Palette   palette(t, c0, c1, …)                  // n cyclic stops
Cosine    cosine(t, a, b, c, d)                  // IQ: a + b*cos(tau*(c*t+d))
Mix       mix(a,b,t) mix_oklab(a,b,t)            // scalar/vec3; oklab = perceptual
Color FX  brightness(v,s) contrast(v,s) gamma(v,g)
Math      sin cos tan asin acos atan sinh cosh tanh exp log log2 log10
          sqrt abs sign floor ceil round fract saturate radians degrees
          atan2 hypot min max mod pow step clamp smoothstep
Hash      hash(x) hash2(x,y)
Ops       + - * / % ^ < <= > >= == != && || ! ?:
Channels  .r .g .b
Stmts     let name = expr;     return vec3-expr;
```

One more input, not in the card: `warp`, how far the toolbar's Warp has turned, 0 to 1 (#523, §3.6a).

Outcome inputs (#2261), for the physics types; interpreter only:

```
          fate fateCount time timeNorm steps classified stateCount
          s0 … s7 (final state)  m0 … m7 (monitor lines)  energyDrift  ftle fli megno
          ftleMax  lyap1 … lyap8 lyapSum  invariantDrift
          lagForward lagBackward lagSum
          rayDensity rayBounces rayPath rayEntry rayExit rayGateShare     (Billiard Rays)
          rayCrossings rayCrossValue rayDivergences rayDivergeValue
```

The DSL grammar is small enough to memorise; this card plus the example
galleries in §3 (everyday) and §4 (advanced) covers virtually every
"I want a theme that does X" scenario.

---

## 9. See Also

- [ColorThemeEditor-Guide.md](ColorThemeEditor-Guide.md) — Stops / Phong / PBR3D editor for non-DSL theme authoring
- [Avalonia-UserGuide.md](Avalonia-UserGuide.md) — UI walkthrough including the ColorGen editor
- [CalcGen-UserGuide.md](CalcGen-UserGuide.md) — sibling DSL for algorithmic fractal equations
- [Architecture-Overview.md](../Technical/Architecture-Overview.md) — where ColorGen sits in the solution
- [Capture-Guide.md](Capture-Guide.md) — using ColorGen output in posters / videos
