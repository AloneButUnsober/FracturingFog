# 15 · Character UI: ff admin (#72), batch progress and builder, ASCII mode HUD

Boards 56–61 on the canvas (`images/56-CuiMap.png` … `images/61-CuiAscii.png`).
Covers issue #72 *CLI, Client/Server, CUI: Full CLI admin program* plus three more
terminal surfaces. All numbers in the mockups are placeholders (`[n]`, `[value]`).

## Surfaces

| # | Surface | Entry | Boards |
|---|---|---|---|
| 1 | **ff admin** full-screen TUI | `FracturingFogCLD admin` | 57, 58 |
| 2 | **ff admin one-shot commands** | `FracturingFogCLD admin <verb> [--json]` | 59 |
| 3 | **Headless render progress** | `--batch …` on a terminal | 59 |
| 3b | **Interactive batch builder** | `--batch -i` | 60 |
| 4 | **ASCII render mode HUD + FX panel** | `--asciiart` / `--asciianim`, GUI ASCII Terminal (#226) | 61 |

## #72 requirements → screens

| #72 asks for | Where |
|---|---|
| Full colour text | Every screen; 16-colour roles, 256 / true colour for meters and tile map; mono and ASCII fallbacks |
| Formatted output | Tables, meters, sparklines in the TUI; `--json` / plain tables for one-shot verbs |
| Server stats | Overview, Jobs, Cluster |
| Hardware info | Hardware tab (same provider as the GUI's hardware info) |
| Resource usage | Overview meters (CPU / RAM / GPU / VRAM), Processes, worker CPU in Cluster |
| Configuration capability | Config tab: server + master settings, diff before Apply (F4) |
| Process management | Processes tab: server start / restart / stop / kill, worker quiesce / resume / kill (confirm y/N) |

## ff admin TUI (boards 57–58)

- Tabs 1–7: Overview, Hardware, Cluster, Jobs, Config, Processes, Log. Number keys jump.
- Header: connection, TLS state, server version, uptime. Footer: F-key bar.
- Works at 80 × 24; at 120 × 36+ the Overview shows server, resources, throughput,
  cluster and jobs together.
- Cluster tab: worker table plus the job tile map (colour = worker, `·` = pending, legend
  always shown so colour is never the only cue).
- Data: `Client/FFAdminConnection` (GetClusterStatus, ListJobs, GetJobTileMap,
  Get/SetClusterConfig, SetWorkerQuiesced, KillWorker) and local OS process data.
  Remote workers show only what the cluster status reports.
- Config writes go through the same paths as the GUI; the TUI writes no new files.
- `--read-only` hides all mutating actions.

## One-shot verbs (board 59)

`admin status | workers | jobs [--all] | job ID [tiles] | worker ID quiesce|resume|kill |
config get [key] | config set key=value | hw | log [-f]`

- Same connection options as the TUI (`--host`, saved connection name, vault prompt).
- `--json` prints the DTOs; tables never wrap (columns shrink, text truncates with …).
- Destructive verbs confirm; `--yes` for scripts.
- Proposed exit codes: 0 ok · 1 error · 2 usage · 3 not connected · 4 refused.

## Batch progress (board 59)

- TTY → live screen (frames, per-frame tiles, elapsed / ETA, route, encoder, frame-time
  sparkline, warnings). Non-TTY → one plain line per frame, greppable.
- New flag `--progress=auto|screen|lines|json|quiet` as a BatchFlagCatalog entry (Misc),
  so `--help`, the Command panel and the builder show it (batch-parity rule).
- New keys: p pause, q stop after the current frame. Ctrl+C keeps today's behaviour.

## Batch builder `--batch -i` (board 60)

- Same model as the Command panel (#2086): groups, rows, help, ranges and
  implies / requires / conflicts from `BatchFlagCatalog` / `CommandComposer`.
- Search across name, alias, help and choices; set flags marked ▌; Del removes.
- F5 runs in place and shows the progress screen, then returns with flags kept.
  F6 copy (Command panel quoting per shell), F7 save script, F8 recipes, F3 seed from
  the last live session. Remote on → submit to a saved server connection.
- At 80 × 24 groups collapse to a single list.

## ASCII render mode HUD (board 61)

- One top status line, two bottom lines (FX summary + key bar); `h` hides the HUD.
- F4 opens the FX panel: the same 28 effects and groups as the GUI ASCII FX window
  (Glyph, Colour, Spatial, Structural, Transitions), Space toggles, ←→ strength,
  0 all off, 1–9 presets. Presets are shared with the GUI.
- Colour modes ANSI-16 / 256 / true colour / mono; default ramp blue → cyan → yellow →
  orange (no red-vs-green meaning).
- Recording writes the existing .cast / .svg / .ans formats (#230).

## Rules for every character screen

- 80 × 24 minimum; re-layout on resize.
- Colour roles: blue ok · orange busy · grey idle · yellow attention · cyan info ·
  magenta accent. Every state also has a symbol and a word (● ok, ◐ busy, ○ idle, ▲ late).
- `NO_COLOR`, `--color=always|never|auto`, `--ascii` (box/blocks → `+-|#.`).
- F-key bar, letter mnemonics, arrows / Tab / Enter / Esc; mouse optional.
- Destructive actions confirm and show what changes.

## Implementation notes (.NET)

- Console code in a new console-only project (no Avalonia reference), reusing
  `Client/FFAdminConnection`, `ClientConnectionStore` and `AesVault`; dispatched from
  `Program.cs` beside `--server` / `--batch`.
- TTY detection via `Console.IsOutputRedirected`; enable VT processing on Windows.
- Library to evaluate in the first slice: Spectre.Console (tables, live progress,
  prompts) and/or Terminal.Gui (full-screen windows, focus, menus). Neither is a current
  FF dependency. Whichever is chosen needs a licence check, a `THIRD-PARTY-NOTICES.md`
  entry and a `Docs/Resources-Bibliography.md` entry in that slice's change.
- Help: add Help › Command line › Admin and Batch builder pages and per-screen F1 help.

## Suggested issues (file on request)

1. ff admin: console project, connection + one-shot verbs (`status`, `workers`, `jobs`,
   `hw`, `config get`) with `--json` / `--no-color` (#72 slice 1).
2. ff admin TUI: Overview, Hardware, Cluster (tile map), Jobs, Log tabs (#72 slice 2).
3. ff admin: Config edit with diff + Processes (lifecycle, quiesce / resume / kill) (#72 slice 3).
4. `--batch` terminal progress screen + `--progress` flag (catalog entry, Command panel).
5. `--batch -i` interactive builder on BatchFlagCatalog / CommandComposer.
6. ASCII render mode HUD + terminal FX panel sharing presets with the GUI panel (#226).

## Open questions

- Name: `admin` verb on FracturingFogCLD, or a separate `ffadmin` executable?
- Should the TUI also manage a *local* server it didn't start (attach by port), or only
  ones reached through saved connections?
- Which hardware fields does the existing provider report on Linux workers?
- Default for `--progress` under CI (lines vs quiet)?

## Sources

No outside formula or algorithm. Spectre.Console and Terminal.Gui are named only as
options to evaluate; if one is adopted, it is credited in that slice's change, per the
citation contract.
