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
- **Mirror balls do the same.** The Wada photograph of 1999 and the branes share outlines and the order of the images, not their sizes (section 7).
- **Tension takes the Wada property away** from four touching holes and lowers the dimension; three separate holes keep theirs (section 8).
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

## 7. Branes and mirror balls

*Added 2026-12-29. The author of FF noticed that `nested.jpg` looks like the reflections in the first three balls of a Wada stack, the ones that rest on the
table. Probe: `--eowbranesprobe mirrors`; pictures: `view`.*

A brane without tension is a mirror, so a stack of mirror balls ([Sweet, Ott & Yorke 1999](../Resources-Bibliography.md#sweet-ott-yorke-1999)) and a set of branes do the same thing: a line goes from
mirror to mirror, never twice in a row to the same one, until it finds an opening. We compared both from the middle of the stack.

**Only the balls show light.** The branes are drawn in hyperbolic space, the form of the model without time. Their lines are its straightest lines (geodesics), not paths of light. In
physics such lines, also those reflected at a brane, serve to estimate correlators of heavy fields; the angles at the brane are equal, as with a mirror
([Kastikainen & Shashi 2022](../Resources-Bibliography.md#kastikainen-shashi-2022), one brane). (Clarified
2026-12-29: a comment in the probe called them light rays.)

![Branes above, mirror balls below](EowBranes/mirror-balls.jpg)

*Above: branes. Below: light on mirror balls of the same outline. Left: three mirrors apart. Middle: four nearly touching (54.6°). Right: four touching, coloured by the opening
through which the ray leaves; darker is more reflections.*

![Three touching](EowBranes/three-balls.jpg)

*Three touching mirrors. Left: branes. Middle: three balls on a table, from above. Right: the same, closer. Between two contact points every ball shows a chain of ever smaller images.*

**What is the same**

- **The outlines.** A ball that touches its three neighbours covers a cap of 54.7356° seen from the middle, the touching cap of section 2. The first mirror is the same at all
  6 million rays, for all five arrangements.
- **The order of the images.** All 93 orders of up to five reflections with three mirrors, and all 484 with four, occur in both.

**What is not**

- **The mirrors.** Balls are curved mirrors in flat space; branes are flat mirrors in curved space. A reflection in a brane keeps circles round. Balls flatten them.
- **The sizes.** Images shrink more slowly in the balls:

| Share of the view after | 1 | 2 | 3 | 4 | 5 reflections or more |
|---|---|---|---|---|---|
| three touching, branes | 75.0 % | 40.2 % | 21.9 % | 12.8 % | 8.1 % |
| three touching, balls | 75.0 % | 49.9 % | 31.5 % | 19.9 % | 12.8 % |
| four touching, branes | 84.5 % | 57.3 % | 37.2 % | 24.4 % | 16.4 % |
| four touching, balls | 84.5 % | 68.3 % | 53.6 % | 41.6 % | 32.2 % |

- **The dimension.** About 1.6 for the photograph (Sweet, Ott & Yorke), 1.3057 for the touching branes.

**The Wada property.** It needs three openings or more, with one common boundary.

- **Four touching holes have it**, as long as the branes have no tension (section 8). The plane between them falls into four openings. The reflections keep the gasket and no smaller closed set, and the rest of the plane is the images of
  four discs ([Lodge, Lyubich, Merenkov & Mukherjee 2023](../Resources-Bibliography.md#lodge-2023)), here one per opening. The edges of one disc's images, with their limit points, are a closed set that the
  reflections keep, so they are the whole gasket, for each of the four. That step is ours and short. The probe agrees: all four openings lie within 10⁻⁵ of 200 of 200 boundary points, for branes and for balls.
  Colouring by the first mirror instead, a control that has to fail, gives 0 of 200.
- **Three holes have it only in the plane through their centres**, where three gaps are left (200 of 200, both). Doubled over the branes this slice is a hyperbolic pair of pants, for which
  [Rossetto, de Andrade & Muller 2023](../Resources-Bibliography.md#rossetto-2023) had already found Wada boundaries by two numerical tests.
- **`nested.jpg` does not have it.** Its holes are apart, so the black plane is one opening.

**Is the link known?** On 2026-12-29 we found no paper that connects branes with the Wada property, or that compares the mirror balls with branes. arXiv has no abstract with "Wada" and "brane",
"holographic", "anti-de Sitter" or "Kleinian". Full-text searches in INSPIRE gave nothing on the subject; how complete they are is not known. OpenAlex lists two papers that cite Rossetto et al.; by their titles
neither is about branes. So: none found, not none exists. The nearest:

| Paper | Has | We saw nothing on |
|---|---|---|
| Rossetto, de Andrade & Muller 2023 | Wada boundaries of geodesics on a hyperbolic surface with three ends | branes, mirrors, limit sets |
| [Daza, Shipley, Dolan & Sanjuán 2018](../Resources-Bibliography.md#daza-shipley-2018) | Wada parts in the shadow of two charged black holes | branes |
| [Cornish & Gibbons 1997](../Resources-Bibliography.md#cornish-gibbons-1997) | fractal boundaries for a family of two-centre solutions, with a remark that interest in them comes from intersecting D-branes | Wada |
| [Reeves et al. 2021](../Resources-Bibliography.md#reeves-2021) | light that bounces off one end-of-the-world brane; apart from that, a remark that some light rays recall chaotic billiards | fractals, Wada |
| [Barkhofen, Faure & Weich 2014](../Resources-Bibliography.md#barkhofen-2014) | three reflecting discs and hyperbolic surfaces with three ends, treated with one zeta function | branes, Wada |

The second and third together come nearest to a link between branes and Wada. It is indirect, and D-branes are not end-of-the-world branes. Not all of these papers were read in full; the
bibliography says how far.

## 8. Tension and the basins

*Spike #2478, 2026-12-29. Probe: `--eowbranesprobe bentfour bentcontact bentopenings bentthree`, about two and a half minutes; picture: `bentview`.*

Section 7 has branes without tension. Tension T moves a brane to the distance artanh T behind its hemisphere and bends it; its edge on the plane stays. Paths start in the middle and
bounce at equal angles ([Kastikainen & Shashi 2022](../Resources-Bibliography.md#kastikainen-shashi-2022)). A direction gets the colour of the opening through which its path leaves. **What happens to the boundary between the
colours as T grows?**

**Answer.**

- **Four touching holes lose the Wada property as soon as T > 0.** Beside every contact point only two openings meet. This kind of loss is known; it is not our discovery (see below).
- **The dimension goes down without a jump**, from the gasket's 1.3057 towards 1.
- **Three separate holes keep both**: a dimension that falls steadily, and all three openings at every boundary point.

![Four touching holes at three tensions](EowBranes/bent-openings.jpg)

*Four touching holes from the middle, looking at a contact point (the centre of each picture). One colour per opening; darker is more bounces. Left T = 0, middle 0.1, right 0.5. Without
tension small discs of all colours crowd every contact point. With tension two colours meet there along a smooth line, and the discs draw back.*

### Four touching holes

| T | Dimension along arcs | the same, smooth curves taken apart | from pairs | two openings only, share of boundary points |
|---|---|---|---|---|
| 0 | 1.306 ± 0.002 | 1.303 ± 0.002 | 1.307 | 0 % |
| 0.01 | 1.292 ± 0.002 | 1.293 ± 0.001 | 1.295 | 11 % |
| 0.03 | 1.276 ± 0.002 | 1.273 ± 0.001 | 1.277 | |
| 0.1 | 1.215 ± 0.002 | 1.219 ± 0.002 | 1.222 | 63 % |
| 0.2 | 1.163 ± 0.002 | 1.155 ± 0.003 | 1.171 | |
| 0.3 | 1.121 ± 0.002 | 1.113 ± 0.003 | 1.139 | 89 % |
| 0.5 | 1.070 ± 0.001 | 1.053 ± 0.004 | 1.101 | 86 % |
| 0.7 | 1.044 ± 0.001 | 1.019 ± 0.008 | 1.074 | |
| 0.9 | 1.030 ± 0.001 | 1.007 ± 0.010 | 1.064 | 94 % |

- **Arcs:** random arcs are halved down to 2⁻²⁸ where neighbours part. The number of pieces grows as 2^((D − 1) k). **Pairs:** the uncertainty exponent of
  [Grebogi, McDonald, Ott & Yorke 1983](../Resources-Bibliography.md#grebogi-1983-final-state), 60 million pairs, distances 2⁻⁸ to 2⁻²⁰. The errors are the spread over the arcs, not the
  whole error: the columns differ by up to 0.06 at T = 0.9; the two plain fits differ by 0.034 at most, inside the 0.05 the spike allowed.
- **Above T ≈ 0.5 one number says too much.** The dimension found falls with the scale. At T = 0.9 an arc has 2.4, 2.8 and 3.3 pieces at 2⁻⁸, 2⁻¹⁶ and 2⁻²⁴, nearly the same
  amount added each time, as a logarithm does. That cannot be told from dimension 1. A dimension that shrinks with the scale is what
  [Chen, Nishikawa & Motter 2017](../Resources-Bibliography.md#chen-2017-slim-fractals) call a slim fractal.
- **The last column** counts openings within 10⁻⁸ of 100 boundary points. It grows as one looks closer: at T = 0.1 it is 12 % within 10⁻², 33 % within 10⁻⁴ and 52 % within 10⁻⁶. Controls: at T = 0 all four
  openings lie next to 99 to 100 % of the points at every distance; coloured by the first hole instead, none of 100 points has all four.

**Why the Wada property goes.** Holes 1 and 2 touch at a point p. With T = 0 their branes meet there at angle zero, and a path that climbs towards p comes back down. With T > 0 the branes lean
apart. A path that climbs high enough runs off into p. Take the plane that mirrors holes 3 and 4 into each other: it also mirrors their openings, and it holds an arc of directions
that run off into p. So on that arc only openings 3 and 4 can meet. We worked this out after the predictions were written and before the first run, and then measured it:

| T | 0.003 | 0.01 | 0.03 | 0.1 | 0.3 | 0.5 | 0.9 |
|---|---|---|---|---|---|---|---|
| the arc ends at an angle of | 0.23° | 0.76° | 2.2° | 6.3° | 14.6° | 20.1° | 26.9° |

Inside that angle around p we looked at 144,000 directions per tension. They show the two openings and no other (at most 258 stay undecided). The next opening starts right behind the end of the arc. At T = 0 a third opening is found as near as we looked (0.06°).
So the four openings no longer have one common boundary. Parts of the finely folded rest still touch all four.

**Known before us.** [Lai, de Moura & Grebogi 2000](../Resources-Bibliography.md#lai-de-moura-grebogi-2000) found that the exit basins of particles in three-dimensional potentials change from separate to connected at a critical energy, and that this has no
counterpart in two dimensions. [Fernández, Seoane & Sanjuán 2022](../Resources-Bibliography.md#fernandez-seoane-sanjuan-2022) say it in our terms, for four hills at the corners of a tetrahedron: while the hills touch, the four exits have one common
boundary; once they part, a path can leave over the edge between two exits, and only those two meet. Tension does the same to branes: the holes still touch, the branes no longer do.
[De Moura & Grebogi 2002](../Resources-Bibliography.md#de-moura-grebogi-2002) describe the mixture of a fractal part and single crossings that our second column fits. What we did not find is anyone who does this with branes or with tension.
We searched arXiv, OpenAlex and the web briefly, and read the titles of the papers that cite Rossetto et al. (2), Kastikainen & Shashi (41) and Gutkin et al. (35).

### Three separate holes

Holes of 110°, in the plane of their centres. Below T = −0.3245 the branes would cut each other.

| T | −0.3 | −0.25 | −0.2 | −0.18 | −0.15 | −0.1 | −0.05 | 0 | 0.05 | 0.1 | 0.3 | 0.6 | 0.9 |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| arcs | 0.957 | 0.879 | 0.827 | 0.809 | 0.784 | 0.750 | 0.721 | 0.696 | 0.674 | 0.655 | 0.593 | 0.532 | 0.490 |
| closed paths | | | 0.835 | 0.8170 | 0.7923 | 0.75669 | 0.72655 | 0.70055 | 0.67781 | 0.65769 | 0.59534 | 0.53349 | 0.49129 |

- **Closed paths** are a second method that shares nothing with the first: 567,970 paths that repeat, found with Newton's method, and the zero of a determinant built from how much each spreads its
  neighbours ([Jenkinson & Pollicott 2002](../Resources-Bibliography.md#jenkinson-pollicott-2002); that the dimension is such a zero is [McCluskey & Manning 1983](../Resources-Bibliography.md#mccluskey-manning-1983)). It gives McMullen's 0.70055063 at T = 0 to six digits.
  At T = −0.25 and −0.3 it had not settled with 17 bounces.
- **The arcs come out low**, by 0.009 at most. Trust the closed paths.
- **No kink near T = −0.18.** From there on the third brane cuts some straight paths between the other two. It cuts none of the closed ones, down to −0.3, so the fractal does not notice.
- **All three openings** lie next to every one of 100 boundary points at all 13 tensions, down to 10⁻⁸.

### The predictions

Written on 2026-12-29 before any measurement, in the card [*Branes with tension*](Idea-Parking-Lot.md).

| Prediction | Outcome |
|---|---|
| 1. T = 0 gives 0.7006 and 1.3057, each within 0.02 | held: 0.7006 and 0.696; 1.306 and 1.307 |
| 2. Three holes: the dimension falls steadily, no jump at T = 0 | held at 13 tensions |
| 3. Three holes: all three openings at every boundary point | held |
| 4. Four touching: Wada stays for T > 0; the dimension drops below 1.3057 | **first half wrong**; second half held |
| 5. Four touching never come near 1.6 | held: 1.3057 at T = 0 is the largest |

**How far to trust it.** Numbers and an argument, not a proof. The paths were compared with the circle reflections of section 7 (T = 0, 400,000 paths, no difference) and, in a throwaway script, with 160 digits at
1,800 directions 10⁻⁵ to 10⁻¹² from a boundary: 1,782 agree, and in the other 18, all at T ≥ 0.5, the probe says "undecided", never a wrong opening. The first version ran in ordinary doubles and gave false
boundaries below 10⁻⁷; the control at T = 0 caught it.

**Consequence for FF: none now.** No slice, as the spike's own rule allows one at most and nothing here needs one.

## 9. Slices

1. **#2419 presets**: three User Equation presets with regions, one Kleinian region, help and batch. Medium.
2. **Not filed: circles as mirrors, a family of its own.** Place holes with the mouse; colour by first hole, parity, number of reflections or the sum over images; GPU and
   deep zoom.
3. **Not filed: δ as a readout** from the operator, with the idea card attached to #2238.
4. **Not filed: a cut plane for the Kleinian type**, so that images inside show.
5. **Not filed: tension** as a setting of the 3D view. What tension does to the basins of section 7 is in section 8 (spike #2478, done).

## 10. Predictions, written before measuring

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
