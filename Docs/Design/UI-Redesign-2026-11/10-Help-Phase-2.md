# Help uplift (phase 2)

Phase 2 of the Fracturing Fog UI redesign. Boards 35, 36, 37, 38 on the design canvas (claude.ai/artifact/M1nEmcFSHxv8Eh4Etwv6W4). Back to the [pack README](README.md).

## Issues (the canonical task list)

| Issue | Scope |
|---|---|
| [#2089](https://github.com/AloneButUnsober/FracturingFog/issues/2089) | Help uplift epic |
| [#2090](https://github.com/AloneButUnsober/FracturingFog/issues/2090) | H1 — fix the help viewer |
| [#2091](https://github.com/AloneButUnsober/FracturingFog/issues/2091) | H2 — one Markdown source + preservation ledger |
| [#2092](https://github.com/AloneButUnsober/FracturingFog/issues/2092) | H3 — Help Centre window |
| [#2093](https://github.com/AloneButUnsober/FracturingFog/issues/2093) | H4 — contextual help (F1, Shift+F1, right-click, drawer, panel) |
| [#2094](https://github.com/AloneButUnsober/FracturingFog/issues/2094) | H5 — fill content gaps |
| [#2095](https://github.com/AloneButUnsober/FracturingFog/issues/2095) | H6 — HTML parity + CI checks |

The issue bodies are the detailed specification. Snapshot them into `issues/` with `export-issues.ps1` before starting (see README).

## Key decisions

- **Hard rule: every historical and informational reference in today's help remains** (bio, Historical Timeline, Historical Notes, References, About + links, all math pages and sections, equation grammar, guides, Technical docs, Bibliography, release notes, shortcuts). Reorganise and reformat freely; never remove. A preservation ledger + test enforces it.
- One Markdown source (Docs/Help/ + existing Docs/) feeds the in-app Help Centre, the contextual drawer / panel and the DocSiteGen HTML site.
- F1 becomes contextual (control → section → form → fractal type → Help home). Shift+F1 is "What's this?". Right-click adds "Help on …". Every form gets a "?" button.
- H1 (viewer fixes) has no dependencies and can ship first.

## Boards

### 35 · Audit — Help today

![35 · Audit — Help today](images/35-HelpAudit.png)

Source: `source/HelpAudit.dc.html`

### 36 · Help Centre — one window, search, library, history

![36 · Help Centre — one window, search, library, history](images/36-HelpCentre.png)

Source: `source/HelpCentre.dc.html`

### 37 · Contextual help — F1, Shift+F1, right-click, drawer, panel

![37 · Contextual help — F1, Shift+F1, right-click, drawer, panel](images/37-ContextHelp.png)

Source: `source/ContextHelp.dc.html`

### 38 · Help content model — one source, ledger, phases

![38 · Help content model — one source, ledger, phases](images/38-HelpModel.png)

Source: `source/HelpModel.dc.html`

## Avalonia implementation notes (from the canvas)

### Avalonia notes — Help (phase 2)

- Context: an attached property Help.Topic (string key) on any Control. F1 (KeyUp, like today's handler) walks from the focused / pointer-over control up the visual tree to the first Help.Topic, then falls back to the form, the active fractal type, and Help home.
- Shift+F1 "What's this?": an adorner layer outlines every control that has a topic; the next click opens its page instead of acting.
- Right-click: a shared ContextMenu fragment "Help on '<label>'" added by a behaviour, so existing menus (reset, animate, bind to audio) keep their items.
- Tooltips: a ToolTip template appends "F1 · More help" when Help.Topic is set.
- One viewer: HelpViewerView grows into HelpCentreView (nav TreeView, search, TOC rail, back / forward). FloatingHelpView and the per-form PanelHostWindow viewers become the same view, docked or floating. The drawer is that view in compact mode.
- Viewer fixes first (H1): load the whole doc and scroll to the anchor instead of slicing; apply the User/Technical fallback to any missing path; .cs links → GitHub URL; one slug function shared with DocSiteGen.
- Content: HelpTextBundle strings → Docs/Help/**/*.md with front-matter (id, title, aliases, contexts, related, types). The preservation ledger and a test prove every legacy section is still there. AvaloniaResource already embeds Docs/**/*.md.
- Search: a small in-memory inverted index built at startup from the embedded Markdown (titles, headings, aliases, context labels).
- HTML: DocSiteGen walks the same tree, so "Open in browser" maps page#anchor → Docs/site/…html#anchor.

## Rules that apply to every slice

- **Source citation contract** (CLAUDE.md, overriding): credit any outside formula, technique or source in `Docs/Resources-Bibliography.md` in the same change; run `python Tools/CitationGuard/citation_guard.py --base origin/main` before every commit.
- **Batch parity** (CLAUDE.md): anything that changes what gets rendered stays reproducible through `--batch` and the Command builder, or is reported in `BatchCommandBuilder.DetectGaps` with an issue.
- **Avalonia only**: new UI goes in `UI.Avalonia/`; do not edit `FloatingMenuView.axaml(.cs)`.
- **Update the related help in the same change** (new rule, see [Project-Rules-Update.md](Project-Rules-Update.md)).
- **Commits** as `ABUDev <56877581+AloneButUnsober@users.noreply.github.com>`, no `Co-Authored-By: Claude` trailer (CLA gate).
- **Colour**: the user is red/green colour-blind — warnings and highlights use yellow, never red.
