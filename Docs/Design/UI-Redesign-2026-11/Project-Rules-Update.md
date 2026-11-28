# Project rules update — keep help in step with every change

**Action for the coding session:** add the rule below to the FF project rules
(`CLAUDE.md`, and the matching section of `CONTRIBUTING.md`) before starting work on
this pack. It is **in addition to all other FF project rules** — the source citation
contract (which still overrides everything), batch parity, Avalonia-only UI, the ABUDev
commit identity and the no-`Co-Authored-By` rule all stay exactly as they are.

Back to the [pack README](README.md).

## Proposed text for CLAUDE.md

```markdown
## Keep help in step with every change

**Whenever an aspect of the application is altered, update its related help in the
same change.** This is in addition to all other FF project rules.

- A new or changed form, section, control, fractal type, parameter, hotkey, batch flag
  or workflow updates the help page(s) that describe it — the user guide in
  `Docs/User/`, the help pages in `Docs/Help/` (after #2091), and the control's
  `Help.Topic` key (after #2093).
- A removed feature's help is rewritten to say what replaced it. Historical and
  informational content (the Mandelbrot bio, timelines, historical notes, references,
  About links, math background) is never removed: it may be moved or reformatted, and
  the preservation ledger (`Docs/Help/_ledger`, #2091) is updated with the new location.
- Run the help checks before committing (links, contexts, preservation; #2095) along
  with the citation guard.
- If help genuinely can't be written yet, file a GitHub issue and link it from the PR.
```

## Why

The audit (board 35) found the same topics written twice and drifting apart, forms with
no help, and links that no longer resolve. The rule plus the CI checks in #2095 stop
that from coming back.
