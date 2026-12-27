# A Buddhabrot with a phase per visit — spike (#2132)

Issue: #2132 (epic #850), idea: [Theoretical-Fractal-RnD.md](Theoretical-Fractal-RnD.md) §3.8.
Prototype: `Probes/SpectralBuddhabrot.cs`, run with `--spectralbuddhaprobe` ([Probes/README.md](../../Probes/README.md)).
Sources: [Resources-Bibliography.md](../Resources-Bibliography.md#spectral-buddhabrot), *Buddhabrot with a phase per visit*.

**Question.** Let visit number n of an orbit add exp(iωn) to its pixel instead of 1. Does the result H_ω show the periods of the
orbits, what does it cost, and is it worth looking at?

**Answer.** Go, in a simpler form than planned.

- **It is a period map.** At ω = 2π/p the picture keeps the places where orbits circle with period p (or a multiple), and the phase says
  which step of the cycle passes there.
- **No complex accumulator is needed.** Count the visits by n mod p: p plain whole-number histograms, one add per visit as
  today. All frequencies k/p follow from one run, and changing k is a recolouring.
- **A free sweep of ω is not worth building.** Away from simple fractions the whole-plane picture is empty.

![Plain, 1/2, 1/3, 1/4, 1/6 and the three-period composite, orbits that escape](SpectralBuddhabrot/escaping.jpg)

*Orbits that escape. Top: plain Buddhabrot, ω/2π = 1/2, 1/3. Bottom: 1/4, 1/6, and periods 2, 3, 4 together (blue, amber, pale
violet). Hue is the phase in the middle four.*

![The same for bounded orbits](SpectralBuddhabrot/bounded.jpg)

*The same for bounded orbits (AntiBuddhabrot).*

## What it means

H_ω is the Fourier transform of the Buddhabrot along the iteration number. The average it is made of is the harmonic time average that
Levnajić & Mezić (2008) draw over the starting point; here it is collected where the orbit goes.

An orbit that starts near a component of period p circles near its cycle for a while, and all orbits near that component pass the j-th cycle
point at n ≡ j (mod p), because they all start at 0. At ω = 2πk/p their visits there add up with the phase 2πjk/p. An orbit with
another period puts every residue on the same pixel, and they cancel. So 1/2 shows all even periods, 1/4 those divisible by 4.

## 1. Checks

| Check | Result |
|---|---|
| ω = 0 against `BuddhaUniformSampler`, escaping and bounded, Standard and HD | bit for bit |
| n mod p histograms against a direct sum in double, 1/3, 2/5, 1/7 | 6e-13 of the visits |
| Whole-number weights (256 · cos, 256 · sin) against double | 2e-3 of the visits |
| n mod 12 on the GPU (D3D11, GT 710) against the CPU | same totals; 4 (Standard) and 10 (HD) of 921,600 counts differ, from the approximate division, as for the shipped kernel |

**Do bright places match the periods?** Two checks that use no phase:

*Cycle points.* The centres of the components of period p, found by Newton's method, give p cycle points each. Prediction for point j: phase
j/p turns. Counted: within an eighth of a turn, which chance gives in 25 %. The last column is the same test at a frequency that does not belong to p.

| Period | Escaping: phase fits, coherence² | Bounded: phase fits, coherence² | Wrong frequency: escaping, bounded |
|---|---|---|---|
| 2 | 100 % (1 point), 0.43 | 100 % (2), 0.68 | 0 %, 50 % |
| 3 | 100 % (8), 0.22 | 100 % (8), 0.65 | 13 %, 13 % |
| 4 | 84 % (19), 0.25 | 100 % (19), 0.56 | 21 %, 5 % |
| 5 | 79 % (48), 0.13 | 88 % (49), 0.49 | 35 %, 8 % |
| 6 | 75 % (93), 0.09 | 79 % (80), 0.26 | 17 %, 13 % |

*Returns.* For every visit, the smallest number of steps after which the orbit comes back within 0.05. Rank correlation, over pixels, of the
coherence at 1/p with the share of visits that return after a multiple of p steps:

| Frequency | multiples of 2 | of 3 | of 4 | Share in the brightest 2 % of the pixels (average) |
|---|---|---|---|---|
| 1/2 | **0.41** | −0.03 | 0.28 | 0.69 (0.21) |
| 1/3 | 0.07 | **0.31** | −0.05 | 0.55 (0.14) |
| 1/4 | 0.14 | −0.11 | **0.22** | 0.47 (0.10) |

The matching period always wins, but the correlation is moderate: most pixels are crossed by orbits of many kinds and are dark at every
frequency. (Before the run a correlation of 0.3 had been guessed as the pass mark; 1/4 misses it. The probe now checks only that the matching period wins.)

## 2. Other frequencies: the Siegel curve

Prediction made before the first picture: at ω = 2πt, with t irrational, the orbit of the point of the main cardioid with rotation number
t runs along its Siegel curve, and H should have the phase nω there.

- **Over the whole plane it fails.** For three values of t the phase fits at 28 to 32 % of 400 points, hardly better than chance. The orbits
  that start near one boundary point are too few among all others, and their neighbours turn at slightly different rates.
- **With c kept near the point it holds.** Within 0.1 the phase fits at 62 to 70 %, within 0.01 at 98 to 100 %, within 0.001 at
  100 % (coherence 0.77). With the wrong frequency it stays between 23 and 37 %.

![Phase round the golden-mean Siegel curve, c within 0.01 and 0.001](SpectralBuddhabrot/siegel.jpg)

*ω/2π = golden mean, c within 0.01 (left) and 0.001 (right) of the boundary point: the hue goes once round the curve.*

So sweeping ω, as the issue proposed, shows the pictures of simple fractions with emptiness between them. A small window for c is what would make other
frequencies interesting.

## 3. Cost and memory

| Histogram | CPU, escaping (12 threads) | CPU, bounded | GT 710, escaping | Memory at 1920 × 1080 |
|---|---|---|---|---|
| Counts only (GPU: the shipped kernel with 3 bands) | 43 ms | 268 ms | 565 ms | 8 MB (3 bands: 25 MB) |
| Complex sum, 1 frequency | ×1.7 | ×2.3 | ×1.13 to 1.18 | 25 MB |
| Complex sums, 3 frequencies | ×3.7 | ×4.8 | - | 58 MB |
| Complex sums, 8 frequencies | ×13 | ×14 | - | 141 MB |
| **n mod 12: frequencies k/12** | **×1.65** | **×1.5** | **×1.02 to 1.08** | 100 MB |

(1920 × 1080; CPU 3.4 million samples, GPU 2 million.) n mod p is the cheapest way to any number of frequencies, and its counts are as safe
as today's. Complex sums in 32-bit whole numbers are not: an AntiBuddhabrot at 640 × 480 with 8 million samples reaches 95 % of the range.
Memory is the price: p = 12 at 7680 × 4320 needs 1.6 GB, so a poster should keep only the layers its view needs.

## 4. Noise

Noise over signal between two seeds at 640 × 480, orbits that escape, first 29 visits not drawn:

| Samples | plain | 1/2 | 1/3 | 1/4 | 1/5 |
|---|---|---|---|---|---|
| 0.5 M (today's default) | 0.55 | 1.49 | 2.45 | 3.70 | 4.38 |
| 2 M | 0.27 | 0.69 | 1.12 | 1.61 | 2.15 |
| 8 M | 0.13 | 0.34 | 0.58 | 0.76 | 1.08 |
| 32 M | 0.07 | 0.17 | 0.29 | 0.38 | 0.56 |
| 128 M | 0.03 | 0.08 | 0.14 | 0.19 | 0.27 |

- The noise falls as one over the root of the samples, as for counts. For the quality of the plain picture at 2 M, 1/2 needs 4 times the
  samples, 1/3 16 times, 1/5 64 times. 48 million samples at 960 × 720 took 0.44 s here, so this is affordable.
- N unrelated visits give |H|² = N on average, so sparse pixels look coherent. Take the noise off before the root: |H|² − N is the
  unbiased form (Vinck et al. 2010 use it for signals of nerve cells). Measured, the noise is 1.0 to 1.6 N for ω ≠ 0, because visits of one orbit
  belong together; the pictures take off 2N.
- **Leave out the first visits.** Visit n has the same phase in every orbit, so the first few layers add up at any ω and paint the outline
  of the set over the map. Starting at visit 30 removes that.
- Bounded orbits: noise up to 130 N at 1/2, since one orbit can rest on a pixel for thousands of visits. The signal is stronger as well.

## 5. The other phase

The issue also names an action-like phase, a sum of log|z| along the orbit. Tried with the sum of log|2z|, which is the log of the stretching so far:
mean coherence² 0.005 (factor 1) and 0.0003 (factor 4). The stretching differs from orbit to orbit, so nothing lines up. **Drop it.**

## 6. Prior art

Three web searches on 2026-12-27, two of them deep, after the one of 2026-12-02. Known: the Buddhabrot and its colouring by orbit
length (Green), and harmonic time averages for maps of the plane and higher (Levnajić & Mezić). **Close, and not read:** a search summary describes
a 2010 post in the FractalForums thread *Buddhabrot on GPU* that proposes treating each point as a wave whose frequency comes from the
iteration count or the period, turned into a colour. The forum's database was down and the archived copy could not be reached. It is listed
under *Citations awaiting verification*. Until it is read, **do not call this new**.

## Slices

| # | What | Status |
|---|---|---|
| 1 | Period map for Buddhabrot and AntiBuddhabrot: histograms by n mod p on CPU, D3D11 and Vulkan; phase, share and three-period views; first visit drawn | **#2413**, high |
| 2 | A window for c (centre and size), which also gives the Siegel pictures at any ω | not filed |
| 3 | Metropolis sampling for these views, after its bias is fixed (#2376) | not filed |

The shared density accumulator (F-H) needs no complex weight. The *phase weight* text of the Physics DSL plan has no use here for the
same reason; the log-stretch trial was its main candidate.

## Limits of this spike

- Probe code only: no type, theme, help or batch flag was added.
- The GPU test covers D3D11 and orbits that escape. Bounded orbits need the repeat counts of their cycles split over the residues, which only the CPU
  prototype does. Vulkan was not tried.
- z² + c only.
- Noise was measured at one frame size.

## Running it

```powershell
FracturingFog.com --spectralbuddhaprobe checks
```

Words: `checks` (default, about 10 s; includes `siegel` and `periods`), `siegel`, `periods`, `noise`, `cost`, `range`, `gpu`, `view`. Pictures go to
`%TEMP%\ff-spectralbuddha`.
