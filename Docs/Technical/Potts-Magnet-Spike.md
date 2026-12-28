# Magnet 1 as a Potts magnet — spike (#2378)

Issue: #2378 (epic #850), idea: [Theoretical-Fractal-RnD.md](Theoretical-Fractal-RnD.md) §2.15.
Prototype: `Probes/PottsMagnet.cs`, run with `--pottsprobe` ([Probes/README.md](../../Probes/README.md)); the default checks take about 10 seconds.
Sources: [Resources-Bibliography.md](../Resources-Bibliography.md#potts-magnet), *Magnets on hierarchical lattices*.

**Question.** Magnet 1 is the renormalisation map of a magnet. Can FF give its two planes their physical meaning, and do free energy and quantum time add a
picture worth having?

**Answer.** Go.

- **The q plane is right as shipped.** FF's Magnet 1 changes colour at the published real crossings, to the middle pixel, in all 80 views up to the ten printed
  digits. One crossing was followed to zoom 1e90.
- **The temperature plane is a new view that needs no engine work.** It is a User Equation of one line and the best picture of the four. The shipped app draws
  it from the command line today.
- **Free energy is a different picture, but a quiet one.** It is not smooth colouring under another name. It is a soft shading over the phases, not new structure.
- **Quantum time: keep the plane, drop the curve.** The first transition at q = 3 shows as one corner. All other changes of phase leave no visible mark.
- **Magnet 2 is the same magnet on another lattice**, with three bonds in a row instead of two.

Next slices: #2453 (presets and help), #2452 (free energy as a colour channel). A defect found on the way: #2451 (discs of the wrong colour at the poles).

![Temperature plane at q = 3](PottsMagnet/temperature-q3.jpg)

*The temperature plane at q = 3, from −5 to 5 both ways. Blue: the magnet is disordered. Amber: it orders. Lightness, left: smooth step count; middle: free
energy; right: its slope, the energy.*

## 1. The model

A Potts magnet has spins with q states. Two neighbours in the same state gain the energy J, so a satisfied bond weighs y = exp(J/T). On the diamond lattice every
bond is replaced by two branches of two bonds, again and again. Summing over the new spins gives back one bond with the weight

    y' = ((y² + q − 1) / (2y + q − 2))²

which is Magnet 1 with z = y and c = q (Derrida, De Seze & Itzykson 1983; Peitgen & Richter 1985; Bhattacharjee 2024). An orbit that ends at 1 is a disordered
magnet, one that runs off to infinity an ordered one.

| Place | Meaning |
|---|---|
| y > 1 | ferromagnet at a real temperature |
| 0 ≤ y < 1 | antiferromagnet; y = 0 is zero temperature |
| the unit circle, y = exp(i J t/ħ) | quantum time after a quench (Bhattacharjee 2024) |
| z₀ = 0, c = pixel | the q plane of the zero-temperature antiferromagnet: what FF draws as Magnet 1 |

The boundary between the phases in the temperature plane is where the zeros of the partition function pile up (Derrida et al. 1983). In the q plane it is where the
zeros of the chromatic polynomials do (Chang, Roeder & Shrock 2020; Chio & Roeder 2021).

The probe checks the map and the weighted sum against sums over every spin: to 5 × 10⁻¹², on lattices of up to 12 spins.

## 2. The q plane

![The q plane](PottsMagnet/q-plane.jpg)

*The q plane at zero temperature, from −1 to 3.5. Grey: the orbit is caught by neither phase.*

Chang, Roeder & Shrock 2020 (Table 2) list where the boundary crosses the real axis.

| Check in FF's own Magnet 1 | Result |
|---|---|
| q = 3, 1.6388969195, 1.4097005138 … 1.2138598416 (ten values), zoom 10 to 1e8 | the phase changes at the middle pixel in 80 of 80 views |
| 32/27, zoom 100 to 1e8 | the grey region ends at the middle pixel; 42, 113, 87 and 93 changes in the row to the right of it |
| 0, zoom 100 to 1e6 | the disordered phase ends at the middle pixel |
| 1.6388969…, as the root of q³ − 5q² + 11q − 9, zoom 1e16, 1e30, 1e60, 1e90 | the change is at the middle pixel (perturbation path) |

Just above 32/27 and just below 0 the orbit creeps through a narrow gap, and the steps grow as one over the root of the distance: 990 at 32/27 + 10⁻⁶. A view there needs
a high iteration limit.

A picture with an odd height has no row on the real axis. A row half a pixel off is already deep inside the cusp at 32/27, which made the first run of this check fail.

## 3. The temperature plane

A User Equation with `c` as its z₀ seed, `abs(z - 1) < 0.0001` as Bail if, and escape radius 100. At q = 3:

    ((z*z + 2) / (2*z + 1))^2

![The shipped app](PottsMagnet/app-temperature-q3.jpg)

*Drawn by the shipped app with `--batch`, theme Plasma. The yellow discs are the defect #2451.*

| | Orders at y | T/J | Slope there | α |
|---|---|---|---|---|
| Magnet 1, q = 2 | 3.382976 | 0.8205 | 1.678574 | −0.6765 |
| Magnet 1, q = 3 | 4 | 0.7213 | 16/9 | −0.4094 |
| Magnet 1, q = 4 | 4.538585 | 0.6611 | 1.852602 | −0.2483 |
| Magnet 2, q = 2 | 8.352410 | 0.4711 | 1.854102 | −0.9021 |
| Magnet 2, q = 3 | 9.828008 | 0.4376 | 1.974868 | −0.6330 |
| Magnet 2, q = 4 | 11.144646 | 0.4148 | 2.068920 | −0.4645 |

y = 4, the slope 16/9 and α = −0.4094 at q = 3 are Bhattacharjee's values. The others are computed here.

- For the four cases tested in FF's calculator (Magnet 1 at q = 2, 3, 4 and Magnet 2 at q = 3) the ordering point is at the middle pixel in all 13 views from zoom 1 to 1e12.
- The slope read from the smooth count is within 0.01 of the exact one.
- At q = 3 the phase, and the number of steps to leave, equal the prototype's at 90,000 of 90,000 pixels.

## 4. Free energy

Per bond, ln|Z| = Σ aʲ⁺¹ g(zⱼ) with g(z) = 2 ln|2z + q − 2| and a = 1/4. The sum converges fast, since a is the share of one bond. The probe also carries the derivatives along
ln y (the energy) and along q exactly. As a check against a published value, ln|Z| at q = 3 and zero temperature gives the entropy ln(3)/2 per spin (Chang, Roeder & Shrock 2020,
eq. 46) to 14 digits.

**Is it smooth colouring?** Rank correlation with a smooth count, per phase; ±1 would be the same picture on another scale:

| Plane | Free energy: disordered, ordered | Slope: disordered, ordered |
|---|---|---|
| temperature, q = 3 | 0.46, −0.71 | 0.57, −0.15 |
| temperature, q = 2 | 0.58, −0.75 | 0.51, −0.12 |
| q, zero temperature | −0.80, 0.34 | 0.44, −0.42 |
| Magnet 2, temperature, q = 3 | 0.77, −0.84 | 0.64, 0.07 |
| Magnet 2, q, zero temperature | −0.96, 0.23 | 0.89, −0.35 |

So it is a picture of its own on both planes of Magnet 1. On the q plane of Magnet 2 it is nearly the smooth count.

**Is it a good picture?** Judged by eye: it is calm. The free energy is continuous across the boundary between the phases, so without the two hues the fractal would hardly show. Its use is
the meaning: dark is where the magnet's partition function is small. The slope has more in it, mostly near the zeros. That is enough for a theme, not for a type.

## 5. Quantum time

![Rate curves](PottsMagnet/quench.png)

*Rate, ln|Z(1)| − ln|Z(y)| per bond, along the upper half of the unit circle. Blue and amber: the phase at that time.*

- **q = 3:** the rate peaks at J t/ħ = 2π/3 with a corner, the first-order transition Bhattacharjee describes. It rises with slope 0.269 to 0.296 and falls with −0.271 to −0.184. The slopes do not
  settle: they repeat each time the distance shrinks by 64. The reason is that exp(2πi/3) is a repelling fixed point of the map whose multiplier has size 4, the number of bonds, and turns by
  a third of a circle. Such oscillations are the subject of Derrida, Itzykson & Luck 1984, which we have not read.
- **All other changes of phase** on the circle have no corner: the break of slope shrinks steadily as it is read closer (at q = 3, 441 changes: 0.04 at a distance of 10⁻⁵, 0.0003 at 10⁻⁹).
  Bhattacharjee calls these minor transitions. In the curve they cannot be seen.
- **q = 2** enters the ordered phase at cos² t = 1/3.383, t = 0.995970, with no corner. **Magnet 2 at q = 2** never leaves the disordered phase on the circle.

The unit circle drawn over the temperature plane says all this better than the curve does.

## 6. Three questions of the issue

**1. Can the existing orbit feeders carry the weighted sum?** Yes. `IOrbitAwareColorMap.Sample` gets z, c and the step number, and `OrbitAccumulator` has room for a sum. A colour map of 20 lines inside the shipped User
Equation calculator gives the right free energy at all disordered pixels and at 99.9 % of the ordered ones (Magnet 2: 98.7 %), to 6 × 10⁻⁶. At the rest the first step leaves the escape radius,
so the hook is never called. Two gaps remain: the Magnet types do not call the hook at all, and the colour language has no weighted sum among its inputs.

**2. How far does this carry over to Magnet 2?** All of it. Magnet 2 is the same magnet with two branches of **three** bonds, so a = 1/6 and g(z) = 2 ln|3z² + 3(q − 2)z + q² − 3q + 3|. We derived this by hand and checked it by spin
sums for q = 2, 3 and 4. We found no paper that states it for Magnet 2, but it follows at once from the published construction and we claim nothing new. The q plane differs on the real axis: the grey region ends at q = 2.0860259071 and
no cascade follows (scan from −0.5 to 6 in 8,000 steps).

![Magnet 2, temperature plane at q = 3](PottsMagnet/magnet2-temperature.jpg)

**3. Toolchain reach (Rule A).**

| Part | Today | Missing |
|---|---|---|
| Equation language | temperature plane, both lattices, any fixed q | a slider for q (constants are typed into the text) |
| Colour language | phase as hue on the Magnet types, from the last z (`mag`) | a weighted orbit sum, Σ aʲ⁺¹ g(z, c) |
| Magnet types | convergence colouring, deep zoom | orbit colouring; z₀ from the pixel with q fixed |

## 7. Prior art

The map, its Julia sets as zeros of the partition function, the q plane and the quench picture are all published. Iterated Dynamics, the successor of Fractint, has both maps with their Julia sets, and says that they come from hierarchical
lattices and complex temperatures; its documentation has no Potts model, temperature plane or free energy. A short search of the web, forums and Shadertoy found no interactive version with these axes. That is
not proof that none exists.

**Not read:** the full text of Derrida et al. 1983 (abstract only) and Derrida, Itzykson & Luck 1984 (record only).

**Honesty.** A hierarchical lattice is a model with an exact solution, not a crystal. No real magnet looks like these pictures.
