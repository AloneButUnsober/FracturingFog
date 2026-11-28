# Toolbar and long-list pickers

Phase 1 of the Fracturing Fog UI redesign. Boards 1, 2, 3, 4 on the design canvas (claude.ai/artifact/M1nEmcFSHxv8Eh4Etwv6W4). Back to the [pack README](README.md).

## Issues (the canonical task list)

| Issue | Scope |
|---|---|
| [#2056](https://github.com/AloneButUnsober/FracturingFog/issues/2056) | Toolbar refresh + shared picker flyout |
| [#2057](https://github.com/AloneButUnsober/FracturingFog/issues/2057) | Categorised, searchable Fractal Type picker + FractalTypeCatalog |
| [#2058](https://github.com/AloneButUnsober/FracturingFog/issues/2058) | Color Theme gallery picker |
| [#2059](https://github.com/AloneButUnsober/FracturingFog/issues/2059) | Quick Switch palette (Ctrl+K) |

The issue bodies are the detailed specification. Snapshot them into `issues/` with `export-issues.ps1` before starting (see README).

## Key decisions

- Type, Region and Theme stop being ComboBoxes. Each is a button that opens a picker flyout with search, categories, favourites and recents.
- Fractal types are grouped by category in a typed catalog (FractalTypeCatalog), including the physics families, instead of "— Kind —" string rows.
- Themes show as a gallery: 38 themes folded into 16 families, with kind variants (Gradient, Cycling, Phong 3D, PBR) as chips on each family.
- ‹ › steppers and the mouse wheel step through the filtered list. Ctrl+K opens Quick Switch across types, themes, regions and commands.
- Colour use: the user is red/green colour-blind, so warnings and highlights are yellow (#FFCC00 / accent #C8C864), never red.

## Boards

### 1 · Toolbar — today vs proposed

![1 · Toolbar — today vs proposed](images/01-Main.png)

Source: `source/Main.dc.html`

### 2 · Fractal Type picker (flyout)

![2 · Fractal Type picker (flyout)](images/02-TypePicker.png)

Source: `source/TypePicker.dc.html`

### 3 · Color Theme picker (gallery)

![3 · Color Theme picker (gallery)](images/03-ThemePicker.png)

Source: `source/ThemePicker.dc.html`

### 4 · Quick Switch (Ctrl+K)

![4 · Quick Switch (Ctrl+K)](images/04-QuickSwitch.png)

Source: `source/QuickSwitch.dc.html`

## Avalonia implementation notes (from the canvas)

### Avalonia building blocks (toolbar)

- Picker = Button + Flyout (Placement=BottomEdgeAlignedLeft) hosting a custom PickerPanel UserControl — replaces ComboBox for Type / Region / Theme.
- ‹ › steppers + mouse-wheel over a picker step through the *filtered* list (KeyBinding: [ and ] for theme, Shift+[ ] for type).
- Mode buttons → a segmented group of RadioButtons (Render / Terminal / Split) styled as a pill.
- ASCII toggles move to a contextual sub-bar (IsVisible=IsAsciiVisible) instead of widening the main row.
- Overflow: a small custom Panel that measures children and pushes the lowest-priority clusters into a '…' MenuFlyout when the window is narrow.
- Rich ToolTip.Tip templates (thumbnail + description) with ToolTip.ShowDelay ≈ 400 ms.

### Avalonia building blocks (lists)

- DynamicData (already shipped with ReactiveUI): SourceCache<Entry> → .Filter(searchObservable) → .Sort() → .Group(category) → ReadOnlyObservableCollection. One pipeline drives every picker.
- ItemsRepeater/ListBox with VirtualizingStackPanel so 70+ types or 100s of themes/regions stay smooth.
- Typed entries (IsHeader / Category records) instead of '— Kind —' string rows; headers rendered by DataTemplate per type.
- WrapPanel gallery for themes; swatch = LinearGradientBrush built from ColorThemeDef stops (or a 256×1 WriteableBitmap LUT for code themes).
- Favorites + Recents persisted with the existing AtomicFile / AppDataPaths store pattern.

## Rules that apply to every slice

- **Source citation contract** (CLAUDE.md, overriding): credit any outside formula, technique or source in `Docs/Resources-Bibliography.md` in the same change; run `python Tools/CitationGuard/citation_guard.py --base origin/main` before every commit.
- **Batch parity** (CLAUDE.md): anything that changes what gets rendered stays reproducible through `--batch` and the Command builder, or is reported in `BatchCommandBuilder.DetectGaps` with an issue.
- **Avalonia only**: new UI goes in `UI.Avalonia/`; do not edit `FloatingMenuView.axaml(.cs)`.
- **Update the related help in the same change** (new rule, see [Project-Rules-Update.md](Project-Rules-Update.md)).
- **Commits** as `ABUDev <56877581+AloneButUnsober@users.noreply.github.com>`, no `Co-Authored-By: Claude` trailer (CLA gate).
- **Colour**: the user is red/green colour-blind — warnings and highlights use yellow, never red.
