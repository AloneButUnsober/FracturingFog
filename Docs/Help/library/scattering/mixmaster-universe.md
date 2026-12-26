---
id: library/scattering/mixmaster-universe
title: Mixmaster Universe
aliases: [MathMixmasterText, Mixmaster Universe]
category: library/scattering
contexts: [type.MixmasterBasins]
related: []
types: [MixmasterBasins]
order: 6
---

# Mixmaster Universe

## Mixmaster Universe

A universe that is the same everywhere but stretches at
different rates in three directions (scale factors a, b, c):
the Bianchi IX or Mixmaster cosmology, without matter. Run back
towards the big bang it does not shrink smoothly. It passes
through Kasner epochs, in which two directions shrink and one
grows, and between them it bounces off curvature walls, which
reshuffles the three rates. Each epoch is labelled by a number
u (1 or more): large u means one direction shrinking much
faster than the others.

Cornish & Levin (1997) showed this is chaotic with
coordinate-independent fractal methods: start many universes,
follow each until it enters an epoch with u above a threshold
(u_exit), and colour it by which direction is collapsing
fastest then. The three outcome basins interleave on every
scale. Fracturing Fog draws that map.

### Views

Kasner (u, v) (default): Cornish & Levin's launch. The universe
starts in a Kasner epoch with parameters u (across) and v (up);
the volume is set so the Einstein constraint holds. Grey: no
launch (u below 1 or v not positive).
Anisotropy: their second launch. Fixed volume variable (Omega)
and expansion rates of a and b; the rate of c comes from the
constraint; the pixel is the shape (beta+ across, beta- up).

### Settings

u_exit (8 as in their basin pictures; 16 refines), Omega' of
the Kasner launch (1/3, theirs), Omega and the a and b rates of
the anisotropy launch (-1, 10 and 10, theirs), the arc-length
limit, integrator tolerance.

### How Fracturing Fog computes it

The equations are theirs ((ln a)'' = [(b^2 - c^2)^2 - a^4]/2 and
cyclically, with the constraint). The two papers print opposite
signs in the constraint; only the minus sign is kept by the
equations, and the tests check this. The run goes towards the
big bang. Three numerical choices are Fracturing Fog's own:
time is measured by arc length (the bounces slow the universe
down so much that ordinary time would need astronomical
values); the constraint is restored every few steps (its tiny
error would otherwise grow at each bounce); and 'in a Kasner
epoch' means every acceleration is below a thousandth of the
speed squared.

### Colouring

Each collapsing direction (a, b, c) has its own Okabe-Ito colour
(colour-blind safe), darker for longer runs. A Billiard theme
colours them directly. Relief 3D uses log arc length.

Colour by (#2262, View tab; batch key PhysicsColourBy) shows
something other than the fate: Time, ln(1 + time), and Steps, ln(1 +
integrator steps), go through the active palette; FinalAngle is the
direction of the final shape in the anisotropy plane (beta+, beta-),
one turn on the blue-amber Phase Wheel, drawn for trajectories with
no fate too. Channel scale (PhysicsChannelScale, animatable) sets
how fast the palette cycles. Hue = fate, brightness = this channel
(PhysicsShadeFates) keeps each fate's colour and draws the channel
as brightness stripes on it.

Megno, Fli and Ftle under Colour by (#2149) show how fast launches next to
each other part: regular motion against chaos, each on its own fixed
scale. Growth is counted per unit of arc length
([Chaos indicators](../../guide/chaos-indicators.md)).

FtleMax and Lyapunov (#2234) do the same over every direction: the
fastest growth over the directions in the picture, and one exponent of
the Lyapunov spectrum (batch: PhysicsColourBy, PhysicsLyapunovIndex). Both run
on the CPU. Chaos at the view centre, under the parameters, lists every
exponent of the launch in the middle of the view.

### Presets

Mixmaster - Kasner Basins
Mixmaster - Kasner Close-Up
Mixmaster - Late Exit
Mixmaster - Anisotropy Plane

Bound animations:
Mixmaster: exit threshold
Mixmaster: volume sweep

### On the GPU

With the GPU allowed the universes run on the GPU (D3D11, else
Vulkan) with the same integrator, Kasner exit test and constraint
correction every 32 steps (#2163). Always in double precision:
the scale factors e^(2 ln a) span almost the whole double range, far
past single precision, so there is no Single setting and live frames
trace in double too. The exponentials run as software double code
ported from Sun's FDLIBM library, since graphics cards have no
double exp. Pixels inside a basin get the CPU's fate; a few boundary
pixels can differ, as the CPU's own do when its tolerance moves by
an ulp. A card without double support stays on the CPU.

In the live view the GPU is used when GPU compute is on (Ctrl+G).
Exports, posters and --batch use it only with GPU render on
(Lighting & FX), and never with --gpu off. FF_GPU_ODE picks gpu /
cpu / auto (auto measures the first GPU frame and keeps the
faster).
The status bar shows [GPU: card] when the GPU ran and
[CPU: reason] when it did not.

### Batch

```text
Every setting is a --param key:
  --fractal MixmasterBasins --x 1.5 --y -0.5 --zoom 3.5
  --param MixUExit=16 --param MixView=Anisotropy
Keys: MixView, MixUExit, MixOmegaDot, MixOmega, MixAlphaDot,
MixBetaDot, MixMaxTime, MixTolerance.
Built-in presets render headless with --region "name".
```

### Relief 3D: time as terrain

In Relief 3D, set **Height from** to **Physical** (#2282). Choose **Time** as the field: the ground is the time to the exit. There
is no potential field for this family, so **Potential** says so and the usual height is used. More: [Relief 3D guide, Physical height](../../../User/Relief3D-Guide.md#physical-height-2282).

### Sources

N. J. Cornish & J. J. Levin, 'The mixmaster universe is
chaotic', Physical Review Letters 78, 998 (1997), and 'The
mixmaster universe: A chaotic Farey tale', Physical Review D 55,
7489 (1997): the equations, launches, outcome and u-map.
A. E. Motter & P. S. Letelier, 'Mixmaster chaos', Physics
Letters A 285, 127 (2001): finds oversights that leave the
Cornish-Levin method inconclusive, corrects them and confirms
the conclusion.
The u-map's topological entropy ln 2 is due to Rugh (as cited
by Cornish & Levin).
Cornish & Levin's figures show this map; Fracturing Fog adds an
interactive and batch explorer.
Full entries: Docs/Resources-Bibliography.md.

## Sources

The works this page draws on are credited in the bibliography:

- [Frontier & theoretical fractal R&D](../../../Resources-Bibliography.md#frontier--theoretical-fractal-rd)

Each direction's colour and its share of the frame: Params, *Categories* ([Category colours and legend](../../guide/category-colours.md)).

How fractal the boundaries are, as figures or as a picture: Params, *Basin boundaries* ([Basin boundaries, entropy and dimension](../../guide/basin-measures.md)).

Much of the frame one flat colour? Params, *Solid blocks*, skips tracing the inside of it ([Solid blocks](../../guide/solid-blocks.md)).
