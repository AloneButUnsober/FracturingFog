# Parabolic implosion beyond the quadratic family — spike (#2183)

Issue: #2183 (epic #850), design: [Parabolic-Implosion-DesignPlan.md](Parabolic-Implosion-DesignPlan.md).
Prototype: `Probes/ParabolicGate.cs`, run with `--parabolicgateprobe` ([Probes/README.md](../../Probes/README.md)).
Sources: [Resources-Bibliography.md](../Resources-Bibliography.md#parabolic-beyond-quadratic), *Parabolic implosion beyond the quadratic family*.

**Question.** FF's Lavaurs engine knows one parabolic point, c = 1/4 of z² + c. Can it handle the cusps of z^d + c, where the logarithm in
the Fatou coordinate has a factor β ≠ 1, and what does that mean for the parked calculator #930?

**Answer.** Go, and the calculator becomes simpler than planned.

- **One formula covers every d.** β = (d + 1) / (3(d − 1)), and after rescaling all cusps of one d have the same germ.
- **No tables.** With 16 terms of the series, one Lavaurs map takes 0.8 µs and is good to about 1e-14. #930's coordinate tables, and
  the work of folding points back into them, are not needed.
- **The pictures are right.** The engine predicts how many steps z^d + c needs to escape, pixel by pixel, for a c next to the cusp. At least
  99.86 % of the counts are exact for the closest c tried, and the rest shrinks as c moves closer.
- **There is a map for choosing the phase**: the plane of α, which is the Multibrot set next to its cusp, infinitely magnified.

![The filled Lavaurs sets for d = 2, 3, 4, 5](ParabolicGate/sets.jpg)

*d = 2, 3, 4, 5 with phase Re α = −0.35 (mod 1) and Im α = πβ. Black: never escapes. The faint area outside is what escapes without passing the parabolic
point; everything else in colour has gone through it at least once.*

## What it means

At a cusp c* the fixed point z* has multiplier exactly 1. Move c a little and z* splits into two fixed points with a narrow gate between
them; an orbit needs about P steps to creep through, and P grows without limit as c → c*. Lavaurs' theorem says that after the whole
passage the map is still a definite one, g_α, and that only the phase α = k − P − 1 is left of the way c was approached.

The engine measures the passage with the Fatou coordinates, in which one step adds 1:

> Φ(W) = Z − β log(±Z) + c₁/Z + c₂/Z² + …,  Z = −1/W

Escape time then needs no P steps: iterate until the orbit is close to the parabolic point, take Φ, add the phase, come out on the other
side, go on.

## 1. The germ (S-a)

With W = (d − 1)/2 · (z/z* − 1) the map near any cusp of z^d + c is

> F(W) = (d − 1)/2 · ((1 + 2W/(d − 1))^d − 1) / d = W + W² + (1 − β) W³ + …,  β = (d + 1) / (3(d − 1))

β is 1, 2/3, 5/9, 1/2, 7/15 for d = 2 … 6, and tends to 1/3 for large d, where F becomes (e^(2W) − 1)/2. The d − 1 cusps differ only by a rotation of
the plane, so a calculator needs no branch setting.

β is Écalle's *résidu itératif*. The convention 1 − b/a² for the germ w + a w² + b w³ was read in Buff & Epstein (2002), pages 2 and 3, so the
issue's hand derivation is right.

| Check, d = 2 … 12, every branch | Result | Wanted |
|---|---|---|
| a, b, β against Taylor coefficients from values on a circle | 5e-15 | 1e-10 |
| β against the multipliers of the *other* fixed points (Milnor's sum of indices is 1) | 3e-15 | 1e-10 |
| The rescaled germ is the same at every cusp of one d | 3e-16 | - |

## 2. The Fatou coordinates (S-b)

The coefficients follow one after the other from Φ(F) = Φ + 1 (Lanford & Yampolsky, Prop. 2.14). They also say how to use
them: start the series at a fixed radius instead of following the orbit for thousands of steps.

| Check | Result | Wanted |
|---|---|---|
| d = 2: c₁ … c₁₆ against OEIS A340844 | 4e-15 | - |
| d = 2: Φ on the repelling side at w = 1 against the constant of OEIS A340875 | 2e-16 | - |
| d = 3: c₁ … c₄ against exact fractions from a separate script | 1e-15 | - |
| Error of a K-term series falls as Z^−(K + 2) | 3.00, 4.02, 6.10, 7.92 for K = 1, 2, 4, 6 | K + 2 |
| Φ(F) = Φ + 1, both petals, d = 3, 4, 5, about 840 points each | 2e-14 | 1e-10 |
| g at α + 1 = f after g at α; g after f = f after g | 7e-15 | 1e-8 |
| d = 3, 4, 5: 16 terms from \|Z\| = 8 against 6 terms from \|Z\| = 400 | 1e-10 | - |

The last row is the honest one: the two before it hold by construction for any engine of this kind.

**Against the shipped engine (d = 2).** The issue asked for 1e-13. The Lavaurs map agrees to 8e-9 and the attracting coordinate only to 1.5e-7, and that is
the shipped engine's own error. It stops its series after 1/(2Z), which costs 1/(3n²): 1.48e-7, 3.70e-8, 9.25e-9 at n = 1500, 3000, 6000, exactly
as measured. Its comment promised 2e-10; that is the error of one *step*, which is n times smaller. The comment is corrected here. In g_α most of the error cancels, and
nothing FF ships draws with this engine yet.

## 3. The phase

The number of steps through the gate is best taken from the multipliers λ₊, λ₋ of the two fixed points that z* splits into:

> P = iπ (1/log λ₊ − 1/log λ₋),  α = k − P − 1

- On the ray that leaves the set at the cusp, P and α are real, for every d.
- On the boundary of the main component, λ₊ = e^(2πiθ), P = 1/θ − iπβ. So **Im α = πβ** there: π for d = 2 (the shipped `CardioidPhaseIm`), 2π/3 for d = 3, 5π/9
  for d = 4. This is the one place where β shows in a picture, and the default for the calculator.

| Plain iteration of f_c, k steps, against g_α: median distance | ε = 0.004 | 0.002 | 0.001 |
|---|---|---|---|
| d = 2, boundary | 2.4e-5 | 6.1e-6 | 1.5e-6 |
| d = 3, boundary | 7.5e-6 | 1.9e-6 | 5.1e-7 |
| d = 4, boundary | 3.7e-6 | 9.2e-7 | 3.1e-7 |
| d = 5, boundary | 2.8e-6 | 7.5e-7 | 2.7e-7 |
| d = 2 with the shipped phase k − π/√(c − 1/4) − 1 | 7.5e-4 | 4.3e-4 | 2.2e-4 |
| d = 3 with Im α = π, as if β were 1 | - | - | **0.17** |

Halving ε divides the error by four. The shipped phase formula only halves it, so it is 31 to 148 times worse here.

## 4. Whole pictures (S-c)

![z³ + c: the engine, and plain iteration](ParabolicGate/pair.jpg)

*d = 3, Im α = 2π/3. Left: the engine. Right: z³ + c iterated with a c that needs P = 600 steps per passage.*

161 × 161 pixels, up to six passages, escape step counts of the engine against plain iteration with nothing shared but P:

| ε = 0.002 | Inside or outside agrees | Same step count, all pixels | Same step count, pixels that went through the gate | Median gap of the smooth count |
|---|---|---|---|---|
| d = 2, boundary / ray | 99.95 % / 100.00 % | 99.86 % / 99.95 % | 99.0 % / 99.9 % | 3e-4 / 6e-6 steps |
| d = 3, boundary / ray | 99.99 % / 100.00 % | 99.96 % / 99.94 % | 99.7 % / 99.9 % | 1e-4 / 4e-6 steps |
| d = 4, boundary / ray | 99.98 % / 99.98 % | 99.92 % / 99.92 % | 98.9 % / 99.8 % | 6e-5 / 3e-6 steps |

The 2026-09-26 probe for d = 2, with the shipped engine and phase on a 61 × 61 grid, reached 95.6 to 97.8 % on the boundary. Where it lost the rest was not traced.

**The render route without β.** FF has no Julia mode for z^d + c, but a User Equation with the z₀ seed `c` is one, and it works in the batch renderer today:
`--equation-source "z^3 + (0.38491… + 1.1031e-7*i)" --param UserEquationSeed=c --iter 7204`. The same 480 × 480 view agrees with the engine in 99.83 % of the pixels at P = 600. FF needed
13.7 s for it, the engine 0.4 s. So no Multibrot Julia mode is needed, neither for checking nor for the product: the calculator draws the limit itself.

## 5. The plane of α

![The planes of α for d = 2 and d = 3](ParabolicGate/plane.jpg)

*Four periods of Re α, d = 2 (top) and 3. Black at the top: Im α > πβ, the main component. Round black discs: its bulbs, one large one per period.*

Follow the critical point for every α instead of every z for one α. The result repeats with period 1 and is what the Multibrot set looks like
next to its cusp when it is magnified without end, the far end of Elephant Valley. Compared with z^d + c itself at P = 1600, where c is 2e-6 to 4e-6 from the cusp: 99.76 % of the
pixels agree for d = 2 and 99.87 % for d = 3 (P = 400: 98.97 % and 99.51 %).

It is to the Lavaurs sets what the Mandelbrot set is to the Julia sets: pick a point there, see its set.

![Turning the phase](ParabolicGate/phase.jpg)

*d = 3. Top: Re α through one period at Im α = πβ. Bottom: Im α = 0, ¼, ½, ¾ and 1 times πβ. The first four have no interior
left; it comes back where α lies in one of the black discs of the α plane.*

## 6. Cost and limits

| | |
|---|---|
| One Lavaurs map, d = 2, 3 or 5, one thread | 0.82 µs (the table of 2026-09-20: 0.59 µs at 7e-6; the shipped direct engine: 10 ms) |
| 512 × 512 picture, 40 passages, 12 threads | 0.4 s, 320 to 360 steps per pixel |
| Pixels without an answer (cap 20,000 steps) | 0 |
| Pixels that change from 40 to 400 passages | 0.04 to 0.10 % at Im α = πβ, 0.3 % at 0.8 πβ |

**When β is wrong** (risk 1 of the issue). An error δβ leaves δβ log Z in Φ but only δβ/Z in one step, so a check far out does not see it. My first
version let 1e-9 through that way, at \|Z\| = 318. The engine now looks at the step error times \|Z\|, and refuses.

**When the germ is nearly degenerate** (risk 5). For w + a w² + w³ with a → 0 two more petals arrive and β goes to −∞. The radius from which the series
holds grows from 10 (a = 1) to 146 (a = 0.2), and at a = 0.1 the engine refuses. This cannot happen for z^d + c, where a = (d − 1)/(2z*).

**Bulb roots** (stretch, report only). At the p/q root of the main component the germ of f^q has q petals and its residue is complex:

| | 1/2 | 1/3 | 2/5 |
|---|---|---|---|
| d = 2 | 1.375 | 1.773243 + 0.031420i | 2.593395 − 0.011914i |
| d = 3 | 0.9375 | 1.230769 + 0.029608i | 1.840981 − 0.012585i |

Taken from the contour integral of dz/(z − f^q). The entries for d = 2 at 1/2 and 1/3 and d = 3 at 1/2 also agree with the sum over all other fixed points of f^q (2e-10 or better).
The engine does not handle several petals yet.

## 7. Prior art

Three web searches on 2026-12-27. The theory is old: Lavaurs, Douady, Shishikura, and Oudkerk for several petals. Computing Fatou coordinates from the
series is Lanford & Yampolsky's method, there used for renormalisation. No published recipe for drawing Lavaurs sets was found. A set of slides by Hubbard seems to show pictures near
c = 1/4; the file was too large to open and is listed under *Citations awaiting verification*. **Do not call these pictures new.**

## 8. What happens to #930, #931 and #918

| Issue | Decision |
|---|---|
| #930 calculator | **Build it, changed**: degree d as a parameter, the gate jump instead of the tables, phase from both multipliers, default Im α = πβ. The numerics are done here, so *high* instead of *xhigh* |
| #931 presets and animation | Stays as it is, after #930; Re α over one period at Im α = πβ, for any d |
| #918 parent | Stays open until both are in, then closes. The word-tree idea is dropped for good |
| Branch `feat/semigroup-julia-calc-sg3-918` | A checklist of the places to wire, not something to merge. It can go once #930 is in |

Not filed yet:

| What | Why it can wait |
|---|---|
| The plane of α as a view of its own, with "show the set for this point" | needs #930 |
| A GPU kernel | the CPU takes 0.4 s for 512 × 512; the loop is plain arithmetic, one logarithm and one division chain per passage |
| Bulb roots p/q (several petals, complex β) | new numerics; the residues above are the first step |
| The same jump for ordinary Julia sets and the Mandelbrot set near a parabolic point | needs the coordinates of the *open* gate; the error here is about ε², too much for a normal render |

**What #930 has to keep in step.** Parameters (degree, Re α, Im α, passages) through the region snapshot, so `--param` reaches them; the help page and gallery; the
Control Center panel. CalcGen cannot express the gate; the calculator stays hand-written. Existing colour themes work on the smooth step count, and the number of passages can drive bands.

## 9. What I predicted

Written down before the first line of code: β and the one germ for all cusps (right); Im α = πβ on the boundary (right); an error of order ε against plain iteration
(**wrong**, it is ε²); equal step counts in nearly all pixels (right); a radius of about 12 and 1 µs without tables (8 to 10, and 0.8 µs); the shipped engine off by 1/(3n²) (right).

## Limits of this spike

- Probe code only. No type, parameter, theme, help page or batch flag was added, and the shipped `LavaursEngine` is unchanged apart from a comment.
- Double precision and unzoomed views. How deep one can zoom into a Lavaurs set was not measured.
- z^d + c with whole d ≥ 2, at the cusps of the main component. Nova, Magnet and the like need the contour route and were left out, as the issue says.

## Running it

```powershell
FracturingFog.com --parabolicgateprobe checks
```

Words: `checks` (default, about 3 s; includes `roots`), `roots`, `counts`, `plane`, `cost`, `view` (about a minute). Pictures go to `%TEMP%\ff-parabolicgate`.
