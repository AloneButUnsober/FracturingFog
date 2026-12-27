# The Mandelbrot set as a gravitational lens — spike (#2131)

Issue: #2131 (epic #850), idea: [Theoretical-Fractal-RnD.md](Theoretical-Fractal-RnD.md) §3.7.
Prototype: `Probes/MandelbrotLens.cs`, run with `--mandellensprobe` ([Probes/README.md](../../Probes/README.md)).
Sources: [Resources-Bibliography.md](../Resources-Bibliography.md#mandelbrot-lens), *The Mandelbrot set as a gravitational lens*.

**Question.** The potential of the Mandelbrot set M (the Green function G behind smooth colouring) obeys the same equation as the
potential of a thin gravitational lens. Is the lens it defines right, stable to compute, cheap, and worth looking at?

**Answer.** Go, on all four counts. The maths of §3.7 holds, with one factor of 2 corrected. Double precision is enough. A full
magnification map takes 0.3 s on the CPU. Two results were not expected and make it cheaper than planned:

- **A finished FF frame already holds the lens.** The deflection can be read from the stored smooth count, distance estimate and
  normal, at 1e200 as well as at 1. A deep "sky through the fractal" needs no new iteration code.
- **Stopping the iteration early is a star field.** After step n the lens is exactly 2^(n−1) equal stars at the centres of the
  components. One parameter goes from a single star to the Mandelbrot lens.

![Sky seen through M at strength 0.3, 1 and 3, and at the point i at a half-width of 1e-100](MandelbrotLens/sky-views.jpg)

*A made-up sky seen through M at k = 0.3, 1, 3 (left to right, top to bottom), and round the point i in a view 2e-100 wide
(strength set by the view).*

## The lens

With ψ = k·G and complex coordinates (Bourassa & Kantowski 1975, Witt 1990), a ray that crosses the lens plane at θ comes from

    β = θ − k·conj(Φ′(θ)),    det A = 1 − k²·|Φ″(θ)|²,    critical curves: |Φ″| = 1/k

where Φ is the complex potential, G = Re Φ. For the iteration start at z = c with z′ = 1, z″ = 0:

    z″ ← 2(z′² + z z″),  z′ ← 2 z z′ + 1,  z ← z² + c;   after n steps  Φ′ = 2⁻ⁿ z′/z,  Φ″ = 2⁻ⁿ (z″/z − (z′/z)²)

- **Correction to §3.7:** counting from z₀ = 0 the factor is 2^−(n−1), not 2^−n. With 2^−n the lens has half its mass.
- On M there is no deflection. All mass k lies on the boundary, and a piece of the boundary weighs as much as the share of external
  angles that land on it.
- From afar it is a point lens at −1/2 (not at 0), the centre of the Laurent series.
- For a Julia set of z^d + c start at the pixel, with z′ ← d·z^(d−1)·z′.

## 1. Is it right?

Every check compares with something that does not use the recurrence.

| Check | Result |
|---|---|
| Julia set c = 0 (unit disc): Φ′ = 1/z, Φ″ = −1/z² | worst relative error 4e-12 |
| Julia set c = −2 (segment): Φ′ = 1/√(z² − 4) | 2e-12 |
| M against its Laurent series (Jungreis 1985, Ewing & Schober 1992; 1000 terms) at \|w\| = 1.05 to 3 | 2e-12 or better |
| Laplacian of G by differences, 5000 points outside M | zero to 8e-4 of \|Φ″\| |
| Φ″ against differences of Φ′ | 1e-5 |
| Mass inside \|c\| = 2.5 | 1.0000000000 |
| Mass left of −3/4 (rays 1/3 and 2/3 say 1/3) | 0.33333334 |
| Mass left of −1.54369 (rays 5/12 and 7/12 say 1/6) | 0.16666670 |
| Deflection at −2 − ε against √(1/(6ε)) | ratio 1.000000 at ε = 1e-8 |
| Iteration stopped after step 4, 7, 10 against FF's star-field lens with 8, 64, 512 stars at the roots | 3e-14 |
| Central caustic for large k against the four-cusped astroid of half-width 1/(2√k) from the 1/8 term | within 0.5 % at k = 10⁶, within 5 % at 10⁴ |
| Magnification at k = 25 against Paczyński's A(u), u = 0.1 to 2 | unit disc 1.000 to 1.001, M 1.001 to 1.019 |

The last row needs one addition: a source behind the set is also seen straight through it, so the magnification is A(u) + 1 there. That is
why the outline of M itself shows in the maps below. At k = 25 the M lens is not quite a point yet, hence the 1.9 %.

The star row is the most useful one. The n-th iterate of 0, as a polynomial in c, has the centres of all components whose period divides
n as its roots, so its logarithm is the potential of equal stars there. That these stars tend to the harmonic measure of M is Levin's
theorem (1990; stated in Gauthier & Vigny 2016). It also gives an image count: N stars make at most 5N − 5 images (Khavinson &
Neumann 2006; the bound is reached, Rhie 2003), so the limit can have infinitely many.

![Lens of 1, 2, 4 ... 256 stars at the component centres, k = 1](MandelbrotLens/star-series.jpg)

*Magnification maps of 1, 2, 4 … 256 equal stars at the component centres, total mass 1.*

## 2. Is it stable, and where are the critical curves?

Relative error in double against quad-double, median (95 % of the points below), 400 points per row:

| Distance to M | Φ′, bailout \|z\| > 100 | Φ′, \|z\| > 10⁸ | Φ″, \|z\| > 10⁸ |
|---|---|---|---|
| 1e-2 | 2e-6 (8e-5) | 9e-16 (3e-15) | 1e-15 (4e-15) |
| 1e-6 | 2e-6 (7e-5) | 8e-12 (3e-11) | 3e-12 (1e-11) |
| 1e-10 | 3e-6 (7e-5) | 7e-8 (3e-7) | 2e-8 (1e-7) |
| 1e-12 | 1e-5 (7e-5) | 7e-6 (4e-5) | 3e-6 (2e-5) |

- The error is that of the rounded position, about 1e-17 over the distance. The subtraction in Φ″ costs nothing extra: both terms are only
  log|z| times larger than their difference.
- The bailout adds about 1/|z|². FF's usual radius of 512 is enough for pictures; 1e8 gives everything a double has.

Critical curves, on a 3000² grid over [−2.6, 0.6] × [−1.6, 1.6]:

| k | Outer curve: left, right, top | Outside area with negative parity | Pockets of more than 20 pixels |
|---|---|---|---|
| 0.1 | −2.07, 0.25, 0.71 | 3 % | 20 |
| 0.3 | −2.16, 0.39, 0.75 | 9 % | 98 |
| 1 | −2.36, 0.52, 0.86 | 27 % | 122 |
| 4 | −2.98, 1.37, 1.96 | 63 % | 54 |
| 16 | −4.69, 3.52, 3.92 | 98 % | 36 |

- One outer curve surrounds M. Inside it the image is mirrored, except in **pockets** where |Φ″| is small again: the narrow valleys
  between the bulbs and round the zeros of Φ″. Each pocket has its own critical curve, and its caustic is one of the small
  three-cornered shapes in the maps.
- The number of pockets keeps growing with resolution (k = 1, more than one pixel: 392, 815, 2032 at 1500², 3000², 6000²), so the
  caustics have detail at every scale. This is a count on a grid, not a proof.
- Useful strengths: **0.1 to 3**. Below, the caustics hug the boundary; above, M disappears inside its own Einstein ring.

![Magnification maps for k = 0.1, 0.3, 1 and 3](MandelbrotLens/magnification-maps.jpg)

*Brightness of a source at each place behind the lens, k = 0.1, 0.3, 1, 3.*

## 3. Deep zoom

**The derivatives.** Carried in units of the view (s·z′ and s²·z″, s = half-width), they stay near 1 at escape at any depth, so plain
doubles do and no wider type is needed. Terms that underflow early do not matter. With perturbation and rebasing, 600 random
pixels per view:

| View | Steps | Φ′ against quad-double | Φ″ | With bilinear steps (tolerance 2⁻²⁴): steps, Φ′, Φ″ |
|---|---|---|---|---|
| i, 1e-30 | 88 | 9e-16 | 6e-15 | 31, 6e-8, 4e-8 |
| tip −2, 1e-30 | 56 | 4e-16 | 4e-15 | 20, 6e-9, 2e-9 |
| spiral M(24,1) near −0.7757 + 0.1365i, 1e-30 | 1683 | 6e-13 | 1e-12 | 457, 9e-8, 2e-7 |
| the same, 1e-100 (against plain perturbation) | 5928 | - | - | 461, 9e-8, 2e-7 |

A bilinear step δ → Aδ + B·δc carries the derivatives as z′ → A·z′ + B and z″ → A·z″. The second-order term it drops is of the same
size as the one it drops for δ, so the same tolerance covers both. FF's LA and BLA paths carry z′ this way already; z″ would be one more line.

**What the frame already holds.** The deflection has the direction of the stored surface normal and the length G / (distance estimate),
and G = 2^(−smooth count) up to a constant. Measured on frames of FF's own renderer (`buffers`):

| View | Route | Error against the lens recurrence, median (95 %) |
|---|---|---|
| i, zoom 1e10 | SP | 7e-7 (1e-5) |
| i, zoom 1e30 | QD-PT | 1e-6 (3e-6) |
| i, zoom 1e100 | OD-PT | 6e-6 (1e-5) |
| tip −2, zoom 1e200 | AP-PT | 5e-6 (1e-5) |

Only Φ″ (critical curves, exact footprints) is missing from a frame. One caution: the smooth count is a float. Past about 100,000
iterations its steps are 0.5 % of G and more, so G should come from the whole-number count and the stored final z.

**The strength has to follow the view.** Near a point where the set repeats itself under a factor ρ every p steps, G shrinks as
distance^a with a = p·ln 2 / ln|ρ| (own derivation; predicted 0.80, 0.50 and 18.25 for the three places, measured 0.82, 0.52 and 17.8 from the
steps at 1e-100). The deflection goes as distance^(a−1). At a fixed k it is 1e+14.7 at the tip and 1e-471 at the spiral, both at 1e-30:
useless either way. Setting k so that the typical deflection is a fixed part of the view gives good pictures at every depth.

## 4. Which way to draw it

| Route | What it shows | Cost here (12 threads) |
|---|---|---|
| Look-up per pixel in the lens plane | the sky as seen through the fractal | 0.28 s for 960 × 720 at 16 samples |
| Rays shot into the source plane (as #1948) | brightness map with the caustics | 65 million rays, 0.3 s for 800 × 800 |
| ψ on a grid, differences and interpolation | the same, for a lens that is only known as a map | see below |

- **Both routes are worth having.** They show different things, and neither needs a GPU kernel to be interactive.
- **Zooming into the brightness map** needs rays only from the parts of the lens plane that can reach the view. Skipping blocks with the
  exterior distance bound gives exactly the same counts (0 of 160,000 pixels differ) and makes the cost nearly independent of the zoom:
  20 million rays and 0.3 s for a view 0.004 wide, where shooting everything would take 4 million million. Blocks very close to M are too many
  and are left out below a size limit; at a limit of 0.003 that loses 2.5 % of the mean brightness of a view 0.4 wide.
  Without a limit a view 0.04 wide did not finish in a minute and a half.
- **A grid of ψ is good enough for a full view.** At 1024² the deflection error is 1e-6 in the middle and more than 0.01 in 1.0 % of places,
  all next to M; at 4096² 0.3 %. So one shooter can serve this lens, star fields and the cosmic web (#2140), with the
  exact map used wherever there is one.

![Zoom into the k = 1 map near -0.96: 0.4 and 0.04 wide](MandelbrotLens/map-zoom.jpg)

*The k = 1 map round β = −0.96, 0.4 and 0.04 wide.*

## 5. Other families

| Family | Works? |
|---|---|
| Multibrot (z^3, z^5), Julia sets: rabbit, dendrite, dust, z^4 + c | Yes. Mass 1.000000, Laplacian zero, Φ″ matches differences |
| Any polynomial in z with an analytic step | Should: Φ′ = z′/(dⁿ z). Not tested |
| Burning Ship, Tricorn | No. G exists but is not harmonic. On a 2000² grid the "mass" well outside the set is +10.1 and −9.2 for the Burning Ship and +2.9 and −1.9 for the Tricorn, for a total of 1. Such a lens would need negative matter |
| Newton, Magnet and other rational maps | No potential of this kind |

## 6. Prior art

Three web searches on 2026-12-27, one of them a deep one, after the one of 2026-12-02. Found: the lens equation as a harmonic map and its
image counts (Khavinson & Neumann 2006 and later work, surveyed by Bénéteau & Hudson 2018), harmonic measure of M, and many
fractal shaders. Not found: anyone using the potential of M or a Julia set as a lens; the only hit was FF's own issue. The
forums were not searched by hand. **This is not proof that it is new**, and help texts should say what it is built from: Douady &
Hubbard's potential, Levin's theorem and standard lens theory.

The 2D gradient-map card in the [Idea Parking Lot](Idea-Parking-Lot.md) uses the same formula with the opposite sign of k. It can reuse the
shooter of slice 1.

## Slices

| # | What | Status |
|---|---|---|
| 1 | Any thin lens in the magnification map: Mandelbrot, Multibrot and Julia potential, component-centre stars with an animatable n, a ψ(x, y) text (P9 of #2159); shared shooter (F-F) with block skipping | **#2410**, high |
| 2 | Sky through the fractal at any depth, from the stored frame buffers, with a strength that follows the view | **#2411**, high |
| 3 | Critical curves and caustics as lines, image parity, exact footprint for the sky: z″ in the shallow and deep paths | not filed |
| 4 | Sky view for star fields and ψ texts in the Microlensing type, sharing the backgrounds of slice 2 | not filed |
| 5 | Lensing by the cosmic web on the same shooter | #2140, exists |

Colour: magnification suits a sequential theme; parity suits a diverging one (blue / amber, not red / green).

## Limits of this spike

- Probe code only. No type, theme, help or batch flag was added, and the GPU was not used.
- The sky in the pictures is a made-up test background inside the probe.
- The block size limit was tried at one place of the map only.
- FF frames were compared for zoom 1e10 to 1e200 at two places with low iteration counts, on the CPU route. Slice 2 has to repeat it for the GPU
  routes and for high counts.

## Running it

```powershell
FracturingFog.com --mandellensprobe checks
```

Words: `checks` (default, 2 s), `precision`, `critical`, `view`, `map`, `stars`, `zoom`, `grid`, `families`, `deep`, `buffers`. Pictures go to
`%TEMP%\ff-mandellens`.
