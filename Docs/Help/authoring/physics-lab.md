---
id: authoring/physics-lab
title: Physics Lab
aliases: [Physics Lab, System editor]
category: authoring
contexts: [form.physics-lab]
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
            Inspector / Symbols
  Medium    "Render: own window · Snap beside me · Dock here", the
            header, then the code | Inspector / Symbols
  Narrow    the header and Inspector / Symbols; ✎ Edit… shows the
            code (‹ Inspector goes back; before #2257 ‹ Symbols)
```

## Writing and applying

The code box highlights the system language and completes names
(Ctrl+Space): the statement keywords, the real functions, t, pi, e
and the names already in the text. The text is checked 1.2 s after
typing stops. A text that compiles is rendered with Apply
(Ctrl+Enter), or at once with Auto-apply on.

A text with an error never reaches the render. The render keeps the
last good system, a yellow banner says so, and the Problems strip
under the code gives the line and column. When the parser has a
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

The right-hand panel has two tabs, Inspector and Symbols. The
Inspector shows the same five sections as the User System Params
form, bound to the same view: Params (sliders, ∿ animate, ♪ audio),
Launch (the pixel axes, their range in the view, the other variables'
launch values), Outcomes (each fate's colour and share of the last
frame), Colouring (fate, time to fate, steps or energy drift) and
Integrator. A change there renders at once, like the form; a launch
axis change rewrites the launch line in the code box too. The
sections are described on the User System page. On a view that is
not a User System the Inspector says so and the Symbols tab still
works.

## Symbols

The Symbols panel shows what the text declares: the kind (equations
or a map, from a potential or a Hamiltonian, whether it reads t),
the state, the params with their values, the lets, the fates in fate
order and the monitors (energy).

What FF will integrate: the equations after the potential and
hamiltonian shorthand and the lets are expanded, as FF runs them.
They are typeset when the formula renderer reads them, and shown as
text otherwise.

Show Jacobian: the matrix of d(rate)/d(state) by the same exact
derivative rules as d(f, v), up to 16 × 16. Zero cells are dimmed;
the non-zero entries are also listed in full under the grid.

## Start, and the way back from Math Studio

When the render is not a User System view the Lab starts with three
choices: try an example, write your own (a six-line template: a
damped spring with one attractor), or convert the User Potential or
User Hamiltonian on screen into system text, keeping its view.

Inspect: on a User System view, point at a launch and press J to send
its path to Math Plane. Math Studio then shows "← Back to Physics
Lab"; that chip, or Alt+← on Math Studio or the render, brings back
the system's view and opens the Lab.
