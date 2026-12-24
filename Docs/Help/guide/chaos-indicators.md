---
id: guide/chaos-indicators
title: Chaos indicators (MEGNO, FLI, FTLE)
aliases: [MEGNO, FLI, FTLE, Fast Lyapunov indicator, Finite-time Lyapunov exponent, Lyapunov exponent, Variational equations, Tangent vector, Regular and chaotic orbits, FtleTime, FtleMax, Lyapunov spectrum, PhysicsLyapunovIndex, Lagrangian coherent structures, Chaos at the view centre, InvariantDrift]
category: guide/colour
contexts: [params.chaos]
related: [Help/guide/lagrangian-descriptors.md, Help/authoring/physics-lab/colouring.md, Technical/Physics-DSL-DesignPlan.md]
types: [HenonHeilesBasins, ThreeBodyBasins, SpinningBinaryBasins, MixmasterBasins, MagnetisedBlackHole, BlackHoleRingOrbits, UserPotentialBasins, UserHamiltonianBasins, UserSystemBasins]
---

# Chaos indicators (MEGNO, FLI, FTLE)

Start two particles almost at the same place. If the motion is **regular**,
the gap between them grows slowly, about in step with the time. If it is
**chaotic**, the gap multiplies at a steady rate. Three choices under
**Colour by** in the physics types show how fast that gap grew, so islands of
regular motion and the chaos around them become visible even where no particle
ever leaves.

FF does not trace a second particle. It follows a tiny arrow to a neighbour
that is infinitely close, along the same trajectory. The outcome of each launch
stays exactly the same.

| Colour by | What it is | How to read it |
|---|---|---|
| Megno | mean growth of the gap, weighted towards later times | pale = 2, regular motion; blue = below 2; amber to brown = chaotic |
| Fli | the largest growth reached, as a logarithm | dark blue = none, yellow = a lot; regular launches stay low |
| Ftle | growth per unit of time | dark blue = none, yellow = fast |

Each has one fixed scale, whatever the theme, so pictures can be compared.
**Channel scale** (Palette scale on a User System) reaches the end of it
sooner. The colours differ in brightness as well as hue.

Try the preset *Henon-Heiles - MEGNO Section*: islands in a chaotic sea at an
energy where nothing can escape.

## Every direction at once

The three above follow one arrow. Two more choices follow several (#2234):

| Colour by | What it is | How to read it |
|---|---|---|
| FtleMax (*FTLE, launch plane*) | the fastest parting over every direction in the picture, per unit of time | dark blue = none, yellow = fast |
| Lyapunov | one exponent of the Lyapunov spectrum, or their sum | pale = 0; amber to brown = launches part; blue = they close in |

**FtleMax** is the finite-time Lyapunov exponent of the launch plane: the
picture's own two directions are carried along the trajectory, and the
direction that grew most counts. Its bright ridges mark the borders between
regions that move in different ways, also where every launch ends the same.

**Lyapunov** measures growth in as many directions as the motion has. Pick one
under **Exponent**:

- the 1st is the largest. Above 0 means chaos.
- the 2nd, 3rd, ... are the growth rates of the directions left over. A type
  has as many as its motion has directions: 4 for *Henon-Heiles Basins*, one per
  state variable for a User System. Past the last one there is no value, and
  the launch takes the colour of no outcome.
- the **sum** is how fast a small volume of launches grows. It is 0 when the
  motion keeps its energy and below 0 when friction takes it away. *Spinning
  Binary*, *Mixmaster* and *Black Hole and Ring* use variables or a clock in which
  volumes breathe a little, so their sum is small but not 0.

*Path length* shows such borders in another way, without the extra arrows
([Path length](lagrangian-descriptors.md)).

## The numbers for one launch

**Chaos at the view centre** under the parameters shows them all for the launch
in the middle of the view: press **Measure**. It lists every exponent and their
sum, MEGNO, FLI, the FTLE of the launch plane, and how far a User System's energy
and invariants drifted. For example, the Lorenz system gives about +0.91, 0 and
-14.57, with a sum of -13.67.

## With the outcomes

**Hue = fate, brightness = this channel** keeps each outcome's colour and runs
it from dark (no growth) to bright. Launches without an outcome take the
theme's interior colour then.

Two kinds of theme can use the values too:

- *Two Channels* in the Color Theme Editor has the pair `FtleTime`: growth per
  unit of time against the time to the outcome.
- A ColorGen theme reads them as `megno`, `fli`, `ftle`, `ftleMax`, `lyap1` to
  `lyap8` and `lyapSum`.

## Read them with care

- **The time limit matters.** MEGNO moves towards 2 slowly on a regular launch
  and keeps rising on a chaotic one. If the two are hard to tell apart, raise
  the time limit.
- **A launch that leaves early was measured only while it stayed.** Long and
  short stays side by side are not measured over the same time. The indicators
  are at their best where most launches stay to the limit.
- **Just below 2 is normal** near a stable orbit that repeats itself.
- **The numbers belong to one type.** They depend on the variables a type is
  written in, on its clock (the Mixmaster type counts arc length, not time) and
  on the first direction of the arrow. Compare views of one type, not two types.
- `Ftle` follows one arrow. That is close to the largest growth over a long
  time, not over a short one. `FtleMax` is the largest growth at any time.
- **Exponents settle slowly.** They are averages over the whole trajectory. A
  regular launch gives small numbers near 0, not exactly 0, and the exponents of
  a launch that leaves early say little.
- A map such as x -> x^2 at x = 0 can fold a direction away. Its exponent is
  minus infinity, drawn at the blue end.

## Where there is nothing to show

These keep their usual colours:

- the *Lagrange basins* view of the three-body type, which is a root finder and
  not a motion
- the *Section* view of Black Hole and Ring
- the User System launch volume, which keeps only each cell's fate and time
- a user system so large that its extra equations pass the size limit; the
  Colouring section then says so

Black Hole Shadows does not have these choices.

## Speed

A frame takes about two to four times as long as without them, on the CPU or
the GPU. The first GPU frame of a type also has to build a larger program once:
a second for the small systems, up to half a minute for *Mixmaster* and *Black
Hole and Ring* on Direct3D 11. It is stored for the next start.

*User Potential* and *User Hamiltonian* always run on the CPU, with these
choices or without them. *FtleMax*, and *Lyapunov* for any exponent but the
1st, run on the CPU for every type; the status bar says "CPU measurement".
Each extra direction costs about as much as the first one: the MEGNO Section
preset took 6 times as long as its plain view with *FtleMax*, and 8 times with
all four exponents.

## Batch

```text
--param PhysicsColourBy=Megno       (Megno, Fli, Ftle, FtleMax, Lyapunov)
--param HenonHeilesChannel=Megno    (Henon-Heiles Basins)
--param UserSysColourBy=Megno       (User System Basins)
--param PhysicsLyapunovIndex=2      (which exponent: 1 = largest, 0 = sum)
--param PhysicsShadeFates=true      (hue = fate)
--param PhysicsChannelScale=2       (HenonHeilesChannelScale,
                                     UserSysChannelScale)
--basin-stats launch.json           (the numbers for the centre launch,
                                     as centreLaunch in the file)
```

## Sources

MEGNO: Cincotta and Simó, *Simple tools to study global dynamics in
non-axisymmetric galactic potentials – I* (2000). Fast Lyapunov indicator:
Froeschlé, Lega and Gonczi, *Fast Lyapunov indicators. Application to asteroidal
motion* (1997). FF took the formulas from open papers that restate them: Skokos
(2010) for the equations of the arrow, FLI and FTLE; Maffione, Giordano and
Cincotta (2011) and Hinse, Christou and Alvarellos (2009) for MEGNO; Hubaux,
Libert and Carletti (2010) for MEGNO of a map. The Lyapunov spectrum with
re-orthonormalised arrows: Benettin, Galgani, Giorgilli and Strelcyn (1980). The
FTLE field and its ridges: Shadden, Lekien and Marsden (2005) and Haller (2015).
The Lorenz system: Lorenz (1963). The scale of FLI and FTLE is
Cividis (Nuñez, Anderton and Renslow 2018). The islands of the preset are those of Hénon
and Heiles (1964). Full entries:
[Resources and Bibliography](../../Resources-Bibliography.md#cincotta-simo-2000).
