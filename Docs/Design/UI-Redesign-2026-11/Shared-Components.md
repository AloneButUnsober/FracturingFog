# Shared components and patterns

Pieces that several areas use. Build each once, in `UI.Avalonia/Controls/` (or
`Services/` where noted), and reuse. Back to the [pack README](README.md).

| Component | What it is | Used by |
|---|---|---|
| **Picker flyout** | Button + Flyout hosting a PickerPanel: search, category groups, favourites, recents, ‹ › steppers and wheel stepping over the filtered list. One DynamicData pipeline (filter → sort → group). | Type / Region / Theme pickers (#2056–#2058), Quick Switch index (#2059), Library browsers (#2071) |
| **PropertyRow** | Label · Slider · typeable NumericUpDown (wheel, arrow keys, FormatString) · ↺ reset; changed values highlighted. Built from a row descriptor (label, range, default, tooltip, section, advanced). Start from the existing LabeledSlider / LabeledNumericField. | Inspectors (#2060, #2061), Params templates (#2072–#2076), Theme Editor (#2068), Animation Editor (#2080) |
| **Inspector shell** | Section rail (TabStripPlacement=Left) with on/off switch and changed dot per section, settings search, Basic / Advanced (removed in #2115: every row shows). | Lighting & FX, Relief 3D, Theme Editor |
| **Compact header** | One line `‹ [Section · n / N ▾] ›` + section switch + ⌕ + ⋯ (presets, reset). Rows one line: 104 px label · slider · 60 px value. | Every compact panel (#2066) |
| **Direction dial** | Small control for azimuth / elevation (pointer drag), bound to existing θ / φ; LightCompassControl is the starting point. | Lighting & FX, Relief 3D, Theme Editor lights |
| **Colour flyout** | Avalonia.Controls.ColorPicker in a flyout, desktop eyedropper kept. Replaces hex TextBoxes. | Theme Editor, Lighting & FX, Math Plane colours |
| **Docked render host** | The existing IGpuSurface render shown inside an editor, or floating as today. | Theme Editor, User Bulb 3D, Math Studio (#2067) |
| **Complex-c picker** | Cached Mandelbrot thumbnail with a draggable marker, two-way bound to Re / Im. | Params (#2073), Animation Editor (#2080), Math Plane complex map (#2087) |
| **Output profile** | One saved object for record / format / encode / TAA / dither / iteration cap. | Slideshow, Video Zoom, Scene export, Quick Record (#2081) |
| **AudioBindingEditor** | Editor for AudioModulationBinding with a response-curve thumbnail. | Fractured Waves (#2084), Params ▸ Audio, Scene audio lanes (#2078) |
| **Help.Topic** | Attached property (string key) that F1, Shift+F1, right-click "Help on …", tooltips and the help drawer use. | Every form (#2093) |

## Layout by width

- Docked studio ≥ ~1500 px, floating ~900–1500 px, compact < ~560 px (editors).
- The form switches by its own width; nothing to configure per workspace.
- Workspaces save each panel's section and scroll position.
