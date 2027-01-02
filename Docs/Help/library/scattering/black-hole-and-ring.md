---
id: library/scattering/black-hole-and-ring
title: Black Hole + Ring
aliases: [MathBlackHoleRingText, Black Hole + Ring]
category: library/scattering
contexts: [type.BlackHoleRingOrbits]
related: []
types: [BlackHoleRingOrbits]
order: 7
---

# Black Hole + Ring

## Black Hole + Ring

A non-spinning black hole with a thin ring of matter around it,
in exact general relativity: the Weyl superposition of a
Schwarzschild black hole and a Bach-Weyl ring, as in the series
by Semerak & Sukova ('Free motion around black holes with discs
or rings: between integrability and chaos', from 2010). Around a
bare black hole a free particle's motion is integrable (regular);
the ring's extra pull breaks that, and orbits become chaotic.

Units: the black hole mass M = 1. Every particle has the same
energy E and angular momentum l about the axis.

### Poincare section (default)

A row of orbits starts on the equatorial plane across the visible
radii, at rest radially and moving up. Each is followed for a long
time and every crossing of the equatorial plane (either way) is
plotted: across, the radius r; up, the radial velocity u^r (times
'Velocity scale', because the two differ by a factor of about a
hundred). A regular orbit's crossings line up on a closed curve;
a chaotic orbit's scatter over a region. Without the ring every
orbit is a closed curve; with it, islands, island chains and a
chaotic sea appear.
Colour by orbit (default): each orbit its own Okabe-Ito colour
(colour-blind safe). Density: crossings per pixel through the
palette. Dark grey: the accessible region; near black: outside it; a
darker band left of r = 2.05M: the black hole itself; a thin
line at the ring's radius: the ring (no launch that close to it).

### Fates

Each section point is launched upward and coloured by whether the
particle falls into the black hole, hits the ring, escapes, or is
still bound at the time limit (interior colour). Slow: every bound
orbit runs to the limit.

Colour by (#2262, View tab; batch key PhysicsColourBy) shows
something other than the fate: Time, ln(1 + time), and Steps, ln(1 +
integrator steps), go through the active palette; FinalAngle is the
angle from the symmetry axis where the particle ended, one turn on
the blue-amber Phase Wheel, drawn for trajectories with no fate too.
Channel scale (PhysicsChannelScale, animatable) sets how fast the
palette cycles. Hue = fate, brightness = this channel
(PhysicsShadeFates) keeps each fate's colour and draws the channel
as brightness stripes on it.

Megno, Fli and Ftle under Colour by (#2149) show how fast launches next to
each other part: regular motion against chaos, each on its own fixed
scale ([Chaos indicators](../../guide/chaos-indicators.md)).

FtleMax and Lyapunov (#2234) do the same over every direction: the
fastest growth over the directions in the picture, and one exponent of
the Lyapunov spectrum (batch: PhysicsColourBy, PhysicsLyapunovIndex). Both run
on the CPU. Chaos at the view centre, under the parameters, lists every
exponent of the launch in the middle of the view.

### How it is computed

The metric, potentials (Schwarzschild and Bach-Weyl, with complete
elliptic integrals) and geodesic equations are Semerak & Sukova's.
The metric function lambda has no closed form for the
superposition; Fracturing Fog carries it along each orbit (its
rate of change is local) and integrates it once from the axis at
launch, using the paper's closed form for the black hole alone
plus an integral for the ring and the cross term. (The paper's
closed form for the ring alone, as transcribed, did not match its
own gradient far from the ring, so it is not used.) The elliptic integrals use Gauss's
arithmetic-geometric mean (NIST DLMF 19.8). Fracturing Fog's own
choices: the ring radius r_ring is turned into the Weyl radius by
the equatorial relation the paper uses for the black hole; a
particle is captured below r = 2.05M (integration is inaccurate
near the horizon, as the paper notes) and stopped within 0.01M of
the ring.

### Settings

Ring mass (in units of M), ring radius, energy, angular momentum,
velocity scale, number of orbits, proper time per orbit (the
paper used 150000-250000M), time limit for fates, colouring,
integrator tolerance.

### Presets

Black Hole + Ring - Poincare Section
Black Hole + Ring - Without the Ring
Black Hole + Ring - Heavy Ring
Black Hole + Ring - Chaotic Sea
Black Hole + Ring - Section Density
Black Hole + Ring - Fates

Bound animations:
Black hole + ring: ring mass
Black hole + ring: energy

### On the GPU

The Fates view runs on the GPU when it is allowed (D3D11, else
Vulkan) with the same integrator and step control and the same
capture, ring-hit and escape tests (#2163). The ring's field needs
elliptic integrals (the arithmetic-geometric mean), log and exp in
double precision; FF runs log and exp as software double code ported
from Sun's FDLIBM library, since graphics cards have no double
log or exp. Always in double precision: close to the ring single
precision cannot tell the ring's elliptic modulus from 1 and gets
its pull badly wrong, so there is no Single setting and live frames
trace in double too. Pixels inside a basin get the CPU's fate; a
few boundary pixels can differ, as the CPU's own do when its
tolerance moves by an ulp. A card without double support stays on
the CPU. The Section view records every crossing of a few long
orbits and stays on the CPU.

In the live view the GPU is used when GPU compute is on (Ctrl+G).
Exports, posters and --batch use it only with GPU render on
(Lighting & FX), and never with --gpu off. FF_GPU_ODE picks gpu /
cpu / auto (auto measures the first GPU frame and keeps the
faster).
Live frames (dragging, animation) can trace in fp32 and settle in
double: Control Center > Performance > Physics live precision. The
status bar shows [GPU: card] for a double frame, [GPU fp32: card]
or [GPU fp32 live: card] for a single one, and [CPU: reason]
otherwise (in the Section view: "Section view").

### Batch

```text
Every setting is a --param key:
  --fractal BlackHoleRingOrbits --x 16 --y 0 --zoom 0.12
  --param BhRingMass=1 --param BhRingView=Fates
Keys: BhRingView, BhRingMass, BhRingRadius, BhRingEnergy,
BhRingAngularMomentum, BhRingVelocityScale, BhRingOrbits,
BhRingOrbitTime, BhRingFateTime, BhRingColour, BhRingTolerance.
Built-in presets render headless with --region "name".
```

### Relief 3D: time as terrain

In Relief 3D, set **Height from** to **Physical** (#2282). Choose **Time** as the field: the ground is the time to the fate (Fates view). There
is no potential field for this family, so **Potential** says so and the usual height is used. More: [Relief 3D guide, Physical height](../../../User/Relief3D-Guide.md#physical-height-2282).

### Sources

O. Semerak & P. Sukova, 'Free motion around black holes with
discs or rings: between integrability and chaos - I', Monthly
Notices of the Royal Astronomical Society 404, 545 (2010):
the metric, potentials, equations and the parameter values of the
presets. Parts II (2012) and III (2013) continue the study.
NIST Digital Library of Mathematical Functions, chapter 19: the
elliptic integrals.
Their sections show these pictures; Fracturing Fog adds an
interactive and batch explorer and the fates view.
Full entries: Docs/Resources-Bibliography.md.

## Sources

The works this page draws on are credited in the bibliography:

- [Frontier & theoretical fractal R&D](../../../Resources-Bibliography.md#frontier--theoretical-fractal-rd)

Each fate's colour and its share of the frame: Params, *Categories* ([Category colours and legend](../../guide/category-colours.md)).

How fractal the boundaries are, as figures or as a picture: Params, *Basin boundaries* ([Basin boundaries, entropy and dimension](../../guide/basin-measures.md)).

Much of the frame one flat colour? Params, *Solid blocks*, skips tracing the inside of it ([Solid blocks](../../guide/solid-blocks.md)).
