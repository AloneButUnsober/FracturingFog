# Solar-system particle fates — spike (#2286)

Issue: #2286 (epic #2048). Prototype: the three system texts in
[SolarFates/](SolarFates/), checks: `Server.Tests/S2286SolarFatesTests.cs`.
Sources: [Resources-Bibliography.md](../Resources-Bibliography.md), *Solar-system particle fates*.

**Question.** Release particles in the solar system, colour each start by what becomes of it. Which
models come first, and what engine do the later test-particle slices (#2141, #2144, #2145, #2150,
#2151; foundation F-G of the [work order](Open-Issue-Development-Sequence.md)) share?

**Answer.** Go. The User System family (#2161) already is the engine for launch-plane fate maps: it
takes forces that depend on time, up to 16 state variables, exits, `classify`, chaos colourings,
launch volumes, the CPU and GPU integrators and `--batch`. Both candidate models run on it as plain
text, with no engine change. Two things are missing: a view that draws the *particles* rather than
their launch plane, and a cheaper route for very long runs (see *Foundation F-G*).

## First models

### 1. Dust near a planet (`dust.txt`, `dust-release.txt`)

The planar restricted three-body problem with radiation pressure and Poynting–Robertson drag.

- **Frame:** turning with the Sun at (−μ, 0) and the planet at (1 − μ, 0); one planet orbit = 2π.
- **Pressure:** solar gravity is multiplied by 1 − β, β being radiation force over gravity. The
  potential is Zotos (2015): Ω = (1 − β)(1 − μ)/r1 + μ/r2 + (x² + y²)/2.
- **Drag:** −(K(1 − μ)/r1²)·[(ṙ/r1) r + v], with r and v measured from the Sun in a frame that does
  not turn, and K = (1 + sw)·β·(planet speed / c). This is the first-order force of Burns, Lamy &
  Soter (1979) as written by Moro-Martín (2013), who takes sw = 0.35 for the solar wind.
- **Fates:** 0 hits the Sun, 1 hits the planet, 2 escapes, none = still flying at the time limit.
- **Launch:** `dust.txt` gives every start the same Jacobi constant and sends it clockwise, as Zotos
  does. `dust-release.txt` lets each grain go from a parent on a circular orbit; that is the physical
  case, where β alone decides whether the grain is bound (lost from β = 1/2 without a planet).

The Jacobi constant is kept while K = 0, so the drift readout works; with drag it changes, as it must.
At real scale K is tiny: β = 0.1 at the Earth gives about 1.3e-5. The drag picture below uses 1e-3,
about 75 times too much, to show the effect in 16 orbits. Help for a shipped preset must say so.

### 2. Sun, Earth and Moon (`sun-earth-moon.txt`)

The planar bicircular problem: the Earth and Moon circle their centre of mass, the Sun circles
the same point, and the spacecraft pulls on nothing.

- **Frame:** turning with the Earth and the Moon. The Sun goes round clockwise at 0.925195985.
- **Sun:** its direct pull, less the pull it has on the frame's origin. Equation and constants from
  de Almeida Junior et al. (2021), scaled to the units of the frame.
- **Fates:** 0 falls back to the Earth, 1 hits the Moon, 2 leaves (10 Earth–Moon distances).
- **Launch:** from a 167 km circular Earth orbit along the direction of motion; across is the place on
  that orbit, up is speed, or launch date with `date = 1`. Speed against departure angle is the
  launch map of Fu et al. (2026), who map escapes only.

The model is not a consistent solution of the three-body problem: the three bodies' own orbits are
prescribed circles in one plane. It shows structure; it does not plan a mission.

## Measurements

`--batch --basin-stats`, CPU, double precision. D = 2 − α from the uncertainty exponent; a smooth
boundary gives D = 1. "S_bb" is the boundary entropy without the undecided launches; above ln 2 = 0.693
it shows a fractal boundary, below it decides nothing (Daza et al. 2016, `BasinMeasures.cs`). Centres are
the `--x --y` values, whose y runs downwards: `--y -0.95` launches at y = 0.95.

| Map | Centre, zoom, time | Size | D = 2 − α | S_bb | Undecided |
|---|---|---|---|---|---|
| dust, β = 0.1 | (0, 0), 0.9, 100 | 480x270 | 1.796 | **0.715** | 16 % |
| dust released, β = 0.2 | (0, 0), 0.9, 200 | 480x270 | 1.924 | 0.621 | 67 % |
| the same, closer | (0.75, 0.3), 8, 100 | 400x225 | 1.847 | 0.593 | 42 % |
| the same with drag, K = 1e-3 | (0, 0), 0.9, 100 | 400x225 | 1.885 | **0.781** | 65 % |
| Sun–Earth–Moon | (π, 0), 0.7, 40 | 320x180 | 1.633 | 0.577 | 15 % |
| the same without the Sun | (π, 0), 0.7, 40 | 320x180 | 1.639 | 0.551 | 20 % |
| Sun–Earth–Moon, shorter | (π, 0), 0.7, 25 | 400x225 | 1.500 | 0.581 | 26 % |
| closer | (3.6, −0.75), 6, 25 | 320x180 | 1.322 | 0.659 | 22 % |
| closer still | (3.6, −0.95), 40, 25 | 400x225 | 1.540 | **0.715** | 95 % |
| launch date (`date = 1`, ratio 1.402) | (π, 0), 0.7, 25 | 400x225 | 1.647 | 0.650 | 15 % |

- The dimension stays well above 1 at every zoom tried, so the boundaries are not smooth curves
  seen from afar. It changes with place and time limit; no single number describes a map.
- D counts "undecided" as one more outcome. Part of the boundary is therefore between a fate and
  "not yet", and moves when the time limit does. The 95 % row is mostly that. S_bb leaves them out: of the
  ten maps it confirms three, two of them narrowly, all with three fates. The case for the others is D.
- The Sun changes the picture clearly but not its dimension. It breaks the Jacobi constant.
- Cost of these frames on the CPU: 3 to 30 s to render.
- On the GPU, single precision is the fast route and double is not. The maps' own fates were compared with the
  CPU's: in double none differ (160x90); in single the differences inside a basin stay within what the CPU itself
  moves at the looser tolerance (240x135: 0, 1 and 16 launches), with up to 1.2 % more at the boundaries.

Speed, measured with `--odegpuprobe` on the *Three-Body Twin* preset, whose equations are those of `dust.txt`
without radiation:

| Machine | CPU, double | CPU at single's tolerance | GPU single (Vulkan) | GPU double (Vulkan) |
|---|---|---|---|---|
| RTX 5080, 24 threads, 1280x720 | 5,598 ms | 1,633 ms | 73 ms (77x; 22x at equal tolerance) | 10,398 ms (0.5x) |
| GT 710, 12 threads, 160x90 | 546 ms | 96 ms | 59 ms (9x; 1.6x at equal tolerance) | 14,875 ms (0.04x) |

So the particle view (#2406) should run in single precision, with double on the CPU as the reference, and a long
run that needs double (#2150) gains nothing from either card.

## Checks against something else

| Check | Result |
|---|---|
| Critical Jacobi constants C1–C3 at β = 0.1, μ = 1/5 against Zotos (2015), Table 1 | equal to 2e-9 |
| β = K = 0 against the built-in Three-Body Fates | at least 97 % of the fates equal |
| Drag from a circular orbit against the closed-form time a²/(4K) | within 0.2 % |
| Aphelion of a released grain against a/(1 − 2β) | within 0.1 % |
| Grain lost between β = 0.49 and 0.501 | yes (theory: 1/2) |
| Sun–Earth–Moon against a separate RK4 run in a frame that does not turn | within 2e-5 after 9 days |
| Sun off: Jacobi constant kept | to 1e-6 |
| The Sun's rate against Kepler's third law | to 5e-9 |

## Foundation F-G: the test-particle fate engine

**Decision: no new engine.** A slice writes a system text and uses `UserSystemScene` and the shared
GPU ODE template (#2049). The contract:

1. **Potential** — the right-hand sides, with `d(…)` for gradients.
2. **Movers** — three ways, all without engine work: a formula of `t` (circular orbits); a fixed
   number of fixed-point steps of Kepler's equation (eccentric Jupiter, four steps, tried); extra
   state variables that integrate the mover beside the particle (two galaxy cores on a parabola, tried).
3. **Launch set** — two axes, a third as a volume. Any quantity can be an axis: a state variable with
   rate 0 carries it (`sa' = 0` for a semi-major axis), so maps over (a, e), speed or date need nothing new.
4. **Fate rule** — `exit` for hits and escape, `classify` at the time limit for everything read from
   the final state (which galaxy a star is bound to).

What each dependent slice needs beyond a text:

| Slice | On the engine today | Missing |
|---|---|---|
| #2141 A7 galaxy collision | Stars by launch place: stayed / captured / lost. Tried with two cores, 320x180 in 4 s, D = 1.33 (S_bb 0.587), core orbit energy kept to 2.3e-10 | the particle view |
| #2144 A10 tidal disruption | debris fates in a Newtonian field | the particle view; the black-hole renderer |
| #2145 A11 stellar streams | the satellite as a mover | the particle view |
| #2150 B2 Kirkwood gaps | (a, e) map with MEGNO | the long-run route |
| #2151 B3 rings | moons as formulas of `t` | the particle view and the long-run route |

**Missing piece 1: the particle view.** The family draws the launch plane. Bridges, tails, streams and
rings are pictures of where the particles *are* at time t, coloured by fate or by origin. The trace
already returns the final state; what is needed is to project it and accumulate it with the shared
density accumulator (F-H, #2268). It should be built once, before A7, A10, A11 and B3.

**Missing piece 2: the long-run route (belongs to #2150).** Measured for one asteroid with an
eccentric Jupiter, one core, a_J = 1:

| Method | Steps a Jupiter year | µs a Jupiter year | Error of a after 50 years |
|---|---|---|---|
| Dormand–Prince, 1e-9 | 360 | 343 | below 1e-6 |
| Dormand–Prince, 1e-11 | 915 | 591 | reference |
| `symplectic4`, step 0.05 | 126 | 152 | 1.3e-5 |
| `verlet`, step 0.02 | 314 | 105 | 2.8e-4 |

(The adaptive step count includes refused steps; the times include run-to-run noise.) With MEGNO, 97
launches for 1,000 Jupiter years took 9.4 s on 12 threads. A 320x180 map of the same length would take
about 1.5 hours, and gaps open over far longer times. So B2 needs an averaged map or a much larger
step, not just the GPU; Wisdom (1983) used a map, and that paper is still to be read.

The one-dimensional scan (e = 0.2) shows the approach is right: MEGNO sits at 2.0 for ordinary
launches and leaves it at a = 0.48, 0.52, 0.5425, 0.5575, 0.5675 and around 0.63. The resonance formula
a = (p/q)^(2/3) gives 0.4807 (3:1), 0.5200 (8:3), 0.5429 (5:2), 0.5579 (12:5), 0.5684 (7:3) and
0.6300 (2:1). In 1,000 years these are mostly resonant islands (MEGNO below 2); strong chaos appears
only from a = 0.67 on, near Jupiter.

**Capture into a resonance as a fate** is not covered: it needs an average over the last part of the
run. Extra state variables that integrate the cosine and sine of the resonant angle should do it
within the language. Not tried.

**Limits to keep in mind:** eight sliders a text; 16 state variables, of which every mover and every
launch axis that is not a position uses some.

## Prior art

The maps are not new kinds of pictures. Fate basins with radiation pressure are Zotos (2015); in the
Earth–Moon problem de Assis & Terra (2014) and Zotos (2016); escape maps with the Sun included, Fu et al.
(2026). Low-energy routes through the necks at L1 and L2 are Koon, Lo, Marsden & Ross (2000, 2001) and
Belbruno & Miller (1993). In a short search we found no fate map with fractal boundaries of the
bicircular problem, nor one for released grains with drag; that is no claim that none exists. FF
adds the sliders, the zoom and the measured boundary on any such system.

## Follow-ups

Filed (at most two at a time, CLAUDE.md *Brainstorm and design sessions*):

1. #2405 — the three texts as User System presets, with help (medium).
2. #2406 — the particle view, the missing piece of F-G (high). Before #2141, #2144, #2145 and #2151.

Not filed yet: the long-run route (part of #2150); capture into a resonance (dust rings: Dermott et al.
1994, Weidenschilling & Jackson 1993, Liou et al. 1995, all still to be read); a ring of several planets;
the Störmer problem (Dragt 1965; already in the epic's list); inclined launches as a volume (#2283);
time to the fate as relief height (#2282, built: needs a preset only); a real ephemeris (data
licence not checked). The Yarkovsky effect was not looked at.
