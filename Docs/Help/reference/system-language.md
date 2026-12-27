---
id: reference/system-language
title: System language
aliases: [System language, User System text, Physics DSL]
category: reference
contexts: [physics.language]
related: [Technical/Physics-DSL-DesignPlan.md]
types: [UserSystemBasins, UserSystemVolume]
---

# System language

The system language is the text of a User System: a dynamical system
written as its state, how each part changes, and how a launch ends.
The Physics Lab edits it, the User System types render it, and
`--param UserSysText=...` carries it to `--batch`.

Every block on this page tagged `system` is a whole system, and a
test (`DocsSystemSamplesTests`) parses each one, so any of them can
be pasted into the Physics Lab and applied as is. (The test checks
that a sample compiles, not that its picture is interesting.)

## Statements

One statement per line. `//` and `/* */` are comments, and `;` also
separates statements. Every right-hand side is an equation-language
formula (see the Equation language page) in the state variables,
`t` (time, or the iteration number of a map), the params and the
lets written above it.

```text
  state x y vx vy           the state variables (at most 16; one
                            less when the equations read t)
  param k = 0.5 [0, 2]      a named value with a slider range
  let r = sqrt(x^2 + y^2)   a shared definition
  x' = vx                   a state variable's equation
  vx' += -0.1*vx            adds a term to an earlier equation
  x -> EXPR                 a discrete map (instead of x' = ...)
  potential V = ...         x' = vx, vx' = -dV/dx, ... from a potential
  hamiltonian H = ...       q' = dH/dp, p' = -dH/dq from a Hamiltonian
  energy = ...              a monitored quantity (not enforced)
  invariant NAME = ...      a quantity the motion should keep; FF shows
                            how far it drifts (at most 8)
  monitor NAME = ...        a value of the final state for a ColorGen
                            theme (at most 8: inputs m0 to m7)
  launch x y [z]            the pixel axes
  init v = ...              the launch value of another variable
  init p where H = E        p solved so that H = E
  forbid if COND            no launch where COND holds
  exit [FATE] if COND       a fate when COND holds
  attractor NAME at ... radius R [for T]
                            a fate when the state settles at a point
  classify EXPR             a fate at the time limit
  maxstep = ...             a cap on the step size
  section every T           check attractors only at t = 0, T, 2T, ...
  method NAME step EXPR     a fixed-step method instead of the adaptive
                            one: verlet, symplectic4 or midpoint
```

## State and equations

`state` names the variables, in order. Each one gets an equation,
`name' = rate`. A variable that does not change needs its equation too,
with the rate 0 (`name' = 0`): such a constant state still takes a launch
value, which is how a launch axis or a launch volume sweeps a parameter.

The simplest system, a harmonic oscillator:

```system
state x v
x' = v
v' = -x
```

`+=` adds a term to an equation written earlier, so a model can be
built up a piece at a time:

```system
state x v
param gamma = 0.1 [0, 1]
x' = v
v' = -x
v' += -gamma*v
```

## Params and lets

`param NAME = value [lo, hi]` declares a named value and the range of
its slider. The first eight params get the slots `UserSysP0` to
`UserSysP7`, which the sliders, animation, audio and `--param` set;
later params keep their declared value. Changing a param does not
recompile the system.

`let` names a shared expression. It costs nothing at run time: FF
inlines it and computes each shared part once per step.

The damped, driven pendulum of the default preset (Baker & Gollub's
textbook model, [Baker & Gollub](../../Resources-Bibliography.md#baker-gollub-1996);
the param values are FF's):

```system
state theta omega
param q = 2 [0.5, 8]
param F = 1.15 [0, 2]
param w = 0.6667 [0.1, 2]
let drive = F*cos(w*t)
theta' = omega
omega' = -omega/q - sin(theta) + drive
launch theta omega
exit 0 if omega > 6
exit 1 if omega < -6
```

## Derivatives, potentials and Hamiltonians

`d(f, v)` (also written `grad(f, v)`) is the exact partial derivative
of `f` with respect to the variable `v`, taken symbolically before
the system runs. So a force can be written from a potential:

```system
state x v
let V = x^4/4 - x^2/2
x' = v
v' = -d(V, x)
energy = v^2/2 + V
```

`potential V = ...` writes those equations for you: the first half of
the state are positions, the second half their velocities, and each
velocity's rate is minus the derivative of V by its position.
Kinetic plus V is then the default energy. The double-well Duffing
oscillator ([Kovacic & Brennan](../../Resources-Bibliography.md#kovacic-brennan-duffing-2011)):

```system
state x vx
potential V = x^4/4 - x^2/2
param delta = 0.15 [0, 1]
vx' += -delta*vx
attractor left at -1 0 radius 0.2 for 5
attractor right at 1 0 radius 0.2 for 5
```

`hamiltonian H = ...` writes Hamilton's equations: the first half of
the state are the coordinates q, the second half their momenta p,
with q' = dH/dp and p' = -dH/dq. H is also the default energy. The
Hénon–Heiles Hamiltonian
([Hénon & Heiles](../../Resources-Bibliography.md#henon-heiles-1964)), with the momentum
`py` solved at launch so that every pixel has the same energy:

```system
state x y px py
param E = 0.125 [0.01, 0.1667]
hamiltonian H = (px^2 + py^2)/2 + (x^2 + y^2)/2 + x^2*y - y^3/3
launch x y
init px = 0
init py where H = E
exit 0 if sqrt(x^2 + y^2) > 2
```

## Launch, init and forbid

`launch x y` names the state variables the pixel's position sets
(default: the first two). `launch x y z` names a third, set by the
Launch tab's Third launch value (or swept by the User System Volume
type). Every other variable starts at 0 unless an `init` line gives
its launch value. `init` lines run in order and may use the launch
variables and earlier inits. An init that is not a number (a square
root of a negative, say) means the pixel is not a launch.

`init p where L = R` solves for `p` so that `L = R` holds, taking the
root nearest 0 with `p >= 0`; `init p <= 0 where ...` takes the other
side. A pixel with no root is not a launch.

`forbid if COND` marks the pixels where COND holds as not launches.
An orbit around a point mass at the origin, each pixel launched on a
circular orbit, with the centre forbidden and short steps close in
(`maxstep`, below; FF's own example):

```system
state x y vx vy
let r2 = x^2 + y^2
x' = vx
y' = vy
vx' = -x/r2^1.5
vy' = -y/r2^1.5
init vx = -y/r2^0.75
init vy = x/r2^0.75
forbid if r2 < 0.01
maxstep = 0.05*sqrt(r2)
exit 0 if r2 > 100
exit 1 if r2 < 0.0004
```

## Fates: exit, attractor, classify

Exit and attractor rules are numbered together, in the order they
are written: the first is fate 0, the next fate 1, and so on (up to
15). Each fate gets a colour in Outcomes.

- `exit if COND` ends the launch with this rule's number.
- `exit FATE if COND` ends it with the fate the formula `FATE` gives
  (rounded); a negative value means keep going.
- `attractor NAME at X Y ... radius R for T` ends the launch with this
  rule's number once the state has stayed within R of the point for
  time T. Give one coordinate per state variable, separated by spaces,
  or by commas when a coordinate has spaces in it (`at 1 + a, -a`).
  Without `for T` it fires on entry. Exits are checked first, and the
  first attractor in order that the state is inside counts. Leaving
  restarts its clock.
- `classify EXPR` decides the launches still running at the time
  limit: fate = EXPR rounded (negative: no fate).

A damped pendulum, classified by the rest position it settles in:

```system
state theta omega
param gamma = 0.3 [0, 2]
theta' = omega
omega' = -gamma*omega - sin(theta)
classify mod(round(theta/(2*pi)), 4)
```

An exit whose fate is a formula, here the sign of the escaping x:

```system
state x v
x' = v
v' = x - x^3/10
exit (x > 0 ? 0 : 1) if abs(x) > 8
```

## Time step and sections

`maxstep = EXPR` caps the step size at the current state (useful near
a close encounter or a sharp force). The smaller of it and the
Integrator's Max step is used; a value that is not positive (or not
a number) is ignored there.

`section every T` samples a driven system stroboscopically: attractor
rules are checked only at t = 0, T, 2T, ... (the integrator lands on
each one), so a periodic motion is a fixed point there. T must be a
positive number, or the launch is undecided. With the drive's period,
a driven Duffing oscillator's periodic motions are attractor points
([Moon & Li's](../../Resources-Bibliography.md#moon-li-1985) fractal basin
boundaries; the points hold for these param values only, which are
FF's, found by iterating that map; this is the Driven Duffing
Sections preset's text):

```system
// Driven double-well Duffing oscillator, sampled once per drive period
state x v
param delta = 0.15 [0, 1]
param gamma = 0.1  [0, 0.5]
param w     = 1    [0.2, 2]
x' = v
v' = -delta*v + x - x^3 + gamma*cos(w*t)
section every 2*pi/w
// the stable period-1 orbits at delta 0.15, gamma 0.1, w 1
attractor right  at  1.099216, 0.018129 radius 0.02 for 2*pi/w
attractor left   at -0.900028, 0.013354 radius 0.02 for 2*pi/w
attractor upper  at  0.485660, 0.419185 radius 0.02 for 2*pi/w
attractor swing  at -0.703792, 0.542968 radius 0.02 for 2*pi/w
```

## Fixed-step methods

FF normally changes the step size as it goes, to keep the error of each step
below the tolerance. Over a very long run the small errors add up, and the
energy of a conservative system slowly walks away. The methods below take equal
steps and are *symplectic*: they keep the geometry of a Hamiltonian motion, so
the energy error swings within a band instead of growing
([Hairer, Lubich & Wanner 2003](../../Resources-Bibliography.md#hairer-lubich-wanner-2003)).

`method NAME step EXPR` picks one (#2235). The step is a positive number, and may
use the params:

- `verlet`: Störmer-Verlet, order 2. Halving the step makes the error 4 times
  smaller.
- `symplectic4`: five Verlet steps of chosen sizes, order 4
  ([Suzuki 1990](../../Resources-Bibliography.md#suzuki-1990)). Halving the step
  makes the error 16 times smaller.
- `midpoint`: the implicit midpoint rule, order 2. Each step is solved by
  repetition, so it costs more, but it takes any system.

`verlet` and `symplectic4` move the positions and the velocities in turn. They
need a system that falls into two such halves: the rates of one half must not
read that same half. `potential` always does. A `hamiltonian` does when it is a
part in q plus a part in p. Equations may read `t`. Friction does not split,
because the rate of a velocity then reads that velocity. If a system does not
split, FF says which variable is in the way, and `midpoint` still works.

There is no tolerance here, and no `maxstep` line; the Integrator's Max step
still caps the step. Choose the step yourself: about a hundredth of the shortest period is a start, and *Check convergence*
under **Reliability** tells whether it was short enough. The methods are at
their best on smooth, bounded motion. A close encounter needs a step that
shrinks, and the adaptive method does that.

A pendulum that swings for a long time, with steps of 1/20:

```system
state x v
potential V = -cos(x)
method verlet step 0.05
classify v > 0 ? 1 : 0
```

A planet on a stretched orbit, with a slider for the step:

```system
state x y vx vy
param dt = 0.01 [0.001, 0.05]
potential V = -1/sqrt(x^2 + y^2)
init vy = 0.8
forbid if x^2 + y^2 < 0.1
exit if x^2 + y^2 > 25
method symplectic4 step dt
```

## Discrete maps

`x -> EXPR` makes the system a map: one line per state variable, all
updated together from the old values. `t` is the iteration number,
the time limit is the number of iterations, and `maxstep`, `method` and
`section every` do not apply. A system is either a map or
differential equations, not both. The Hénon map
([Hénon 1976](../../Resources-Bibliography.md#henon-1976)):

```system
state x y
param a = 1.4 [0, 2]
param b = 0.3 [-1, 1]
x -> 1 - a*x^2 + y
y -> b*x
exit 0 if x^2 + y^2 > 100
```

## Energy and the badges

`energy = EXPR` names a quantity FF monitors but does not enforce.
With `hamiltonian` the default is H, with `potential` kinetic plus V.
The Colouring section can colour by its relative drift, and the
status bar's Drift badge reads it each frame. The Model badge uses
it too: an energy that never changes means a conservative system, one
that only falls a dissipative one (see the Physics Lab page, "Badges
and render states").

## Invariants

`invariant NAME = EXPR` declares a quantity the motion should keep, such as an
angular momentum (#2234). FF does not enforce it. It compares the value at the
end of each launch with the value at the start:

- the Colouring section can colour by the drift (*Invariant drift*, the worst
  of them per launch);
- the status bar's Drift badge gives the median and the largest of the frame;
- *Chaos at the view centre* lists each one for the launch in the middle;
- a ColorGen theme reads the worst as `invariantDrift`.

The drift is the change divided by the size of the terms the expression adds up,
so a quantity that is 0 because its terms cancel still gets a fair number.
The Physics Lab also says whether the equations keep it ("kept" or "not kept by
the equations"), worked out from the text. If they do, any drift is the
integrator's error, and a smaller tolerance reduces it.

A planet with its angular momentum and one part of the vector that points along
the orbit's long axis:

```system
state x y vx vy
let r = sqrt(x^2 + y^2)
x' = vx
y' = vy
vx' = -x/r^3
vy' = -y/r^3
init vy = 0.9
energy = (vx^2 + vy^2)/2 - 1/r
invariant L = x*vy - y*vx
invariant ex = vy*(x*vy - y*vx) - x/r
forbid if r < 0.2
exit if r > 5
```

## Monitors

`monitor NAME = EXPR` names a value of your own, taken once per launch
at the end of the trajectory (the final state and time). A ColorGen
theme reads the monitors in order as `m0` to `m7` (see the ColorGen
guide, section 2.3). They change nothing in the trace, and without
such a theme nothing in the picture.

A damped pendulum that reports angle times rate, and its energy, at the
end:

```system
state theta omega
param g = 0.2 [0, 1]
theta' = omega
omega' = -g*omega - sin(theta)
energy = omega^2/2 - cos(theta)
monitor spin = theta*omega
monitor left = omega^2/2 - cos(theta)
exit if abs(theta) > 4
```

## Limits

```text
  state variables     16 (one less when the equations read t)
  params with a slot  8 (UserSysP0..P7); more params keep their value
  fates               0..15
  monitors            8
  invariants          8
  text                100,000 characters
  nesting             1000 levels
  node budget         20,000 distinct operations per part after
                      merging (the equations together, the exit
                      rules, the attractor rules, energy, ...)
```

A text past a limit is refused with the reason, and the Physics Lab
lists each part's count so you can see what to name with `let` or
split.

## See also

- [User System](../library/scattering/user-system.md): the type, its settings and presets.
- [Physics Lab](../authoring/physics-lab.md): the editor, its sections and the badges.
- [Equation language](equation-grammar.md): the formulas on each right-hand side.
