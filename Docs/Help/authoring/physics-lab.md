---
id: authoring/physics-lab
title: Physics Lab
aliases: [Physics Lab, System editor]
category: authoring
contexts: [form.physics-lab, physics.badges#badges-and-render-states-2258, physics.problems#writing-and-applying, physics.inspector#inspector-2257, physics.symbols#symbols, physics.derived#derived, physics.basins#basins]
related: [Technical/Physics-DSL-DesignPlan.md]
types: [UserSystemBasins]
actions: [physics-lab]
---

# Physics Lab

## The Physics Lab (#2256)

The Physics Lab is the editor for User System text: a dynamical
system written as its state, how each part changes, and how a launch
ends. FF integrates the system from every pixel and colours each
launch by its fate (see the User System page for the language).

Open it from the User System Params form (✎ Open Physics Lab), the
Control Center's Home (Edit system… beside the type), the Library
(Systems, Open), Quick Switch (Ctrl+K: "Physics Lab…", or a system
by name; sy: lists systems only) or Help.

Its layout follows the window's width, as Math Studio's does:

```text
  Wide      header across the top; the code | the live render |
            the inspector
  Medium    "Render: own window · Snap beside me · Dock here", the
            header, then the code | the inspector
  Narrow    the header and the inspector; ✎ Edit… shows the code
            (‹ Inspector goes back)
```

## The drawer under the code (#2484)

What you only read is in a drawer under the code box, with four
tabs: Problems, [Symbols](#symbols), [Derived](#derived) and
[Basins](#basins). Drag the line above the tabs to change its
height, or press ↑ / ↓ on it. ▾ Hide leaves only the tabs; ▴ Show,
or a click on a tab, brings it back. Height, tab and hidden or not
are kept for the next time.

## Writing and applying

The code box highlights the system language and completes names
(Ctrl+Space): the statement keywords, the real functions, t, pi, e
and the names already in the text. The text is checked 1.2 s after
typing stops. A text that compiles is rendered with Apply
(Ctrl+Enter), or at once with Auto-apply on.

A text with an error never reaches the render. The render keeps the
last good system, a yellow banner says so, and the Problems tab
under the code gives the line and column. While another tab is in
front, or the drawer is hidden, the first problem shows in a line
under the tabs. When the parser has a
suggestion ("Did you mean 'sin'?"), Apply fix (Ctrl+.) puts it in.
Revert goes back to the text the render shows. The status line reads
"✓ Compiled" with the counts of state variables, params, lets, fates
and operations, or the number of problems.

Header: the system picker opens a built-in example or one of your
saved systems (an example opens its preset view); Examples ▾ lists
the examples by group. Save stores over the saved system you opened;
for an example or an unsaved text it saves under the name beside
Save as. Example names are taken: change one and save it under a
new name. Saved systems carry the text, params, integrator settings,
type and view, and are listed in Library > Systems.

Everything the Lab applies is a UserSys* setting, so the Command
builder and --batch reproduce it (--param UserSysText=...).

## Inspector (#2257)

The right-hand panel holds what you edit: the same five sections
as the User System Params form, bound to the same view: Params (sliders, ∿ animate, ♪ audio),
Launch (the pixel axes, their range in the view, the other variables'
launch values), Outcomes (each fate's colour and share of the last
frame), Colouring (fate, time to fate, steps or energy drift) and
Integrator. A change there renders at once, like the form; a launch
axis change rewrites the launch line in the code box too. The
sections are described on the User System page. On a view that is
not a User System the inspector says so and the Symbols tab under
the code still works.

The names above the sections (#2484) follow the scroll: the marked
one is the section you are in, and its header stays at the top. A
click on a name goes to that section. A setting that differs from
the text (a param) or from its default is yellow, and its section
has a dot. Changed only shows just those settings. A setting you
put back while it is on stays until you switch it off and on, so
that nothing moves away under the mouse.

A click on a section's header, or Enter or Space on it, opens or
closes the section (#2486). Closed, it shows its values on one line.
Params and Colouring are open at first, and the Lab remembers what you
left open. A click on a name above opens that section too. Changed
only shows changed settings of closed sections as well.

Each section has its own help page (#2168; F1 on a section opens
it): [Params](physics-lab/params.md), [Launch](physics-lab/launch.md),
[Outcomes](physics-lab/outcomes.md), [Colouring](physics-lab/colouring.md)
and [Integrator](physics-lab/integrator.md). F1 in the code box opens
the [System language](../reference/system-language.md) reference.

## Badges and render states (#2258)

Under the header, and in the status bar under the render on a User
System view, three badges say how far to trust the picture. Click one
for the reason and a link here.

```text
  Route   GPU fp32, GPU fp64 or CPU, and why the last frame took that
          route: on the GPU; GPU compute off; no GPU device; parity
          probe (Auto measured the CPU faster for this system and frame
          size); the GPU emitter refuses this system (a safeguard: maps,
          attractor rules and 'section every' have run on the GPU
          since #2249); past the
          node budget; a system text
          error; the GPU shader did not compile; CPU forced
          (FF_GPU_USER_SYSTEM); or cancelled (the frame stopped early,
          and the route shown is the one before it).
  Model   Conservative, Dissipative or Driven, worked out from the
          text: an equation that reads t is Driven; with an energy line,
          dE/dt = 0 everywhere is Conservative and dE/dt <= 0 is
          Dissipative; otherwise the divergence of the equations
          (Liouville's theorem: phase-space volume kept when it is 0,
          shrinking when it is negative) decides, and for a map its
          Jacobian determinant (|det J| = 1 keeps area, < 1 shrinks it).
          The checks are numeric, at 64 fixed sample states (params at
          their declared values), so the badge is a guide, not a proof;
          a system that fits none says Unclassified. Built-in examples
          add "Physics simulation" or "Illustrative" (a toy model, set
          by the example's author).
  Drift   With an energy line: the median and largest relative energy
          drift |E_end - E_0| / |E_0| of the last frame's launches,
          the mean steps per launch and the launches that used the whole
          step budget. For a conservative model it is a trust readout:
          yellow when the median is over 1000 x the tolerance (lower the
          tolerance or the largest step), or over 0.01 with a fixed-step
          method line (shorten its step). For a dissipative or driven
          model it is "not a check": the energy is meant to change.
```

Slow render: a frame still running after 1.5 s shows its progress
(rows done, or the elapsed time on the GPU) with Cancel, which keeps
the last finished frame, and Quick look ¼, which renders one frame at
a quarter of the size (a sixteenth of the launches) to look before
paying for the full one; Render full goes back.

What the badges do not tell you (#2168):

```text
  Route   It is the route of the last frame. A live frame can run
          in fp32 while the final frame runs in fp64 (on the GPU, or
          the CPU), so the badge can change when the render settles. "Parity probe"
          means Auto measured the CPU faster on this machine, for
          this system and frame size; another machine or size may
          go the other way.
  Model   A numeric test, not a proof. FF checks dE/dt (or the
          divergence, or |det J|) at 64 sample states: state
          variables between -2 and 2, constant ones between 0.05
          and 1.05, t between 0 and 10, params at the values
          declared in the text (not the slider values). A system
          that is conservative there but not elsewhere is still
          called Conservative. Driven only means an equation reads
          t: a drive that cancels out is still Driven. With an
          energy line the badge trusts that line: if it is not the
          system's real energy, the badge is wrong too.
          "Physics simulation" marks a built-in example taken from
          a physical model (credited in the bibliography); it does
          not mean FF's numbers were checked against experiment.
          "Illustrative" marks a toy model. Your own text, or an
          example you changed, gets neither.
  Drift   Each launch's energy is compared at its start and its
          end, not along the way, so a drift that comes back is
          missed. Launches whose energy is not a number are left
          out, and an energy near 0 at the start makes the relative
          drift large. A small drift says the integrator kept the
          energy; it does not say the basins are right: near a
          fractal basin boundary any small error can change a fate.
```

Node budget: a system past the 20,000 distinct operations per part
of the compiler's node budget never reaches the render. Problems lists
each part (the equations together, the exit rules, the attractor
rules, energy, classify, ...) with its count and each equation's own
count, so you can see what to name with let or split.

## Symbols

The Symbols tab shows what the text declares: the kind (equations
or a map, from a potential or a Hamiltonian, whether it reads t),
the state, the params with their values, the lets, the fates in fate
order and the monitors (energy).

## Derived

What FF will integrate: the equations after the potential and
hamiltonian shorthand and the lets are expanded, as FF runs them.
They are typeset when the formula renderer reads them, and shown as
text otherwise.

Show Jacobian: the matrix of d(rate)/d(state) by the same exact
derivative rules as d(f, v), up to 16 × 16. Zero cells are dimmed;
the non-zero entries are also listed in full under the grid.

## Basins

Figures of the last frame: the share of the launches that reached
each fate, how mixed and how fractal the basin boundaries are (see
[Basin measures](../guide/basin-measures.md)), and
[Reliability](../guide/reliability.md), which says how far to trust
the picture. The boundaries are measured only while this tab shows.

## Start, and the way back from Math Studio

When the render is not a User System view the Lab starts with three
choices: try an example, write your own (a six-line template: a
damped spring with one attractor), or convert the User Potential or
User Hamiltonian on screen into system text, keeping its view.

Inspect: on a User System view, point at a launch and press J to send
its path to Math Plane. Math Studio then shows "← Back to Physics
Lab"; that chip, or Alt+← on Math Studio or the render, brings back
the system's view and opens the Lab.
