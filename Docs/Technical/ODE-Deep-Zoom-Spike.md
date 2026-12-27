# Deep zoom into the fate boundaries of a flow — spike (#2133)

Issue: #2133 (epic #850), idea: [Theoretical-Fractal-RnD.md](Theoretical-Fractal-RnD.md) §3.9.
Prototype: `Probes/OdeDeepZoom.cs`, run with `--odedeepzoomprobe` ([Probes/README.md](../../Probes/README.md)).
Sources: [Resources-Bibliography.md](../Resources-Bibliography.md#ode-deep-zoom), *Deep zoom into the fate
boundaries of a flow*.

**Question.** Escape-time deep zoom traces one point with many digits and every pixel as a small offset
from it. Does that work for the pictures FF makes by integrating a differential equation, such as the exits of
Hénon–Heiles? And do those boundaries stay fractal that deep?

**Answer.** Go. It works, and it is simpler than for the Mandelbrot set: no rebasing, one matrix for the whole
picture, and a cost per pixel close to an ordinary view of the same place. At 1e-20 and 1e-30 about 1 % of the
pixels differ from a trace with 62 digits, which is what the double trace itself explains (see the table). The boundary of
Hénon–Heiles is as fractal at 1e-31 as at 1e-2.

There is one limit, and it is not numerical: **deep pictures of most FF flows are parallel stripes.** The
measurement is worth more than the pictures. The slice plan below is small for that reason.

## Method

For a flow X′ = f(X), with a picture of half-width ε round a launch point:

1. **Reference.** Trace the centre once with about 14 digits more than ε has. A Taylor method, with order and
   step after Jorba & Zou (2005).
2. **One matrix.** Next to it carry the derivative of the state along the two launch axes (the variational
   equations). While the picture is tiny, the state of pixel (u, v) is `X + A·(u, v)`, with the same 2-column
   matrix A for every pixel. Double precision is enough for A.
3. **Hand over.** Stop when the picture has grown to a size s. For a double trace s = 1e-8. From there every
   pixel is an ordinary trace that starts at `X + A·(u, v)`, at the reference's time.

The linear step is wrong by about s, the rounding of X by about 1e-16/s, both as parts of the picture. The two
are equal at s = 1e-8, the root of the tracer's own error. For FF's adaptive integrator at tolerance 1e-12 the
same rule gives 1e-6.

**Why no rebasing.** An iterated map comes back near 0 again and again, and its offset must stay small for
thousands of steps. A flow with exits is different: the offset only has to grow once, from ε to a size that a
double can hold. Then the reference is no longer needed.

**What replaces the glitch test.** The linear step can only fail if the flow bends within the tiny picture, for
instance near a collision. Following the offset of a corner pixel with its quadratic terms and comparing it with
A costs one extra trace. For Hénon–Heiles that difference is 2e-9 to 3e-9 of the picture at s = 1e-8.
If it were large, the hand-over moves to a smaller s. A centre that leaves before the picture has grown means a
picture of one fate only.

**Time.** What adds up along the path (time, turns, chaos measures) starts from the reference's value, and the time limit
must grow with the depth: here the reference takes about 6 time units per decade.

**Adaptive steps** are no problem: the pixels do not follow the reference's steps, because they start only after
the hand-over.

## Measurements

Hénon–Heiles, E = 0.25, launched at x = 0 with (y, p_y) on the line p_y = 0.1. The centres were found by following
the boundary down at random. "Truth" is every pixel on its own in quad-double (62 digits), with no reference.

### Pixels that differ from the truth (1025 on a line)

| Half-width | 1e-10 | 1e-20 | 1e-30 |
|---|---|---|---|
| Changes of fate on the line | 157 | 202 | 181 |
| **Handed over at s = 1e-8, double** | **0.5 %** | **0.8 %** | **1.6 %** |
| s = 1e-12 | 2.0 % | 10.4 % | 7.3 % |
| s = 1e-10 | 2.0 % | 3.6 % | 3.1 % |
| s = 1e-6 | 1.0 % | 1.9 % | 1.3 % |
| s = 1e-4 | 1.6 % | 12.5 % | 2.1 % |
| s = 1e-2 | 9.9 % | 12.9 % | 8.2 % |
| Offset followed to 1e-2, double | 0.3 % | 0.0 % | 0.1 % |
| Offset followed to 2e-2, single | 2.0 % | 3.9 % | 3.4 % |
| Handed over at 2e-4, single | 9.3 % | 13.3 % | 10.4 % |
| The picture moved by 1e-8 pixel | 0.2 % | 0.3 % | 0.3 % |
| moved by 1e-6 pixel | 0.2 % | 0.9 % | 0.9 % |
| moved by 1e-4 pixel | 1.5 % | 2.5 % | 2.5 % |
| moved by 1e-2 pixel | 4.7 % | 7.2 % | 5.9 % |

- The share does not fall to 0 because the boundary is fractal: a tiny error always moves some pixel across it.
  The rows "moved" show how many. The hand-over at 1e-8 behaves as an error of a millionth of a pixel or a little more.
- For comparison, ordinary double views of the same line: 0.0 % at half-width 0.3 and 0.1 % at 1e-4.
- Following the offset with its quadratic terms up to 1e-2 is closer to the truth (0.0 to 0.3 %), at a higher price per
  pixel. It is the way to go for **single precision**, the only fast one on a GPU: there the plain hand-over
  is wrong in 9 to 13 % of the pixels, the followed offset in 2 to 4 %. (An ordinary single-precision view at 1e-4
  is wrong in 22 %.)

Whole pictures at 1e-30, 48x27 pixels against the truth: 1.1 % differ for Hénon–Heiles; for the tetrahedral
potential below 12.4 %, or 2.4 % with the offset followed. That boundary has dimension 0.90 along a line, so it
punishes the same error more: moving the picture by a millionth of a pixel changes 11.2 % there.

### The reference needs its digits

At half-width 1e-20, by the local error of the reference:

| Local error | 1e-14 | 1e-20 | 1e-24 | 1e-28 | 1e-34 |
|---|---|---|---|---|---|
| Pixels that differ | 47.6 % | 17.5 % | 3.1 % | 0.8 % | 0.4 % |

A low-order method is not wrong but shows **another place**. The classical Runge–Kutta method, even in 62 digits, puts
the centre where a launch 6.7e-10 (step 1/64), 2.6e-12 (1/256) or 1.0e-14 (1/1024) away would be. That is a
million half-widths off at the smallest step. The error falls as the fourth power of the step towards FF's
centre, which also checks the Taylor code with a separate method.

### Cost (12 threads)

| Half-width | Reference | Steps, time grown | Pixels a second after it | Steps a pixel |
|---|---|---|---|---|
| 1e-10 | 34 ms | 40, t = 14 | 29,000 | 172 |
| 1e-20 | 17 ms | 195, t = 71 | 57,000 | 187 |
| 1e-30 | 42 ms | 349, t = 131 | 58,000 | 169 |
| 1e-50 | 1.3 s | 629, t = 243 | 63,000 | 174 |
| 1e-80 | 5.2 s | 1025, t = 406 | 71,000 | 152 |
| ordinary view, 1e-6 | - | - | 66,000 | 153 |
| ordinary view, 1e-3 | - | - | 113,000 | 87 |
| ordinary view, 0.3 | - | - | 169,000 | 55 |

The first row includes the start of the program.

The reference is in quad-double while 54 digits are enough and in `BigFloat` beyond. A pixel takes more steps than in
an ordinary wide view because a deep view sits on the boundary, where launches stay longest. An ordinary view as close to
the boundary costs the same: depth itself adds only the reference.

### FF renders these views today

The hand-over is an ordinary launch plane, so it can be written as User System text:
[OdeDeepZoom/henon-heiles-1e-30.txt](OdeDeepZoom/henon-heiles-1e-30.txt) is a view 2e-30 wide. FF's own tracer at tolerance
1e-12 differs from the truth in 2.2 % of 1025 pixels (5.6 % when handed over at 1e-8 instead of 1e-6, as the rule says).

```bash
FracturingFog.com --batch --fractal UserSystemBasins --x 0 --y 0 --zoom 1 --width 480 --height 270 --gpu off --param "UserSysText=@Docs/Technical/OdeDeepZoom/henon-heiles-1e-30.txt" --param UserSysMaxTime=500 --param UserSysTolerance=1e-12 --param UserSysMaxStep=0.1 --param UserSysInitialStep=0.001 --param UserSysStepBudget=1000000 --out deep.png
```

## What a deep picture looks like

![A view 2e-30 wide of the Hénon–Heiles exits: straight parallel stripes](OdeDeepZoom/henon-heiles-1e-30.png)

Straight stripes, at every depth. A deep view shows only the directions in which the flow stretches. In
Hénon–Heiles, one direction stretches exponentially; along the other nothing happens. At 1e-30 the picture had
been stretched 1.7e22 times one way and less than 1e-16 of that the other way (the limit of the
measurement). The same holds for every flow with two degrees of freedom and a conserved energy: the three-body
problem in the plane, the two-centre black hole shadows, two-dimensional user potentials.

Three degrees of freedom allow two stretching directions, but the faster one still wins. The test was a potential
with the symmetry of a tetrahedron, V = (x² + y² + z²)/2 + xyz, with four exits (FF's own pick; a prior-art search is due
before it ships as a preset). A random boundary point gives stripes again, at the same limit. Only where symmetry
makes the two stretches equal does the picture stay two-dimensional: round the launch straight along an axis, the
ratio is 0.14 at 1e-30, and the view is full of islands like the one at zoom 1.

Two consequences:

- For a stripe picture, one line of launches is the whole picture. A 4K frame would need a few thousand traces.
- Views worth looking at must be searched for, at the symmetric orbits of spatial systems.

## Dimension of the boundary against depth

Method: 160 boxes of one size, each holding a boundary, in 4 independent groups. Cut each into 16, count
the parts that hold one, and pick the next 160 among those at random. The dimension between the two sizes is
ln(mean count)/ln 16. This is Knuth's (1975) tree estimate with a population (Grassberger 2002). A smooth boundary gives 0
on a line, a fractal one something between 0 and 1; the boundary in the plane has 1 more.

| System | From, to | Dimension | Trend |
|---|---|---|---|
| Hénon–Heiles, E = 0.25 | 6e-4, 1e-31 | **0.768**, scatter 0.011 | none (0.770, 0.766) |
| Hénon–Heiles, E = 0.20 | 6e-4, 1e-31 | 0.901, scatter 0.008 | none (0.903, 0.901) |
| Hénon–Heiles, E = 0.18 | 6e-4, 3e-23 | 0.954, scatter 0.006 | none (0.955, 0.953) |
| Tetrahedral potential, E = 0.9 | 6e-4, 3e-29 | 0.900, scatter 0.011 | none (0.899, 0.900) |
| Roulette with friction | 2e-3, 9e-17 | 0.31 falling to 0.07–0.17 | falls |
| the same | 9e-17, 2e-20 | 0.00 ± 0.01 | smooth |

"Trend" gives the mean of the upper and the lower half of the levels.

- **Hénon–Heiles at E = 0.25** has no stable islands left (Nieto et al. 2020). The dimension is constant over 28 orders of
  magnitude, and equals the value from the dynamics: 1 − (escape rate)/(Lyapunov exponent) = 1 − 0.0954/0.4129 =
  **0.769**, measured on 400,000 launches with the Kantz–Grassberger relation (as given by Altmann et al. 2013).
- **At E = 0.20 and 0.18** islands exist, and the dimension should creep up towards 1 with depth (Lau, Finn & Ott 1991, as
  cited by Chen et al. 2017; not read). **Not seen** on this line to 1e-31 and 3e-23. A longer line or one through an island
  may show it.
- **With friction and no drive** the boundary is fractal only down to a finite size. This is the remark in Wagemakers (2025)
  that the issue asked about: it concerns such systems, not Hénon–Heiles. It comes from Chen, Nishikawa & Motter (2017),
  who find no interval below 1.0e-16 on this line; FF's count drops to 0 at 9e-17.

## Checks against something else

| Check | Result |
|---|---|
| Truth with a tolerance a million times smaller | same fates, 0.0 % of 1025 |
| Reference against the classical Runge–Kutta method | converges to it as the fourth power of the step |
| Double trace against the truth, whole view | 0.0 % of 1025 |
| FF's adaptive integrator from the hand-over | 2.2 % at 1e-30 |
| Boundary dimension against escape rate and Lyapunov exponent | 0.768 counted, 0.769 from the dynamics |
| Bisection of Chen et al. (2017), appendix D: last third fate at 0.1·2⁻⁴⁶ = 1.42e-15 | 40 of the 132 paths near v = 2.418 end there, the most common value; 124 end between 2⁻⁴³ and 2⁻⁴⁸ |

The paper does not say which half of the interval it keeps when the midpoint has a third fate, so FF follows both.

## Prior art

Nothing here is claimed as new. The parts are known:

- **An offset from a reference orbit**, integrated without subtracting nearly equal numbers, and a new reference when the
  offset has grown: Encke's method in celestial mechanics (Hernandez & Holman 2021; Bartram & Wittig 2021).
- **A neighbourhood carried along one orbit**: variational equations, and "jet transport" for higher orders (Gimeno et al.
  2023). Taylor packages do this with many digits.
- **Basin boundaries to 1e-27**: Chen, Nishikawa & Motter (2017), with every trajectory in quadruple precision.
- **One reference for a whole picture**: escape-time deep zoom (K. I. Martin; mathr 2021).

A short search found nobody who combines them for deep pictures of basins. That is "not found", not "new".

Two notes in §3.9 and the issue were wrong. The "MP integrator" of #1993 is the Majumdar–Papapetrou one, not a
multi-precision one; FF had none, and the prototype adds one for polynomial flows. And the Wagemakers remark was not about
Hamiltonian basins.

## Slice plan

| Slice | What | State |
|---|---|---|
| 1 | Deep zoom for the built-in Hénon–Heiles exits: exact centre, reference in quad-double and `BigFloat`, hand-over inside `HenonHeilesScene`, CPU and double GPU, `--batch`, Command builder, help | **filed: #2408** |
| 2 | Taylor series for system texts (÷, √, powers, sin, cos, exp), so that every smooth User System, the three-body problem and user Hamiltonians zoom the same way | not filed yet |
| 3 | Dimension against depth as a readout and a batch report | not filed yet |
| 4 | Single-precision GPU route with the followed offset | not filed yet |
| 5 | Finding deep views with two equal stretches; the tetrahedral potential as a preset | not filed yet |

Slice 1 is enough for "zoom on without hitting the floor". Slices 2 and 3 carry the value; 4 and 5 only if the
pictures turn out to be wanted.

Outside the method: texts with `min`, `max`, `abs`, `if` or a fixed-step method (no Taylor series, or another map
altogether), and discrete maps, which need the escape-time method.
