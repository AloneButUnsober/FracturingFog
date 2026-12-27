# End-of-the-world branes as reflection groups — spike (#2191)

Issue: #2191 (epic #850), idea: [Theoretical-Fractal-RnD.md](Theoretical-Fractal-RnD.md) §2.14.
Prototype: `Probes/EowBranes.cs`, run with `--eowbranesprobe` ([Probes/README.md](../../Probes/README.md)); equation texts and the sphere list in
[EowBranes/](EowBranes/).
Sources: [Resources-Bibliography.md](../Resources-Bibliography.md#eow-branes), *End-of-the-world branes*.

> **Theoretical construct (AdS/BCFT); no observational data.** Nobody has seen such a brane, an extra dimension or a holographic dual of our universe.
> The model assumes a negative cosmological constant; ours is positive.

**Question.** Does a boundary theory with several holes, and the branes over them, give a real fractal, and can FF draw it and measure its dimension?

**Answer.** Go.

- **The fractal is real and exact.** Over each round hole stands a hemisphere, the brane. Mirror images in the hemispheres pile up on a dust or a
  gasket. No branes over one hole or two holes do this; it starts with three.
- **FF draws the boundary picture today.** One reflection per iteration is a User Equation of five lines. The shipped app takes 0.4 s for
  1120 × 1120 pixels, and the number of reflections equals the prototype's at all 160,000 pixels of three test views.
- **The dimension δ is known to eight digits and more.** An operator method gives it in milliseconds. It agrees with McMullen's table, with a published
  value for genus 2, with McMullen's own algorithm, and with counting.
- **δ means something.** The sum over images that builds a light field's correlator grows by the same operator's eigenvalue per reflection. It converges
  for weights above δ and not below.
- **In 3D the shipped Kleinian type shows the outer hemispheres only.** The images sit inside them. They need a cut.

Next slice: #2419, presets only. A defect found on the way: #2418 (ripples on Kleinian spheres).

![Reflections in three and four holes](EowBranes/nested.jpg)

*Black: the plane where the boundary theory lives. Colour: the hole a point is reflected out of first; every ring is one more reflection. Left: three
holes, δ = 0.7006. Middle: four holes, δ = 0.9973. Right: four holes nearly touching, δ = 1.2839, close to the Apollonian gasket.*

## 1. The model, as the papers state it

| Statement | Source |
|---|---|
| A theory with a boundary is dual to a piece of anti-de Sitter space that ends on a brane; on the brane K_ab = (K − T) h_ab | Takayanagi 2011 |
| With tension T = 0 the brane has K_ab = 0, so it is a mirror. Over a disc it is the hemisphere. With T = tanh ρ it is a cap over the same circle, at distance ρ from the hemisphere | Fujita, Takayanagi & Tonni 2011, eqs. (2.20), (3.6) |
| A plane with n holes doubles to a closed surface of genus n − 1 (Schottky double) | Lap et al. 2024; Wang et al. 2025 for the gravity side, with K_ab = 0 on the mirror |
| Mapping one circle to its mirror image in the unit circle generates the group, θᵢ(z) = dᵢ + qᵢ² z / (1 − d̄ᵢ z) | Lap, Müller, Schäfer & Seidl 2024, eq. (A.1) |

The probe confirms that θᵢ is the reflection in the unit circle followed by the reflection in circle i (to 10⁻¹⁵). So the reflections in the circles, taken
in pairs, are their group, and both have the same limit set. Their map from round holes to parallel slits also comes out: with ten reflections in the product
of eq. (2.1), four circles land on four vertical slits to 8 × 10⁻⁶.

**What the issue got wrong.** It says that no paper links the limit set, its dimension and holography. One does, for closed surfaces: Dong, Maguire,
Maloney & Maxfield (2018) show that δ of the limit set is the weight below which a scalar field makes the handlebody unstable, show pictures of the sets, and
map δ over the shape of the surface. What we did not find in a paper is the version with boundaries and branes. The step is short, since a tensionless
brane is a mirror, and we claim nothing more than having taken it and checked it.

## 2. How many holes

| Holes | Limit set |
|---|---|
| 1 | none |
| 2 | two points, δ = 0 |
| 3 | dust on a circle, δ ≤ 1. Three separate circles always have a common perpendicular circle, and every reflection keeps it (200 random triples: to 3 × 10⁻¹⁵) |
| 4 and more | in general dust spread over the plane, and δ can pass 1. Holes in a ring still give dust on a circle |
| 4, all touching | the Apollonian gasket, δ = 1.305687 |

Four equal caps at the corners of a tetrahedron:

| Size of a cap | Distance of neighbouring branes | δ |
|---|---|---|
| 10° | 4.459 | 0.245938 |
| 30° | 2.146 | 0.493150 |
| 45° | 1.099 | 0.814251 |
| 50.06° | 0.717 | 1 |
| 54° | 0.272 | 1.226514 |
| 54.7° | 0.059 | 1.297838 |
| 54.7356°, touching | 0 | 1.305687 (McMullen 1998; Vytnova & Wormell 2025) |

As the holes shrink, δ goes to 0, but only like 1 / log of the size.

## 3. The dimension

δ is the exponent at which the operator (L h)(z) = Σ |ρᵢ′(z)|^δ h(ρᵢ z) has the leading eigenvalue 1, with one term for every hole that z is not
in. The prototype writes h as a polynomial in z and z̄ on the discs of two reflections. The operator then splits into small matrices, about 60 lines of
code without a library.

| Check | Result |
|---|---|
| McMullen 1998, Table 12: three equal holes, 1° to 119° | 118 of 119 equal in all 8 digits, one differs by 6 × 10⁻⁹ |
| Dong et al. 2018: genus 2 at x = 1/2 | **0.189124003**, all nine digits. We solve the uniformisation ourselves: holes of 31.5566° |
| McMullen's algorithm, written separately | the same for three and four holes, to its own accuracy (10⁻⁷ with 124,098 blocks at 110°) |
| Boxes on 10⁶ points of the dust | within 0.02 |
| Images of a point in hyperbolic space within distance R grow like e^{δR} | within 0.004 |
| FF's `FractalDimension` (pair counts, from the Cosmic Web) | within 0.02 **if** its range is widened to six decades. With its default range (box / 1000 to box / 4) thin dust comes out up to 0.20 too high |

So the shipped pair counter is not the right tool for this dust, and the operator is. It is also the method of the idea card *Hausdorff dimension from an operator,
not box counting* (#2238), which this prototype serves.

Cost: 119 values in 3 to 7 s, one arrangement of four holes in about 5 ms, a map of 24,000 arrangements in 9 s on 12 threads.

![δ with a fourth hole](EowBranes/delta-map.jpg)

*δ over a two-dimensional family: three holes are fixed (grey), the fourth is centred at the pixel and as large as fits at distance 0.3 from the nearest brane.
Lines every 0.05; the white line in the middle is δ = 1. Blue 0.68, yellow 1.07.*

## 4. What δ decides

For T = 0 the two-point function of a light field with weight Δ is a sum over all images of one point, Σ (|γ′(w)| / |z − γw|²)^Δ (eq. (4.8) of Dong et al.,
with the reflections added).

- **Growth.** Adding one more reflection multiplies the shell of images by the operator's eigenvalue λ(Δ). For Δ > δ it is below 1 and the sum converges. For
  Δ < δ it is not, and by Dong et al. the geometry is unstable there.
- **The sum respects the boundaries.** Nothing flows across a circle. What is left over after seven and eight reflections shrinks by 0.121 for Δ = 2 (λ = 0.121)
  and 0.592 for Δ = 1 (λ = 0.599). For Δ = 0.4 < δ it does not shrink.
- **The product formula of Lap et al. converges only for δ < 1.** Its factors differ from 1 by about |γ′|. The error falls by 0.124 per level; λ(1)² is
  0.112. This does not touch their results, which use small slits.

![Correlator of a light field](EowBranes/two-point.jpg)

*One point fixed, on the left; brightness is the correlator with the other point at the pixel. Weights 0.8, 1 and 2; δ = 0.6814.*

δ < 1 matters only for fields with Δ < 1, which need a special boundary condition. δ > 1 would matter for ordinary ones.

## 5. Tension

- **The group does not know T.** The boundary circles fix it, so limit set and δ stay. T moves each brane by the distance ρ = artanh T from its hemisphere.
- **But the meaning is lost.** For T ≠ 0 a brane is no mirror, so images do not give the correlator, and nothing says that δ is still its critical weight.
- **Two branes touch at T = −tanh(d / 2)**, where d is the distance of the hemispheres.
- **T decides which geometry wins**: separate branes, or one brane that joins all holes. The tension adds (c / 6) artanh T for every unit of Euler number
  (Wang, Wang & Wei 2025). The rest of the difference follows from the uniformisation (Dong et al. 2018, after Faulkner 2013).

For two holes this reproduces eq. (4.20) of Fujita, Takayanagi & Tonni to 6 × 10⁻⁸. For three and four equal holes in a ring we found no published
values. Below the listed distance the joined brane wins:

| T | 2 holes: distance | 3 holes: distance, δ | 4 holes: distance, δ |
|---|---|---|---|
| −0.6 | 4.820 | 5.623, 0.1232 | 5.963, 0.1776 |
| −0.3 | 3.821 | 4.440, 0.1559 | 4.667, 0.2244 |
| 0 | π | 3.652, **0.1891** | 3.813, 0.2711 |
| 0.3 | 2.583 | 3.015, 0.2280 | 3.128, 0.3244 |
| 0.6 | 2.048 | 2.414, 0.2818 | 2.486, 0.3951 |

- In all these cases the branes join long before they touch.
- **The pretty pictures are the losing geometry.** With T = 0, holes in a ring and δ above the listed value, the joined brane has the lower action. The separate
  branes are still a solution. A view must say so. Dong et al. say the same of their pictures with δ > 1.
- Limits of the table: equal holes in a ring, and only these two geometries. Three or more holes also allow some branes to join and others not; that was
  not compared.

## 6. In FF

![Shipped app](EowBranes/app.jpg)

*The shipped app. Left and middle: User Equation, four and six holes, theme Cividis. Right: Kleinian with a custom sphere list, theme Painted.*

**Boundary picture: User Equation.** `if abs(z - (c)) < r then c + r²/conj(z - (c)) else …`, one line per hole, and `1e9` at the end.

- Seed z₀ = `c`.
- The constant `1e9` ends the orbit outside all holes. Because the last value is always the same, the bands are flat. Ending the orbit with the *Bail if* condition
  instead brings in the smooth-colour formula, which has no meaning here and draws false borders.
- Escape radius 10⁶. A point near a hole's centre lands far away, and the default radius of 32 ends such an orbit early (39 wrong pixels of 160,000 at 50°).
- For a hole that is the outside of a circle, turn `<` into `>`.

```
FracturingFog.com --batch --fractal UserEquation --equation-source "<four-holes-close.txt, line breaks as \n>" --param UserEquationSeed=c --param UserEquationEscapeRadius=1e6 --x 0 --y 0 --zoom 0.9 --iter 200 --theme Cividis --out four.png
```

**3D: Kleinian, custom spheres.** The generator list takes the hemispheres as spheres with centres in the plane y = 0 (`spheres.json`). No change to
`KleinianCalculator` is needed. `IndrasGroup` does not fit: it is built for two generators and four letters.

- Only the outer spheres show, because every image lies inside one of them.
- The spheres have ripples. The normal is off by 18.7° in the median on a single sphere, since the distance has no sign inside. Filed as #2418.

![Hemispheres, cut open](EowBranes/domes.jpg)

*Prototype. The branes over four holes, cut open by a vertical plane. Left: T = 0, with images down to seven reflections and the boundary picture on the floor. Middle: nearly
touching. Right: tension −0.3 without images; the caps reach over their circles towards each other.*

## 7. Slices

1. **#2419 presets**: three User Equation presets with regions, one Kleinian region, help and batch. Medium.
2. **Not filed: circles as mirrors, a family of its own.** Place holes with the mouse; colour by first hole, parity, number of reflections or the sum over images; GPU and
   deep zoom.
3. **Not filed: δ as a readout** from the operator, with the idea card attached to #2238.
4. **Not filed: a cut plane for the Kleinian type**, so that images inside show.
5. **Not filed: tension** as a setting of the 3D view.

## 8. Predictions, written before measuring

| Prediction | Outcome |
|---|---|
| Three holes: dust on a circle, δ ≤ 1 | held |
| The operator reproduces McMullen's table | held |
| δ = 0.189124003 at holes of 31.5° to 31.7° | held, 31.5566° |
| δ passes 1 only close to touching; with four holes the gasket is the largest | first half held for four caps, at distance 0.72; the second was not tested |
| Two branes meet at T = −tanh(d / 2) | held |
| The reflections run as a User Equation | held, once the escape radius is raised |
| FF's pair counter is good to 0.05 | **wrong** with its default range, up to 0.20 off |
| Shells of images grow like the eigenvalue to 10⁻⁶ after ten | **wrong**. Two close neighbours lose only e^(−d) per reflection, so near touching the limit is reached slowly (7 × 10⁻⁴ after 13) |
| The Kleinian type hides the inner images | held |
