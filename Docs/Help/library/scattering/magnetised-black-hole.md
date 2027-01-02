---
id: library/scattering/magnetised-black-hole
title: Magnetised Black Hole
aliases: [MathMagnetisedBlackHoleText, Magnetised Black Hole]
category: library/scattering
contexts: [type.MagnetisedBlackHole]
related: []
types: [MagnetisedBlackHole]
order: 4
---

# Magnetised Black Hole

## Magnetised Black Hole

```text
A charged particle near a black hole that sits in a uniform
magnetic field. The hole is Schwarzschild (not spinning, not
charged) and the field is Wald's exact test-field solution
(Wald 1974): far away it is uniform along the z axis. Gravity
pulls the particle in; the field makes it gyrate round the field
lines and lets it slide along them. Each particle ends one of
three ways:
  captured by the black hole,
  escaped upstream   (up the field, z -> +infinity),
  escaped downstream (down the field, z -> -infinity),
or is still undecided at the time limit (the theme's interior
colour). Bautista & Vega (2021) mapped these exit basins and
found them Wada: every boundary point touches all three.
```

Units follow their paper: lengths and proper time in horizon
radii r_g = 2M (the horizon is at 1), specific energy E,
specific canonical angular momentum l about the axis, and one
interaction strength b = qB r_g / 2m. The charge and the field
only ever appear as this product, so b = 0 is both 'no field'
and 'no charge': plain Schwarzschild motion.

### Kick view (default)

Bautista & Vega's launch. The particle starts on a circular
orbit in the equatorial plane and is kicked straight up the
field to energy E. Across: the orbit radius rho0; up: E. Grey
where no circular orbit exists or E is below the orbit's own
energy; near-black left of rho0 = 1.01, which is inside the hole. 'Orbit branch' picks the plus or minus family of
circular orbits. With the plus branch nothing escapes below
E = 1: far from the hole the potential is at least 1.

### Meridional view

Every point of a plane through the field axis is a launch at
the same E and l, in the direction 'Launch angle' (0 = outward
across the field, 90 = up it). The plane is drawn mirrored about
the axis. Grey: no launch has that energy there; the near-black
disc is the hole itself. Horizontal
launches give a map symmetric about the equator with the two
escapes swapped.

### Settings

Field strength b, orbit branch (Kick), energy, angular momentum
and launch angle (Meridional), escape height (|z| that counts
as escaped; Bautista & Vega used 1000, Fracturing Fog defaults
to 100 so frames stay quick: raise it with the time limit for
the closest match), time limit, integrator tolerance.
A particle counts as captured at 1.01 horizon radii.

### Colouring

Each fate its own Okabe-Ito colour (colour-blind safe), darker
for longer times. A Billiard theme colours the fates directly.
Relief 3D uses log proper time as height.

Colour by (#2262, View tab; batch key PhysicsColourBy) shows
something other than the fate: Time, ln(1 + time), and Steps, ln(1 +
integrator steps), go through the active palette; FinalAngle is the
polar angle theta where the particle ended, one turn on the blue-
amber Phase Wheel, drawn for trajectories with no fate too. Channel
scale (PhysicsChannelScale, animatable) sets how fast the palette
cycles. Hue = fate, brightness = this channel (PhysicsShadeFates)
keeps each fate's colour and draws the channel as brightness stripes
on it.

Megno, Fli and Ftle under Colour by (#2149) show how fast launches next to
each other part: regular motion against chaos, each on its own fixed
scale ([Chaos indicators](../../guide/chaos-indicators.md)).

FtleMax and Lyapunov (#2234) do the same over every direction: the
fastest growth over the directions in the picture, and one exponent of
the Lyapunov spectrum (batch: PhysicsColourBy, PhysicsLyapunovIndex). Both run
on the CPU. Chaos at the view centre, under the parameters, lists every
exponent of the launch in the middle of the view.

### Presets

Magnetised Black Hole - Kick Basins
Magnetised Black Hole - Kick Close-Up
Magnetised Black Hole - Minus Branch
Magnetised Black Hole - Strong Field
Magnetised Black Hole - Meridional Upward Launch
Magnetised Black Hole - Meridional, High Angular Momentum

Bound animations:
Magnetised black hole: field sweep
Magnetised black hole: turning launch

### Cost and anti-aliasing

One path per pixel with the Dormand-Prince integrator shared
with Black Hole Shadows; undecided particles run to the time
limit, so bound regions are the slow part. With a High / Ultra
/ Extreme quality preset, 'Adaptive anti-aliasing' re-traces
only the boundary pixels.

### On the GPU

With the GPU allowed the paths run on the GPU (D3D11, else Vulkan)
with the same integrator and step control and the same exits
(#2163). The field terms need sin and cos in double precision,
which graphics cards do not provide; FF runs them as software
double code ported from Sun's FDLIBM library. GPU precision: Double
(the default) gives the pixels inside a basin the CPU's fate (a few
boundary pixels can differ, as the CPU's own do when its tolerance
moves by an ulp); Single is faster on cards with slow doubles and
moves more boundary pixels.

In the live view the GPU is used when GPU compute is on (Ctrl+G).
Exports, posters and --batch use it only with GPU render on
(Lighting & FX), and never with --gpu off. FF_GPU_ODE picks gpu /
cpu / auto (auto measures the first GPU frame and keeps the
faster).
Live frames (dragging, animation) can trace in fp32 and settle in
double: Control Center > Performance > Physics live precision. The
status bar shows [GPU: card] for a double frame, [GPU fp32: card]
or [GPU fp32 live: card] for a single one, and [CPU: reason]
otherwise.

### Batch

```text
Every setting is a --param key:
  --fractal MagnetisedBlackHole --x 3.2 --y -1.5 --zoom 0.7
  --param MagBhField=0.5 --param MagBhView=Meridional
Keys: MagBhView, MagBhField, MagBhBranch, MagBhEnergy,
MagBhAngularMomentum, MagBhLaunchAngle, MagBhEscapeHeight,
MagBhMaxTime, MagBhTolerance, MagBhGpuPrecision (Double or
Single).
Built-in presets render headless with --region "name".
```

### Relief 3D: the potential as terrain

In Relief 3D, set **Height from** to **Physical** (#2282). In the Meridional view,
**Potential** makes the ground the effective potential U(R, z) at the launch angular momentum: 0 at
the horizon, with walls at the axis and where the field turns the charge back. The Kick view has no
potential of its own pixels. **Time** makes the ground the time to the outcome, in both views. More: [Relief 3D guide, Physical height](../../../User/Relief3D-Guide.md#physical-height-2282).

### Sources and prior art

R. M. Wald, 'Black hole in a uniform magnetic field', Physical
Review D 10, 1680 (1974): the field.
J. Bautista & I. Vega, 'Chaotic exits from a weakly magnetized
Schwarzschild black hole', Classical and Quantum Gravity 38,
155016 (2021): the exit basins, their Wada property, the units,
the effective potential and the Kick launch used here.
O. Kopacek, V. Karas, J. Kovar & Z. Stuchlik (2010) studied how
the trapped motion turns chaotic; Z. Stuchlik & M. Kolos and
A. M. Al Zahrani studied chaotic scattering and escape of
charged particles from magnetised black holes.
These basins are published (Bautista & Vega); Fracturing Fog
adds an interactive and batch explorer and the Meridional view.
Full entries: Docs/Resources-Bibliography.md.

## Sources

The works this page draws on are credited in the bibliography:

- [Frontier & theoretical fractal R&D](../../../Resources-Bibliography.md#frontier--theoretical-fractal-rd)
- [Joshua Bautista, Ian Vega](../../../Resources-Bibliography.md#bautista-vega-2021)

Each fate's colour and its share of the frame: Params, *Categories* ([Category colours and legend](../../guide/category-colours.md)).

How fractal the boundaries are, as figures or as a picture: Params, *Basin boundaries* ([Basin boundaries, entropy and dimension](../../guide/basin-measures.md)).

Much of the frame one flat colour? Params, *Solid blocks*, skips tracing the inside of it ([Solid blocks](../../guide/solid-blocks.md)).
