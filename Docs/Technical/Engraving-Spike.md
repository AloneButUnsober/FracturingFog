# Self-similar engraving — spike (#2381)

Issue: #2381 (epic #850), idea: [Theoretical-Fractal-RnD.md](Theoretical-Fractal-RnD.md) §2.16.
Prototype: `Probes/Engraving.cs`, run with `--engravingprobe` ([Probes/README.md](../../Probes/README.md)); the default checks take about a minute.
Sources: [Resources-Bibliography.md](../Resources-Bibliography.md#engraving), *Engraving on the field lines*.

**Question.** Each step of z → z² + c doubles the external angle, so field lines are nested from octave to octave. Can a theme draw the set as line art whose
spacing stays even on screen, whose ink matches the tone asked for, and which holds still in a zoom?

**Answer.** Go. Every measured question passes, and the user prefers the look to the Field Lines themes (2026-12-28, from the ten regions side by side). Next slice: #2456.

- **The ink is right.** Printed ink over tone is 1 within 2.5 % in all ten test views, and within 0.6 % in nine of them.
- **No moire found**, from 1.5 to 7.5 pixels between lines, with one sample per pixel.
- **No pops.** New lines grow from nothing, and lines meet across every change of iteration count.
- **No engine work.** The theme needs only what every theme gets today. It is already a text of some 30 lines in FF's colour language, right on the CPU and at
  zoom 1e40. On the shallow GPU path a bug found here gets in the way (#2455).
- **Next to the set, rings do the work.** Solid ink there, as first planned, hides up to nine tenths of a busy view. Rings alone need no orbit history and look better.

![Six regions](Engraving/regions.jpg)

*Classic Full View, Seahorse Valley, Elephant Valley, Double Spiral, Lightning Storm, Galaxy Spiral. One ink on paper, 5 to 10 pixels between lines.*

## 1. How it works

At escape, log z is a map of the outside of the set that keeps angles: its imaginary part is the external angle times 2ⁿ, its real part the potential times 2ⁿ. The
next step doubles both. So the lines at k/2ᵐ of a turn are nested, and so are the rings at k/2ᵐ of the potential, and both have the same spacing on screen.

1. One turn of the angle is 2π |z| / |dz/dc| wide. Divide by the size of a pixel: that is the turn in pixels.
2. Take the octave m where the lines are 5 to 10 pixels apart (`Spacing` to twice `Spacing`).
3. Draw the lines at k/2ᵐ at full width, tone × `Spacing`, and the ones half way between them at (2ᶠ − 1) of it, f being the way through the octave. The ink
   per area then stays at the tone asked for all through the octave, and at its end the new lines are full: nothing jumps.
4. Do the same with the rings where the tone is dark (cross-hatch). Two layers a and b print 1 − (1 − a)(1 − b).
5. The colour of a pixel is the share of it that the lines cover, mixed in linear light.

Step 5 must be exact for thin lines. A line 0.3 pixels wide covers 0.3 of a pixel, not one:

| Tone | Ink / tone | With plain antialiasing |
|---|---|---|
| 0.05 | 0.999 | 2.14 |
| 0.10 | 0.999 | 1.40 |
| 0.20 | 0.999 | 1.11 |
| 0.40 | 1.000 | 1.09 |
| 0.70 | 1.001 | 1.02 |

In dark tones the *gap* is thinner than a pixel, so the line on the far side of it counts too. Leaving it out made the ink jump by 0.29 at the end of an octave.

The tone in the pictures is light from the upper left on the surface normal, darker towards the set.

## 2. The four questions

**(a) Is the tone exact? Yes.** Ten built-in regions at 1920 × 1080, with an even tone and with the lit one:

| | Even tone 0.35 | Lit |
|---|---|---|
| Nine regions, ink over tone | 1.000 to 1.005 | 1.000 to 1.006 |
| Feigenbaum Point | 1.025 | 1.016 |

The band next to the set (section 3) is left out; there the ink is the outline of the set itself. Feigenbaum Point is almost all band, so little is left to measure.

**(b) Does it read at normal size? Yes.** A beat between lines and pixels would show as ink that swells and fades over some tens of pixels. Under a smooth window 64
pixels wide the ink is typically within 0.1 % of the tone, and 99 in 100 windows are within 2.6 %. At 960 × 540:

| Spacing, px | 99 in 100 windows within | With plain antialiasing |
|---|---|---|
| 1.5 | 1.5 % | 92 % |
| 2 | 1.1 % | 66 % |
| 3 | 1.0 % | 43 % |
| 5 | 0.9 % | 24 % |
| 7.5 | 0.8 % | 15 % |

(Classic Full View; Seahorse Valley is the same or better.) The expected failure below 4 pixels did not come: finer lines fade into an even grey. Against 6 × 6
samples per pixel, one sample is off by 0.05 to 0.07 (root mean square) and by more than a quarter in under 1 % of the pixels. Slanted lines look very slightly beaded. With 3 × 3
samples they are smooth. At 3840 × 2160 the lines keep their width in pixels, so the picture has twice as many.

**(c) Is it preferred to the Field Lines themes? Yes,** by the user, 2026-12-28. The two shipped themes with a fixed number of lines turn to noise in most of the ten views.

![Shipped themes and the prototype](Engraving/compare.jpg)

*Left and middle: Field Lines themes as shipped. Right: the prototype. Shown at half size.*

**(d) Does it hold still? Yes.** A zoom through two octaves at fixed points of the plane, all pixels of two views: the largest change of ink is 0.010 a step with 1,024
steps and 0.0026 with 4,096, so the change is smooth. Switching octaves at once, as a control, gives 1.0. Across the edge between two iteration counts the ink differs by less than 0.001
(20,000 points).

## 3. The three answers

**1. How wide is the band where the last z is not enough?** The angle of the last z only tells lines apart while a turn is longer than the spacing. The band is
`Spacing` × ln|z| / 2π wide in FF's distance estimate: with escape radius 512 that is 5.0 to 9.9 pixels for 5-pixel lines and 7.5 to 14.9 for 7.5-pixel lines. The
estimate in the issue (7 to 15) was right. Its share of the outside, for 5-pixel lines: 4 % in the full view, 40 % in Seahorse Valley.

![Next to the set](Engraving/near-the-set.jpg)

- **a. Solid ink:** simple, and it swallows the small spirals.
- **b. Rings alone:** log|z| does not have the problem, because it is never cut at a full turn. The field lines give way to the rings over the last octave. **Chosen.**
- **c. Orbit history:** the angle of z one step back tells the two halves of a turn apart, and so on. One step back is good to 0.0002 of a turn, two to 0.005, three to
  0.03, and there it ends: |z| is then about 2 and its angle is no longer the external one. That brings the band down to about a pixel, but the calculators keep no
  earlier z. The picture is finer, not clearly better.

**2. What does each path need?**

| Path | State |
|---|---|
| CPU | Works. 30 to 53 ms for a 960 × 540 frame as a C# theme, 24 ms with HSV; as text it takes 415 to 630 ms. |
| Deep zoom | Works: ink over tone within 0.1 % at zoom 1e10, 1e20, 1e40 and 1e80 around c = i. The theme must opt in to the deep distance unit (`IColorMapDistanceUnit`), which the colour language does for any text that reads `pxScale`. |
| GPU, shallow | The kernel passes 0 for the normal and the pixel size: 54 % of pixels wrong. With both worked out in the text every pixel matches. Bug #2455. |
| GPU, deep | Not run here. `DeepShadeKernelSource` (#2028) passes both. |

**3. Can the colour language say it?** Yes, all of it: `EngravingSource.Text` in the prototype gives the same picture as the C# theme (largest difference 1 of 255). It is 10 to 15
times slower than C#, so the shipped theme should be built in, with an HLSL body.

## 4. Prior art

Nothing here is new by itself, and FF should not call it new.

- **Even spacing of field lines.** Philip 1992 draws the field lines of the Mandelbrot set. Munafo's Mu-Ency says of that paper that a modification makes up for the doubling and
  gives black and white pictures. We have not read the paper; it is the closest prior art known.
- **Nested strokes.** Praun, Hoppe, Webb & Finkelstein 2001: strokes of a coarse level stay in every finer one, all have the same width on screen, new ones fill the gaps, so
  a zoom is steady. They credit Salisbury and Winkenbach for the strokes and Klein et al. 2000 for the levels. Bénard et al. 2010 do it for a single line.
- **Copperplate look.** Ostromoukhov 1999: layers of engraved lines merged with masks.
- **Field lines in fractal programs.** David Makin's MMF3-FieldLines for Ultra Fractal (with Chris Hayton) uses the stored orbit; no line count, spacing or hatching there. The page
  *Field Lines of M* shows a picture made with Fractint's external angles.
- **Not searched by hand:** the rest of the Ultra Fractal formula library, and Shadertoy. The fractalforums thread on the smooth external angle did not open.

**Patents.** US 8,402,076, 8,407,272 and 8,484,264 (Michael T. Everest) carry "including field line calculations" in their titles. As summarised to us from Google Patents, their independent
claims are about escape distances and interval arithmetic; field lines come in through winding counts in dependent claims of the last two. The prototype uses the angle of the last z
and none of those steps. Google shows 8,407,272 as expired for unpaid fees and the other two as running to January 2027. The claims of the parent, US 7,805,481, could not be read. This is a
note of what was found, not legal advice.

## 5. Safety

The picture is made of stripes. Paper against ink has a luminance contrast of 16 to 1. Lines 5 to 10 pixels apart on a 24-inch 1080p screen at 60 cm are about 4 to 8 stripes per degree,
which is within the range that can trouble people with pattern-sensitive epilepsy, and the pattern can fill the screen. FF has no checker for this yet. So the shipped theme should

- not animate the phase of the lines, nor cycle its colours;
- offer a lower contrast of ink and paper;
- say so in its help.

## 6. Verdict and next slice

**Go.** One slice:

- **#2456 Engraving as a built-in theme** (medium): C# map with an HLSL body, spacing, tone and contrast as theme parameters, rings next to the set, `--batch` by name, help with the
  stripe note. Best after #2455, or with the normal worked out in the shader.

Not filed: other families (Julia sets and z^d + c should follow from the same grid, with d in place of 2; not tried), two inks, guilloche, plotter paths, orbit history.
