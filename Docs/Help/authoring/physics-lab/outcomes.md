---
id: authoring/physics-lab/outcomes
title: Physics Lab - Outcomes
aliases: [User System fates, Fate colours]
category: authoring
contexts: [physics.section.outcomes]
related: [Technical/Physics-DSL-DesignPlan.md]
types: [UserSystemBasins, UserSystemVolume]
order: 3
---

# Physics Lab - Outcomes

One row per fate: the text's `exit if`, `attractor` and `classify`
rules, numbered in the order they are written.

```text
  swatch        the fate's colour; click to pick from the safe
                palette or type #RRGGBB + Enter (Default resets it).
                A changed colour has a yellow border.
  name, rule    the rule's name (or its number) and its text
  %             the fate's share of the launches in the last frame
  Reset colours every fate back to the default palette (board 43),
                no fate yet back to #2A2A2A
```

The default colours avoid red and green pairs. A categorical colour
theme overrides these colours.

Batch: `--param UserSysFateColors=#4881F2,...` and
`--param UserSysNoFateColor=#2A2A2A`.

See also: [System language](../../reference/system-language.md#fates-exit-attractor-classify),
[Physics Lab](../physics-lab.md).

How fractal the boundaries between the outcomes are, as figures or as a picture: *Basin boundaries* ([Basin boundaries, entropy and dimension](../../guide/basin-measures.md)).
