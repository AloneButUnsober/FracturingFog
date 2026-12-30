---
id: library/scattering/user-system
title: User System
aliases: [MathUserSystemText, User System]
category: library/scattering
contexts: [type.UserSystemBasins]
related: []
types: [UserSystemBasins]
order: 10
---

# User System

## User System

Write a whole dynamical system as a few lines of text and see its
basins. Each pixel sets two state variables (the launch); FF
integrates the system from there with the same integrator as the
scattering families (or iterates it, for a map) and colours the
pixel by its fate: which exit or attractor rule fired first, or what
'classify' says at the time limit.
Darker means a later exit (Shade by time sets how much). Undecided
launches use the no-fate colour (#2A2A2A unless set; before #2257 the
in-set colour), points that are not a launch are dark grey, and a text
that does not parse turns the frame yellow with the line and
column in the status bar.

The full language reference, with a pasteable sample for every
statement, is the System language page (#2168); the summary below
is kept for this page.

```text
The system text: one statement per line ('//' and '/* */'
comments; ';' also separates statements). Every right-hand side is
an equation-language formula (as User Equations) in the state
variables, t (time), the params and the lets above it.
  state x y vx vy           state variables (at most 16; one less
                            when the equations read t)
  param k = 0.5 [0, 2]      a named value with a slider range; the
                            first eight are the slots UserSysP0..P7
  let r = sqrt(x^2 + y^2)   a shared definition (free: inlined and
                            computed once per step)
  x' = vx                   the equation of a state variable
  vx' += -0.1*vx            adds a term to an earlier equation
  potential V = ...         x' = vx, vx' = -dV/dx, ... for the first
                            half of the state (positions) and the
                            second half (velocities); V is a let
  hamiltonian H = ...       q' = dH/dp, p' = -dH/dq (q first, then
                            p); H is a let and the default energy
  energy = ...              a monitored quantity (default: H, or
                            kinetic + V); not enforced
  launch x y                the pixel axes (default: the first two)
  init vx = ...             launch value of another variable, in
                            order; not a number = not a launch
  init px where H = E       px solved so that H = E (the root
                            nearest 0 with px >= 0; 'init px <= 0
                            where' for the other side)
  forbid if ...             no launch where true
  exit if COND              fate = this rule's number (0, 1, ...;
                            exit and attractor rules are numbered
                            together, in the order they are written)
  exit FATE if COND         fate = FATE (a formula; negative keeps
                            going)
  attractor NAME at X Y ... radius R for T
                            fate = this rule's number once the state
                            has stayed within R of the point for time
                            T ('for T' is optional: without it, on
                            entry). One coordinate per state variable,
                            separated by spaces, or by commas when a
                            coordinate has spaces (at 1 + a, -a).
                            Exit rules are checked first; the first
                            attractor (in order) the state is inside
                            counts, and leaving restarts the clock.
  classify EXPR             at the time limit, fate = EXPR rounded
                            (negative: no fate)
  maxstep = ...             a step-size cap at the current state
  section every T           stroboscopic sampling: attractor rules
                            are checked only at t = 0, T, 2T, ...
                            (the integrator lands on each one), so a
                            periodic motion of a driven system is a
                            fixed point there. T not a positive
                            number: the launch is undecided.
  x -> EXPR                 a discrete map instead of x' = ...: one
                            line per state variable, all updated
                            together from the old values. t is the
                            iteration number, the time limit is the
                            number of iterations, and maxstep and
                            section every do not apply. A system is
                            either a map or differential equations.
d(f, v) and grad(f, v) are the exact partial derivative of f with
respect to a variable, so vx' = -d(V, x) is a force from a
potential. Equations that read t get t carried along (t' = 1).
Very large systems are refused with the reason: more than 1000
levels of nesting or 20000 distinct operations after merging.
```

One more statement, `method NAME step EXPR` (#2235), takes equal steps of a
symplectic method (`verlet`, `symplectic4` or `midpoint`) instead of the
adaptive one, for long runs of a system that keeps its energy
([Fixed-step methods](../../reference/system-language.md#fixed-step-methods)).

Settings: time limit, tolerance, largest step, first step and step
budget (UserSysMaxTime, UserSysTolerance, UserSysMaxStep,
UserSysInitialStep, UserSysStepBudget), and GPU precision
(UserSysGpuPrecision, see GPU below). Params changed by slider,
animation or audio do not recompile the system.

Open as user system: User Potential and User Hamiltonian can be
converted to system text (the same launch, exits and settings), to
extend them with damping, drives or more variables.

```text
Presets:
  User System - Driven Pendulum        the default: which way a
                                       driven, damped pendulum runs
                                       away (Baker & Gollub's
                                       textbook model; FF's values)
  User System - Damped Pendulum Wells  the rest position it settles
                                       in, by classify
  User System - Henon-Heiles Twin      the Henon-Heiles Section view
                                       written as system text
  User System - Three-Body Twin        the three-body Fates view
                                       written as system text
  User System - Henon Map              a discrete map: the starting
                                       points that escape, at
                                       Henon's a = 1.4, b = 0.3
                                       (Henon 1976)
  User System - Duffing Wells          a damped double-well Duffing
                                       oscillator: two attractor
                                       rules give the well basins
  User System - Driven Duffing Sections
                                       the driven Duffing oscillator
                                       with 'section every': its four
                                       periodic motions as attractor
                                       points of the stroboscopic map
                                       (fractal basin boundaries:
                                       Moon & Li 1985). The points hold
                                       for the preset's param values
                                       (FF's picks; FF found them by
                                       iterating that map)
Animation: User System: pendulum forcing.
```

One more preset, *User System - Duffing Tangle* (#2263), is the Duffing oscillator
with a weak drive and no damping, coloured by path length: no launch has a fate there.

GPU: with the GPU allowed (see below), the launches are traced on the
GPU (D3D11, else Vulkan; FF_GPU_ODE_BACKEND picks one), maps,
attractor rules and 'section every' included (#2249; before it they
ran on the CPU). FF writes the system's equations, exits, attractors,
section and classify out as GPU code once per text, so slider and
animation changes to params do not rebuild it. GPU precision Double
(the default) traces in double precision (fp64), at the tolerance
you set, on a card with double support; sin, exp, pow and the other
functions run as software double code ported from Sun's FDLIBM
library (#2163; before it, Double always ran on the CPU), within a
few units in the last place of the CPU's. Single traces in
fp32: faster on most cards, but pixels on a basin edge can move,
because single precision runs with the tolerance raised to at least
2e-5. The status bar shows [GPU: card] (fp64) or [GPU fp32: card]
when the GPU ran, or [CPU: reason] when it did not: GPU compute off,
no GPU backend (none, or none with double support for Double), CPU
faster (see Auto below), a system text error, or a GPU shader that
did not compile. Auto measures the
first GPU frame against the CPU and keeps the faster, and stops a GPU
that takes clearly longer than the CPU would (#2348);
FF_GPU_USER_SYSTEM (else FF_GPU_ODE) set to gpu or cpu forces one.
In the live view the GPU is used when GPU compute is on (Ctrl+G).
Exports, posters and --batch keep the earlier rule: the GPU only
with GPU render on (Lighting & FX), and never with --gpu off.
With precision Double, live frames (dragging, zooming, animation)
still trace in fp32 on the GPU unless Control Center > Performance >
Physics live precision is Double; the still view then settles in
double (on the GPU, or the CPU), and the status bar shows
[GPU fp32 live: card] on the fp32 frames.

Math Plane (#2166): point at a launch and press J to send its path
to Math Plane, drawn over this family's basins (the UserSystem
backdrop) in the same camera; it ends in the fate the pixel shows.
Press J again to add more paths. Scene text draws any launch
(trajectory NAME user "SYSTEM" A B), its path in 3D (orbit3 NAME
user in Math Plane 3D) and, for two state variables, the flow
(flow NAME "SYSTEM": streamlines of the vector field). See the Math
Plane page.

Examples and saved systems (#2255): System, at the top of the panel,
lists the built-in examples by group (Pendulums, Oscillators, Maps,
Celestial: the shipped User System presets) and your saved systems
(My systems). Picking one opens it: an example opens its preset, a
saved system brings back its text, params, integrator settings,
type and view. Save as stores the panel's system under a name, with
everything above. Built-in examples are read-only: change one and
save it under a new name (the panel suggests "... (copy)"). Saved
systems are listed in Library > Systems, which opens, duplicates,
exports, imports and deletes them; they are kept in
usersystems.json in the data folder.

Physics Lab (#2256): ✎ Open Physics Lab, beside System text, edits
the system in its own window: highlighting and completion, problems
with line, column and a suggested fix, Apply (Ctrl+Enter) or
Auto-apply, the equations FF integrates with the shorthand expanded,
and the Jacobian. While the text has an error the render keeps the
last good system. See the Physics Lab page.

Inspector sections (#2257): the panel and the Physics Lab's
Inspector show the same five sections. Params: a slider per declared
param, with ∿ (animate it in the Animation Editor) and ♪ (bind it to
audio); a system with more than eight params keeps the extras at
their declared values and says so in yellow (edit them in the text).
Launch: the two pixel axes, picked from the state variables (picking
one rewrites the launch line and comments out its init line), the
view's range on each, the other variables' launch values, the time
limit and the section period. Outcomes: one row per fate, named after
its rule (attractor, exit or classify), with its colour and its share
of the last frame's launches, plus the no-fate row; click a swatch for
the colour-blind-safe palette, a hex value or Default. Colouring: what
the colour shows (below). Integrator: Dormand-Prince 5(4) with its
tolerance (1e-6, 1e-8, 1e-10 or a custom value), largest and first
step, step budget, GPU precision and adaptive AA. Each section names
its --param keys.

Open and closed sections (#2486): click a section's header, or press
Enter or Space on it, to open or close it. A closed section shows its
values on one line, for example DP5(4) · tol 1e-8 · step ≤ 0.25 ·
budget 2e5; hover for the whole line. Params and Colouring are open at
first. FF remembers what you left open, for this panel and for the
Physics Lab separately. Expand all and Collapse all are above the
sections. The --param keys of a section are at its foot. Under
Colouring a line says what the chosen colouring shows; hover a name to
read about another one.

In this panel Launch and Integrator are on the Launch tab (#2487),
with the third launch variable or the launch box of a volume under
them; Params, Outcomes and Colouring are on the System tab. The time
limit is Time span under Launch. The Physics Lab has all five sections
in one column, with the time limit under Integrator too.

```text
Colouring (#2257):
  Fate           the fate's colour, darker for a later fate by
                 Shade by time (0 = flat, 1 = up to black)
  Time to fate   ln(1 + t) through the colour theme (Palette scale)
  Steps          ln(1 + integrator steps) through the theme
  Energy drift   |E_end - E_0| / |E_0| from the system's energy
                 line, on a log scale from 1e-16 (dark) to 1:
                 how well the integrator kept a conserved energy,
                 or how much a damped system lost. Without an
                 energy line it shows the no-fate colour
  FTLE, FLI, MEGNO  how fast launches next to each other part:
                 regular motion against chaos, each on its own
                 fixed scale (#2149)
  FTLE, launch plane; Lyapunov exponent
                 the same over every direction in the picture, and one
                 exponent of the Lyapunov spectrum or their sum; on
                 the CPU (#2234)
  Invariant drift  how far the text's invariant lines moved, the worst
                 of them, on the scale of Energy drift (#2234)
  Path length; Path length, after; Path length, before
                 how much ground the orbit covers within a window of
                 time, both ways or one: creases mark the borders
                 between kinds of motion (#2263)
The default fate colours are design board 43's seven, chosen to stay
apart (min CIE76 distance 25) under protan, deutan and tritan
simulation (Machado, Oliveira & Fernandes 2009); a colour theme
chosen in Colour still overrides them. The launch volume uses the
same colours.
Batch keys: UserSysFateColors (comma-separated hex per fate,
empty = default, e.g. "#4881F2,,#8C4D81"), UserSysNoFateColor,
UserSysColourBy (Fate, TimeToFate, Steps, EnergyDrift, FinalAngle,
Megno, Fli, Ftle, FtleMax, Lyapunov, InvariantDrift, LagrangianSum, LagrangianForward,
LagrangianBackward),
PhysicsLagrangianWindow (animatable), PhysicsLagrangianNorm (ArcLength,
PNorm) and PhysicsLagrangianPower for the path lengths,
PhysicsLyapunovIndex (1 = the largest exponent, 0 = the sum),
UserSysShadeByTime (0..1, animatable), UserSysChannelScale
(0.01..100, animatable).
```

Final angle (#2262, UserSysColourBy=FinalAngle): one state variable
read as an angle in radians where the launch ended, such as a
pendulum's theta, one turn on the blue-amber Phase Wheel. Angle
variable (PhysicsAngleState, counted from 0 in the order of the
state line, first eight) picks it. It colours launches with no fate
too. Hue = fate, brightness = this channel (PhysicsShadeFates) keeps
each fate's colour and draws Time to fate, Steps, Energy drift or
the angle as brightness stripes on it.

FTLE, FLI, MEGNO and the exponents need the derivatives of the system's own equations.
FF works them out from the text, for flows and maps
([Chaos indicators](../../guide/chaos-indicators.md)).

Path length (#2263) is a Lagrangian descriptor. It needs no exits,
attractors or derivatives, so it also colours a system where nothing
ever ends. A map has only the forward part
([Path length](../../guide/lagrangian-descriptors.md)).

A Categorical theme also gets a second drive here (#2262): bands of
the time to fate, four per unit of ln(1 + t) times Palette scale, as
its bounce count. Bounce cyclic then draws bands that follow the
time, and Bounce shade darkens with it.

Your own colouring (#2261): a ColorGen theme that reads the outcome
inputs (fate, time, steps, the final state s0, s1, ..., energyDrift)
colours every launch itself, whatever Colour by says. Add `monitor NAME =
EXPR` lines to the text for other values of the final state; the
theme reads them as m0, m1, ... Save the theme and --batch --theme
renders the same picture. The ColorGen guide lists the inputs (2.3)
and has pendulum and Duffing examples (4.21).

Badges (#2258): on a User System view the status bar shows three
badges: Route (GPU fp32 / GPU fp64 / CPU and why), Model (Conservative,
Dissipative or Driven from the text) and, with an energy line, Drift
(the last frame's median and largest relative energy drift, steps per
launch, launches at the step cap). The Physics Lab page explains them,
and its header adds the slow-render state (Cancel, Quick look ¼) and
the node-budget breakdown. They only read the render: nothing in them
changes what --batch draws.

Three launch variables (#2167): `launch x y z` names a third one.
The pixel sets the first two; Third launch (Launch tab, batch key
UserSysLaunchC, animatable) sets the third, so the picture is one
slice through the launch volume. The User System Volume type draws
the whole volume in 3D: each of its slices is this picture at that
height. A Math Plane path of such a system takes the third value as
a key named after the variable (z=0.3 in the example; J writes it).

```text
Batch: the text and every slot and setting are --param keys, e.g.
  --param "UserSysText=@pendulum.txt" --param UserSysP1=1.4
A text given without its slots takes the declared param values.
GPU precision is --param UserSysGpuPrecision=Single; GPU render
itself comes with a --lighting-preset that has it on, --gpu off
keeps the render on the CPU, and the reason for a CPU render is
printed to stderr. Batch frames are always final (no fp32 live
frames).
Sources: Baker & Gollub, Chaotic Dynamics (the pendulum);
Henon & Heiles 1964 and the three-body family's sources (the
twins); Henon 1976 (the Henon map); Kovacic & Brennan, The Duffing
Equation (the Duffing oscillator); Moon & Li 1985 (driven Duffing
basins); Guckenheimer & Holmes (Poincare and stroboscopic maps,
attractors); see Docs/Resources-Bibliography.md.
```

### Relief 3D: time as terrain

In Relief 3D, set **Height from** to **Physical** (#2282). Choose **Time** as the field: the ground is the time to the outcome. There
is no potential field for this family, so **Potential** says so and the usual height is used. More: [Relief 3D guide, Physical height](../../../User/Relief3D-Guide.md#physical-height-2282).

## Sources

The works this page draws on are credited in the bibliography:

- [Frontier & theoretical fractal R&D](../../../Resources-Bibliography.md#frontier--theoretical-fractal-rd)

Much of the frame one flat colour? Params, *Solid blocks*, skips tracing the inside of it ([Solid blocks](../../guide/solid-blocks.md)).
