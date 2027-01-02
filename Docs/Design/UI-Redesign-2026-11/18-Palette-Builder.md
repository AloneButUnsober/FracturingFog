# 18 · Palette Builder — redesign (Phase 5 track T-PAL)

Boards 75–80 (`images/75-PBAudit.png` … `images/80-PBHosted.png`).

Palette Builder (`PaletteBuilder/`) is designed here on the assumptions below:

- **Avalonia 12.2.2 with Phase 4U done.** It uses these 4U foundations:
  - F-R: container queries and Num.Kind;
  - F-S: drawn window decorations;
  - F-U: TableView;
  - F-Q: the render surface or mirror, for the hosted Fractal section;
  - composition brushes.
- **Two modes, one window, as today:**
  - the standalone app (`PaletteBuilder.exe`);
  - FF's picker (`MainWindow` with `pickerMode`, the host's `IPaletteExtractionService`, Apply / Cancel). FF opens it from the editor's *From image* command (`FromImageRequested` → `AvaloniaDialogs.ShowImagePalettePickerAsync`).

Board images:

- `pb-source.jpg` is a synthetic sunset made for the mockups.
- The K-Means palette, WCAG ratios, CSS names and colour-vision strips on boards 76, 77 and 80 are **computed from it**. Colour vision uses the Machado et al. 2009 severity-1.0 matrices, already credited in the bibliography.
- Placeholders (`[n]`, `[value]`) stand for real data.
- The boards were drawn before this spec was checked against the code (2026-12-25). Where they differ, this text
  is right: see *Corrections to the boards*.

## Audit (board 75)

| Window | Today |
|---|---|
| MainWindow | 900 × 820 (min 640). 14 numeric fields, 6 combos, 10 checks, 6 sliders, 22 buttons, 20 menu items, **11 tabs**. Live controls only: the file also holds commented-out markup from the layout before the tabs |
| InspectorWindow (modal) | Names · WCAG contrast · Color blindness |
| PdfSettingsDialog (modal) | Page size, orientation, columns, 6 include toggles |
| UrlFetchDialog (modal) | HTTPS URL, Fetch, host / type / size, Load |
| StopEditorPanel (inline per result row) | Pos + R / G / B numeric fields per stop, lock, ↑ ↓ ✕, Normalize |
| HelpDialog | `Resources/UserManual.md` in a text view |
| RoiGridOverlay | Drag ROI, grid rows / cols, snap |

**Problems:**

1. **The 11 tabs mix four jobs.**
   - Extract: Settings, Preprocessing, Algorithmic Tuning.
   - Analyse: Advisor, Colorblind, Key Colors.
   - Create: Harmony.
   - Fractal: 3D Preview, Looks, Live Fractal, View Fit. In the standalone app Live Fractal and View Fit only show
     "No live fractal view available". 3D Preview and Looks work there, from the selected palette; only a look's
     *Apply to render* needs FF.
2. **Layout.** The whole window scrolls, the image column is a fixed 474 px, and at 640 px the options squeeze.
3. **Analysis is split.** It sits in tabs *and* in a modal Inspector, so colour vision appears twice.
4. **The WCAG matrix breaks FF's colour-blind rule.** It colours cells green / dark green / olive / red-brown by pass tier (`InspectorWindow` brushes `#286440`, `#28503C`, `#4B4B28`, `#503028`), a red-vs-green meaning. Board 77 shows the fix; it lands earlier, in Phase 4U's U31 (see *Track T-PAL — plan*).
5. **Stops.**
   - Four numeric fields per stop.
   - The lock is advisory only: re-extract clobbers it.
   - Stop edits are outside undo.
6. **The bottom bar is crowded.** PDF options appear only in a modal after Export.
7. **Nothing persists.** The theme toggle and the window size / layout aren't remembered.
8. **Help is behind.** `UserManual.md` predates Advisor, Colorblind, Key Colors, Harmony, 3D Preview, Looks, Live Fractal and View Fit (CLAUDE.md → *Keep help in step*).

**Nothing is removed**, including:

- the 12 methods and their options;
- the 12 export formats;
- picker mode;
- presets, recents, undo, paste hex, drag-drop, folder batch and URL fetch;
- the Advisor, CVD, harmony, cosine and Bézier tools;
- 3D Preview and Looks, **also in the standalone app**;
- Looks' Apply to render, Live Fractal and View Fit when hosted.

## Design

### Main window (board 76)

**Title bar** (drawn decorations, F-S):

- ☰ menu: File / Edit / Presets / Help.
- Open, From URL, Paste hex, ↶ ↷.
- Preset ▾ and the theme switch, which is now persisted.

**Three columns at ≥ 1280 px** (container queries):

- **Source:**
  - the image with the ROI and grid overlay;
  - grid / snap / rows / cols, and the ROI as numbers;
  - a batch strip ("1 of 3", same ROI for all);
  - an R · G · B · Y histogram;
  - filter chips with "edit ›".
- **Palettes:**
  - Extract (Ctrl+E), Compare all (Ctrl+Shift+E) and Auto;
  - one row per result: selection, method, count, time, ★ keep, ⧉ duplicate, Edit stops and ⋯, then the swatch strip and the gradient strip;
  - the selected palette's **stops table**: POS · HEX · R · G · B as Num.Kind fields, drag ⠿ to reorder, 🔒, ↑ ↓ ✕, Normalize, + Stop.
- **Inspector rail: Extract · Filters · Analyse · Create · Fractal.**
  - Extract shows method, colours, space, downsample, sort, dedup ΔE + metric, weight by size, and gamma.
  - Method-specific tuning (bandwidth, ε / MinPts, spatial weight) appears only for the chosen method.
  - Fractal is there in both modes with 3D preview and Looks. When hosted it adds Live fractal, View fit and Apply
    to render; the standalone app doesn't show empty places for them.

**Bottom bar:**

- Temp and Tint as slider + typeable value + ↺.
- Gradient space: sRGB · Lab · OkLab.
- Status ("K-Means: [n] ms → 8 swatches · ▲ 1 advisory").
- Format ▾ and Export….

### Analyse (board 77)

One section replaces the Advisor, Colorblind and Key Colors tabs **and** the modal Inspector:

- **Advisor:** yellow cards, as today.
- **Contrast matrix:** every cell shows a ratio, a symbol and a word. ✓✓ AAA ≥ 7 and ✓ AA ≥ 4.5 are blue, ◐ AA large ≥ 3 is grey, and ▲ fail < 3 is yellow.
- **Names:** a TableView of hex, RGB, HSL and nearest CSS name, with copy.
- **Colour vision:** strips for Original, Protanopia, Deuteranopia and Tritanopia.
- **Key colours:** dominant, accent and the lightness ramp.

Layout: two columns ≥ 1100 px; one card at a time below that.

### Create and refine (board 78)

One Create section holds harmony schemes, the cosine palette (`a + b·cos(2π(c·t + d))`, typeable per channel), the Bézier ramp (lightness-correct) and paste hex. Each adds to the Palettes list.

**New here, not in the app today** (each needs its own tests):

- **Cosine values per channel.** Today each of a, b and c is one slider shared by R, G and B, and the phase slider
  moves the fixed 0 / ⅓ / ⅔ offsets together.
- **Ctrl+Shift+V for Paste hex.** Today it is a menu item without a shortcut.

**Stops behaviour changes** (each needs its own tests):

- **Locks are honoured on re-extract.** A locked stop keeps its colour and position; the extractor fills the rest.
- **Stop edits join undo / redo.**

### Export, URL, presets, help (board 79)

- **Export window:**
  - a grouped format list from `ExporterRegistry` (Documents · Code · Design apps), with search;
  - the selected format's options inline, with PDF options from `PdfExportOptions`;
  - a page preview (cover + swatch page) and a file name;
  - remembers the last format and its options.
- **From URL** moves inline into the Source column.
- **Presets ▾ and Recent images** move to the title bar.
- **Help:** `UserManual.md` moves to `Docs/User/` (DocSiteGen) and is rewritten for every current section. F1 on each section opens its page **inside the app, as in FF** (user, 2026-12-25): the standalone app and the hosted picker show the pages in an in-app help viewer like FF's Help Centre / help drawer (search, history, F1 per section), not in a browser.

### Hosted in FF, and responsive widths (board 80)

- **Picker mode is the same view.** Below 900 px the container query switches to a segmented layout (Source · Palettes · Extract · Filters · Analyse · Create · Fractal), and Apply / Cancel close it as today. Every inspector section keeps a segment, as the picker has the Preprocessing and Harmony tabs today; the segments wrap onto a second row when they don't fit.
- **Fractal section:**
  - both modes: 3D preview (shaded gamut, fog, relief) and Looks (use a look as a palette, Save as look, delete a saved look);
  - hosted only: Live fractal (the palette and its three CVD versions on the current view), View fit (histogram, unused-range warning, Redistribute) and Looks' Apply to render.
- **Window:** a drawn-decoration tool window that snaps beside the Color Theme Editor and remembers its position and size.
- **Three widths:**
  - ≥ 1280 px: source | palettes | inspector;
  - ≥ 900 px: inspector under palettes;
  - below 900 px: segmented.

### Corrections to the boards

Found when this spec was checked against the code on 2026-12-25. The boards are not redrawn:

| Board | Shows | Right |
|---|---|---|
| 75 | 38 numeric, 33 combos, 13 checks, 8 sliders, 29 buttons | 14, 6, 10, 6 and 22: the board also counts commented-out markup, and combo items as combos |
| 75 | 11 extraction methods | 12 |
| 75 | 3D Preview and Looks empty in the standalone app | Only Live Fractal and View Fit are |
| 76, 80 | Fractal only when opened from FF | In both modes; only Live fractal, View fit and Apply to render need FF |
| 80 | Five segments below 900 px | Seven: Filters and Create are missing |

## Track T-PAL — plan

**Placement (decided by the user on 2026-12-25):** a **Phase 5 track, T-PAL**, in the balanced rotation (sequence doc
§8.2), after Phase 4U. It needs 4U's foundations: F-R, F-S, F-U, and F-Q for the hosted Fractal section. It runs
under the normal Phase 5 rules:

- one batch per turn;
- at most two epics in active development;
- issues filed when the track comes up: the epic and P1, P2 first.

**One exception, already in Phase 4U:** the WCAG contrast-matrix colours (problem 4) are fixed in **U31** of Phase 4U
(accessibility pass), not as a separate Intake bug (user, 2026-12-25). Done with #2516 on 2027-01-02. P4 then only moves the fixed matrix into the
Analyse section.

**Locks:** locked stops are kept on re-extract **by default** (user, 2026-12-25).

| Batch | ID | Issue | Effort | Notes |
|---|---|---|---|---|
| **T-PAL 1** Shell and Extract | P1 | Window shell: drawn-decoration title bar with ☰ menu; three-column layout with container queries (no outer ScrollViewer, no fixed 474 px); persisted theme and window size / layout | high | Board 76. Both modes |
| | P2 | Inspector rail; Extract and Filters sections with Num.Kind; method-specific tuning only for the chosen method; presets / recents in the title bar | medium | Board 76. What moves later (Analyse, Create, Fractal) stays reachable until P4, P5 and P7, in both modes |
| | P3 | Palettes list + stops table (Num.Kind, drag reorder); **locks kept on re-extract by default**; **stop edits in undo / redo** | high | Boards 76, 78. Behaviour changes: unit tests in the extraction service and VM |
| **T-PAL 2** Analyse, Create, Export | P4 | Analyse section: Advisor, contrast matrix (colours already fixed in 4U's U31), Names TableView, colour vision, key colours; retire the modal Inspector | medium | Board 77 |
| | P5 | Create section: harmony, cosine, Bézier, paste hex | medium | Board 78. New behaviour: cosine values per channel, Ctrl+Shift+V; unit tests |
| | P6 | Export window: grouped formats, inline options + PDF page preview, remembered last format; URL fetch inline | medium | Board 79 |
| **T-PAL 3** Hosted and help | P7 | Picker mode on the same view: segmented layout below 900 px with all seven sections; Fractal section (3D preview and Looks in both modes; Live fractal, View fit and Apply to render when hosted); drawn-decoration tool window that snaps beside the editor | high | Board 80. Check the `IPaletteViewParamService` re-tint path and Looks' Apply to render still work |
| | P8 | Help: `UserManual.md` → `Docs/User/` page(s) via DocSiteGen, rewritten for every section; shown **in-app** in a help viewer consistent with FF's (reuse the Help Centre / drawer components where the standalone app can reference them; otherwise the same layout); F1 per section; keyboard shortcuts table | medium | CLAUDE.md help rule; the preservation ledger if any content moves |

**Size:** 8 issues in 3 batches, about 3 full suites. Palette Builder code is mostly outside `FractalRenderHost`, so one suite per batch is enough (P7 touches host services; run its tests early).

**Batch parity:** Palette Builder adds nothing to `--batch`. Its output reaches FF as a colour theme through the editor, which already has its own parity. Looks' Apply to render writes lighting through the existing paths (check in P7).

**Related open issues:**

- **#1307** (T-INF, Linux packaging: ship Palette Builder). Do it after T-PAL, so the packaged app is the new one.
- **#872** (random colour theme generator, 3P) and **#523** (ColorGen warp, 4U-E tail) are FF-side; they don't block T-PAL.

### Filing

- When T-PAL comes up in the rotation, file the epic and P1, P2 only (CLAUDE.md → *Brainstorm and design sessions*);
  the rest stay "not filed yet" in the epic body.
- The contrast-colour fix is part of Phase 4U's U31 (#2516, done 2027-01-02).

### Decisions (user, 2026-12-25)

- T-PAL is a Phase 5 track.
- Locks are kept on re-extract by default.
- The WCAG colour fix lands in Phase 4U's U31.
- Help shows in-app, consistent with FF.
- 3D Preview and Looks stay in the standalone app.

## Sources

- Machado, Oliveira & Fernandes 2009 (CVD matrices): already in `Docs/Resources-Bibliography.md` (Colour theory).
- WCAG 2.x relative luminance and contrast ratio: [W3C WAI](../../Resources-Bibliography.md#wcag-contrast-ratio).
  The app already uses it in `Services/WcagContrast.cs`; the entry was added with this spec.
- Cosine palettes: [Inigo Quilez, *Palettes*](../../Resources-Bibliography.md#iq-cosine-palettes), the app's
  *Cosine (IQ rainbow)*. Also added with this spec.
- Bézier ramp with lightness correction: [chroma.js, Gregor Aisch](../../Resources-Bibliography.md#chroma-js-bezier),
  used in `ColorCore/ColorHarmony.cs`. Entry added with this spec.
- Nearest CSS names: [W3C CSS Color Module Level 4](../../Resources-Bibliography.md#css-named-colors), the table in
  `Services/ColorNamer.cs`. Entry added with this spec.
- Harmony schemes: the code names Adobe Color's rules; the entry is under *Citations awaiting verification*.
- No new formula or algorithm is introduced by this spec.
