---
id: authoring/physics-lab/integrator
title: Physics Lab - Integrator
aliases: [User System integrator]
category: authoring
contexts: [physics.section.integrator]
related: [Technical/Physics-DSL-DesignPlan.md]
types: [UserSystemBasins, UserSystemVolume]
order: 5
---

# Physics Lab - Integrator

How the system is stepped forward in time.

```text
  Method         adaptive Dormand–Prince 5(4); symplectic methods for
                 Hamiltonian systems are planned (#2235)
  Tolerance      relative error per step (1e-6, 1e-8, 1e-10 or a
                 typed value); the absolute tolerance is 1e-3 × it
  Max step       the largest step; a maxstep line in the text can
                 lower it further
  Max time       the time limit (the same as Launch › Time span)
  First step     the first trial step of each launch
  Step cap       the most steps per launch; a launch that hits it
                 has no fate yet (the Drift badge counts them)
  GPU precision  Single traces on the GPU in fp32 (tolerance floored
                 at 2e-5, so basin edges can move); Double traces
                 in fp64 on a GPU with double support, at the
                 requested tolerance (#2163)
  Adaptive anti-aliasing
                 with the High / Ultra / Extreme quality presets,
                 re-run only the pixels that differ from a neighbour
```

For a discrete map the time limit is the number of iterations and
the step settings do not apply.

The integrator is Dormand and Prince's embedded Runge–Kutta pair
([Dormand & Prince 1980](../../../Resources-Bibliography.md#dormand-prince-1980)).

Batch: `--param UserSysTolerance`, `UserSysMaxStep`, `UserSysMaxTime`,
`UserSysInitialStep`, `UserSysStepBudget`, `UserSysGpuPrecision`.

See also: [Physics Lab](../physics-lab.md#badges-and-render-states-2258)
(the Route badge says where the last frame ran).
