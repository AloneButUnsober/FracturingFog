---
id: library/scattering/spinning-binaries
title: Spinning Binaries
aliases: [MathSpinningBinaryText, Spinning Binaries]
category: library/scattering
contexts: [type.SpinningBinaryBasins]
related: []
types: [SpinningBinaryBasins]
order: 5
---

# Spinning Binaries

## Spinning Binaries

Two spinning compact bodies (black holes or neutron stars) in
orbit, evolved with post-Newtonian equations of motion: Newton,
1PN and 2PN corrections, spin-orbit and spin-spin coupling, the
precession of both spins, and optionally 2.5PN radiation
reaction (gravitational-wave losses). The equations are Kidder's
(1995), the ones Levin (2000) used. Units: total mass m = 1,
G = c = 1.

Each pixel is one binary. Across: the initial polar angle of
spin 1; up: that of spin 2 (radians from the initial orbital
axis; 'Spin azimuth 1 / 2' set the other two angles). The pair
starts at separation r0 with speed v0 at right angles to it.

### The dispute: read this first

Levin (2000) reported that these binaries are chaotic and that
the boundaries between outcomes are fractal. That claim is
disputed in print. Comments by Hughes and by Cornish (2000)
argue that radiation reaction removes the chaos or that it does
not matter for detection; Schnittman & Rasio (2001) found no
chaos with Lyapunov exponents, Cornish & Levin (2002) replied,
and Hartl & Buonanno (2005) found none for realistic spins on
quasi-circular orbits. Fracturing Fog does not settle it. The
edges you see are fractal-looking at finite
resolution: zoom in and judge for yourself, and use the
'Radiation reaction' switch to compare the two cases.
Post-Newtonian equations are also only approximations, poorest
at the small separations where the structure appears.

### Outcomes

```text
Fates (default), Levin's conservative criteria:
  merged         (separation below the merge radius, default 2),
  separated      (past the separation radius, default 1000),
  still orbiting after the orbit cap (default 50 orbits).
Merger side, after Levin's dissipative figure: merged with the
separation vector above the initial orbital plane, merged below
it, separated, or still orbiting (interior colour).
Each outcome has its own Okabe-Ito colour (colour-blind safe),
darker for more orbits. A Billiard theme colours them directly.
Relief 3D uses the orbit count as height.
```

Colour by (#2262, View tab; batch key PhysicsColourBy) shows
something other than the fate: Time, ln(1 + time), and Steps, ln(1 +
integrator steps), go through the active palette; FinalAngle is the
orbital phase at the end, one turn on the blue-amber Phase Wheel,
drawn for trajectories with no fate too. Channel scale
(PhysicsChannelScale, animatable) sets how fast the palette cycles.
Hue = fate, brightness = this channel (PhysicsShadeFates) keeps each
fate's colour and draws the channel as brightness stripes on it.

Megno, Fli and Ftle under Colour by (#2149) show how fast launches next to
each other part: regular motion against chaos, each on its own fixed
scale ([Chaos indicators](../../guide/chaos-indicators.md)).

FtleMax and Lyapunov (#2234) do the same over every direction: the
fastest growth over the directions in the picture, and one exponent of
the Lyapunov spectrum (batch: PhysicsColourBy, PhysicsLyapunovIndex). Both run
on the CPU. Chaos at the view centre, under the parameters, lists every
exponent of the launch in the middle of the view.

The merge radius is Fracturing Fog's choice: Levin's text gives
no number for it.

### Settings

Mass ratio m2/m1, spins chi1 = S1/m1^2 and chi2, spin azimuths,
initial separation r0 and speed v0, radiation reaction on/off,
outcome mode, merge radius, separation radius, orbit cap,
integrator tolerance.

### Presets

Spinning Binary - Levin Conservative
Spinning Binary - Conservative Close-Up
Spinning Binary - Radiation Reaction On
Spinning Binary - Merger Side (Dissipative)
Spinning Binary - No Spins

Bound animations:
Spinning binary: spin-up
Spinning binary: speed sweep

### Checks built into the tests

Each transcribed term is checked against Kidder's own conserved
energy and angular momentum; spin lengths stay fixed; without
spins the orbit stays in its plane and the map is one colour;
with radiation reaction a circular binary merges in about the
time the formula of Peters (1964) gives.

### Cost

Slow: every pixel integrates a 13-variable system for up to
the orbit cap (seconds for a small frame, minutes for a large
one). Use the drag preview and small frames to explore.

With the GPU allowed (see below) the binaries run on the GPU
(D3D11, else Vulkan) with the same equations and integrator,
step for step. Double precision gives the CPU's outcome on every
pixel tested, but on most consumer cards doubles are slow (the GT
710 runs them at a tenth of the CPU's speed); Single precision, its
tolerance floored at 2e-5, is a few times faster than the CPU and
moves a few boundary pixels. FF_GPU_ODE picks gpu / cpu / auto
(auto measures the first GPU frame and keeps the faster).

In the live view the GPU is used when GPU compute is on (Ctrl+G).
Exports, posters and --batch keep the earlier rule: the GPU only
with GPU render on (Lighting & FX), and never with --gpu off.

Live frames (#2197): while you drag, zoom, change a parameter or
play an animation, a family in double precision can trace in single
precision (fp32) on the GPU, then renders one more frame in double
once the view is still. Control Center > Performance > Physics live
precision: Auto (fp32 when faster than the CPU), fp32 always, or
Double (no fp32). The status bar shows [GPU fp32 live: card] on such a
frame. Export, video, posters and --batch always render final.

### Batch

```text
Every setting is a --param key:
  --fractal SpinningBinaryBasins --x 0 --y 0 --zoom 0.557
  --param SpinBinRadiationReaction=true
Keys: SpinBinMassRatio, SpinBinChi1, SpinBinChi2, SpinBinPhi1,
SpinBinPhi2, SpinBinSeparation, SpinBinVelocity,
SpinBinRadiationReaction, SpinBinOutcome, SpinBinMergeRadius,
SpinBinSeparateRadius, SpinBinMaxOrbits, SpinBinTolerance.
Built-in presets render headless with --region "name".
```

### Relief 3D: time as terrain

In Relief 3D, set **Height from** to **Physical** (#2282). Choose **Time** as the field: the ground is the number of orbits to the outcome. There
is no potential field for this family, so **Potential** says so and the usual height is used. More: [Relief 3D guide, Physical height](../../../User/Relief3D-Guide.md#physical-height-2282).

### Sources

J. Levin, 'Gravity waves, chaos, and spinning compact
binaries', Physical Review Letters 84, 3515 (2000).
L. E. Kidder, Physical Review D 52, 821 (1995): the equations.
S. A. Hughes, PRL 85, 5480 (2000) and N. J. Cornish, PRL 85,
3980 (2000): comments on Levin.
J. D. Schnittman & F. A. Rasio, PRL 87, 121101 (2001);
N. J. Cornish & J. Levin, PRL 89, 179001 (2002);
M. D. Hartl & A. Buonanno, PRD 71, 024027 (2005).
P. C. Peters, Physical Review 136, B1224 (1964): the
coalescence time used in the tests.
Levin's figures show this kind of map; Fracturing Fog adds an
interactive and batch explorer.
Full entries: Docs/Resources-Bibliography.md.

## Sources

The works this page draws on are credited in the bibliography:

- [Frontier & theoretical fractal R&D](../../../Resources-Bibliography.md#frontier--theoretical-fractal-rd)
- [Lawrence E. Kidder](../../../Resources-Bibliography.md#kidder-1995)

Each outcome's colour and its share of the frame: Params, *Categories* ([Category colours and legend](../../guide/category-colours.md)).

How fractal the boundaries are, as figures or as a picture: Params, *Basin boundaries* ([Basin boundaries, entropy and dimension](../../guide/basin-measures.md)).

Much of the frame one flat colour? Params, *Solid blocks*, skips tracing the inside of it ([Solid blocks](../../guide/solid-blocks.md)).
