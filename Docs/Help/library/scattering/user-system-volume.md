---
id: library/scattering/user-system-volume
title: User System Volume
aliases: [User System Volume]
category: library/scattering
contexts: [type.UserSystemVolume]
related: []
types: [UserSystemVolume]
order: 13
---

# User System Volume

## User System Volume

The basins of a User System over three launch variables, seen in
3D (#2167). Write `launch x y z` in the system text: the first two
run across the box and the third runs up. Each cell of a grid over
the launch box is one launch, traced exactly as a pixel of the 2D
User System is (same launch, integrator, rules and fate) and
coloured the same way. A horizontal slice of the volume is therefore
the 2D User System picture with its third launch value set to that
height. Right-drag to orbit, the wheel to move in and out.

A system with only two launch variables stacks its 2D picture over
its first param instead: the up axis sets that param, so each slice
is the 2D picture at one param value. A system with no third launch
variable and no param has no volume (yellow frame, the status bar
says why).

```text
Launch box: a centre and a width for each launch variable (Launch
tab). Up is the third launch variable, or the first param.
Grid: cells per side, 16 to 256. One launch per cell: 96 is 884,736
launches, so the first frame takes about as long as a large 2D
frame. The grid is traced once; orbiting and the draw settings only
re-draw it.
Show:
  Boundaries (default): the decided cells with a neighbour of
    another fate, the surfaces between the basins.
  Fates: every decided cell (you see the outside of the box).
  OneFate: one fate's basin as a solid (Fate: its number, the exit
    and attractor rules counted 0, 1, ... in statement order).
Opacity: how solid a drawn cell is (extinction per box side).
Raymarch steps: samples along the box diagonal.
```

Drawing: the volume renderer of the Cosmic Web (front-to-back
emission and absorption along each ray, the direct volume rendering
model of Drebin, Carpenter and Hanrahan, 1988), with the box not
wrapping at its faces, the fate colours blended with how much of each
cell is drawn so a colour never leaks into an empty cell, and each
sample shaded by the gradient of the drawn cells as a surface normal
with the light at the eye (the gradient shading of Levoy, 1988), so
boundary sheets read as surfaces. Undecided launches and points that
are not a launch are never drawn.

Batch: the system text, params and integrator keys are the User
System's, plus UserSysVolumeCenterA/B/C, UserSysVolumeSpanA/B/C,
UserSysVolumeGrid, UserSysVolumeShow, UserSysVolumeFate,
UserSysVolumeOpacity, UserSysVolumeSteps and the orbit camera
(UserSysVolumeCameraDistance / Theta / Phi), all as --param and in
the Command builder. The preset 'User System Volume - Duffing over
Damping' is the Duffing Wells system with the damping as the up axis.

## On the GPU

Both stages can run on the graphics card (#2253) when the GPU is
allowed: GPU compute (Ctrl+G) in the live view; GPU render (Lighting
& FX) in exports, posters and --batch; never with --gpu off.

The trace takes the User System's GPU route, with its rules and
switches: GPU precision Double traces in fp64 (on a card with double
support, #2163), Single in fp32, and the system must be one the GPU
can run (no maps, attractor rules or `section every` yet). FF_GPU_USER_SYSTEM
(else FF_GPU_ODE) set to gpu or cpu forces a side; auto measures the
first GPU grid against the CPU and keeps the faster.
FF_GPU_ODE_BACKEND picks D3D11 or Vulkan. Cells inside a basin get
the CPU's fate; cells on a boundary can move, because single
precision runs with the tolerance raised to at least 2e-5 (fp64
runs at the requested tolerance, so far fewer move). With precision Double (the preset's), a
grid traced during a live change (a param slider, the box,
animation) is traced in fp32 on the GPU unless Control Center >
Performance > Physics live precision is Double; the still view then
traces it again in double (on the GPU, or the CPU). Orbiting
never traces again.

The drawing runs on D3D11, else Vulkan, and matches the CPU drawing
to about one colour unit. FF_GPU_USER_SYSTEM_VOLUME (auto, cpu,
d3d11 or vulkan) picks the backend. The grid goes to the card once,
so orbiting and the opacity and step settings only re-draw.

```text
Status bar:
  [GPU: card]           the trace ran on the GPU in fp64 (the perf
                        HUD's gpu line says where the drawing ran)
  [GPU fp32: card]      the same in fp32
  [GPU fp32 live: card] a live grid in fp32; the still view settles
                        in double
  [GPU raymarch: card]  the trace ran on the CPU, the drawing on
                        the GPU
  [CPU: reason]         neither: why the trace did not use the GPU
The status bar's precision text also gives the trace time and where
it ran, and the drawing's backend and time.
```
