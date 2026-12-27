# How accurate the deep reference orbits are (#1271)

Issue: #1271, from the "SM-6 tail" of [Open-Work-Plan.md](../Open-Work-Plan.md).
Probe: `--odorbitprobe` ([Probes/README.md](../../Probes/README.md)), measure in `Probes/OdOrbit.cs`, regression test `S1271ReferenceOrbitAccuracyTests`.
Sources: [Resources-Bibliography.md](../Resources-Bibliography.md#reference-orbit-accuracy), *Accuracy of reference orbits*.

**Question.** The Extreme tier zooms to 1e100 with a reference orbit in octuple-double (OD, eight doubles). Nobody had measured how
right that orbit is at 1e70 and deeper after 100,000 steps. If it were not right, the 1e100 limit would have to come down.

**Answer. The limit stays.** Over up to a million steps the OD orbit's rounding moves the picture by at most 2.3e-26 of a pixel at 1e100
(3840 pixels wide), and by 2.3e-16 of a pixel at 1e110, where BigFloat takes over. Frames made with it have the same count at every pixel
as frames made with an exact orbit. The first wrong pixels appear at 1e122 in frames 160 pixels wide, which is about 1e121 at 3840. No zoom limit needs to change in any arithmetic.

One speed bug came out of it: most minibrot frames past 1e42 do not find the period of their reference orbit (#2422, §6).

## 1. What to measure

The issue proposed to compare OD with quad-double (QD) at a depth both resolve. That gives the wrong answer for a chaotic centre. At
c = -sqrt(3.7) the OD orbit is 1e-3 away from the true orbit after 506 steps, and after that the two have nothing in common. The picture
is right all the same.

A frame needs less. With rounding, the computed orbit Z obeys

    Z(n+1) = Z(n)^2 + c + e(n)

with a tiny known e(n). A pixel is computed as an offset from Z, so its own orbit gets the same e(n): it is an exact orbit with small
kicks. To first order all kicks up to step n act as one shift of c,

    s(n) = E(n) / D(n),    E(n+1) = 2 Z(n) E(n) + e(n),    D(n+1) = 2 Z(n) D(n) + 1    (D = dZ/dc).

The picture is that of the centre c + s. Divided by the pixel spacing, s says how many pixels the frame is off.

- **No better arithmetic is needed.** A double is an integer times a power of two, so e(n) is found exactly with big integers. An error
  that all of FF's routes share shows up too; the quad-double square's (#2358) had stayed hidden because every route used the same orbit.
- **The idea is old.** It is backward error analysis (Wilkinson), and the shadowing of a noisy orbit by a true one (Hammel, Yorke and
  Grebogi). Coven, Kan and Yorke proved for tent maps that a noisy orbit is always close to a true orbit of the map with a perhaps
  slightly larger slope, which is the same kind of statement.
- **For the Mandelbrot set too.** Munafo wrote in 1996 that the iteration itself shrinks the errors of earlier steps, so that the
  total is only about twice the round-off of one step, unless the orbit comes near 0. The factor 1 / D(n) above is that effect. FF adds the
  number for each centre, in pixels, and the check on frames. A program by Heiland-Allen on the error of perturbation could not be read,
  so FF claims nothing as new.
- **Two checks that do not depend on each other.** While the orbit still follows the true one, (computed - true) / D must give the same s.
  It does, to 4e-12. And a frame made with a reference that is poor on purpose must be the frame of the shifted centre (§4).

## 2. The OD orbit

Pixels at 1e100, 3840 wide. "Leaves": first step more than 1e-3 from the true orbit.

| centre | steps | largest rounding error of a step | shift, pixels | leaves the true orbit |
|---|---|---|---|---|
| minibrot, period 34,352 (1e74) | 1,000,000 | 2^-424.9 | 1.2e-27 | never |
| minibrot, period 180,800 (1e94) | 1,000,000 | 2^-424.6 | 6.7e-28 | never |
| minibrot, period 213,344 (1e99) | 1,000,000 | 2^-424.6 | 1.5e-28 | never |
| minibrot, period 951,094 (1e68, bench-kit) | 1,000,000 | 2^-425.1 | 3.0e-27 | never |
| spiral centre (Misiurewicz point) | 1,069 (escapes) | 2^-428.3 | 7.7e-29 | step 1,039 |
| real chaotic, c = -sqrt(3.7) | 200,000 | 2^-423.9 | 2.0e-27 | step 506 |
| gap of the cusp, 1/4 + 1e-9 | 99,347 (escapes) | 2^-424.6 | 4.7e-28 | never |
| gap at -3/4, 3e-5 up | 104,724 (escapes) | 2^-424.9 | 2.3e-26 | never |

- **The length of the orbit hardly matters.** A kick at step n counts as e(n) / D(n), and D grows. Only steps where D is small add much:
  the first ones, and slow passages such as the gap at -3/4.
- **The worst case is still 24 decades below a hundredth of a pixel**, which it would reach at 1e124.

## 3. Every arithmetic at the deepest zoom it serves

120,000 steps (20,000 for the last column), same eight centres, shift in pixels:

| | DD at 1e25 | QD at 1e50 | OD at 1e100 | OD at 1e110 | BigFloat at 1e110 | at 1e300 | at 1e1000 |
|---|---|---|---|---|---|---|---|
| largest | 0.0012 | 1.9e-11 | 2.3e-26 | 2.3e-16 | 6.6e-17 | 1.3e-16 | 1.2e-16 |

Double-double at 1e25 has the least room: a thousandth of a pixel in the gap at -3/4, a ten-thousandth elsewhere. That is below what a frame
shows, and QD takes over there.

## 4. Frames

160 x 120 pixels, CPU. The exact orbit is computed with 1,400 bits and rounded to the eight limbs only for storage.

| view | different counts in the frame | pixels that differ, FF's OD orbit against the exact one |
|---|---|---|
| minibrot, period 34,352 at 1e74 (cap 687,040) | 14,471 | 0 |
| minibrot, period 213,344 at 1e99 (cap 4,266,880) | 16,925 | 0 |
| spiral centre at 1e70, 1e100, 1e109 | 58 to 62 | 0 |
| c = -sqrt(3.7) at 1e100 | 24 | 0 |

- **The middle pixel is left out.** It lies on the centre itself, so its count tells how many digits the centre has. On the spiral it is 1,069
  with OD, 1,089 with the exact orbit, at every zoom.
- **Pixels iterated exactly** (48 per view, up to 4.3 million steps each): all 48 right on the spiral at 1e100, 44 of 48 at 1e99. The four misses
  are the same with an exact reference, so they come from the pixel's own double arithmetic in the most sensitive places.
- **Past its range** (FF has changed to BigFloat by then): OD's first wrong pixels come at 1e122 on the spiral and at 1e126 on the real centre;
  at 1e130 a quarter to a half of the frame is wrong. In a frame 3840 pixels wide the pixels are 24 times smaller, so all this comes 1.4 decades earlier.

**A poor reference, on purpose.** The orbit was kept to so few bits that the predicted shift is about a pixel:

| view | bits | predicted shift, pixels | counts that differ from the true frame | from the frame of the shifted centre | what a further 0.001 pixel changes |
|---|---|---|---|---|---|
| period 34,352 at 1e74 | 252 | (-0.67, -0.08) | 93.4 % | 49.9 % | 75.4 % |
| spiral at 1e100 | 336 | (0.79, 1.85) | 43.8 % | 0.00 % | 1.15 % |
| period 213,344 at 1e99 | 334 | (0.12, 1.18) | 93.1 % | 0.01 % | 88.1 % |

So the prediction is right to better than a thousandth of a pixel. In the first view it is not exact: every second count is off, mostly by a few in
150,000. That frame is so fine that a move of a millionth of a pixel changes 1,646 of its counts, and the kicks after a pixel has left the
reference are not part of one common shift. They add about 1e-4 of the shift there. For OD that is 1e-4 of 1e-26.

## 5. Predictions made before measuring

| prediction | outcome |
|---|---|
| OD leaves the true orbit within about 1,000 steps at a chaotic centre, harmlessly | yes, step 506 |
| shift below 1e-18 pixels at 1e100 | yes, 2.3e-26 |
| both ways to get the shift agree to 1e-6 | yes, 4e-12 |
| the poor reference gives the frame of the shifted centre, 99 % of the counts | at 1e99 and 1e100 yes; at 1e74 only half of them (§4) |
| no pixel differs at 1e70, 1e100, 1e109; the first ones between 1e118 and 1e124 | yes; 1e122 on one centre, 1e126 on the other |
| QD about 1e-9 pixels at 1e50, DD 1e-3 to 1e-1 at 1e25, BigFloat about 1e-18 at any depth | QD 1.9e-11, DD 1.2e-3, BigFloat 1.3e-16 |

## 6. Found on the way: the missed period (#2422)

The reference orbit of a minibrot centre can stop after one period. DD, QD and OD stop only when |Z| falls below the pixel size. At a nucleus |Z|
is the centre's error times dZ/dc, about 1 / sqrt(size), so even a centre right to 1e-24 of a pixel fails the test, and past about 1e83 no OD
centre can pass it. In a ladder of 24 minibrots from 1e14 to 1e106 the period was found in 6, and in all 24 on the BigFloat route, which got the better
test in #2032. The picture is right either way. A small frame at 1e98 takes 131 ms instead of 6 ms, a frame of 1920 x 1080 takes 328 ms instead of 199 ms.

## 7. Running the probe

`FracturingFog.com --odorbitprobe` runs everything in about a minute and a half on eight cores. The parts can be run alone:
`orbits`, `tiers`, `render`, `moved`, `exact`, `period`, `break`.
