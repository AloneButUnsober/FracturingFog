# Avalonia's Fluent2 theme under the Redesign tokens (U-S2, #2434)

Issue: #2434 (Phase 4 spike), epic #2432. Decides batch 4U-G, line 5 of the [Phase 4U plan](UI-Phase-4U-Avalonia-12.2-Plan.md).
Sources: [Resources-Bibliography.md](../Resources-Bibliography.md#fluent2-theme) (the Fluent2 theme) and the [contrast rule](../Resources-Bibliography.md#wcag-contrast-ratio).

**Question.** Does FF gain anything by moving from Avalonia's Fluent theme to Fluent2, without losing the Redesign look?

**Answer: decline.** FF stays on the Fluent theme. Fluent2 works: no window fails to open and no text is newly cut with an ellipsis. But FF already draws its own look, so Fluent2 would
remove none of FF's styles and would ask for about 30 more overrides, plus corrected row heights in the lists and the side menu. It turns error messages pink,
and it makes the selected row of a list hard to see. Its one clear gain, readable hint text, costs one colour in the theme FF has (#2449).

This does not touch the move to Avalonia 12.2.2 (U1, #2435). The Fluent theme is still part of 12.2.2 and gave no failures there either.

## 1. How it was compared

A throw-away branch on Avalonia 12.2.2, not merged. A small program drew every form off screen, once with each theme, with FF's tokens and styles unchanged: 64 views (all Control Center
pages, 18 parameter forms, the editors, the server forms, Palette Builder) and a sheet of single controls with and without the Redesign class. 2,263 controls were matched one to one.

Not covered: hover and pressed states, the main window and the other real windows of the app, completion and search in the code editors, a light theme (FF has none), and the app
running on a screen. A decline does not need them. An "adopt" would have.

In all pictures the Fluent theme (today) is on the left and Fluent2 on the right.

![Single controls in both themes](Fluent2/controls.png)

## 2. What changes size or shape

| control | difference | matters? |
|---|---|---|
| NumericUpDown | same height (32); the two buttons are 2 px wider each, so the number gets about 6 px less | yes: 43 of the 142 number boxes seen are 110 px wide or less. At 110 px "1234.5" shows even less than today |
| ComboBox | same size; other template parts; the choice in the open list is marked by a bar and a pale fill | the mark is weaker, see §3 |
| SplitView | same size; other template parts | no difference seen |
| ListBoxItem | at least 40 high (34 in most of FF's lists), 8 px side margin | yes: side menu below |
| ToggleSwitch | 61 instead of 55 high, and it asks for about 80 px more width | rows get taller |
| TreeViewItem | 32 instead of 24 high | help contents and library show a quarter fewer rows |
| TabItem | 39 instead of 48 high, 14 instead of 24 point text, a short bar | better than today where FF has not styled the tabs |
| Menu | 40 instead of 32 high | small |
| ProgressBar, ScrollBar | thinner (3 instead of 4; 12 instead of 16) | no |
| Button, TextBox, CheckBox, RadioButton, Slider, Expander, ColorPicker, SplitButton | same height | no |

The Control Center shows the cost best. The rows of the side menu grow by 4 to 6 px each, the last entry no longer fits, a scroll bar appears, and the fractal's name
runs into "This fractal":

![Control Center in both themes](Fluent2/control-center.png)

## 3. Colours

Contrast is the WCAG ratio, measured in the pictures. 4.5 is the usual limit for text.

| | Fluent | Fluent2 |
|---|---|---|
| hint text in an empty box | **2.5** | 8.9 |
| text on an accent button | 4.5 | 9.9 |
| text on a plain button | 9.6 | 15.5 |
| error text | 15.3, yellow | 8.9, **pink** `#FF99A4` |
| selected list row against its neighbours | 2.0, blue fill | **1.2**, grey fill and a 3 px bar |
| disabled button, Redesign class | 1.6 | 1.4 |

- **Errors turn pink.** This breaks FF's rule that warnings and errors are yellow. The theme uses several keys for it, colours as well as brushes.
- **Focus marks** are as clear as today: a white frame in both. A focused ComboBox loses its blue fill and gets the small bar.
- Nothing relies on red against green.

![Focus marks and an open list: Fluent, Fluent2, Fluent2 with overrides](Fluent2/focus.png)

The third column is Fluent2 with the overrides of §4.

## 4. What it would cost and save

- **Overrides today:** 43 theme keys in `Themes/Redesign.axaml`. 42 of them exist in Fluent2 under the same name. `TabItemHeaderSelectedPipeFill` does not (now `TabItemHeaderPillFill`).
- **More overrides needed:** about 30. Errors 5, FF's accent on tabs, lists, buttons and toggles 11, radio buttons 8, selected rows 3, plain tab text 1, row heights 2. With 22 of these
  set (all but the radio buttons), the controls look like the picture below. The side menu's rows were still too tall and list selection still grey: those need new styles, not colours.
- **Styles that could go:** none. The 18 styles in `ControlThemes.axaml` and those in `RedesignStyles.axaml` set FF's own colours, sizes and shapes. None of them repairs the Fluent theme.
  All template parts they name still exist in Fluent2.

![Fluent today, and Fluent2 with overrides](Fluent2/controls-with-overrides.png)

## 5. Code editor, colour picker, Palette Builder

- **AvaloniaEdit 12.0.0** has no Fluent2 styles. Its Fluent styles work under Fluent2 and look the same (User Equation, ColorGen).
- **The colour picker** needs its own Fluent2 file, `avares://Avalonia.Controls.ColorPicker/Themes/Fluent2.axaml`. With the Fluent file FF uses now, every form with a picker fails to open:
  `Static resource 'SystemControlBackgroundBaseLowBrush' not found`. The tab bar's mark follows the picked colour, not FF's accent.
- **Palette Builder** works. It has no Redesign tokens yet, so it changes the most: number and choice boxes lose their frames, and all tab names are equally bright.

![Palette Builder in both themes](Fluent2/palette-builder.png)

## 6. What follows

- **No follow-up issue for the theme.** Line 5 of batch 4U-G is closed.
- **#2449** (new, low): hint text at 4.5 to 1 or better, in the theme FF has.
- **For U1 (#2435)**, found while raising the version:
  - `Hosting/FracturingFog.Hosting.csproj` pins `Tmds.DBus.Protocol` 0.92.0. Avalonia 12.2.2 needs 0.94.1, and the build stops with NU1605 until the pin is raised.
  - That version renames two classes used by `Hosting/PortalColorSampleBridge.cs`: `Connection` is now `DBusConnection`, `Address` is `DBusAddress`. The Linux colour picker has to be tried again after it.
  - With these two changes the UI, Hosting and Palette Builder library build on 12.2.2, with warnings only for `TextBox.Watermark` (now `PlaceholderText`). The app itself was not built.

**When to look again:** if Avalonia drops the Fluent theme, or if FF gives up its own look for a system look.
