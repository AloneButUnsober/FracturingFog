# Resources & Bibliography

Every piece of mathematics, every algorithm, every UI affordance in Fracturing Fog grew out of work
done by someone else. This page collects the references that informed the project — books, papers,
canonical websites, GitHub repositories, library docs, and useful explainers. Where the application
ships a particular algorithm or formula, you should be able to trace it from the relevant doc page
back to a citation here.

> **Source citation contract.** Fracturing Fog lives on publicly available work by the mathematics
> and fractal-rendering community. Crediting that work is a standing obligation, not a courtesy:
> every source the code or docs lean on is credited **here**, in the same change that introduces
> it, and no credit is ever removed. The rule, and the CI guard that enforces it
> (`Tools/CitationGuard/citation_guard.py`), are in
> [CONTRIBUTING.md → Source citation contract](../CONTRIBUTING.md#source-citation-contract).

If you spot a missing reference, file an issue or open a pull request. Citations age — broken links
are flagged for fixing in [Documentation Plan → Citation maintenance](Documentation-Plan.md#citation-maintenance).
Entries whose publication details are not yet confirmed are kept, not dropped — see
[Citations awaiting verification](#citations-awaiting-verification). Corrections keep the old form
on record — see [Corrected attributions](#corrected-attributions).

---

## Foundational mathematics

### Fractal geometry and complex dynamics

- **Benoit B. Mandelbrot.** *The Fractal Geometry of Nature.* W. H. Freeman, 1982. The book that
  coined the word "fractal" and gave the Mandelbrot set its first wide audience.
- **Adrien Douady, John H. Hubbard.** *Étude dynamique des polynômes complexes.* Publications
  mathématiques d'Orsay, 1984/1985. Proved the Mandelbrot set is connected; introduced the
  parameter-ray theory used to label hyperbolic components, and the external rays, landing theorems
  and tuning the location finder relies on.

<a id="berteloot-dinh-2019"></a>

- **François Berteloot, Tien-Cuong Dinh.** *The Mandelbrot set is the shadow of a Julia set.* arXiv
  [1909.11066](https://arxiv.org/abs/1909.11066), 2019 (title, authors and year checked on the arXiv
  abstract page 2026-12-02; no journal reference shown there). States that the Green function of M
  (the dynamical Green function at 0) is continuous, non-negative, subharmonic, zero exactly on M and
  harmonic outside ∂M. FF uses that statement as the lens potential of the Mandelbrot gravitational-lens
  spike (#2131, `Docs/Technical/Theoretical-Fractal-RnD.md` §3.7).
- **Heinz-Otto Peitgen, Peter H. Richter.** *The Beauty of Fractals: Images of Complex Dynamical
  Systems.* Springer-Verlag, 1986. The earliest accessible visual catalogue. FF's Params complex-c
  picker (#2073, `UI.Avalonia/Controls/ComplexPlanePicker.cs`) picks Julia c on an escape-time
  map of the Mandelbrot set, the parameter-plane / Julia-set pairing these images made familiar.
- **Heinz-Otto Peitgen, Hartmut Jürgens, Dietmar Saupe.** *Chaos and Fractals: New Frontiers of
  Science.* Springer, 1992 (and their 1980s Newton-basin imagery). Cited by the Newton help text for
  the first drawings of the Newton-basin boundary.
<a id="milnor-dynamics-one-variable"></a>
- **John W. Milnor.** *Dynamics in One Complex Variable.* Princeton University Press, 3rd ed., 2006.
  The modern standard reference for iterating rational maps on the Riemann sphere. #1981 leans on its
  background for the rotation-domain tests (`Server.Tests/S1981RotationDomainTests.cs`): rotation domains
  (Siegel disks, Herman rings), the golden-mean Siegel disk of z² + c, whose boundary FF measures as the
  closure of the critical orbit, and the Koebe distortion bound behind the |f′| / |f″| distance estimate
  (`Engine/Calculators/RotationDomainColoring.cs`). The chapters and theorem numbers for those facts are
  not verified (see *Citations awaiting verification*). #1984 tests a Herman ring on the map
  e^{2πit} z²(z − 4)/(1 − 4z), recalled as Milnor's example (form from memory, not checked against the
  book); `Server.Tests/S1984UserEquationRotationTests.cs` finds t itself by bisection on the circle
  map's rotation number (golden mean: t ≈ 0.6151729518), so the test does not depend on a quoted value.
- **John W. Milnor.** *Cubic polynomial maps with periodic critical orbit.* arXiv:0910.1866, 2009.
  Escape regions of the two-critical-point family (dual-orbit research).
- **John W. Milnor.** *On Lattès maps.* arXiv:math/0402147, 2004 (v2, September 2004). An exposition of
  Lattès' 1918 paper: rational maps that come from a torus, whose Julia set is the whole sphere. #1980's
  chaotic test case for User Equations is c times such a map, (z² + 1)² / (4z(z² − 1)): x(P) → x(2P) on
  y² = x³ − x. FF worked the form out from the curve's tangents; it was not checked against the paper
  (`Server.Tests/S1980UserEquationChaosTests.cs`, `Probes/PeriodicityProbe.cs`).
- **Robert L. Devaney.** *An Introduction to Chaotic Dynamical Systems.* Addison-Wesley (2nd ed.
  1989; later editions CRC Press). The exponential family and broader chaos background.
- **Wolf Jung.** *Mandel — Software for Complex Dynamics.* <https://mndynamics.com/indexp.html>.
  Reference tool for orbit-portrait and external-ray verification.

### Specific fractal families

- **Pierre Fatou, Gaston Julia.** *Sur les équations fonctionnelles.* Bull. Soc. Math. France, 1917-1919.
  The origins of complex iteration theory; the Julia sets are named here.
- **Arthur Cayley.** *The Newton–Fourier imaginary problem.* American Journal of Mathematics 2, 1879.
  Newton's method in the complex plane; the d = 2 case behind the Newton family's history notes.
- **Edmond Halley.** *Methodus nova accurata & facilis inveniendi radices aequationum quarumcumque.*
  Philosophical Transactions of the Royal Society 18, 1694. The cubically convergent root-finder
  behind the Halley fractal.
- **Paul Derbyshire.** *Nova fractal*, 1990s (Fractint / sci.fractals community). Newton's iteration
  plus a `+c` term — the Nova family (#1294).
- **Michael F. Barnsley.** *Fractals Everywhere.* Academic Press, 2nd ed., 1993. Defines the chaos
  game and the iterated function systems used by the IFS renderer and, with user equations as maps (#2130), by the
  Flame type.
- **John Hutchinson.** *Fractals and self similarity.* Indiana University Mathematics Journal, 1981.
  Original IFS attractor theorem.
- **Shigehiro Ushiki.** *Phoenix.* IEEE Transactions on Circuits and Systems, 1988. The two-step
  memory recurrence used by the Phoenix family.
- **Michael Michelitsch, Otto E. Rössler.** *A New Feature in the Mandelbrot Set.* Computers & Graphics,
  1992. Defines the Burning Ship.
  - [Heiland-Allen 2019](#heiland-allen-eva-2019) cites the Burning Ship's definition as Michelitsch
    & Rössler, *The "Burning Ship" and its Quasi-Julia sets*, Comput. & Graphics 16(4), 1992,
    pp. 435–438.
  - The two titles disagree, and neither has been checked against the journal (added 2026-11-20,
    #1916; see *Citations awaiting verification*).
- **W. D. Crowe, R. Hasson, P. J. Rippon, P. E. D. Strain-Clark.** *On the structure of the Mandelbar
  set.* Nonlinearity 2(4), 1989. The Tricorn / Mandelbar (`conj(z)² + c`).
- **Daniel White.** *Triplex algebra and the Mandelbulb.*
  <https://www.skytopia.com/project/fractal/2mandelbulb.html>, 2007-2009. The Mandelbulb's
  triplex-power formula.
- **Paul Nylander.** *Hypercomplex fractals* gallery and notes.
  <https://www.bugman123.com/Hypercomplex/>. Companion to White's Mandelbulb explorations.
- **Tom Lowe.** *The Mandelbox* ("Amazing Fractal" thread), fractalforums.com, 2010. Box fold +
  sphere fold + scale — the Mandelbox family. Also the Math Plane 3D demo "Uniform scale: the
  Mandelbox step" (#1719), which shows the scale step z → s·z on its own (det s³).
<a id="pupukuusikko-amazing-octahedron"></a>

- **Pupukuusikko.** *Amazing Octahedron*, a variant of the Amazing Box with a Fragmentarium script,
  fractalforums.org, posted 2026-12-09, <https://fractalforums.org/index.php?topic=5705.0>. Sphere inversion,
  then box fold, scale and + C; the distance is the running minimum of | |z| − shell | / dr. FF uses the map,
  the distance rule and the default values for the User Bulb preset *Amazing Octahedron (running shell DE)* and
  the *Shell* distance body (#2228, `Abstractions/Models/UserBulbStore.cs`), and for the built-in 3D type
  *Amazing Octahedron* on the CPU and the GPU, with the components of the script's orbit trap min(abs(vec4(z, dot(z, z)))) as its colours
  (#2229, `Engine/Calculators/AmazingOctahedronCalculator.cs`). The type's *Bound* step rule, which adds the
  bend of the inversion to that distance, and its regions other than *Canonical* are FF's own; the presets in
  the author's script were not available. The page was not reachable on
  2026-12-25; formula, author, date and address are as supplied by the project owner (see *Citations awaiting
  verification*). The post names the author's earlier *Twistbox*
  (<https://ff1.fractalforums.org/index.php?topic=25191>), which FF does not use.
- **Knighty.** *Kaleidoscopic (escape time) IFS*, fractalforums.com, 2010.
  <http://www.fractalforums.com/3d-fractal-generation/kaleidoscopic-%28escape-time-ifs%29/>. The
  KIFS fold scheme (sort-3 Menger, Octahedron, Dodecahedron folds; #1197), and the rotated
  pseudo-Kleinian DE used by the Kleinian family. Also the Math Plane 3D demo "KIFS fold: a
  reflection" (#1719), which shows FF's Sierpinski fold (`KifsCalculator.SierpDE`) as a reflection
  matrix with det −1.
- **Amoser.** *Complex sine 3D formula* (fractalforums.org, topic 5591; login-walled, content from a
  user paste). <https://fractalforums.org/index.php?topic=5591.0>. Origin of the non-escaping DE work
  (`Docs/Technical/NonEscaping-DE-DevPlan.md`, #279).
- <a id="green-buddhabrot"></a>**Melinda Green.** *Buddhabrot rendering technique.* <http://superliminal.com/fractals/bbrot/>, 1993.
  And *The 4D Mandel/Juli/Buddhabrot Hologram*, <http://superliminal.com/fractals/bgram/bgram.html>.
  FF's Buddhabrot family (`BuddhaFamilyCalculator`) builds on this technique, including its three-band
  Nebulabrot colouring (orbits binned into R / G / B by escape count), which the Params Channels tab
  draws as a band bar (#2075). Also named as the older idea behind the Samples setting of a random User Equation
  (#2129, `Engine/Rendering/EscapeRuns.cs`): many random orbits averaged into one picture.
- **Clifford A. Pickover.** *Computers, Pattern, Chaos, and Beauty.* St. Martin's Press, 1990. Source
  of the Clifford / De Jong attractor formulae used by the Strange Attractor family, the Magnet 1 / 2
  rational maps (renormalization of the Ising partition function), and the biomorph escape variant.
- **Clifford A. Pickover.** *Biomorphs: computer displays of biological forms generated from
  mathematical feedback loops.* Computers and the Imagination, 1986. The per-axis (`|Re z|` OR `|Im z|`)
  escape test behind biomorphs.
- **Barry Martin.** *Hopalong* attractor, 1986, as popularised by A. K. Dewdney's "Computer
  Recreations" column, Scientific American, 1986.
- **Earl F. Glynn.** The fractional-power ("Glynn") Julia set, 1990s — as cited by the Glynn help text.
- **Aristid Lindenmayer.** *Mathematical models for cellular interactions in development.* Journal
  of Theoretical Biology 18, 1968. L-systems.
- **T. A. Witten, L. M. Sander.** *Diffusion-limited aggregation, a kinetic critical phenomenon.*
  Physical Review Letters 47, 1981. The DLA growth model.
- **Alain Fournier, Don Fussell, Loren Carpenter.** *Computer rendering of stochastic models.*
  Communications of the ACM 25(6), 1982. Midpoint displacement / diamond-square height fields.

### Mandelbrot-set combinatorics and the location finder

Backs the interesting-location finder epic (#1184,
`Docs/Technical/Interesting-Location-Finder-DesignPlan.md` §10).

- **Tan Lei.** *Similarity between the Mandelbrot set and Julia sets.* Communications in Mathematical
  Physics 134, 1990. Local self-similarity of M at Misiurewicz points — the spiral finder and the
  Misiurewicz loop video.
- **Michał Misiurewicz.** *Absolutely continuous measures for certain maps of an interval.*
  Publications Mathématiques de l'IHÉS 53, 1981. The pre-periodic parameters named Misiurewicz points.
- **Pierre Lavaurs.** *Une description combinatoire de l'involution définie par M sur les rationnels à
  dénominateur impair.* Comptes Rendus Acad. Sci. Paris 303, 1986. The pairing of periodic external
  angles landing at one root.
- **Eike Lau, Dierk Schleicher.** *Internal addresses in the Mandelbrot set and irreducibility of
  polynomials.* Stony Brook IMS preprint, 1994. Internal addresses ↔ angles.
- **Paul Blanchard, Robert L. Devaney, Linda Keen.** *The dynamics of complex polynomials and
  automorphisms of the shift.* Inventiones Mathematicae 104, 1991. Monodromy (dual-orbit research).
- **Robert P. Munafo.** *Mu-Ency — The Encyclopedia of the Mandelbrot Set.* <https://mrob.com/pub/muency.html>.
  Period detection (box method), nuclei, Misiurewicz points, binary decomposition, external angles.
- **Claude Heiland-Allen** — Newton's method for nuclei and Misiurewicz points, atom-domain size,
  external-ray tracing, Julia morphing (mathr.co.uk; maths only, clean-room). See the
  [deep-zoom](#deep-zoom-acceleration) entries. #1952 carries the same three on to z^d + c rays past
  double (`Abstractions/Explore/DeepMultibrotRay.cs`) and to user equations.

### Frontier & theoretical fractal R&D

Research-frontier references backing [Technical → Theoretical & Frontier Fractal R&D](Technical/Theoretical-Fractal-RnD.md).
Several are theory pointers (little concrete reference imagery); citations here are load-bearing
because frontier claims cannot be sanity-checked against existing renders.

<a id="markus-hess-lyapunov"></a>

- **Mario Markus, Benno Hess.** *Lyapunov exponents of the logistic map with periodic forcing.*
  Computers & Graphics 13(4), 1989. Origin of the Lyapunov ("Zircon Zity") fractal — a periodic
  A/B string schedules the logistic growth rate and each pixel is coloured by the Lyapunov exponent
  λ = lim (1/N) Σ ln|r_n(1 − 2x_n)|. Implemented by the `LyapunovCalculator`.
- **A. K. Dewdney.** *Leaping into Lyapunov space.* Scientific American, September 1991. Popularised
  the A/B-string Lyapunov images and the parameter-plane convention.
- **Robert L. Devaney.** *Work on entire transcendental dynamics — `λ exp z`, `λ sin z`, exploding
  Julia sets*, 1984–1990s. Julia sets of entire maps (no escape radius; Cantor bouquets / "hairs";
  imaginary-part / fast-escaping-set bailout).
- **Dominic Rochon.** *A generalized Mandelbrot set for bicomplex numbers.* Fractals 8(4), 2000.
  Basis for hypercomplex / split-algebra iteration (bicomplex, split-complex, coquaternion) via a
  pluggable product table.
- **David Mumford, Caroline Series, David Wright.** *Indra's Pearls: The Vision of Felix Klein.*
  Cambridge University Press, 2002. Kleinian-group limit sets — Grandma's recipe, the Maskit slice,
  breadth-first word enumeration. Backs both the 2D Indra's Pearls renderer and the 3D Kleinian
  generalization.

<a id="kleinian-generalization"></a>

- **Bernard Maskit.** *Kleinian Groups.* Springer Grundlehren der mathematischen Wissenschaften 287,
  1988. Fundamental domains, the Maskit slice, discreteness criteria — the reference for the 3D
  Kleinian-generalization design (`Docs/Technical/Kleinian-Generalization-DesignPlan.md`).
- **Lars V. Ahlfors.** *Möbius transformations in several dimensions* (Univ. Minnesota, 1981) and
  *Möbius transformations and Clifford numbers* (in *Differential Geometry and Complex Analysis*,
  Springer 1985). Vahlen-matrix / Clifford-algebra representation of the conformal group `Möb(Ŝⁿ)` —
  basis for the Kleinian analytic distance estimator (full-Jacobian form).
- **John C. Hart, Daniel J. Sandin, Louis H. Kauffman.** *Ray tracing deterministic 3-D fractals.*
  ACM SIGGRAPH Computer Graphics 23(3), 1989. The distance-estimator sphere-tracing method underlying
  every FF 3D raymarcher (Mandelbulb, Mandelbox, Kleinian).
- **Frederick Soddy** (*The kiss precise*, Nature 137, 1936) and **R. L. Graham, J. C. Lagarias, C. L.
  Mallows, A. R. Wilks, C. H. Yan** (*Apollonian circle packings: number theory*, J. Number Theory 100,
  2003). Descartes circle theorem and Apollonian packing — basis for the Kleinian Apollonian-extrusion
  preset.
- **Karl Theodor Vahlen.** *Über Bewegungen und complexe Zahlen.* Mathematische Annalen 55, 1902.
  Clifford-matrix representation of Möbius transformations — historical origin of the Ahlfors form.
- **Robert Riley.** *An elliptical path among the parabolic representations of the figure-eight knot
  group.* Mathematika 22, 1975 / related 1979 work. The Riley slice — two-parabolic-generator Kleinian
  groups; a group family for the 2D Indra's-Pearls renderer
  (`Docs/Technical/Indras-Pearls-2D-DesignPlan.md` §3.5).
- **Curtis T. McMullen.** *Hausdorff dimension and conformal dynamics III: Computation of dimension.*
  American J. Mathematics 120, 1998. Dimension of Kleinian limit sets / the Maskit-slice boundary —
  context for the 2D Indra's-Pearls limit-curve renders. Its algorithm and tables are used by the brane spike
  ([full entry](#mcmullen-1998)).
- **Michael F. Barnsley.** *Superfractals.* Cambridge University Press, 2006. V-variable IFS
  (condensation / code-tree selection among a finite fractal set) and fractal tops (address-map
  colouring of an IFS attractor).
- **Xavier Buff, Arnaud Chéritat.** *Quadratic Julia sets with positive area.* Annals of Mathematics
  176(2), 2012. Positive-Lebesgue-measure Julia sets, constructed via controlled near-parabolic
  perturbation — adjacent to parabolic implosion.
- <a id="fornaess-sibony-1991"></a>**John Erik Fornæss, Nessim Sibony.** *Random iterations of rational functions.*
  Ergodic Theory and Dynamical Systems 11(4), 687–708, December 1991. <https://doi.org/10.1017/S0143385700006428>;
  publisher's page
  <https://www.cambridge.org/core/journals/ergodic-theory-and-dynamical-systems/article/random-iterations-of-rational-functions/25BF0F4AE87248EBD7AF171145A14B53>.
  Details from the Crossref record, 2026-12-25; only a summary was seen, not the paper. The mathematics of
  iterating a rational map that changes at random from step to step, cited for the random-iteration example of the
  User Equation help (#2128). FF's example is not taken from the paper.
- **Benoit Mandelbrot.** *Intermittent turbulence in self-similar cascades.* J. Fluid Mechanics 62,
  1974. Multiplicative cascades / canonical multifractal measures.
- **Oded Schramm.** *Scaling limits of loop-erased random walks and uniform spanning trees.* Israel
  Journal of Mathematics 118, 2000. Schramm–Loewner Evolution (SLE).
- **Bertrand Duplantier, Scott Sheffield.** *Liouville quantum gravity and KPZ.* Inventiones
  Mathematicae 185, 2011. LQG random surfaces.

- <a id="matteau-rochon-inverse-iteration"></a>**C. Matteau, D. Rochon.** *The Inverse Iteration Method for Julia Sets
  in the 3-Dimensional Space.* arXiv:1311.6462, November 2013. <https://arxiv.org/abs/1311.6462>. Record and a search
  summary seen 2026-12-25, not the full text. Cited for the inverse iteration method, which they generalise: a Julia
  set as the limit of the inverse images of a point. FF draws it as a flame of the two maps ±√(z − c), in the presets
  Julia Inverse and Julia Coral (#2130, `Engine/Models/FlamePresets.cs`). The method is older; who first used it was
  not traced.
- **Robert Dickau.** *Inverse Julia Sets*, web page, 1996–2026. <https://www.robertdickau.com/inversejulia.html>. Read
  2026-12-25. The same iteration with the root's sign picked at random at each step, as the chaos game does (#2130).

<a id="parabolic-implosion"></a>

- **Adrien Douady.** *Does a Julia set depend continuously on the polynomial?* (parabolic implosion),
  Proc. Symp. Applied Math. 49, 1994. The discontinuity of Julia sets at parabolic parameters — the
  flagship far-future R&D target. Pages 91–138, DOI [10.1090/psapm/049/1315535](https://doi.org/10.1090/psapm/049/1315535)
  from the Crossref record (2026-12-27), which gives the year as 1995. Text not read.
- **Pierre Lavaurs.** *Systèmes dynamiques holomorphes: explosion de points périodiques paraboliques.*
  Thèse, Université Paris-Sud, 1989. Lavaurs maps / the limit of the imploding family.
- **Mitsuhiro Shishikura.** *The Hausdorff dimension of the boundary of the Mandelbrot set and Julia
  sets.* Annals of Mathematics 147(2), 1998. Parabolic renormalization; dim ∂M = 2.
- **Jean Écalle.** *Les fonctions résurgentes.* Publ. Math. Orsay, 1981–1985. Résurgence theory
  underlying the Écalle–Voronin horn-map invariants used by parabolic renormalization.

  FF use: the Animation Editor (#2080, `UI.Avalonia/ViewModels/AnimationEditorViewModel.cs`) describes
  and draws the CardioidApproach shape as a walk of c along the main cardioid toward the parabolic
  point 1/4 (the faithful implosion of #911 / #920); the curve is sampled with
  `Abstractions/Animation/AnimationMotion.cs` → `ParabolicImplosionMath.CardioidPoint`.

<a id="escape-geometry-scattering"></a>

The dual-orbit escape-geometry map (`Docs/Technical/Theoretical-Fractal-RnD.md` §3.6, epic #863) reads two
points of the Julibrot (z₀, c) space that share their parameter — the critical orbit and a second seed — and
colours their *relation*. The sets themselves are known (Mandelbrot, perturbed-z₀ Mandelbrot, Julibrot
slices, the bicomplex quadratic); the relational colourings are what FF adds (novelty research #1130:
`Docs/Technical/DualOrbit-Coloring-RnD.md` §8). It sits in the chaotic-scattering / fractal-basin-boundary /
finite-size-Lyapunov literature, which these entries anchor.

- <a id="ott-tel-1993"></a>**Edward Ott, Tamás Tél.** *Chaotic scattering: an introduction.* Chaos 3(4), 417–426, 1993, DOI [10.1063/1.165949](https://doi.org/10.1063/1.165949). Scattering
  functions, escape time, exit basins, angular observables — the vocabulary §3.6's derived scalars
  (`dualOrbitAngle`, `scatteringAngle`, `Δn`) borrow.
- **Celso Grebogi, Edward Ott, James A. Yorke.** *Fractal basin boundaries, long-lived chaotic
  transients, and unstable-unstable pair bifurcation.* Physical Review Letters 50, 1983. Fractal basin
  boundaries — the §3.6 `Δn` / exit-channel structure.
- <a id="grebogi-1983-final-state"></a>**Celso Grebogi, Steven W. McDonald, Edward Ott, James A. Yorke.** *Final state sensitivity: an
  obstruction to predictability.* Physics Letters A 99, 1983. The uncertainty exponent
  (`UncertaintyExponent`, #1127), and since #2285 alpha and D = 2 - alpha of every categorical
  basin picture (`BasinMeasures`, `BasinField=Uncertainty`, `--basin-stats`). Spike #2478 uses the
  same rule on pairs of directions (`Probes/EowBranesProbe.Bent.cs`).
- **Alessandro Daza, Alexandre Wagemakers, Bertrand Georgeot, David Guéry-Odelin, Miguel A. F.
  Sanjuán.** *Basin entropy: a new tool to analyze uncertainty in dynamical systems.* Scientific
  Reports 6, 31416, 2016, DOI [10.1038/srep31416](https://doi.org/10.1038/srep31416); read as
  [arXiv:1605.02342](https://arxiv.org/abs/1605.02342). `BasinEntropy` (#1127), and since #2285
  S_b, S_bb over 5 x 5 boxes and the ln 2 test for every categorical basin picture
  (`BasinMeasures`, `BasinField=Entropy`, `--basin-stats`). The per-pixel moving window is an FF
  display choice, not the paper's. #2264 also shades outcome colours by it (`BasinShade`).
- <a id="wagemakers-wada-2020"></a>**Alexandre Wagemakers, Alvar Daza, Miguel A. F. Sanjuán.** *How to
  detect Wada Basins.* [arXiv:2005.05923](https://arxiv.org/abs/2005.05923), 2020 (no journal reference on
  the arXiv page). Defines a Wada boundary point as one that every surrounding ball shows touching all
  basins, and describes the grid test that counts the outcomes round each box while refining. Basis of
  the `BasinWada` marker (#2264), which does the count once, at pixel size, with no refinement, so it
  shows where three outcomes meet and does not prove the Wada property.

<a id="wagemakers-basins-zoo-2025"></a>

- **Alexandre Wagemakers.** *Basins of Attraction: A Dynamical Zoo.* arXiv
  [2504.01580](https://arxiv.org/abs/2504.01580), 2025 (title, author and v1 date 2 Apr 2025 checked on
  the arXiv abstract page 2026-12-02). The abstract page lists the related DOI
  [10.1142/S0218127425300241](https://doi.org/10.1142/S0218127425300241) but no journal reference; the
  journal details were not checked. A catalogue of ODE and map systems with fractal and Wada basins.
  FF cites it for the ODE deep-zoom spike (#2133,
  [ODE-Deep-Zoom-Spike.md](Technical/ODE-Deep-Zoom-Spike.md)). Read on 2026-12-27 (arXiv v2): its remark that some
  basins look fractal but are smooth below ~10⁻¹⁶ is about dissipative systems only (magnetic pendulum, slim fractals), for
  which it cites [Motter et al. 2013](#motter-2013-doubly-transient) and [Chen et al. 2017](#chen-2017-slim-fractals). It
  makes no such claim for Hénon–Heiles.
- **Helena E. Nusse, James A. Yorke.** *Wada basin boundaries and basin cells.* Physica D 90, 1996.
  Wada (three-or-more-way) exit basins.

<a id="sweet-ott-yorke-1999"></a>

- **David Sweet, Edward Ott, James A. Yorke.** *Topology in chaotic scattering.* Nature 399, 315–316,
  27 May 1999 (scientific correspondence). The four-mirror-ball Wada photograph: four touching mirrored
  balls stacked as a tetrahedron, a light ray leaving the inner chamber through one of four openings in
  the tetrahedron's faces, the four exit basins sharing one fractal boundary (dimension ≈ 1.6). Volume,
  pages, date and the experimental setup were checked against the article PDF attached to #1444. It is
  the target of the Wada mirror-spheres epic (#1439–#1444): `MirrorSpheresCalculator` (#1440) traces
  that scatterer. It is also context for the chaotic-billiard modes (#1445). Paul Bourke's page (below)
  lists the article as *Complex topology in chaotic scattering: a laboratory observation*, which may be
  a preprint title.

<a id="braun-heusler-muller-haake-2002"></a>

- **Peter A. Braun, Stefan Heusler, Sebastian Müller, Fritz Haake.** *Statistics of self-crossings and avoided
  crossings of periodic orbits in the Hadamard-Gutzwiller model.* European Physical Journal B 30, 189 (2002),
  arXiv:nlin/0206023, <https://arxiv.org/abs/nlin/0206023>. Details checked against the arXiv record. Prior art
  found by the Billiard Rays prior-art check (#1512): the statistics of trajectory self-crossings, and how
  crossing angles relate to the orbit's loops, are an established subject in periodic-orbit theory. FF's
  Billiard Rays counts self-crossings separately from crossings between rays (#1508) and does not claim them
  as new.

<a id="muller-2003"></a>

- **Sebastian Müller.** *Classical basis for quantum spectral fluctuations in hyperbolic systems.* European
  Physical Journal B 34, 305 (2003), arXiv:nlin/0303050, <https://arxiv.org/abs/nlin/0303050>. Details checked
  against the arXiv record. Pairs of periodic orbits with self-crossings, backed by numerics in two billiards:
  the desymmetrized diamond billiard and the cardioid billiard (confirmed in the arXiv text, 2026-12-27). Same
  prior-art role as Braun et al. 2002 above (#1512). Its crossing density with the factor sin ε (16) is prior art
  for the crossing-angle colour (#1527).

<a id="billiard-crossings"></a>

**Crossings of trajectories (Billiard Rays prior-art pass, #1527)**

Used for the prior-art table in [Theoretical-Fractal-RnD.md](Technical/Theoretical-Fractal-RnD.md) §2.5. FF uses no formula or code from these works. Journal records
are from Crossref, 2026-12-27; "read in part" means passages of the arXiv text.

- <a id="phalempin-2024"></a>**Maxence Phalempin.** *Limit Theorems for Self-Intersecting Trajectories in Z-Extensions.* Communications in Mathematical Physics 405 (5), 128,
  2024. DOI [10.1007/s00220-024-04972-1](https://doi.org/10.1007/s00220-024-04972-1); arXiv:2201.01980. Read in part. The limit constant is the mean number of
  crossings of two independent trajectories: the prior art for counting crossings between different rays.
- <a id="pene-2014"></a>**Françoise Pène.** *Self-intersections of trajectories of the Lorentz process.* Discrete and Continuous Dynamical Systems 34 (11), 4781–4806, 2014.
  DOI [10.3934/dcds.2014.34.4781](https://doi.org/10.3934/dcds.2014.34.4781); arXiv:1304.0884. Read in part, through a summary. Self-crossings grow as t log t.
- <a id="jung-sardari-2023"></a>**Junehyuk Jung, Naser Talebizadeh Sardari.** *Intersecting geodesics on the modular surface.* Algebra & Number Theory 17 (7), 1325–1357, 2023.
  DOI [10.2140/ant.2023.17.1325](https://doi.org/10.2140/ant.2023.17.1325); arXiv:2101.08768. Read in part, through a summary. Crossing angles between two families
  of closed geodesics follow sin θ.
- <a id="muller-2007"></a>**Sebastian Müller, Stefan Heusler, Petr Braun, Fritz Haake.** *Semiclassical approach to chaotic quantum transport.* New Journal of Physics 9 (1), 12, 2007.
  DOI [10.1088/1367-2630/9/1/012](https://doi.org/10.1088/1367-2630/9/1/012); arXiv:cond-mat/0610560. Read in part. Encounters between two different trajectories
  through an open cavity.
- <a id="albers-2024"></a>**Thijs Albers, Stijn Delnoij, Nico Schramma, Maziyar Jalaal.** *Billiards with Spatial Memory.* Physical Review Letters 132 (15), 157101, 2024. DOI
  [10.1103/PhysRevLett.132.157101](https://doi.org/10.1103/PhysRevLett.132.157101); arXiv:2307.01734. Read through a summary. A ball that reflects off its own past path.
- <a id="dong-2026"></a>**Anji Dong, Colin Edsey, Shuta Iwai, Alexandru Zaharescu.** *Self-intersection Points of Billiard Trajectories in a Square with Small Pockets.* arXiv:2609.29659,
  <https://arxiv.org/abs/2609.29659>. Preprint of August 2026, read in part, through a summary. Exact number of self-crossings before the ball enters a pocket.
- <a id="kaplan-2002"></a>**Lev Kaplan.** *Statistics of Branched Flow in a Weak Correlated Random Potential.* Physical Review Letters 89 (18), 184103, 2002. DOI
  [10.1103/PhysRevLett.89.184103](https://doi.org/10.1103/PhysRevLett.89.184103); arXiv:nlin/0206040. Record and search summary only. Densities of ray flow.
- <a id="joyce-1975"></a>**W. B. Joyce.** *Sabine's reverberation time and ergodic auditoriums.* Journal of the Acoustical Society of America 58 (3), 643–655, 1975. DOI
  [10.1121/1.380711](https://doi.org/10.1121/1.380711). Record and search summary only. Rooms as billiards, path lengths of single rays.
- <a id="seoane-sanjuan-2013"></a>**Jesús M. Seoane, Miguel A. F. Sanjuán.** *New developments in classical chaotic scattering.* Reports on Progress in Physics 76 (1), 016001 (online December
  2012). DOI [10.1088/0034-4885/76/1/016001](https://doi.org/10.1088/0034-4885/76/1/016001). Record and search summary only. Review.

<a id="glasser-2007-mpipks"></a>

- **Sylvia Glasser** (software), Max Planck Institute for the Physics of Complex Systems, Nonlinear Dynamics and
  Time Series Analysis group. *Visualisation of a 3D billiard*, © 2007,
  <https://pks.mpg.de/nonlinear-dynamics-and-time-series-analysis/visualization-of-dynamical-systems/visualisation-of-a-3d-billiard>.
  An interactive tracer of individual light rays in the Sweet-Ott-Yorke four-mirror-ball scatterer (above),
  with a mode that raises the number of reflections. No publication date beyond the copyright year. Prior art
  for drawing billiard rays in real space; it traces individual rays and does not accumulate a density
  (#1512, context for Billiard Rays #1506).

<a id="sinai-1970"></a>

- **Yakov G. Sinai.** *Dynamical systems with elastic reflections. Ergodic properties of dispersing billiards.*
  Russian Mathematical Surveys 25(2), 137–189 (1970), doi:10.1070/RM1970v025n02ABEH003794
  (Russian original: Uspekhi Mat. Nauk 25(2(152)), 141–192, 1970), <https://mathnet.ru/eng/rm5322>. Details
  checked against the Math-Net.Ru record. The ergodicity of dispersing billiards, the setting of the periodic
  Lorentz gas. Background for the lattice billiard geometries (#1539): FF only arranges disks on a square or
  hexagonal grid and traces rays through a finite patch with its existing billiard tracer; it claims nothing
  about the gas's dynamics.

<a id="bunimovich-sinai-1981"></a>

- **Leonid A. Bunimovich, Yakov G. Sinai.** *Statistical properties of Lorentz gas with periodic configuration of
  scatterers.* Communications in Mathematical Physics 78(4), 479–497 (1981), doi:10.1007/BF02046760,
  <https://projecteuclid.org/journals/communications-in-mathematical-physics/volume-78/issue-4/Statistical-properties-of-Lorentz-gas-with-periodic-configuration-of-scatterers/cmp/1103908786.pdf>.
  Volume, issue, pages and DOI checked against the Princeton and MaRDI records. The standard reference for the
  periodic Lorentz gas (a particle among fixed scatterers on a lattice). Same role as Sinai 1970 above (#1539):
  the name and the model behind the `SquareLattice` / `HexLattice` geometries and the Hexagonal Lorentz Gas
  preset.

<a id="schlick-fresnel"></a>

- **Christophe Schlick.** *An inexpensive BRDF model for physically-based rendering.* Computer Graphics
  Forum 13(3), 1994. doi:10.1111/1467-8659.1330233, <https://diglib.eg.org/handle/10.2312/6905>.
  Schlick's Fresnel approximation F0 + (1 − F0)(1 − cos θ)⁵. FF uses it for the mirror-spheres photo
  mode's per-bounce reflectance (`MirrorSpheresScene.Schlick`, #1441), and the GPU shading kernels
  already used it (`GpuKernelUtils`, P7c.3). Author, year and DOI are from the Eurographics Digital
  Library record. The page range 233–246 is from Wikipedia (*Schlick's approximation*) and isn't yet
  checked against the journal.

<a id="yoneyama-lakes-of-wada"></a>

- **Kunizô Yoneyama.** *Theory of continuous set of points (not finished).* Tohoku Mathematical
  Journal, First Series 12, 43–158, 1917.
  <https://www.jstage.jst.go.jp/article/tmj1911/12/0/12_0_43/_article>. The "Lakes of Wada"
  construction, which Yoneyama credited to Takeo Wada: three or more disjoint open regions that share
  one common boundary. The Wada property the mirror-spheres basins (#1440) show is named after it. The
  title, volume and pages are from the J-STAGE listing. That the lakes appear on page 60 and are
  credited to Wada comes from secondary sources (Wikipedia, *Lakes of Wada*); it isn't yet checked
  against the paper's text.

<a id="bourke-wada"></a>

- **Paul Bourke.** *Wada basins: rendering chaotic scattering.* <https://paulbourke.net/fractals/wada/>,
  December 1998 (addition December 2000). Prior art for ray-traced renders of the four-ball Wada
  scatterer (Tachyon and POV-Ray models). It uses the same tangent arrangement FF uses (centres at
  even-parity cube corners, radius √2 at FF's scale), coloured lights at three gaps and the camera at
  the fourth, and notes that the number of reflections traced per ray is the setting that matters.
  `MirrorSpheresCalculator` (#1440) builds on this kind of render; it is not new as an image. Linked by
  the user on #1444.
- **E. Aurell, G. Boffetta, A. Crisanti, G. Paladin, A. Vulpiani.** *Predictability in the large: an
  extension of the concept of Lyapunov exponent.* Journal of Physics A 30, 1997. Finite-size Lyapunov
  exponent (FSLE) — the finite-separation reading of `D = E_c − E_z`.
- **George Haller.** *Lagrangian coherent structures.* Annual Review of Fluid Mechanics 47, 2015. FTLE
  ridges / transport barriers — the applied twin of the §3.6 separation field (fluid mixing, dispersal,
  predictability).
- **Brian Cabral, Leith Leedom.** *Imaging vector fields using line integral convolution.* SIGGRAPH
  1993. The LIC flow texture (#1128).
- **Alan Norton.** *Generation and display of geometric fractals in 3-D.* Computer Graphics (SIGGRAPH)
  16(3), 1982. Quaternion Julia rendering — basis for §3.6's quaternion variant and 4D→3D projection.

<a id="bourke-random-tile"></a>

- **Paul Bourke.** *Random space filling of the plane.*
  <https://paulbourke.net/fractals/randomtile/>, 2011. The power-law shape-size distribution and
  random non-overlapping placement scheme implemented by the `RandomTile` calculator — shapes of
  radius $r_i = r_{\max}/(i+1)^{1/\alpha}$ dropped at random positions and rejected on overlap until
  the plane fills. See [RandomTile dev plan](Technical/RandomTile-Plan.md).

<a id="gravitational-scattering"></a>

#### Gravitational & relativistic scattering

Sources for [Theoretical-Fractal-RnD.md §2.6](Technical/Theoretical-Fractal-RnD.md) (black hole shadows
#1922 and #1942–#1948). Checked 2026-11-19 against arXiv / DOI / INSPIRE / ADS / publisher records unless
the entry says otherwise. Nothing is implemented yet; each implementing PR adds point-of-use comments.

<a id="shipley-dolan-2016"></a>

- **Jake O. Shipley, Sam R. Dolan.** *Binary black hole shadows, chaotic scattering and the Cantor set.*
  Classical and Quantum Gravity 33(17), 175001, 2016. DOI 10.1088/0264-9381/33/17/175001,
  <https://arxiv.org/abs/1603.04469>. Shadows of two extremally charged black holes in the
  Majumdar–Papapetrou spacetime; Cantor-like and self-similar shadow structure. Basis of
  `BlackHoleShadow` (#1922): spacetime choice and validation figures. Implemented in #1923
  (`Engine/Scattering/MajumdarPapapetrou.cs`, `Engine/Calculators/BlackHoleShadowCalculator.cs`):
  the metric and U (Eqs. 1, 3), the Hamiltonian of §II.1 and its equations of motion (Eq. 6), the
  binary placement z± = ±a M∓/(M₊+M₋), the planar launch congruence at r_max (default 50M) with θ
  measured from the −z axis (§III.2), and the default a = 2, unit masses. Read via ar5iv on 2026-11-20.
  The paper states no numerical capture rule; FF's (capture inside a fraction of the mass, well inside
  the photon sphere) is its own choice. #1925 keeps the planar congruence as the default
  `Parallel` projection and adds a `Pinhole` one for lensed skies (FF's addition, not the paper's).
  #1995 (User Lens) runs the same Hamiltonian (their Eq. 6 form) with a user-written U and its symbolic
  gradient (`Engine/Scattering/UserLens.cs`).

<a id="yumoto-2012"></a>

- **Akifumi Yumoto, Daisuke Nitta, Takeshi Chiba, Naoshi Sugiyama.** *Shadows of Multi-Black Holes:
  Analytic Exploration.* 2012. <https://arxiv.org/abs/1208.0635> (v2, read from the user's copy of
  the PDF on 2026-11-20). Analytic estimates in the Majumdar–Papapetrou spacetime: the extreme
  Reissner–Nordström shadow radius 4M (§II.A), the eyebrow width (Eqs. 15–16) and the first-order
  shifted, elliptic main shadow of a hole with a distant companion (Eqs. 34 and 40). #1923 tests the
  shadow radius and Eq. 40 against the traced rays (`S1923BlackHoleShadowTests`); #1924 integrates its
  orbit equation (Eqs. 3–4, areal R = r + M, periastron root of the quadratic) by quadrature as the
  reference for the winding, deflection and closest-approach channels (`S1924BlackHoleChannelTests`). **Journal reference
  not verified.** #1996 draws each hole of a Math Plane 3D `geodesic` as a wire sphere of radius m, the
  isotropic radius of a single hole's photon sphere (§II.A).

<a id="nitta-chiba-sugiyama-2011"></a>

- **Daisuke Nitta, Takeshi Chiba, Naoshi Sugiyama.** *Shadows of Colliding Black Holes.* Physical
  Review D 84, 063008, 2011. <https://arxiv.org/abs/1106.2425>. Shadows in the Kastor–Traschen
  solution, where the eyebrows were first reported; the work Yumoto et al. 2012 builds on. Citation
  checked via Yumoto et al.'s reference list and the arXiv listing, not the journal page.

<a id="majumdar-1947"></a>

- **S. D. Majumdar.** *A class of exact solutions of Einstein's field equations.* Physical Review 72,
  390–398, 1947. <https://inspirehep.net/literature/42698>. The static multi-black-hole
  (Majumdar–Papapetrou) metric used by #1922. (Yumoto et al. 2012's reference list prints the pages
  as 930; INSPIRE and Shipley & Dolan give 390.)

<a id="papapetrou-1947"></a>

- **A. Papapetrou.** *A static solution of the equations of the gravitational field for an arbitrary
  charge-distribution.* Proceedings of the Royal Irish Academy, Section A 51, 191–204, 1947.
  <https://inspirehep.net/literature/4126> (MathSciNet MR0026458). Independent discovery of the same class
  of solutions. Title verified 2026-11-20 (#1928) against the INSPIRE record and the MathSciNet
  listing; previously listed under *Citations awaiting verification* with volume and page only.

<a id="alonso-ruiz-sanchez-2007"></a>

- **Daniel Alonso, Antonia Ruiz, Manuel Sánchez-Hernández.** *Escape of photons from two fixed extreme
  Reissner-Nordström black holes.* 2007 (v2 2008). <https://arxiv.org/abs/gr-qc/0701052>. Photon escape
  and chaotic scattering for the same two-hole spacetime. Prior art named in the `BlackHoleShadow` help
  page (#1928); FF uses nothing from it. **Journal reference not verified.**

<a id="kluitenberg-roest-seri-2022"></a>

- **Martijn Kluitenberg, Diederik Roest, Marcello Seri.** *Chaotic light scattering around extremal black
  holes.* 2022. <https://arxiv.org/abs/2211.06880>. A mathematical proof that light scattering around
  several extremal (Majumdar–Papapetrou) holes is chaotic, for three or more holes in a plane. Prior art
  named in the `BlackHoleShadow` help page (#1928); FF uses nothing from it. Trettel 2025 cites it as
  published in Bollettino dell'Unione Matematica Italiana, 2023. **Journal reference not verified.**

<a id="trettel-2025"></a>

- **Steve Trettel.** *Classical Optics for Charged Black Holes.* Proceedings of Bridges 2025:
  Mathematics and the Arts, 475–478, 2025 (Tessellations Publishing). <https://arxiv.org/abs/2505.04633>,
  <http://archive.bridgesmathart.org/2025/bridges2025-475.html>. Renders several extremally charged
  (Majumdar–Papapetrou) black holes, their shadows included, in real time by treating their light as rays
  in flat space with refractive index n = U². The closest prior art to `BlackHoleShadow` found by the
  #1928 search: FF does not use the optical analogy (it integrates the Hamiltonian of Shipley & Dolan
  directly). Named in the help page. #1995 (User Lens) cites the n = U² picture in its help and panel to
  explain what a non-harmonic user U is: an optical medium for the rays, not a spacetime.

<a id="aguirre-vallejo-sanjuan-2001"></a>

- **Jacobo Aguirre, Juan C. Vallejo, Miguel A. F. Sanjuán.** *Wada basins and chaotic invariant sets in
  the Hénon-Heiles system.* Physical Review E 64, 066208, 2001. Preprint mp_arc 01-452
  (<https://web.ma.utexas.edu/mp_arc-bin/mpa?yn=01-452>). Shows the three exit basins of the open
  Hénon–Heiles Hamiltonian are fractal and Wada. Basis of #1942: `HenonHeilesBasins` renders these exit
  basins in both launch spaces the paper's figures use (the (x, y) plane and the (y, py) section on
  x = 0) and its tests repeat the Wada check in a small window. The calculator and help page cite it.
  Prior art: exit-basin pictures of this system are standard in the chaotic-scattering literature; a
  2026-11-21 search found no dedicated interactive explorer, which is all FF adds.

<a id="henon-heiles-1964"></a>

- **Michel Hénon, Carl Heiles.** *The applicability of the third integral of motion: Some numerical
  experiments.* The Astronomical Journal 69, 73, 1964 (pages 73–79 per secondary sources; the ADS record
  gives the start page). DOI [10.1086/109234](https://doi.org/10.1086/109234), ADS 1964AJ.....69...73H
  (<https://ui.adsabs.harvard.edu/abs/1964AJ.....69...73H/abstract>), checked 2026-11-21. Defines the
  potential V = (x² + y²)/2 + x²y − y³/3 that `HenonHeilesBasins` (#1942) integrates
  (`Engine/Scattering/HenonHeiles.cs`). Also used by the Math Plane `trajectory henonheiles` statement
  (#1993, the same scene code with the path recorded) and its "Path: Henon-Heiles escape" demos, which draw
  the levels V = E and V = 1/6 and the three saddles. Also the default potential of the User Potential
  family (#1994, `Engine/Scattering/UserPotential.cs`), whose "User Potential - Henon-Heiles" preset
  reproduces the built-in basin map from the formula. And the default Hamiltonian of the User Hamiltonian
  family (#1997, `Engine/Scattering/UserHamiltonian.cs`), whose "User Hamiltonian - Henon-Heiles Section"
  preset reproduces the built-in Section view from H written out. And the "User System - Henon-Heiles
  Twin" preset of the User System family (#2161, `Engine/Scattering/UserSystem.cs`): the Section view
  written as system text (`hamiltonian H = …`), held to the built-in fates on ≥ 99 % of pixels by its tests.

<a id="nagler-2004"></a>

- **Jan Nagler.** *Crash test for the Copenhagen problem.* Physical Review E 69, 066218, 2004.
  Escape / crash / bounded fates in the equal-mass restricted three-body problem. Basis of #1943.
  DOI [10.1103/PhysRevE.69.066218](https://doi.org/10.1103/PhysRevE.69.066218) (issue 6), checked against
  the Crossref record 2026-11-21 (first checked via secondary citation: a library catalogue record and a
  2015 Zotos paper's reference list). `ThreeBodyBasins` (Fates view) renders these fates for μ = 1/2;
  the crash radius, escape radius and time limit are FF's own settings, not values taken from the paper.
  Also used by the Math Plane `trajectory threebody` statement (#1993, the same scene code with the path
  recorded) and its "Path: Copenhagen problem" demo (zero-velocity curve 2Ω = C, the primaries and L1–L5;
  FF's Ω, without the constant some authors add). Also the Params form's three-body diagram (#2074,
  `UI.Avalonia/Controls/ThreeBodyDiagram.cs`): the primaries, L1–L5, the zero-velocity region 2Ω < C
  and the Jacobi thresholds C(Li) = 2Ω(Li), from the same engine code. Also the "User Potential - Copenhagen Problem" preset
  (#1994): V = −Ω in the rotating frame with E = −C/2, which reproduces most of the Fates view. And the
  "User System - Three-Body Twin" preset (#2161, User System family): the Fates view for μ = 1/2 written as
  system text (rotating-frame equations, crash and escape exits), held to the built-in fates on ≥ 99 % of
  pixels by its tests.

<a id="nagler-2005"></a>

- **Jan Nagler.** *Crash test for the restricted three-body problem.* Physical Review E 71, 026227, 2005.
  The same analysis for general mass ratio. Basis of #1943. DOI
  [10.1103/PhysRevE.71.026227](https://doi.org/10.1103/PhysRevE.71.026227) (issue 2), checked against the
  Crossref record 2026-11-21 (first checked via secondary citation, as above). `ThreeBodyBasins` takes any
  mass ratio 0 < μ ≤ 1/2.

<a id="suraj-2018"></a>

- **Md Sanam Suraj, Euaggelos E. Zotos, Charanpreet Kaur, Rajiv Aggarwal, Amit Mittal.** *Fractal basins of
  convergence of libration points in the planar Copenhagen problem with a repulsive quasi-homogeneous Manev-type
  potential.* International Journal of Non-Linear Mechanics 103, 113-127, July 2018. DOI
  [10.1016/j.ijnonlinmec.2018.04.012](https://doi.org/10.1016/j.ijnonlinmec.2018.04.012) (record checked on Crossref
  2026-12-26); [arXiv:1807.00175](https://arxiv.org/abs/1807.00175), whose text and figures were read 2026-12-26.
  Basis of the six "User Equation - Manev Copenhagen" presets (#2284, `FractalRegion.ManevPotential`): the potential is
  their eq. 1 with Δ = 2 + 4e, the values of e are panels of their figures 3, 4, 7, 8 and 12, and the basin maps were
  compared with those panels by eye. The root lists are FF's own numbers (the paper prints no coordinates). FF finds
  the paper's number of points in every range of e. The split over the axes is the one its section 3 describes; the
  list in its section 2 counts some ranges differently (for example "one collinear" for the nine points below
  e = -0.46671, all of which lie on the two axes).

<a id="zotos-2016"></a>

- **E. E. Zotos.** *Fractal basins of attraction in the planar circular restricted three-body
  problem with oblateness and radiation pressure.* Astrophysics and Space Science 361 (6), 181, 2016.
  DOI [10.1007/s10509-016-2769-1](https://doi.org/10.1007/s10509-016-2769-1); preprint
  <https://arxiv.org/abs/1608.08610>. Volume, issue and article number checked against the Crossref record
  2026-11-21. Newton–Raphson basins of the equilibrium points on the configuration plane. Basis of #1943's
  Lagrange view, which uses the same multivariate Newton–Raphson map on ∇Ω without the oblateness and
  radiation-pressure terms. Prior art: both #1943 views are well studied (Nagler, Zotos); FF adds the
  interactive / batch explorer. #1989 generalises the same Newton–Raphson basin map to any user-written
  potential Φ(x, y) (User Equation *Newton Φ*, symbolic gradient and Hessian); the map itself is Zotos's,
  the equation-language front end is FF's.

<a id="chirikov-1979"></a>

- **Boris V. Chirikov.** *A universal instability of many-dimensional oscillator systems.* Physics Reports
  52, 263–379, 1979. DOI 10.1016/0370-1573(79)90023-1 (title, volume, pages and DOI from bibliographic
  records, 2026-12-23; the paper was not opened). The standard map,
  p → p + K sin q, q → q + p (new p), both mod 2π: the Math Plane demo *Cloud: the standard map* and
  `Server.Tests/S2268DensityCloudTests.cs` (#2268). The kick K = 1.2 is FF's pick.

<a id="henon-1976"></a>

- **M. Hénon.** *A two-dimensional mapping with a strange attractor.* Communications in Mathematical
  Physics 50(1), 69–77, 1976. DOI 10.1007/BF01608556 (Crossref record checked 2026-12-13). The map
  x → 1 − a x² + y, y → b x at a = 1.4, b = 0.3: the "User System - Henon Map" preset and the
  direct-iteration check of discrete maps in the User System family (#2165,
  `RegionFractalParams.UserSysHenonMapText`, `Server.Tests/S2165UserSystemP6Tests.cs`). The paper's text was
  not opened; the map and the parameter values are the widely reproduced ones. #2268: the Math Plane demo
  *Cloud: the Henon attractor*.

<a id="kovacic-brennan-duffing-2011"></a>

- **Ivana Kovacic, Michael J. Brennan (eds.).** *The Duffing Equation: Nonlinear Oscillators and their
  Behaviour.* Wiley, 2011. DOI 10.1002/9780470977859 (Crossref record checked 2026-12-13). The reference
  for the double-well Duffing oscillator x'' + δx' − x + x³ = γ cos(ωt) of the "User System - Duffing Wells"
  and "User System - Driven Duffing Sections" presets (#2165); the damping, drive and the four
  stroboscopic attractor points are FF's own picks and computations. The book's text was not opened.
  #2167: also the "User System Volume - Duffing over Damping" preset (the same oscillator with the
  damping as a launch axis; the box is FF's pick).
  Georg Duffing's 1918 monograph is the equation's origin; its details are under *Citations awaiting
  verification*.

<a id="moon-li-1985"></a>

- **F. C. Moon, G.-X. Li.** *Fractal Basin Boundaries and Homoclinic Orbits for Periodic Motion in a
  Two-Well Potential.* Physical Review Letters 55(14), 1439–1442, 1985. DOI 10.1103/PhysRevLett.55.1439
  (Crossref record checked 2026-12-13). Fractal boundaries between the basins of the periodic motions of
  the driven double-well Duffing oscillator: the phenomenon the "User System - Driven Duffing Sections"
  preset shows (#2165). Its parameter values are FF's, not the paper's; the text was not opened.

<a id="guckenheimer-holmes-1983"></a>

- **John Guckenheimer, Philip Holmes.** *Nonlinear Oscillations, Dynamical Systems, and Bifurcations of
  Vector Fields.* Applied Mathematical Sciences, Springer New York, 1983. DOI 10.1007/978-1-4612-1140-2
  (Crossref record checked 2026-12-13; series volume not given there, so not given here). A standard text
  for Poincaré maps, the stroboscopic map of a periodically forced oscillator and attractors: the
  textbook background of the User System's `section every` and `attractor` statements (#2165,
  `Engine/Scattering/UserSystem.cs`), and of the phase portraits the Math Plane `flow` statement draws
  (#2166, `Engine/Scattering/UserSystemFlow.cs`). FF claims nothing new there; the settle and sampling checks are FF's
  own. The book's text was not opened. #2258: textbook background, too, for the Physics Lab's Model badge
  (`Equations/RealSystemModelClass.cs`): conservative and dissipative flows told apart by the divergence of the
  vector field (Liouville's theorem, under *Citations awaiting verification*) or the sign of dE/dt; the
  numeric sampling test is FF's own.

<a id="jobard-lefer-1997"></a>

- **Bruno Jobard, Wilfrid Lefer.** *Creating Evenly-Spaced Streamlines of Arbitrary Density.* In
  Visualization in Scientific Computing '97 (Eurographics), Springer Vienna, 1997, pp. 43–55. DOI
  10.1007/978-3-7091-6876-9_5 (Crossref record checked 2026-12-13). The idea behind the spacing of the
  Math Plane `flow` statement's streamlines (#2166, `Engine/Scattering/UserSystemFlow.cs`): seeds at a
  set separation, and a line stops where it comes too close to one already drawn. FF's version is
  simpler than the paper's (an occupancy grid instead of its distance test, seeds from a fixed grid
  rather than beside existing lines). The paper's text was not opened.

<a id="baker-gollub-1996"></a>

- **Gregory L. Baker, Jerry P. Gollub.** *Chaotic Dynamics: An Introduction.* 2nd edition, Cambridge
  University Press, 1996. ISBN 978-0-521-47685-0 (paperback) / 0-521-47106-0 (hardcover), per catalogue
  listings; Cambridge Core page
  <https://www.cambridge.org/core/books/chaotic-dynamics/D84B22ACFFAB488B75BF4C0725ED0DA5>, found by
  search during #2161, December 2026 (the first edition is not checked here). The book uses the damped, driven
  pendulum as its main model throughout (in FF's notation θ'' = −γθ' − sin θ + F cos(ωt); the book's own
  symbols are not checked here). FF uses that model as the default
  system of the User System family (#2161, `FractalParameters.UserSysDefaultText`, "User System - Driven
  Pendulum" preset, "User System: pendulum forcing" animation) and its undriven case in the "User System -
  Damped Pendulum Wells" preset. The parameter values (γ = 0.5, F = 1.35, ω = 0.67; damping 0.2 for the
  wells), the run-away exits and the rest-position colouring are FF's own picks, not values or figures
  from the book.

<a id="wald-1974"></a>

- **R. M. Wald.** *Black hole in a uniform magnetic field.* Physical Review D 10, 1680–1685, 1974.
  DOI 10.1103/PhysRevD.10.1680. The test-field solution (Killing vector as vector potential) used by
  #1944. Issue 6 and pages checked against the Crossref record 2026-11-21. `MagnetisedBlackHole` uses it
  in Schwarzschild, A = (B/2) ξ_(φ) (`Engine/Scattering/MagnetisedBlackHole.cs`), and its GPU twin
  `Engine/Scattering/MagnetisedBhGpu.cs` (#2163) the same equations in HLSL.

<a id="bautista-vega-2021"></a>

- **Joshua Bautista, Ian Vega.** *Chaotic exits from a weakly magnetized Schwarzschild black hole.*
  Classical and Quantum Gravity 38 (15), 155016, 2021. DOI
  [10.1088/1361-6382/ac0e19](https://doi.org/10.1088/1361-6382/ac0e19); preprint
  <https://arxiv.org/abs/2011.13402>. Journal details checked against the Crossref record 2026-11-21.
  Maps the capture / upstream / downstream exit basins of charged particles kicked vertically from
  circular orbits round a Schwarzschild black hole in Wald's field, finds them Wada, and measures basin
  entropy. **Prior art for #1944**: found by the #1944 prior-art search, it already publishes the fate-basin
  map the issue proposed. `MagnetisedBlackHole` takes from it the units (r_g = 2M, b = qB r_g / 2m), the
  effective potential (their eq. 3.7), the circular-orbit angular momentum ℓ± (eq. 4.2), the vertical-kick
  launch over (ρ0, ℰ) (the Kick view) and the three exit categories; the escape height is theirs as a
  setting (FF default 100, theirs 1000). FF adds the interactive / batch explorer and the Meridional view.
  Also used by the Math Plane `trajectory magbh` statement (#1993, the same scene code with the path
  recorded, drawn in the meridional (R, z) plane) and its "Path: charged particle near a black hole" demo.
  #2163 traces the same equations and exits on the GPU (`Engine/Scattering/MagnetisedBhGpu.cs`).

<a id="al-zahrani-2014"></a>

- **A. M. Al Zahrani.** *Escape of charged particles moving around a weakly magnetized Kerr black hole.*
  arXiv:1407.7069, 2014 (<https://arxiv.org/abs/1407.7069>). Escape conditions for charged particles kicked
  from orbits round a magnetised Kerr hole. Related prior art for #1944, named in the help page.

<a id="stuchlik-kolos-2016"></a>

- **Zdeněk Stuchlík, Martin Kološ.** *Acceleration of the charged particles due to chaotic scattering in
  the combined black hole gravitational field and asymptotically uniform magnetic field.* arXiv:1511.02936,
  2015 (<https://arxiv.org/abs/1511.02936>). Chaotic scattering of charged particles in the Wald field,
  Schwarzschild included. Related prior art for #1944, named in the help page.

<a id="kopacek-2010"></a>

- **O. Kopáček, V. Karas, J. Kovář, Z. Stuchlík.** *Transition from regular to chaotic
  circulation in magnetized coronae near compact objects.* The Astrophysical Journal 722, 1240–1259,
  2010. <https://arxiv.org/abs/1008.4650>. Charged-particle chaos near magnetised compact objects
  (recurrence analysis). Context and validation for #1944. Issue 2 and the DOI
  10.1088/0004-637X/722/2/1240 as given by the arXiv record (journal reference field), 2026-11-21.

<a id="levin-2000"></a>

- **Janna Levin.** *Gravity waves, chaos, and spinning compact binaries.* Physical Review Letters 84,
  3515, 2000. DOI 10.1103/PhysRevLett.84.3515, <https://arxiv.org/abs/gr-qc/9910040>. Chaos and fractal
  basin boundaries in post-Newtonian spinning binaries. Basis of #1945. Read 2026-11-21 (ar5iv rendering of
  the arXiv text): the letter prints only the structure of its equations, x¨ = a_PN + a_SO + a_SS + a_RR and
  dS_A/dt = Ω_A × S_A, and takes the explicit forms from [Kidder 1995](#kidder-1995).
  `SpinningBinaryBasins` reproduces its two basin set-ups as presets: the conservative map over the spin
  angles (θ1, θ2) at m2/m1 = 1/3, S_A/m_A² = 0.6, x_i = 5m, ẏ_i = 0.45 with Levin's criteria (separation
  r/m > 1000, more than 50 orbits), and the dissipative merger-side map at m2/m1 = 1.4/10, S1 = m1²,
  S2 = 0.7 m2², x_i = 26m, ẏ_i = 0.15. The letter gives no merge radius or spin azimuths; FF's are its own
  settings. Prior art: Levin's figures are this map; FF adds the explorer.

<a id="kidder-1995"></a>

- **Lawrence E. Kidder.** *Coalescing binary systems of compact objects to (post)^{5/2}-Newtonian order.
  V. Spin effects.* Physical Review D 52, 821–847, 1995. DOI
  [10.1103/PhysRevD.52.821](https://doi.org/10.1103/PhysRevD.52.821); preprint
  <https://arxiv.org/abs/gr-qc/9506022> (journal reference as given by the arXiv record). The equations
  `SpinningBinaryBasins` (#1945) integrates, transcribed from its Sec. II: relative acceleration Eqs. (3),
  (4a)–(4f) (Newtonian, 1PN, spin-orbit, 2PN, spin-spin, 2.5PN radiation reaction; harmonic coordinates,
  covariant spin supplementary condition), spin precession Eqs. (6a)–(6b), and the conserved energy
  Eqs. (8), (9a)–(9e) and angular momentum Eqs. (10), (11a)–(11d) used by the tests
  (`Engine/Scattering/SpinningBinary.cs`). #1996 draws its relative coordinate x = x1 − x2 as a 3D path in
  Math Plane 3D (`orbit3 ... spinbinary`).

<a id="peters-1964"></a>

- **P. C. Peters.** *Gravitational radiation and the motion of two point masses.* Physical Review 136,
  B1224–B1232, 1964. DOI [10.1103/PhysRev.136.B1224](https://doi.org/10.1103/PhysRev.136.B1224) (volume,
  pages and DOI from the APS listing and a Scilit record found 2026-11-21; the APS page itself not opened).
  The circular-orbit coalescence time a⁴/(4β), β = (64/5) m1 m2 (m1 + m2), that the #1945 tests compare
  Kidder's radiation-reaction term against.

<a id="schnittman-rasio-2001"></a>

- **J. D. Schnittman, F. A. Rasio.** *Ruling out chaos in compact binary systems.* Physical Review Letters
  87, 121101, 2001. <https://arxiv.org/abs/gr-qc/0107082>. Lyapunov exponents of 2PN spinning binaries:
  no chaos found. Part of the #1945 dispute, named in the help page.

<a id="cornish-levin-2002"></a>

- **N. J. Cornish, J. Levin.** Comment on "Ruling out chaos in compact binary systems". Physical Review
  Letters 89, 179001, 2002. <https://arxiv.org/abs/gr-qc/0207020>. Replies that positive Lyapunov
  exponents confirm the chaos. Part of the #1945 dispute, named in the help page.

<a id="hartl-buonanno-2005"></a>

- **M. D. Hartl, A. Buonanno.** *The dynamics of precessing binary black holes using the post-Newtonian
  approximation.* Physical Review D 71, 024027, 2005. <https://arxiv.org/abs/gr-qc/0407091>. Finds no chaos
  for quasi-circular orbits of 10–40 solar-mass binaries with realistic spins. Part of the #1945 dispute,
  named in the help page.

<a id="levin-2000-comments"></a>

<a id="dlmf-elliptic"></a>

- **NIST Digital Library of Mathematical Functions**, chapter 19 (Elliptic Integrals), Version 1.2.8, release
  2026-09-15: <https://dlmf.nist.gov/19.2> (definitions, eq. 19.2.8), <https://dlmf.nist.gov/19.4>
  (derivatives, eq. 19.4.1), <https://dlmf.nist.gov/19.8> (Gauss's arithmetic-geometric mean, eqs. 19.8.1,
  19.8.2, 19.8.5, 19.8.6). `BlackHoleRingOrbits` (#1947) computes the complete elliptic integrals K and E of
  the Bach–Weyl ring by the AGM and dK/dk from 19.4.1 (`Engine/Scattering/BlackHoleRing.cs`); the GPU twin
  `Engine/Scattering/BlackHoleRingGpu.cs` (#2163) runs the same AGM and derivative in HLSL. #2149 also uses the
  derivatives of <https://dlmf.nist.gov/19.4> and the power series of K, eq. 19.5.1 of
  <https://dlmf.nist.gov/19.5>, for the second derivatives of the ring's field
  (`Engine/Scattering/TangentFields.cs`; read 2026-12-23, Version 1.2.9, release 2026-12-15).

- **Comments on Levin 2000** — S. A. Hughes and N. J. Cornish, arXiv:gr-qc/0101024 and
  arXiv:gr-qc/0101041. One argues matched filtering is less affected than claimed; the other that with
  dissipation the basin boundaries are not truly fractal. Why #1945 labels its structure honestly.
  Checked against the arXiv records 2026-11-21: **Scott A. Hughes**, *Comment on "Gravity Waves, Chaos, and
  Spinning Compact Binaries"*, arXiv:gr-qc/0101024, Physical Review Letters 85, 5480, 2000, DOI
  10.1103/PhysRevLett.85.5480 (chaos will not strongly affect detection); **Neil J. Cornish**, same title,
  arXiv:gr-qc/0101041, Physical Review Letters 85, 3980, 2000, DOI 10.1103/PhysRevLett.85.3980 (higher-order
  dissipation removes the chaos, though the evolution may stay unpredictable in practice).

<a id="cornish-levin-1997"></a>

- **N. J. Cornish, J. J. Levin.** *The mixmaster universe is chaotic.* Physical Review Letters 78,
  998–1001, 1997. DOI 10.1103/PhysRevLett.78.998, <https://arxiv.org/abs/gr-qc/9605029>.
  Coordinate-independent fractal methods for Bianchi IX chaos. Basis of #1946. Read 2026-11-21 (ar5iv
  rendering): `MixmasterBasins` uses its equation of motion and constraint (eq. 2, minus sign before the
  ¼ term), Kasner indices and the outcome (exit at u > u_max, colour by the axis collapsing most quickly).

<a id="cornish-levin-farey-1997"></a>

- **N. J. Cornish, J. J. Levin.** *The mixmaster universe: A chaotic Farey tale.* Physical Review D
  55, 7489–7510, 1997. Companion paper (journal page not opened). Basis of #1946. arXiv
  <https://arxiv.org/abs/gr-qc/9612066>, DOI 10.1103/PhysRevD.55.7489 (as given by the arXiv record), read
  2026-11-21 (ar5iv rendering). `MixmasterBasins` takes from it the equations of motion (eq. 2), the
  Kasner-(u, v) launch (eq. 3, Kasner indices eq. 5, ω_o = 1/3, Ω_o from the constraint; their Fig. 16),
  the anisotropy launch (Ω = −1, α̇ = β̇ = 10, γ̇ from the constraint; their Fig. 19) with the variables of
  eqs. 70–72, the exit at u_exit = 8 and the outcome colouring, and the u-map (eq. 10) whose topological
  entropy ln 2 (eq. 32, credited there to Rugh) the tests check. The paper's eq. 1 prints the opposite sign
  before ¼ in the constraint from the PRL's eq. 2; FF uses the sign its equations of motion conserve.
  #1996 draws Mixmaster paths in Math Plane 3D (`orbit3 ... mixmaster`) in the same eqs. 70–72 variables,
  (β+, β−, Ω) (`Engine/Scattering/ScatterPath3D.cs`).
  #2163 traces the same equations, exit test and constraint correction on the GPU in double
  (`Engine/Scattering/MixmasterGpu.cs`).
  Not stated in the parts read: the integration direction and the Kasner-detection threshold (FF's own).

<a id="mixmaster-chaos-2000"></a>

- ***Mixmaster chaos.*** <https://arxiv.org/abs/gr-qc/0011001>, 2000. Revisits Cornish & Levin 1997,
  calls it inconclusive on method, reaches the same conclusion. Context for #1946. Checked against the arXiv
  record 2026-11-21: **A. E. Motter, P. S. Letelier**, Physics Letters A 285, 127–131, 2001, DOI
  10.1016/S0375-9601(01)00349-8 (journal reference as given by the arXiv record). Named in the help page.

<a id="semerak-sukova-2010"></a>

- **O. Semerák, P. Suková.** *Free motion around black holes with discs or rings: between
  integrability and chaos – I.* Monthly Notices of the Royal Astronomical Society, 2010. Schwarzschild +
  thin disc / ring (Weyl superposition), geodesic chaos. Basis of #1947. Volume / pages now from the arXiv
  record (2026-11-21): MNRAS 404, 545–574, 2010, DOI 10.1111/j.1365-2966.2009.16003.x, preprint
  <https://arxiv.org/abs/1211.4106> (read via its ar5iv rendering). `BlackHoleRingOrbits` takes from it the
  Weyl metric (eq. 1), λ's gradient (2), ν_Schw and λ_Schw (3, 4), the Bach–Weyl ring ν (6), the
  constants E, ℓ and geodesic equations (14–17) with the normalisation, the equatorial section (crossings
  both ways, plotted in r and u^r) and the preset values (ring at 20M, ℓ = 3.75M, ℰ = 0.977 / 0.94, ring mass
  varied). Not in the paper: the r_ring → Weyl b relation, the capture radius 2.05M and the ring-hit
  distance (FF's settings), and carrying λ along the orbit. The ring's closed-form λ (eq. 7), as transcribed
  from the ar5iv rendering, did not reproduce its own gradient (eq. 2) away from the ring (≈ 2e-6 against
  2e-7 at ρ = 5, z = 0) though it did near it; FF integrates that part instead and has not resolved whether
  the difference is a transcription or rendering loss.
  #2163 runs the Fates view's geodesic equations (16–17, with λ carried along) on the GPU,
  `Engine/Scattering/BlackHoleRingGpu.cs`; the Poincaré section stays on the CPU.

<a id="semerak-sukova-2012"></a>

- **O. Semerák, P. Suková.** *Free motion around black holes with discs or rings: between
  integrability and chaos – II.* MNRAS 425, 2455–2476, 2012. <https://arxiv.org/abs/1211.4107>. DOI
  10.1111/j.1365-2966.2012.21630.x (arXiv record). Part III: arXiv:1308.4306, DOI 10.1093/mnras/stt1587.
  Recurrence methods, sticky orbits. Basis of #1947. Later parts: III (Suková & Semerák, MNRAS 436,
  978–996, 2013), IV (Witzany, Semerák & Suková), V (Polcar, Suková & Semerák, ApJ 2019) — cite as used.

<a id="kayser-refsdal-stabell-1986"></a>

- **R. Kayser, S. Refsdal, R. Stabell.** Astronomy & Astrophysics 166, 36–52, 1986 (ADS
  1986A&A...166...36K). Introduces inverse ray shooting for microlensing magnification maps. Basis of
  #1948. **Title not verified.** `MicrolensingMap` (#1948, `Engine/Lensing/Microlensing.cs`) uses the
  method: rays on a jittered uniform lens-plane grid, mapped by the lens equation, counted per
  source-plane pixel. The shooting region, star-field set-up and jitter are FF's own choices.

<a id="paczynski-1986"></a>

- **B. Paczyński.** *Gravitational microlensing by the galactic halo.* The Astrophysical Journal 304, 1,
  1986. DOI [10.1086/164140](https://doi.org/10.1086/164140) (checked against the Crossref record
  2026-11-22). The point-lens magnification A(u) = (u² + 2) / (u √(u² + 4)) that #1948's Single layout
  is tested against (`S1948MicrolensingTests`) and that the help and preset name.

<a id="schneider-ehlers-falco-1992"></a>

- **P. Schneider, J. Ehlers, E. E. Falco.** *Gravitational Lenses.* Astronomy and Astrophysics Library,
  Springer, 1992. DOI [10.1007/978-3-662-03758-4](https://doi.org/10.1007/978-3-662-03758-4) (checked
  against the Crossref book record 2026-11-22). The
  dimensionless lens equation of point masses with smooth convergence and external shear, and the mean
  magnification 1 / ((1 − κ)² − γ²), that #1948 implements and tests; the chapter and equation numbers
  were not checked.

<a id="bartelmann-2010"></a>

- **Matthias Bartelmann.** *Gravitational Lensing.* arXiv [1010.3829](https://arxiv.org/abs/1010.3829),
  2010 (title, author and v1 date 19 Oct 2010 checked on the arXiv abstract page 2026-12-02). The page
  describes it as an invited review to appear in Classical and Quantum Gravity and lists the related DOI
  [10.1088/0264-9381/27/23/233001](https://doi.org/10.1088/0264-9381/27/23/233001); volume and article
  number were not checked separately. The thin-lens potential built from the 2D Laplacian's Green
  function, and critical curves / caustics as the singular set of the lens map and its image. Backs the
  Mandelbrot gravitational-lens spike (#2131, `Theoretical-Fractal-RnD.md` §3.7) with Schneider, Ehlers
  & Falco 1992 (above).

<a id="soneira-peebles-1978"></a>

- **R. M. Soneira, P. J. E. Peebles.** *A computer model universe - Simulation of the nature of the
  galaxy distribution in the Lick catalog.* The Astronomical Journal 83, 845-860, 1978. DOI
  [10.1086/112268](https://doi.org/10.1086/112268) (title, authors, volume, first page and DOI checked
  against the Crossref record 2026-11-24; the last page, 860, from the scanned original). Read from the
  scan (the user's copy of the ADS PDF, pp. 845-848, 853-856 and 859-860, pasted as OCR text). The
  hierarchical clustering model of the Cosmic Web family (#2021, `Engine/CosmicWeb/SoneiraPeebles.cs`):
  the clump construction (Eq. 1), the scaling D = 3 - gamma = log eta / log lambda (Eq. 4), the dumbbell
  placement of the final model with d1 = 11.35 h^-1 Mpc, d1/d2 = 1.10 and lambda = 1.76 (Eqs. 17-19),
  the level distribution P_L of Table I (L = 7..12; its column 3 is a test target), the uniform-in-sphere
  placement of their earlier model (Secs. IIa, IVa) and the clump density 3.1e-4 h^3 Mpc^-3 (Sec. IVc
  iii). The earlier model itself (Soneira & Peebles 1977, the paper's ref. "SP") is used only as this
  paper describes it; its random-eta distribution (Eq. 16) is not used. FF's own choices: a periodic box,
  fixed eta, the first-ratio generalisation, the point cap, the renderer. Cosmic Web epic #2020.

<a id="einasto-2026"></a>

- **Jaan Einasto.** *Fractal properties of the cosmic web.* arXiv:2608.04694 (v1, 5 August 2026),
  <https://arxiv.org/abs/2608.04694>, DOI 10.48550/arXiv.2608.04694 (arXiv-issued). Paper presented at
  the Sixth Zeldovich meeting (Pescara, July 2026); the arXiv record says "Submitted to Astronomy
  Reports" and gives no journal reference (checked 2026-11-24), so the volume and number are not known.
  A review: the fractal function D(r) = 3 + gamma(r), gamma = d log g / d log r, g = 1 + xi (Eqs. 2-4;
  g is not numbered), its change of regime near 3 h^-1 Mpc and D -> 3 at about 100 h^-1 Mpc. Cited by
  the Cosmic Web help and settings panel for the caveat that the real web is not a single-dimension
  fractal (#2021). The measurement chain is implemented in #2023 (`Engine/CosmicWeb/FractalDimension.cs`,
  read 2026-11-24 from the arXiv HTML): Eq. 2, the natural estimator xi = DD/RR - 1 (Sec. III, the
  paper's words "the natural estimator", DD and RR normalised pair counts); g = 1 + xi (unnumbered,
  Sec. III/IV); Eq. 3, gamma = d log g / d log r; Eq. 4, D = 3 + gamma (Sec. IV). The paper writes the
  derivative exactly and gives no binning or smoothing; FF's choices (log bins, analytic periodic RR, a
  seeded subsample, a 5-bin least-squares slope) are its own. The help's two-regime description (a
  change near 3 h^-1 Mpc, D(100) = 3.0) is from Sec. IV; the paper's summary puts the small-scale
  regime at r <= 4 h^-1 Mpc, which the help does not quote. Pointer that started the epic #2020.

<a id="zeldovich-1970"></a>

- **Ya. B. Zeldovich.** *Gravitational Instability: An Approximate Theory for Large Density
  Perturbations.* Astronomy and Astrophysics 5, 84-89, 1970 (received 19 September 1969; Institute of
  Applied Mathematics, Moscow). Title, author, journal, volume, pages and date from the first page of
  the scanned original (the user's OCR text of the ADS scan, 2026-11-24); the volume, first page and
  year agree with the reference list of a citing Crossref record (Matsubara, Yoshisato & Morikawa, ApJ
  504, 7, 1998, DOI 10.1086/306085). No DOI; Crossref holds no record of the paper itself. All six
  pages read (the user's OCR text). The second Cosmic Web generator (#2022, `Engine/CosmicWeb/Zeldovich.cs`) is his Eq. 1,
  r = a(t) q + b(t) p(q), divided by a(t): x = q + D s(q) with D = b/a and s = p. Linearising his Eq. 2,
  rho (a - alpha b)(a - beta b)(a - gamma b) = rho_mean a^3, gives delta = -(b/a) div p, i.e. FF's
  div s = -delta; both are tested directly (in Fourier space, and the particle density D delta at small
  D). His result that infinite density first appears on disc-like surfaces is the sheets ("pancakes")
  the generator shows past D ~ 1. Also used: his Eq. 5 (the linear density), p = grad Phi (Eqs.
  A.11-A.12: FF's s = -grad phi is the same with phi = -Phi), b/a growing as a for a flat universe (Eq.
  A.5, in the help), his remark (p. 85) that Eq. 2 no longer applies to matter that has passed infinite
  density (why FF's particles stream on through), and the sign distribution of the deformation
  eigenvalues for a Gaussian field (Eq. A.13 and the text after it: all of one sign 8% each way, 2:1 42%
  each way), which he attributes to Doroshkevich and which `S2022ZeldovichTests` checks (measured 8.0 /
  42.9 / 41.3 / 7.7%).

<a id="bertschinger-2001"></a>

- **Edmund Bertschinger.** *Multiscale Gaussian Random Fields for Cosmological Simulations.* The
  Astrophysical Journal Supplement Series 137, 1, 2001. arXiv:astro-ph/0103301; DOI 10.1086/322526
  (both from the arXiv record, checked 2026-11-24). Sec. II.1, Eqs. 7-9: a Gaussian random field on a
  periodic grid from real-space white noise, Fourier transformed, multiplied by T(k) = sqrt(P(k)) and
  transformed back; the reality condition xi(-k) = xi*(k). The linear field of the Zel'dovich
  generator (#2022). FF uses a power law times a Gaussian smoothing and normalises the field to rms 1
  (its own choices); Bertschinger's multiscale refinement is not used.

<a id="cooley-tukey-1965"></a>

- **James W. Cooley, John W. Tukey.** *An algorithm for the machine calculation of complex Fourier
  series.* Mathematics of Computation 19 (90), 297-301, 1965. DOI
  [10.1090/S0025-5718-1965-0178586-1](https://doi.org/10.1090/S0025-5718-1965-0178586-1) (checked
  against the Crossref record 2026-11-24). The radix-2 fast Fourier transform of `Engine/CosmicWeb/Fft3D.cs`
  (#2022), applied along each axis of the N^3 grid; FF's iterative bit-reversal form is the textbook
  arrangement, not transcribed from the paper.

<a id="box-muller-1958"></a>

- **G. E. P. Box, Mervin E. Muller.** *A Note on the Generation of Random Normal Deviates.* The Annals of
  Mathematical Statistics 29 (2), 610-611, 1958. DOI
  [10.1214/aoms/1177706645](https://doi.org/10.1214/aoms/1177706645) (checked against the Crossref
  record 2026-11-24). Two independent unit normals from two uniforms: the white noise of the Zel'dovich
  generator (#2022) and the Gaussian widths of the Voronoi generator's walls, filaments and clusters
  (#2025). Also used, uncredited until now, by `BuddhaFamilyCalculator`'s standard-normal sampler.

<a id="van-de-weygaert-2007"></a>

- **Rien van de Weygaert.** *Voronoi Tessellations and the Cosmic Web: Spatial Patterns and Clustering
  across the Universe.* arXiv:0707.2877 (submitted 19 July 2007), <https://arxiv.org/abs/0707.2877>;
  the arXiv comment says it was accepted for the proceedings of the Fourth International Symposium on
  Voronoi Diagrams in Science and Engineering (ISVD 2007, ed. C. Gold, IEEE Computer Society); the
  proceedings pages and DOI were not checked. The HTML body names van de Weygaert (Kapteyn Institute,
  Groningen) as author; the arXiv listing hints at further co-authors that the text read did not name,
  so the author list may be incomplete. Read 2026-11-24 (arXiv HTML, sections 1-4 verbatim). Source of
  the third Cosmic Web generator (#2025, `Engine/CosmicWeb/VoronoiElement.cs`): the Voronoi clustering
  model of Sec. 4.1 (nuclei as cell centres; galaxies moving radially out from their nucleus to a wall,
  then within the wall to an edge, then along the edge to a vertex; Gaussian widths R_W, R_F, R_V).
  FF's own: the exact ray / bisector geometry of each move, one width for all three structures, the
  component weights as settings, the periodic neighbour lists. The paper's vertex correlation result
  (gamma = 1.95, r_0 ~ 0.3 lambda_c, its Eq. 1) is not used or tested by FF. Its references to the
  earlier papers are listed under *Citations awaiting verification* (Icke & van de Weygaert 1987, van
  de Weygaert & Icke 1989).

<a id="birdsall-fuss-1969"></a>

- **Charles K. Birdsall, Dieter Fuss.** *Clouds-in-clouds, clouds-in-cells physics for many-body plasma
  simulation.* Journal of Computational Physics 3 (4), 494-511, April 1969. DOI
  [10.1016/0021-9991(69)90058-8](https://doi.org/10.1016/0021-9991(69)90058-8) (authors, title, venue,
  volume, issue, pages and date from the Crossref record, checked 2026-11-24; the paper itself was not
  read, so what it adds beyond the clouds-in-cells name is not quoted). Credited for cloud-in-cell (CIC)
  assignment as particle codes use it: each particle a uniform cube one cell wide, its mass shared among
  the 8 nearest cell centres by trilinear weights. Used by the Cosmic Web volume renderer's density grid
  (#2024, `Engine/CosmicWeb/DensityGrid.cs`; FF's own: exact fixed-point weights, so the grid total is
  exactly the particle count) and, uncredited until now, by the CIC density count in the Zel'dovich
  tests (#2022, `Server.Tests/S2022ZeldovichTests.cs`). Not FF's method.

<a id="drebin-carpenter-hanrahan-1988"></a>

- **Robert A. Drebin, Loren Carpenter, Pat Hanrahan.** *Volume rendering.* ACM SIGGRAPH Computer
  Graphics 22 (4), 65-74, 1988 (SIGGRAPH '88). DOI
  [10.1145/378456.378484](https://doi.org/10.1145/378456.378484); the proceedings record is DOI
  10.1145/54852.378484 (both from Crossref, checked 2026-11-24; the paper was not read). Credited as a
  founding paper of direct volume rendering: colour emitted by, and absorbed in, a sampled volume,
  composited along each ray. The Cosmic Web volume raymarch (#2024, `Engine/CosmicWeb/VolumeRaymarch.cs`
  and its HLSL twin) uses that standard emission-absorption model; FF's choices (fixed world steps,
  extinction and emission tied to the mapped log density with separate gains, the early stop, the
  depth at half transmittance) are its own, and no detail of the paper is claimed.
  #2167: the User System Volume (`Engine/Scattering/UserSystemFateVolume.cs`) raymarches its fate grid
  with the same model and the same camera and compositing code; the clamped sampling, the colours
  premultiplied by coverage and the gradient shading are FF's choices (shading after Levoy 1988, below).
  #2253: the same raymarch as an HLSL twin for D3D11 and Vulkan
  (`Rendering.D3D/UserSystemVolumeKernelSource.cs`), term for term with the CPU one.

<a id="levoy-1988"></a>

- **Marc Levoy.** *Display of surfaces from volume data.* IEEE Computer Graphics and Applications 8 (3),
  29-37, May 1988. DOI [10.1109/38.511](https://doi.org/10.1109/38.511) (Crossref, checked 2026-12-13;
  the paper was not read). Credited for shading samples of a volume by the local gradient as a surface
  normal, so that surfaces inside the volume look lit. The User System Volume (#2167,
  `Engine/Scattering/UserSystemFateVolume.cs`) shades each sample by the gradient of its drawn-cell
  coverage with a light at the eye (ambient 0.3 plus 0.7 |n . d|); those values and the head light are
  FF's, and no detail of the paper is claimed. #2253: the GPU twin of that raymarch
  (`Rendering.D3D/UserSystemVolumeKernelSource.cs`) shades the same way.

<a id="ambjorn-jurkiewicz-loll-2005"></a>

- **J. Ambjørn, J. Jurkiewicz, R. Loll.** *The Spectral Dimension of the Universe is Scale Dependent.*
  Physical Review Letters 95 (17), 171301, 2005. DOI 10.1103/physrevlett.95.171301 (Crossref, checked
  2026-11-29); arXiv:hep-th/0505113 (titled there "Spectral Dimension of the Universe"). Only the abstract
  was read. Motivating reference for the spectral-dimension R&D entry (Theoretical-Fractal-RnD.md §2.8):
  the 4 to 2 running of the spectral dimension in causal dynamical triangulations. Design only; no FF code.

<a id="lauscher-reuter-2005"></a>

- **O. Lauscher, M. Reuter.** *Fractal Spacetime Structure in Asymptotically Safe Gravity.* arXiv:hep-th/0508202
  (26 August 2005), journal reference JHEP 0510:050 (2005), DOI 10.1088/1126-6708/2005/10/050 (from the arXiv
  record, checked 2026-11-29; Crossref not retrieved). Only the abstract was read ("the spectral dimension
  equals 2 microscopically, while it is equal to 4 on macroscopic scales"). Motivation in §2.8; design only.

<a id="horava-2009"></a>

- **Petr Hořava.** *Spectral Dimension of the Universe in Quantum Gravity at a Lifshitz Point.* Physical
  Review Letters 102 (16), 161301, 2009. DOI 10.1103/physrevlett.102.161301 (Crossref, checked 2026-11-29);
  arXiv:0902.3657. Only the abstract was read (d_s flows from 4 at large scales to 2 at short distances).
  Motivation in §2.8; design only.

<a id="carlip-2017"></a>

- **S. Carlip.** *Dimension and Dimensional Reduction in Quantum Gravity.* arXiv:1705.05417 (15 May 2017),
  related DOI 10.1088/1361-6382/aa8535 (from the arXiv record, checked 2026-11-29). The arXiv page gives no
  journal reference; the DOI prefix suggests Classical and Quantum Gravity, but the journal, volume and pages
  are NOT confirmed. Only the abstract was read. A review cited as background for §2.8; design only.

<a id="ambjorn-loll-1998"></a>

- **J. Ambjørn, R. Loll.** *Non-perturbative Lorentzian Quantum Gravity, Causality and Topology Change.*
  Nuclear Physics B 536, 407-434, 1998 (journal reference from arXiv:hep-th/9805108), DOI
  10.1016/S0550-3213(98)00692-0 (from the arXiv record, checked 2026-11-29; Crossref not retrieved). Only the
  abstract was read ("The model can be solved exactly at the discretized level"). The 1+1-dimensional model
  of the R&D entry Theoretical-Fractal-RnD.md §2.9; design only, its weights and moves to be read before any
  implementation.

<a id="alexander-orbach-1982"></a>

- **S. Alexander, R. Orbach.** *Density of states on fractals: « fractons ».* Journal de Physique Lettres
  43 (17), 625-631, 1982. DOI 10.1051/jphyslet:019820043017062500 (Crossref, checked 2026-11-29). Not read:
  the percolation spectral-dimension value FF associates with it (4/3) is unconfirmed (see *Citations
  awaiting verification*). Planned check for §2.8; design only.

<a id="rammal-toulouse-1983"></a>

- **R. Rammal, G. Toulouse.** *Random walks on fractal structures and percolation clusters.* Journal de
  Physique Lettres 44 (1), 13-22, 1983. DOI 10.1051/jphyslet:0198300440101300 (Crossref, checked 2026-11-29).
  Not read: the Sierpinski-gasket spectral dimension FF associates with it is unconfirmed (see *Citations
  awaiting verification*). Planned check for §2.8; design only.

<a id="cunha-2015"></a>

- **P. V. P. Cunha, C. A. R. Herdeiro, E. Radu, H. F. Rúnarsson.** *Shadows of Kerr black
  holes with scalar hair.* Physical Review Letters 115, 211102, 2015. <https://arxiv.org/abs/1509.00021>.
  Backwards ray tracing of hairy-black-hole shadows. Future R&D (§2.6.9).

<a id="cunha-chaotic-lensing-2016"></a>

- **P. V. P. Cunha, J. Grover, C. A. R. Herdeiro, E. Radu, H. F. Rúnarsson, A. Wittig.** *Chaotic lensing
  around boson stars and Kerr black holes with scalar hair.* 2016. <https://arxiv.org/abs/1609.01340>.
  Chaotic lensing and multiple shadows tied to several light rings. Future R&D (§2.6.9). **Journal
  reference not verified.**

<a id="bohn-2015"></a>

- **Andy Bohn, William Throwe, François Hébert, Katherine Henriksson, Darius Bunandar, et al.** *What
  does a binary black hole merger look like?* Classical and Quantum Gravity 32, 065002, 2015.
  <https://arxiv.org/abs/1410.7775>. Strong-field lensing through a time-dependent binary spacetime.
  Future R&D (§2.6.9). **Full author list not verified** (records differ; some add Mark A. Scheel and
  Nicholas W. Taylor).

<a id="universe-zoom-orbital-dynamics"></a>

### Universe zoom & orbital dynamics

Sources for the Cosmic Web II / universe-zoom epic (#2134) and the orbital-dynamics and chaos-maps epic
(#2148), designed in [Theoretical-Fractal-RnD.md](Technical/Theoretical-Fractal-RnD.md) §2.10–§2.11.
Every entry below was checked against its Crossref record on 2026-12-02 (title, authors, venue, volume,
pages, year, DOI). None of the papers' texts had been opened yet: each slice reads its sources before
implementing, and the "FF use" notes are the planned use, not a claim about the paper's content.

**Cosmic Web II (#2134)**

- <a id="blaizot-2005"></a>**Jérémy Blaizot, Yogesh Wadadekar, Bruno Guiderdoni, Stéphane T. Colombi,
  Emmanuel Bertin, François R. Bouchet.** *MoMaF: the Mock Map Facility.* MNRAS 360(1), 159–175, 2005.
  DOI [10.1111/j.1365-2966.2005.09019.x](https://doi.org/10.1111/j.1365-2966.2005.09019.x). Planned use:
  light-cone stacking of periodic boxes with random transforms (A1 #2135).
- <a id="hahn-abel-2011"></a>**Oliver Hahn, Tom Abel.** *Multi-scale initial conditions for cosmological
  simulations.* MNRAS 415(3), 2101–2121, 2011. DOI
  [10.1111/j.1365-2966.2011.18820.x](https://doi.org/10.1111/j.1365-2966.2011.18820.x). Planned use:
  nested zoom grids for large Zel'dovich fields (A2 #2136).
- <a id="davis-efstathiou-frenk-white-1985"></a>**M. Davis, G. Efstathiou, C. S. Frenk, S. D. M. White.**
  *The evolution of large-scale structure in a universe dominated by cold dark matter.* ApJ 292, 371,
  1985. DOI [10.1086/163168](https://doi.org/10.1086/163168). Planned use: friends-of-friends grouping
  (A4 #2138); that the paper describes the method is to be confirmed when it is read.
- <a id="dressler-1980"></a>**A. Dressler.** *Galaxy morphology in rich clusters - Implications for the
  formation and evolution of galaxies.* ApJ 236, 351, 1980. DOI
  [10.1086/157753](https://doi.org/10.1086/157753). Planned use: morphology–density relation (A4 #2138).
- <a id="freeman-1970"></a>**K. C. Freeman.** *On the Disks of Spiral and S0 Galaxies.* ApJ 160, 811,
  1970. DOI [10.1086/150474](https://doi.org/10.1086/150474) (an erratum is at ApJ 161, 802, DOI
  [10.1086/150583](https://doi.org/10.1086/150583)). Planned use: exponential disc profile (A4 #2138).
- <a id="lin-shu-1964"></a>**C. C. Lin, Frank H. Shu.** *On the Spiral Structure of Disk Galaxies.* ApJ
  140, 646, 1964. DOI [10.1086/147955](https://doi.org/10.1086/147955). Planned use: density-wave context
  for the procedural spiral arms (A4 #2138).
- <a id="salpeter-1955"></a>**Edwin E. Salpeter.** *The Luminosity Function and Stellar Evolution.* ApJ
  121, 161, 1955. DOI [10.1086/145971](https://doi.org/10.1086/145971). Planned use: power-law IMF
  sampling (A5 #2139).
- <a id="kroupa-2001"></a>**P. Kroupa.** *On the variation of the initial mass function.* MNRAS 322(2),
  231–246, 2001. DOI [10.1046/j.1365-8711.2001.04022.x](https://doi.org/10.1046/j.1365-8711.2001.04022.x).
  Planned use: broken power-law IMF (A5 #2139).
- <a id="plummer-1911"></a>**H. C. Plummer.** *On the Problem of Distribution in Globular Star
  Clusters.* MNRAS 71(5), 460–470, 1911. DOI
  [10.1093/mnras/71.5.460](https://doi.org/10.1093/mnras/71.5.460). Planned use: Plummer-model star
  clusters (A5 #2139).
- <a id="toomre-toomre-1972"></a>**Alar Toomre, Juri Toomre.** *Galactic Bridges and Tails.* ApJ 178,
  623, 1972. DOI [10.1086/151823](https://doi.org/10.1086/151823). Planned use: restricted N-body galaxy
  encounters (A7 #2141).
- <a id="hockney-eastwood"></a>**R. W. Hockney, J. W. Eastwood.** *Computer Simulation Using Particles.*
  CRC Press; Crossref lists a 1988 record, DOI [10.1201/9781439822050](https://doi.org/10.1201/9781439822050),
  and a 2021 record, DOI [10.1201/9780367806934](https://doi.org/10.1201/9780367806934). Earlier
  editions were not checked. Planned use: particle-mesh method (A8 #2142); also the usual reference for
  cell lists (see *Citations awaiting verification*).
- <a id="furlanetto-zaldarriaga-hernquist-2004"></a>**Steven R. Furlanetto, Matias Zaldarriaga, Lars
  Hernquist.** *The Growth of HII Regions During Reionization.* ApJ 613(1), 1–15, 2004. DOI
  [10.1086/423025](https://doi.org/10.1086/423025). Planned use: excursion-set bubbles (A9 #2143).
- <a id="mesinger-furlanetto-cen-2011"></a>**Andrei Mesinger, Steven Furlanetto, Renyue Cen.**
  *21cmFAST: a fast, seminumerical simulation of the high-redshift 21-cm signal.* MNRAS 411(2), 955–972
  (Crossref issue date 2010; volume 411 is usually cited as 2011, not checked). DOI
  [10.1111/j.1365-2966.2010.17731.x](https://doi.org/10.1111/j.1365-2966.2010.17731.x). Planned use:
  semi-numerical ionisation field (A9 #2143).
- <a id="rees-1988"></a>**Martin J. Rees.** *Tidal disruption of stars by black holes of 10⁶–10⁸ solar
  masses in nearby galaxies.* Nature 333(6173), 523–528, 1988. DOI
  [10.1038/333523a0](https://doi.org/10.1038/333523a0). Planned use: tidal radius and debris stream
  (A10 #2144).
- <a id="johnston-hernquist-bolte-1996"></a>**Kathryn V. Johnston, Lars Hernquist, Michael Bolte.**
  *Fossil Signatures of Ancient Accretion Events in the Halo.* ApJ 465, 278, 1996. DOI
  [10.1086/177418](https://doi.org/10.1086/177418). Planned use: stellar streams (A11 #2145).
- <a id="guth-weinberg-1983"></a>**Alan H. Guth, Erick J. Weinberg.** *Could the universe have recovered
  from a slow first-order phase transition?* Nuclear Physics B 212(2), 321–364, 1983. DOI
  [10.1016/0550-3213(83)90307-3](https://doi.org/10.1016/0550-3213(83)90307-3). Planned use: bubble
  nucleation and the fractal unconverted region (A12 #2146); the dimension formula is to be read from
  the paper before the slice's check uses it.
- <a id="barnes-hut-1986"></a>**Josh Barnes, Piet Hut.** *A hierarchical O(N log N) force-calculation
  algorithm.* Nature 324(6096), 446–449, 1986. DOI [10.1038/324446a0](https://doi.org/10.1038/324446a0).
  Planned use: tree N-body for star clusters (later phase of #2134, not filed).

**Orbital dynamics and chaos maps (#2148)**

- <a id="cincotta-simo-2000"></a>**P. M. Cincotta, C. Simó.** *Simple tools to study global dynamics in
  non-axisymmetric galactic potentials – I.* Astronomy and Astrophysics Supplement Series 147(2),
  205–228, 2000. DOI [10.1051/aas:2000108](https://doi.org/10.1051/aas:2000108). The paper
  MEGNO comes from. FF use (B1 #2149): the *Megno* colouring of the physics types
  (`Engine/Scattering/ChaosIndicators.cs`). Not opened (the publisher's page refused the request, 2026-12-23): the
  definition and its limits were taken from the open papers below, which restate them.
- <a id="froeschle-lega-gonczi-1997"></a>**Claude Froeschlé, Elena Lega, Robert Gonczi.** *Fast Lyapunov
  indicators. Application to asteroidal motion.* Celestial Mechanics and Dynamical Astronomy 67(1),
  41–62, 1997. DOI [10.1023/A:1008276418601](https://doi.org/10.1023/A:1008276418601). The paper the
  fast Lyapunov indicator comes from. FF use (B1 #2149): the *Fli* colouring. Not opened (subscription): the
  later form sup ln\|v\| with \|v(0)\| = 1 was taken from [Skokos 2010](#skokos-2010).
- <a id="skokos-2010"></a>**Ch. Skokos.** *The Lyapunov Characteristic Exponents and their computation.* Lecture
  Notes in Physics 790, 63–135, 2010. <https://arxiv.org/abs/0811.0882>. Read 2026-12-23: the variational
  equations and the tangent map (eqs. 8, 11), the finite-time exponent of a deviation vector (eqs. 54, 55, 62), the
  fast Lyapunov indicator, and that the values depend on the norm and the coordinates. FF use (#2149):
  `Engine/Scattering/ChaosIndicators.cs`.
- <a id="maffione-megno-2011"></a>**N. P. Maffione, C. M. Giordano, P. M. Cincotta.** *Testing a Fast Dynamical
  Indicator: The MEGNO.* <https://arxiv.org/abs/1108.5481>. (The copy read names no journal.) Section 2 read
  2026-12-23: MEGNO and its mean, the value 2 on quasi-periodic motion, the slope λ/2 of the mean on chaotic
  motion and 2n for a gap growing like tⁿ. FF use (#2149): the definition FF computes and the limits its tests check.
- <a id="hinse-christou-alvarellos-2009"></a>**Tobias C. Hinse, Apostolos A. Christou, Jose L. A. Alvarellos.**
  *Application of the MEGNO technique to the dynamics of Jovian irregular satellites.*
  <https://arxiv.org/abs/0907.4886>. (Read as the arXiv preprint; it is set in the MNRAS style.) Read 2026-12-23:
  MEGNO as two extra differential equations (eq. 5), which the paper credits to Goździewski, Bois, Maciejewski and
  Kiseleva-Eggleton (2001; not read). FF use (#2149): a second statement of the definition, and prior art for MEGNO
  maps of a launch plane.
- <a id="maffione-comparison-2011"></a>**N. P. Maffione, L. A. Darriba, P. M. Cincotta, C. M. Giordano.** *A
  comparison of different indicators of chaos based on the deviation vectors. Application to symplectic mappings.*
  <https://arxiv.org/abs/1108.2196>. (Marked on the copy as in press in Celestial Mechanics and Dynamical
  Astronomy.) Read 2026-12-23: one set of first deviation vectors for a whole sample of launches. FF use (#2149):
  every launch of a picture starts with the same vector.
- <a id="hubaux-megno-2010"></a>**Ch. Hubaux, A.-S. Libert, T. Carletti.** *On the use of the MEGNO indicator with
  the Global Symplectic Integrator.* Report naXys-06-2010, 2010. <https://arxiv.org/abs/1011.6207>. Read
  2026-12-23 (ar5iv rendering): the recursion of MEGNO for a map (eqs. 13, 17), which the paper credits to Breiter
  et al. (2005) and, for maps, Cincotta, Giordano and Simó (2003); neither was read. FF use (#2149): MEGNO of user
  system maps.
- <a id="wisdom-1983"></a>**Jack Wisdom.** *Chaotic behavior and the origin of the 3/1 Kirkwood gap.*
  Icarus 56(1), 51–74, 1983. DOI [10.1016/0019-1035(83)90127-6](https://doi.org/10.1016/0019-1035(83)90127-6).
  Planned use: Kirkwood-gap stability maps (B2 #2150).
- <a id="goldreich-tremaine-1979"></a>**P. Goldreich, S. Tremaine.** *The excitation of density waves at
  the Lindblad and corotation resonances by an external potential.* ApJ 233, 857, 1979. DOI
  [10.1086/157448](https://doi.org/10.1086/157448). Planned use: ring resonance locations (B3 #2151).
- <a id="eggleton-1983"></a>**P. P. Eggleton.** *Approximations to the radii of Roche lobes.* ApJ 268,
  368, 1983. DOI [10.1086/160960](https://doi.org/10.1086/160960). Planned use: independent check of
  the Roche-lobe surfaces (B4 #2152).
- <a id="peters-mathews-1963"></a>**P. C. Peters, J. Mathews.** *Gravitational Radiation from Point
  Masses in a Keplerian Orbit.* Physical Review 131(1), 435–440, 1963. DOI
  [10.1103/PhysRev.131.435](https://doi.org/10.1103/PhysRev.131.435). Planned use: quadrupole strain and
  chirp (B6 #2154), with [Peters 1964](#peters-1964) for the coalescence time.

<a id="solar-system-particle-fates"></a>

**Solar-system particle fates (#2286)**

Used by the spike [Solar-System-Fates-Spike.md](Technical/Solar-System-Fates-Spike.md) and its system texts in
`Docs/Technical/SolarFates/`. Records checked on Crossref or arXiv on 2026-12-27. The first group was read, wholly or
in the parts named; of the second only the record was checked.

- <a id="zotos-2015-radiation"></a>**Euaggelos E. Zotos.** *Unveiling the influence of the radiation pressure in nature
  of orbits in the photogravitational restricted three-body problem.* Astrophysics and Space Science 360 (1), 1, 2015.
  DOI [10.1007/s10509-015-2513-2](https://doi.org/10.1007/s10509-015-2513-2);
  [arXiv:1512.08676](https://arxiv.org/abs/1512.08676). Read (the later sections in summary). FF use: the potential with
  the radiation factor q = 1 - beta, the launch rule and the mass ratio 1/5 of `dust.txt`; its Table 1 of critical Jacobi
  constants is the independent check in `S2286SolarFatesTests`.
- <a id="moro-martin-2013"></a>**Amaya Moro-Martín.** *Dusty Planetary Systems.* In: Planets, Stars and Stellar Systems,
  431–487, 2013. DOI [10.1007/978-94-007-5606-9_9](https://doi.org/10.1007/978-94-007-5606-9_9);
  [arXiv:1203.0005](https://arxiv.org/abs/1203.0005). The sections on forces were read. FF use: the first-order radiation,
  Poynting–Robertson and solar-wind force (with the wind factor 0.35, for which it cites Gustafson 1994, not read), the
  orbit of a released grain and the drag time.
- <a id="burns-lamy-soter-1979"></a>**Joseph A. Burns, Philippe L. Lamy, Steven Soter.** *Radiation forces on small
  particles in the solar system.* Icarus 40 (1), 1–48, 1979. DOI
  [10.1016/0019-1035(79)90050-2](https://doi.org/10.1016/0019-1035(79)90050-2). Only the abstract was read; the origin of
  the force law, taken here through [Moro-Martín](#moro-martin-2013).
- <a id="wyatt-2006"></a>**M. C. Wyatt.** *Dust in Resonant Extrasolar Kuiper Belts: Grain Size and Wavelength
  Dependence of Disk Structure.* The Astrophysical Journal 639 (2), 1153–1165, 2006. DOI
  [10.1086/499487](https://doi.org/10.1086/499487); [arXiv:astro-ph/0511219](https://arxiv.org/abs/astro-ph/0511219).
  Read in part: grains above beta = 0.5 are blown out. Background for the resonance follow-up.
- <a id="de-almeida-junior-2021"></a>**Allan K. de Almeida Junior, Hunter Johnston, Carl Leake, Daniele Mortari.** *Fast
  2-impulse non-Keplerian orbit transfer using the Theory of Functional Connections.* The European Physical Journal Plus
  136 (2), 223, 2021. DOI [10.1140/epjp/s13360-021-01151-2](https://doi.org/10.1140/epjp/s13360-021-01151-2);
  [arXiv:2102.11837](https://arxiv.org/abs/2102.11837). The model section was read. FF use: the equation of motion of the
  bicircular Sun–Earth–Moon problem and its constants, which FF scaled to the units of `sun-earth-moon.txt`.
- <a id="fu-2026"></a>**Fu, Wu, Gong, Shi.** *Data Mining-Based Cislunar Escape-Family Analysis in The Multi-Body Models.*
  [arXiv:2601.11881](https://arxiv.org/abs/2601.11881), 2026 (preprint; first names not recorded here). FF use: the launch
  map of `sun-earth-moon.txt` (departure angle against speed ratio from a 167 km Earth orbit) and the radii of the Earth
  and the Moon. Their map shows escapes only.
- <a id="kim-2024"></a>**Kim, Kolmanovsky, Girard.** [arXiv:2407.11170](https://arxiv.org/abs/2407.11170) (title and
  first names not recorded here). Gives the bicircular equations in scaled units and the Sun's rate -0.9252, which agrees
  with FF's value.
- <a id="alessi-2010"></a>**Elisa Maria Alessi, Gerard Gómez, Josep J. Masdemont.** *A motivating exploration on lunar
  craters and low-energy dynamics in the Earth–Moon system.* Celestial Mechanics and Dynamical Astronomy 107 (1–2),
  187–207, 2010. DOI [10.1007/s10569-010-9272-8](https://doi.org/10.1007/s10569-010-9272-8);
  [arXiv:1004.1516](https://arxiv.org/abs/1004.1516). Read in part: a second set of constants, close to the ones used.
- <a id="zotos-2016-earth-moon"></a>**Euaggelos E. Zotos.** *Escape dynamics and fractal basins boundaries in the
  three-dimensional Earth-Moon system.* Astrophysics and Space Science 361 (3), 94, 2016. DOI
  [10.1007/s10509-016-2683-6](https://doi.org/10.1007/s10509-016-2683-6);
  [arXiv:1604.03403](https://arxiv.org/abs/1604.03403). Read in part. Prior art: fate basins with fractal boundaries in the
  Earth–Moon problem, without the Sun.
- <a id="zotos-2016-four-body"></a>**Euaggelos E. Zotos.** *Escape and collision dynamics in the planar equilateral
  restricted four-body problem.* International Journal of Non-Linear Mechanics 86, 66–82, 2016. DOI
  [10.1016/j.ijnonlinmec.2016.08.003](https://doi.org/10.1016/j.ijnonlinmec.2016.08.003);
  [arXiv:1608.08617](https://arxiv.org/abs/1608.08617). Read in part. Prior art: fate basins of a four-body problem; it
  names the bicircular problem and does not study it.

Record checked, text not read:

- <a id="de-assis-terra-2014"></a>**de Assis, Terra.** Celestial Mechanics and Dynamical Astronomy 120 (2), 105–130,
  2014. DOI [10.1007/s10569-014-9567-2](https://doi.org/10.1007/s10569-014-9567-2). Escape in the Earth–Moon problem, the
  work [Zotos 2016](#zotos-2016-earth-moon) extends.
- <a id="koon-2000"></a>**Wang Sang Koon, Martin W. Lo, Jerrold E. Marsden, Shane D. Ross.** Chaos 10 (2), 427–469, 2000.
  DOI [10.1063/1.166509](https://doi.org/10.1063/1.166509); and *Low Energy Transfer to the Moon*, Celestial Mechanics and
  Dynamical Astronomy 81 (1–2), 63–73, 2001. DOI [10.1023/a:1013359120468](https://doi.org/10.1023/a:1013359120468).
  Transport through the necks at L1 and L2.
- <a id="belbruno-miller-1993"></a>**Belbruno, Miller.** Journal of Guidance, Control, and Dynamics 16 (4), 770–775, 1993.
  DOI [10.2514/3.21079](https://doi.org/10.2514/3.21079). Low-energy transfer to the Moon.
- <a id="dermott-1994"></a>**Dermott, Jayaraman, Xu, Gustafson, Liou.** Nature 369, 719–723, 1994. DOI
  [10.1038/369719a0](https://doi.org/10.1038/369719a0). The Earth's resonant dust ring; for the resonance follow-up.
- <a id="weidenschilling-jackson-1993"></a>**Weidenschilling, Jackson.** Icarus 104 (2), 244–254, 1993. DOI
  [10.1006/icar.1993.1099](https://doi.org/10.1006/icar.1993.1099). Dust and resonances; for the same follow-up.
- <a id="liou-1995"></a>**Liou et al.** Icarus 116 (1), 186–201, 1995. DOI
  [10.1006/icar.1995.1120](https://doi.org/10.1006/icar.1995.1120) (Crossref lists only J. Liou as author; the others are not
  confirmed). Dust and resonances; for the same follow-up.
- <a id="dragt-1965"></a>**Dragt.** Reviews of Geophysics 3 (2), 255–298, 1965. DOI
  [10.1029/rg003i002p00255](https://doi.org/10.1029/rg003i002p00255). Charged particles in a dipole field; for a possible
  Störmer follow-up.

<a id="double-slit-fractals"></a>

<a id="ode-deep-zoom"></a>

**Deep zoom into the fate boundaries of a flow (#2133)**

Used by the spike [ODE-Deep-Zoom-Spike.md](Technical/ODE-Deep-Zoom-Spike.md) and its prototype
`Probes/OdeDeepZoom.cs`, `Probes/OdeDeepZoomProbe.cs`. Records checked on Crossref or arXiv on 2026-12-27. The first group
was read, wholly or in the parts named; of the second only the record was checked. The method starts from the escape-time
one as [mathr 2021](#mathr-deep-zoom-2021) explains it, with Pauldelbrot's glitch test; the test system is
[Hénon & Heiles 1964](#henon-heiles-1964).

- <a id="chen-2017-slim-fractals"></a>**Xiaowen Chen, Takashi Nishikawa, Adilson E. Motter.** *Slim Fractals: The Geometry
  of Doubly Transient Chaos.* Physical Review X 7 (2), 021040, 2017. DOI
  [10.1103/PhysRevX.7.021040](https://doi.org/10.1103/PhysRevX.7.021040);
  [arXiv:1705.02349](https://arxiv.org/abs/1705.02349). Sections III and IV and appendices D and F were read. FF use: the
  roulette potential S2 with its friction, launch line and published lengths (1.42e-15, 1.0e-16) as the independent check of
  the spike's numbers, and the idea of a dimension that depends on the resolution, which spike #2478 meets again with branes. Prior art: they follow basin boundaries to
  1e-27, every trajectory on its own in quadruple precision.
- <a id="motter-2013-doubly-transient"></a>**Adilson E. Motter, Márton Gruiz, György Károlyi, Tamás Tél.** *Doubly
  Transient Chaos: Generic Form of Chaos in Autonomous Dissipative Systems.* Physical Review Letters 111 (19), 194101,
  2013. DOI [10.1103/PhysRevLett.111.194101](https://doi.org/10.1103/PhysRevLett.111.194101);
  [arXiv:1310.4209](https://arxiv.org/abs/1310.4209). Read. FF use: why a system with friction and no drive has a boundary
  whose dimension falls with depth.
- <a id="hernandez-holman-2021"></a>**David M. Hernandez, Matthew J. Holman.** *enckehh: an integrator for gravitational
  dynamics with a dominant mass that achieves optimal error behaviour.* Monthly Notices of the Royal Astronomical Society
  502 (1), 556–563, 2021. DOI [10.1093/mnras/staa3945](https://doi.org/10.1093/mnras/staa3945);
  [arXiv:2010.13907](https://arxiv.org/abs/2010.13907). Equations 1–7 were read: Encke's method, the offset of a body from a
  reference orbit integrated without subtracting nearly equal numbers. Prior art for step 2 of the spike's method.
- <a id="bartram-wittig-2021"></a>**Peter Bartram, Alexander Wittig.** *Terrestrial exoplanet simulator: an error optimal
  planetary system integrator that permits close encounters.* Monthly Notices of the Royal Astronomical Society 504 (1),
  678–691, 2021. DOI [10.1093/mnras/stab896](https://doi.org/10.1093/mnras/stab896);
  [arXiv:2102.00465](https://arxiv.org/abs/2102.00465). Section 2.1 was read: Encke's method and "rectification", replacing
  the reference orbit when the offset has grown, the counterpart of rebasing.
- <a id="biscani-izzo-2021"></a>**Francesco Biscani, Dario Izzo.** *Revisiting high-order Taylor methods for astrodynamics
  and celestial mechanics.* Monthly Notices of the Royal Astronomical Society 504 (2), 2614–2628, 2021. DOI
  [10.1093/mnras/stab1032](https://doi.org/10.1093/mnras/stab1032);
  [arXiv:2105.00800](https://arxiv.org/abs/2105.00800). Section 2.2 was read: the order and step rules of
  [Jorba & Zou 2005](#jorba-zou-2005), which FF uses without the safety factor.
- <a id="altmann-portela-tel-2013"></a>**Eduardo G. Altmann, Jefferson S. E. Portela, Tamás Tél.** *Leaking chaotic
  systems.* Reviews of Modern Physics 85 (2), 869–918, 2013. DOI
  [10.1103/RevModPhys.85.869](https://doi.org/10.1103/RevModPhys.85.869);
  [arXiv:1208.0254](https://arxiv.org/abs/1208.0254). Read in part. FF use: the relation it calls the Kantz–Grassberger
  formula, dimension along the unstable direction = 1 − (escape rate) / (Lyapunov exponent on the saddle), as the check of
  the counted dimension. That the same number is the dimension of the boundary along a line of launches is FF's reading, not
  a statement found there.
- <a id="nieto-2020"></a>**Alexandre R. Nieto, Euaggelos E. Zotos, Jesús M. Seoane, Miguel A. F. Sanjuán.** *Measuring the
  transition between nonhyperbolic and hyperbolic regimes in open Hamiltonian systems.* Nonlinear Dynamics 99 (4),
  3029–3039, 2020. DOI [10.1007/s11071-019-05433-4](https://doi.org/10.1007/s11071-019-05433-4);
  [arXiv:1911.01756](https://arxiv.org/abs/1911.01756). Read for its energies. FF use: the energy above which Hénon–Heiles has no stable
  islands left (about 0.2309), so which of the spike's energies lie on which side.
- <a id="zotos-2017-henon-heiles"></a>**Euaggelos E. Zotos.** *An overview of the escape dynamics in the Hénon–Heiles
  Hamiltonian system.* Meccanica 52 (11–12), 2615–2630, 2017. DOI
  [10.1007/s11012-017-0647-8](https://doi.org/10.1007/s11012-017-0647-8);
  [arXiv:1709.04360](https://arxiv.org/abs/1709.04360). Read for its dimensions. Prior art: the boundary dimension on a line
  against energy, which goes to 1 at the escape energy; no value at E = 0.25 was found in it.

Record checked, text not read:

- <a id="jorba-zou-2005"></a>**Àngel Jorba, Maorong Zou.** *A Software Package for the Numerical Integration of ODEs by
  Means of High-Order Taylor Methods.* Experimental Mathematics 14 (1), 99–117, 2005. DOI
  [10.1080/10586458.2005.10128904](https://doi.org/10.1080/10586458.2005.10128904). Origin of the order and step rules,
  taken here through [Biscani & Izzo](#biscani-izzo-2021).
- <a id="kantz-grassberger-1985"></a>**H. Kantz, P. Grassberger.** *Repellers, semi-attractors, and long-lived chaotic
  transients.* Physica D 17 (1), 75–86, 1985. DOI
  [10.1016/0167-2789(85)90135-6](https://doi.org/10.1016/0167-2789(85)90135-6). Origin of the relation taken through
  [Altmann, Portela & Tél](#altmann-portela-tel-2013).
- <a id="lau-finn-ott-1991"></a>**Yun-Tung Lau, John M. Finn, Edward Ott.** *Fractal dimension in nonhyperbolic chaotic
  scattering.* Physical Review Letters 66 (8), 978–981, 1991. DOI
  [10.1103/PhysRevLett.66.978](https://doi.org/10.1103/PhysRevLett.66.978). [Chen et al.](#chen-2017-slim-fractals) cite it
  for a dimension that grows with depth when stable islands are present; the spike looked for that and did not see it.
- <a id="knuth-1975-backtrack"></a>**Donald E. Knuth.** *Estimating the efficiency of backtrack programs.* Mathematics of
  Computation 29 (129), 122–136, 1975. DOI
  [10.1090/S0025-5718-1975-0373371-6](https://doi.org/10.1090/S0025-5718-1975-0373371-6). The size of a tree estimated from
  random paths down it; the spike's box count is a population version.
- <a id="grassberger-2002-winners"></a>**Peter Grassberger.** *Go with the winners: a general Monte Carlo strategy.*
  Computer Physics Communications 147 (1–2), 64–70, 2002. DOI
  [10.1016/S0010-4655(02)00205-9](https://doi.org/10.1016/S0010-4655(02)00205-9). The population form of the same idea.
- <a id="gimeno-2023"></a>**Joan Gimeno, Àngel Jorba, Marc Jorba-Cuscó, Narcís Miguel, Maorong Zou.** *Numerical
  integration of high-order variational equations of ODEs.* Applied Mathematics and Computation 442, 127743, 2023. DOI
  [10.1016/j.amc.2022.127743](https://doi.org/10.1016/j.amc.2022.127743). Prior art by its title: carrying a whole
  neighbourhood along one orbit, of which the spike's matrix is the first order.

<a id="mandelbrot-lens"></a>

**The Mandelbrot set as a gravitational lens (#2131)**

Used by the spike [Mandelbrot-Lens-Spike.md](Technical/Mandelbrot-Lens-Spike.md) and its prototype `Probes/MandelbrotLens.cs`,
`Probes/MandelbrotLensProbe.cs`; slices #2410 and #2411. Records checked on 2026-12-27 where a DOI or arXiv number is given; the texts were
not read unless an entry says so. The spike also builds on
[Berteloot & Dinh 2019](#berteloot-dinh-2019) and Douady & Hubbard (the potential of M),
[Schneider, Ehlers & Falco 1992](#schneider-ehlers-falco-1992) and [Bartelmann 2010](#bartelmann-2010) (thin lenses),
[Kayser, Refsdal & Stabell 1986](#kayser-refsdal-stabell-1986) (ray shooting), [Paczyński 1986](#paczynski-1986) (the point lens it is checked
against), the [exterior distance bounds](#distance-bound-koebe), Tan Lei 1990 (self-similarity at Misiurewicz points) and Zhuoran's
rebasing and bilinear steps.

- <a id="bourassa-kantowski-1975"></a>**R. R. Bourassa, R. Kantowski.** *The theory of transparent gravitational lenses.* The
  Astrophysical Journal 195, 13, 1975. DOI [10.1086/153300](https://doi.org/10.1086/153300). The lens equation in complex numbers, as
  credited in Weisenbach 2025 (below).
- <a id="witt-1990"></a>**H. J. Witt.** Astronomy & Astrophysics 236, 311, 1990 (ADS 1990A&A...236..311W). The complex form, and critical
  curves of a star field as roots followed over an angle. Details as cited in Weisenbach 2025; **title not verified**. FF use: the
  form of the lens equation in the prototype.
- <a id="weisenbach-2025"></a>**Luke Weisenbach.** *A GPU Code for Finding Microlensing Critical Curves and Caustics.* 2025,
  [arXiv:2506.02121](https://arxiv.org/abs/2506.02121). The passages that cite Bourassa & Kantowski and Witt were read. Background for a
  later slice (critical curves as lines).
- <a id="levin-1990"></a>**G. M. Levin.** *Theory of iterations of polynomial families in the complex plane.* Journal of Soviet
  Mathematics 52 (6), 3512–3522, 1990. DOI [10.1007/BF01095412](https://doi.org/10.1007/BF01095412). Equal masses at the component
  centres tend to the harmonic measure of M. Known here through Gauthier & Vigny (below), who state it and give the proof idea. FF use: why the
  lens of 2^(n−1) stars tends to the Mandelbrot lens.
- <a id="gauthier-vigny-2016"></a>**Thomas Gauthier, Gabriel Vigny.** *Distribution of postcritically finite polynomials II: Speed of
  convergence.* [arXiv:1505.07325](https://arxiv.org/abs/1505.07325) (v3, 2 December 2016). The introduction's statement of Levin's theorem and
  the proof that follows him were read.
- <a id="jungreis-1985"></a>**Irwin Jungreis.** *The uniformization of the complement of the Mandelbrot set.* Duke Mathematical Journal 52
  (4), 935–938, 1985. DOI [10.1215/S0012-7094-85-05250-0](https://doi.org/10.1215/S0012-7094-85-05250-0). The Laurent series of the map from
  outside the unit disc to outside M.
- <a id="ewing-schober-1992"></a>**John H. Ewing, Glenn Schober.** *The area of the Mandelbrot set.* Numerische Mathematik 61 (1), 59–72, 1992. DOI
  [10.1007/BF01385497](https://doi.org/10.1007/BF01385497). The recurrence for the coefficients, written down from memory in
  `LensTruth.Laurent` and confirmed by the values on Robert Munafo's *Laurent Series* page in Mu-Ency
  (<https://mrob.com/pub/muency/laurentseries.html>, read 2026-12-27: −1/2, 1/8, −1/4, 15/128, 0, −47/1024), which credits the definitions to
  Ewing and Schober and its code to Gerald Edgar. FF use: 1000 terms as an independent check of the lens.
- <a id="ransford-1995"></a>**Thomas Ransford.** *Potential Theory in the Complex Plane.* Cambridge University Press, 1995. DOI
  [10.1017/CBO9780511623776](https://doi.org/10.1017/CBO9780511623776). Textbook for the Green function, its equilibrium measure and harmonic
  measure. Which theorem says what is not checked (see *Citations awaiting verification*).
- <a id="khavinson-neumann-2006"></a>**Dmitry Khavinson, Genevra Neumann.** *On the number of zeros of certain rational harmonic
  functions.* Proceedings of the American Mathematical Society 134 (4), 1077–1085, 2006. DOI
  [10.1090/S0002-9939-05-08058-5](https://doi.org/10.1090/S0002-9939-05-08058-5), [arXiv:math/0401188](https://arxiv.org/abs/math/0401188). At most
  5N − 5 images for a lens of N point masses.
- <a id="rhie-2003"></a>**Sun Hong Rhie.** *n-point Gravitational Lenses with 5(n-1) Images.* 2003,
  [arXiv:astro-ph/0305166](https://arxiv.org/abs/astro-ph/0305166). Lenses that reach that bound.
- <a id="beneteau-hudson-2018"></a>**Catherine Bénéteau, Nicole Hudson.** *A Survey on the Maximal Number of Solutions of Equations Related to
  Gravitational Lensing.* Trends in Mathematics, 23–38, 2018. DOI
  [10.1007/978-3-319-70154-7_2](https://doi.org/10.1007/978-3-319-70154-7_2). Named in the prior-art notes of the spike.

<a id="parabolic-beyond-quadratic"></a>

**Parabolic implosion beyond the quadratic family (#2183)**

Used by the spike [Parabolic-Beyond-Quadratic-Spike.md](Technical/Parabolic-Beyond-Quadratic-Spike.md) and its prototype
`Probes/ParabolicGate.cs`, `Probes/ParabolicGateProbe.cs`, and by the calculator planned in #930. The older entries are under
[parabolic implosion](#parabolic-implosion).

- <a id="buff-epstein-2002"></a>**Xavier Buff, Adam L. Epstein.** *A parabolic Pommerenke–Levin–Yoccoz inequality.* Fundamenta Mathematicae 172 (3),
  249–289, 2002. DOI [10.4064/fm172-3-3](https://doi.org/10.4064/fm172-3-3); preprint
  <https://www.math.univ-toulouse.fr/~buff/Preprints/ParaYoccoz/ParaYoccoz.pdf>, pages 2–3 and §2.4 read on 2026-12-27. FF use: the definition of
  the résidu itératif, (N + 1)/2 minus the formal invariant, and the normal form that makes it 1 − b/a² for w + a w² + b w³. They credit
  the term to Écalle.
- <a id="milnor-lectures-1990"></a>**John W. Milnor.** *Dynamics in one complex variable: introductory lectures.* Stony Brook IMS preprint 1990/5,
  [arXiv:math/9201272](https://arxiv.org/abs/math/9201272); §9 read on 2026-12-27. The lecture notes behind [the book](#milnor-dynamics-one-variable). FF
  use: the holomorphic index of a fixed point and Theorem 9.2, all indices of a rational map add up to 1. The probe gets β from the
  other fixed points this way.
- <a id="lanford-yampolsky"></a>**Oscar E. Lanford III, Michael Yampolsky.** *The fixed point of the parabolic renormalization operator.*
  [arXiv:1108.2801](https://arxiv.org/abs/1108.2801), 2011; Proposition 2.14, Theorem 2.15 and §5.2 read on 2026-12-27. Published as *Fixed Point of
  the Parabolic Renormalization Operator*, SpringerBriefs in Mathematics, 2014, DOI
  [10.1007/978-3-319-11707-2](https://doi.org/10.1007/978-3-319-11707-2) (Crossref record). FF use: the formal Fatou coordinate solved term by term, and
  the numerical scheme that starts the series at a fixed radius. This replaces the long orbits of `LavaursEngine`.
- <a id="dudko-sauzin-2014"></a>**Artem Dudko, David Sauzin.** *The resurgent character of the Fatou coordinates of a simple parabolic germ.* Comptes Rendus
  Mathématique 352 (3), 255–261, 2014. DOI [10.1016/j.crma.2013.12.005](https://doi.org/10.1016/j.crma.2013.12.005);
  [arXiv:1307.8093](https://arxiv.org/abs/1307.8093). Only the abstract was read. Why the same divergent series serves both petals.
- <a id="oeis-a340844"></a>**Jon E. Schoenfield.** OEIS [A340844](https://oeis.org/A340844), January 2021, with
  [A340845](https://oeis.org/A340845) (denominators), [A340825](https://oeis.org/A340825) and [A340875](https://oeis.org/A340875) (the constant). Entry A340844
  read on 2026-12-27; the authors of the other three were not looked up. FF use: the first 16 coefficients of the series for w + w² and the value −1.32912232216454… of
  the repelling coordinate at w = 1, as independent checks.
- <a id="shishikura-2000"></a>**Mitsuhiro Shishikura.** *Bifurcation of parabolic fixed points.* In Tan Lei (ed.), *The Mandelbrot Set, Theme and Variations*,
  London Mathematical Society Lecture Note Series 274, 325–364, Cambridge University Press, 2000. DOI
  [10.1017/CBO9780511569159.018](https://doi.org/10.1017/CBO9780511569159.018). Pages and DOI from Crossref; the series number is from memory. Not read. The standard account of the passage
  through the gate in terms of the multipliers.
- <a id="mcmullen-2000"></a>**Curtis T. McMullen.** *The Mandelbrot set is universal.* Same volume, 1–18. DOI
  [10.1017/CBO9780511569159.003](https://doi.org/10.1017/CBO9780511569159.003). Record from Crossref, not read. Named in the issue as background: Multibrot sets are the
  general case.
- <a id="oudkerk-1999"></a>**Richard Oudkerk.** *The parabolic implosion for f₀(z) = z + z^(ν+1) + O(z^(ν+2)).* PhD thesis, University of Warwick, 1999.
  <https://wrap.warwick.ac.uk/56137>. Only a summary of the abstract was seen. Several petals; to be read before bulb roots p/q are tried.

<a id="spectral-buddhabrot"></a>

**Buddhabrot with a phase per visit (#2132)**

Used by the spike [Spectral-Buddhabrot-Spike.md](Technical/Spectral-Buddhabrot-Spike.md) and its prototype `Probes/SpectralBuddhabrot.cs`,
`Probes/SpectralBuddhabrotGpu.cs`, `Probes/SpectralBuddhabrotProbe.cs`; slice #2413. It builds on [Melinda Green's Buddhabrot](#green-buddhabrot). A
forum post with a related proposal is listed under *Citations awaiting verification*.

- <a id="levnajic-mezic-2015"></a>**Zoran Levnajić, Igor Mezić.** *Ergodic theory and visualization. II. Fourier mesochronic plots visualize
  (quasi)periodic sets.* Chaos 25 (5), 053105, 2015. DOI [10.1063/1.4919767](https://doi.org/10.1063/1.4919767);
  [arXiv:0808.2182](https://arxiv.org/abs/0808.2182) (2008, with *Harmonic mesochronic plots* in the title), of which the definition and the
  convergence section were read on 2026-12-27. Journal record from Crossref. FF use: the harmonic time average, the mean of
  exp(2πikω) f along an orbit, which vanishes where the orbit does not have that frequency. They draw it over the starting point of
  measure-preserving maps; the spike collects the same sum where the orbits of z² + c go.
- <a id="levnajic-mezic-2010"></a>**Zoran Levnajić, Igor Mezić.** *Ergodic theory and visualization. I. Mesochronic plots for visualization of
  ergodic partition and invariant sets.* Chaos 20 (3), 033114, 2010. DOI [10.1063/1.3458896](https://doi.org/10.1063/1.3458896);
  [arXiv:0805.4221](https://arxiv.org/abs/0805.4221). First part of the same work; only the record was checked.
- <a id="vinck-2010"></a>**Martin Vinck, Marijn van Wingerden, Thilo Womelsdorf, Pascal Fries, Cyriel M. A. Pennartz.** *The pairwise phase
  consistency: A bias-free measure of rhythmic neuronal synchronization.* NeuroImage 51 (1), 112–122, 2010. DOI
  [10.1016/j.neuroimage.2010.01.073](https://doi.org/10.1016/j.neuroimage.2010.01.073). Record from Crossref; known from its abstract, the
  text was not read. FF use: the squared length of a sum of N unit phases is too large by N on average, and pairs of different visits give the
  unbiased measure ("coherence squared" in the report).

<a id="early-universe"></a>

**Early universe: inflation, preheating, primordial field (#2190)**

Used by the spike [Early-Universe-Spike.md](Technical/Early-Universe-Spike.md), its prototype `Probes/EarlyUniverse.cs`,
`Probes/EarlyUniverseProbe.cs`, `Probes/EarlyUniverseProbe.Images.cs` and the texts in `Docs/Technical/EarlyUniverse/`; slice #2416. Journal
records are from Crossref; where an arXiv number is given, that version was read on 2026-12-27 unless the entry says otherwise. No figure, text or data file
of these papers is in the repository.

*Data*

- <a id="planck-2018-x"></a>**Planck Collaboration.** *Planck 2018 results. X. Constraints on inflation.* Astronomy & Astrophysics 641, A10, 2020. DOI
  [10.1051/0004-6361/201833887](https://doi.org/10.1051/0004-6361/201833887). FF use: n_s (Eq. 13), A_s (Table 2), the energy scale (Eq. 32), the
  large-N limits of R² inflation (Eq. 48), the T-model potential (Table 5).
- <a id="planck-2018-vi"></a>**Planck Collaboration.** *Planck 2018 results. VI. Cosmological parameters.* Astronomy & Astrophysics 641, A6, 2020. DOI
  [10.1051/0004-6361/201833910](https://doi.org/10.1051/0004-6361/201833910). The abstract was read; the values of Table 2 (ω_b, ω_c, H₀, σ₈) come from a
  summary of the page. FF use: the cosmology of the matter spectrum, and σ₈ as its check.
- <a id="bicep-keck-2021"></a>**BICEP/Keck Collaboration.** *Improved Constraints on Primordial Gravitational Waves using Planck, WMAP, and BICEP/Keck
  Observations through the 2018 Observing Season.* Physical Review Letters 127, 151301, 2021. DOI
  [10.1103/PhysRevLett.127.151301](https://doi.org/10.1103/PhysRevLett.127.151301); arXiv:2110.00483. FF use: r < 0.036.
- <a id="act-dr6-2025"></a>**Thibaut Louis et al. (Atacama Cosmology Telescope).** *The Atacama Cosmology Telescope: DR6 Power Spectra, Likelihoods and ΛCDM
  Parameters.* arXiv:2503.14452, 2025. FF use: n_s with lensing and DESI, quoted in the report.
- <a id="balkenhol-2025"></a>**L. Balkenhol et al.** *Inflation at the End of 2025: Constraints on r and n_s Using the Latest CMB and BAO Data.*
  arXiv:2512.10613 (Open Journal of Astrophysics 9, 2026, by the arXiv record). FF use: the two data boxes of the n_s–r plane. Their plotting data
  (<https://github.com/Lbalkenhol/r_ns_2025>) are not used; the licence was not checked.
- <a id="de-salas-2015"></a>**P. F. de Salas, M. Lattanzi, G. Mangano, G. Miele, S. Pastor, O. Pisanti.** *Bounds on very low reheating scenarios after
  Planck.* Physical Review D 92, 123534, 2015. DOI [10.1103/PhysRevD.92.123534](https://doi.org/10.1103/PhysRevD.92.123534); arXiv:1511.00672. FF
  use: the lower limit on the reheating temperature.
- <a id="bezerra-sobrinho-medeiros-2025"></a>**J. Bezerra-Sobrinho, L. G. Medeiros.** *Starobinsky Inflation and the Latest CMB Data: A Subtle Tension?*
  arXiv:2511.06640 (European Physical Journal C 86, 416, 2026, by the arXiv record), and <a id="del-grosso-2026"></a>**L. Del Grosso, A. Urbano, M.
  Ziccolella.** *Reconciling Starobinsky inflation with ACT data.* Physical Review D 114, 083522, 2026. DOI
  [10.1103/1znv-zjgd](https://doi.org/10.1103/1znv-zjgd). Context named in the issue; only the records were checked.

*Inflation models*

- <a id="starobinsky-1980"></a>**A. A. Starobinsky.** *A new type of isotropic cosmological models without singularity.* Physics Letters B 91, 99–102, 1980.
  DOI [10.1016/0370-2693(80)90670-X](https://doi.org/10.1016/0370-2693%2880%2990670-X). Record only; the potential is taken from Planck 2018 X. FF use: the R² model.
- <a id="liddle-parsons-barrow-1994"></a>**Andrew R. Liddle, Paul Parsons, John D. Barrow.** *Formalizing the slow-roll approximation in inflation.*
  Physical Review D 50, 7222–7232, 1994. DOI [10.1103/PhysRevD.50.7222](https://doi.org/10.1103/PhysRevD.50.7222); arXiv:astro-ph/9408015. FF use:
  slow-roll parameters, n_s and r.
- <a id="kallosh-linde-roest-2013"></a>**Renata Kallosh, Andrei Linde, Diederik Roest.** *Superconformal inflationary α-attractors.* Journal of High Energy
  Physics 11 (2013) 198. DOI [10.1007/JHEP11(2013)198](https://doi.org/10.1007/JHEP11%282013%29198); arXiv:1311.0472. FF use: the α lines of the plane.
- <a id="linde-1994-hybrid"></a>**Andrei Linde.** *Hybrid inflation.* Physical Review D 49, 748–754, 1994. DOI
  [10.1103/PhysRevD.49.748](https://doi.org/10.1103/PhysRevD.49.748). Record only; the potential is taken from Clesse, Ringeval & Rocher.

*Fractal and chaotic starts*

- <a id="cornish-levin-1996"></a>**Neil J. Cornish, Janna J. Levin.** *Chaos, fractals, and inflation.* Physical Review D 53, 3022–3032, 1996. DOI
  [10.1103/PhysRevD.53.3022](https://doi.org/10.1103/PhysRevD.53.3022); arXiv:astro-ph/9510010 (the copy has no figures). FF use: the closed universe with
  two coupled fields, its equations and its three neighbouring starts.
- <a id="clesse-ringeval-rocher-2009"></a>**Sébastien Clesse, Christophe Ringeval, Jonathan Rocher.** *Fractal initial conditions and natural parameter values
  in hybrid inflation.* Physical Review D 80, 123534, 2009. DOI [10.1103/PhysRevD.80.123534](https://doi.org/10.1103/PhysRevD.80.123534);
  arXiv:0909.0402. FF use: hybrid inflation starts, parameters, the dimension 1.20, and the figure FF's picture was compared with.
- <a id="clesse-rocher-2009"></a>**Sébastien Clesse, Jonathan Rocher.** *Avoiding the blue spectrum and the fine-tuning of initial conditions in hybrid
  inflation.* Physical Review D 79, 103507, 2009. DOI [10.1103/PhysRevD.79.103507](https://doi.org/10.1103/PhysRevD.79.103507); arXiv:0809.4355
  (abstract read). The earlier paper on the same starts.
- <a id="motter-2013"></a>**Adilson E. Motter, Márton Gruiz, György Károlyi, Tamás Tél.** *Doubly Transient Chaos: Generic Form of Chaos in Autonomous
  Dissipative Systems.* Physical Review Letters 111, 194101, 2013. DOI [10.1103/PhysRevLett.111.194101](https://doi.org/10.1103/PhysRevLett.111.194101);
  arXiv:1310.4209. FF use: why the borders of a system that only loses energy look fractal and turn smooth at small scales.
- <a id="easther-maeda-1999"></a>**Richard Easther, Kei-ichi Maeda.** *Chaotic dynamics and two-field inflation.* Classical and Quantum Gravity 16,
  1637–1652, 1999. DOI [10.1088/0264-9381/16/5/313](https://doi.org/10.1088/0264-9381/16/5/313); arXiv:gr-qc/9711035 (abstract and introduction read). Prior
  art, named in the report.
- <a id="jin-tsujikawa-2006"></a>**Yoshida Jin, Shinji Tsujikawa.** *Chaotic dynamics in preheating after inflation.* Classical and Quantum Gravity 23,
  353–371, 2006. DOI [10.1088/0264-9381/23/2/006](https://doi.org/10.1088/0264-9381/23/2/006); arXiv:hep-ph/0411164 (abstract and introduction read). Prior
  art, named in the report.
- <a id="ramos-2001"></a>**Rudnei O. Ramos.** *Fine-tuning solution for hybrid inflation in dissipative chaotic dynamics.* Physical Review D 64, 123510,
  2001. DOI [10.1103/PhysRevD.64.123510](https://doi.org/10.1103/PhysRevD.64.123510). Prior art; only the record was checked.

*Preheating*

- <a id="kofman-linde-starobinsky-1994"></a>**Lev Kofman, Andrei Linde, Alexei A. Starobinsky.** *Reheating after Inflation.* Physical Review Letters 73,
  3195–3198, 1994. DOI [10.1103/PhysRevLett.73.3195](https://doi.org/10.1103/PhysRevLett.73.3195). Record only.
- <a id="kofman-linde-starobinsky-1997"></a>**Lev Kofman, Andrei Linde, Alexei A. Starobinsky.** *Towards the theory of reheating after inflation.* Physical Review
  D 56, 3258–3295, 1997. DOI [10.1103/PhysRevD.56.3258](https://doi.org/10.1103/PhysRevD.56.3258); arXiv:hep-ph/9704452. FF use: Mathieu's equation for
  preheating, the equations with expansion (37–40) and the table of eleven couplings in Sec. VI.
- <a id="greene-1997"></a>**Patrick B. Greene, Lev Kofman, Andrei Linde, Alexei A. Starobinsky.** *Structure of resonance in preheating after inflation.*
  Physical Review D 56, 6175–6192, 1997. DOI [10.1103/PhysRevD.56.6175](https://doi.org/10.1103/PhysRevD.56.6175); arXiv:hep-ph/9705347. FF use: Lamé's
  equation for the quartic model, 18 printed growth rates, the closed form (34–35), the bands and the bound.
- <a id="bond-2009"></a>**J. Richard Bond, Andrei V. Frolov, Zhiqi Huang, Lev Kofman.** *Non-Gaussian Curvature Spikes from Chaotic Billiards in Inflation
  Preheating.* Physical Review Letters 103, 071301, 2009. DOI [10.1103/PhysRevLett.103.071301](https://doi.org/10.1103/PhysRevLett.103.071301);
  arXiv:0903.3407. FF use: the preheating billiard and its repetition in the logarithm of the starting value.
- <a id="dlmf-mathieu"></a>**NIST Digital Library of Mathematical Functions**, chapter 28 (Mathieu Functions and Hill's Equation), release 1.2.9:
  <https://dlmf.nist.gov/28>. FF use: equation 28.2.1, edges and symmetries 28.2.21–28.2.22, recurrences 28.4.5–28.4.8, series 28.6.1 and widths 28.6.15.
- <a id="latticeeasy"></a>**Gary Felder, Igor Tkachev.** *LATTICEEASY: A program for lattice simulations of scalar fields in an expanding universe.* Computer Physics
  Communications 178, 929–932, 2008. DOI [10.1016/j.cpc.2008.02.009](https://doi.org/10.1016/j.cpc.2008.02.009); arXiv:hep-ph/0011159. Prior art for
  lattice preheating: a leapfrog scheme on a grid. No code of it was used.
- <a id="cosmolattice"></a>**Daniel G. Figueroa, Adrien Florio, Francisco Torrenti, Wessel Valkenburg.** *CosmoLattice: A modern code for lattice simulations of scalar
  and gauge field dynamics in an expanding universe.* Computer Physics Communications 283, 108586, 2023. DOI
  [10.1016/j.cpc.2022.108586](https://doi.org/10.1016/j.cpc.2022.108586); arXiv:2102.01031. Prior art; only the record was checked, no code of it was used.

*Matter spectrum*

- <a id="eisenstein-hu-1998"></a>**Daniel J. Eisenstein, Wayne Hu.** *Baryonic Features in the Matter Transfer Function.* The Astrophysical Journal 496, 605–614,
  1998. DOI [10.1086/305424](https://doi.org/10.1086/305424); arXiv:astro-ph/9709112. FF use: the transfer function, full and short form.
- <a id="heath-1977"></a>**D. J. Heath.** *The growth of density perturbations in zero pressure Friedmann-Lemaître universes.* Monthly Notices of the Royal
  Astronomical Society 179, 351–358, 1977. DOI [10.1093/mnras/179.3.351](https://doi.org/10.1093/mnras/179.3.351). Record only. FF use: the
  growth integral of matter with a cosmological constant.

*Methods; for these four the records were checked and the texts not read*

- <a id="sasaki-1986"></a>**M. Sasaki.** *Large Scale Quantum Fluctuations in the Inflationary Universe.* Progress of Theoretical Physics 76, 1036–1046, 1986. DOI
  [10.1143/PTP.76.1036](https://doi.org/10.1143/PTP.76.1036). FF use: the wave equation of the scalar ripple, usually named after V. F. Mukhanov and
  Sasaki (Mukhanov's own paper has no record we could check, so it is not listed).
- <a id="lucchin-matarrese-1985"></a>**F. Lucchin, S. Matarrese.** *Power-law inflation.* Physical Review D 32, 1316–1322, 1985. DOI
  [10.1103/PhysRevD.32.1316](https://doi.org/10.1103/PhysRevD.32.1316). FF use: the exponential potential, whose spectra are known exactly, as a
  check.
- <a id="stewart-lyth-1993"></a>**Ewan D. Stewart, David H. Lyth.** *A more accurate analytic calculation of the spectrum of cosmological perturbations produced
  during inflation.* Physics Letters B 302, 171–175, 1993. DOI [10.1016/0370-2693(93)90379-V](https://doi.org/10.1016/0370-2693%2893%2990379-V). FF
  use: the same exact case.
- <a id="blanes-2009"></a>**S. Blanes, F. Casas, J. A. Oteo, J. Ros.** *The Magnus expansion and some of its applications.* Physics Reports 470, 151–238,
  2009. DOI [10.1016/j.physrep.2008.11.001](https://doi.org/10.1016/j.physrep.2008.11.001). FF use: the fourth-order Magnus step for waves in a
  changing background.

<a id="engraving"></a>

**Engraving on the field lines (#2381)**

Used by the spike [Engraving-Spike.md](Technical/Engraving-Spike.md) and its prototype `Probes/Engraving.cs`, `Probes/EngravingProbe.cs`. Journal records are from Crossref, checked 2026-12-28. No figure or text of these
works is in the repository.

- <a id="praun-hoppe-webb-finkelstein-2001"></a>**Emil Praun, Hugues Hoppe, Matthew Webb, Adam Finkelstein.** *Real-time hatching.* SIGGRAPH 2001, 581–586. DOI
  [10.1145/383259.383328](https://doi.org/10.1145/383259.383328). Read: the sections on nesting and blending. FF use: strokes nested from level to level, of the same width on screen, with new ones filling the gaps.
- <a id="klein-2000"></a>**Allison W. Klein, Wilmot Li, Michael M. Kazhdan, Wagner T. Corrêa, Adam Finkelstein, Thomas A. Funkhouser.** *Non-photorealistic virtual environments.* SIGGRAPH 2000, 527–534. DOI
  [10.1145/344779.345075](https://doi.org/10.1145/344779.345075). **Record only, not read**. The "art maps" that Praun et al. build on.
- <a id="benard-2010"></a>**Pierre Bénard, Forrester Cole, Aleksey Golovinskiy, Adam Finkelstein.** *Self-similar texture for coherent line stylization.* NPAR 2010, 91–97. DOI
  [10.1145/1809939.1809950](https://doi.org/10.1145/1809939.1809950). Search extract only. Prior art: a line texture that looks the same at every zoom.
- <a id="ostromoukhov-1999"></a>**Victor Ostromoukhov.** *Digital facial engraving.* SIGGRAPH 1999, 417–424. DOI [10.1145/311535.311604](https://doi.org/10.1145/311535.311604). Read: the abstract page,
  <https://lspwww.epfl.ch/publications/microstructureimaging/dfe.html>. Prior art for the copperplate look: layers of engraved lines merged with masks.
- <a id="philip-1992"></a>**Kenelm W. Philip.** *Field lines in the Mandelbrot set.* Computers & Graphics 16 (4), 443–447, 1992. DOI [10.1016/0097-8493(92)90034-S](https://doi.org/10.1016/0097-8493%2892%2990034-S); reprinted in
  *Chaos and Fractals*, 1998, 291–295, DOI [10.1016/B978-044450002-1/50049-7](https://doi.org/10.1016/B978-044450002-1/50049-7). **Not read**; known through Munafo's page below. The closest prior art: field lines with the doubling made up for, in black and white.
- <a id="munafo-fieldlines"></a>**Robert P. Munafo.** *Field Lines*, in Mu-Ency, the encyclopedia of the Mandelbrot set, 2023, <https://mrob.com/pub/muency/fieldlines.html>. Page read. FF use: the account of Philip 1992.
- <a id="field-lines-of-m"></a>***Fractals: Field Lines of M***, <https://user.xmission.com/~legalize/fractals/field-lines.html>. Page read; it prints no author or date (our research notes name R. Thomson). A picture from a PAR file by Jay Hill with
  Fractint's external angles, after Peitgen et al., *The Beauty of Fractals*. Prior art for field-line pictures.
- <a id="makin-mmf3-fieldlines"></a>**David Makin**, with fixes credited to **Chris Hayton.** *MMF3-FieldLines*, an Ultra Fractal colouring, read on Wikibooks, *Fractals/ultrafractal*, <https://en.wikibooks.org/wiki/Fractals/ultrafractal>. Prior art: an
  index of the field line from the stored orbit; no even spacing or hatching.
- <a id="everest-patents"></a>**Michael T. Everest.** *Exploitation of topological categorization of chaotic and fractal functions, including field line calculations.* US patents
  [8,402,076](https://patents.google.com/patent/US8402076B2/en), [8,407,272](https://patents.google.com/patent/US8407272B2/en) and [8,484,264](https://patents.google.com/patent/US8484264B2/en), 2013; parent 7,805,481 (claims not read).
  Known from summaries of the Google Patents pages, not word by word. FF uses nothing from them; listed as prior art, and see the note in the report.

<a id="potts-magnet"></a>

**Magnets on hierarchical lattices (#2378)**

Used by the spike [Potts-Magnet-Spike.md](Technical/Potts-Magnet-Spike.md) and its prototype `Probes/PottsMagnet.cs`, `Probes/PottsMagnetProbe.cs`, `Probes/PottsMagnetProbe.Images.cs`; slices #2452 and #2453.
They are the origin of the Magnet maps; FF itself took the maps from Pickover's book, which stays credited above. Journal records are from Crossref (checked 2026-12-28 unless the entry says otherwise). No figure or text
of these papers is in the repository, except ten printed numbers of Chang, Roeder & Shrock that the probe compares with.

- <a id="derrida-deseze-itzykson-1983"></a>**B. Derrida, L. De Seze, C. Itzykson.** *Fractal structure of zeros in hierarchical models.* Journal of Statistical Physics 33 (3), 559–569, 1983. DOI
  [10.1007/BF01018834](https://doi.org/10.1007/BF01018834). Read: the abstract only; the full text was not available. FF use: the zeros of the partition function in the complex temperature plane are the Julia set of the map.
- <a id="derrida-itzykson-luck-1984"></a>**B. Derrida, C. Itzykson, J. M. Luck.** *Oscillatory critical amplitudes in hierarchical models.* Communications in Mathematical Physics 94, 115–132, 1984. DOI
  [10.1007/BF01212352](https://doi.org/10.1007/BF01212352). **Record only, not read.** Named as prior art for the repeating slopes of the rate curve.
- <a id="peitgen-richter-1985"></a>**H.-O. Peitgen, P. H. Richter.** *The Mandelbrot set in a model for phase transitions*, in Arbeitstagung Bonn 1984, Lecture Notes in Mathematics, Springer, 1985. DOI
  [10.1007/BFb0084581](https://doi.org/10.1007/BFb0084581). Read as a scan; Crossref has the volume, not the chapter title. FF use: the q plane of the map, starting from z = 0.
- <a id="chang-roeder-shrock-2020"></a>**Shu-Chiuan Chang, Roland K. W. Roeder, Robert Shrock.** *q-Plane Zeros of the Potts Partition Function on Diamond Hierarchical Graphs.* Journal of Mathematical Physics 61, 073301, 2020.
  arXiv [1911.04012](https://arxiv.org/abs/1911.04012). Read: section 6 with Table 2, eqs. (41) to (46). FF use: the ten crossings of the real axis, 32/27 and 0, and the entropy ln(3)/2, as checks.
- <a id="chio-roeder-2021"></a>**Ivan Chio, Roland Roeder.** *Chromatic Zeros On Hierarchical Lattices and Equidistribution on Parameter Space.* arXiv [1904.02195](https://arxiv.org/abs/1904.02195), 2019, last version 2021.
  Read: the abstract. FF use: the boundary in the q plane as the limit of the chromatic zeros, of dimension two.
- <a id="bhattacharjee-2024"></a>**Somendra M. Bhattacharjee.** *Complex dynamics approach to dynamical quantum phase transitions: the Potts model.* Physical Review B 109, 035130, 2024. arXiv
  [2308.14827](https://arxiv.org/abs/2308.14827), version 3. Read in full. FF use: the free energy as a sum along the orbit, the ordering point 4 with slope 16/9 at q = 3, quantum time as the unit circle and its transition at 2π/3.
- <a id="kaur-bhattacharjee-2026"></a>**Manmeet Kaur, Somendra M. Bhattacharjee.** *Julia Set in Quantum Evolution: The case of Dynamical Quantum Phase Transitions.* Physical Review B 113, 024115, 2026. arXiv
  [2509.14923](https://arxiv.org/abs/2509.14923). Skimmed: mostly one-dimensional chains, where the Julia set is a smooth curve. FF use: background.
- <a id="saupe-1987"></a>**Dietmar Saupe.** *Efficient computation of Julia sets and their fractal dimension.* Physica D 28 (3), 358–370, 1987. DOI
  [10.1016/0167-2789(87)90024-8](https://doi.org/10.1016/0167-2789%2887%2990024-8). **Not read**; Bhattacharjee 2024 quotes a dimension of about 1.53 for the q = 3 Julia set from it. FF does not use the number.
- <a id="iterated-dynamics-magnet"></a>**Iterated Dynamics** (successor of Fractint), documentation of the types `magnet1m`, `magnet1j`, `magnet2m` and `magnet2j`, <https://legalizeadulthood.github.io/iterated-dynamics/>, read
  2026-12-28. It thanks Kevin Allen for the documentation of the magnet types and points to Peitgen and Richter's *The Beauty of Fractals*. FF use: prior art for both maps and their Julia sets.

<a id="eow-branes"></a>

**End-of-the-world branes as reflection groups (#2191)**

Used by the spike [EOW-Branes-Spike.md](Technical/EOW-Branes-Spike.md), its prototype `Probes/EowBranes.cs`, `Probes/EowBranesProbe.cs`,
`Probes/EowBranesProbe.Images.cs`, `Probes/EowBranesProbe.Mirrors.cs` and the texts in `Docs/Technical/EowBranes/`; slice #2419. Journal records are from Crossref; where an arXiv number is
given, that version was read on 2026-12-27 unless the entry says otherwise. No figure, text or data file of these papers is in the repository, except McMullen's
119 table values, which the probe compares with. The model is a theoretical construct without observational data.

*Branes and boundaries*

- <a id="takayanagi-2011"></a>**Tadashi Takayanagi.** *Holographic Dual of a Boundary Conformal Field Theory.* Physical Review Letters 107, 101602, 2011. DOI
  [10.1103/PhysRevLett.107.101602](https://doi.org/10.1103/PhysRevLett.107.101602); arXiv:1105.5165. FF use: the model, a space that ends on a brane with
  K_ab = (K − T) h_ab.
- <a id="fujita-takayanagi-tonni-2011"></a>**Mitsutoshi Fujita, Tadashi Takayanagi, Erik Tonni.** *Aspects of AdS/BCFT.* Journal of High Energy Physics
  2011(11), 43. DOI [10.1007/JHEP11(2011)043](https://doi.org/10.1007/JHEP11%282011%29043); arXiv:1108.5152. FF use: the brane over a disc for any tension (3.6), and the
  transition for two boundaries (4.20), which the probe reproduces.
- <a id="lap-2024"></a>**Joseph Dominicus Lap, Berndt Müller, Andreas Schäfer, Clemens Seidl.** *Holography for BCFTs with multiple boundaries: multi-splitting quenches.*
  Journal of High Energy Physics 2025(8), 67. DOI [10.1007/JHEP08(2025)067](https://doi.org/10.1007/JHEP08%282025%29067); arXiv:2412.01808. And
  *Two Splits, Three Ways: Advances in Double Splitting Quenches.* Journal of High Energy Physics 2024(5), 205. DOI
  [10.1007/JHEP05(2024)205](https://doi.org/10.1007/JHEP05%282024%29205); arXiv:2403.02165. FF use: the Schottky group of a surface with several boundaries (A.1), the prime function (2.1) and the
  map to slits (2.2), checked by the probe.
- <a id="wang-wang-wei-2025"></a>**Diandian Wang, Zhencheng Wang, Zixia Wei.** *Wormholes with ends of the world.* Journal of High Energy Physics 2025(9), 166. DOI
  [10.1007/JHEP09(2025)166](https://doi.org/10.1007/JHEP09%282025%29166); arXiv:2504.12278. Read in part, through a summary of the page. FF use: a tensionless brane is
  the mirror of the doubled space, and tension adds a term that only counts the brane's Euler number.
- <a id="muntz-padilla-saffin-2025"></a>**Benjamin Muntz, Antonio Padilla, Paul M. Saffin.** *Do we live on the End of the World?* Journal of High Energy Physics
  2025(5), 6. DOI [10.1007/JHEP05(2025)006](https://doi.org/10.1007/JHEP05%282025%29006); arXiv:2411.05912. Context named in the issue (our universe as such a brane, speculative);
  record only.
- <a id="miyaji-murdia-2022"></a>**Masamichi Miyaji, Chitraang Murdia.** *Holographic BCFT with a Defect on the End-of-the-World Brane.* Journal of High Energy Physics
  2022(11), 123. DOI [10.1007/JHEP11(2022)123](https://doi.org/10.1007/JHEP11%282022%29123); arXiv:2208.13783. Context; record only.
- <a id="angius-2024"></a>**Roberta Angius, Andriana Makridou, Angel M. Uranga.** *Intersecting end of the world branes.* Journal of High Energy Physics 2024(3), 110. DOI
  [10.1007/JHEP03(2024)110](https://doi.org/10.1007/JHEP03%282024%29110), and **W. Harvey, K. Jensen, T. Uzu.** *Smeared end-of-the-world branes.*
  arXiv:2311.13643. Context named in the issue; records only.
- <a id="witten-1982"></a>**Edward Witten.** *Instability of the Kaluza-Klein vacuum.* Nuclear Physics B 195, 481–492, 1982. DOI
  [10.1016/0550-3213(82)90007-4](https://doi.org/10.1016/0550-3213%2882%2990007-4). Context named in the issue, for #2146; record only.

*Limit sets in gravity*

- <a id="dong-2018"></a>**Xi Dong, Shaun Maguire, Alexander Maloney, Henry Maxfield.** *Phase transitions in 3D gravity and fractal dimension.* Journal of High Energy
  Physics 2018(5), 80. DOI [10.1007/JHEP05(2018)080](https://doi.org/10.1007/JHEP05%282018%29080); arXiv:1802.07275. **The prior art for this idea**: for closed surfaces the
  dimension of the limit set is the critical weight of a scalar field, with pictures of limit sets and a map of the dimension. FF use: the meaning of δ, the sum over
  images (4.8), the family yⁿ = z(z − 1)/(z − x) with its differential equation (2.7), and 0.189124003 as a check.
- <a id="faulkner-2013"></a>**T. Faulkner.** *The Entanglement Renyi Entropies of Disjoint Intervals in AdS/CFT.* arXiv:1303.7221, 2013. Not read; used through Dong et al.,
  who cite it for the derivative of the action being the accessory parameter. FF use: the action difference between separate and joined branes.
- <a id="krasnov-2000"></a>**K. Krasnov.** *Holography and Riemann Surfaces.* Advances in Theoretical and Mathematical Physics 4, 929–979, 2000; arXiv:hep-th/0005106.
  Handlebody geometries of three-dimensional gravity. Context; record only.

*Mirror balls and the Wada property (section 7 of the report, `Probes/EowBranesProbe.Mirrors.cs`)*

Journal records from Crossref, 2026-12-29. The mirror balls themselves: [Sweet, Ott & Yorke 1999](#sweet-ott-yorke-1999).

- <a id="rossetto-2023"></a>**Pedro Henrique Barboza Rossetto, Vanessa Carvalho de Andrade, Daniel Muller.** *Wada boundaries on a hyperbolic pair of pants.* Chaos, Solitons & Fractals 173,
  113688, 2023. DOI [10.1016/j.chaos.2023.113688](https://doi.org/10.1016/j.chaos.2023.113688); arXiv:2301.10361. Read (the reference list in part).
  **Prior art for the three-hole case**: geodesics on a hyperbolic surface with three ends have Wada boundaries, by the merging and the grid method.
- <a id="lodge-2023"></a>**Russell Lodge, Mikhail Lyubich, Sergei Merenkov, Sabyasachi Mukherjee.** *On dynamical gaskets generated by rational maps, Kleinian groups, and Schwarz reflections.*
  Conformal Geometry and Dynamics 27, 1–54, 2023. DOI [10.1090/ecgd/379](https://doi.org/10.1090/ecgd/379); arXiv:1912.13438. Introduction, section 2 and part of section 3 read. FF use: the
  limit set is the smallest closed set the reflections keep, and the rest of the plane is the images of the packing's discs; from this the report argues the Wada property for four touching holes.
- <a id="daza-shipley-2018"></a>**Álvar Daza, Jake O. Shipley, Sam R. Dolan, Miguel A. F. Sanjuán.** *Wada structures in a binary black hole system.* Physical Review D 98, 084050, 2018. DOI
  [10.1103/PhysRevD.98.084050](https://doi.org/10.1103/PhysRevD.98.084050); arXiv:1807.10741. Read to section II, the rest through a summary. Context: Wada parts in the shadow of the
  Majumdar–Papapetrou pair.
- <a id="cornish-gibbons-1997"></a>**Neil J. Cornish, Gary W. Gibbons.** *A tale of two centres.* Classical and Quantum Gravity 14 (7), 1865–1881, 1997. DOI
  [10.1088/0264-9381/14/7/020](https://doi.org/10.1088/0264-9381/14/7/020); arXiv:gr-qc/9612060, there titled *The tale of two centres*. Read. Context: fractal boundaries for light round two
  charged centres with a dilaton, with a remark on intersecting D-branes; no Wada.
- <a id="reeves-2021"></a>**Wyatt Reeves, Moshe Rozali, Petar Simidzija, James Sully, Christopher Waddell, David Wakeham.** *Looking for (and not finding) a bulk brane.* Journal of High Energy
  Physics 2021(12), 2. DOI [10.1007/JHEP12(2021)002](https://doi.org/10.1007/JHEP12%282021%29002); arXiv:2108.10345. Read except about 19,000 characters round section 6.2. Context: light that bounces off one
  end-of-the-world brane, and a remark on chaotic billiards.
- <a id="barkhofen-2014"></a>**Sonja Barkhofen, Frédéric Faure, Tobias Weich.** *Resonance chains in open systems, generalized zeta functions and clustering of the length spectrum.*
  Nonlinearity 27 (8), 1829–1858, 2014. DOI [10.1088/0951-7715/27/8/1829](https://doi.org/10.1088/0951-7715/27/8/1829); arXiv:1403.7771. About a third read, the rest through a summary. Context: three reflecting
  discs in the plane and hyperbolic surfaces with three ends, side by side.
- <a id="kastikainen-shashi-2022"></a>**Jani Kastikainen, Sanjit Shashi.** *Structure of holographic BCFT correlators from geodesics.* Physical Review D 105 (4), 046007, 2022. DOI
  [10.1103/PhysRevD.105.046007](https://doi.org/10.1103/PhysRevD.105.046007); arXiv:2109.00079. Read. FF use: a path that reflects at a brane does so at equal angles, whatever the brane's shape
  (appendix C); with a single plane brane a path from infinity reflects at most once, at any tension (appendix D); only a brane without tension is a mirror symmetry of the space (appendix A). For
  sections 7 and 8 of the report and the card *Branes with tension* of the [Idea Parking Lot](Technical/Idea-Parking-Lot.md).
- <a id="gutkin-smilansky-gutkin-1999"></a>**Boris Gutkin, Uzy Smilansky, Eugene Gutkin.** *Hyperbolic billiards on surfaces of constant curvature.* Communications in Mathematical Physics 208 (1),
  65–90, 1999. DOI [10.1007/s002200050748](https://doi.org/10.1007/s002200050748); arXiv:chao-dyn/9905030. Read. FF use, for the card *Branes with tension*: the condition for unstable paths
  on the hyperbolic plane (proposition 3, lemma 2), which the card applies to three branes. That step is ours; the paper treats closed tables and has no branes.
- <a id="mccluskey-manning-1983"></a>**Heather McCluskey, Anthony Manning.** *Hausdorff dimension for horseshoes.* Ergodic Theory and Dynamical Systems 3 (2), 251–260, 1983. DOI
  [10.1017/S0143385700001966](https://doi.org/10.1017/S0143385700001966). And **Anthony Manning.** *Errata to 'Hausdorff dimension for horseshoes'.* The same journal 5 (2), 319, 1985. DOI
  [10.1017/S0143385700002947](https://doi.org/10.1017/S0143385700002947). Both read. FF use, for spike #2478: the dimension of an unstable invariant set on a surface is the zero of a pressure and
  changes continuously with the map (theorem 1). The errata withdraw section 3, on continuity across a bifurcation, because the growth is zero at one point there; the rest stands. The theorem is
  for a closed surface and a map on all of it. That it carries over to three branes is our reading, since its proof works near the set only.

*Exits that lose their common boundary (section 8 of the report, `Probes/EowBranesProbe.Bent.cs`)*

- <a id="lai-de-moura-grebogi-2000"></a>**Ying-Cheng Lai, Alessandro P. S. de Moura, Celso Grebogi.** *Topology of high-dimensional chaotic scattering.* Physical Review E 62 (5), 6421–6428, 2000. DOI
  [10.1103/PhysRevE.62.6421](https://doi.org/10.1103/PhysRevE.62.6421). Abstract only. **Prior art for spike #2478**: in three dimensions the basins change from separate to connected at a critical
  energy, with no counterpart in two.
- <a id="fernandez-seoane-sanjuan-2022"></a>**Diego S. Fernández, Jesús M. Seoane, Miguel A. F. Sanjuán.** *Weak dissipation drives and enhances Wada basins in three-dimensional chaotic scattering.*
  Chaos, Solitons & Fractals 156, 111891, 2022. DOI [10.1016/j.chaos.2022.111891](https://doi.org/10.1016/j.chaos.2022.111891); arXiv:2202.03069. Introduction, sections 2 (in part), 4 and 5 read.
  **Prior art for spike #2478, the nearest**: four repelling hills at the corners of a tetrahedron. The exits have the Wada property while the hills touch and lose it when they part, for the reason the report gives for branes.
- <a id="de-moura-grebogi-2002"></a>**Alessandro P. S. de Moura, Celso Grebogi.** *Countable and uncountable boundaries in chaotic scattering.* Physical Review E 66 (4), 046214, 2002. DOI
  [10.1103/PhysRevE.66.046214](https://doi.org/10.1103/PhysRevE.66.046214). Abstract only. FF use: a boundary cut by a curve can be a Cantor set plus countably many single points; the probe's
  second fit allows for those points.

*Dimension of limit sets*

- <a id="mcmullen-1998"></a>**Curtis T. McMullen.** *Hausdorff dimension and conformal dynamics, III: Computation of dimension.* American Journal of Mathematics 120 (4),
  691–721, 1998. DOI [10.1353/ajm.1998.0031](https://doi.org/10.1353/ajm.1998.0031); the author's preprint was read. FF use: the eigenvalue algorithm, the
  family of three equal circles, Table 12 (119 values as the probe's check) and 1.305688 for the Apollonian gasket.
- <a id="vytnova-wormell-2025"></a>**Polina L. Vytnova, Caroline L. Wormell.** *Hausdorff dimension of the Apollonian gasket.* Inventiones Mathematicae 239 (3), 909–946, 2025. DOI
  [10.1007/s00222-024-01311-y](https://doi.org/10.1007/s00222-024-01311-y); arXiv:2406.04922. Read in part. FF use: 1.30568672804987…, and holomorphic extension of the
  transfer operator as the reason a polynomial basis converges fast.
- <a id="patterson-1976"></a>**S. J. Patterson.** *The limit set of a Fuchsian group.* Acta Mathematica 136, 241–273, 1976. DOI
  [10.1007/BF02392046](https://doi.org/10.1007/BF02392046); <a id="sullivan-1979"></a>**Dennis Sullivan.** *The density at infinity of a discrete group of hyperbolic motions.*
  Publications Mathématiques de l'IHÉS 50, 171–202, 1979. DOI [10.1007/BF02684773](https://doi.org/10.1007/BF02684773); and <a id="bishop-jones-1997"></a>**Christopher J. Bishop,
  Peter W. Jones.** *Hausdorff dimension and Kleinian groups.* Acta Mathematica 179 (1), 1–39, 1997. DOI [10.1007/BF02392718](https://doi.org/10.1007/BF02392718). Records only; the
  theorem (dimension = growth rate of the images) is used as Dong et al. and McMullen state it.
- <a id="bowen-1979"></a>**Rufus Bowen.** *Hausdorff dimension of quasi-circles.* Publications Mathématiques de l'IHÉS 50, 11–25, 1979. DOI
  [10.1007/BF02684767](https://doi.org/10.1007/BF02684767); and <a id="jenkinson-pollicott-2002"></a>**Oliver Jenkinson, Mark Pollicott.** *Calculating Hausdorff dimension of Julia
  sets and Kleinian limit sets.* American Journal of Mathematics 124 (3), 495–545, 2002. DOI [10.1353/ajm.2002.0015](https://doi.org/10.1353/ajm.2002.0015). Records only,
  of the second also the abstract. The equation "leading eigenvalue 1" goes back to Bowen. FF use of the second, for spike #2478: the dimension from closed paths (periodic points), which settles
  faster than any exponential; the determinant is written down from general knowledge, not from the paper.
- <a id="hou-2010"></a>**Yong Hou.** *Kleinian groups of small Hausdorff dimension are classical Schottky groups. I.* Geometry & Topology 14 (1), 473–519, 2010. DOI
  [10.2140/gt.2010.14.473](https://doi.org/10.2140/gt.2010.14.473); and *The classification of Kleinian groups of Hausdorff dimensions at most one*,
  arXiv:1610.03046. Context: groups with dimension below 1 come from round circles. Abstracts only.

### Dynamical systems platform

<a id="dynamical-systems-platform"></a>

Sources for the dynamical-systems instrument plan (epic #2233), designed in
[Dynamical-Systems-Platform-DesignPlan.md](Technical/Dynamical-Systems-Platform-DesignPlan.md).
Every paper and book below was checked against its Crossref record on 2026-12-13 (title, authors,
venue, volume, issue, pages, year, DOI); the two software sites were checked to load on the same day.
None of the papers' texts had been opened yet: each slice reads its sources before implementing, and
the "FF use" notes are the planned use, not a claim about the paper's content.

**Prior-art tools (plan §3)**

- <a id="rackauckas-nie-2017"></a>**Christopher Rackauckas, Qing Nie.** *DifferentialEquations.jl – A
  Performant and Feature-Rich Ecosystem for Solving Differential Equations in Julia.* Journal of Open
  Research Software 5(1), 15, 2017. DOI 10.5334/jors.151. FF use: prior art for ODE/SDE/DDE solver
  breadth; FF interoperates rather than competes (plan §3).
- <a id="burns-dedalus-2020"></a>**Keaton J. Burns, Geoffrey M. Vasil, Jeffrey S. Oishi, Daniel Lecoanet,
  Benjamin P. Brown.** *Dedalus: A flexible framework for numerical simulations with spectral methods.*
  Physical Review Research 2(2), 023068, 2020. DOI 10.1103/PhysRevResearch.2.023068. FF use: prior art
  for research PDE frameworks (plan §3, §6.3).
- <a id="dhooge-matcont-2003"></a>**A. Dhooge, W. Govaerts, Yu. A. Kuznetsov.** *MATCONT.* ACM Transactions on Mathematical Software 29(2),
  141–164, 2003. DOI 10.1145/779359.779362. (Title as Crossref gives it; any subtitle is not confirmed here.) FF use: prior art for continuation (plan §3, §7.1).
- <a id="gollygang-ready"></a>**Ready** (GollyGang). Interactive reaction–diffusion and cellular-automata
  explorer, <https://github.com/GollyGang/ready> (page checked to load 2026-12-13). FF use: prior art
  for field presets (plan §3, §6.3).
- <a id="softology-visions-of-chaos"></a>**Visions of Chaos** (Softology). Visual simulation collection,
  <https://softology.pro/voc.htm> (page checked to load 2026-12-13). FF use: prior art for breadth of
  visual simulation (plan §3).

**Measurement and integration (plan §5)**

- <a id="benettin-1980"></a>**Giancarlo Benettin, Luigi Galgani, Antonio Giorgilli, Jean-Marie Strelcyn.**
  *Lyapunov Characteristic Exponents for smooth dynamical systems and for hamiltonian systems; a method
  for computing all of them. Part 1: Theory.* Meccanica 15(1), 9–20, 1980. DOI 10.1007/BF02128236. FF
  use: Lyapunov spectrum by re-orthonormalised variational equations (O1). #2149 uses the same idea with one
  vector, rescaled to length 1 after every step (as [Skokos 2010](#skokos-2010) describes it), and its test
  compares with the gap between two orbits. #2234 (`Engine/Scattering/LyapunovSpectrum.cs`) measures the whole
  spectrum with one vector per direction, made orthogonal after every step. The paper itself was not read (its
  publisher refused access, 2026-12-23); the formulas are as Skokos (2010) restates them.
- <a id="lorenz-1963"></a>**Edward N. Lorenz.** *Deterministic Nonperiodic Flow.* Journal of the Atmospheric
  Sciences 20(2), 130–141, 1963. DOI 10.1175/1520-0469(1963)020<0130:DNF>2.0.CO;2. (Details checked at Crossref
  2026-12-23; the paper itself was not read.) FF use: the convection equations with σ = 10, ρ = 28, β = 8/3 as the
  test of the Lyapunov spectrum (#2234): the three exponents must add up to the constant divergence −(σ + 1 + β).
- <a id="shadden-lekien-marsden-2005"></a>**Shawn C. Shadden, Francois Lekien, Jerrold E. Marsden.**
  *Definition and properties of Lagrangian coherent structures from finite-time Lyapunov exponents in
  two-dimensional aperiodic flows.* Physica D 212(3–4), 271–304, 2005. DOI
  10.1016/j.physd.2005.10.007. FF use: FTLE fields over the launch plane (O1; the
  *FtleMax* colouring, #2234: the largest singular value of the flow map's gradient on the picture's own plane).
- <a id="mancho-2013"></a>**Ana M. Mancho, Stephen Wiggins, Jezabel Curbelo, Carolina Mendoza.** *Lagrangian
  descriptors: A method for revealing phase space structures of general time dependent dynamical systems.*
  Communications in Nonlinear Science and Numerical Simulation 18(12), 3530–3557, 2013. DOI
  10.1016/j.cnsns.2013.05.002, arXiv:1106.1306 (the definitions, eqs. 2–4, read in the arXiv version 2026-12-23).
  FF use: the path-length colourings of the physics types (#2263, `Engine/Scattering/LagrangianDescriptor.cs`):
  the arc length of an orbit forward and backward over a window.
- <a id="jimenez-madrid-mancho-2009"></a>**J. A. Jiménez Madrid, Ana M. Mancho.** *Distinguished trajectories in time
  dependent vector fields.* Chaos 19(1), 013111, 2009. DOI 10.1063/1.3056050. (Details checked at Crossref
  2026-12-23; the paper itself was not read.) FF use: credited in Mancho et al. (2013) as the origin of the function M (#2263).
- <a id="mendoza-mancho-2010"></a>**Carolina Mendoza, Ana M. Mancho.** *Hidden Geometry of Ocean Flows.* Physical
  Review Letters 105(3), 038501, 2010. DOI 10.1103/PhysRevLett.105.038501. (Details checked at Crossref
  2026-12-23; the paper itself was not read.) FF use: the function M drawn as a picture of a flow (#2263, prior art).
- <a id="lopesino-2017"></a>**Carlos Lopesino, Francisco Balibrea-Iniesta, Víctor J. García-Garrido, Stephen Wiggins,
  Ana M. Mancho.** *A Theoretical Framework for Lagrangian Descriptors.* International Journal of Bifurcation and
  Chaos 27(1), 1730001, 2017. DOI 10.1142/S0218127417300014, arXiv:1705.10213 (eqs. 2 and 7 read in the arXiv
  version 2026-12-23). FF use: the p-norm variant, 0 < p ≤ 1 (#2263).
- <a id="lopesino-2015"></a>**Carlos Lopesino, Francisco Balibrea, Stephen Wiggins, Ana M. Mancho.** *Lagrangian descriptors for
  two dimensional, area preserving, autonomous and nonautonomous maps.* Communications in Nonlinear Science and
  Numerical Simulation 27(1–3), 40–51, 2015. DOI 10.1016/j.cnsns.2015.02.022, arXiv:1705.11057 (eqs. 2–4 read in
  the arXiv version 2026-12-23). FF use: the sum over the jumps of a map (#2263, forward only: FF does not invert a map).
- <a id="ruiz-herrera-2016"></a>**Alfonso Ruiz-Herrera.** *Performance of Lagrangian descriptors and their variants in
  incompressible flows.* Chaos 26(10), 103116, 2016. DOI 10.1063/1.4966176, arXiv:1510.04838. (Details checked at
  Crossref and arXiv 2026-12-23; only the abstract was read: barriers to transport are not always coded by singular
  features of M.) FF use: the limits stated in the help page and in the code (#2263).
- <a id="balibrea-iniesta-2016"></a>**F. Balibrea-Iniesta, J. Curbelo, V. J. García-Garrido, C. Lopesino, A. M. Mancho,
  C. Mendoza, S. Wiggins.** *Response to: "Limitations of the Method of Lagrangian Descriptors" [arXiv:1510.04838].*
  arXiv:1602.04243, 2016. (Details checked at arXiv 2026-12-23; only the abstract was read.) FF use: cited beside the
  criticism it answers (#2263).
- <a id="hairer-lubich-wanner-2006"></a>**Ernst Hairer, Christian Lubich, Gerhard Wanner.** *Geometric
  Numerical Integration.* 2nd ed.,
  Springer Series in Computational Mathematics, Springer-Verlag, 2006. DOI 10.1007/3-540-30666-8.
  (Crossref has no author record for this DOI; authors and edition confirmed on the publisher's page
  2026-12-13. Any subtitle is not confirmed here.) FF use: symplectic integrators
  for long conservative runs (O2, #2235): credited for the implicit midpoint rule as a symplectic method. The book
  itself was not read; the scheme and the property were read in the Wikipedia article "Midpoint method", 2026-12-24.
- <a id="hairer-lubich-wanner-2003"></a>**Ernst Hairer, Christian Lubich, Gerhard Wanner.** *Geometric numerical
  integration illustrated by the Störmer–Verlet method.* Acta Numerica 12, 399–450, 2003. DOI
  10.1017/S0962492902000144. (Read 2026-12-24 in a copy at <https://tlakoba.w3.uvm.edu/math337/paper_VerletReview.pdf>.)
  FF use: `method verlet` in the system language (#2235, `Engine/Scattering/FixedStepIntegrator.cs`): the scheme
  (eqs. 1.24 and 1.25), that it is symplectic (theorem 2.2), that its energy error stays of the order of the step squared over
  very long times (theorem 5.1), and that other methods drift in proportion to the time (section 5.2), which the
  tests check on a pendulum and a Kepler orbit.
- <a id="suzuki-1990"></a>**Masuo Suzuki.** *Fractal decomposition of exponential operators with applications to many-body
  theories and Monte Carlo simulations.* Physics Letters A 146(6), 319–323, 1990. DOI 10.1016/0375-9601(90)90962-N.
  (Details checked at Crossref 2026-12-24; the paper itself was not read. The formula was read as eqs. 43–45 of the next
  entry.) FF use: the five step sizes of `method symplectic4` (#2235).
- <a id="hatano-suzuki-2005"></a>**Naomichi Hatano, Masuo Suzuki.** *Finding Exponential Product Formulas of Higher
  Orders.* arXiv:math-ph/0506007, 2005. (Read 2026-12-24.) FF use: the source the fourth-order composition was taken from (#2235).
- <a id="yoshida-1990"></a>**Haruo Yoshida.** *Construction of higher order symplectic integrators.* Physics Letters A
  150(5–7), 262–268, 1990. DOI 10.1016/0375-9601(90)90092-3. (Details checked at Crossref 2026-12-24; only the abstract was
  read.) FF use: prior art for compositions of Störmer–Verlet steps (#2235). FF uses Suzuki's five steps.
- <a id="skokos-gerlach-2010"></a>**Ch. Skokos, E. Gerlach.** *Numerical integration of variational equations.* Physical
  Review E 82, 036704, 2010. DOI 10.1103/PhysRevE.82.036704, arXiv:1006.0154. (Abstract and section VI.C read in the arXiv
  version 2026-12-24.) FF use: the chaos indicators of a system with a `method` line take the method's own tangent map (#2235).
- <a id="gragg-1965"></a>**William B. Gragg.** *On Extrapolation Algorithms for Ordinary Initial Value Problems.* Journal of
  the Society for Industrial and Applied Mathematics, Series B: Numerical Analysis 2(3), 384–403, 1965. DOI 10.1137/0702030.
  (Details checked at Crossref 2026-12-24; the paper itself was not read. The method was read in the Wikipedia article
  "Bulirsch–Stoer algorithm".) FF use: the modified midpoint rule, its error in even powers and its smoothing step, in the second method of the
  convergence check (#2235, `Engine/Scattering/ExtrapolationIntegrator.cs`).
- <a id="bulirsch-stoer-1966"></a>**Roland Bulirsch, Josef Stoer.** *Numerical treatment of ordinary differential equations by
  extrapolation methods.* Numerische Mathematik 8(1), 1–13, 1966. DOI 10.1007/BF02165234. (Details checked at Crossref
  2026-12-24; the paper itself was not read, see [Gragg 1965](#gragg-1965).) FF use: the extrapolation scheme with
  error control as the second method of the convergence check (#2235). They extrapolate with rational functions; FF uses polynomials.
- <a id="wilson-1927"></a>**Edwin B. Wilson.** *Probable Inference, the Law of Succession, and Statistical Inference.* Journal
  of the American Statistical Association 22(158), 209–212, 1927. DOI 10.1080/01621459.1927.10502953. (Details checked at
  Crossref 2026-12-24. The formula was read in the Wikipedia article "Binomial proportion confidence interval".) FF use:
  the 95 % range of a share measured on a sample of launches (#2235, `Abstractions/Render/RunReport.cs`).
- <a id="kahan-1965"></a>**W. Kahan.** *Pracniques: further remarks on reducing truncation errors.* Communications of the ACM
  8(1), 40, 1965. DOI 10.1145/363707.363723. (Details checked at Crossref 2026-12-24; the paper itself was not read.) FF use:
  compensated summation of the clock in the fixed-step GPU kernel (#2235, `Rendering.D3D/OdeKernelSource.cs`).
- <a id="higham-sde-2001"></a>**Desmond J. Higham.** *An Algorithmic Introduction to Numerical Simulation
  of Stochastic Differential Equations.* SIAM Review 43(3), 525–546, 2001. DOI
  10.1137/S0036144500378302. FF use: Euler–Maruyama and Milstein schemes for `sde` systems (S1).

**Field systems (plan §6.3)**

- <a id="courant-friedrichs-lewy-1928"></a>**R. Courant, K. Friedrichs, H. Lewy.** *Über die partiellen
  Differenzengleichungen der mathematischen Physik.* Mathematische Annalen 100(1), 32–74, 1928. DOI
  10.1007/BF01448839. FF use: the CFL step limit of the field engine (F1).
- <a id="cox-matthews-2002"></a>**S. M. Cox, P. C. Matthews.** *Exponential Time Differencing for Stiff
  Systems.* Journal of Computational Physics 176(2), 430–455, 2002. DOI 10.1006/jcph.2002.6995. FF use:
  ETDRK4 time stepping (F3).
- <a id="kassam-trefethen-2005"></a>**Aly-Khan Kassam, Lloyd N. Trefethen.** *Fourth-Order Time-Stepping
  for Stiff PDEs.* SIAM Journal on Scientific Computing 26(4), 1214–1233, 2005. DOI
  10.1137/S1064827502410633. FF use: stable evaluation of the ETDRK4 coefficients (F3);
  Kuramoto–Sivashinsky preset (F4).
- <a id="feit-fleck-steiger-1982"></a>**M. D. Feit, J. A. Fleck, A. Steiger.** *Solution of the
  Schrödinger equation by a spectral method.* Journal of Computational Physics 47(3), 412–433, 1982.
  DOI 10.1016/0021-9991(82)90091-2. FF use: split-step Fourier for the time-dependent Schrödinger
  equation (F3, F4).
- <a id="pearson-1993"></a>**John E. Pearson.** *Complex Patterns in a Simple System.* Science 261(5118),
  189–192, 1993. DOI 10.1126/science.261.5118.189. FF use: Gray–Scott reaction–diffusion presets (F4).
- <a id="turing-1952"></a>**Alan Mathison Turing.** *The chemical basis of morphogenesis.* Philosophical
  Transactions of the Royal Society of London, Series B 237(641), 37–72, 1952. DOI
  10.1098/rstb.1952.0012. FF use: Turing-pattern presets (F4).
- <a id="aranson-kramer-2002"></a>**Igor S. Aranson, Lorenz Kramer.** *The world of the complex
  Ginzburg-Landau equation.* Reviews of Modern Physics 74(1), 99–143, 2002. DOI
  10.1103/RevModPhys.74.99. FF use: complex Ginzburg–Landau presets (F4).

**Frontier, not filed (plan §7)**

- <a id="kac-1966"></a>**Mark Kac.** *Can One Hear the Shape of a Drum?* The American Mathematical Monthly
  73(4), 1966. DOI 10.2307/2313748. (Crossref lists start page 1 and no end page; pages not given here.)
  FF use: motivation for PDEs on fractal domains (§7.2).
- <a id="lapidus-1991"></a>**Michel L. Lapidus.** *Fractal drum, inverse spectral problems for elliptic
  operators and a partial resolution of the Weyl-Berry conjecture.* Transactions of the American
  Mathematical Society 325(2), 465–529, 1991. DOI 10.1090/S0002-9947-1991-0994168-5. FF use: fractal
  drums (§7.2).
- <a id="mackey-glass-1977"></a>**Michael C. Mackey, Leon Glass.** *Oscillation and Chaos in Physiological
  Control Systems.* Science 197(4300), 287–289, 1977. DOI 10.1126/science.267326. FF use: example DDE
  (§7.3).
- <a id="strogatz-2000"></a>**Steven H. Strogatz.** *From Kuramoto to Crawford: exploring the onset of
  synchronization in populations of coupled oscillators.* Physica D 143(1–4), 1–20, 2000. DOI
  10.1016/S0167-2789(00)00094-4. FF use: coupled oscillator networks (§7.3).

### Double-slit fractals: interference, fractal optics, multifractal measures

References backing [Technical → Double-Slit Fractals R&D](Technical/DoubleSlit-Fractal-RnD.md)
(epic #1565). Details below were confirmed against Crossref / publisher records on 2026-10-31.
The physics is established; FF builds on it (see that doc's §9 novelty table).

- **Richard P. Feynman, Robert B. Leighton, Matthew Sands.** *The Feynman Lectures on Physics*,
  Vol. III, ch. 1 "Quantum Behavior", Addison-Wesley, 1965.
  <https://www.feynmanlectures.caltech.edu/III_01.html>. The two-slit experiment as "amplitudes add,
  then square", including watching which slit (§1-6): the organising rule of the epic and of the
  which-path knob (#1567), and of the per-level which-path of the Slit Cascade (#1600,
  `Engine/Calculators/SlitCascadeCalculator.cs`). Also Vol. I, ch. 30 "Diffraction", §30-1 "The
  resultant amplitude due to n equal oscillators", <https://www.feynmanlectures.caltech.edu/I_30.html>
  (read 2026-11-10): Eq. (30.3) I = I₀ sin²(nφ/2)/sin²(φ/2), peak n²I₀ at φ = 0 and first minimum at
  φ = 2π/n. The N-path interference of the Julibrot Pair (#1602,
  `Engine/Calculators/DualOrbitEscapeCalculator.Interference.cs`) is this sum over orbit paths; its Grating
  layout is exactly Eq. (30.3), normalised by n². (Vol. I's publication year was not re-checked here.)
- **C. Allain, M. Cloitre.** *Optical diffraction on fractals.* Physical Review B 33(5), 3566–3569,
  1986. <https://doi.org/10.1103/PhysRevB.33.3566>. Diffraction intensity of Cantor bars and Vicsek
  fractals is their optical Fourier transform and carries the fractal dimension. Basis of the
  slit-cascade screen view (#1569).
- **Dongsu Bak, Sang Pyo Kim, Sung Ku Kim, Kwang-Sup Soh, Jae Hyung Yee.** *Fractal Diffraction
  Grating.* arXiv:physics/9802007, 1998. <https://arxiv.org/abs/physics/9802007>. Far-field pattern
  of Cantor-type slit gratings factorises into single-slit term × structure factor: the exact
  per-level Fraunhofer product the slit cascade renders (#1569).
- **M. V. Berry, S. Klein.** *Integer, fractional and fractal Talbot effects.* Journal of Modern
  Optics 43(10), 2139–2164, 1996. <https://doi.org/10.1080/09500349608232876>. Fractal intensity in
  Talbot planes at irrational distances; the Talbot-carpet calculator (#1570). The profile overlay (#1601)
  shows that transverse profile; its default distance is the paper's golden distance (3 − √5)/2, where the
  abstract reports a Ronchi-grating experiment confirming the transverse fractal. Its dimension values are
  quoted via Rosu, Murguia & Ludu (below); the primary text is under *Citations awaiting verification*. The Params form's grating plot (#2074) draws
  the truncated profile |ψ(ξ, 0)| the calculator propagates.
- **M. V. Berry.** *Quantum fractals in boxes.* Journal of Physics A: Mathematical and General
  29(20), 6617–6629, 1996. <https://doi.org/10.1088/0305-4470/29/20/016>. Fractal probability density
  (dimension D + ½) of a uniform state in a box; the quantum analogue of the Talbot carpet (#1570). With
  D = 1 this is the 3/2 the profile overlay's measured graph dimension approaches at irrational distances
  (#1601, `Engine/Calculators/TalbotCarpetCalculator.cs`).
- **H. C. Rosu, J. S. Murguia, A. Ludu.** *Scaling analyses based on wavelet transforms for the Talbot
  effect.* Physica A 392, 3780–3788, 2013; arXiv:1301.4150. <https://arxiv.org/abs/1301.4150> (journal
  reference as given on the arXiv page; §2 read from the arXiv PDF, 2026-11-09). Its §2 summarises Berry &
  Klein's dimensions: graph dimension 3/2 for the transverse intensity at irrational ζ (from D = (5 − β)/2 with
  spectral parameter β = 2), 7/4 for longitudinal and almost all oblique planes, 5/4 minimum on special
  diagonal planes. Source of the 3/2 the Talbot profile overlay's readout is compared against (#1601).
- **Michael Berry, Irene Marzoli, Wolfgang Schleich.** *Quantum carpets, carpets of light.* Physics
  World 14(6), 39–46, 2001. <https://doi.org/10.1088/2058-7058/14/6/30>. Overview of Talbot / quantum
  carpets (#1570).
- **L. Allen, M. W. Beijersbergen, R. J. C. Spreeuw, J. P. Woerdman.** *Orbital angular momentum of
  light and the transformation of Laguerre-Gaussian laser modes.* Physical Review A 45(11),
  8185–8189, 1992. <https://doi.org/10.1103/PhysRevA.45.8185>. Light with phase e^{iℓφ} carries
  orbital angular momentum; the vortex phase behind the angular-momentum filaments (#1568, #1572).
- **Walter D. Furlan, Fernando Giménez, Arnau Calatayud, Juan A. Monsoriu.** *Devil's
  vortex-lenses.* Optics Express 17(24), 21891, 2009. <https://doi.org/10.1364/OE.17.021891>.
  Cantor-function (devil's staircase) phase + spiral phase gives a self-similar chain of vortices
  along the axis: closest prior art to the cascade's nested transverse vortices (#1572).
- **H. G. E. Hentschel, Itamar Procaccia.** *The infinite number of generalized dimensions of
  fractals and strange attractors.* Physica D 8(3), 435–444, 1983.
  <https://doi.org/10.1016/0167-2789(83)90235-X>. Generalized (Rényi) dimensions D_q; the
  probability-sets-dimension readout (#1571).
- **Thomas C. Halsey, Mogens H. Jensen, Leo P. Kadanoff, Itamar Procaccia, Boris I. Shraiman.**
  *Fractal measures and their singularities: the characterization of strange sets.* Physical
  Review A 33(2), 1141–1151, 1986. <https://doi.org/10.1103/PhysRevA.33.1141>. The τ(q) / f(α)
  multifractal formalism; D_q closed form and Hölder-α colouring of the cascade measure (#1571).

<a id="tonomura-buildup"></a>

- **A. Tonomura, J. Endo, T. Matsuda, T. Kawasaki, H. Ezawa.** *Demonstration of single-electron
  buildup of an interference pattern.* American Journal of Physics 57(2), 117–120, 1989.
  <https://doi.org/10.1119/1.16104> (details confirmed against Crossref, 2026-11-09). The
  single-electron double-slit picture of dots accumulating into fringes: the idea of the
  *Detections* views (#1599, `Engine/Calculators/DetectionBuildUp.cs`). FF only borrows the
  picture; its sampler (inverse CDF over the screen's pixels, chunk-seeded so more detections only
  add dots) and the exposure painting are FF's own. The accumulate-a-histogram approach is the one
  credited to Melinda Green's Buddhabrot above.

<a id="wyman-cie-fit"></a>

- **Chris Wyman, Peter-Pike Sloan, Peter Shirley.** *Simple Analytic Approximations to the CIE XYZ
  Color Matching Functions.* Journal of Computer Graphics Techniques (JCGT) 2(2), 1–11, 2013.
  <https://jcgt.org/published/0002/02/01/> (details read from the paper's own citation block,
  2026-11-09). The multi-lobe piecewise-Gaussian fit to the CIE 1931 2° standard observer (Table 1
  coefficients, Equation 4) gives the colour of each wavelength in the white-light views (#1597,
  `Engine/Calculators/WhiteLight.cs`). Coefficients only; FF's code is its own (the paper is CC BY-ND 3.0).

<a id="polychromatic-self-imaging"></a>

- **Bernd Packross, Reiner Eschbach, Olof Bryngdahl.** *Self-Imaging In Polychromatic Illumination.*
  Proc. SPIE 0492 (1984 European Conference on Optics, Optical Systems, and Applications), 215,
  published 1985. <https://doi.org/10.1117/12.943702> (details confirmed against Crossref, 2026-11-09).
  Prior art: the Talbot self-image in white (polychromatic) light. Cited for the effect the white-light
  Talbot Carpet shows (#1597); only the title and abstract-level description were checked, and FF's
  sampling and colour mapping are not taken from it.

<a id="splitmix64"></a>

- **Guy L. Steele, Doug Lea, Christine H. Flood.** *Fast splittable pseudorandom number
  generators.* Proceedings of the 2014 ACM International Conference on Object Oriented Programming
  Systems Languages & Applications (OOPSLA 2014), 453–472. <https://doi.org/10.1145/2660193.2660195>
  (details confirmed against Crossref, 2026-11-09). SplitMix64, the per-chunk random streams of the
  detection build-up (#1599). Its finaliser (the two multiply-xorshift rounds) also hashes the star-field
  cells of the black hole skies, `Engine/Scattering/BlackHoleSkies.cs` (#1925).
  The per-clump streams of the Cosmic Web generator, `Engine/CosmicWeb/SoneiraPeebles.cs` (#2021), and
  the per-galaxy streams of the Voronoi generator, `Engine/CosmicWeb/VoronoiElement.cs` (#2025).

<a id="deep-zoom-acceleration"></a>

### Deep zoom: perturbation, approximation, extended precision

<a id="kevin-i-martin-superfractalthing"></a>

- **Kevin I. Martin.** *SuperFractalThing* and *Superfractalthing Maths*, 2013, announced at
  <https://www.fractalforums.com/announcements-and-news/superfractalthing-arbitrary-precision-mandelbrot-set-rendering-in-java/>.
  The original published perturbation + series approximation algorithm now widely re-implemented
  (including in this project).
- **Pauldelbrot.** *Glitch detection in perturbation Mandelbrot* (fractalforums.com thread), 2014. The
  original glitch-detection criterion. Since #1907 also the generic perturbation engine's test for
  dynamic-plane (Julia) pixels, which cannot rebase (`Engine/Perturbation/PerturbationEngine.cs`); its
  rebasing for parameter-plane plans is Zhuoran's (below).
- **Zhuoran.** *Another solution to perturbation glitches*, fractalforums.org, 2021.
  <https://fractalforums.org/fractal-mathematics-and-new-theories/28/another-solution-to-perturbation-glitches/4360>.
  Rebasing and bilinear approximation (BLA) — `Engine/Math/Bla.cs`, CalcGen's BLA emitter,
  `AllowPtRebasing`. Also the two combined (#1613): after a rebase, BLA skips are looked up by the
  reference index, so a pixel that rebases keeps its BLA (`MandelbrotCalculator.ResumePixelPTRebased`).
  #1614 (2026-11-16) also applies BLA's rule, the longest valid skip at every reference index, to
  Imagina's LA stages (#imagina below): a pixel that fell a stage climbs back at the next boundary the two
  stages share (`MandelbrotCalculator.LaAscend`, `LaStageTable.Up`; the GPU LA kernels too since #1822; design doc
  `Docs/Technical/Period-Synchronised-LA-DesignPlan.md` §2.6 item 12, §4.9). FF does not claim it as new.
  No published description of this combination was found; that search is not exhaustive.
  #1614 builds on the same rebase: a reference centred on a period-p nucleus is stopped at Z_{p+1}, and
  the loops wrap the reference index at p (δ += Z_p), which is a rebase at Z_p ≈ 0
  (`MandelbrotCalculator._refPeriod`). Whether this exact use is published is under *Citations awaiting
  verification*.

<a id="fractalshades-math"></a>

- **gbillotey** (GitHub handle; Fractalshades author). *Mathematical background*, Fractalshades
  documentation, accessed 2026-11-01. <https://gbillotey.github.io/Fractalshades-doc/math.html>.
  Describes Zhuoran's rebase as resetting the reference index to 0, and notes the same reset can be
  applied whenever the reference orbit diverges. Related practice for #1614's reference stopped at the
  period. Author's full name not verified here.
- **Claude Heiland-Allen.** *MandelbrotPerturbator* implementation notes and the Mandelbrot book draft.
  <https://mathr.co.uk/mandelbrot/book-draft/>. Practical writeup of perturbation theory + bilinear
  approximation, glitch detection, and rebase reference selection; maintainer of Kalles Fraktaler 2+
  (<https://mathr.co.uk/kf/kf.html>).
- <a id="kalles-fraktaler"></a>**Karl Runmo.** *Kalles Fraktaler.* <http://www.chillheimer.de/kallesfraktaler/>. The reference
  deep-zoom Mandelbrot renderer; pioneered many perturbation / SA / glitch techniques this engine
  uses, and Newton-Raphson zooming (location finder reference behaviour).
- <a id="kf-floatexp"></a>**Kalles Fraktaler 2+ "floatexp" number type** — Claude Heiland-Allen and Karl
  Runmo, *Kalles Fraktaler 2 + Manual*, 2022-06-07, <https://mathr.co.uk/kf/manual.html> (read 2026-11-17).
  The manual's change log shows a floatexp type from at least kf-2.12.4 ("floatexp implementation bug
  fixes"). kf-2.15.3 adds "single precision floatexp extended floating point for arbitrarily deep zooms".
  FF's `FFMath.FloatExp` (#1842, epic #1428 C5a) is the same idea: a float with an exponent that doesn't
  run out, so per-pixel perturbation δ, dc and the pixel scale hold past double's ~1e308. FF's own layout
  is a double mantissa in [1, 2) plus a long binary exponent. KF's internal layout was not checked here.
  FF's fp32 GPU float-exp kernels (#1331) use the same concept.
- <a id="mathr-deep-zoom-2021"></a>**mathr** (the site of Claude Heiland-Allen, as attributed elsewhere in this file; the
  page itself names no author). *Deep zoom theory and practice*, 2021-05-14,
  <https://mathr.co.uk/blog/2021-05-14_deep_zoom_theory_and_practice.html> (read 2026-11-19).
  - **Abs Variations:** perturbing `abs` naively gives 0 by catastrophic absorption and cancellation.
    The `diffabs(c, d)` case analysis (credited there to laser blaster, below) gives |c + d| − |c|
    exactly. The rescaled limit is sign(X)·sign(Y)·(X·y + x·Y).
  - **Hybrid Fractals:** hybrids are perturbed operator by operator (abs, negation, integer power,
    complex multiplier), with code generation.
  - **FF use:** `Docs/Technical/Deep-Zoom-All-Families-DesignPlan.md` §4.3, §5.2 (epic #1253). FF
    claims no novelty for automatic derivation over that operator set.
    - `Engine/Perturbation/R2Plan.cs` (#1909) perturbs Tricorn and user formulas with conj / re /
      im operator by operator.
    - A product's exact difference is V₁·D₂ + D₁·(V₂ + D₂).
  - **Rescaling** (read again 2026-11-20 for #1921):
    - The perturbed δ and the pixel offset are written as a common scale factor times values near 1,
      so ordinary doubles hold past the exponent range. The scale is recomputed every few hundred
      iterations.
    - Where the reference gets very small, a full-range floatexp iteration is used instead (the page
      credits that full-range step to Pauldelbrot), then the values are rescaled again.
    - The dual-number derivative uses the same scale factor, which avoids its overflow.
    - The page names no originator for rescaling itself.
    - **FF use:** the engine's scaled-δ prelude and its scaled derivative (`Engine/Perturbation/
      PerturbationEngine.cs`, #1921, epic #1253 D2b) are this technique. They are not new. FF's form:
      - δ = d·2^s while |δ| < 2^−900;
      - a single step runs the plan's own `DeltaStep` on δ and ε rescaled to ~2^−500, then scales the
        result back;
      - where the reference is as small as δ, z = Z + δ is formed in the scaled unit;
      - the derivative is held as d·2^t once it passes 2^600.
      - #1957 extends the same to the two-state engine (Phoenix, Spider, User Equation prev), with
        one scale for both states.
- <a id="heiland-allen-eva-2019"></a>**Claude Heiland-Allen.** *At the Helm of the Burning Ship.*
  - **Venue:** Proceedings of EVA London 2019, Electronic Workshops in Computing, BCS Learning &
    Development, July 2019, pp. 402–408. <http://dx.doi.org/10.14236/ewic/EVA2019.74>.
  - **Licence:** CC BY 4.0, as the JATS source states.
  - **Citation requested by the source site:** "Claude Heiland-Allen. At the Helm of the Burning
    Ship. 2019. DOI: 10.14236/ewic/EVA2019.74". FF uses this form at the point of use.
  - **Read 2026-11-20 (#1916)** from the PDF and JATS source the user supplied
    (<https://www.scienceopen.com/hosted-document?doi=10.14236/ewic/EVA2019.74>). The prose was
    extracted; the formulas are in a font without a Unicode map and could not be read.
  - **What FF takes from the prose:**
    - **Periods:** iterate the region's centre with its Jacobian with respect to c, and detect the
      first period at which the region's image (an implicitly defined ellipse) holds 0. The
      technique is credited there to [knighty 2017](#knighty-ball-2017).
    - **Nuclei and Misiurewicz points:** found by multidimensional Newton.
    - **Size:** Hunt & Ott's Mandelbrot size estimate, adapted with Jacobian matrices with respect
      to z.
    - **Generalisation:** the techniques extend to Celtic, Buffalo and Mandelbar.
    - **Perturbation:** the paper also covers perturbation, with laser blaster's case analysis and
      Pauldelbrot's glitch criterion.
  - **FF use:** `Abstractions/Explore/DeepGeneralFinder.cs` (#1916), also for user equations
    (`Engine/Explore/DeepEquationMap.cs`, #1952, which adds the coefficient of z^d to the size).
    - The ellipse test, written |J_n⁻¹·z_n| ≤ R.
    - A size of (|det ∂z_p/∂c|·|det Λ|^{1/(d−1)})^{−1/2}.
    - **These exact formulas are FF's reading of the prose,** checked against the deep z² + c
      finder, the real-axis ship and the engine. They are not transcribed from the paper.
- <a id="mathr-deep-zoom-2022"></a>**mathr.** *Deep zoom theory and practice (again)*, 2022-02-21,
  <https://mathr.co.uk/blog/2022-02-21_deep_zoom_theory_and_practice_again.html> (read 2026-11-19).
  - **Bilinear Approximation:** expands on Zhuoran's BLA.
    - For non-complex-analytic formulas the radius uses the operator norm of the 2×2 Jacobian (a
      `mat2`).
    - For Burning Ship |Z| is replaced by min(|X|, |Y|), halved for safety.
    - It applies to Burning Ship and hybrids.
  - **Rebasing:** implemented only for formulas with a single critical point at 0; hybrids need one
    reference per phase.
    - With several critical points the post asks for a reference orbit from each, and switches a pixel to
      the nearest of them (read again 2026-12-24; the author marks this case as not yet tried).
  - **FF use:** the same design plan, §3, §4.2–4.3.
    - `Engine/Perturbation/Bla2.cs` (#1909) is the 2×2 matrix BLA: merge and radius with operator
      norms, for Tricorn and conj / re / im formulas.
    - Rebasing is used only where ∂f/∂z vanishes at z = 0.
    - #1936 uses the several-critical-points rule for one more target: a point that is critical and
      fixed for every c (Magnet's z = 1), whose reference orbit is a constant.
    - #1910 bounds the BLA radius by half the distance to each `abs` fold's sign change. For
      Burning Ship that is the post's min(|X|, |Y|) / 2.
- <a id="ultra-fractal-perturbation"></a>**Frederik Slijkerman / Ultra Fractal.** *Perturbation equations*, Ultra Fractal formula
  documentation, <https://www.ultrafractal.com/help/writing/formulas/perturbationequations.html> (read
  2026-11-19; the page states no version).
  - Formula authors add `perturbinit` / `perturbloop` sections (`#dz`, `#dpixel`) and derive the δ
    formula by hand.
  - Every term must reduce to the order of dz or dc; powers such as 2.5 or complex powers do not.
  - **FF use:** prior art for user-written perturbation, and the cancellation rule in the design plan
    §3. FF derives δ automatically (CalcGen's `AstPerturbation`), also not new (mathr 2021, above).
  - The author's name is from Wikipedia, *Ultra Fractal* (<https://en.wikipedia.org/wiki/Ultra_Fractal>,
    read 2026-11-19: original author and developer). The documentation page itself names no author.
- <a id="fraktaler-3"></a>**Claude Heiland-Allen.** *Fraktaler 3*, as described by Wikibooks *Fractals/fraktaler-3*,
  <https://en.wikibooks.org/wiki/Fractals/fraktaler-3> (read 2026-11-19):
  - a cross-platform program for fast deep zooming of hybrid escape-time 2D fractals;
  - the successor line of Kalles Fraktaler 2+.
  - **FF use:** prior art for deep zoom across formula families (epic #1253). The primary project page
    is not yet read.
- **Botond Kósa.** *Mandel Machine.* Perturbation deep-zoom renderer — prior art for reference-orbit
  pairs (dual-orbit survey).
- **Yozo Hida, Xiaoye S. Li, David H. Bailey.** *Algorithms for quad-double precision floating point
  arithmetic.* Proc. 15th IEEE Symposium on Computer Arithmetic (ARITH-15), 2001 (LBNL report, 2000),
  and the *QD library* (<https://www.davidhbailey.com/dhbsoftware/>). Foundation for the DD / QD
  pipeline. `QD.Square()`'s order of summation follows the library's `sqr`
  (<https://github.com/BL-highprecision/QD>, `include/qd/qd_inline.h`, read 2026-12-24, #2358). Also the double-double black hole trace (`Engine/Scattering/MajumdarPapapetrouDD.cs`,
  #1927), which adds a DD square root (one Newton step from the double root; FF's own, not
  taken from the QD library).
- <a id="dekker-1971"></a>**T. J. Dekker.** *A floating-point technique for extending the available precision.* Numerische
  Mathematik 18, 1971. The splitting constant and exact two-product behind DD / QD (`GpuQD.cs`).
  Also the software double divide of the GPU ODE kernels, `SD_Div` in `Rendering.D3D/SoftDoubleSource.cs`
  (#2163): shader model 5.0 has no double divide, so the quotient from a refined reciprocal is corrected
  once by the remainder a − q·b, with q·b formed exactly by Dekker's splitting and product.
  Also the two-float deep GPU kernels (`Rendering.D3D/Float2KernelSource.cs`, #2030): the renormalising
  sum of a larger and a smaller number, and the exact two-product, which Ogita, Rump and Oishi credit to
  **G. W. Veltkamp** in this paper. FF splits a float by masking 12 mantissa bits instead of Dekker's
  multiplication.
- <a id="ogita-rump-oishi-2005"></a>**Takeshi Ogita, Siegfried M. Rump, Shin'ichi Oishi.** *Accurate Sum and
  Dot Product.* SIAM Journal on Scientific Computing 26(6), 1955–1988, 2005, DOI 10.1137/030601818; read in the
  authors' copy, <https://www.tuhh.de/ti3/paper/rump/OgRuOi05.pdf>, 2026-12-24. Algorithm 5.3 (Dot2), a dot
  product as accurate as in twice the working precision: the products' and sums' error terms are accumulated in
  working precision and added once. The step of the two-float deep GPU kernels, δ' = (2Z + δ)·δ + δc, is that sum
  on three terms per component (`CMulAdd2`, #2030). Its Algorithms 3.1 (TwoSum, credited to Knuth) and 3.3
  (TwoProduct, credited to Veltkamp in Dekker 1971) are the error-free steps.
- <a id="hlsl-precise"></a>**Microsoft.** *Variable Syntax* (HLSL reference), the `precise` storage class,
  <https://learn.microsoft.com/en-us/windows/win32/direct3dhlsl/dx-graphics-hlsl-variable-syntax>, and the archived
  post *Precise and IEEE Strictness in HLSL* (blog of `marcelolr`),
  <https://learn.microsoft.com/en-us/archive/blogs/marcelolr/precise-and-ieee-strictness-in-hlsl>, both read
  2026-12-24: the operations that feed a `precise` variable keep their order and are not fused into a `mad`. The
  two-float helpers (#2030) are correct only under that promise; `GpuFloat2Check` tests it on the device.
- <a id="d3d11-functional-spec"></a>**Microsoft.** *Direct3D 11.3 Functional Specification*, v1.17,
  <https://microsoft.github.io/DirectX-Specs/d3d/archive/D3D11_3_FunctionalSpec.htm>, §3.1.3, read 2026-12-24: 32-bit
  add and multiply are within 0.5 ulp, rounded to nearest even, and denormals flush to zero in arithmetic. What the
  two-float helpers (#2030) assume of the hardware.
- <a id="sterbenz-lemma"></a>**Sterbenz's lemma** — Wikipedia contributors. *Sterbenz lemma.* Wikipedia,
  revision oldid=1379635490, <https://en.wikipedia.org/wiki/Sterbenz_lemma>, read 2026-12-15: if y/2 ≤ x ≤ 2y
  for floating-point x and y, then x − y is a floating-point number, so the subtraction is exact. The article
  credits it to **Pat H. Sterbenz**, *Floating-Point Computation*, Prentice-Hall, 1974 (Theorem 4.3.1 and
  Corollary, p. 138, as the article gives them; the book itself was not read). `SD_Div` (#2163) relies on it:
  a and the exact product q·b are within a few ulps of each other, so a − q·b loses nothing.
- <a id="ieee-754"></a>**IEEE.** *IEEE Standard for Floating-Point Arithmetic*, IEEE Std 754-2019. The rounding rule
  `BigFloat` applies at P bits (round to nearest, ties to even; #1830, epic #1428).
- <a id="knuth-taocp-2"></a>**Donald E. Knuth.** *The Art of Computer Programming, Vol. 2: Seminumerical Algorithms*, 3rd
  edition, Addison-Wesley, 1997, §4.2 (floating-point arithmetic). Background for `BigFloat`'s
  align-operate-round-once arithmetic and for exact radix conversion (#1830). FF does not claim the
  method as its own. Also TwoSum, the exact error of a floating-point sum, in the two-float GPU helpers
  (`Rendering.D3D/Float2KernelSource.cs`, #2030), as Ogita, Rump and Oishi credit it (their Algorithm 3.1).
- <a id="mpfr"></a>**The GNU MPFR library** (multiple-precision floating-point with correct rounding),
  <https://www.mpfr.org/>. Considered for #1428's arbitrary-precision orbit and rejected for slice C1:
  it would add a native dependency to every platform of `FracturingFog.App`. `BigFloat` is managed
  (`System.Numerics.BigInteger`) and contains no MPFR code; the measurement behind the choice is in
  `Docs/Technical/Arbitrary-Precision-DeepZoom.md`.
  - **#1914 (epic #1253, D9):** `BigFloatMath`'s elementary functions do not use MPFR either. Its
    documentation (*The MPFR Library: Algorithms and Proofs*, <https://www.mpfr.org/algorithms.pdf>)
    was the planned method source. The PDF could not be read here (no text extraction), so the
    methods come from the Wikipedia pages below instead. FF claims none of MPFR's error bounds.
- <a id="wikipedia-elementary-series"></a>**Wikipedia contributors.** The series and identities behind `BigFloatMath`
  (#1914) and the perturbed elementary functions (`PerturbFunctions`, #1913). All read 2026-11-19;
  the pages carry no single author or version.
  - *Exponential function*, <https://en.wikipedia.org/wiki/Exponential_function>:
    - the power series Σ xⁿ/n!;
    - the note that e^x − 1 near 0 needs a dedicated `expm1`, which the page credits to a proposal
      by William Kahan.
    - The argument reductions FF uses (x = k·ln 2 + r, then r/2^s squared back) are the exponent
      law, not taken from the page.
  - *Natural logarithm*, <https://en.wikipedia.org/wiki/Natural_logarithm>:
    - the area-hyperbolic-tangent series ln x = 2·Σ y^{2k+1}/(2k+1), y = (x − 1)/(x + 1), which
      the page calls the fastest-converging series it lists;
    - FF also uses it for ln 2 and for the real `log1p`.
    - The page's Halley iteration and AGM method were read but are not used.
  - *Sine and cosine*, <https://en.wikipedia.org/wiki/Sine_and_cosine>: the Taylor series of sin and
    cos, and the double-angle formulas sin 2θ = 2 sin θ cos θ and cos 2θ = 1 − 2 sin² θ.
  - *List of trigonometric identities*, <https://en.wikipedia.org/wiki/List_of_trigonometric_identities>:
    the sum-to-product identities sin θ − sin φ = 2 cos((θ+φ)/2) sin((θ−φ)/2) and
    cos θ − cos φ = −2 sin((θ+φ)/2) sin((θ−φ)/2). These give the perturbed sin / cos with θ = V + D
    and φ = V.
  - *Inverse trigonometric functions*, <https://en.wikipedia.org/wiki/Inverse_trigonometric_functions>:
    - Gregory's series for arctan, convergent for |z| ≤ 1 except ±i;
    - arctan x = 2·arctan(x/(1 + √(1 + x²))), used to halve the argument.
  - *Machin-like formula*, <https://en.wikipedia.org/wiki/Machin-like_formula>: Machin's
    π/4 = 4·arctan(1/5) − arctan(1/239) (the page dates it 1706), evaluated with Gregory's series.
  - **FF use:**
    - `Abstractions/Math/BigFloatMath.cs` (#1914) and `Engine/Perturbation/PerturbFunctions.cs`
      (#1913);
    - design plan §4.5.
    - FF found no prior use of these perturbed differences in a fractal renderer. The search was
      not exhaustive (design plan §10).
- **Jonathan Richard Shewchuk.** *Adaptive precision floating-point arithmetic and fast robust
  geometric predicates.* Discrete & Computational Geometry 18(3), 1997. The exact expansion sum used
  by octuple-double addition (`OctupleDouble.cs`, #1319).
- **Mariani–Silver subdivision** (Rico Mariani, Robert Silver). Rectangle subdivision that fills a
  box whose border is uniformly in-set — solid-region skipping (#1343; since #1394 part 2 also the
  Julia and Multibrot families, `SolidRegionSubdivision.cs`; since #1394 part 1 on the GPU kernels too,
  as masked dispatches, `GpuPixelMask`; since #1811 the generated polynomials, `FrameMask.cs`). The same idea at one tile size fills the uniform 16 x 16 tiles
  of the basin families' solid blocks (`SolidBlockFill.cs`: black hole shadows #1970, Hénon-Heiles
  and since #2049 part B every physics basin family, on the CPU and the GPU). See
  [Citations awaiting verification](#citations-awaiting-verification) for the primary source.
- **Wikipedia contributors.** *Plotting algorithms for the Mandelbrot set*, section "Cardioid / bulb
  checking". <https://en.wikipedia.org/wiki/Plotting_algorithms_for_the_Mandelbrot_set> (accessed
  2026-10-25). The closed-form main-cardioid test in its square-root-free form, q(q + (x − 1/4)) ≤ y²/4
  with q = (x − 1/4)² + y², and the period-2 bulb test (x + 1)² + y² ≤ 1/16 —
  `MandelbrotCalculator.IsInMainCardioidOrBulb` (the in-set early-out), and since #1394 the "free
  in-set pixel" test solid-region Auto uses to decide whether a frame is worth subdividing. The same
  article's "Rectangle checking" section describes Mariani–Silver as a variant.
- **Richard P. Brent.** *An improved Monte Carlo factorization algorithm.* BIT 20, 1980. Brent's
  cycle detection — the periodicity early-out for bounded orbits. Since #1368 also the deep-zoom
  orbit paths (`ComputePixelOrbitPerturbation`, GPU `CSPerturbOrbit`): snapshots of the perturbation
  state (δ, m) at doubling intervals, compared bit for bit. #1802: the main deep path's SIMD rows
  snapshot at doubling counts of the periodic reference's wraps (FF's adaptation, not from the paper);
  #1803: the rebased loops at doubling counts of their rebases; #1804: the LA evaluator's stage
  restarts, and plain Brent on the AT's z' (#1809: the same in the GPU LA kernels, z' between blocks
  of 32 steps). #1940: the plain-double end of the transcendental Julia pixels
  (`PerturbationEngine.Alone`), z compared bit for bit. #1979: Nova / Newton's double loop
  (`NewtonCalculator`), snapshots of z compared bit for bit (the map's state is z alone), then run on to the
  cap's phase of the cycle so every buffer equals a run to the cap. Suggested for Nova by pauldelbrot
  (below). #1979's second part: every other escape-time loop (`OrbitRepeat`: Julia, Multibrot, Tricorn,
  Burning Ship, Phoenix, Spider, Magnet, Glynn, User Equation, Sandbox, Teardrop, the generated
  calculators), and in the perturbation engine the state right after a rebase, where m = 0 leaves δ alone.
  FF's additions, not from the paper: the check on every eighth step, and the real-line rule (the real
  parts repeat bit for bit while tiny imaginary parts shrink). #2298: the shallow double-precision
  SIMD rows (`ComputeRowSP`) compared with the snapshot only when a doubling window closed, which
  catches a cycle only when its period divides a power of two; they now compare on every iteration
  as Brent's method does (the scalar rows always had).

<a id="reference-orbit-accuracy"></a>

**Accuracy of reference orbits (#1271)**

Used by [OD-Orbit-Accuracy.md](Technical/OD-Orbit-Accuracy.md), `Probes/OdOrbit.cs`, `Probes/OdOrbitProbe.cs` and
`Server.Tests/S1271ReferenceOrbitAccuracyTests.cs`: a reference orbit's rounding counted as one shift of the centre. Journal and book records are from
Crossref, 2026-12-27; what was read is said in each entry. The bench-kit minibrot is from [the bench-kit](#fractadyne-bench-kit).

- <a id="munafo-roundoff"></a>**Robert P. Munafo.** *Roundoff Error*, Mu-Ency, 1996-12-03. <https://www.mrob.com/pub/muency/roundofferror.html> (read
  2026-12-27). The error bound that doubles per step is far too large in practice: the iteration shrinks the errors of earlier steps, and the total is about
  twice one step's round-off unless an iterate comes near a critical point. FF use: the same statement, with a number per centre.
- <a id="hammel-yorke-grebogi"></a>**Stephen M. Hammel, James A. Yorke, Celso Grebogi.** *Do numerical orbits of chaotic dynamical processes represent true
  orbits?* Journal of Complexity 3 (2), 136–145, 1987. DOI [10.1016/0885-064X(87)90024-0](https://doi.org/10.1016/0885-064x(87)90024-0). And *Numerical
  orbits of chaotic processes represent true orbits*, Bulletin of the American Mathematical Society 19 (2), 465–469, 1988. DOI
  [10.1090/S0273-0979-1988-15701-1](https://doi.org/10.1090/s0273-0979-1988-15701-1). Only the abstract of the second was read: a rigorous numerical procedure
  that shows a true orbit staying near a noisy one for a long time. FF use: the idea, no formula.
- <a id="coven-kan-yorke-1988"></a>**Ethan M. Coven, Ittai Kan, James A. Yorke.** *Pseudo-orbit shadowing in the family of tent maps.* Transactions of the
  American Mathematical Society 308 (1), 227–241, 1988. DOI [10.1090/S0002-9947-1988-0946440-2](https://doi.org/10.1090/s0002-9947-1988-0946440-2). Abstract
  read: every noisy orbit of a tent map is close to a true orbit of a tent map with a perhaps slightly larger slope. FF use: the precedent for stating an
  orbit's error as a change of the parameter.
- <a id="wilkinson-rounding"></a>**James Hardy Wilkinson.** *Rounding Errors in Algebraic Processes.* SIAM, 2023 (a reissue; the original was reviewed in
  Mathematics of Computation 18 (88), 675, 1964). DOI [10.1137/1.9781611977523](https://doi.org/10.1137/1.9781611977523). Not read; named as the origin of
  backward error analysis, for which his Wikipedia article (read 2026-12-27) credits him. FF use: the name and the point of view.

<a id="render-surface"></a>

**Render surface inside Avalonia (#2433)**

Used by `Probes/RenderSurface/`. All read 2026-12-27. The Avalonia pages are under [Avalonia 12.x documentation](#avalonia-12x-docs).

- <a id="avalonia-interop-source"></a>**AvaloniaUI (Avalonia team).** Avalonia source at tag 12.2.2, MIT licence, <https://github.com/AvaloniaUI/Avalonia/tree/12.2.2>:
  `samples/GpuInterop/` (how a Direct3D 11 texture is shared, imported and handed over by keyed mutex, keys 0 and 1), `CompositionDrawingSurface.cs`,
  `CompositionInterop.cs`, `GlSkiaExternalObjectsFeature.cs`, `AngleExternalD3D11Texture2D.cs`, `AngleWin32EglDisplay.cs`, `Win32NativeControlHost.cs` (a native window's size is cut to whole pixels). FF use: the calling order of the shared route,
  and what Avalonia does with a frame (one more copy, submission on the UI thread, a wait without a time limit, adapter 0 unless told otherwise). No code copied.
- <a id="dxgi-keyed-mutex"></a>**Microsoft.** *IDXGIKeyedMutex::AcquireSync (dxgi.h)*, <https://learn.microsoft.com/en-us/windows/win32/api/dxgi/nf-dxgi-idxgikeyedmutex-acquiresync>. A time-out
  and an abandoned lock are not reported as failures, so both must be tested for.
- <a id="ms-dxgi-frame-latency"></a>**Microsoft.** *IDXGIDevice1::SetMaximumFrameLatency (dxgi.h)*, <https://learn.microsoft.com/en-us/windows/win32/api/dxgi/nf-dxgi-idxgidevice1-setmaximumframelatency>
  (the limit on queued frames, 3 by default), and *Reduce latency with DXGI 1.3 swap chains*, <https://learn.microsoft.com/en-us/windows/uwp/gaming/reduce-latency-with-dxgi-1-3-swap-chains>
  (the waitable swap chain: wait on its handle before each frame, repeat its flag in ResizeBuffers). FF use: one waiting frame in both Direct3D presenters, `Rendering.D3D/FrameQueue.cs` (#2438).
- <a id="dxgi-duplication"></a>**Microsoft.** *IDXGIOutputDuplication (dxgi1_2.h)*, <https://learn.microsoft.com/en-us/windows/win32/api/dxgi1_2/nn-dxgi1_2-idxgioutputduplication>,
  *DXGI_OUTDUPL_FRAME_INFO (dxgi1_2.h)*, <https://learn.microsoft.com/en-us/windows/win32/api/dxgi1_2/ns-dxgi1_2-dxgi_outdupl_frame_info>, and *IDXGIOutput1::DuplicateOutput (dxgi1_2.h)*,
  <https://learn.microsoft.com/en-us/windows/win32/api/dxgi1_2/nf-dxgi1_2-idxgioutput1-duplicateoutput>. FF use: the probe reads the desktop and the time of each desktop frame.
- <a id="d3d12-shared-fence"></a>**Microsoft.** *ID3D12Device::OpenSharedHandle (d3d12.h)*, <https://learn.microsoft.com/en-us/windows/win32/api/d3d12/nf-d3d12-id3d12device-opensharedhandle>, and
  *ID3D11Device5::OpenSharedFence (d3d11_4.h)*, <https://learn.microsoft.com/en-us/windows/win32/api/d3d11_4/nf-d3d11_4-id3d11device5-opensharedfence>. FF use: Direct3D 12 writing a Direct3D 11 texture.
- <a id="vk-win32-keyed-mutex"></a>**Khronos Group.** *VK_KHR_win32_keyed_mutex(3)*, <https://docs.vulkan.org/refpages/latest/refpages/source/VK_KHR_win32_keyed_mutex.html>. FF use: Vulkan writing the same texture.

<a id="large-files"></a>

**Large files (#70)**

Used by [Large-Files-Spike.md](Technical/Large-Files-Spike.md) and `Probes/LargeFilesProbe.cs`. All read 2026-12-27.

- <a id="ffmpeg-formats"></a>**FFmpeg project.** *FFmpeg Formats Documentation*, <https://ffmpeg.org/ffmpeg-formats.html>. The `rawvideo` input (size, pixel format, frame
  rate) and the `image2` input, whose files must be numbered without a gap. Read through a summary. FF use: the command line of the pipe prototype, and why a lost frame ends the
  video; both checked by running ffmpeg.
- <a id="webp-faq"></a>**Google.** *WebP: Frequently Asked Questions*, <https://developers.google.com/speed/webp/faq>. Largest WebP image 16383 x 16383 (14 bits a side).
- <a id="libjpeg-turbo-limit"></a>**libjpeg-turbo.** `src/jmorecfg.h`, <https://github.com/libjpeg-turbo/libjpeg-turbo>. `JPEG_MAX_DIMENSION` is 65500. FF use: the size limit; no code copied.
- <a id="skia-raster-limit"></a>**Skia.** `src/image/SkSurface_Raster.cpp`, <https://github.com/google/skia>. A raster surface with a given row length holds at most 2^31 - 1 bytes.
  FF use: the probable reason for the watermark limit; the limit itself is measured. No code copied.
- <a id="dotnet-string-limit"></a>**Microsoft.** *String Class (System)*, <https://learn.microsoft.com/en-us/dotnet/api/system.string>. A string holds at most about 1 billion characters.
  FF use: why a base64 text of a file over about 805 MB fails.

<a id="point-clouds"></a>

**Point clouds of surfaces (#66)**

Used by [Point-Cloud-Spike.md](Technical/Point-Cloud-Spike.md), `Probes/PointCloud.cs` and `Probes/PointCloudProbe.cs`. Journal records are from Crossref,
arXiv records from arXiv, 2026-12-27; "abstract read" is meant literally.

- <a id="palais-pointclouds-2016"></a>**Richard Palais, Bob Palais, Hermann Karcher.** *PointClouds: Distributing Points Uniformly on a Surface.* 2016,
  [arXiv:1611.04690](https://arxiv.org/abs/1611.04690). Point clouds on surfaces from the Cauchy-Crofton formula of integral geometry. FF use: the method, points
  where random lines meet the surface.
- <a id="ling-casting-rays-2025"></a>**Selena Ling, Abhishek Madan, Nicholas Sharp, Alec Jacobson.** *Uniform Sampling of Surfaces by Casting Rays.* Computer Graphics
  Forum 44 (5), 2025. DOI [10.1111/cgf.70202](https://doi.org/10.1111/cgf.70202), [arXiv:2506.05268](https://arxiv.org/abs/2506.05268). The same for implicit surfaces,
  with sphere tracing, and thinning afterwards for even spacing. FF use: the method; FF's code is its own.
- <a id="rovira-lines-2005"></a>**J. Rovira, P. Wonka, F. Castro, M. Sbert.** *Point sampling with uniformly distributed lines.* Eurographics/IEEE VGTC Symposium on
  Point-Based Graphics, 109–118, 2005. DOI [10.1109/PBG.2005.194071](https://doi.org/10.1109/pbg.2005.194071). Record only. FF use: earlier prior art.
- <a id="li-crofton-2003"></a>**Xueqing Li, Wenping Wang, Ralph R. Martin, Adrian Bowyer.** *Using low-discrepancy sequences and the Crofton formula to compute surface areas of
  geometric models.* Computer-Aided Design 35 (9), 771–782, 2003. DOI [10.1016/S0010-4485(02)00100-8](https://doi.org/10.1016/s0010-4485(02)00100-8). Record only. FF use:
  prior art for the area from the number of crossings.
- <a id="yuksel-2015"></a>**Cem Yuksel.** *Sample Elimination for Generating Poisson Disk Sample Sets.* Computer Graphics Forum 34 (2), 25–32, 2015. DOI
  [10.1111/cgf.12538](https://doi.org/10.1111/cgf.12538). Record only; the better way to thin a cloud, named by Ling et al. FF's prototype uses plain dart throwing.
- <a id="kerbl-2023"></a>**Bernhard Kerbl, Georgios Kopanas, Thomas Leimkühler, George Drettakis.** *3D Gaussian Splatting for Real-Time Radiance Field Rendering.* ACM Transactions
  on Graphics 42 (4), 1–14, 2023. DOI [10.1145/3592433](https://doi.org/10.1145/3592433). FF use: the property names, order and encoding of the PLY file, read from
  `scene/gaussian_model.py` in <https://github.com/graphdeco-inria/gaussian-splatting> (non-commercial licence; no code copied).
- <a id="huang-2dgs-2024"></a>**Binbin Huang, Zehao Yu, Anpei Chen, Andreas Geiger, Shenghua Gao.** *2D Gaussian Splatting for Geometrically Accurate Radiance Fields.* SIGGRAPH 2024. DOI
  [10.1145/3641519.3657428](https://doi.org/10.1145/3641519.3657428). Record only. FF use: precedent for flat splats lying in the surface.
- <a id="schuetz-2021"></a>**Markus Schütz, Bernhard Kerbl, Michael Wimmer.** *Rendering Point Clouds with Compute Shaders and Vertex Order Optimization.* Computer Graphics Forum
  40 (4), 115–126, 2021. DOI [10.1111/cgf.14345](https://doi.org/10.1111/cgf.14345). Linked in #66. Not used: FF gets no point renderer.
- <a id="menger-sponge-wikipedia"></a>**Wikipedia.** *Menger sponge.* <https://en.wikipedia.org/wiki/Menger_sponge> (read 2026-12-27): 20 of 27 cubes kept a level, dimension
  log 20 / log 3. FF use: the check that found #2424. The corrected fold is [Knighty's](#specific-fractal-families).
- **Mandelbulber's PLY export**, Wikibooks, *Fractals/mandelbulber*, <https://en.wikibooks.org/wiki/Fractals/mandelbulber> (read 2026-12-27). FF use: prior art. For
  Mandelbulb3D see [Citations awaiting verification](#mb3d-point-cloud).
- **Other sources linked in #66, looked at and not used:**
  [joshbrew/3D_Fractals_Scale_Space](https://github.com/joshbrew/3D_Fractals_Scale_Space) (three.js points, coloured by iteration count);
  [PabloPalaciosAlonso/Fractal-Cluster](https://github.com/PabloPalaciosAlonso/Fractal-Cluster) (spheres in a cluster of given dimension);
  [indradhar/fractal-generation](https://github.com/indradhar/fractal-generation); [rbaravalle/imfractal](https://github.com/rbaravalle/imfractal);
  [wanglab-georgetown/fractal](https://github.com/wanglab-georgetown/fractal); [AlfonsoLRz/PointCloudRendering](https://github.com/AlfonsoLRz/PointCloudRendering);
  [pedrotrschneider/shader-fractals](https://github.com/pedrotrschneider/shader-fractals);
  Jonathan Yik Chang Ting, Andrew Thomas Agars Wood, Amanda Susan Barnard, *Sphractal*, Advanced Theory and Simulations 7 (6), 2024,
  DOI [10.1002/adts.202301227](https://doi.org/10.1002/adts.202301227) (dimension of surfaces made of atoms);
  Zitian Huang, Yikuan Yu, Jiawen Xu, Feng Ni, Xinyi Le, *PF-Net: Point Fractal Network for 3D Point Cloud Completion*, CVPR 2020, 7659–7667,
  DOI [10.1109/CVPR42600.2020.00768](https://doi.org/10.1109/cvpr42600.2020.00768) (neural completion of scans);
  Yuzhe Fu et al., *FractalCloud*, 2025, [arXiv:2511.07665](https://arxiv.org/abs/2511.07665) (hardware for cloud processing);
  Aaron M. Schinder et al., *Deterministic Global 3D Fractal Cloud Model for Synthetic Scene Generation*, Remote Sensing 16 (9), 1622, 2024,
  <https://www.mdpi.com/2072-4292/16/9/1622> (clouds in the sky, not point clouds).

### Distance estimation, normals, shading

<a id="distance-bound-koebe"></a>
- **Exterior distance bounds for the Mandelbrot set** (the distance estimator's two-sided bound,
  sinh G / (2 e^G |G′|) < dist(c, M) < 2 sinh G / |G′|, from the Koebe quarter theorem applied to the
  exterior conformal map). FF knows it from the fractal-rendering literature on the distance
  estimator (commonly traced to *The Science of Fractal Images*, H.-O. Peitgen & D. Saupe (eds.),
  Springer, 1988, and to J. Milnor's work on the Mandelbrot set); which text states it, and where, is
  not verified (see *Citations awaiting verification*). FF uses the lower bound in #1981 part 2
  (`Engine/Rendering/AdaptiveAaDistance.cs`): an adaptive-AA pixel whose bound exceeds √2/2 px holds no
  boundary and takes no extra samples.
- **John Hart.** *Sphere tracing: A geometric method for the antialiased ray tracing of implicit
  surfaces.* The Visual Computer, 1996. The original distance-estimation raymarcher. The camera path
  editor (#2079, `Abstractions/Render/CameraPathEditing.cs`) sphere-traces the live distance estimate
  twice more: straight down for the object's top-view silhouette (`TopSilhouette`), and along the
  camera ray under a click for the look-at target (`Pick`).
- **Benjamin Keinert, Henry Schäfer, Johann Korndörfer, Urs Ganse, Marc Stamminger.** *Enhanced
  Sphere Tracing.* Smart Tools and Apps for Graphics (Eurographics Italian Chapter), 2014.
  Over-relaxed sphere tracing (`SphereRelax.cs`, `MarchRelaxation`, #1335).
- **Inigo Quilez.** *Distance estimation, ambient occlusion, soft shadows for raymarched fractals.*
  <https://iquilezles.org/articles/>. The canonical modern primer.
- **Robert L. Cook, Kenneth E. Torrance.** *A reflectance model for computer graphics.* SIGGRAPH 1982.
  Source for the PBR3D theme kind's microfacet shading.
- **Brian Karis.** *Real Shading in Unreal Engine 4.* SIGGRAPH 2013 Physically Based Shading course.
  Split-sum prefiltered IBL, the light range window falloff (cited as "Karis 2014" in `HdriRegistry`).
- **Brian Karis.** *Specular BRDF Reference*, blog post, 3 August 2013.
  <https://graphicrants.blogspot.com/2013/08/specular-brdf-reference.html>. Blinn-Phong's exponent in terms of roughness,
  2/α² − 2 with α = roughness² (the post cites Blinn 1977 for the model). Turns a Fragmentarium preset's `SpecularExp`
  into FF's roughness (`FragmentariumImport.cs`, #2230).
- **Eric Heitz.** *Sampling the GGX distribution of visible normals.* Journal of Computer Graphics
  Techniques 7(4), 2018. GGX VNDF reflection sampling.
- **Jeppe Revall Frisvad.** *Building an orthonormal basis from a 3D unit vector without
  normalization.* Journal of Graphics Tools 16(3), 2012. Branchless TBN in `ShadingPipeline`.
- **Sébastien Hillaire.** *Physically based and unified volumetric rendering in Frostbite.* SIGGRAPH
  2015 Advances in Real-Time Rendering course. The froxel volume (`FroxelVolume.cs`).
- **L. McIntosh, B. E. Riecke, S. DiPaola.** *Efficiently simulating the bokeh of polygonal apertures
  in a post-process depth of field shader.* Computer Graphics Forum 31(6), 2012. HDR hex-bokeh DoF.
- **Jorge Jimenez.** *Next generation post processing in Call of Duty: Advanced Warfare.* SIGGRAPH
  2014 Advances in Real-Time Rendering course. Interleaved-gradient noise.
- **Harold W. Thimbleby, Stuart Inglis, Ian H. Witten.** *Displaying 3D images: algorithms for
  single-image random-dot stereograms.* IEEE Computer 27(10), 1994. Constraint linking with
  hidden-surface removal in the `Autostereogram` engine (#1013).
- **J. H. Halton.** *On the efficiency of certain quasi-random sequences of points in evaluating
  multi-dimensional integrals.* Numerische Mathematik 2, 1960. The Halton(2,3) sub-pixel jitter used
  by TAA and supersampling.

### Denoising and image quality

- **Holger Dammertz, Daniel Sewtz, Johannes Hanika, Hendrik P. A. Lensch.** *Edge-avoiding À-Trous
  wavelet transform for fast global illumination filtering.* High Performance Graphics 2010.
  `AtrousDenoiser`.
- **Christoph Schied et al.** *Spatiotemporal variance-guided filtering: real-time reconstruction for
  path-traced global illumination.* High Performance Graphics 2017. The temporal half of SVGF
  (`SvgfTemporal.cs`).
- **Intel Open Image Denoise (OIDN).** <https://www.openimagedenoise.org>, Apache-2.0; runtime fetched
  from <https://github.com/RenderKit/oidn/releases> with a pinned SHA-256. The opt-in learned denoiser
  (#1338).
- **Zhou Wang, Alan C. Bovik, Hamid R. Sheikh, Eero P. Simoncelli.** *Image quality assessment: from
  error visibility to structural similarity.* IEEE Transactions on Image Processing 13(4), 2004. SSIM
  (OIDN probe, visual regression).

---

## Colour theory and palettes

<a id="smith-hsv-1978"></a>

- **Alvy Ray Smith.** "Color Gamut Transform Pairs." *SIGGRAPH '78* (*Computer Graphics* 12(3)), 1978,
  pp. 12–19. DOI [10.1145/800248.807361](https://doi.org/10.1145/800248.807361);
  [author's copy](https://www.alvyray.com/Papers/CG/color78.pdf). The hexcone (hue, saturation, value)
  colour model and its conversions. FF uses it wherever a colour is given by its hue (the `hsv` function of
  ColorGen, the HSV themes) and in Warp's hue turn (#523, `Engine/Models/PaletteWarp.cs`). Record checked
  against bibliographic listings; the paper itself was not read for #523.

<a id="linas-vepstas-smooth-iter"></a>

- **Linas Vepstas.** *Renormalizing the Mandelbrot escape*, 1997.
  <https://linas.org/art-gallery/escape/escape.html>. The smoothed (continuous) escape count. The
  *Prime Escape (Gold-Cyan)* theme (#1486) colours by the integer count instead, using the smooth count
  only for the drift of its dimmed composites and as its `n = floor(smooth)` fallback (which lags n by
  log2 log2 of the bailout radius, per this formula).
<a id="makin-auto-power"></a>

- **David Makin.** *Smooth iteration alternative - new ?*, Fractal Forums, Programming board, posts of 6 and
  9 May 2010, <http://www.fractalforums.com/programming/smooth-iteration-alternative-new/> (read in the
  Internet Archive's copy of 7 March 2020). The smooth count without a known degree:
  `iter - log(log|z|/log B) / log(log|z|/log|z_old|)`, the degree being measured from the last two iterates
  ("auto-power"). Makin notes that it also works for exp(z) + c and sin(z) + c and joins at the iteration
  boundaries wherever the picture itself does. Reply 3 of the same topic, by **reesej2**, simplifies the
  expression. Makin had used it before for the Mandelbox: *Mandelbox smooth iteration count*, Fractal Forums,
  14 April 2010, <http://www.fractalforums.com/3d-fractal-generation/mandelbox-smooth-iteration-count/>.
  A relative for convergent maps: **fractalrebel**, *Smooth colouring of convergent fractals*, Fractal Forums,
  25 June 2011, <http://www.fractalforums.com/programming/smooth-colouring-of-convergent-fractals/>. FF uses
  Makin's count for the User Equation's *Measured degree* smoothing (#2127,
  `Engine/Calculators/EquationEscape.cs`), with
  ½ ln(2 + |z|²) in place of ln |z| (defined and smooth at z = 0), and with surface normals taken from the
  gradient of the same count.

<a id="ultra-fractal-dmj-ucl"></a>

- **Ultra Fractal formula file `dmj.ucl` — Damien M. Jones.**
  <https://www.ultrafractal.com/cgi/formuladb?view;file=dmj.ucl;type=.txt>. Comments read 2026-12-25. Records who developed three orbit
  colourings that FF ships (`OrbitAverageThemes.cs`, `StripeAverageTiaThemes.cs`, ColorGen orbit inputs); FF's code is its own:
  - **Ron Barnett** developed the *exponential smoothing* colouring (mean of e^(-|z|)). FF's code comments, theme description and
    ColorGen guide name Kerry Mitchell instead; correcting them is issue #2380.
  - **Kerry Mitchell** developed the *Triangle Inequality Average* (also stated in `jh.ucl`, below).
  - **Damien M. Jones** wrote the *curvature average*; its comment says the technique was suggested by Prof. **Javier Barrallo**.
  Added 2026-12-25 (the existing use had no bibliography entry).

<a id="ultra-fractal-jh-ucl"></a>

- **Ultra Fractal formula file `jh.ucl` — Jussi Härkönen.** *Stripes* (stripe average colouring, with smooth interpolation of the sums),
  dated 07-01-02 in the file. <https://www.ultrafractal.com/cgi/formuladb?view;file=jh.ucl;type=.txt>. Comments read 2026-12-25. For: FF's
  stripe average themes and ColorGen's stripe input. The file points to *Fibers and Things* by Ron Barnett for a similar colouring of
  convergent fractals. Härkönen's own text on the method was not found. Added 2026-12-25 (the existing use had no bibliography entry).

<a id="barrallo-jones-gaussian-integer"></a>

- **Javier Barrallo, Damien M. Jones.** *Coloring Algorithms for Dynamical Systems in the Complex
  Plane.* Hosted on the Visual Mathematics site, <https://www.mi.sanu.ac.rs/vismath/javier/index.html>;
  §VII *Gaussian Integers Algorithm* <https://www.mi.sanu.ac.rs/vismath/javier/b8.htm> and §VI *Orbit
  Traps*. Authors and title checked against the page; the journal, volume and year are not stated there
  (see [Citations awaiting verification](#citations-awaiting-verification)). The Gaussian-integer trap —
  distance from each z_n to the nearest Gaussian integer — that FF's *Gaussian Integer* theme
  (`GaussianIntegerMap`, mean distance) and ColorGen's `gaussian` input use. Credit added with #1487,
  whose *Gaussian Prime Trap* (`GaussianPrimeTrapMap`) builds on it: the same lattice trap thinned to the
  Gaussian primes, the orbit scaled ×6, and a minimum over the last 10–19 iterations before escape.
- **Ultra Fractal — *Gaussian Integer* colouring** (Standard.ucl; also a trap shape in Standard.ulb).
  <https://www.ultrafractal.com/help/coloring/standard/gaussianinteger.html>. The page names no author.
  Prior art for the Gaussian-integer trap above. A prior-art search (2026-10-31) found no trap against the
  Gaussian *primes*; no novelty is claimed beyond that.
- **Gaussian primes** — classical characterisation: a+bi is prime in Z[i] iff a, b ≠ 0 and a² + b² is a
  rational prime, or one of a, b is 0 and the other's |value| is a rational prime ≡ 3 (mod 4). Used by
  `GaussianPrimeTrapMap` (#1487) and `GaussianPrimeHitsMap` (#1608, whose interior colours the share of
  the attracting cycle's points on a Gaussian prime), and by the Color Theme Editor's tunable GaussianPrime trap
  shape (#1634). Primary source not yet traced (see
  [Citations awaiting verification](#citations-awaiting-verification)).
- **Garry T. Krollman.** *CIELAB and CIECAM02 conversions* — referenced by the from-image palette
  k-means sampler. Practical formulae from
  <https://www.brucelindbloom.com/index.html?Eqn_RGB_to_XYZ.html>. #2257: the same sRGB → XYZ (D65)
  → CIELAB formulae, and the CIE76 ΔE, are recomputed in `S2257PhysicsLabSectionsTests` to check
  the User System fate palette.
- **ITU-R Recommendation BT.709.** *Parameter values for the HDTV standards for production and international
  programme exchange.* BT.709-6, 06/2015. <https://www.itu.int/rec/R-REC-BT.709-6-201506-I/en>. Luminance signal
  E'Y = 0.2126 E'R + 0.7152 E'G + 0.0722 E'B (item 3.2; status and formula checked 2026-12-24 through search excerpts of the
  ITU copies, not read in full). #2265: the grey of the trust overlay's *Desaturate* style (`Engine/Models/TrustMask.cs`). The
  same weights serve the ASCII renderer (`AsciiArtRenderer`, `AsciiFxChain`) and the entropy themes.
- **Björn Ottosson.** *A perceptual color space for image processing* (Oklab), 2020.
  <https://bottosson.github.io/posts/oklab/>. OkLab distance in palette extraction. Also the space of the
  colour-blind-safe phase wheel (a = 0 path; dual-orbit domain view #1120, the *Phase Wheel (Blue-Amber)*
  theme #1591). #1597: the post's XYZ → LMS (M1) and LMS′ → Lab (M2) matrices turn white-light spectra
  into colour (`Engine/Calculators/WhiteLight.cs`); the von Kries balance in its LMS stage is FF's choice.
  #2266: the 2D palettes of the *Two Channels* theme kind blend in it (`Engine/Models/TwoChannelColour.cs`).
- **Bruce E. Trumbo.** *A Theory for Coloring Bivariate Statistical Maps.* The American Statistician 35(4),
  220-226, 1981. DOI [10.1080/00031305.1981.10479360](https://doi.org/10.1080/00031305.1981.10479360).
  Prior art for colouring by two variables at once with a colour square, as the *Two Channels* theme kind
  does (#2266). Abstract and citation data read, not the full text; FF uses no scheme from the paper.
- **Cynthia A. Brewer.** *ColorBrewer 2.* <https://colorbrewer2.org>. Reference for accessible
  sequential / diverging palettes, used for several built-in themes.
- **Jamie R. Nuñez, Christopher R. Anderton, Ryan S. Renslow.** *Optimizing colormaps with
  consideration for color vision deficiency to enable accurate interpretation of scientific data.*
  PLOS ONE 13(7), 2018. The Cividis colour map. Also the fixed scale of the *Fli* and *Ftle* colourings (#2149,
  `Engine/Models/ChaosColours.cs`).
- **Gustavo M. Machado, Manuel M. Oliveira, Leandro A. F. Fernandes.** *A physiologically-based model
  for simulation of color vision deficiency.* IEEE Transactions on Visualization and Computer Graphics
  15(6), 2009. CVD simulation and the confusability linter (`CvdAnalysis.cs`). #1591: the oracle that
  checks the *Phase Wheel (Blue-Amber)* theme stays distinguishable under deutan / protan / tritan
  simulation.
  Physics Lab design boards (#2164, `Docs/Design/Physics-Lab/README.md`): the severity-1.0 matrices
  were used at design time to check the proposed default fate palette (minimum ΔE76 under protan,
  deutan and tritan simulation); FF ships the palette, not a new simulator. #2257 (P5c) ships that
  palette as the User System fate colours (`Abstractions/Models/UserSystemColours.cs`), and
  `Server.Tests/S2257PhysicsLabSectionsTests.cs` checks it through FF's existing `CvdSimulation`
  (these matrices): minimum ΔE76 ≥ 25 under each simulation. #2266: `S2266TwoChannelThemeTests.cs` checks the
  corners of the built-in *Two Channels* palettes the same way.
- **Xiaodi Hou, Liqing Zhang.** *Saliency detection: a spectral residual approach.* CVPR 2007.
  PaletteBuilder's saliency map.
- **D. Sculley.** *Web-scale k-means clustering.* WWW 2010. Mini-batch k-means palette extraction.
- **Cyotek.** *Writing Adobe Swatch Exchange (ase) files using C#.*
  <https://www.cyotek.com/blog/writing-adobe-swatch-exchange-ase-files-using-csharp>. The ASE format
  layout used by the PaletteBuilder exporter.
- **Peter Karpov.** *Improved orbit-trap colouring for Mandelbrot zoom videos.*
  <https://inversed.ru/Blog_2.htm>. Direct inspiration for the orbit-trap theme kind.
- **NASA Ames perceptual papers** on chromostereopsis (red/blue depth cue). Source for the
  Chromostereopsis theme kind.
- <a id="wcag-contrast-ratio"></a>**W3C Web Accessibility Initiative.** *Web Content Accessibility Guidelines
  (WCAG) 2.x* — definitions of *relative luminance* (sRGB, L = 0.2126 R + 0.7152 G + 0.0722 B on linearised
  channels) and *contrast ratio* (L1 + 0.05) / (L2 + 0.05), with the 3:1 (AA large), 4.5:1 (AA) and 7:1 (AAA)
  thresholds. Relative luminance: <https://www.w3.org/WAI/WCAG21/Understanding/relative-luminance>; contrast
  ratio and its use: <https://www.w3.org/WAI/WCAG22/Techniques/general/G17.html> (notes that the linearisation
  threshold changed from 0.03928 to 0.04045 in May 2021) and
  <https://www.w3.org/WAI/WCAG21/Understanding/contrast-minimum>. FF use: Palette Builder's contrast helpers
  (`PaletteBuilder/Services/WcagContrast.cs`, which states WCAG 2.1) and its contrast matrix; the Palette Builder
  redesign (`Docs/Design/UI-Redesign-2026-11/18-Palette-Builder.md`, board 77) computes the mockup's ratios the
  same way. Added 2026-12-25 (the existing use had no bibliography entry).
- <a id="iq-cosine-palettes"></a>**Inigo Quilez.** *Palettes* (cosine palettes),
  <https://iquilezles.org/articles/palettes>. color(t) = a + b · cos[2π(c·t + d)] with a, b, c, d as RGB
  vectors; c in halves to cycle exactly over 0..1. FF use: the `Bernstein` and `CosmicMandala` colour
  themes and the 3D Bernstein themes, ColorGen's `cosine(t, a, b, c, d)` (`Engine/Models/ColorGenRuntime.cs`), and
  Palette Builder's *Cosine (IQ rainbow)* generator (`ColorCore/ColorHarmony.cs`) with its redesign
  (`18-Palette-Builder.md`, board 78). The article's date was not checked here.
  Added 2026-12-25 (the existing use had no bibliography entry).
- <a id="chroma-js-bezier"></a>**Gregor Aisch.** *chroma.js* (BSD licence), <https://gka.github.io/chroma.js/>, and
  *Mastering Multi-hued Color Scales with Chroma.js*, vis4.net, 9 September 2013,
  <https://www.vis4.net/blog/mastering-multi-hued-color-scales/>. Bézier interpolation through control colours in
  Lab, and lightness correction that spreads the lightness evenly along the scale. FF use: the idea of
  `BezierRamp` in `ColorCore/ColorHarmony.cs`, re-implemented in C# and working in OkLab (Palette Builder's *Bezier through
  control colours* and *Lightness-correct*), and its redesign (`18-Palette-Builder.md`, board 78). Added 2026-12-25
  (the existing use had no bibliography entry).
- <a id="css-named-colors"></a>**W3C.** *CSS Color Module Level 4*, section 6.1 *Named Colors*,
  <https://www.w3.org/TR/css-color-4/#named-colors>. The CSS colour names and their sRGB values. FF use: the name
  table in `PaletteBuilder/Services/ColorNamer.cs` (nearest CSS name of a swatch), kept in the redesign
  (`18-Palette-Builder.md`, board 77). Added 2026-12-25 (the existing use had no bibliography entry).

---

## QR codes

Backs the fractal QR epic (#1305, `Docs/Technical/Fractal-QR-Codes.md`).

- **ISO/IEC 18004.** *QR Code bar code symbology specification.* The Model 2 encoder (`QrEncoder.cs`):
  versions, ECC levels, masks, placement.
- **Irving S. Reed, Gustave Solomon.** *Polynomial codes over certain finite fields.* Journal of the
  Society for Industrial and Applied Mathematics 8(2), 1960. The error-correction codewords.
- **Thonky.com.** *QR Code Tutorial.* <https://www.thonky.com/qr-code-tutorial/>. The worked
  "HELLO WORLD" 1-M example the encoder tests check against.
- **Russ Cox.** *QArt Codes*, 2012. <https://research.swtch.com/qart>. Shaping the free data bits
  toward an image (#1402).
- **Hung-Kuo Chu, Chia-Sheng Chang, Ruen-Rone Lee, Niloy J. Mitra.** *Halftone QR Codes.* ACM
  Transactions on Graphics 32(6) (SIGGRAPH Asia), 2013. The 3x3 halftone module style.

---

## Audio analysis (audio-reactive slideshow)

- **Sebastian Böck, Markus Schedl.** *Maximum filter vibrato suppression for onset detection.*
  Proceedings of DAFx-13, 2013. Spectral-flux beat detection underpins the audio-reactive engine.
- **Juan Pablo Bello, Laurent Daudet, Samer Abdallah, Chris Duxbury, Mike Davies, Mark B. Sandler.**
  *A Tutorial on Onset Detection in Music Signals.* IEEE Transactions on Speech and Audio Processing
  13(5), 2005. Background for spectral-flux onset detection with an adaptive threshold. FF's
  `BeatAnalyzer` uses a simple variant (mean + k·std of the last ~6 s of weighted flux, k = 2.5 − 1.5 ×
  sensitivity; the tutorial surveys median-based adaptive thresholds). The #2084 Fractured Waves flux
  graph draws that threshold and lets the user drag it.
- **Brian C. J. Moore.** *An Introduction to the Psychology of Hearing.* Brill, 6th ed., 2012.
  Source for the band-weighted detector EQ (bass / lo-mid / mid / hi-mid / high) bands.
- <a id="wave-file-format"></a>**WAVE (RIFF) audio file format** — read in-process by `Audio/WavPcm.cs` so
  `--batch --audio x.wav` needs no ffmpeg (#1432), and written by `Audio/WavWriter.cs` when live audio is
  recorded (#773). Layout, field order and format codes from:
  - **Microsoft.** *WAVEFORMATEX structure (mmreg.h)* and *WAVEFORMATEXTENSIBLE structure (mmreg.h)*.
    Microsoft Learn, Win32 API reference.
    <https://learn.microsoft.com/en-us/windows/win32/api/mmreg/ns-mmreg-waveformatex>,
    <https://learn.microsoft.com/en-us/windows/win32/api/mmreg/ns-mmreg-waveformatextensible>.
    The `fmt ` fields, PCM vs IEEE float vs EXTENSIBLE, and the SubFormat GUID.
  - **Peter Kabal.** *Wave File Specifications* (Audio File Format Specifications). MMSP Lab, ECE, McGill
    University, page updated 2022-09-27. <https://www.mmsp.ece.mcgill.ca/Documents/AudioFormats/WAVE/WAVE.html>.
    The chunk IDs (`RIFF` / `WAVE` / `fmt ` / `data`), the numeric codes 0x0001 / 0x0003 / 0xFFFE, the format
    code in the SubFormat's first two bytes, 8-bit PCM as offset binary, and the data chunk's pad byte. The page
    names the original specification as Microsoft's *WAVE Specifications Version 1.0* (1991) in *Multimedia
    Programming Interface and Data Specifications 1.0*; FF has not consulted that document itself.

---

## Software, libraries, and tooling

### Direct dependencies (referenced from `*.csproj`)

| Library                | Purpose                                                                          | Project home                                                       |
|------------------------|----------------------------------------------------------------------------------|--------------------------------------------------------------------|
| Avalonia 12            | Cross-platform UI framework that hosts the active shell (12.2.2 from #2435)      | <https://avaloniaui.net>                                           |
| Avalonia.Controls.ColorPicker | Colour swatch / colour wheel in the theme editor                          | <https://github.com/AvaloniaUI/Avalonia>                           |
| AvaloniaEdit           | Text editor control behind the DSL code view (#1362)                             | <https://github.com/AvaloniaUI/AvaloniaEdit>                       |
| Tmds.DBus.Protocol     | D-Bus client behind the Linux screen colour picker (Tom Deseyn, MIT)             | <https://github.com/tmds/Tmds.DBus>                                |
| ReactiveUI.Avalonia    | MVVM with observable bindings; the project's primary VM idiom                    | <https://www.reactiveui.net>                                       |
| Vortice.Windows        | Native-friendly D3D11/12 + DXGI bindings                                         | <https://github.com/amerkoleci/Vortice.Windows>                    |
| Silk.NET               | Cross-platform OpenGL / Vulkan / Metal bindings (cross-platform render path)     | <https://github.com/dotnet/Silk.NET>                               |
| SkiaSharp              | Software / OpenGL Skia renderer                                                  | <https://github.com/mono/SkiaSharp>                                |
| ILGPU                  | C# → SPIR-V / PTX / OpenCL JIT for the GPU calculator path                       | <https://www.ilgpu.net>                                            |
| Roslyn (`Microsoft.CodeAnalysis.CSharp`) | C# script compilation for User Equation + theme C# export      | <https://github.com/dotnet/roslyn>                                 |
| MathNet.Numerics       | Numerical routines (linear algebra, special functions)                           | <https://numerics.mathdotnet.com>                                  |
| ZXing.Net              | QR decoding — every fractal QR export is verified to scan                        | <https://github.com/micjahn/ZXing.Net>                             |
| QuestPDF               | PDF export                                                                       | <https://www.questpdf.com>                                         |
| Markdig                | Markdown → HTML for the static documentation site                                | <https://github.com/xoofx/markdig>                                 |
| NAudio                 | WASAPI loopback + microphone capture for the audio-reactive engine               | <https://github.com/naudio/NAudio>                                 |
| FFmpeg                 | Lossless and visually-lossless video encoding presets                            | <https://ffmpeg.org>                                               |
| Intel Open Image Denoise | Opt-in learned denoiser, fetched at runtime (see Denoising above)              | <https://www.openimagedenoise.org>                                 |
| BenchmarkDotNet        | Micro-benchmarks (`Benchmarks/`)                                                 | <https://benchmarkdotnet.org>                                      |
| xUnit                  | Test framework (`Server.Tests/`)                                                 | <https://xunit.net>                                                |
| KaTeX (CDN, web only)  | LaTeX rendering inside the static doc site                                       | <https://katex.org>                                                |
| Prism.js (CDN, web only) | Syntax highlighting inside the static doc site                                 | <https://prismjs.com>                                              |

### Platform documentation used in design plans

- <a id="avalonia-12x-docs"></a>**AvaloniaUI (Avalonia team).** Release posts and API reference for
  Avalonia 12.0–12.2: *Avalonia 12 – Ready for What's Next* (<https://avaloniaui.net/blog/avalonia-12>),
  *What's new in Avalonia 12.1* (<https://avaloniaui.net/blog/release-12-1>; 12.1.0 released 2026-07-09),
  *What's new in Avalonia 12.2* (<https://avaloniaui.net/blog/release-12-2>; 12.2.0 released 2026-11-23),
  the release list (<https://github.com/AvaloniaUI/Avalonia/releases>), the NuGet package page
  (<https://www.nuget.org/packages/Avalonia>), and the API pages for
  `ICompositionGpuInterop` (<https://docs.avaloniaui.net/api/avalonia/rendering/composition/icompositiongpuinterop>)
  and `CompositionDrawingSurface` (<https://docs.avaloniaui.net/api/avalonia/rendering/composition/compositiondrawingsurface>),
  with the external GPU memory interop specification in AvaloniaUI/Avalonia issue #9925
  (<https://github.com/AvaloniaUI/Avalonia/issues/9925>). FF use: the Avalonia 12.2 re-analysis
  (`Docs/Design/UI-Redesign-2026-11/17-Avalonia-12.2-Reanalysis.md`, boards 70–74) and the Phase 4U plan
  (`Docs/Technical/UI-Phase-4U-Avalonia-12.2-Plan.md`): which 12.x features close which design gaps (composition
  GPU interop for the render surface, TableView, container queries, FlexPanel, drawn window decorations,
  composition brushes, the Fluent2 theme), the 12.1 rendering-default changes and the 12.2 `StreamGeometryImpl`
  removal noted for the upgrade. Product documentation, not an algorithm; the latest stable version (12.2.2,
  2026-12-15) was read from the release trackers on 2026-12-24. Added 2026-12-24.
  Since 2026-12-29 (#2472) also the API reference of `Visual.BackdropEffect` that ships with the 12.2.2 package: the
  blur behind the controls that lie on the picture (`UI.Avalonia/Controls/Glass.cs`).

- <a id="fluent2-theme"></a>**AvaloniaUI (Avalonia team).** `Avalonia.Themes.Fluent2` 12.2.2, MIT licence,
  <https://www.nuget.org/packages/Avalonia.Themes.Fluent2>, and the Fluent2 file in `Avalonia.Controls.ColorPicker` 12.2.2.
  FF use: compared with the Fluent theme and declined (`Docs/Technical/Fluent2-Theme-Spike.md`, #2434). The report shows
  FF's own forms drawn with it. Not a dependency of FF. Added 2026-12-28.

- <a id="ui-reference-apps"></a>**Window layouts of comparable applications** (read 2026-12-26 for the layout comparison).
  - Ultra Fractal 6 (Frederik Slijkerman): *Workspace overview* (<https://www.ultrafractal.com/help/workspace/workspace.html>),
    *What's new in Ultra Fractal 6?* (<https://www.ultrafractal.com/help/whatsnew/newfeatures.html>) and the screenshots page
    (<https://www.ultrafractal.com/screenshots.html>): floating fractal windows, tool windows docked to a fractal window or floating.
  - Mandelbulber v2 (Krzysztof Marczak and contributors): repository README with screenshot
    (<https://github.com/buddhi1980/mandelbulber2>) and the 2.10 release notes, which add storing and restoring dock layouts
    (<https://krzysztofmarczak.deviantart.com/journal/Mandelbulber-v2-2-10-665118150>).
  - Chaotica (Glare Technologies): manual pages *World Editor* (<https://chaoticafractals.com/manual/fractal_editing/world_editor>)
    and *The File Menu* (<https://chaoticafractals.com/manual/user_interface/file_menu>, parameter browser of random worlds).
  - Fragmentarium (Mikael Hvidtfeldt Christensen / Syntopia): *Usage* (<https://syntopia.github.io/Fragmentarium/usage.html>),
    sliders bound to script uniforms, `#group` sections.
  - ParaView (Kitware): Cornell Virtual Workshop, *User Interface Overview* and *Render Views*
    (<https://cvw.cac.cornell.edu/paraview/user-interface/user-interface>, <https://cvw.cac.cornell.edu/paraview/user-interface/render-views>),
    and the ParaView 5.8 reference manual, *Properties Panel* (<https://paraview.readthedocs.io/en/v5.8/ReferenceManual/propertiesPanel.html>).
  - Blender (Blender Foundation): manual, *Tabs & Panels* (<https://docs.blender.org/manual/fi/4.2/interface/window_system/tabs_panels.html>),
    workspace tabs in the top bar.
  - DaVinci Resolve (Blackmagic Design): CalArts 2pop, *DaVinci Resolve Interface and Pages* (<https://2pop.calarts.edu/?p=13141>),
    the seven pages along the bottom.
  FF use: layout ideas only (no code, artwork or assets) for `Docs/Design/UI-Redesign-2026-11/19-Layouts-Compared.md`,
  boards 81–88 (workspaces, docking to the render window, linked views, one export queue). Kalles Fraktaler 2+ is described
  there too; see *Citations awaiting verification*. Added 2026-12-26.

### Algorithm references implemented in code

- <a id="dormand-prince-1980"></a>**J. R. Dormand, P. J. Prince.** *A family of embedded Runge-Kutta
  formulae.* Journal of Computational and Applied Mathematics 6(1), 19–26, 1980. DOI
  10.1016/0771-050X(80)90013-3. The RK5(4) pair (tableau and embedded error estimate) of the shared
  scattering integrator, `Engine/Scattering/ScatteringIntegrator.cs` (#1923), and of its GPU twin for
  the ODE families, `Rendering.D3D/OdeKernelSource.cs` (#2049, D3D11 / Vulkan; Hénon-Heiles first).
  #2163 adds a second form of the same step to that kernel (`FAM_STAGE_LOOP`): the seven stages run in a
  loop over the tableau, stored as the bits of the C# constants, so a family's derivative is written into
  the shader once instead of seven times. It integrates as the unrolled step does (S2163 tests); it keeps
  FXC's compile time and kernel size manageable for families whose derivative calls the software double
  library.
- <a id="hairer-norsett-wanner-1993"></a>**Ernst Hairer, Syvert P. Nørsett, Gerhard Wanner.** *Solving
  Ordinary Differential Equations I: Nonstiff Problems.* 2nd revised ed., Springer Series in
  Computational Mathematics 8, 1993. DOI 10.1007/978-3-540-78862-1. Error-per-step step-size control
  (factor 0.9·err^(−1/5), clamped) used by the same integrator (#1923) and its GPU twin (#2049). In
  double on the GPU, err^(−1/5) is the software double `pow` for Mixmaster (#2163, whose errors span the
  full double range), the template's fast power otherwise.
- <a id="fdlibm"></a>**FDLIBM 5.3 (Freely Distributable LIBM)** — Sun Microsystems, Inc. (developed at
  SunSoft). <https://www.netlib.org/fdlibm/> (readme: "Announcing FDLIBM Version 5.3"), sources read on netlib
  2026-12-15: e_exp.c, e_log.c, e_pow.c (Copyright 2004 Sun Microsystems), k_sin.c, k_cos.c, s_sin.c, s_cos.c,
  e_rem_pio2.c, k_rem_pio2.c, s_atan.c, e_atan2.c (Copyright 1993 Sun Microsystems). Licence: "Permission to
  use, copy, modify, and distribute this software is freely granted, provided that this notice is preserved"
  (see `THIRD-PARTY-NOTICES.md`). `Rendering.D3D/SoftDoubleSource.cs` (#2163, Physics DSL P4) ports exp, log,
  pow, sin, cos (with the full argument reduction by π/2 of e_rem_pio2.c and k_rem_pio2.c), atan and atan2 to
  HLSL in double for the GPU ODE kernels (D3D11 FXC and Vulkan DXC): shader model 5.0 has double add and
  multiply but no double transcendentals. Same constants (from their hex forms), branches and order of
  operations; FF's changes are listed in the file header. tan, asin, acos, sqrt, floor, ceil, trunc and the
  divide are FF's, built from these kernels and from [Dekker](#dekker-1971) / [Sterbenz](#sterbenz-lemma) (the
  divide). Bounds against .NET `Math` are measured by `S2163SoftDoubleTests` and `--odegpuprobe functions`.
  The special values of `pow(±1, y)` follow .NET's `Math.Pow` documentation
  (<https://learn.microsoft.com/dotnet/api/system.math.pow>, Remarks table, read 2026-12-15), not FDLIBM 5.3.
- <a id="vulkan-physical-device-id"></a>**Vulkan reference page: VkPhysicalDeviceIDProperties** — The Khronos
  Group (docs.vulkan.org). <https://docs.vulkan.org/refpages/latest/refpages/source/VkPhysicalDeviceIDProperties.html>
  (the registry.khronos.org man page URL redirects there). `deviceLUID` is a locally unique identifier for the
  device, valid when `deviceLUIDValid` is true; on Windows it must equal the LUID of the IDXGIAdapter1 that
  corresponds to the physical device. Provided by Vulkan 1.1. FF reads it (`VulkanContext.DeviceLuid`, through
  vkGetPhysicalDeviceProperties2) to find the DXGI adapter that is the Vulkan device and take its compute
  preemption granularity for the shallow band target (#2302; see [Windows TDR](#windows-tdr)). Read 2026-12-20
  through a fetch tool's summary; no date shown on the page.
- <a id="vulkan-spec-spirv-precision"></a>**Vulkan specification** — The Khronos Group (docs.vulkan.org). Appendix
  "Vulkan Environment for SPIR-V", section "Precision and Operation of SPIR-V Instructions" (anchor
  `spirvenv-precision-operation`), read 2026-12-19 at <https://docs.vulkan.org/spec/latest/appendices/spirvenv.html>
  (the "latest" edition; the text read showed no revision number or date, so none is recorded here). Used for
  the rule that the `NSZ`, `NotInf` and `NotNaN` flags are assumed for a floating-point operation unless the
  entry point declares the `SignedZeroInfNanPreserve` execution mode for that bit width, and that declaring
  the mode for 32-bit floats needs the device property `shaderSignedZeroInfNanPreserveFloat32`
  (VUID-RuntimeSpirv-shaderSignedZeroInfNanPreserveFloat32-06294). It explains why the finiteness tests of the
  GPU Dormand–Prince kernels could be folded away (#2163, #2279, #2280). The fix in
  `Rendering.D3D/GpuFiniteSource.cs` (the exponent bits tested through an always-zero cbuffer word, instead of
  declaring the mode) is FF's own, not from the specification.
- <a id="vulkan-spec-synchronization"></a>**Vulkan specification** — The Khronos Group (docs.vulkan.org). Chapter
  "Synchronization and Cache Control", read 2026-12-20 at
  <https://docs.vulkan.org/spec/latest/chapters/synchronization.html> through a fetch tool (the "latest"
  edition; no revision or date shown; only parts of the page were read word for word). Used for two points:
  submission order, the order of vkQueueSubmit calls on one queue, "does not itself define any execution or
  memory dependencies", and execution across pipeline stages may overlap or run out of order unless an
  execution dependency enforces it. So the shallow band loop's separate submissions with no barrier between
  them (#1334) do not by themselves order the bands, yet on the RTX 5080 they ran one after another (#2302,
  cause not established; see [Windows TDR](#windows-tdr)). The parked idea "Overlapping shallow bands"
  (`Docs/Technical/Idea-Parking-Lot.md`) leans on this.
- <a id="dlmf-inverse-hyperbolic"></a>**NIST Digital Library of Mathematical Functions**, §4.37 (Inverse
  Hyperbolic Functions), §4.37(iv) "Logarithmic Forms": <https://dlmf.nist.gov/4.37>. Eq. 4.37.16
  (arcsinh z = ln((z²+1)^½ + z)) and eq. 4.37.19 (arccosh z = ln(±(z²−1)^½ + z)), checked on the page
  2026-12-05. HLSL has no float intrinsics for these, so the GPU prelude of the user physics formulas,
  `Equations/RealExpressionHlsl.cs` (#2162), writes US_asinh (odd symmetry, log form on |x|), US_acosh
  and US_atanh (½ ln((1+x)/(1−x))) from these forms. Not checked: the equation number of the arctanh
  form (4.37.24 per a summary of the page, not read verbatim) and the page's DLMF release number and
  date. Writing HLSL from an expression tree follows FF's own ColorGen emitter (`ColorGen/Emitters`),
  not an outside source.
- <a id="png-spec"></a>**PNG** — W3C. *Portable Network Graphics (PNG) Specification (Second Edition).* W3C
  Recommendation, 10 November 2003. <https://www.w3.org/TR/2003/REC-PNG-20031110/>. Chunk layout, IHDR colour
  types 2 / 6, filter type 2 (Up), several IDAT chunks read as one stream, and the CRC-32 (its sample code) used by
  `Engine/Imaging/ParallelPngWriter.cs` (#1640). Also the decoding side in `Engine/Imaging/PngPixelHash.cs` (#1780): colour types 0 / 2 / 4 / 6
  (§6), the five filter types and the Paeth predictor (§9.2–9.4), and the zlib stream across IDAT chunks (§10), so
  the visual-regression harness hashes decoded pixels instead of file bytes.
  - <a id="png-spec-3"></a>W3C. *Portable Network Graphics (PNG) Specification (Third Edition).* W3C
    Recommendation, 24 June 2025. <https://www.w3.org/TR/2025/REC-png-3-20250624/> (latest:
    <https://www.w3.org/TR/png-3/>). §11.3.4.3 *pHYs Physical pixel dimensions* (pixels per unit on X and Y, 4
    bytes each, unit specifier 1 = the metre) and Table 7 (pHYs before IDAT): `ParallelPngWriter` writes a pHYs
    chunk so a Poster or `--dpi` export records its print resolution (#2085). Checked 2026-12-10.
- <a id="tiff-6"></a>**TIFF 6.0** — Aldus Corporation. *TIFF 6.0 Specification*, Final, June 3, 1992 (title page;
  copyright 1986-1988, 1992 Aldus Corporation). Copy read: <https://www.itu.int/itudoc/itu-t/com16/tiff-fx/docs/tiff6.pdf>
  (the ITU copy the Library of Congress lists as the basis for TIFF-FX); format description: Library of Congress,
  *TIFF, Revision 6.0* (fdd000022), <https://www.loc.gov/preservation/digital/formats/fdd/fdd000022.shtml>.
  `Engine/Imaging/TiffWriter.cs` (#2211) writes baseline little-endian TIFF from it: the "Required Fields for RGB
  Images" (ImageWidth … ResolutionUnit, Section 6), ExtraSamples (tag 338) = 2 unassociated alpha for a
  translucent frame, LZW compression (Compression 5, Section 13: ClearCode 256, EndOfInformation 257, 9- to
  12-bit codes high bit first, a ClearCode when the table is full, each strip on its own, about 8 K bytes per
  strip) and the horizontal differencing predictor (tag 317 = 2, Section 14). The reader in
  `Server.Tests/TiffWriter2211Tests.cs` follows Section 13's decoding pseudocode. Checked 2026-12-12; output
  also decoded by Pillow and Windows WIC (pixels identical to the PNG of the same render).
- <a id="paper-sizes"></a>**Paper sizes (#2085)** — Wikipedia contributors. *Paper size.* Wikipedia, revision
  oldid=1389616535, <https://en.wikipedia.org/wiki/Paper_size>. The Poster form's one-click sizes
  (`Abstractions/Imaging/PaperSizes.cs`): US Letter 8½ × 11 in (lead and the *American loose paper sizes*
  table), Tabloid 11 × 17 in (same table), and the ISO 216 A-series A4 210 × 297, A3 297 × 420, A2 420 × 594
  and A1 594 × 841 mm (A-series table). The page names ANSI/ASME Y14.1M as the US drawing-sheet standard.
  Checked 2026-12-10. The standards themselves (ISO 216, ANSI/ASME Y14.1) could not be read; see
  *Citations awaiting verification*. 18 × 24 in and 24 × 36 in are common poster sizes, not taken from a source.
- <a id="gif89a-spec"></a>**GIF89a** — CompuServe Incorporated. *Graphics Interchange Format, Version 89a*
  (Programming Reference), document date 31 July 1990. W3C-hosted copy:
  <https://www.w3.org/Graphics/GIF/spec-gif89a.txt>. The container `Engine/Imaging/GifEncoder.cs` (#68) and
  `Engine/Imaging/GifSequenceWriter.cs` (#784) write: header, logical screen descriptor, local colour tables,
  Graphic Control Extension (per-frame delay, transparency), image descriptor, image data sub-blocks and the
  0x3B trailer. Also the block walk in `Server.Tests/ImageExportAnimatedGifTests.cs` (#1353), which reads every
  frame's delay field straight from the file. Entry added 2026-12-09 (#1353): the #68 and #784 changes used the
  format without a bibliography entry. The LZW coder, median-cut quantizer, giflib rule and NETSCAPE2.0 loop
  block are listed under *Citations awaiting verification*.
- <a id="zlib-deflate-rfcs"></a>**zlib and deflate formats** — P. Deutsch, J-L. Gailly. *ZLIB Compressed Data Format
  Specification version 3.3.* RFC 1950, IETF, 1996. <https://www.rfc-editor.org/rfc/rfc1950>; P. Deutsch. *DEFLATE
  Compressed Data Format Specification version 1.3.* RFC 1951, IETF, 1996. <https://www.rfc-editor.org/rfc/rfc1951>.
  The zlib header and Adler-32 trailer `ParallelPngWriter` writes around its deflate strips, and the byte-aligned
  sync-flushed blocks that let the strips concatenate (#1640).
- <a id="pigz"></a>**pigz (parallel gzip)** — Mark Adler. <https://zlib.net/pigz/>. Compressing a stream in
  independent chunks on several threads, each ended by a sync flush so the compressed chunks concatenate into one
  deflate stream, with the checksum combined from per-chunk checksums. `ParallelPngWriter` applies the same
  technique to PNG row strips (#1640: a 4K frame in ~65 ms against SkiaSharp's ~0.7 s). No pigz code is used.
- <a id="zlib-adler32-combine"></a>**adler32_combine** — Jean-loup Gailly and Mark Adler, zlib (`adler32.c`), zlib
  licence. <https://zlib.net/>, licence <https://zlib.net/zlib_license.html>. The Adler-32 of a concatenation from
  the two parts' checksums and the second part's length; `ParallelPngWriter.Adler32Combine` is a C# rewrite of it
  (see `THIRD-PARTY-NOTICES.md`) (#1640).
- <a id="kf-kfr-format"></a>**Kalles Fraktaler location format (`.kfr`)** — Karl Runmo (Kalles Fraktaler) and
  Claude Heiland-Allen (Kalles Fraktaler 2+), AGPL-3.0. *Kalles Fraktaler 2 + Manual*, 2022-06-07 (kf-2.15.5.2),
  <https://mathr.co.uk/kf/manual.html>; source <https://code.mathr.co.uk/kalles-fraktaler-2>, read through the
  GitHub fork by **smurfix** (handle), <https://github.com/smurfix/kf2> (last push 2022-02-03), files
  `utils/kf-tile.cpp` and `fraktal_sft/fraktal_sft.cpp`, accessed 2026-11-03. What `KfrLocation` (#1615, `--kfr`
  and Explore > *Import .kfr…*) takes from them: the `Key: value` line layout; the `Re` / `Im` / `Zoom` /
  `Iterations` keys; the image height spanning 4 / zoom (pixel spacing 2·ZoomRadius / height, zoom =
  2 / ZoomRadius); the pixel → c map running the same way down the image as FF's unless `ImagPointsUp: 1`
  (the manual's kf-2.15.4 "imaginary axis points up" option); and `RotateAngle` / `StretchAngle` /
  `StretchAmount` / `Rotate` / `Ratio` as view transforms. No KF code is used. The manual's own description of the
  `.kfr` keys was not found; the key meanings above come from the source.
  **Formulas and turns (#1649, `KfrFormula`).** Read in the same fork at commit
  `a5ec69a7b94a0a648e4548f5934cf3fd2d3298a4` (2022-02-03), accessed 2026-12-26: `formula/formula.xml` and
  `formula/formula_<type>_<power>.xml` (the 137 formula numbers, names and maps; the `<reference>` iteration of each
  gave the check values in `S1649KfrFormulaTests`), `fraktal_sft/hybrid.cpp` / `hybrid_def.h` (the `HybridFormula`
  text form), `Settings.tab` (key names and defaults: `SeedR` / `SeedI`, `FactorAR` / `FactorAI`,
  `UseHybridFormula`, `BailoutRadiusPreset`), `common/matrix.cpp` (`polar_composition`: `RotateAngle`,
  `StretchAmount`). The maps are written in FF's own equation language; no KF code or file text is used.
  Who KF's own manual (`README.md`, same commit) thanks for the formulas: **laser blaster** (handle) for the Burning
  Ship; **stardust4ever** (handle) for "other fractal types"; **TheRedshiftRider** (handle), whose name nine formulas
  carry; **gerrit** (handle) for General Quadratic, Omnibrot `z^2 exp(2a/z) + c`
  (<https://fractalforums.org/f/28/t/3234>) and Polarbrot
  (<https://fractalforums.org/f/15/t/1916/msg23377#msg23377>); **Alef** and gerrit (handles) for Abs General Quadratic
  (<https://fractalforums.org/f/28/t/2653/msg13242#msg13242>); **simon.snake** (handle) for the Mothbrots;
  **Alexandre Vachon** aka **FractalAlex** and **Bruce Dawson** for Hidden Mandelbrot
  (<https://fractalforums.org/f/22/t/3576/msg22122#msg22122>); **3Dickulus** (handle) for Hidden Mandelbrot a la Cos
  (<https://fractalforums.org/f/74/t/3591/msg22215#msg22215>); Alexandre Vachon for many of the kf-2.15.5 formulas and
  the hybrid division operator; **Mr Rebooted** (handle) for Separated Perpendicular. The forum threads are cited as
  the manual gives them; they were not read. The manual does not say who first described the HPDZ Buffalo, SimonBrot,
  Simon 0139-C, Talis and quasi / partial Burning Ship variants; their names are KF's.

- **k-means in CIELAB** — Stuart P. Lloyd. *Least squares quantization in PCM.* IEEE Transactions on
  Information Theory, 1982. Underlies `PaletteBuilder.Lib`'s palette extractor and the theme editor's
  *From Image…* button.
- **Gaussian elimination with partial pivoting** — Numerical Recipes (Press et al., 3rd ed.). Used in
  the Newton calculator's polynomial-coefficient mode (roadmap).
- **Trial division and the n mod 4 classes of odd primes** — classical elementary number theory, not
  credited to a single source. *Prime Escape (Gold-Cyan)* (#1486, `PrimeEscapeGoldCyanMap`) tests each
  escape count by trial division (CPU and GPU) and splits odd primes into n ≡ 1 / n ≡ 3 (mod 4). The Color Theme
  Editor's *Prime Bands* kind (#1634, `DataDrivenPrimeBands`) uses the same test, with mod 4 / mod 6 / single classes. Prior-art
  check (2026-10-31): a web search for colouring escape-time fractals by prime iteration counts found no
  source, so no prior method is credited and no novelty is claimed.
- <a id="webber-2013"></a>**J. Beau W. Webber.** *A bi-symmetric log transformation for wide-range data.*
  Measurement Science and Technology 24 (2), 027001, 2013 (online 2012-12-21). DOI
  [10.1088/0957-0233/24/2/027001](https://doi.org/10.1088/0957-0233/24/2/027001), record checked on Crossref
  2026-12-26; the article itself was not read. The *Physical* relief height source (#2282,
  `Engine/Rendering/Lighting/PhysicalHeight.cs`) compresses a potential on both sides of its reference level with
  this transform, sign(u)·log(1 + |u|); the Sqrt curve beside it is the same idea with a square root (FF's own
  choice). The potentials are the ones the physics families already use and credit
  ([Nagler 2004](#nagler-2004) and the entries near it).
- **Prime-counting function π(n)** — classical, not credited to a single source. The *PrimeTerrace* relief height
  source (#1489, `ReliefHeightField.BuildPrimeTerrace`) uses π of each pixel's escape count as terrace height, so
  treads are as wide as prime gaps, plus a ramp from FF's existing distance-estimate height source (#1029).
  Prior-art check (2026-11-01, one web search): related work found, none combining the two — escape-time heightfields
  such as SideFX's Houdini *Heightfields and terrains* Mandelbrot page
  (<https://www.sidefx.com/docs/houdini/heightfields/mandelbrot.html>) and the Fractal Forums thread *3d heightfield
  rendering* (<https://www.fractalforums.com/3d-fractal-generation/3d-heightfield-rendering>), and prime-data terrains
  not tied to fractals (*Prime Terrain Visualizations*, <https://fractal-core-c96.pages.dev/visualizations.html>).
  Titles and URLs are from the search listing; the pages were not read in full and their authors are not checked
  (see [Citations awaiting verification](#citations-awaiting-verification)). No novelty is claimed.
- **Visible lattice points (gcd(i, j) = 1) and Euclid's algorithm** — classical elementary number theory,
  not credited to a single source. The *Coprime moiré* post layer (#1488, `CoprimeMoire`) lights the
  lattice points with gcd(|i|, |j|) = 1 (or a chosen gcd condition) and blends that mask over the frame.
  Related prior art: coprime-grid plots such as the CPAN module *Math::PlanePath::CoprimeColumns*
  (release author handle KRYDE), <https://metacpan.org/pod/Math::PlanePath::CoprimeColumns>, which walks
  the coprime points column by column. Prior-art check (2026-10-31): a web search found no coprime-lattice
  moiré used as an image post-effect; no novelty is claimed for the coprime grid itself.
- **Smoothstep / quintic Hermite interpolation** — Ken Perlin. *Improving noise.* SIGGRAPH 2002.
  Used for the slideshow cross-fade and the video-zoom easing curve.
- **Persistent threads** — Timo Aila, Samuli Laine. *Understanding the Efficiency of Ray Traversal on
  GPUs.* High-Performance Graphics 2009, pp. 145–149.
  <https://research.nvidia.com/publication/understanding-efficiency-ray-traversal-gpus> (Eurographics
  Digital Library: <https://diglib.eg.org/handle/10.2312/EGGH.HPG09.145-150>). A fixed pool of GPU
  threads that fetch work from a global counter instead of one thread per item — the idea the GPU
  escape-time kernels' wavefront schedule follows (#1340, `MandelbrotKernelSource.WaveFetch`), and why
  #1394 part 1 runs a sparse solid-region pass in it (the threads pull only marked pixels). Credit added
  with #1394; the attribution of the technique to this paper is to be confirmed against its text (see
  [Citations awaiting verification](#citations-awaiting-verification)).

<a id="amanatides-woo-1987"></a>

- **Voxel / grid traversal** — John Amanatides, Andrew Woo. *A Fast Voxel Traversal Algorithm for Ray
  Tracing.* Eurographics 1987 Technical Papers, Eurographics Association, 1987. doi:10.2312/egtp.19871000,
  <https://diglib.eg.org/handle/10.2312/egtp19871000>. Authors, title, year, venue and DOI checked
  against the Eurographics Digital Library record; the page range was not confirmed and is left out. The
  2D form of its cell walk splats each Billiard Rays path segment into the density grid, giving every
  pixel the exact length inside it (`BilliardRaysCalculator.Splat`, #1506).

<a id="liang-barsky-1984"></a>

- **Line clipping** — You-Dong Liang, Brian A. Barsky. *A New Concept and Method for Line Clipping.*
  ACM Transactions on Graphics 3(1), 1–22, 1984. doi:10.1145/357332.357333 (details checked against
  DBLP). Its parametric clip trims each Billiard Rays segment to the row band being rasterised before the
  cell walk (`BilliardRaysCalculator.Clip`, #1506).

<a id="okabe-ito-cud"></a>

- **Okabe–Ito colour-blind-safe palette** — Masataka Okabe, Kei Ito. *Color Universal Design (CUD): How
  to make figures and presentations that are friendly to Colorblind people.* J*FLY, first version 2002,
  later revised. <https://jfly.uni-koeln.de/color/>. Authors, title and URL checked; the revision date of
  the current page was not confirmed. The eight-colour set already used for Billiard gate colours
  (`BilliardRaysCalculator`, #1507; credit added with the Math Plane plan, which also defaults its object
  colours to it, MathPlane-DesignPlan.md §4). #1553: the Math Plane phase-portrait colour wheel blends six
  of these colours in a cycle (`MathPlaneComplexMap.PhaseStops`). The wheel is FF's own construction from
  the palette; it is not a cyclic map published by Okabe and Ito. #2023: the Cosmic Web D(r) inset
  draws its measured curve in orange, the D = 3 line in sky blue and the model D in bluish green
  (`CosmicWebCalculator.Dimension.cs`).

<a id="lorensen-cline-marching-cubes"></a>

- **Marching cubes / marching squares** — William E. Lorensen, Harvey E. Cline. *Marching Cubes: A High
  Resolution 3D Surface Construction Algorithm.* ACM SIGGRAPH Computer Graphics 21(4), 163–169, 1987
  (SIGGRAPH '87). Authors, title, venue, volume and pages checked against the paper's PDF and
  bibliographic records; the DOI is given two ways across records (10.1145/37402.37422 vs
  10.1145/37401.37422) and is left out until checked against the ACM Digital Library. Marching squares is
  the 2D form (overview: <https://en.wikipedia.org/wiki/Marching_squares>, which names no original
  paper for the 2D variant). Used for implicit curves `F(x, y) = 0` in the Math Plane render mode
  (`Abstractions/Models/MathPlaneImplicitSampler.cs`, #1551; design `Docs/Technical/MathPlane-DesignPlan.md`
  §3.4). Saddle cells are resolved by the cell-centre value, and edge crossings are found by bisection so
  that poles can be rejected. Both are FF's choices, not taken from the paper.
  Also used for implicit surfaces `F(x, y, z) = 0` in Math Plane 3D (#1717,
  `Engine/Calculators/MathPlane3DImplicitMesher.cs`; design `Docs/Technical/MathPlane3D-DesignPlan.md`
  §3.5), with the lookup tables of [Bourke's write-up](#bourke-polygonise). Rejecting poles by bisection
  carries over from the 2D sampler and is FF's choice, not the paper's.

<a id="bourke-polygonise"></a>

- **Marching-cubes lookup tables** — Paul Bourke. *Polygonising a scalar field (Marching Cubes).*
  <https://paulbourke.net/geometry/polygonise/>, May 1994. The page says its tables are "Based on tables
  by Cory Gene Bloyd". It states no licence for its code (page read 2026-11-11). FF's `EdgeTable` /
  `TriTable` in `Engine/Export/UserBulbMeshExporter.cs` are in this layout: corner order, edge numbering
  and the 256-entry tables. They were already used by the S9 mesh export, which named "Paul Bourke layout"
  in code comments without a bibliography entry. #1717 adds the credit when Math Plane 3D's implicit
  surfaces reuse them.

<a id="khronos-gltf-2"></a>

- **glTF 2.0 mesh format** — The Khronos 3D Formats Working Group. *glTF 2.0 Specification*, version 2.0.1,
  The Khronos Group, 2021-10-11. <https://registry.khronos.org/glTF/specs/2.0/glTF-2.0.html>. The
  specification is © 2013-2021 The Khronos Group Inc. Khronos grants a conditional licence to use and
  reproduce it unmodified (page read 2026-11-12). FF's `Engine/Export/GltfMeshWriter.cs` (S9.4, #391) writes
  the format: .glb / .gltf, POSITION / NORMAL / COLOR_0 accessors and a metallic-roughness material.
  `GltfMeshReader` reads it back in tests. The S9 writer had no bibliography entry until #1718.
  - For #1718 (Math Plane 3D mesh export), FF follows the spec's axes: "glTF defines +Y as up, +Z as
    forward, and -X as right" (right-handed). Scene points (x, y, z) with z up are therefore written as
    (x, z, -y).
  - The S9 fractal exporters still write their own axes unchanged.

<a id="loc-stl-binary"></a>

- **Binary STL format** — Library of Congress, Sustainability of Digital Formats. *STL (STereoLithography)
  File Format, Binary*, format description fdd000505, last updated 2025-02-27.
  <https://www.loc.gov/preservation/digital/formats/fdd/fdd000505.shtml>.
  - The description credits the format to Charles Hull of 3D Systems, Inc. It was introduced in the late
    1980s and documented in 3D Systems' *StereoLithography Interface Specification* (1988; the page also
    lists October 1989). The page's authors could not locate that original document, and FF has not seen
    it either.
  - Layout:
    - an 80-byte header;
    - a little-endian uint32 triangle count;
    - for each triangle, a float32 normal, three float32 vertices and a uint16 attribute count.
  - FF's binary STL writers (`UserBulbMeshExporter.WriteStlBinary`, shared by the Math Plane 3D export
    #1718; the relief and QR-tile writers) and `StlMeshReader` use this layout. They had no bibliography
    entry until #1718.

<a id="catmull-zbuffer"></a>

- **Z-buffer (depth buffer)** — Edwin Earl Catmull. *A Subdivision Algorithm for Computer Display of
  Curved Surfaces.* PhD dissertation, University of Utah, 1974. A University of Utah technical report
  with the same title is catalogued as CSTD-74-006 (December 1974). Records:
  <https://collections.lib.utah.edu/details?id=2111909>, <https://collections.lib.utah.edu/details?id=712681>.
  The z-buffer is usually credited to this thesis. Wolfgang Straßer described it independently the same year
  (see *Citations awaiting verification*). Planned for the opaque pass of the Math Plane 3D CPU renderer
  (#1556, `Docs/Technical/MathPlane3D-DesignPlan.md` §3.3). The catalogue records checked here describe
  the thesis's patch subdivision. The z-buffer attribution comes from secondary histories and was not
  read in the thesis itself.

<a id="newell-depth-sort"></a>

- **Depth sort (painter's algorithm)** — M. E. Newell, R. G. Newell, T. L. Sancha. *A solution to the
  hidden surface problem.* Proceedings of the ACM Annual Conference (ACM '72), vol. 1, pp. 443–450, 1972.
  doi:10.1145/800193.569954. Sorts faces by depth and draws far to near, splitting faces that intersect or
  overlap cyclically. Planned for the back-to-front order of the translucent pass in Math Plane 3D (#1556,
  `MathPlane3D-DesignPlan.md` §3.3). FF sorts by centroid and does **not** split faces, accepting the
  artefact the paper's splitting removes.

<a id="gouraud-shading"></a>

- **Gouraud shading** — Henri Gouraud. *Continuous Shading of Curved Surfaces.* IEEE Transactions on
  Computers C-20(6), 623–629, June 1971. doi:10.1109/T-C.1971.223313. Shades a polygon approximation of a
  curved surface so the shade has no breaks across polygon edges: intensities are computed at the
  vertices (from normals averaged over the adjacent polygons) and interpolated across each polygon. Used
  for the smooth surface shading of Math Plane 3D (#1714, `Engine/Calculators/MathPlane3DCalculator.cs`,
  `MathPlane3DCalculator.AddSurface` / `Scan`). FF interpolates linearly in screen space, not
  perspective-correctly.

<a id="sutherland-hodgman-clipping"></a>

- **Polygon clipping** — Ivan E. Sutherland, Gary W. Hodgman. *Reentrant Polygon Clipping.*
  Communications of the ACM 17(1), 32–42, January 1974. doi:10.1145/360767.360802. Clips a polygon
  against one plane at a time, emitting kept vertices and edge crossings. Math Plane 3D clips each
  triangle against the near plane only, giving 0, 1 or 2 triangles (#1714,
  `MathPlane3DCalculator.AddWorld`).

<a id="lambert-cosine-law"></a>

- **Lambert's cosine law (diffuse reflection)** — Johann Heinrich Lambert. *Photometria sive de mensura
  et gradibus luminis, colorum et umbrae.* Augsburg (Eberhard Klett), 1760. A perfectly diffuse surface
  appears with brightness proportional to the cosine of the angle between its normal and the light.
  Math Plane 3D shades arrowheads and surfaces with this term (two-sided, plus an ambient floor;
  #1713, #1714, `MathPlane3DCalculator.Lambert`). Wikipedia: <https://en.wikipedia.org/wiki/Photometria>.

<a id="higham-polar-decomposition"></a>

- **Polar decomposition** — Nicholas J. Higham. *Computing the Polar Decomposition—with Applications.*
  SIAM Journal on Scientific and Statistical Computing 7(4), 1160–1174, 1986. doi:10.1137/0907079.
  Free copy: MIMS EPrint 2007.9, <https://eprints.maths.manchester.ac.uk/694/>. A quadratically
  convergent Newton method for the polar decomposition of a full-rank matrix. Planned for the polar
  `t`-interpolation of 3×3 maps in Math Plane 3D, `M = R·S` (#1556, `MathPlane3D-DesignPlan.md` §3.4).
  The 2D Math Plane uses a closed form instead. Used since #1715:
  `Abstractions/Models/MathPlane3DMap.cs` (`PolarDecompose`) runs the unscaled iteration
  X ← ½ (X + X⁻ᵀ) from X₀ = M and takes S = sym(Rᵀ M); the paper's acceleration (scaling) is not used.

<a id="shoemake-slerp"></a>

- **Quaternion slerp** — Ken Shoemake. *Animating rotation with quaternion curves.* ACM SIGGRAPH
  Computer Graphics 19(3), 245–254, 1985 (SIGGRAPH '85). The DOI is given as 10.1145/325165.325242 in
  most records; one record gives 10.1145/325334.325242. Not checked against the ACM Digital Library.
  SIGGRAPH history record: <https://history.siggraph.org/?p=107413>. Planned for interpolating the
  rotation factor R from the identity in Math Plane 3D's polar `t` (#1556, `MathPlane3D-DesignPlan.md`
  §3.4). Used since #1715: `MathPlaneQuat.Slerp` in `Abstractions/Models/MathPlane3DMap.cs`
  (sin((1 − t)θ) a + sin(tθ) b) / sin θ along the shorter arc. The matrix-to-quaternion conversion
  there is FF's own inversion of the quaternion's rotation matrix, not taken from the paper.

<a id="wegert-visual-complex-functions"></a>

- **Phase portraits of complex functions** — Elias Wegert. *Visual Complex Functions: An Introduction
  with Phase Portraits.* Birkhäuser, 2012. doi:10.1007/978-3-0348-0180-5,
  <https://link.springer.com/doi/10.1007/978-3-0348-0180-5>. Used for the phase-portrait background
  (colour each point z by `arg f(z)`) under the Math Plane's complex maps (`scene phase on|contours`,
  `Abstractions/Models/MathPlaneComplexMap.cs`, #1553; MathPlane-DesignPlan.md §3.4). The colour wheel and
  the `contours` brightness steps where |f| crosses a power of 2 are FF's choices; they are not claimed
  to reproduce the book's colour scheme. #1592: the same idea (hue = phase, brightness = modulus) for the
  wave views' *Domain* colouring (Julibrot Pair `PathInterferenceDomain`, Slit Cascade and Talbot Carpet
  *Domain*), on FF's own colour-blind-safe Phase Wheel. #1598: the *enhanced* phase portraits' contour
  lines (lines of constant phase at fixed steps of the argument, and modulus lines where |f| roughly
  doubles) as an option over those three Domain views (`Engine/Calculators/DomainContours.cs`). That the
  book uses phase and modulus contours ("enhanced phase portraits") is confirmed here only through a
  secondary source, J. C. Ponce Campuzano, *Complex Analysis — A Visual and Interactive Introduction*,
  §3.4 "Domain coloring" (LibreTexts,
  <https://math.libretexts.org/Bookshelves/Analysis/Complex_Analysis_-_A_Visual_and_Interactive_Introduction_(Ponce_Campuzano)/03%3A_Chapter_3/3.04%3A_Domain_coloring>;
  edition year not confirmed); the book's own text was not checked. FF's lines (every 1/n turn of
  phase and at exact powers of 2 of |A|, one pixel wide where a pixel's band differs from its right
  or lower neighbour, drawn by dimming the wheel's lightness) are FF's choices.

<a id="cobweb-plot"></a>

- **Cobweb plot** — the standard graphical iteration of a real map `x → f(x)` against `y = x`. Overview:
  <https://en.wikipedia.org/wiki/Cobweb_plot>; no single originating source is credited here. Used for
  the Math Plane cobweb diagram (scene `cobweb x0 [N] ["f(x)"]`, default `x² + c`;
  `Abstractions/Models/MathPlaneDynamics.cs`, #1554; MathPlane-DesignPlan.md §3.6).

<a id="shell-quoting"></a>

- **Shell quoting rules** — the Command panel quotes each argument for the chosen shell
  (`Abstractions/Cli/ShellQuoting.cs`, #999) and, since #2086, splits a pasted command line back
  into arguments by the same rules (`Abstractions/Cli/CommandLineSplitter.cs`, round-trip tested):
  - Microsoft Learn. *`main` function and command-line arguments (C++)*, section "Parsing C++
    command-line arguments". <https://learn.microsoft.com/en-us/cpp/cpp/main-function-command-line-args>.
    The C runtime argv rules cmd hands its arguments to: 2n backslashes before a double quote give n
    backslashes and the quote opens or closes quoting, 2n + 1 give n backslashes and a literal quote,
    and `""` inside a quoted region is a literal quote. Page checked 2026-12-10; no individual author
    or date shown.
  - Microsoft Learn. *about_Quoting_Rules* (PowerShell), sections "Single-quoted strings",
    "Double-quoted strings" and "Including quote characters in a string".
    <https://learn.microsoft.com/en-us/powershell/module/microsoft.powershell.core/about/about_quoting_rules>.
    Single-quoted strings are literal with `''` for a quote; the backtick escapes inside double
    quotes; `""` inside double quotes is a quote. Page checked 2026-12-10; no individual author shown.
  - IEEE and The Open Group. *The Open Group Base Specifications Issue 7, 2018 edition* (IEEE Std
    1003.1-2017, POSIX.1-2017), Shell Command Language §2.2 "Quoting" (2.2.1 Escape Character,
    2.2.2 Single-Quotes, 2.2.3 Double-Quotes).
    <https://pubs.opengroup.org/onlinepubs/9699919799/utilities/V3_chap02.html>. The bash rules:
    a bare backslash escapes one character, single quotes are fully literal, and inside double quotes
    a backslash escapes only `$`, `` ` ``, `"`, `\` and newline. (The page notes a newer edition
    exists; FF follows the rules above, which it was checked against.)
  - Since #1672 the Command builder also writes an environment prefix that sets the rendering
    `FF_*` switches for the run (`Abstractions/Cli/EnvPrefix.cs`), and reads it back from a pasted
    command:
    - POSIX.1-2017 (same page as above), §2.9.1 "Simple Commands": variable assignments before
      the command name "shall be exported for the execution environment of the command" (when the
      name is not a special built-in or function). The bash form `FF_X=1 ./FracturingFog --batch …`.
      Read 2026-12-21 through a fetch tool.
    - Microsoft Learn. *about_Environment_Variables* (PowerShell), section "Use the variable syntax".
      <https://learn.microsoft.com/en-us/powershell/module/microsoft.powershell.core/about/about_environment_variables>.
      `$Env:<variable-name> = "<new-value>"` sets a variable for the session; the PowerShell form
      `$env:FF_X='1'; FracturingFog.exe --batch …`. Read 2026-12-21 through a fetch tool (the 7.6
      version of the page); no individual author shown.
    - Microsoft Learn. *set* (Windows commands).
      <https://learn.microsoft.com/en-us/windows-server/administration/windows-commands/set_1>.
      Syntax `set [<variable>=[<string>]]`. The page does not show the quoted `set "N=V"` form or
      `&&` chaining that FF writes (`set "FF_X=1" && FracturingFog.exe --batch …`); that form was
      checked on Windows 11 on 2026-12-21 (the child process received the value with no trailing
      space). Read 2026-12-21 through a fetch tool; no individual author shown.
- <a id="multiplicative-hashing"></a>**Multiplicative (Fibonacci) hashing** — Wikipedia contributors. *Hash function*,
  sections "Multiplicative hashing" and "Fibonacci hashing". Wikipedia, revision oldid=1384559204,
  <https://en.wikipedia.org/w/index.php?title=Hash_function&oldid=1384559204>, read 2026-12-19. Those two
  sections were read through a fetch tool's summary, not word for word. They give the hash
  ⌊(aK mod W) / (W/M)⌋, which for W = 2^w and M = 2^m is a multiply and a right shift (the top m bits of the
  product), and for Fibonacci hashing the multiplier 2^w/φ (φ the golden ratio), 0x9E3779B9 for 32-bit
  words. No inline source is cited for the multiplier there. FF uses it in the #2296 step counter
  (`MandelbrotKernelSource` HlslEntry): each pixel's steps go into slot `(idx * 2654435761) >> 24` of 256, so
  the 32 lanes of a warp land on different slots. 2654435761 is 0x9E3779B1, eight below the article's
  constant; FF already used the same constant in `TiffWriter`, `FlameRenderer` and several probes and tests.
  The credit commonly given to Knuth is listed under [Citations awaiting verification](#citations-awaiting-verification).
- <a id="jarzynski-olano-pcg4d"></a>**Mark Jarzynski, Marc Olano.** *Hash Functions for GPU Rendering.* Journal of
  Computer Graphics Techniques (JCGT) 9(3), 20–38, 2020, ISSN 2331-7418.
  <http://jcgt.org/published/0009/03/02/>. Read in full 2026-12-25 (the text is under CC BY-ND 3.0). Their pcg4d
  (section 6.1), a reversible map of four 32-bit words, is the mixing step of the equation language's `hash` and
  `rand` (#2128, `Equations/SeededHash.cs`), and the one hash the later random features of the equation language
  use. They compare it with other hashes on speed and on TestU01, and call pcg3d and pcg4d a good default. FF's own
  part is how a `double` becomes words and how several arguments are chained. They credit the design to
  O'Neill's PCG (next entry) and to generalised Feistel ciphers.
- <a id="oneill-pcg-2014"></a>**M. E. O'Neill.** *PCG: A family of simple fast space-efficient statistically good
  algorithms for random number generation.* Technical report HMC-CS-2014-0905, Harvey Mudd College, 2014.
  <https://www.cs.hmc.edu/tr/hmc-cs-2014-0905.pdf>. Details as cited by Jarzynski & Olano (previous entry); the
  report itself was not opened. The model for pcg4d. The Buddhabrot samplers also draw from a 32-bit PCG stream
  (`Rendering.D3D/BuddhaKernelSource.cs`, `Engine/Interefaces/BuddhaUniformSampler.cs`; uncredited until #2128).
- <a id="draves-flame"></a>**Scott Draves, Erik Reckase.** *The Fractal Flame Algorithm.* September 2003, last
  revised November 2008. <https://flam3.com/flame_draves.pdf>. Title page, abstract and section headings read
  2026-12-25; the paper names no journal or other venue. The log-density display with gamma (alpha = log hits /
  log max hits, colour x alpha^(1/gamma)) that `FlameRenderer` and the Cosmic Web Depth colouring (#2021) use.
  Also named as the older idea behind the Samples setting of a random User Equation (#2129,
  `Engine/Rendering/EscapeRuns.cs`): many random orbits averaged into one picture. A flame map may also be a user
  equation (#2130), in the paper's sense a variation of one's own.
- <a id="welford-1962"></a>**B. P. Welford.** *Note on a Method for Calculating Corrected Sums of Squares and
  Products.* Technometrics 4(3), 419–420, August 1962. <https://doi.org/10.1080/00401706.1962.10490022>. Details
  from the Crossref record, 2026-12-25; the paper itself was not read. The running mean and variance of a pixel's
  runs in `Engine/Rendering/EscapeRuns.cs` (#2129).
- <a id="windows-high-resolution-timer"></a>**Windows high-resolution waitable timer** — how the D3D11 deep
  kernels wait for a row band without idling the GPU (`Rendering.D3D/ShortSleep.cs`, #2206). Pages read
  2026-12-24 through a fetch tool's summary; no bylines:
  - Microsoft Learn. *CreateWaitableTimerExW function (synchapi.h)*.
    <https://learn.microsoft.com/en-us/windows/win32/api/synchapi/nf-synchapi-createwaitabletimerexw>. The flag
    `CREATE_WAITABLE_TIMER_HIGH_RESOLUTION` (0x00000002) creates a high-resolution timer, for time-critical
    waits that can't take a delay of a few milliseconds; supported from Windows 10, version 1803. Page dated
    2024-11-20.
  - Microsoft Learn. *Sleep function (synchapi.h)*.
    <https://learn.microsoft.com/en-us/windows/win32/api/synchapi/nf-synchapi-sleep>. A sleep's length depends
    on the system clock's tick: between one and two ticks asked for may last anywhere between one and two. The
    page gives no tick length; the ~15.6 ms FF's comments name was measured here (`--deephostprobe`). Page
    dated 2025-08-27.
  - Microsoft Learn. *timeBeginPeriod function (timeapi.h)*.
    <https://learn.microsoft.com/en-us/windows/win32/api/timeapi/nf-timeapi-timebeginperiod>. The alternative not
    used: it raises the calling process's timer resolution (every process's before Windows 10, version 2004),
    and Windows 11 doesn't guarantee it to a process whose windows are hidden or minimised. Page dated
    2024-02-22.
- <a id="windows-tdr"></a>**Windows GPU timeout detection and recovery (TDR)** — the ~2 s watchdog the shallow
  and deep GPU kernels split their frames into row bands for (#1334, #1481), and that the #2296 band budget
  keeps inside: TargetBandMs (100 ms) for a band of all-at-cap pixels, and MaxFloorBandMs (500 ms, a quarter of
  it) for a calibrated shader's floor (`Engine/Interefaces/ShallowBandBudget.cs`):
  - Microsoft Learn. *WDDM Support for Timeout Detection and Recovery (TDR)*, section "Timeout detection in
    WDDM". <https://learn.microsoft.com/en-us/windows-hardware/drivers/display/timeout-detection-and-recovery>.
    States that the default timeout period in Windows is two seconds (the wait on the GPU preempt operation).
    Page read 2026-12-19 through a fetch tool's summary; no byline; page metadata dated 2025-11-07.
  - Microsoft Learn. *Testing and Debugging TDR During Driver Development*, section "TdrDelay".
    <https://learn.microsoft.com/en-us/windows-hardware/drivers/display/tdr-registry-keys>. The `TdrDelay`
    registry value (REG_DWORD, seconds), effectively the timeout threshold, defaults to 2 seconds; the page
    says these keys are for driver development, not for end users to change. Page read 2026-12-19 through a
    fetch tool's summary; no byline; page metadata dated 2025-11-07.
  The codebase called it "the ~2 s OS watchdog" from #1481 on without a citation; this entry adds the source
  (2026-12-19, #2296 calibration follow-up).

  #2302 (2026-12-20) — the band target per device. The TDR page above also says the preempt operation's wait
  is the actual TDR timeout: a task the GPU can neither complete nor preempt within it is diagnosed as a
  frozen GPU. FF infers from this that a device whose compute work the OS can preempt part-way through a
  dispatch need not keep its bands far under the timeout, and gives such a device (instruction-boundary
  compute preemption) a 1000 ms band target, half the timeout in case the preemption does not happen; every
  other device keeps 100 ms. That inference is FF's: none of the pages below says that fine-grained
  preemption avoids a TDR. Pages read 2026-12-20 through a fetch tool's summary; no bylines:
  - Microsoft Learn. *GPU Preemption* (Windows drivers).
    <https://learn.microsoft.com/en-us/windows-hardware/drivers/display/gpu-preemption>. The preemption model
    updated in Windows 8 (WDDM 1.2): mid-DMA-buffer preemption, preemption requests sent to the GPU before a
    TDR starts, and, when long-running packets can't be preempted, delayed Desktop Window Manager work and
    repeated TDR resets. Page metadata dated 2025-07-18.
  - Microsoft Learn. *DXGI_COMPUTE_PREEMPTION_GRANULARITY enumeration (dxgi1_2.h)*.
    <https://learn.microsoft.com/en-us/windows/win32/api/dxgi1_2/ne-dxgi1_2-dxgi_compute_preemption_granularity>.
    Values 0 DMA buffer (a compute packet), 1 dispatch, 2 thread group, 3 thread, 4 instruction boundary;
    read through IDXGIAdapter2::GetDesc2. FF's `ShallowBandBudget.Preempt*` constants and `TargetFor`, and
    `--gpuinfo`. Page metadata dated 2024-02-22.
  - Microsoft Learn. *DXGI_GRAPHICS_PREEMPTION_GRANULARITY enumeration (dxgi1_2.h)*.
    <https://learn.microsoft.com/en-us/windows/win32/api/dxgi1_2/ne-dxgi1_2-dxgi_graphics_preemption_granularity>.
    Values 0 DMA buffer, 1 primitive, 2 triangle, 3 pixel, 4 instruction boundary; `--gpuinfo` prints them.
    Page metadata dated 2024-02-22.
  - Microsoft Learn. *DXGI_ADAPTER_DESC2 structure (dxgi1_2.h)*.
    <https://learn.microsoft.com/en-us/windows/win32/api/dxgi1_2/ns-dxgi1_2-dxgi_adapter_desc2>. Its
    GraphicsPreemptionGranularity and ComputePreemptionGranularity members, filled by IDXGIAdapter2::GetDesc2
    (Windows 8 and Platform Update for Windows 7 on). `D3DAdapters.List`, `MandelbrotGpuKernel.ComputePreemption`.
    Page metadata dated 2024-02-22.
  The Vulkan kernel finds its DXGI adapter by LUID: [Vulkan reference page, VkPhysicalDeviceIDProperties](#vulkan-physical-device-id).
  Spike result (2026-12-20, PR #2304): the RTX 5080 reports compute preemption at dispatch granularity and the
  GT 710 at DMA buffer, so both keep 100 ms and the 5080's band tails remain. Two directions are parked in
  `Docs/Technical/Idea-Parking-Lot.md` ("Overlapping shallow bands", "Resumable shallow bands"). For the D3D12
  side of the first:
  - Microsoft Learn. *Using Resource Barriers to Synchronize Resource States in Direct3D 12* (Win32 apps).
    <https://learn.microsoft.com/en-us/windows/win32/direct3d12/using-resource-barriers-to-synchronize-resource-states-in-direct3d-12>.
    A UAV barrier makes all UAV accesses to a resource complete before later ones begin, and none is needed
    between two dispatches that write the same UAV if the app knows the accesses may run in any order. Its only
    Direct3D 11 sentence says D3D11 drivers tracked resource state in the background; it does not say that
    D3D11 orders UAV writes between dispatches, and no page read for #2302 says so. Read 2026-12-20 through a
    fetch tool's summary; no byline; page metadata dated 2025-11-17.

- <a id="dean-ghemawat-2004"></a>**Jeffrey Dean, Sanjay Ghemawat (Google, Inc.).** *MapReduce: Simplified Data
  Processing on Large Clusters.* 6th Symposium on Operating Systems Design and Implementation (OSDI '04),
  San Francisco, CA, USENIX Association, 2004.
  <https://www.usenix.org/conference/osdi-04/mapreduce-simplified-data-processing-large-clusters> (landing page);
  HTML full text <http://usenix.org/publications/library/proceedings/osdi04/tech/full_papers/dean/dean_html/index.html>,
  section 3.6 "Backup Tasks": near the end of an operation the master schedules duplicate executions of the
  tasks still in progress, and whichever copy finishes first is used. Live cluster mode (#2200,
  `Client/LiveCluster/LiveClusterFrameRunner.cs`) does the same for a live frame's tiles: once this machine has
  no tile of its own, no failed tile and no unclaimed tile left, it also renders the tiles still in a worker's
  hands, the first copy is drawn and the other is dropped (a worker copy that lands first cancels the local
  render). Read 2026-12-22 through a fetch tool: the landing page and the HTML text of section 3.6; the PDF
  (<https://www.usenix.org/legacy/event/osdi04/tech/full_papers/dean/dean.pdf>) could not be read as text, so
  the HTML was not checked against it.

### Scene Engine — camera splines, motion blur, cinematic moves

<a id="catmull-rom"></a>

- **Catmull-Rom splines** — Edwin Catmull, Raphael Rom. *A class of local interpolating splines.*
  In *Computer Aided Geometric Design*, Academic Press, 1974. The C¹-continuous interpolating spline
  the camera track uses by default — a curve that passes through every keyframe with tangents derived
  from the neighbouring keys. Used in `CameraTrack.Evaluate` and `SceneGlobalTrack.Evaluate`.
- **Cubic Hermite interpolation / smoothstep** — see the Perlin entry above. The Bezier interpolation
  mode and the per-key `EaseInOut` reparametrisation both reduce to smoothstep
  ($u^2(3-2u)$, a cubic Hermite with zero endpoint tangents).
- **Accumulation motion blur & shutter angle** — Rob Cook, Loren Carpenter, Edwin Catmull.
  *The Reyes image rendering architecture.* SIGGRAPH 1987. Distributes samples across the open-shutter
  interval and averages them; the offline scene renderer's `--motion-blur` sub-frame averaging is the
  same box-filter-over-the-shutter idea. Shutter *fraction* here is the film "shutter angle" expressed
  as a fraction of the frame interval (0.5 ≈ a 180° shutter).
- **Dolly zoom (the "Vertigo" / Hitchcock effect)** — coined in Alfred Hitchcock's *Vertigo* (1958),
  achieved by dollying the camera while zooming the opposite way. The orbit camera exposes *distance*
  (dolly) directly; a true field-of-view zoom track is future work (see the roadmap).
  #2077 adds a per-key field of view (`CameraState.Fov`), so a dolly zoom is now a camera track whose
  distance and field of view move in opposite directions.
- **Scene camera pose, Dive and Fly-through, distance-aware detail (#2077)** — FF's own combination of
  standard pieces; nothing here is claimed as new. The pose is the usual look-at camera (position,
  target, roll, field of view) stored in orbit form (`Abstractions/Render/CameraPose.cs`). Dive blends
  log(distance), the log-distance easing of FF's slideshow camera-fly legs (#93) — the constant zoom
  rate long used for fractal zoom animations; its Catmull-Rom end keys are extrapolated in a straight
  line instead of duplicated (a common spline end condition). Distance-aware detail scales the sphere
  tracing hit threshold (Hart, *Sphere tracing*, above) by the distance estimate at the camera
  (`Engine/Calculators/CameraPoseRig.cs`), in the spirit of the distance-scaled thresholds common in
  DE renderers. Primary sources for the last three practices are listed under *Citations awaiting
  verification*.
  #2187 carries the same pieces to the Relief 3D camera (`HeightfieldRaymarch2D.BuildObliqueCamera`,
  `CameraParamBinding.ApplyReliefTrack`): an orbit centre and roll on its look-at camera, Dive as the
  same log-distance blend, Fly-through in the relief's world, and the hit threshold scaled by the
  camera's distance to the terrain's bounding box (the height field has no distance estimate). No new
  source.
- **Reinhard tone mapping** — Erik Reinhard, Michael Stark, Peter Shirley, James Ferwerda.
  *Photographic tone reproduction for digital images.* SIGGRAPH 2002. The `Reinhard` /
  `ReinhardExtended` per-shot tone-map operators.
- **ACES filmic tone mapping** — Academy Color Encoding System, AMPAS. The `ACES` per-shot tone-map
  operator's filmic curve, via two published fits: **Krzysztof Narkowicz**, *ACES Filmic Tone Mapping
  Curve*, 2015 (<https://knarkowicz.wordpress.com/2016/01/06/aces-filmic-tone-mapping-curve/>; the
  `AcesFilmic` view transform), and **Stephen Hill**'s RRT+ODT fit, 2017, in Matt Pettineo's
  BakingLab (<https://github.com/TheRealMJP/BakingLab>; the lighting `Aces` operator).
<a id="nice-numbers"></a>
- **"Nice" axis steps (1-2-5)** — Paul S. Heckbert. *Nice Numbers for Graph Labels.* In
  *Graphics Gems* (ed. Andrew S. Glassner), Academic Press, 1990. Picking axis ticks from the
  1, 2, 5 × 10ⁿ ladder. The Scene Editor timeline's ruler (#2078,
  `UI.Avalonia/Controls/SceneTimeline/TimelineScale.TickStep`) uses that ladder in a simpler form:
  the smallest 1-2-5 step whose ticks are at least a set number of pixels apart, with 15 / 30 / 60 s
  steps added so minute marks read as whole minutes. The camera path editor's grids (#2079,
  `UI.Avalonia/Controls/CameraPathEditor/CameraPathViews.cs`, `NiceStep`) round to the same ladder,
  and so does the Animation Editor's motion chart (#2080,
  `UI.Avalonia/Controls/AnimationEditor/AnimationEditorControls.cs`, `AnimationCurvesView.NiceStep`).
  Page numbers are not checked here.
<a id="rdp"></a>
- **Polyline simplification (Ramer–Douglas–Peucker)** — Urs Ramer, *An iterative procedure for the
  polygonal approximation of plane curves*, Computer Graphics and Image Processing, 1972; and
  David H. Douglas, Thomas K. Peucker, *Algorithms for the reduction of the number of points
  required to represent a digitized line or its caricature*, The Canadian Cartographer, 1973.
  Keep the point farthest from the chord when it is beyond a tolerance, and recurse on both halves.
  `Abstractions/Render/CameraPathFit.cs` (#1056) simplifies a drawn camera path to its keys this
  way; the camera path editor (#2079) keeps it for paths drawn in its top view. Volume and page
  numbers are not checked here (see *Citations awaiting verification*).

<a id="safe-area"></a>
- **Safe areas (action-safe and title-safe)** — the broadcast convention of keeping action inside
  about 90 % and titles inside about 80 % of the frame's width and height. Source used:
  Wikipedia, *Safe area (television)* (<https://en.wikipedia.org/wiki/Safe_area_(television)>).
  The Scene Editor's **Safe frame** overlay draws the two areas inside the export frame (#2078,
  `UI.Avalonia/Controls/SceneTimeline/ScenePreviewOverlay.cs`). The broadcast standards that define
  them are listed under *Citations awaiting verification*.

### Fractal software and prior art

Programs and galleries the project measured itself against, learned from, or pays homage to.

- **Fractint** — Stone Soup Group (Bert Tyler, Timothy Wegner, Mark Peterson, Pieter Branderhorst),
  1989–. <https://en.wikipedia.org/wiki/Fractint>. Julibrot type, initial-orbit perturbation, and much
  of the classic formula zoo.
- **Ultra Fractal** — Frederik Slijkerman. <http://www.ultrafractal.com/>. Formula language, orbit
  traps (DMJ OrbitTrapsColoring), start-value perturbation.
- **Gnofract 4D** — Edwin Young. <https://gnofract4d.sourceforge.net/manual/maths.html>. The 4D
  (c, z₀) object and arbitrary 4D-rotated slices.
- **Fragmentarium** — Mikael Hvidtfeldt Christensen (Syntopia).
  <https://github.com/Syntopia/Fragmentarium>. Reference KIFS / Kleinian shaders (Knighty's folds) and
  Fragmentarium-style colouring conventions.
<a id="fragmentarium-frag-format"></a>

- **Fragmentarium's script format (`.frag`) and stock raytracer** — Mikael Hvidtfeldt Christensen (Syntopia).
  Read on 2026-12-25 at <https://github.com/Syntopia/Fragmentarium> (`Fragmentarium-Source`: `Fragmentarium/Parser/Preprocessor.cpp`,
  `Fragmentarium/GUI/VariableEditor.cpp`, `VariableWidget.cpp`, `SyntopiaCore/Misc/MiniParser.cpp`; `Examples/Include/3D.frag`,
  `DE-Raytracer.frag` and the other raytracer includes; `Examples/Tutorials/02 - User Variables and Presets.frag`).
  Its `LICENSE.README` gives LGPL 2.1 or GPL 3. Its README points to the continuation **FragM** (GitHub user 3Dickulus; the README's
  copyright line: "2010-2014 Mikael Hvidtfeldt Christensen : 2015-2020 Digilantism by Richard Paquette"),
  <https://github.com/3Dickulus/FragM>, GPL-3.0, whose `Preprocessor.cpp` was read for its additions.
  FF's import of a script's controls and presets (#2230, `FragmentariumFile.cs`, `FragmentariumImport.cs`) reads this format and
  works out FF's settings from what the camera, march, light, fog and shadow formulas of those includes do. No code or script
  of either project is used or shipped, and the test scripts are FF's own.
  The translation of a script's distance function (#2231, `GlslSubset.cs`, `GlslRunner.cs`, `FragmentariumTranslator.cs`) also
  takes from it the call `float DE(vec3 pos)`, the names `orbitTrap` and `init()`, and what the matrix helpers of
  `Examples/Include/MathUtils.frag` mean (angles in degrees, which way they turn).
- <a id="glsl-spec-4-60"></a>**The OpenGL Shading Language, Version 4.60.8** — Graeme Leese, Broadcom (editor); John Kessenich
  (author); Dave Baldwin and Randi Rost (version 1.1 authors). The Khronos Group, 14 August 2023.
  <https://registry.khronos.org/OpenGL/specs/gl/GLSLangSpec.4.60.html>. The language of Fragmentarium's scripts. FF's parser and
  evaluator for a subset of it (#2231, `GlslSubset.cs`, `GlslRunner.cs`) follow its grammar, operators, implicit conversions and
  built-in functions.
- <a id="cytron-1991-ssa"></a>**Ron Cytron, Jeanne Ferrante, Barry K. Rosen, Mark N. Wegman, F. Kenneth Zadeck.** *Efficiently
  computing static single assignment form and the control dependence graph.* ACM Transactions on Programming Languages and
  Systems 13(4), 1991, pp. 451-490. <https://doi.org/10.1145/115372.115320> (details from the Crossref record). The form FF
  brings a script's distance function into before it looks for the step and the derivative (#2231,
  `FragmentariumTranslator.Lower.cs`): each assignment gets a name of its own, and a condition picks between two of them. FF
  uses the idea on one loop, not the paper's algorithm.
- **Mikael Hvidtfeldt Christensen (Syntopia).** *Distance Estimated 3D Fractals (VII): Dual Numbers*, blog post,
  13 December 2011. <http://blog.hvidtfeldts.net/index.php/2011/12/distance-estimated-3d-fractals-vii-dual-numbers/>.
  Forward automatic differentiation for distance estimates: three derivatives, one per axis, are carried along
  with the orbit, and the distance divides by the growth of |z|. FF's exact distance for quaternion
  polynomials in the User Bulb (#115, `UserBulbQuatPolynomial`) carries three derivatives in the same way,
  taken from the user's equation. FF divides by the Frobenius norm of the three instead, and the checks of
  whether the estimate holds are FF's own.
- **Richard Rosenman.** *Buddhabrot* plug-in, 2015. <https://www.richardrosenman.com/shop/buddhabrot/>.
  4D projection planes, initial-value mutation.
- **Jos Leys.** 3D fractals gallery (Julibrots). <https://www.josleys.com/show_gallery.php?galid=329>.
- **POV-Ray** `julia_fractal` (quaternion / hypercomplex Julia) — 3D Julibrot-style renders.
- **Wolfram Language** `MandelbrotSetBoettcher` — the Böttcher coordinate.
- **Basins.jl** (JuliaDynamics) — basin entropy, uncertainty exponent.
  <https://docs.juliahub.com/General/Basins/>.
<a id="imagina"></a>

- **Imagina** — GitHub user **5E-324** (profile name "Yu, Zhuoran"; commits authored as "Zhuoran";
  read 2026-11-03). *Imagina: a fast fractal renderer & explorer*, AGPL-3.0,
  <https://github.com/5E-324/Imagina> (repository last updated 2024-01-23; read 2026-11-01). Its
  `HInfLAEvaluator` (hierarchical linear approximation in stages synchronised with detected periods,
  plus an "approximation transform" for pixels deep in the top stage) is the method of the #1623 epic
  (`Docs/Technical/Period-Synchronised-LA-DesignPlan.md`). #1624 read `HInfLAEvaluator.{h,cpp}` at commit
  `cd046377` (2026-11-03): the step and composite rules, the 2⁻²⁴ validity constant, the stage
  builders' length caps and the AT.
  - **FF code:** `Engine/Math/LaStageTable.cs` (#1625, the stages; #1626, the minimum-|Z| period
    test), `Engine/Math/LaAt.cs` (#1627, the AT), `Engine/Calculators/MandelbrotCalculator.La.cs`
    (#1626 / #1627, the engine's evaluator and AT), `Rendering.D3D/LaKernelSource.cs` (#1630, the
    same evaluator as a GPU kernel; #1664, its float-exp form) and
    `Probes/LaProbe.cs` (`--laprobe`, the probe's evaluator and AT) contain C# translations of its
    functions. So do `Engine/Math/LaStageTableFx.cs` and `Engine/Calculators/MandelbrotCalculator.LaFx.cs`
    (#1847, FloatExp ports of the stages and the evaluator; listed in #1886, which found them missing
    from this entry and from `THIRD-PARTY-NOTICES.md`), and `Engine/Math/LaAtFx.cs` (#1886, the AT over
    the float-exp table, with the AT block in `EvaluateLaFx`).
    - Both carry an SPDX copyright line for the upstream author.
    - `THIRD-PARTY-NOTICES.md` §3 lists them as derived code.
    - The design doc §2.7 maps each function to its Imagina counterpart; §2.6 lists the changes.
  - **Period test:** FF's default is Imagina's 2⁻¹⁰ threshold-dip test, the `#else` branch. Imagina's
    build defines `PERIOD_DETECTION_METHOD2`, a minimum-|Z| test (§2.6, item 7, corrected in #1625);
    #1626 adds it as `LaPeriodTest.MinMagnitude` and measures the two (design doc §4.2).
  - **#1614 (2026-11-16):** `HInfLAEvaluator.cpp` at `cd046377`, re-read through the GitHub API,
    confirms that `EvaluateLA` only ever lowers a pixel's stage (`CurrentLAStage--`). FF departs from it in
    two places: climbing back at shared step boundaries, and 3 "stage bits" (round(x^(1/round(log₈ x))))
    in place of the log₁₆ fixed-length rule above stage 0 (design doc §2.6 items 12–13, §4.9).
  - **Also:** the comparison renderer in rith's 0.7.1 benchmark.
  - **Not verified:** whether the author is the fractalforums.org Zhuoran credited above for rebasing
    and BLA, and any published description of the method (see *Citations awaiting verification*).
- **Robert P. Munafo.** *Bivariate Linear Approximation*, Mu-Ency (Encyclopedia of the Mandelbrot
  Set), <https://mrob.com/pub/muency/bivariatelinearapproximati.html> (read 2026-11-01). Background on
  BLA and on Zhuoran's rebasing tests, for #1623.
- **Wikibooks.** *Fractals/software*, <https://en.wikibooks.org/wiki/Fractals/software> (read
  2026-11-01). Notes that Imagina synchronises its approximation steps with minibrot periods; the
  pointer that led to the #1623 approach.

<a id="fractadyne-bench-kit"></a>

- **WindySnowOwl.** *bench-kit* — deep-zoom benchmark scenes and harness in the *fractadyne*
  repository, GitHub, accessed 2026-11-01. <https://github.com/WindySnowOwl/fractadyne/tree/main/bench-kit>.
  Its scenes (Kalles Fraktaler `.kfr` locations, fetched 2026-11-24 for #2017's `Probes/Fp32ParityProbe.cs`, #2015's `Probes/ApCostProbe.cs` and #2032's `Server.Tests/S2032ApPeriodTests.cs`, which embeds two of them; Apache-2.0, see THIRD-PARTY-NOTICES.md section 6) are the measurement set for #1613
  (`Probes/DeepCostProbe.cs`, `Server.Tests/S1613RebaseResumeTests.cs`) and #1614. Its README's *Fracturing Fog* section
  states the FF-side conventions #1615 checks (FF's zoom fixes the longer side at 3.5 / zoom; its imaginary axis
  points down the image); `40-mini-p128-1e13.kfr` is the sample in `Server.Tests/S1615KfrImportTests.cs`. #1629 read the kit's 17
  `.kfr` locations inside FF's zoom range (1e12–1e100: `ladder/40–42, 47–49, 56–59`, `points/71–73`, `scenes/21, 23, 24`,
  `suggested/62`; GitHub API, 2026-11-04) for the LA before / after table (`--deepcostprobe` with `FF_DEEPCOST_KFR`,
  `Docs/Technical/Period-Synchronised-LA-DesignPlan.md` §4.5); the files were not added to FF. Author's real name
  and the kit's first-publication date not verified here.
  #1786 (#1665 S2): the deep-route calibration pass times its candidate routes on the kit's p448 scene
  (`DeepRouteCalibrator.DefaultScenes`, the centre `Server.Tests/S1630GpuLaTests.cs` uses) at 1e15..3e33.
  #2038: `Probes/PgoDependenceProbe.cs` renders `DeepCostProbe`'s "path 1e33" scene (the kit's
  `48-path-1e33.kfr`), and the #2038 bisect timed that file at 3840x2160.

<a id="rith-ff-071-benchmark"></a>

- **rith** (fractalforums.org user). *Fracturing Fog 0.7.1 performance benchmark report*, a private
  direct message to the FF author on fractalforums.org, received 2026-11-01. The first real-world
  benchmark of FF: 17 deep-zoom scenes at 3840x2160 timed against Imagina and checked against
  Fractadyne, run with the bench-kit above. Its findings became #1611 (batch on the GPU), #1612 (zoom
  ceiling, PR #1616), #1613 (QD-band per-pixel cost, PR #1618) and #1614/#1615.
- **rith** (fractalforums.org user). *Fracturing Fog 0.7.2 performance benchmark report*, a private
  direct message to the FF author on fractalforums.org, received 2026-11-24. The same kit on a Ryzen 9
  5950X + RTX 3080 against 0.7.1, plus per-scene GPU double / fp32 runs and the kit's scenes past 1e100
  (as .kfr), timed against Fractadyne. Its findings became #2012 (the GPU too-slow guard judged by band 0
  alone: a first-run driver compile and one noisy band), #2013-#2017, and a data point on #1494.
  Follow-up runs for #2014, the same day (a direct message): the 1.0e33 spiral path with `FF_LA=0`,
  `FF_LA_SIMD=1`, `--deep-route-calibration force`, and the .NET runtime switches `DOTNET_TieredPGO=0`,
  `DOTNET_ReadyToRun=0` and `DOTNET_TieredCompilation=0` against 0.7.1. They showed 0.7.2's deep path
  needing dynamic PGO (x1.37 slower with it off) and became #2038. What was left of the slowdown after that
  is the cost of #1613's correct pixels (`Docs/Deep-Zoom-Perturbation.md` §2).

<a id="dotnet-runtime-compilation-config"></a>

- **Microsoft.** *Compilation config settings*, .NET documentation, Microsoft Learn (page dated
  2026-09-25, read 2026-11-24). <https://learn.microsoft.com/en-us/dotnet/core/runtime-config/compilation>.
  Documents the runtime switches `DOTNET_TieredCompilation`, `DOTNET_TieredPGO` (dynamic, tiered PGO,
  .NET 6 and later) and `DOTNET_ReadyToRun`, which #2038's `Probes/PgoDependenceProbe.cs` sets to time
  the CPU deep path with and without dynamic PGO.

<a id="rith-benchmark-thread"></a>

- **rith** (fractalforums.org user). Public benchmark write-up on fractalforums.org, topic 5686:
  <https://fractalforums.org/index.php?topic=5686.0>. The URL comes from #1638, where the FF author
  reproduced the post. FF did not open the page, so its title and post date are not verified (on or
  before 2026-11-03). It times six deep-zoom renderers on 31 scenes at 3840x2160 (Fractadyne
  0.3.0-beta.22, Fraktaler-3 3.1, FractalShark 0.545, Imagina 2024-01 source, Fractal Zoomer 1.0.9.6,
  Fracturing Fog 0.7.1), on the same machine as the DM above. It is the basis of FF's analysis on
  #1638.
- **Noah Spurrier.** *Acid Warp*, 1992. The DOS psychedelic-pattern program the clean-room Acid Warp
  mode pays homage to.

<a id="manim"></a>

- **Manim** — Grant Sanderson (3Blue1Brown). *Animation engine for explanatory math videos.*
  <https://github.com/3b1b/manim> (package `manimgl`); community fork Manim Community Edition,
  <https://github.com/ManimCommunity/manim>. The scripted engine behind the 3Blue1Brown videos. Inspiration
  for the Math Plane render mode's look (grids morphing under a map) and for its later scripted-scenes
  follow-up; no Manim code is used (MathPlane-DesignPlan.md).
  The scripted-scenes plan (#1557, MathPlane-ScriptedScenes-Plan.md) borrows Manim's step vocabulary:
  animations played in succession, groups played together, each with a run time and a rate function.
  References: Manim Community reference manual, *AnimationGroup*
  <https://docs.manim.community/en/stable/reference/manim.animation.composition.AnimationGroup.html>
  and *rate_functions* <https://docs.manim.community/en/stable/reference/manim.utils.rate_functions.html>
  (consulted 2026-11-10, v0.22.1 docs).
  #2217 (Math Plane 3D scripts, `MathPlane3DScript`) uses the same step model for 3D scenes: the 2D
  timeline and eases with 3D actions (a 3×3 matrix, moves in space, an orbit-camera turn and dolly).
  No Manim code is used.

<a id="sanderson-linear-transformations"></a>

- **Grant Sanderson.** *Linear transformations and matrices*, chapter 3 of *Essence of linear algebra*,
  3Blue1Brown, 7 Aug 2016. <https://www.3blue1brown.com/lessons/linear-transformations>. The
  grid-under-a-linear-map presentation the Math Plane matrix maps follow (MathPlane-DesignPlan.md §1,
  §3.5).

<a id="wikipedia-transformation-matrix"></a>

- **Wikipedia contributors.** *Transformation matrix*, Wikipedia, section "Examples in 2 dimensions"
  (Rotation, Shearing, Reflection, Orthogonal projection).
  <https://en.wikipedia.org/wiki/Transformation_matrix> (consulted 2026-12-10; no revision id recorded).
  The standard 2×2 forms behind Math Studio's Transform presets (#2087, `MathPlaneMapBuilder`): rotation
  [[cos θ, −sin θ], [sin θ, cos θ]], shear [[1, k], [0, 1]], and orthogonal projection onto the line along
  u, (1/‖u‖²)[[ux², ux·uy], [ux·uy, uy²]] (FF writes u = (cos θ, sin θ)). For reflection in a line through
  the origin FF uses [[cos 2θ, sin 2θ], [sin 2θ, −cos 2θ]]; the page's formula, as read on that date, put
  the diagonal terms the other way round, so FF's form was checked directly instead (θ = 0 gives
  diag(1, −1), the reflection in the x axis; the tests check M² = I and det M = −1 for any θ).
  #2088 (Math Studio 3D, `MathPlane3DMapBuilder`) also uses the section "Examples in 3 dimensions",
  subsection "Reflection": the reflection through a plane ax + by + cz = 0 through the origin is
  A = I − 2NNᵀ with N the plane's unit normal (consulted 2026-12-12; the page linked revision oldid
  1379255550 that day). FF's Reflect preset takes N = (sin θ, 0, cos θ); the tests check M² = I,
  det M = −1 and M N = −N. The page gives no 3D shear: FF's 3D Shear preset [[1, k, 0], [0, 1, 0],
  [0, 0, 1]] is its own extension of the 2D form.

<a id="wikipedia-rotation-matrix"></a>

- **Wikipedia contributors.** *Rotation matrix*, Wikipedia, section "Basic 3D rotations" (under "In three
  dimensions"). <https://en.wikipedia.org/wiki/Rotation_matrix> (consulted 2026-12-12; the page linked
  revision oldid 1386724116 that day). The rotations by θ about the x, y and z axes,
  R_x(θ) = [[1, 0, 0], [0, cos θ, −sin θ], [0, sin θ, cos θ]], R_y(θ) = [[cos θ, 0, sin θ], [0, 1, 0],
  [−sin θ, 0, cos θ]], R_z(θ) = [[cos θ, −sin θ, 0], [sin θ, cos θ, 0], [0, 0, 1]]: active, right-handed,
  premultiplying column vectors, counterclockwise when the axis points at the viewer. Math Studio 3D's
  Rotate about x / y / z presets (#2088, `MathPlane3DMapBuilder`) use these forms; at θ = 90° they are the
  Math Plane 3D demos' quarter turns, and the tests check R_z(90°) sends (1, 0, 0) to (0, 1, 0), as the page's
  own example does.

<a id="sanderson-3d-transformations"></a>

- **Grant Sanderson.** *Three-dimensional linear transformations*, chapter 5 of *Essence of linear
  algebra*, 3Blue1Brown, 2016. <https://www.3blue1brown.com/lessons/3d-transformations>. The release
  date (10 Aug 2016) comes from secondary listings and is not confirmed on the lesson page. Space's grid
  morphing under a 3×3 matrix with the origin fixed: the look Math Plane 3D's maps follow (#1556,
  `Docs/Technical/MathPlane3D-DesignPlan.md` §1, §3.4).

<a id="desmos-geogebra"></a>

- **Desmos** graphing calculator, <https://www.desmos.com/calculator> (company and founding details not
  verified here), and **GeoGebra** — Markus Hohenwarter, begun 2001 as his master's thesis at the
  University of Salzburg (per GeoGebra's own introduction, <https://geogebra.org/m/vPVbbksj>, and
  <https://en.wikipedia.org/wiki/GeoGebra>; the thesis record itself was not found). The general-purpose
  plotters the Math Plane render mode deliberately does not try to replace; prior art for interactive
  point/curve/transform plotting (MathPlane-DesignPlan.md §1).

---

<a id="pauldelbrot-early-outs-5693"></a>

- **pauldelbrot** (fractalforums.org user). Forum post on fractalforums.org, topic 5693:
  <https://fractalforums.org/index.php?topic=5693.msg0;topicseen#new>. The content came from a user
  paste (2026-11-20); FF did not open the page, so the thread title and post date are not verified. It
  points to an earlier post by the same author on Brent's periodicity detection for orbits that settle
  on attracting cycles (cycles not known in advance), and proposes, for maps where infinity does not
  attract but the derivative does, stopping once the running derivative passes about 10^200, as a user
  toggle (with a running Jacobian for maps of several variables). FF uses it for #1979 (Brent's check in
  Nova / Newton's double loop, then in every escape-time loop and the perturbation engine, on by default,
  frames unchanged; `--periodicityprobe`) and #1980 (the opt-in chaos early-out,
  `FractalParameters.ChaosEarlyOut`: the orbit's multiplier |Π f′(z_n)| from the first iterate on, det of
  the BLA's A across skips; and in User Equations where infinity does not attract,
  `Equations/ChaosEarlyOutRule.cs`); measured with `--novaearlyoutprobe` (`Probes/NovaEarlyOutProbe.cs`)
  and `--periodicityprobe`. FF's
  choices (the multiplier rather than dz/dc, leaving out the critical start point, bit-exact repeats and
  the cap-phase run-on) are FF's, not the post's. Issue #1981 (rotation-domain colouring) comes from the
  same post: a non-converging orbit's Lyapunov exponent from the running derivative, within about 1e-5 of 0
  for a rotation domain, and |f′| / |f″| from the first and second running derivatives as a distance
  estimate to the domain's border. FF uses it for the opt-in `FractalParameters.RotationDomainColoring`
  (`Engine/Calculators/RotationDomainColoring.cs`). FF's choices (the threshold max(ε, K / N), since a
  finite orbit's exponent in a rotation domain is O(1/N); the minimum of the ratio over the orbit; the
  largest exponent for Phoenix; the colours) are FF's, not the post's.
  Part 2 of #1981 follows the same post's distance-estimate anti-aliasing idea: skip the sub-samples of a
  pixel whose distance estimate exceeds about 0.708 px (`FractalParameters.AdaptiveAaDistanceSkip`,
  `Engine/Rendering/AdaptiveAaDistance.cs`). FF's lower-bound form (the Koebe factor on the exterior
  estimate, a quarter of the rotation-domain one) is FF's. #1984 extends the colouring to holomorphic User
  Equations (`Engine/Calculators/UserEquationCalculator.RotationDomain.cs`).

## Sites, communities, and other long-form references

- **fractalforums.com** — long-running fractal-rendering community (now an archive). Many of the
  perturbation and glitch-detection refinements implemented here were first vetted there.
- **fractalforums.org** ("Fractal Forums Two") — the active successor community; source of the BLA
  thread and the Amoser formula above. Many novel equation discoveries.
- **mathr.co.uk** — Claude Heiland-Allen's writing on Mandelbrot rendering. Frequent first-stop
  reference.
- **iquilezles.org** — Inigo Quilez's articles on procedural graphics, raymarching, signed
  distance functions, noise.
- **paulbourke.net** — Paul Bourke's fractal and geometry archive (<http://paulbourke.net/fractals/>).
- **Wikipedia** (<https://en.wikipedia.org>) — family overviews linked from the design guides:
  Mandelbrot set, Multibrot, Tricorn, Burning Ship, Phoenix, Newton fractal, Buddhabrot, *Plotting
  algorithms for the Mandelbrot set*, *List of fractals by Hausdorff dimension*.
- **shadertoy.com** — countless cross-reference shaders for the 3-D / distance-estimation pipeline.
- **scratchapixel.com** — Wikipedia-style explainer site for ray tracing, sampling, transforms.
- **redblobgames.com** — Amit Patel's interactive write-ups (hex grids, A*, easing). Indirect
  influence on UI animation design.

---

## Citations awaiting verification

These sources are cited in the code or docs, but their publication details aren't confirmed yet.
They stay listed (the contract never drops a credit). Each needs its primary source traced and its
entry above completed or corrected.

- <a id="mb3d-point-cloud"></a>**Mandelbulb3D's point-cloud export** (BulbTracer in version 1.98, a Poisson cloud in 1.99, meshed in MeshLab) — known here only from
  web search summaries; the pages could not be opened on 2026-12-27 (fractalforums.com and a user's blog). Prior art for
  [Point clouds of surfaces](#point-clouds). Added 2026-12-27 (#66).

- <a id="heiland-allen-perturbation-error"></a>**Claude Heiland-Allen, *mandelbrot-perturbation-error*** — a C program in the `fractal-bits`
  repository on code.mathr.co.uk, named by the Wikibooks page *Fractals/perturbation*
  (<https://en.wikibooks.org/wiki/Fractals/perturbation>, read 2026-12-27) next to the rule prec = 53 − log2(view radius) bits. The repository
  refused the automated request (403), so what the program measures is not known here. Possible prior art for
  [Accuracy of reference orbits](#reference-orbit-accuracy). Added 2026-12-27 (#1271).

- <a id="heggie-1985"></a>**Douglas C. Heggie, *Bifurcation at complex instability*** — Celestial Mechanics 35 (4), 357–382,
  1985, DOI [10.1007/BF01227832](https://doi.org/10.1007/BF01227832). Record checked on Crossref 2026-12-27; the text was not
  read. For the *Landing-point finder* card of the [Idea Parking Lot](Technical/Idea-Parking-Lot.md): repeating orbits whose
  two stretches are equal because they are a complex pair. Added 2026-12-27 (after #2133).

- <a id="olle-pacha-villanueva-2005"></a>**M. Ollé, J. R. Pacha, J. Villanueva, *Dynamics close to a non semi-simple 1:-1
  resonant periodic orbit*** — Discrete and Continuous Dynamical Systems – B 5 (3), 799–816, 2005, DOI
  [10.3934/dcdsb.2005.5.799](https://doi.org/10.3934/dcdsb.2005.5.799). Record checked on Crossref 2026-12-27; the text was not
  read, only search summaries of this group's papers. For the same card: how a repeating orbit goes from stable to complex
  unstable in systems with three degrees of freedom. Added 2026-12-27 (after #2133).

- **Kalles Fraktaler 2+ window layout** — the description in spec 19 / board 81 (one render window, settings in modal
  dialogs) comes from general knowledge of the program. The only page read was Wikipedia, *Kalles Fraktaler*
  (<https://en.wikipedia.org/wiki/Kalles_Fraktaler>), which does not describe the dialogs. Check against the program or its manual
  (see [the entry](#ui-reference-apps)). Added 2026-12-26.

- **Pupukuusikko, *Amazing Octahedron*** — fractalforums.org, topic 5705 (#2228, see
  [the entry](#pupukuusikko-amazing-octahedron)): the page answered 503 on 2026-12-25, so the script itself, its
  bailout value, the exact post date and the *Twistbox* link are not checked. The formula and defaults used are
  the ones written in issues #2228 and #2229 by the project owner. Added 2026-12-25 (#2228).

- **Donald E. Knuth, multiplicative hashing and the constant 2654435761** — the multiply-and-shift hash and
  the 32-bit multiplier 2654435761 (close to 2^32/φ) are commonly credited to Knuth, *The Art of Computer
  Programming, Vol. 3: Sorting and Searching* (the section on hashing). The book was not read here, so no
  edition, section or page is given, and it is not confirmed that the book prints this exact number. FF uses
  the constant in the #2296 step counter (see [multiplicative hashing](#multiplicative-hashing)) and, before
  that, in `TiffWriter`, `FlameRenderer` and several probes and tests. Added 2026-12-19 (#2296).

- **Thomas Wang, *Integer hash function*** — 2007, archived at
  <https://web.archive.org/web/20070108113114/http://www.cris.com:80/~Ttwang/tech/inthash.htm>, details as cited by
  [Jarzynski & Olano](#jarzynski-olano-pcg4d); the page was not opened here, so it is not confirmed that FF's
  32-bit form (`Wang` in `Rendering.D3D/BuddhaKernelSource.cs` and `Engine/Interefaces/BuddhaUniformSampler.cs`,
  and the per-bounce seeds of the relief and shading path tracers) is the one printed there. Uncredited until
  2026-12-25 (#2128).

- **The one-line noise `fract(sin(x * 12.9898) * 43758.5453)`** — ColorGen's `hash` functions
  (`ColorGen/Emitters/ColorGenHlslPrelude.cs`, `Engine/Models/ColorGenRuntime.cs`) and one GPU kernel helper use it.
  It is shader folklore with no confirmed origin. [Jarzynski & Olano](#jarzynski-olano-pcg4d) list a "Trig"
  hash and measure it as poor. Their reference for it is W. Rey, *On generating random numbers, with help of
  y = [(a + x) sin(b x)] mod 1*, 22nd European Meeting of Statisticians and the 7th Vilnius Conference on
  Probability Theory and Mathematical Statistics, VSP, Zeist, 1998, which was not opened here. Not used for `hash` (#2128). Added
  2026-12-25 (#2128).

- **Alvar Daza, Alexandre Wagemakers, Miguel A. F. Sanjuán, James A. Yorke, *Testing for Basins of Wada*** —
  the original paper of the grid test that [Wagemakers, Daza & Sanjuán 2020](#wagemakers-wada-2020) describes,
  which is the text read for FF's `BasinWada` marker (#2264). Search results give Scientific Reports 5, 16579,
  2015, DOI 10.1038/srep16579; the paper itself was not opened here. Added 2026-12-23 (#2264).

- **Georg Duffing (1918)** — the origin of the Duffing equation, credited beside
  [Kovacic & Brennan](#kovacic-brennan-duffing-2011). His monograph is commonly dated 1918; its title, publisher
  and pages were not checked here, so none are given. Added 2026-12-13 (#2165).

- **Liouville's theorem (Joseph Liouville, 1838)** — phase-space volume is kept by a divergence-free flow,
  and shrinks where the divergence of the vector field is negative; with a map's Jacobian determinant in
  place of the divergence for discrete maps. The Physics Lab's Model badge (#2258,
  `Equations/RealSystemModelClass.cs`) uses it to call a system without an energy line conservative or
  dissipative. Commonly attributed to Liouville's 1838 note in the Journal de Mathématiques Pures et
  Appliquées; its title, volume and pages were not checked here, so none are given. A standard textbook
  result (see [Guckenheimer & Holmes](#guckenheimer-holmes-1983) for the background FF already credits).
  Added 2026-12-14 (#2258).

- **Adobe Color (colour wheel harmony rules)** — `ColorCore/ColorHarmony.cs` names it as the model for Palette
  Builder's harmony schemes (complementary, triadic, analogous, split-complementary, tetradic), which FF computes in
  OKLCH. The product page was not read here, so no title, date or URL is given. Added 2026-12-25.

- **AUTO (continuation software, E. J. Doedel and co-authors)** — named as prior art in
  [Dynamical-Systems-Platform-DesignPlan.md](Technical/Dynamical-Systems-Platform-DesignPlan.md) §3 and
  §7.1. Its standard reference (paper or manual, version, URL) has not been traced or checked, so none is
  given. Added 2026-12-13.

- **Paper and screen size standards (#2085)** — the Poster form's sizes are credited above to the
  Wikipedia article *Paper size* ([paper sizes](#paper-sizes)). The primary standards are not checked:
  ISO 216 (A series; <https://www.iso.org/standard/36631.html> refused automated reading, so its title and
  edition are not given) and ANSI/ASME Y14.1 (Letter = ANSI A, Tabloid = ANSI B; the ASME page tried did not
  load). The screen sizes 3840 × 2160 and 7680 × 4320 (4K UHD, 8K UHD, from the #189 Definitions list) are the
  UHDTV image formats of ITU-R Recommendation BT.2020, *Parameter values for ultra-high definition television
  systems for production and international programme exchange* (latest BT.2020-2, 10/2015,
  <https://www.itu.int/rec/R-REC-BT.2020>; title and version checked 2026-12-10), but the pixel counts were not
  read in the recommendation itself. Added 2026-12-10.

- **Practices behind the #2077 scene camera** — three common techniques that `CameraTrack` (Dive) and
  `CameraPoseRig` (distance-aware detail) use, whose first or standard published statement is not
  identified here, so none is named: (1) zooming at a constant rate by interpolating the logarithm of
  the zoom / distance (exponential zoom in fractal zoom videos); (2) Catmull-Rom end conditions that
  extrapolate a phantom key in a straight line; (3) tying the sphere-tracing hit threshold to the view
  distance so close-ups resolve finer detail (seen in DE renderers and raymarching write-ups; FF
  scales by the distance estimate at the camera). Added 2026-12-06.

- **Practices behind the #2188 2D camera track** — `Abstractions/Animation/View2DTrack.cs` and
  `Engine/Imaging/View2DRotation.cs` use three common techniques whose first or standard published
  statement is not identified here, so none is named: (1) blending two zoomed / rotated views as a
  spiral similarity (a complex affine map w = c + a·u) about the screen point both views share, so a
  zoom between keys looks like zooming about one spot; the fixed point of a similarity is textbook
  complex analysis, its use for zoom-video key blending is common practice in fractal zoom tools; (2)
  rendering a turned frame on a square canvas the size of its diagonal and resampling it bilinearly
  (render-then-rotate); (3) the constant-rate log-zoom and phantom-key Catmull-Rom ends already listed
  for #2077 above. Added 2026-12-12.
  #2193 (the camera path editor's Zoom path mode, `Abstractions/Animation/ZoomPathEditing.cs`) adds no
  new source: Zoom to minibrot reuses `NucleusFinder` (interesting-location finder, credited above), and
  its constant-zoom-rate timing gives each segment time in proportion to an ad-hoc cost (decades zoomed +
  turns + log10(1 + pan in screen widths)); it is not an optimal zoom-and-pan path. Related prior art on
  optimal zoom-and-pan paths, which FF does not implement: J. J. van Wijk and W. A. A. Nuij, "Smooth and
  efficient zooming and panning", IEEE Symposium on Information Visualization (InfoVis), 2003 — authors,
  title, venue and year written from memory and not yet checked against the paper; no pages or DOI are
  given for that reason.
  #2223 (the live view's turn: `Abstractions/ViewState/ViewTurn.cs`, the render host's canvas mode,
  `PosterRequest.ViewTurnDeg` / `--view-turn`) adds no new source: the live view and stills reuse (2)
  render-then-rotate with the same canvas and resample, and input turns each screen offset into the plane
  with the same similarity's rotation (a plane rotation matrix, textbook linear algebra). Added 2026-12-21.

- **Ramer 1972 / Douglas & Peucker 1973 (#2079)** — authors, titles, journals and years as
  listed under *Polyline simplification* above; the volume, issue and page numbers of both papers
  are not traced here, so none is given. Added 2026-12-06.

- **Broadcast safe-area standards (#2078)** — the Scene Editor's Safe frame uses the common 90 %
  action-safe / 80 % title-safe areas, credited above to the Wikipedia article *Safe area
  (television)*. The SMPTE and EBU documents that set (and later revised) those figures are not
  traced here, so none is named. Added 2026-12-06.

- **Common-subexpression elimination / DAGs for expressions (#2160)** — `Equations/RealExpression.cs`
  merges structurally equal subtrees (hash-consing at compile time) and computes each shared one once,
  for the user physics formulas' gradients, Jacobians and Hessians; the GPU emitter
  (`Equations/RealExpressionHlsl.cs`, #2162) writes each shared one as an HLSL local. Standard compiler technique; the
  intended textbook reference is Alfred V. Aho, Monica S. Lam, Ravi Sethi, Jeffrey D. Ullman,
  *Compilers: Principles, Techniques, and Tools*, 2nd edition (Addison-Wesley / Pearson; ISBN
  978-0-321-48681-3), §6.1.1 "Directed Acyclic Graphs for Expressions". Checked 2026-12-04: the §6.1.1 title in the publisher's table of contents of the updated
  2nd edition. Not checked: the first printing's year (2006 or 2007), page numbers and the text of the
  section. FF claims nothing new here.

- **Slides by (John H.?) Hubbard on parabolic implosion**, <https://www.math.stonybrook.edu/koreadyn/Talks/Hubbard.pdf> — a search summary says they show
  pictures of Julia sets for c near 1/4 and thank Papadantonakis and Wada for them. The file was too large for the reader on 2026-12-27, so title, date, the
  author's first name and what the pictures show are not known. Look at it before calling FF's pictures of Lavaurs sets or of the plane of α new. Added
  2026-12-27 (#2183).

- **FractalForums thread *Buddhabrot on GPU*** (programming board,
  <http://www.fractalforums.com/programming/buddhabrot-on-gpu/60/>), **author not known, post not read** — a search summary says that a post of 2010 proposes
  treating each point of the Buddhabrot as a wave, an amplitude times a complex exponential whose frequency comes from the iteration count or the
  period, turned into a colour. This is the closest earlier idea found for the phase per visit of the spike #2132. On 2026-12-27 the forum
  answered with a database error and the archived copy could not be reached. Read it, and credit its author, before #2413 ships.
  Added 2026-12-27 (#2132).

- **H. J. Witt, Astronomy & Astrophysics 236, 311, 1990** — used for the complex lens equation in the spike #2131 (see
  [the entry](#witt-1990)). The title and last page are not confirmed: no Crossref record was found on 2026-12-27, and the paper is
  known here only through Weisenbach 2025. Added 2026-12-27 (#2131).

- **Potential theory for the Mandelbrot lens (#2131)** — that the Laplacian of the Green function of a
  compact set is (2π times) its equilibrium measure, which for a connected set like M equals harmonic
  measure on the boundary, is standard potential theory. Intended textbook reference: Thomas Ransford,
  *Potential Theory in the Complex Plane* (London Mathematical Society Student Texts, Cambridge
  University Press, 1995). Title, author, year and DOI checked on Crossref 2026-12-27, see
  [the entry](#ransford-1995). Not checked: the series and the exact theorem. Also unchecked: which Douady–Hubbard publication first gives the conformal map
  Φ_M of the parameter plane used in `Theoretical-Fractal-RnD.md` §3.7 (the Douady & Hubbard entry above
  is cited for the potential pending that check).

- **Spectral-dimension values for §2.8's planned checks** — the percolation value 4/3 (the
  Alexander-Orbach conjecture, [Alexander & Orbach 1982](#alexander-orbach-1982)) and the Sierpinski-gasket
  value 2 ln 3 / ln 5 ([Rammal & Toulouse 1983](#rammal-toulouse-1983)) are recalled, not read: neither
  paper's text was opened (2026-11-29), and Crossref holds no abstracts. To be confirmed from the papers
  before §2.8's tests use them.
- **Icke & van de Weygaert 1987; van de Weygaert & Icke 1989 ("Fragmenting the universe" I and II)** —
  the original Voronoi models of the large-scale structure, which van de Weygaert 2007 (above) cites
  and which the Cosmic Web help names through it (#2025). The details known (Astron. Astrophys. 184,
  16, 1987; Astron. Astrophys. 213, 1, 1989, "Voronoi vertices as Abell clusters") come only from a
  machine summary of that paper's reference list; the ADS records could not be opened (2026-11-24), so
  titles, page ranges and authors are unconfirmed and neither paper was read. FF's generator follows
  the 2007 description, not these.
- **Fisher-Yates shuffle (Durstenfeld's in-place form)** — the partial in-place random permutation
  `FractalDimension.SampleIndices` uses to draw the D(r) subsample (#2023). Credited from general
  knowledge only: R. A. Fisher and F. Yates (*Statistical Tables*, 1938) and R. Durstenfeld (Algorithm
  235, "Random permutation", Communications of the ACM, 1964) are the usual attributions; neither was
  opened, so the details are unconfirmed. Not FF's method.
- **Linked-cell (cell list) neighbour search** — binning points into cells at least the cut-off apart
  so only neighbouring cells are searched, standard in particle simulation; `FractalDimension.CountPairs`
  uses it for the D(r) pair counts (#2023). No primary source has been traced (Hockney & Eastwood,
  *Computer Simulation Using Particles*, is the reference usually given, not opened; its Crossref records
  are now listed under [Hockney & Eastwood](#hockney-eastwood), 2026-12-02). Not FF's method.
- **Sérsic 1963 (#2138)** — J. L. Sérsic's bulge profile, usually cited as *Influence of the atmospheric
  and instrumental dispersion on the brightness distribution in a galaxy*, Boletín de la Asociación
  Argentina de Astronomía, 1963. Recalled, not checked: no Crossref record was found (2026-12-02), and
  the title, venue, volume and pages are unconfirmed. To be traced before A4 implements the profile.
- **Contopoulos & Papayannopoulos 1980 (#2153)** — G. Contopoulos, Th. Papayannopoulos, usually cited as
  *Orbits in weak and strong bars*, Astronomy and Astrophysics 92, 1980. Recalled, not checked: no
  Crossref record was found (2026-12-02); title, authors' initials, volume and pages are unconfirmed.
  Intended source for bar orbit families in B5.
- **Eames, *Powers of Ten* (#2147)** — the Charles and Ray Eames short film, named in
  `Theoretical-Fractal-RnD.md` §2.10 as the inspiration for the continuous zoom. Year, credits and a
  stable URL are not yet checked.

- **Doroshkevich, deformation eigenvalue distribution** — Zeldovich 1970 (p. 89, Eq. A.13) gives the
  joint distribution of the three deformation eigenvalues of a Gaussian field and its sign probabilities
  "as found by Doroshkevich", without a reference (his reference list has Doroshkevich & Zeldovich 1963,
  Astr. Zhurn. 40, 807, for the growing mode, and Doroshkevich, Zeldovich & Novikov 1967, not this
  result). The original publication has not been identified; FF's test uses the numbers as Zeldovich
  quotes them (#2022).
- **pauldelbrot, fractalforums.org topic 5693** — thread title and post date (#1979 / #1980 / #1981;
  content from a user paste, the page not opened).
- **Exterior distance bound (`distance-bound-koebe`)** — the primary source and statement of
  sinh G / (2 e^G |G′|) < dist(c, M) < 2 sinh G / |G′| (#1981 part 2).
- **Milnor, *Dynamics in One Complex Variable*** — the Herman-ring example map e^{2πit} z²(z − 4)/(1 − 4z)
  (#1984; form recalled, the book's statement and figure not checked).
- **Milnor, *Dynamics in One Complex Variable*** — the chapters / theorems for the facts #1981's tests use
  (Siegel disk boundary in the closure of the critical orbit for the golden-mean quadratic; the Koebe
  distortion theorem, Koebe 1907 / Bieberbach 1916 from memory, original papers not checked).
- **Alonso, Ruiz & Sánchez-Hernández 2007** — journal reference of arXiv:gr-qc/0701052 (#1928).
- **Kluitenberg, Roest & Seri 2022** — journal reference of arXiv:2211.06880 (#1928; cited elsewhere as
  Bollettino dell'Unione Matematica Italiana, 2023).
- **Yumoto, Nitta, Chiba & Sugiyama 2012** — journal reference of arXiv:1208.0635 (#1923).
- **Al Zahrani 2014** — journal reference of arXiv:1407.7069 (#1944): the arXiv page says a modified
  version was accepted by Physical Review D and lists the related DOI 10.1103/PhysRevD.90.044012; the
  journal record was not opened (Crossref rate-limited 2026-11-21).
- **Stuchlík & Kološ** — journal reference of arXiv:1511.02936 (#1944): the arXiv page lists the related
  DOI 10.1140/epjc/s10052-015-3862-2 (Eur. Phys. J. C); volume, article number and year not checked.
- **Schnittman & Rasio 2001, Cornish & Levin 2002, Hartl & Buonanno 2005** — journal volumes and article
  numbers as given by search-result listings of the arXiv / journal records (#1945); the journal pages were
  not opened.
- **Kayser, Refsdal & Stabell 1986** — title of A&A 166, 36 (#1948).
- **Cunha et al. 2016** — journal reference of *Chaotic lensing around boson stars and Kerr black holes
  with scalar hair*, arXiv:1609.01340 (§2.6.9).
- **Bohn et al. 2015** — full author list of CQG 32, 065002 (§2.6.9).
- **Botsch 2013** — "series approximation for `z² + c`", cited in
  `Docs/Technical/FractalEquation-DesignGuide.md` §15 as the basis for CalcGen's SA emitter. No
  matching publication found; series approximation for deep zoom is usually credited to K. I. Martin
  (2013, above).
- **Inou 2000** — cited by the Tricorn help text for "boundary has fractal dimension 2". Hiroyuki Inou
  has published on the Tricorn; the 2000 paper isn't identified.
- **Mariani–Silver** — primary description (Rico Mariani's algorithm; Robert Silver's formulation)
  isn't identified; it's commonly documented through Fractint-era material and Wikibooks *Fractals*.
- **Earl F. Glynn** — the original publication of the fractional-power Julia set.
- **Aitken's Δ² process** (A. C. Aitken) — sequence acceleration, c∞ ≈ c₂ + d₂·r/(1 − r). It was
  tried as a seed for the deep ray landing and not shipped (no gain; measured in
  `Docs/Technical/Arbitrary-Precision-DeepZoom.md` §37, #1872). It is usually cited as Aitken's 1926
  paper on Bernoulli's method for algebraic equations, in the *Proceedings of the Royal Society of
  Edinburgh*; the volume, pages and exact title aren't confirmed here.
- **laser blaster** (Fractal Forums handle). *Perturbation Formula for Burning Ship (hopefully correct :p)*,
  <http://www.fractalforums.com/new-theories-and-research/perturbation-formula-for-burning-ship-(hopefully-correct-p)/msg74090/#msg74090>.
  - The `diffabs` case analysis for perturbing `abs`, as credited and quoted by
    [mathr 2021](#mathr-deep-zoom-2021).
  - The post itself was not read; its year and the author's name are not confirmed.
  - [Heiland-Allen 2019](#heiland-allen-eva-2019) cites it as "laser blaster" (2014), *Perturbation
    Formula for Burning Ship*,
    <http://www.fractalforums.com/index.php?topic=19165.msg74089#msg74089> (msg 74089; the link
    above has 74090). This is still secondary.
  - **FF use:** design plan §4.3 (epic #1253).
    - `Engine/Perturbation/R2Plan.cs` (#1910) uses the case analysis, as given by mathr 2021, for
      Burning Ship and user `abs` folds.
- **Claude Heiland-Allen**, *At the helm of the burning ship* (EVA London 2019). **Read and moved**
  (2026-11-20, #1916) to [Heiland-Allen 2019](#heiland-allen-eva-2019) under *Deep zoom*.
  - **History:** first listed here as cited by the Fractalshades documentation
    ([gbillotey](#fractalshades-math)).
  - **2026-11-19:** a read failed, because the DOI's ScienceOpen page returned 403.
  - **2026-11-20:** the user supplied the PDF and the JATS source.
- **B. R. Hunt, E. Ott** (1997). *Structure in the Parameter Dependence of Order and Chaos for the
  Quadratic Map.* J. Phys. A 30, pp. 7067–7076.
  - Cited by [Heiland-Allen 2019](#heiland-allen-eva-2019), who adapts its Mandelbrot size estimate to
    the Burning Ship with Jacobian matrices. The details above are as listed in that paper's
    references (JATS source).
  - **Not read.** Whether FF's determinant form matches the original is not confirmed.
  - **FF use:** `DeepGeneralFinder.SizeLog10` (#1916).
- **Michelitsch & Rössler 1992, title.** *A New Feature in the Mandelbrot Set* (this file) or *The
  "Burning Ship" and its Quasi-Julia sets*, Comput. & Graphics 16(4), pp. 435–438 (as cited by
  [Heiland-Allen 2019](#heiland-allen-eva-2019)). It may be two papers or one. Not checked against
  the journal.
- <a id="knighty-ball-2017"></a>**"knighty"** (Fractal Forums handle, 2017). *A little note about Ball arithmetic.*
  <https://fractalforums.org/f/28/t/481/msg2800#msg2800>.
  - Credited by [Heiland-Allen 2019](#heiland-allen-eva-2019) for the period-detection technique:
    iterate the region's centre with its Jacobian, which amounts to iterating an implicitly defined
    ellipse.
  - **Not read.**
  - **FF use:** `DeepGeneralFinder.CandidatePeriods` (#1916).
- **Wolfgang Straßer 1974** — PhD thesis, TU Berlin, 1974, said to describe the z-buffer independently
  of Catmull (see [Catmull](#catmull-zbuffer)). Source: the TU Wien obituary
  (<https://www.cg.tuwien.ac.at/sites/default/files/lost-colleague/Wolfgang%20Strasser/WolfgangStrasser-Obituary.pdf>).
  The thesis title was truncated in the record seen ("Schnelle …"), so the full title and pages are
  unverified. Cited by `Docs/Technical/MathPlane3D-DesignPlan.md` §3.3 (#1556).
- **Imagina's LA stages and AT (#1623)** — the GitHub profile of 5E-324 gives the name "Yu, Zhuoran"
  and Imagina's commits are authored as "Zhuoran" (read 2026-11-03, #1625). Not yet verified:
  - whether this is the same person as the fractalforums.org user Zhuoran (rebasing and BLA, above);
  - whether the method was described in a forum thread or paper before or alongside the code.

  Trace both and credit the primary description.
- **One-period reference orbit with rebasing (#1614)** — stopping a nucleus-centred reference at its
  period and rebasing there is likely prior art in deep-zoom renderers (e.g. Imagina, Kalles
  Fraktaler 2+, Fraktaler 3) or in the fractalforums.org rebasing threads, but no source stating it was
  found on 2026-11-01. FF does not claim it as new; it builds on Zhuoran's rebase (above). Trace the
  primary source and credit it.
  **#2032 (2026-11-24) widens the stop test past 1e100:** it also stops when the Newton distance
  |Z_n / Z'_n| (the Newton step to a period-n nucleus, as in Heiland-Allen's nucleus finding and Munafo's
  Mu-Ency, above) is below the pixel size and |Z_n|^4 < pixel^2. It is the same rebase. Whether a renderer
  uses this stop rule is likewise untraced, and FF does not claim it as new.
- **rith, FF 0.7.1 benchmark report** — the DM itself has no URL (settled 2026-11-01, PR #1618). rith
  later posted the benchmark publicly: [above](#rith-benchmark-thread), topic 5686, URL from #1638.
  That post's exact title and date are not verified, because FF did not open the page. Confirm them
  from the thread when someone who can read it does.
- **Berry & Klein's dimension values, primary text (#1601)** — FF quotes 3/2 for the transverse profile at
  irrational distances (7/4 longitudinal and almost all oblique planes, 5/4 special diagonal planes) from Rosu,
  Murguia & Ludu's summary of Berry & Klein (above), which agrees with Berry's box result D + ½. The primary
  paper's own text was not legible in the copies read on 2026-11-09 (Bristol research portal: no abstract; a
  third-party PDF extract: garbled). Read the published paper and confirm.
- **H. F. Talbot** — the original 1836 report of the self-imaging effect (cited by name in
  `Docs/Technical/DoubleSlit-Fractal-RnD.md`, #1565). The physics is credited through Berry & Klein
  above; Talbot's own paper (journal, volume, pages) isn't yet traced to a primary record.
- **Persistent threads (Aila & Laine 2009)** — the paper's details are confirmed (authors, venue,
  pages, URL); that it is where the persistent-thread work distribution the wavefront schedule follows
  was introduced is from memory, not yet checked against the paper's text.
- **Barrallo & Jones, *Coloring Algorithms for Dynamical Systems in the Complex Plane*** — authors and
  title are confirmed from the hosting page; the journal, volume and year are not stated there and are
  not yet traced.
- **#1489 prior-art listing** (Houdini *Heightfields and terrains*, Fractal Forums *3d heightfield rendering*,
  *Prime Terrain Visualizations*) — titles and URLs only, from a search listing; authors, dates and content not yet
  checked.
- **Gaussian primes characterisation** — classical (usually traced to Gauss's work on Z[i]); the primary
  source is not identified here, so none is named.
- **Garry T. Krollman** — the CIELAB / CIECAM02 conversion attribution above; the formulae themselves
  are Bruce Lindbloom's.
- **NASA Ames perceptual papers** — which chromostereopsis papers.
- **Kalles Fraktaler 2 mirror** — an earlier revision of this page linked
  <https://github.com/edyoung/kalles-fraktaler-2>; the canonical KF2+ page is
  <https://mathr.co.uk/kf/kf.html>.
- **"Yuhao Zhu"** — an earlier revision of this page credited *Higher-precision arithmetic via
  double-double and quad-double* to Yuhao Zhu. The QD work it describes is Hida, Li and Bailey (above);
  any separate Zhu write-up hasn't been identified.
- **LZW compression in the GIF encoders (#68, #784)** — `GifEncoder.LzwCompress` writes GIF's
  variable-length-code LZW. The method is commonly credited to Terry A. Welch, *A Technique for
  High-Performance Data Compression* (IEEE *Computer*, 1984). That attribution is from memory and was not
  checked against the paper here, so no volume, issue or pages are given. GIF's own variant is described in
  the GIF89a specification (see *GIF89a* above). Added 2026-12-09 (#1353).
  The TIFF 6.0 specification (see *TIFF 6.0* above), Section 13, gives the reference as Terry A. Welch,
  *A Technique for High Performance Data Compression*, IEEE *Computer*, vol. 17 no. 6 (June 1984); that is
  the spec's citation, read 2026-12-12 (#2211), and the paper itself is still not checked here, so pages
  are not given. `TiffWriter` (#2211) writes TIFF's LZW (Section 13) from the spec, not from the paper.
- **Median-cut colour quantization in `GifEncoder` (#68)** — `GifEncoder.Quantize` reduces a frame to
  at most 256 colours by median cut. The method is commonly credited to Paul S. Heckbert, *Color Image
  Quantization for Frame Buffer Display* (SIGGRAPH 1982). That is from memory and was not checked here, so
  no venue details are given. Added 2026-12-09 (#1353).
- **giflib (#68)** — the `GifEncoder.cs` header says its LZW code-width growth rule was "ported from giflib's
  code-width growth rule". Not checked here: which giflib version or file, whether code (not just the rule)
  was taken, and whether that needs a `THIRD-PARTY-NOTICES.md` entry. Added 2026-12-09 (#1353).
- **NETSCAPE2.0 looping application extension (#784)** — `GifSequenceWriter` writes this block to make
  the animation loop forever. It comes from Netscape Navigator 2.0. No published specification or primary
  source is identified here, so none is named. Added 2026-12-09 (#1353).
- **2D gradient-map web idea card (2026-12-19)** — sources leaned on by the card *2D gradient-map web*
  in [Idea-Parking-Lot.md](Technical/Idea-Parking-Lot.md). All are named from memory and none was read or
  checked here, so no titles (beyond the topic), venues, volumes, pages or URLs are given:
  - **V. I. Arnold, S. F. Shandarin, Ya. B. Zel'dovich (1982)** — caustics (catastrophe classes) of the
    Zel'dovich map in large-scale structure. For: the 2D caustic shapes the card uses as exact checks.
  - **Job Hidding, Sergei F. Shandarin, Rien van de Weygaert (2014)** — classification of Zel'dovich
    caustics and their role in the cosmic web. For: the 2D caustic classification and the
    void / wall / filament colouring.
  - **Tom Abel, Oliver Hahn, Ralf Kaehler (2012)** — tracing the dark-matter sheet in phase space
    (density from a tessellated Lagrangian sheet). For: the exact triangle-sheet density splat. Hahn's
    multi-scale initial conditions are already credited ([Hahn & Abel 2011](#hahn-abel-2011)).
  - **S. N. Gurbatov, A. I. Saichev and co-authors** — the adhesion model (Burgers equation) of
    large-scale structure; which paper is the primary reference is not identified. For: the 2D adhesion /
    weighted Voronoi variant.
  - **K. R. Mecke, T. Buchert, H. Wagner (1994)** — Minkowski functionals for large-scale structure
    statistics. For: the 2D topology readout (area, perimeter, genus).
  Added 2026-12-19 (idea card, no issue).
- **Physics + fractals deep-research idea cards (2026-12-25)** — sources of the eight cards of that date in
  [Idea-Parking-Lot.md](Technical/Idea-Parking-Lot.md). Authors, titles and venues were checked against the arXiv or Crossref record
  on 2026-12-25 unless an entry says otherwise. How far the text was read is given for each. Nothing here is used in
  shipped code; each needs a full reading before it backs a feature or gates a test.
  - Potts magnet lab: read for the spike #2378; the five sources moved to [*Magnets on hierarchical lattices*](#potts-magnet).
  - Core entropy and matings:
    **Kathryn Lindsey, Giulio Tiozzo, Chenxi Wu.** *Master Teapots and Entropy Algorithms for the Mandelbrot Set.*
    <https://arxiv.org/abs/2112.14590>. First two thirds; it states the core entropy algorithm of William Thurston.
    **Wolf Jung.** *The Thurston Algorithm for quadratic matings.* 2017, <https://arxiv.org/abs/1706.04177>. Section 5; it credits
    Buff and Chéritat with slow mating for movies.
  - Escape rates and saddles:
    **Eduardo G. Altmann, Jefferson S. E. Portela, Tamás Tél.** *Leaking chaotic systems.* Rev. Mod. Phys. 85, 869, 2013,
    <https://arxiv.org/abs/1208.0254>. Part.
    **ChaosBook** (Predrag Cvitanović and co-authors), table 23.2 (three-disk escape rates), <https://chaosbook.org/chapters/recycle.pdf>. Table read;
    edition and author list not checked.
    **Rodrigo Simile Baroni, Ricardo Egydio de Carvalho, Iberê Luiz Caldas, Ricardo Luiz Viana, Philip J. Morrison.** *Chaotic saddles and
    interior crises in a dissipative nontwist system.* Phys. Rev. E 107, 024216, <https://arxiv.org/abs/2211.06921>. Search extract
    (sprinkler method).
  - Ideal flow:
    **Mutaz Mohammad, Alexander Trounev.** *Fractal-induced flow dynamics: Viscous flow around Mandelbrot and Julia sets.* Chaos, Solitons &
    Fractals 199, 116619, 2025, <https://doi.org/10.1016/j.chaos.2025.116619>. Abstract.
  - Dimension from an operator:
    **Curtis T. McMullen.** *Hausdorff dimension and conformal dynamics, III: Computation of dimension.* Amer. J. Math. 120 (4), 691–721, 1998,
    <https://doi.org/10.1353/ajm.1998.0031>. Algorithm and tables, from the author's preprint.
    **Polina Vytnova, Caroline Wormell.** *Hausdorff dimension of the Apollonian gasket.* <https://arxiv.org/abs/2406.04922>. Part. Journal record in
    the [brane section](#vytnova-wormell-2025).
  - Hofstadter butterfly:
    **Douglas R. Hofstadter.** *Energy levels and wave functions of Bloch electrons in rational and irrational magnetic fields.* Phys.
    Rev. B 14 (6), 2239–2249, 1976, <https://doi.org/10.1103/PhysRevB.14.2239>. Record only.
    **D. J. Thouless.** *Bandwidths for a quasiperiodic tight-binding model.* Phys. Rev. B 28 (8), 4272–4276, 1983,
    <https://doi.org/10.1103/PhysRevB.28.4272>. Record only.
    **Andrea Agazzi, Jean-Pierre Eckmann, Gian Michele Graf.** *The Colored Hofstadter Butterfly for the Honeycomb Lattice.* 2014,
    <https://arxiv.org/abs/1403.1270>. Abstract.
    **Bartholomew Andrews.** *HofstadterTools: A Python package for analyzing the Hofstadter model.* J. Open Source Softw. 9 (95), 6356,
    2024, <https://arxiv.org/abs/2311.18726>. Abstract.
    **Kevin P. Nuckolls et al.** *Spectroscopy of the Fractal Hofstadter Energy Spectrum.* Nature 639, 60–66, 2025,
    <https://arxiv.org/abs/2501.04777>. Abstract.
  - Proven pixels:
    **Luiz Henrique de Figueiredo, Diego Nehab, Jorge Stolfi, João Batista S. de Oliveira.** *Rigorous bounds for polynomial Julia sets.*
    J. Comput. Dyn. 3 (2), 113–137, 2016, <https://doi.org/10.3934/jcd.2016006>. Text.
    **Claude Heiland-Allen.** *Trustworthy Mandelbrot*, <https://mathr.co.uk/web/m-trustworthy.html>. Page.
    **Geoffrey Irving.** *render* (formally verified Mandelbrot renders in Lean), <https://reservoir.lean-lang.org/@girving/render>. Package page only.
  - Additions to filed issues:
    **E. Sander, J. D. Meiss.** *Birkhoff averages and rotational invariant circles for area-preserving maps.* Physica D 411, 132569, 2020,
    <https://arxiv.org/abs/2001.00086>. Text.
    **George Datseris, Alexandre Wagemakers.** *Effortless estimation of basins of attraction.* Chaos 32, 023104, 2022,
    <https://arxiv.org/abs/2110.04358>. Text (the Attractors.jl method).
    **Alexandre Wagemakers, Alvar Daza, Miguel A. F. Sanjuán.** *How to detect Wada Basins.* 2020, <https://arxiv.org/abs/2005.05923>. Text.
    **Michael D. Johnson et al.** *Universal interferometric signatures of a black hole's photon ring.* Sci. Adv. 6, eaaz1310, 2020,
    <https://arxiv.org/abs/1907.04329>. Text.
    **Konstantinos Kostaros, Padelis Papadopoulos, George Pappas.** *Fractal signatures of non-Kerr spacetimes in the shadow of light-ring
    bifurcations.* Phys. Rev. D 110, 024001, 2024, <https://arxiv.org/abs/2405.09653>. Text.
    **Cullan Howlett et al.** *The scale of homogeneity in DESI Data Release 1.* 2026, <https://arxiv.org/abs/2610.38083>. Text.
    **Praharsh Suryadevara, Mathias Casiulis, Stefano Martiniani.** *The Basins of Attraction of Soft Sphere Packings Are Not Fractal.*
    <https://arxiv.org/abs/2409.12113>. Abstract.
    **Bruce M. Boghosian, Peter V. Coveney, Hongyan Wang.** *A New Pathology in the Simulation of Chaotic Dynamical Systems on Digital Computers.*
    Adv. Theory Simul. 2, 1900125, 2019,
    <https://doi.org/10.1002/adts.201900125>. Text (the fp32 Bernoulli-map case).
  Added 2026-12-25 (idea cards; the Potts magnet lab was promoted the same day as spike #2378).
- **Fractal art and colour deep-research idea cards (2026-12-25)** — sources of the thirteen art and colour cards of that date in
  [Idea-Parking-Lot.md](Technical/Idea-Parking-Lot.md). Records were checked against arXiv, Crossref or the live page on 2026-12-25 unless an
  entry says otherwise. How far the text was read is given for each. Nothing here is used in shipped code; each needs a full reading
  before it backs a feature.
  - Engraving:
    **Emil Praun, Hugues Hoppe, Matthew Webb, Adam Finkelstein.** *Real-time hatching.* SIGGRAPH 2001,
    <https://doi.org/10.1145/383259.383328>. Since read in part, see [Engraving on the field lines](#engraving).
    **Victor Ostromoukhov.** *Digital facial engraving.* SIGGRAPH 1999, 417–424, <https://doi.org/10.1145/311535.311604>. Since read: the abstract, see [there](#engraving).
    **R. Thomson.** *Fractals: Field Lines of M*, <https://user.xmission.com/~legalize/fractals/field-lines.html>. Since read, see [there](#engraving); author from
    the research notes, the page prints none.
  - A picture in every bulb:
    **Claude Heiland-Allen.** *Interior coordinates in the Mandelbrot set*, 2013,
    <https://mathr.co.uk/blog/2013-04-01_interior_coordinates_in_the_mandelbrot_set.html>. Page. Prior art for the technique.
    **Westy31.** *PoincareMeetsMandelbrot*, <https://westy31.nl/PoincareMeetsMandelbrot/PoincareMeetsMandelbrot.html>. Part. Prior art for a
    hyperbolic tiling on the set.
  - Pull-back stage:
    **Rui-song Ye, Yu-ru Zou, Jian Lu.** *Fractal Tiling with the Extended Modular Group.* Lecture Notes in Computer Science, 286–291, 2004,
    <https://doi.org/10.1007/978-3-540-30497-5_45>. Search extract only.
    **Frank A. Farris.** *Creating Symmetry* (book page), <https://webpages.scu.edu/ftp/ffarris/CreatingSymmetry.html>. Search extract only; the
    first name and initial are from general knowledge, not checked.
  - Guest sampler and layers:
    **Inigo Quilez.** *Procedural orbit traps*, <https://iquilezles.org/articles/ftrapsprocedural/>. Page. Prior art for a live Mandelbrot
    trap in a Julia set.
    **W3C.** *Compositing and Blending Level 1*, <https://www.w3.org/TR/compositing-1/>. Part.
    **Ultra Fractal manual.** *Masks*, <https://www.ultrafractal.com/help/layers/masks.html>. Page.
  - Alternated maps:
    **Marius-F. Danca, M. Romera, G. Pastor.** *Alternated Julia Sets and Connectivity Properties.* Int. J. Bifurcation Chaos 19 (6),
    2123–2129, 2009, <https://doi.org/10.1142/S0218127409023962>. Record only.
    **Marius-F. Danca, Paul Bourke, Miguel Romera.** *Graphical exploration of the connectivity sets of alternated Julia sets; M, the set of
    disconnected alternated Julia sets.* Nonlinear Dynamics 73, 1155, 2013, <https://arxiv.org/abs/1810.06982>. Part.
    **Anca Radulescu, Ariel Pignatelli.** *Symbolic template iterations of complex quadratic maps.* 2015, <https://arxiv.org/abs/1503.05775>. Part.
  - Light and paint:
    **Laurent Belcour, Pascal Barla.** *A practical extension to microfacet theory for the modeling of varying iridescence.* ACM Trans.
    Graph. 36 (4), 2017, <https://doi.org/10.1145/3072959.3073620>. Part.
    **Bjørn Eske Sørensen.** *A revised Michel-Lévy interference colour chart based on first-principles calculations.* Eur. J. Mineralogy
    25 (1), 5–10, 2013, <https://doi.org/10.1127/0935-1221/2013/0025-2252>. Abstract.
    **Cassidy J. Curtis, Sean E. Anderson, Joshua E. Seims, Kurt W. Fleischer, David H. Salesin.** *Computer-generated watercolor.* SIGGRAPH
    1997, 421–430, <https://doi.org/10.1145/258734.258896>. Part (Kubelka-Munk layer equations).
    **Šárka Sochorová, Ondřej Jamriška.** *Practical pigment mixing for digital painting.* ACM Trans. Graph. 40 (6), 2021,
    <https://doi.org/10.1145/3478513.3480549>; code *Mixbox*, <https://github.com/scrtwpns/mixbox> (CC BY-NC 4.0, so neither code nor table may be
    used in FF). Part.
    **W3C.** *Portable Network Graphics (PNG) Specification (Third Edition)*, <https://www.w3.org/TR/png-3/>. Search extract only.
  - 3D looks:
    **Guillaume Cordonnier, Jean Braun, Marie-Paule Cani, Bedrich Benes, Éric Galin, Adrien Peytavie, Éric Guérin.** *Large Scale Terrain
    Generation from Tectonic Uplift and Fluvial Erosion.* Computer Graphics Forum 35 (2), 165–175, 2016,
    <https://doi.org/10.1111/cgf.12820>. Abstract.
    **Jean Braun, Sean D. Willett.** *A very efficient O(n), implicit and parallel method to solve the stream power equation governing fluvial
    incision and landscape evolution.* Geomorphology 180–181, 170–179, 2013, <https://doi.org/10.1016/j.geomorph.2012.10.008>. Abstract.
    **Kento Nakamura, Kazushi Ahara.** *Sphairahedra and Three-Dimensional Fractals.* Bridges 2018,
    <https://archive.bridgesmathart.org/2018/bridges2018-171.html>. Part.
    **Syntopia (Mikael Hvidtfeldt Christensen).** *Fragmentarium*, <https://github.com/Syntopia/Fragmentarium>. File list only (4D Julia shaders).
  - Pictures from algebra:
    **Katherine E. Stange.** *Visualising the arithmetic of imaginary quadratic fields.* 2014, <https://arxiv.org/abs/1410.0417>. Part (Schmidt
    arrangements, circle counts).
    **John C. Baez.** *The Beauty of Roots.* Notices Amer. Math. Soc. 70, 1495–1497, 2023, <https://arxiv.org/abs/2310.00326>. Abstract. The
    research notes also name J. Daniel Christensen and Sam Derbyshire; the arXiv record lists Baez alone, so this is unconfirmed.
    **Danny Calegari, Sarah Koch, Alden Walker.** *Roots, Schottky semigroups, and a proof of Bandt's Conjecture.* 2014,
    <https://arxiv.org/abs/1410.8542>. Part.
    **Greg Egan.** *Littlewood applet*, <https://gregegan.net/SCIENCE/Littlewood/Littlewood.html>. Search extract only. Prior art for zooming.
    **William Duke, Stephan Ramon Garcia, Bob Lutz.** *The graphic nature of Gaussian periods.* 2012, <https://arxiv.org/abs/1212.6825>. Part.
  - Preset pack:
    **Jos Leys.** *The mathematics behind the Droste effect*, <https://www.josleys.com/article_show.php?id=82>. Part.
    **B. de Smit, H. W. Lenstra Jr.** (Escher's *Print Gallery*), 2003,
    <https://pub.math.leidenuniv.nl/~smitbde/papers/2003-de_smit-lenstra-escher.pdf>. Search extract only; the page did not answer on
    2026-12-25, so title and venue are not given here.
    **CindyJS gallery.** *Julia set* (JuliaConjugated), <https://www.cindyjs.org/gallery/main/JuliaConjugated/>. Part. Close prior art for a
    Droste-twisted Julia set.
    **Robert L. Devaney.** *The McMullen domain: Satellite Mandelbrot sets and Sierpinski holes.* Conformal Geometry and Dynamics 11, 164–191,
    2007, <https://doi.org/10.1090/S1088-4173-07-00166-X>. Search extract only.
    **Jordi Canela, Núria Fagella, Antonio Garijo.** *On a Family of Rational Perturbations of the Doubling Map.* 2015,
    <https://arxiv.org/abs/1501.03647>. Part.
    **Johannes Rueckert, Dierk Schleicher.** *On Newton's Method for Entire Functions.* J. London Math. Soc. (2) 75, 659–676, 2007,
    <https://arxiv.org/abs/math/0505652>. Search extract only.
    **Jane Hawkins, McClure** (parametrised dynamics of the Weierstrass elliptic function), 2011,
    <https://janehawkins.web.unc.edu/wp-content/uploads/sites/17111/2018/07/hawk-mccl-2011.pdf>. Search extract only; exact title, venue and
    McClure's first name not confirmed.
  - Mutation sheet:
    **Karl Sims.** *Artificial evolution for computer graphics.* SIGGRAPH 1991, 319–328, <https://doi.org/10.1145/122718.122752>. Part.
    **Jean-Baptiste Mouret, Jeff Clune.** *Illuminating search spaces by mapping elites.* 2015, <https://arxiv.org/abs/1504.04909>. Abstract.
    **Jon McCormack, Camilo Cruz Gambardella.** *Complexity and Aesthetics in Generative and Evolutionary Art.* 2022,
    <https://arxiv.org/abs/2201.01470>. Part.
  - Flash and stripe checker:
    **W3C.** *Understanding Success Criterion 2.3.1: Three Flashes or Below Threshold* (WCAG 2.2),
    <https://www.w3.org/WAI/WCAG22/Understanding/three-flashes-or-below-threshold.html>. Page.
    **ITU-R.** Recommendation BT.1702-3 (11/2023), guidance on photosensitive epileptic seizures caused by television,
    <https://www.itu.int/dms_pubrec/itu-r/rec/bt/R-REC-BT.1702-3-202311-I!!PDF-E.pdf>. Part.
  - Additions to filed issues:
    **Karl Sims.** *Reaction-Diffusion Tutorial*, <https://www.karlsims.com/rd.html>. Page (feed and kill rates varied over the grid).
  Added 2026-12-25 (idea cards, no issues).

---

## Corrected attributions

When an entry is corrected (a wrong author, title, year, venue, URL or anchor), the old form is
recorded here. The credit history then stays visible, and anyone who saw the old credit can see
where it went. The citation guard's `--base` check passes because the old form is still on this
page. The convention:

- **Change the entry in place, then add a line here:** the old form (bold for a name, `<URL>` for a
  link), the new form, the date and the PR or issue, and why.
- **Renamed anchors keep their old `<a id>`** next to the new one, so existing links keep working.
- **Only corrections that are confirmed go here.** If it isn't settled, it goes under
  [Citations awaiting verification](#citations-awaiting-verification).
- **Never use this section to remove a credit.** A source that was credited but turns out unused is
  still credited. It was part of the project's history.

Corrections so far:

- 2026-12-25 (#2129). **Draves & Reckase, flame paper**: the authors, dates and lack of a venue are now read from
  the PDF. Old form under awaiting verification, in full:
- **Scott Draves (and Erik Reckase?), *The Fractal Flame Algorithm*** — the log-density display with
  gamma (alpha = log hits / log max hits, colour x alpha^(1/gamma)) that `FlameRenderer` and the Cosmic
  Web Depth colouring (#2021) use. Only secondary sources were read (Wikipedia, "Fractal flame",
  reference 4, pointing at <https://flam3.com/flame_draves.pdf>); the PDF (22.5 MB) was not opened, so
  the authors as printed, date and any venue are unconfirmed.
- 2026-12-25 (#2129). **Fornæss & Sibony 1991**: volume, issue, pages and date now from the Crossref record. Old form
  under awaiting verification: **John Erik Fornæss, Nessim Sibony, *Random iterations of rational functions***, without
  volume, pages or year.
- 2026-11-21 (#1947). Semerák & Suková 2010 (part I): volume and pages now from the arXiv record (MNRAS 404,
  545–574). Old form in the entry: **Volume / pages not verified.** Old form under awaiting verification:
  **Semerák & Suková 2010** — MNRAS volume / pages of part I (#1947).
- 2026-11-21 (#1946). *Mixmaster chaos* (arXiv:gr-qc/0011001): authors and journal now known (Motter &
  Letelier, Phys. Lett. A 285, 127). Old form in the entry: **Authors and journal
  not verified.** Old form under awaiting verification: ***Mixmaster chaos*** — arXiv:gr-qc/0011001 (#1946): authors and journal.
- 2026-11-21 (#1945). Comments on Levin 2000: the two comments are now identified from their arXiv records
  (Hughes: gr-qc/0101024, PRL 85, 5480; Cornish: gr-qc/0101041, PRL 85, 3980). Old form in the entry:
  **Which arXiv number is whose, and the journal references, are not verified.** Old form under awaiting
  verification: **Comments on Levin 2000** — which of arXiv:gr-qc/0101024 / gr-qc/0101041 is Hughes's and which is
  Cornish's, and their journal references (#1945).
- 2026-11-21 (#1943). Zotos 2016 now has its volume, issue and article number (361 (6), 181) and DOI, checked
  against Crossref. Old form in the entry: **Volume / article number not verified.** Old form under
  awaiting verification: **Zotos 2016** — Astrophysics and Space Science volume / article number for arXiv:1608.08610 (#1943).
- 2026-11-21 (#1942). Now the full entry `#henon-heiles-1964`, Astron. J. 69, 73, DOI 10.1086/109234,
  checked against NASA ADS. Old form under awaiting verification: **Hénon & Heiles 1964** — the original paper defining the Hénon–Heiles potential (#1942): full
  reference not yet checked.
- 2026-11-20 (#1928). **Papapetrou 1947** — was listed under awaiting verification as *Proc. R. Irish
  Acad. A 51, 191 (Majumdar–Papapetrou solutions, #1922): title not identified*; now the full entry
  `#papapetrou-1947`, *A static solution of the equations of the gravitational field for an arbitrary
  charge-distribution*, 51, 191–204, checked against INSPIRE and MathSciNet (MR0026458).
- 2026-10-25 (#1450). **Kevin I. Martin** — was *"Superfractalthing: Mandelbrot Set Calculation in
  High Precision", Bulletin of the Mandel-machine project, 2014*; now *SuperFractalThing* /
  *Superfractalthing Maths*, 2013, with the fractalforums.com announcement. No "Mandel-machine
  bulletin" publication could be identified.
- 2026-10-25 (#1450). **Botond Kósa** — was credited with *KallesFraktaler2* (linked to
  <https://github.com/edyoung/kalles-fraktaler-2>); now credited with *Mandel Machine*. Kalles
  Fraktaler is credited to **Karl Runmo** and KF2+ to Claude Heiland-Allen. The old link is under
  awaiting verification.
- 2026-11-03 (#1638). **rith** — the report's entry said *"Not public, so there is no URL"*. That still
  holds for the DM, but the benchmark has since been posted publicly, at
  <https://fractalforums.org/index.php?topic=5686.0> (URL from #1638). That post is now its own entry,
  `#rith-benchmark-thread`.
- 2026-11-01 (PR #1618). **rith** — the 0.7.1 benchmark report was *"submitted 2026 (received
  2026-11-01) … Thread URL and exact date not recorded"*; now *a private direct message to the FF
  author on fractalforums.org, received 2026-11-01*, with no URL because it isn't public. Confirmed
  by the recipient.
- 2026-10-25 (#1450). **Yuhao Zhu** — was credited with *Higher-precision arithmetic via
  double-double and quad-double*; the QD work is now credited to **Yozo Hida, Xiaoye S. Li, David H.
  Bailey**. The Zhu attribution is under awaiting verification.

---

## How to cite

When introducing a piece of mathematics or an algorithm in a doc page, link inline like this:

```markdown
The smoothed escape count follows [(Linas Vepstas 1997)](../Resources-Bibliography.md#linas-vepstas-smooth-iter).
```

…and ensure the anchor exists here. If it does not yet, add it as a one-line stub under the right
section and let the next pass flesh it out. The cost of a stub is zero; the cost of an unverifiable
claim is the trust readers put in the doc.

Before pushing, run the citation guard; CI runs it on every pull request:

```bash
python Tools/CitationGuard/citation_guard.py
```
