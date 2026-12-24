---
id: guide/lagrangian-descriptors
title: Path length (Lagrangian descriptors)
aliases: [Lagrangian descriptor, Lagrangian descriptors, M function, Arc length, Path length, LagrangianForward, LagrangianBackward, LagrangianSum, PhysicsLagrangianWindow, PhysicsLagrangianNorm, PhysicsLagrangianPower, Stable and unstable manifolds, Separatrix, Homoclinic tangle]
category: guide/colour
contexts: [params.lagrangian]
related: [Help/guide/chaos-indicators.md, Help/authoring/physics-lab/colouring.md, Technical/Physics-DSL-DesignPlan.md]
types: [HenonHeilesBasins, ThreeBodyBasins, UserPotentialBasins, UserHamiltonianBasins, UserSystemBasins]
---

# Path length (Lagrangian descriptors)

Follow a launch for a fixed time and measure how much ground its orbit covers.
Launches next to each other mostly cover about the same. Where the motion splits,
one swinging back and its neighbour going over the top, the length changes
abruptly. Drawn over the whole picture, those jumps are thin creases, and
the creases trace the borders between kinds of motion.

The idea is called a **Lagrangian descriptor**. It needs no exits and no
attractors: every launch gets a colour, also one that never ends anywhere.

Three choices under **Colour by** show it:

| Colour by | What it adds up | Creases lie along |
|---|---|---|
| LagrangianForward (*Path length, after*) | the orbit after the launch | launches that head for a saddle |
| LagrangianBackward (*Path length, before*) | the orbit before the launch | launches that come from a saddle |
| LagrangianSum (*Path length*) | both | both sets of curves at once |

The names in italics are those of the User System's Colouring section. A saddle is
a point (or a periodic orbit) that attracts in one direction and repels in
another, like a pendulum balanced upside down.

Try these presets:

- *User System - Duffing Tangle*: two sets of curves that cross again and again.
- *Henon-Heiles - Path Length Section*: islands in a chaotic sea.

Or type a pendulum (`theta' = omega`, `omega' = -sin(theta)`). The crease is the
curve between swinging and going round, whose energy is that of the
pendulum at rest upside down.

## Settings

- **Window**: how far to follow each orbit, each way, in the system's own time. A
  map counts iterations. A longer window shows more and finer creases; too long a
  window fills a chaotic region with noise. The window is never longer than the
  type's time limit, so raise that too if needed.
- **Adds up**: *Arc length* is the length of the orbit in the space of all its
  variables, positions and velocities together. *p-norm* adds up every variable's
  speed to the power **p** (0.05 to 1) instead, which draws the creases sharper.
- **Channel scale** (Palette scale on a User System): how fast the active colour
  theme cycles. At 1, a path about 11 % longer moves a tenth of a palette of 256
  colours further on.

A descriptor has no scale of its own: it grows with the window and with the units
of the variables. So it uses the active theme, and two pictures compare only when
they share the system, the window and what is added up. A theme that runs evenly
from dark to bright shows the creases best.

**Hue = fate, brightness = this channel** keeps each fate's colour and draws the
length as brightness stripes on it.

## Which types have it

*Hénon-Heiles Basins*, *Restricted Three-Body* (the Fates view), *User Potential*,
*User Hamiltonian* and *User System Basins*, flows and maps. The others keep their fate
colours, and the form says so in yellow:

- *Magnetised Black Hole*, *Black Hole and Ring*, *Spinning Binary* and *Mixmaster*: their
  orbits run on a clock of their own, or in coordinates that break down near the
  hole or the singularity, where a length would say more about the coordinates
  than about the motion.
- The User System launch volume keeps only each cell's fate and time.
- A map runs one way only, so *before* has nothing to show there, and the sum is the
  forward part.

Launches keep their fates: the forward part is added up along the same orbit, and
the backward part is a second orbit from the same launch. An orbit that meets an exit
stops adding there, forward and backward alike. Attractor and section rules
speak about the future, so the backward orbit does not look at them.

## Read it with care

- **A crease is a hint, not a proof.** The authors of the method link creases to the
  stable and unstable curves of a saddle, and prove it for some systems. Ruiz-Herrera
  (2016) argues, with examples, that such borders are not always marked by a crease; the
  authors dispute the examples (Balibrea-Iniesta and others 2016). Check a border that matters another way: with the fates, or
  with *FTLE, launch plane* ([Chaos indicators](chaos-indicators.md)).
- **Units count.** Arc length mixes positions and speeds. Writing the same system in
  other units gives another picture, with the main creases in the same places.
- **An exit cuts the length short.** Next to a basin border the length also jumps
  because neighbours leave at different times.

## Colour themes

A ColorGen theme reads the lengths as `lagForward`, `lagBackward` and `lagSum`. A theme
that also reads `megno`, `ftle` or another chaos indicator gets both; that frame is traced on the
CPU.

## Speed

*After* costs little beside the plain view (about a third more time in one test on the
CPU). *Before* and the sum trace a second orbit for every launch, so they take two to
three times as long. Hénon-Heiles, Three-Body and User System run on the GPU too, in single
or double precision; User Potential and User Hamiltonian always run on the CPU.

## Batch

```text
--param UserSysColourBy=LagrangianSum       (User System Basins)
--param HenonHeilesChannel=LagrangianSum    (Henon-Heiles Basins)
--param PhysicsColourBy=LagrangianSum       (Three-Body, User Potential,
                                             User Hamiltonian)
        LagrangianForward, LagrangianBackward, LagrangianSum
--param PhysicsLagrangianWindow=15          (0.01 to 100000; animatable)
--param PhysicsLagrangianNorm=PNorm         (ArcLength, PNorm)
--param PhysicsLagrangianPower=0.5          (0.05 to 1)
```

## Sources

The arc length of orbits as a picture of the flow: Jiménez Madrid and Mancho,
*Distinguished trajectories in time dependent vector fields* (2009), and Mendoza and Mancho,
*Hidden Geometry of Ocean Flows* (2010). The general method, whose definitions FF uses:
Mancho, Wiggins, Curbelo and Mendoza, *Lagrangian descriptors: A method for revealing phase
space structures of general time dependent dynamical systems* (2013). The p-norm: Lopesino, Balibrea-Iniesta,
García-Garrido, Wiggins and Mancho, *A Theoretical Framework for Lagrangian Descriptors* (2017).
Maps: Lopesino, Balibrea, Wiggins and Mancho (2015). The criticism: Ruiz-Herrera (2016), and the answer: Balibrea-Iniesta and others (2016). Full
entries: [Resources and Bibliography](../../Resources-Bibliography.md#mancho-2013).
