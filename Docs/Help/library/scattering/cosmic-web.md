---
id: library/scattering/cosmic-web
title: Cosmic Web
aliases: [MathCosmicWebText, Cosmic Web]
category: library/scattering
contexts: [type.CosmicWeb]
related: []
types: [CosmicWeb]
order: 12
---

# Cosmic Web

## Cosmic Web

A box of model galaxies, seen in 3D. Right-drag to orbit, the wheel
to move in and out. Galaxies are drawn as points. Colour Depth (the
default): the theme runs from the front of the box to the back, and
a pixel is brighter where more galaxies line up along the view (log
density raised to 1/gamma: the log-density display of fractal flames,
Draves). Colour Density: the theme shows the log density itself.
Depth fade dims the back of the box.

```text
Generator: Soneira & Peebles (1978)
Their 'computer model universe' (Astron. J. 83, 845) was built to
match the clustering of the Lick galaxy catalogue. Galaxies come in
clumps placed at random in space. Each clump is a hierarchy:
  Dumbbell (their final model): a pair of sub-clumps at a fixed
    separation (11.35 Mpc/h) in a random direction; each of those
    splits into a pair 1.10 times closer, then 1.76 times closer at
    every further level. A galaxy sits at each end of the last pair,
    so a clump of L levels has 2^L galaxies.
  UniformSphere (their earlier model): eta sub-clumps placed at
    random inside a sphere, each lambda times smaller, and so on.
Levels: TableI draws the number of levels of each clump from their
Table I (7 to 12 levels, 128 to 4096 galaxies); a few very rich
clumps among many poor ones gave them the right three- and
four-point correlations. Fixed gives every clump the same number.
```

Generator: Zel'dovich approximation (1970)
Particles start on a uniform N^3 grid and move in straight lines,
x = q + D s(q), pushed by a Gaussian random density field: white
noise, filtered in Fourier space to a power spectrum P(k) ~ k^n
(Bertschinger's method). The push s is the gradient of the field's
potential (div s = -delta), so particles leave the underdense regions
and pile up where the field is high. Where neighbouring particles
cross, sheets ('pancakes') form, then filaments and knots between
them, the cosmic web. Zeldovich showed the first infinite density
forms on flat discs: collapse along one axis, almost never along
two or three at once. For a Gaussian field a point is being squeezed
along all three axes only 8% of the time (Doroshkevich, quoted in
his paper; FF's field reproduces it). D grows with time (in a flat,
matter-only universe in step with the scale factor, his Eq. A.5): it
is the rms linear density contrast, so sheets start to form near
D = 1. Animate D to
watch the web form; only the displacement is redone, not the field.
Settings: Particles per side (16 to 256; 256 is 16.8 million points
and needs about 2 GB while the field is built), Spectral index n
(lower = more large-scale power, bigger voids), Smoothing (cells),
Growth D. The approximation ignores gravity after the start: past
shell crossing the particles stream on through the structures
instead of staying in them (Zeldovich notes his density formula no
longer applies there; real matter stays in the discs and shocks), so
the web blurs as D keeps growing.

Generator: Voronoi clustering model (van de Weygaert)
Random nuclei split the box into Voronoi cells (every place belongs to
its nearest nucleus); the cells are the voids, their walls are walls
of galaxies, their edges filaments and their corners (vertices) rich
clusters. As van de Weygaert describes it (arXiv:0707.2877, 2007), a
galaxy starts at a random place in a cell and moves straight out from
the nucleus until it meets a wall; a filament galaxy then slides along
the wall to an edge, and a cluster galaxy along the edge to a vertex.
Field galaxies stay where they start. Each structure is given a
Gaussian width. FF finds each wall, edge and vertex exactly from the
nuclei without building the tessellation (the box is periodic).
Settings: Nuclei (64 in a 100 Mpc/h box: cells about 25 Mpc/h apart),
Galaxies, the Field / Wall / Filament / Cluster weights, Width.
Measured: a walls-only sample has D(r) near 2 and a filaments-only one
near 1, between the width and the cell size.

Comparing the generators
The Compare presets give each generator 262,144 galaxies and measure
D(r): Soneira-Peebles is self-similar (a flat D(r) at the model's
1.23 while the clump pairs dominate); Zel'dovich sits a little below 3
on scales of a few Mpc/h; Voronoi swings from 3 inside its width down
towards 1 (filaments and clusters) and back to 3 at the cell size.
None of them is the real web, which Einasto (2026) describes with two
regimes and a break near 3 Mpc/h; the Voronoi Two Regimes preset shows
how a model with a chosen structure width makes such a break.

Dimension
Inside a clump the density falls off as a power of size, so between
the smallest and largest clump sizes the galaxies form a fractal of
dimension D = log eta / log lambda (their Eq. 4): 1.23 for the final
model (eta 2, lambda 1.76), 2 for eta 4, lambda 2. Above the clump
size the galaxies are uncorrelated and the box looks uniform (D = 3);
below the last pair there is nothing.

Not the real universe
This is a statistical model, not a simulation of gravity. The real
cosmic web is not one fractal of a single dimension either: from
galaxy surveys the dimension measured from the correlation function
changes near 3 Mpc/h (inside halos and clusters versus their
arrangement along filaments) and rises to 3 by about 100 Mpc/h,
where the universe becomes homogeneous (Einasto 2026, a review).

```text
Measuring D(r)
Tick Measure D(r) and FF measures the fractal dimension function of
the points with the chain Einasto (2026) reviews:
  xi(r)    = DD(r) / RR(r) - 1     (the natural estimator, Eq. 2)
  g(r)     = 1 + xi(r)             (the structure function)
  gamma(r) = d log g / d log r     (Eq. 3)
  D(r) = 3 + gamma(r)              (Eq. 4)
DD counts the pairs of points (a random sample of them; the sample
size is shown) in logarithmic bins of separation r, from 1/1000 to 1/4
of the box side. RR is the count a uniform random set would give,
known exactly for a periodic box. gamma is the slope of log g against
log r over five neighbouring bins; a bin with too few pairs is left
out.
```

How to read it: D(r) is the dimension of the set as seen at scale r.
D = 3 means uniform at that scale (no clustering); a line of points
gives 1, a sheet 2. A single fractal gives a flat D(r). Inside the
Soneira-Peebles clumps, where xi is much larger than 1, D(r) sits near
the model's log eta / log lambda (dashed green in the inset); where xi
falls towards 1 the uncorrelated pairs between clumps take over and
D(r) climbs towards 3 (D(r) uses 1 + xi, not xi). For the real web Einasto (2026) describes two regimes with a
change near 3 Mpc/h: below it D(r) is set by the inside of halos and
clusters, above it by how the halos are strung along filaments, and
D reaches 3 near 100 Mpc/h. The Zel'dovich web is smoothed at the grid
scale, so its D(r) means little below a couple of cells; with n = -2
much of its power is on the largest scales, and a 100 Mpc/h box stays
below 3 out to a quarter of the box.

The status bar adds D at 0.3, 1, 3 and 10 Mpc/h (scaled with the box:
these are for 100 Mpc/h). Draw D(r) inset plots it along the bottom
of the frame (orange; dashed sky blue is D = 3), and batch and poster
exports carry it. The measurement is cached per point set, so camera
moves do not repeat it; more sample points mean less noise at small r
and time growing as the square (20,000 points: well under a second).

Volume render
Render = Volume draws the points as glowing gas instead of dots. The
particles are deposited on a density grid of 32 to 256 cells per side
by cloud-in-cell assignment (each particle shares its mass among the 8
nearest cells; Birdsall and Fuss 1969), optionally smoothed, mapped to
log density, and raymarched: each step along a ray absorbs light in
proportion to the density (Volume opacity) and adds the theme colour,
brightened by Volume brightness and density^(1/gamma) (the standard
emission-absorption model of volume rendering). Colour Depth colours by
depth across the box, Density by density.
It runs on the GPU when there is one (D3D11, else Vulkan; the
FF_GPU_COSMIC_WEB variable picks auto, cpu, d3d11 or vulkan) and on the
CPU otherwise, with the same result to a unit or so per colour channel.
The grid is kept between frames, so orbiting only re-marches. The
status bar shows the grid, its peak density, the steps, the backend
and the time. Sparse point sets (Soneira-Peebles) look grainy as a
volume; the Zel'dovich particles suit it. Splat stays the default.

Settings: Generator, Placement, eta (UniformSphere), lambda, First
ratio (d1/d2), Top size (d1 or the sphere radius, Mpc/h), Levels,
Clumps, Box size (periodic, Mpc/h), Seed, Point cap (whole clumps past
it are dropped; the status bar says so), Point size, Depth fade, Colour,
Gamma, Measure D(r), D(r) sample, Draw D(r) inset, Render, Volume
grid, smoothing, opacity, brightness and steps, the Voronoi settings
(Nuclei, Galaxies, weights, Width), and
the camera (distance in box sides, azimuth, polar angle).

The status bar shows the galaxy and clump counts and the model's D
(Soneira-Peebles), the grid, spectrum and D (Zel'dovich), or the
nuclei, cell spacing, weights and width (Voronoi).

```text
Presets:
  Cosmic Web - Soneira-Peebles Final Model        their final model
  Cosmic Web - Rich Clumps                        forty 12-level clumps
  Cosmic Web - Uniform Sphere Clumps (D = 2)      the earlier placement
  Cosmic Web - Zeldovich Web Forming              D = 1, animated
  Cosmic Web - Zeldovich Mature Web               past shell crossing
  Cosmic Web - Measured D(r)                      the D(r) inset
  Cosmic Web - Zeldovich Volume                   the web as gas
  Cosmic Web - Compare: Soneira-Peebles           262,144 galaxies, D(r)
  Cosmic Web - Compare: Zeldovich                 262,144 galaxies, D(r)
  Cosmic Web - Compare: Voronoi                   262,144 galaxies, D(r)
  Cosmic Web - Voronoi Two Regimes                a D(r) break

Batch: every setting is a --param CosmicWeb* key, the camera is
Cam3DFamily=CosmicWeb with Cam3DDistance / Cam3DTheta / Cam3DPhi, e.g.
  --param CosmicWebLambda=2 --param Cam3DTheta=1.2
Sources: Docs/Resources-Bibliography.md.
```

## Sources

The works this page draws on are credited in the bibliography:

- [Universe zoom & orbital dynamics](../../../Resources-Bibliography.md#universe-zoom--orbital-dynamics)
- [Ya. B. Zeldovich](../../../Resources-Bibliography.md#zeldovich-1970)
- [R. M. Soneira, P. J. E. Peebles](../../../Resources-Bibliography.md#soneira-peebles-1978)
