---
id: authoring/physics-lab/launch
title: Physics Lab - Launch
aliases: [User System launch, Launch axes]
category: authoring
contexts: [physics.section.launch]
related: [Technical/Physics-DSL-DesignPlan.md]
types: [UserSystemBasins, UserSystemVolume]
order: 2
---

# Physics Lab - Launch

Where each pixel starts, and for how long it runs.

```text
  X axis ↔ / Y axis ↕   the state variable along each screen axis,
                        and its range in the current view
  Others                the other variables' launch values: their
                        init lines (0 without one)
  Time span             0 … the time limit (the same value as
                        Integrator › Max time)
  Section every         the text's 'section every' period, if any
```

Picking an axis rewrites the text's `launch` line (and comments out
an `init` line for a variable that becomes an axis). The axis ranges
are the view: pan and zoom the render to change them. The other
variables' launch values are edited in the text (`init` lines).

A launch with no fate by the end of the time span is classified by
`classify`, or has no fate yet.

Batch: the axes and inits are part of `--param UserSysText=...`; the
time span is `--param UserSysMaxTime=...`; a third launch variable's
value is `--param UserSysLaunchC=...`.

See also: [System language](../../reference/system-language.md#launch-init-and-forbid),
[Physics Lab](../physics-lab.md).
