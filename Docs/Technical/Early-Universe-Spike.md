# Early universe: inflation, preheating, primordial field — spike (#2190)

Issue: #2190 (epic #2134), idea: [Theoretical-Fractal-RnD.md](Theoretical-Fractal-RnD.md) §2.13.
Prototype: `Probes/EarlyUniverse.cs`, run with `--earlyuniverseprobe` ([Probes/README.md](../../Probes/README.md)); system texts in
[EarlyUniverse/](EarlyUniverse/).
Sources: [Resources-Bibliography.md](../Resources-Bibliography.md#early-universe), *Early universe*.

**Question.** Which views of the early universe give structured or fractal pictures while staying honest about what is known, and what do they need?

**Answer.** Go, and most of it needs no engine work.

- **The fractal pictures are maps of starting fields**, not the views the issue listed. Which starts inflate, and where the others end, is a basin
  map. Three published cases run in the shipped User System as plain texts, on the CPU and on the GPU.
- **The preheating charts are the best structured pictures.** They are smooth, not fractal. With expansion switched on, the tongues break up into a
  fine striped texture. They also run as User System texts.
- **The model explorer is a poor pixel view** (two smooth gradients) and a good figure. The shipped Math Plane draws it already, with the data as a
  dated box.
- **A physical spectrum for the primordial field** is about 60 lines. In the Cosmic Web's default box it gives the picture FF already draws
  (correlation 0.998), so its value is real units and larger boxes, for A2 #2136 and A8 #2142.
- **Lattice preheating** works and needs no Fourier transform. It is a later slice of its own.

Next slice: #2416, presets only.

![Hybrid inflation, closed universe, preheating billiard](EarlyUniverse/starts.jpg)

*Maps of starting values, rendered with the shipped app. Left: hybrid inflation, starting fields within ±0.2 Planck masses; blue inflates, orange
and purple fall into one of the two vacua. Middle: a closed universe, starting value and speed of one field; blue inflates for good, purple
collapses, orange collapses after a burst of inflation. Right: the preheating billiard; the arm the fields enter first against ln of the second
field's starting value (across) and the coupling (up); grey is undecided.*

## 1. What is known and what is not

| Subject | Status | Label for a view |
|---|---|---|
| Spectrum left by inflation | measured: amplitude, tilt, upper limit on gravitational waves | name the data set and its year |
| Which potential drove inflation | not known; each choice has exact equations | "model consistent with / disfavoured by *source, year*" |
| Starting fields, closed or open space | not known | "starting values and couplings are free choices" |
| Reheating and preheating | almost no data; a lower limit on the temperature | "couplings are free choices" |

Numbers read from the papers (the ones marked *recalled* in the issue are now checked):

| Quantity | Value | Source |
|---|---|---|
| Tilt n_s | 0.9649 ± 0.0042 | Planck 2018 X, Eq. 13 |
| Amplitude ln(10¹⁰ A_s) at 0.05 / Mpc | 3.044 ± 0.014 | Planck 2018 X, Table 2 |
| r at 0.05 / Mpc | < 0.036 (95 %) | BICEP/Keck 2021 |
| n_s, with CMB lensing and DESI | 0.974 ± 0.003 | ACT DR6, 2025 |
| n_s and r, CMB only | 0.9682 ± 0.0032, < 0.034 | Balkenhol et al. |
| the same with DESI | 0.9728 ± 0.0029, < 0.035 | Balkenhol et al. |
| Reheating temperature | > 4.1 MeV (light elements), > 4.7 MeV (with Planck) | de Salas et al. 2015 |
| Energy scale at r = 0.036 | V^¼ = 1.41 × 10¹⁶ GeV | from Planck 2018 X, Eq. 32 |

The working verdict in the issue stands.

## 2. Which starts inflate

| System text | Source | Checked against |
|---|---|---|
| `hybrid.txt` | Linde 1994; Clesse, Ringeval & Rocher 2009 | 300 of 300 random fates equal a separate integration (e-folds as the clock, fixed-order Runge–Kutta); their Fig. 1 |
| `closed-universe.txt` | Cornish & Levin 1996 | their three neighbouring starts (−23.31, −23.32, −23.33) have the three different fates they report; Einstein's constraint, which nothing enforces, holds to 3 × 10⁻¹² |
| `billiard.txt` | Bond, Frolov, Huang & Kofman 2009 | the picture repeats when ln y₀ falls by μT = 1.7495: 218 of 221 starts enter the same arm, one period later |

**Hybrid inflation against the published figure.** Rays, islands and loops are all there, but at the printed ν² = 3 × 10⁻⁴ they sit in slightly
different places. They fall into place at 2.95 × 10⁻⁴ (correlation 0.83, against 0.35 to 0.66 for eleven other values from 2.9 to 3.22), so the printed
value looks rounded. The border of the inflating starts has the dimension **1.235** by their method, over 10⁻⁶ to 10⁻³ Planck masses; they give 1.20.
It is not one number: from decade to decade it falls from 1.59 at the largest distances to 1.03 at the smallest.

**How deep does it go?** Finding points of the border along a line and counting the changes of fate in ever smaller windows round them:

| Window (share of the line) | 10⁻³ | 10⁻⁵ | 10⁻⁷ | 10⁻⁹ | 10⁻¹¹ |
|---|---|---|---|---|---|
| Hybrid, inflates or not | 1.40 | 1.07 | 1.00 | 1.00 | 1.03 |
| Hybrid, all three fates | 4.08 | 2.62 | 1.52 | 1.18 | 1.05 |
| Closed universe, inflates or not | 4.06 | 3.64 | 3.66 | 4.08 | 4.34 |

One change means a smooth border.

- **Hybrid inflation is fractal at the scales one looks at, and smooth below them.** Expansion only takes energy from the fields, so every path
  comes to rest and there is no set of paths that stay chaotic for ever. Motter, Gruiz, Károlyi & Tél (2013) show this for systems that only lose energy
  and call it doubly transient chaos: the measured dimension falls to 1 as the scale shrinks. They do not treat cosmology; that it applies here is our
  measurement, and we did not find it said in the papers we read. It also means that 1.20 belongs to a range of scales.
- **The closed universe stays folded down to the last digits.** When it shrinks, the same term gives energy back to the fields.

So the closed universe is worth a deep zoom (#2408), hybrid inflation is not: below about 10⁻⁷ of the picture it is stripes.

A view that reaches arms longer than 2 leaves half of the billiard undecided, so the text stops there. All of this holds for uniform fields. In the full
theory the growing waves soon close the arms, as the paper says.

Cost on 12 threads at 640 × 640: 23 s, 17 s and 22 s. On the GT 710 (D3D11, fp64) the fates of 32 × 32 launches equal the CPU's for all
five texts, but for 0.29 % of the billiard's. The hybrid text took 76 s there, shader build included, against 0.3 s on the CPU.

Other published cases, for later: chaos in the oscillations after two-field inflation (Easther & Maeda 1999) and during preheating (Jin & Tsujikawa 2006).

## 3. Resonance charts

![Mathieu, Lamé and expanding universe](EarlyUniverse/charts.jpg)

*Growth of a wave of the second field (yellow: fast, dark blue: none). Left: Mathieu's equation, q from 0 to 10 across, A from −2 to 16 up. Middle:
Lamé's equation for the quartic model, coupling g²/λ from 0 to 24 across, wave number κ² from 0 to 6 up. Right: the quadratic model in an expanding
universe, number of particles at the end; coupling g from 0.6 to 3.6 × 10⁻⁴ across, wave number from 0 to 10 inflaton masses up.*

**Method.** The coefficient is even, so half a period is enough. With the even and odd solutions u and v there,

- the growth rate μ follows from sinh²(μT) = 4 u u′ v v′, and
- each edge of a tongue is a zero of one of the four numbers (DLMF 28.2.21 and 28.2.22).

The usual route, the trace of the matrix, loses the narrow tongues: near an edge it is 1 plus a square. All pixels share one table of the periodic
coefficient, so no ODE solver is needed. This is classical theory, not a new method.

| Check | Result |
|---|---|
| Edges a₀ to a₅ and b₁ to b₅ for q = 0.5 to 20, against eigenvalues of the recurrences DLMF 28.4.5 to 28.4.8 | 6 × 10⁻⁹ |
| a₀(0.1) against the series 28.6.1; tongue widths at q = 0.05 against 28.6.15 | 4 × 10⁻¹¹; 4 digits |
| Twelve narrow tongues, down to a width of 7 × 10⁻¹⁰ | the product finds all 12; the trace is wrong for 3 |
| Lamé: 18 growth rates printed by Greene et al. 1997 | all reproduced to the last digit |
| Lamé: their closed form for g²/λ = 1; the bound 0.2377; the band ends | 3 × 10⁻⁹; reached and never passed; right |
| Uniform field at g²/λ = 2, Bond et al. | 0.2359, printed 0.235 |
| `resonance.txt` in the User System against the chart, 400 points | 6 × 10⁻¹⁰ |
| Expanding universe: table of Kofman, Linde & Starobinsky 1997, eleven couplings | ln n within 1.5 in ten rows, 71 against 75 in the last; the zigzag 6, 9, 12, 9, 11, 11, 17, 16, 27, 40, 75 is there |

**Cost.** 0.39 µs per pixel with 32 steps (rate good to 0.001), 4.7 µs with 400. Two charts of 480 × 480 take 0.11 s. As a system text, 320 × 320 takes
2.2 s, which is fine for a preset. The expanding chart costs up to 0.8 ms per pixel: 4.7 s for 480 × 480 in the prototype, 10 s for 240 × 240 as a text.

**Deep zoom at the tips.** The product keeps the rate's digits however narrow a tongue is. What ends it is the coordinate: in double precision
a tongue narrower than about 10⁻¹⁶ of A falls between two numbers. The edges are smooth curves, so there is nothing to find there anyway.

**Counting particles** only makes sense at a turning point of the inflaton. While it passes zero the wave's frequency goes to zero and the number
jumps up. The first version of the check stopped there and gave ln n = 40 instead of 9.

## 4. Models against data

![n_s and r plane in Math Plane](EarlyUniverse/plane.jpg)

*Tilt n_s across, r up, drawn by the shipped Math Plane from [ns-r-plane.txt](EarlyUniverse/ns-r-plane.txt). Lines: 50 to 60 e-folds before the end. White: R² inflation.
Yellow: α-attractors (T-model) with α = 0.3, 3 and 10. Pink: φ^(1/3). Boxes: Balkenhol et al., one standard deviation in n_s and the 95 % limit in r, without
(blue) and with DESI (orange).*

| Check | Result |
|---|---|
| Exponential potential, solvable exactly (Lucchin & Matarrese 1985), two cases | n_s and r to six decimals, from the wave equations |
| R², 60 e-folds | n_s 0.9677, r 0.00301; large-N limits 1 − 2/N = 0.9667 and 12/N² = 0.00333 (Planck 2018 X, Eq. 48) |
| The same by slow roll | 0.9670, 0.00311 |

- **As a pixel map it says little.** Over (α, N) the tilt depends almost only on N, and r is close to 12α/N². The picture is two gradients and a band.
- **As a figure it is good**, and the scene format suffices: a line per model and a `region` per data set.
- **Honest band.** Draw the box as what it is, one number with its error and one limit. The papers' curved contours need their likelihood; do not
  imitate them with an ellipse. Put the year in the region's name. New data means a new region and the old one stays, as here with and without DESI.
- The two boxes already disagree about R² inflation: at 51 e-folds it is 2.3 standard deviations from the first and 4.1 from the second
  (Balkenhol et al. give 2.0 and 3.9, from the full likelihood).

## 5. Primordial field

![Curvature ripple, matter today, FF's default power law](EarlyUniverse/field.jpg)

*The same random numbers through three spectra, 100 Mpc/h across. Left: the curvature ripple inflation leaves. Middle: matter today with the measured
A_s, n_s and the transfer function of Eisenstein & Hu 1998. Right: FF's default power law k⁻². The last two are smoothed over 2 cells.*

- **Transfer function: Eisenstein & Hu 1998**, a published fit, no Boltzmann code. Their short form without the sound waves differs from the full one by at
  most 3.1 %.
- **Check:** with Planck 2018 VI values σ₈ = 0.829; Planck gives 0.8111 ± 0.0060. The 2.3 % too much is partly the neutrino mass, which the fit leaves out. On a 128³ grid the
  field has 0.825 inside spheres of 8 Mpc/h, against 0.829 from the integral.
- **Against today's setting:** in the default box of 100 Mpc/h the physical field and FF's k⁻² have a correlation of 0.998. The slope of the real
  spectrum is −0.7 at k = 0.06 h/Mpc, −1.8 at 0.2, −2.3 at 1 and −2.5 at 4, so k⁻² is a good choice there and a wrong one for the large boxes of A2.
- **Where it goes:** a third choice next to index and smoothing in the Zel'dovich field, with a box size in Mpc/h. It works on today's CPU transform up to
  256³ and does not wait for A0 #2156. A2 and A8 need it for absolute sizes.

## 6. Preheating on a grid

![The second field in one plane at four times](EarlyUniverse/lattice.jpg)

*Quartic model, g²/λ = 2, 128³. The second field in one plane at t = 45, 70, 90 and 160, each scaled to its own size: growing waves, first bubbles,
collisions, turbulence.*

- Plain leapfrog, two fields, no expansion term in conformal variables. Single waves grow at 0.14698, 0.03545 and 0.09249; the chart says 0.14699, 0.03543 and 0.09253.
- Through the violent stage energy is kept to 0.1 %.
- 2.1 ns per cell and step on 12 threads: 64³ to the end in 1 s, 128³ in about 10 s. 256³ would take minutes, so a slice should use the GPU.
- Not done: a comparison with a published LATTICEEASY or CosmoLattice run. That is the entry check for a slice.

## 7. Physics DSL

The language needs nothing new for these views.

- **A parameter as a pixel axis:** make it a state variable with rate 0 (`q' = 0`) and list it in `launch`.
- **Colour by a computed number:** a `monitor` feeds a ColorGen theme as `m0` (#2261). `resonance.txt` and `expanding.txt` declare theirs; without
  such a theme they show fates.
- **The time limit** is a setting, not part of the text. The chart needs π/2 exactly, so it has to come with the preset.
- **Per-pixel n_s and r** are not worth a text: they need the wave equations of a mode, started a known time before an end the trace does not know yet.

## 8. Predictions

Written before measuring:

| Prediction | Outcome |
|---|---|
| Hybrid inflation runs as a text, exponent 0.80 ± 0.03 | runs; 0.765, a miss, and it depends on the scale |
| Mathieu edges to 10⁻⁹ | 6 × 10⁻⁹, a miss at q = 20 only by step count |
| Lamé rates and bands as printed | yes |
| Model plane is smooth and better as a figure | yes |
| σ₈ within 3 % | 2.3 % |
| Lattice growth within 2 % of the chart | 0.1 % |
| Closed universe runs as a text, border fractal | yes |

That the hybrid border turns smooth was not predicted.

## 9. Slices

1. **#2416 presets**: the five texts as User System presets with regions, a ColorGen theme for the two charts, the plane as a Math Plane demo, help and batch. Medium.
2. *Not filed yet:* physical matter spectrum for the Zel'dovich field, with A2 #2136 or A8 #2142.
3. *Not filed yet:* preheating on a GPU grid, after a check against a published lattice run.

Rules for all of them: the preset text names its source and says that its inputs are free choices, and a data box carries its source and year.
