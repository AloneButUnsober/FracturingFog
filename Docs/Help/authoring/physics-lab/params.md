---
id: authoring/physics-lab/params
title: Physics Lab - Params
aliases: [User System params, Physics Lab params]
category: authoring
contexts: [physics.section.params]
related: [Technical/Physics-DSL-DesignPlan.md]
types: [UserSystemBasins, UserSystemVolume]
order: 1
---

# Physics Lab - Params

The first Inspector section, shown in the Physics Lab and on the
User System Params form. It lists the system's `param` lines.

```text
  slider + number   the param's value, over the range in the text
                    (param k = 0.5 [0, 2] gives 0 to 2)
  ∿                 animate this param
  ♪                 bind it to audio
  fixed · from text a param past the eighth: it keeps the value
                    written in the text (edit it there)
```

The first eight params get the slots `UserSysP0` to `UserSysP7`.
The sliders, animation, audio and `--param UserSysP0=...` all set
those slots. A slider change re-renders without recompiling the
system. A text with no `param` lines says so here.

Batch: `--param UserSysP0..P7`. A text given without its slots takes
the declared values.

See also: [System language](../../reference/system-language.md#params-and-lets),
[Physics Lab](../physics-lab.md).
