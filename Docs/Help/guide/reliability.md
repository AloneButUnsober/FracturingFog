---
id: guide/reliability
title: Reliability (run report and convergence check)
aliases: [Run report, Convergence check, Reliability panel, RunReport, ConvergenceCheck, report.json, Is this picture real, Tighter tolerance, Second method]
category: guide/colour
contexts: [params.reliability]
related: [Help/guide/control-center.md, Help/guide/toolbar.md, Help/authoring/physics-lab/integrator.md, Technical/Physics-DSL-DesignPlan.md]
types: [HenonHeilesBasins, ThreeBodyBasins, SpinningBinaryBasins, MixmasterBasins, MagnetisedBlackHole, BlackHoleRingOrbits, BlackHoleShadow, UserPotentialBasins, UserHamiltonianBasins, UserSystemBasins]
---

# Reliability (run report and convergence check)

The physics types follow one path per pixel, step by step. Every step has a
small error. Near the boundary between two outcomes a small error is enough to
end at the other one, so a picture can look sharp and still be wrong in places.
**Reliability**, under the parameters and on the Physics Lab's Basins tab, says
how the picture was made and tests whether a more accurate one would differ.

## The run report

The first lines describe the frame on screen:

```text
Dormand-Prince 5(4), tolerance 1.0e-8; GPU (name of the card), fp64
718,474 launches, 31 undecided (12 out of steps)
Drift of the energy: 1.4e-8 median, 2.1e-7 largest
```

- the method, its tolerance or fixed step, the device and the precision (fp32
  is single precision, fp64 is double)
- the launches without an outcome, and how many of those stopped before the
  time limit: out of steps, stopped early because the step became too small, or
  not a finite number any more
- how far a quantity moved that the motion should keep: the energy, the Jacobi
  constant of the three-body type, or what a User System declares

What needs a look is in yellow below.

## The convergence check

**Check convergence** takes about 2,000 launches spread evenly over the view and
traces each again twice, in double precision on the CPU:

- with the same kind of method, at a tolerance a thousand times smaller
- with a second method that shares no formula with the first

Then it counts:

- **Changed**: both accurate results agree with each other, and not with the
  picture. These pixels are wrong.
- **Unsettled**: the two accurate results disagree. The motion is so sensitive
  there that double precision cannot decide it, and no setting will.
- **Next to another outcome**: one of the 8 pixels around it ended differently.
  A changed pixel there moves a boundary by a pixel. A changed pixel in the
  middle of an area is a bigger problem.

The first line is the verdict:

- **Converged**: nothing it checked changes, or only next to a boundary.
- **Not converged**: launches inside an area change, or surely more than 1 in
  100 of all launches do. Lower the tolerance; for a fixed step, shorten it.

The limits are FF's own choice. A view full of fine boundaries, such as
*Mixmaster - Kasner Basins*, can stay above 1 in 100 at any tolerance: almost
every pixel lies on a boundary there. Compare the counts at two tolerances to
see whether a lower one still helps.

The percentage comes from a sample, so a range is given with it: the share in
the whole picture lies in that range 95 times out of 100 (Wilson's interval).
When nothing changed among 2,000 launches, the share is below 0.2 %.

The check uses the final arithmetic of a saved picture, not the cheaper one of a
moving view. It takes from a fraction of a second to about 15 seconds for the
binary black holes; **Cancel** stops it. The result stays in the report until
the view or a parameter changes.

## The file beside a picture

Save Image, the poster, the wallpaper and the layered EXR export write
`NAME.report.json` beside `NAME.png` for these types: the report above, with the
convergence check if there is one for the view. Turn it off with **Save the
report beside pictures**. A file of that name that is not a run report is left
alone. Videos, slideshows, QR images and text art get none.

## Batch

```text
--convergence-check 2000     (a sample; full = every launch)
--run-report off             (no file)
--run-report run.json        (this file instead of NAME.report.json)
--run-report on              (also for types that follow no paths)
```

The batch run writes the same file for these types without being asked, and
prints the report. `full` takes several times as long as the picture itself.

## What it does not cover

- A discrete map has no steps, so there is nothing to refine. The report still
  counts its launches.
- The *Lagrange basins* view of the three-body type is a root finder, and the
  *Section* view of Black Hole and Ring draws many points per launch.
- The check compares outcomes, not colours: a colouring by time or by a chaos
  indicator can still move a little when nothing changed.
- It says whether the equations were solved well, not whether they are the
  right equations.

## Sources

- The second method is extrapolation of the modified midpoint rule:
  [Gragg 1965](../../Resources-Bibliography.md#gragg-1965),
  [Bulirsch & Stoer 1966](../../Resources-Bibliography.md#bulirsch-stoer-1966).
- The range of a sampled share: [Wilson 1927](../../Resources-Bibliography.md#wilson-1927).
- The first method: [Dormand & Prince 1980](../../Resources-Bibliography.md#dormand-prince-1980).
