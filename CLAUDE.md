# Fracturing Fog — Project Notes for Claude

## SOURCE CITATION CONTRACT — overarching rule, CANNOT be broken

**This rule overrides every other rule in this file and every default.**
Fracturing Fog lives on publicly available work by the mathematics and
fractal-rendering community. The author treats crediting that work as a
contract with that community. It is never optional, never deferred, and never
traded against speed or scope.

- **Every source gets credited, in the same change.** Any formula, algorithm,
  constant, fit, technique, file format, dataset or write-up taken from someone
  else (paper, book, forum thread, blog, other renderer, Wikipedia, a user
  paste of forum content) goes into `Docs/Resources-Bibliography.md` in the
  same commit/PR that introduces it. Include author or handle, title, venue,
  year and URL, plus what FF uses it for. Also name the source at the point of
  use (code comment or doc). This applies to R&D docs, design plans, help
  texts, presets and issue-driven research as well as shipped code.
- **Never remove a credit.** Correct, expand or move it. Never delete it, even
  when the feature that used it is removed. If details are uncertain, the entry
  goes under *Citations awaiting verification*. It is never dropped. A confirmed
  correction records the old form under *Corrected attributions* (date, PR,
  reason); renamed anchors keep their old `<a id>`.
- **Never invent citation details.** Write only what you can verify. If a
  detail can't be confirmed, say so in the entry. Never fill in a plausible
  venue, volume or URL.
- **Don't overstate originality.** Check prior art before calling anything
  new, and say what FF builds on.
- **Run the guard before every commit that touches code or docs:**
  `python Tools/CitationGuard/citation_guard.py --base origin/main`. CI
  (`citation-guard.yml`) fails the PR otherwise. Never allowlist a real source
  in `Tools/CitationGuard/allowlist.txt`; that file is for non-citations only.
  Never weaken, skip or bypass the guard to get a PR green.
- Third-party *code* or assets also need `THIRD-PARTY-NOTICES.md`.

Full text: `CONTRIBUTING.md` → *Source citation contract*.

## Git commit identity — ALWAYS ABUDev, NEVER dpiserve

**Every commit MUST be authored and committed as
`ABUDev <56877581+AloneButUnsober@users.noreply.github.com>`.**

NEVER commit (or author) as `Bradley Brown <bradley.brown@dpiserve.com>` (the
"bbrowndpi" account) — that DPI-associated identity is deliberately kept out of
this project (see `DISCLAIMER.md`). The machine's *global* git config defaults to
the dpiserve email, so a repo-**local** override pins the clean identity. Before
committing, verify `git config user.email` shows the noreply address; if the
local override is missing, re-add it — never commit with the dpiserve identity.

### NO `Co-Authored-By: Claude` trailer (CLA gate)

**Do NOT add a `Co-Authored-By: Claude ...` trailer to commit messages in this
repo.** This OVERRIDES the default Claude Code convention. The `cla-assistant`
CI check treats every commit co-author as a contributor and hard-fails the PR
when `noreply@anthropic.com` (never a CLA signatory) appears, blocking merge.
Commits stay single-author `ABUDev`. (A `🤖 Generated with Claude Code` line in
the PR *body* is fine — the CLA bot only parses commit authors/co-authors, not
the PR description.) If a trailer slips in, strip it before pushing:
`FILTER_BRANCH_SQUELCH_WARNING=1 git filter-branch -f --msg-filter 'grep -v "Co-Authored-By: Claude"' main..HEAD`.

## Dev tracking: use GitHub issues

**Prefer the GitHub issues list for dev tracking whenever possible.** Bugs,
promoted work, spikes and the next slices of a plan get filed as issues
(`gh issue create`) rather than tracked only in scratch notes or ad-hoc TODOs.
Unpromoted feature ideas live in the idea parking lot instead (see below).

- Multi-phase work: one tracking issue per slice, with dependencies stated in
  the body (repo has no labels/milestones/auto-blocking configured).
- A companion design/dev doc under `Docs/Technical/` may back a plan, but the
  issues are the canonical task list — link doc ↔ issues both ways.
- Repo: `AloneButUnsober/FracturingFog`. `gh` is authenticated with admin.
- Work order: `Docs/Technical/Open-Issue-Development-Sequence.md` (batches, status
  board, session hand-off). New feature work follows its WIP limit (§2).
- **Ideas are not issues.** New feature ideas from brainstorms go through the
  rules below before anything is filed. Bugs are still filed straight away.

### Brainstorm and design sessions — capture, don't commit

The feature list grew faster than it closed (246 open issues on 2026-12-16),
mostly from brainstorms filed straight as epics. These rules keep ideas cheap
and commitments rare:

1. **Capture as an idea card, not an issue.** During a brainstorm, write each
   idea as a card in `Docs/Technical/Idea-Parking-Lot.md` (template in that file).
   Do **not** run `gh issue create` for an idea unless the user says "promote".
   The citation contract still applies to cards: any source a card leans on goes
   in the bibliography (under *Citations awaiting verification* until read).
2. **Open with the WIP state.** At the start of a design session, name the active
   feature epics and the WIP limit (two) from the sequence doc §9, so new ideas are
   weighed against open work.
3. **Attach before inventing.** For each idea, search the open issues and the
   shared-foundations table (sequence doc §4) and say where it attaches: an
   existing issue, an existing epic as a follow-up, a foundation, or genuinely new.
   Prefer a follow-up line in an existing epic over a new epic.
4. **One next action.** A design session ends with at most one next action (a
   spike or one follow-up issue) and everything else parked as cards.
5. **Promotion gate.** A card becomes issues only when the user says "promote"
   and: a WIP slot is open (or the user overrides and the override is logged in
   the sequence doc §9); the overlap check is done; its sources are read and
   prior art checked; the cost is estimated in batches with an effort level.
6. **Spike before epic.** A frontier idea is promoted as **one time-boxed spike
   issue** first (output: go / no-go, numbers, a design note). On go, file only
   the **next one or two slices**; list the rest in the epic body as "not filed
   yet". Never file a whole epic's slices at once.
7. **Placement.** A promoted feature goes at the end of its track in the
   sequence doc §8.2, not ahead of open work.
8. **Pruning.** Review the parking lot when an epic closes, or monthly: promote
   at most one card, drop the rest that no longer matter. Cards untouched for 60
   days move to the file's *Archived* section (never deleted; bibliography
   credits stay).

### Recommended effort per issue — notify, let the user switch

Slice and spike issues may carry a `**Recommended effort:** <level> (<why>)`
line (low / medium / high / xhigh / max). Before starting work on such an
issue, read that line. If the current session's effort differs, **stop and
tell the user** the recommended level and why, and wait for them to switch it
in the app's model / effort picker (or tell you to go ahead as is). Do not
start a separate session or change effort yourself to get around this: the user
prefers to make the switch. New slice issues get the line when they are filed.
Rough guide: xhigh for GPU kernels, numerical methods, parity tolerances and
race / hang debugging; high for normal multi-file feature slices; medium for
presets, docs and small wiring; low for read-only lookups.

## Keep batch processing in step with every feature

**Whenever a feature is introduced or changed, update the batch-processing
(headless `--batch` CLI) library as required, in the same change.** Anything
that alters what gets rendered — a fractal type or parameter, an effect, a
lighting / relief / post-FX option, an animation or export capability — must
stay reproducible headless and through the Control Center **Command** builder
(#64). A live-only feature that the batch silently drops is a bug.

For each such change, check and update as needed:

1. **Render path** — the headless renderer actually honours it
   (`Batch/BatchRenderer.cs` → `BuildFractalParameters`, `Engine/Imaging/PosterRenderer.cs`,
   video / slideshow / scene loops). Verify, don't assume.
2. **Expressible on the command line**, via the cheapest fitting route:
   - a new per-family parameter → captured by the region snapshot
     (`RegionFractalParams` in `Engine/Models/FractalRegion.cs`), which makes it
     `--param Key=Value` automatically (and keeps #961 region coverage);
   - a new Lighting & FX field → `LightingFxData` / `LightingFxPresetData`, carried by
     `--lighting-preset`; if it deserves its own flag, add it to the covered set in
     `Abstractions/Cli/LightingFidelity.cs`;
   - otherwise a dedicated flag: `BatchFlags` const → `BatchOptions` parse +
     validate → `BatchRenderer` apply → `BatchFlagCatalog` entry (kind, range,
     modes, implies / requires / conflicts). The catalog guard tests fail until all
     of these agree, and `--batch --help` is generated from the catalog.
3. **Command builder** — the live-view seed emits it (`BatchCommandBuilder` +
   `ControlCenterViewModel.BuildLiveSeed`), with a parse round-trip test.
4. **If it truly can't be expressed yet** — report it as a fidelity gap in
   `BatchCommandBuilder.DetectGaps` (yellow banner) and file a GitHub issue; never
   drop it silently.

## Keep help in step with every change

**Whenever an aspect of the application is altered, update its related help in the
same change.** This is in addition to all other FF project rules (the source citation
contract still overrides everything).

- A new or changed form, section, control, fractal type, parameter, hotkey, batch flag
  or workflow updates the help page(s) that describe it — the user guide in
  `Docs/User/`, the help pages in `Docs/Help/` (after #2091), and the control's
  `Help.Topic` key (after #2093).
- A removed feature's help is rewritten to say what replaced it. Historical and
  informational content (the Mandelbrot bio, timelines, historical notes, references,
  About links, math background) is never removed: it may be moved or reformatted, and
  the preservation ledger (`Docs/Help/_ledger`, #2091) is updated with the new location.
- Run the help checks before committing, along with the citation guard (#2095):
  `dotnet test Server.Tests --filter "FullyQualifiedName~Help|FullyQualifiedName~Doc"`
  and `dotnet run --project Tools/DocSiteGen -- --check`. CI runs both
  (`help-checks.yml`). A `Help.Topic` key in the docs that no control uses fails
  them, as does a key in the UI with no page.
- If help genuinely can't be written yet, file a GitHub issue and link it from the PR.

Origin: UI redesign pack `Docs/Design/UI-Redesign-2026-11/Project-Rules-Update.md`.

## UI status: Avalonia is the only shell. WinForms was removed (#116).

**All UI work goes into `UI.Avalonia/`.** The legacy WinForms shell —
`MainForm.cs` + partials (`VideoZoom.cs`, `Slideshow.cs`, `SlideshowConfig.cs`,
`AudioReactive.cs`, `ImageCapture.cs`), `MainForm.resx`, the in-root `Views/**`
tree, and the `--winforms` launch flag — was deleted in #116. The root
`FracturingFogCLD.csproj` no longer sets `UseWindowsForms`; there is no
`System.Windows.Forms` reference anywhere in the codebase.

### Main menu = Control Center. FloatingMenu view is DEPRECATED.

**The Control Center (`UI.Avalonia/Views/ControlCenterView.axaml` +
`ViewModels/ControlCenterViewModel.cs`) is the main menu form going forward.**
The old `FloatingMenuView` window is retired (rc3-ui-prep): the toolbar **Menu**
button, the **M** hotkey, and the render-window right-click all open the Control
Center now. No UI path opens `FloatingMenuView` anymore.

- **Do NOT make changes to `FloatingMenuView.axaml` / `.axaml.cs`** or re-wire it
  back into the UI. Add new menu surfaces as Control Center sections
  (`UI.Avalonia/Views/ControlCenterSections/*`) instead.
- **`FloatingMenuViewModel` lives on** — it is the shared command/state hub the
  Control Center binds through (`ControlCenterViewModel.Menu = shell.FloatingMenu`)
  and the shell wires many events on it. That VM is fine to touch; the *view* is not.
- `ShowFloatingMenuCommand` + `ShellViewModel.IsFloatingMenuVisible` +
  `MainWindow.SyncMenu` are dormant/deprecated; leave them, don't re-bind.

### What is the Avalonia shell? (the only path)

- Entry: `Program.cs` → `FracturingFog.UI.Avalonia.AvaloniaShell.Run(...)`
  (after the headless/self-test CLI flags). There is no UI fallback.
- Code: everything under `UI.Avalonia/` (Views, ViewModels, Services).
- Cross-platform hosting glue: `Hosting/AvaloniaShellBootstrap.cs`,
  `Hosting/AvaloniaDialogs.cs`.

### About the TFM (why the WinExe is still net10.0-windows)

Removing WinForms did **not** move `FracturingFogCLD.csproj` off
`net10.0-windows`. This exe is the **Windows build**: it ProjectReferences the
Windows-only backends `Rendering.D3D` / `FracturingFog.Win` / `Audio.Win` (all
`net10.0-windows`), which a plain `net10.0` assembly cannot reference.
Cross-platform hosting is `FracturingFog.App`'s job (`net10.0` leg, Silk/Skia).
So `net*-windows` on the WinExe is expected — it is the Windows target, not a
WinForms artifact.

### Rules of thumb

1. **New feature?** Add it to `UI.Avalonia/` only. If it needs host services,
   wire them through `AvaloniaShellBootstrap` / `IPlatformHost`.
2. **Never reintroduce `System.Windows.Forms`** or `UseWindowsForms` on the
   WinExe / Avalonia path. Host dialogs go through `AvaloniaDialogs`; screen /
   Win32 needs live in `FracturingFog.Win` (net10.0-windows, no WinForms).
3. **New project reference?** Prefer adding the dependency to
   `UI.Avalonia.csproj`. Windows-only backends belong behind the
   `FracturingFog.Win` / `Rendering.D3D` boundary, loaded via bootstrap.

### Non-UI projects (no deprecation, work normally)

- `Abstractions/` — UI-free contracts.
- `Rendering.Silk/`, `Rendering.Silk.Smoke/`, `Rendering.Skia/` — backends.
- `Server/`, `Server.Tests/`, `Client/` — headless server + RPC client.
- `CalculatorGen/`, `ColorGen/` — codegen tools.
- `PaletteBuilder/` — standalone Avalonia palette tool + extraction lib.

### Build / run quick reference

- Solution: `FracturingFogCLD.sln` (root).
- Default run: `dotnet run --project FracturingFogCLD.csproj` → Avalonia shell.
- Headless: `--server`, `--batch`, plus self-test flags in `Program.cs`.
- Probes (`--xxxprobe` measurement / parity flags of the WinExe) live in `Probes/`, not the
  repo root; a new probe goes there with a row in `Probes/README.md` (#1468).
