# The picture drawn by Avalonia itself (U-S1, #2433)

Issue: #2433 (Phase 4 spike), epic #2432. Probe: `Probes/RenderSurface/` ([Probes/README.md](../../Probes/README.md)), a program of its own.
Sources: [Resources-Bibliography.md](../Resources-Bibliography.md#render-surface), *Render surface inside Avalonia*.
Machine: i5-13420H, GT 710, 3440x1440 **over remote desktop**, which shows about 32 frames a second. The RTX 5080 run at 200 Hz is in §8; the GT 710 run at the machine is still to come.

**Question.** Today the picture is a native window that covers everything Avalonia draws. Can Avalonia draw the picture itself, so that panels can lie
over it and other windows can show it, with the same pixels and no loss of speed?

**Answer: yes, but not the way the plan had it.** Uploading the finished frame on Avalonia's own render thread is better than the shared texture that
was planned: same pixels, less delay, no locks, no dependence on the UI thread, any graphics API. The native window has to stay as a second way, because
an old card cannot redraw a very large Avalonia window in time (§5). None of this needs the Avalonia 12.2 upgrade: the probe gives the same results on 12.0.5.

Two faults of today's path turned up on the way (§6).

## 1. Three routes

| route | how a frame gets to the screen |
|---|---|
| **native** (today) | FF's Direct3D renderer draws into its own child window |
| **shared** (as planned) | FF writes a Direct3D 11 texture that Avalonia imports; a keyed mutex passes it back and forth (`CompositionDrawingSurface.UpdateWithKeyedMutexAsync`) |
| **upload** | FF hands over the finished frame in memory; a composition custom visual copies it to the card on Avalonia's render thread and draws it with Skia |

FF's frames are finished in memory today, on every backend, and the renderer only draws them as one full-window rectangle. So nothing is lost by letting something else draw them.

All pixels and times below are read from the Windows desktop itself, not from what a route reports. Each frame carries a number the reader can recognise.

## 2. Pixels, panels, windows

| check | native | shared | upload |
|---|---|---|---|
| random colours, 1600x900 | equal | equal | equal |
| the same with random transparency in the frame | equal | equal, if the copy sets alpha to 255 | equal, if the copy sets alpha to 255 |
| screen at 125 %, 150 % (pretended to the window) | equal | equal | equal |
| screen at 175 % | **stretched by one row** (§6) | equal | equal |
| Avalonia panel over the picture, solid and half transparent | covered | right | right |
| second window with the same picture | - | same texture | copies the frame again |

Alpha matters because FF's frames can hold an interior alpha under 255. The native window ignores it; Avalonia blends with it. Without the correction nearly every pixel of the test picture was wrong.

## 3. Delay and frame rate

1600x900. *Delay* is from handing a frame over to the desktop frame that shows it. One screen refresh is about 31 ms here.

| | native, as shipped | native, queue of 1 | shared | upload |
|---|---|---|---|---|
| frames ready at once: a second / delay | 32 / 126 ms | 32 / 64 ms | 32 / 62 ms | 32 / 61 ms |
| 10 ms of work each | 32 / 115 ms | 32 / 53 ms | 32 / 51 ms | 32 / 51 ms |
| 50 ms of work each (slower than the screen) | 19 / 23 ms | 19 / 18 ms | 16 / 74 ms | 16 / 42 ms |
| the same, next frame started before this one has landed | - | - | 13 / 42 ms (some never shown) | 19 / 46 ms |
| UI thread blocked for 300 ms: longest wait for a picture | 32 ms | - | **344 ms** | 32 ms |

- **Fast frames:** the Avalonia routes halve today's delay, but only because today's window lets three frames queue up. With a queue of one, the native window is just as fast. That is worth having now (#2438).
- **Slow frames:** Avalonia adds about one refresh (upload) or nearly two (shared), because the frame waits for Avalonia's next turn. At 60 Hz that should be about 17 ms. This is the price, and it must be measured on a real 60 Hz screen.
- **Blocked UI thread:** `UpdateWithKeyedMutexAsync` may only be called on the UI thread, so the shared route stands still with it. The other two do not.

## 4. The shared texture

It works, and these are its conditions:

- **Handles.** Avalonia on Windows accepts both kinds of Direct3D 11 texture handle, with a keyed mutex only, no semaphores.
- **Adapter.** Avalonia and FF both used the GT 710. Avalonia takes the first adapter unless told otherwise, FF the fastest; `Win32PlatformOptions.GraphicsAdapterSelectionCallback` lets FF choose for both. A texture from the Intel chip is refused with an exception that can be caught.
- **Direct3D 12 and Vulkan** can both write the texture: Direct3D 12 with a shared fence inside the lock of a small Direct3D 11 device, Vulkan with `VK_KHR_win32_keyed_mutex`. Pixels equal, 2.5 and 2.7 ms a frame at 1600x900.
- **The lock has no time limit.** A frame handed over and never released stops the drawing of the whole UI (1 frame in 1.5 s, while the UI thread itself went on). A 400 ms job on the card before the copy held the UI for 332 ms; waiting for the card first cut that to 65 ms. On the RTX 5080 the same wait did not help reliably (122 to 293 ms, §8), so there is no known cure.
- **FF's device goes away:** the next frames come from a new one after 23 ms. If it goes while it holds the lock, Avalonia reports an error and goes on.

Since FF's frames are in memory, the shared route costs one copy more than the upload and gains nothing. It becomes useful when frames stay on the card (#1371).

## 5. Large windows on the GT 710

| view, one picture pixel to one screen pixel | native | shared | upload |
|---|---|---|---|
| 1920x1080 | 32 | 32 | 32 |
| 2560x1080 | 32 | 19 | 31 |
| 2560x1320 | 32 | 16 | 16 |
| 3360x1320 | 32 | 16 | 16 |

Frames a second seen on the desktop. Above about 2.8 million pixels both Avalonia routes miss every second refresh. It is not the copy: frames of a third of the width and height
land no faster. It is Avalonia redrawing a window that large: with no new frame at all, drawing the same 3360x1320 picture again runs at 22 a second instead of 32. Avalonia's other window modes
on Windows do not cure it (Direct Composition the same, a low-latency swap chain 26, a redirection surface 22).

One frame costs, with a wait for the card after each step: upload 11 ms at 1600x900, 12 at 1920x1080, 15 at 3360x1320, 21 at 3840x2160; drawing it 2 to 7 ms.

The RTX 5080 redraws the same view at its full 200 a second (§8), so this limit is the old card's. What is left there is the copy of a frame of nearly 5 million pixels, 3 of the 5 ms that a refresh lasts.

## 6. Two faults of today's path

- **#2437, screens not set to 100 %.** `GpuSurfaceControl` reports its size in Avalonia's units, not in screen pixels. At 150 % a window of 1600x900 pixels makes FF calculate 1066x600, and Windows stretches the picture. Measured with the shipped control: 1280x720 at 125 %, 1066x600 at 150 %, 914x514 at 175 %, 800x450 at 200 %. **Fixed 2026-12-27:** the control now reads the native window's own size, and `info` is ok at 100, 125, 150, 175 and 200 % (pretended with `FF_RSP_DPI`).
- **#2438, two refreshes of delay for nothing.** The swap chain has no limit on waiting frames, so Windows keeps up to three. One line cut the delay from 126 to 64 ms at the same frame rate (§3). **Fixed 2026-12-28** in both Direct3D presenters; `pace` now shows the old queue as "native, queue 3".

Also, at some scales the native window itself comes out one pixel short, because Avalonia cuts its size to a whole number (899 rows instead of 900 at 175 %). A frame of the intended size is then stretched over nearly every row. The Avalonia routes do not have this.

## 7. Decision: go, with another U4

- **U4 (#2439): the upload route**, not the shared texture. It replaces `IFractalRenderer` behind a switch `FF_RENDER_SURFACE=auto|native|composition`.
- **The native window stays**, as a choice and as the way out: `auto` must go back to it when Avalonia cannot keep up, which means half the rate as on the GT 710, not single refreshes missed on a fast screen as on the RTX 5080. Changing over while running took 67 ms to native and 132 ms to Avalonia, without a fault.
- **U5 (Direct3D 12 and Vulkan export) is not needed for this.** The way is proven here; it belongs to #1371, when frames stay on the card.
- **U4 does not have to wait for U1** (Avalonia 12.2).

For U4 to settle: Avalonia's own device being reset by the driver (its textures must be made again from the last frame; not tested here), and the render thread asking for new frames all the time, which should stop when nothing moves.
Linux and macOS: the upload route uses nothing of Windows, so it should work there; not tried. The shared route would need other handle types.

### Predictions

Written before any measurement.

| # | prediction | result |
|---|---|---|
| 1 | import available, same adapter | right |
| 2 | pixels equal; with alpha under 255 only native is right | right. The first test missed it: the window behind was black |
| 3 | Avalonia one refresh slower than native, both at full rate | half right: equal for fast frames once the native queue is as short, one refresh (upload) or two (shared) for slow ones |
| 4 | UI thread blocked: only the shared route stops | right |
| 5 | a long job before the copy stops the whole UI; waiting first avoids it | first half right; waiting helped on the GT 710, not reliably on the RTX 5080 |
| 6 | the extra copy costs 1 to 2 ms at 1080p, 4 to 8 ms at 4K | too high: 0.8 and 2.4 ms. But the redraw of the window, which I had not thought of, is what limits large views |
| 7 | texture from another adapter refused without a crash | right |
| 8 | Direct3D 12 and Vulkan can write it | right |
| 9 | panels over the picture and a second window work | right |
| 10 | back to native in under 100 ms | right (67 ms) |

## 8. Runs at the machine

The RTX 5080 run is done (below). Left: the GT 710 at the machine, a real 60 Hz screen, a real 4K view, and a screen that is not set to 100 % (`-- info` is enough for that one).

**RTX 5080, sitting at the machine (not over remote desktop), Release build, about 5 minutes.** Nothing covers the top left of the main screen while it runs; small windows open and close by themselves.

```
dotnet run -c Release --project Probes/RenderSurface -- all
dotnet run -c Release --project Probes/RenderSurface -- pace slow big
```

The second one shows how much the times vary. A second graphics chip in the machine makes the `adapter` part meaningful.

What the run has to answer:

1. `info`: is Avalonia on the RTX 5080 too, and what is the screen's scale? If it is not 100 %, the line about today's native window reads BAD: that is #2437, measured for real.
2. `pixels`, `overlay`, `exports`: no BAD line. With HDR switched on every route may differ alike; switch it off for the run.
3. `pace` and `slow` at the real refresh rate: what does the upload route add for slow frames, in ms? What does the shorter queue gain (#2438)?
4. `big` and `size`: do the Avalonia routes keep the full rate at the screen's size and at 4K?
5. `busy`: does a long job on the card still hold the UI, and for how long?

**Go stands if** the pixels are equal, the full rate holds at the screen's size, and the upload route adds no more than about one refresh for slow frames.

**GT 710, sitting at the machine:** the same first command. It says how much of §5 is the card and how much remote desktop.

Results go here, one table for each machine.

### RTX 5080, 2026-12-27

Core Ultra 7 270K Plus, RTX 5080 (driver 610.88), 3440x1440 at 200 Hz and 100 %, HDR off, at the machine, Windows 11, Release build of `4ea00fc5`. A second chip (Intel Graphics) is present.
One refresh is 5 ms. Both commands ran one after the other on an idle card: **no BAD line in either**. `big`, `size` and `busy` varied or had been
measured only once, so they were repeated (`-- big` three times more, and three times each with `FF_RSP_BIG=3440x1440` and `3840x2160`; `-- busy size busy size`); a range is the lowest and highest of all runs. Rates just above 200 are frames still queued when the clock stops.

| | native, as shipped | native, queue of 1 | shared | upload |
|---|---|---|---|---|
| pixels, also with random transparency | equal | - | equal | equal |
| panel over the picture / second window | covered / - | - | right / right | right / right |
| frames ready at once: a second / delay | 200 / 20.5 ms | 200 / 10.5 ms | 200 / 9.6 ms | 200 / 9.4 ms |
| 10 ms of work each | 91 / 4.7 ms | 91 / 4.6 to 4.9 ms | 67 / 14.0 ms | 67 / 8.7 to 8.8 ms |
| 50 ms of work each | 19.6 / 4.5 to 4.6 ms | 19.6 / 4.6 to 4.7 ms | 18.2 / 13.8 to 13.9 ms | 18.2 / 8.3 to 8.6 ms |
| the same, next frame started before this one has landed | - | - | 19.6 / 12.6 ms | 19.6 / 7.6 ms |
| UI thread blocked for 300 ms: longest wait for a picture | 6 ms | - | **305 ms** | 6 ms |
| view of 3360x1320: frames a second seen (5 runs) | 199 to 202 | 200 | 186 to 200 | 190 to 199 |
| view of 3440x1428, the screen's full width (3 runs) | 201 to 202 | 200 | 173 to 197 | **172 to 175** |
| picture of 1920x1080 in a 1600x900 view: landed a second (3 runs) | 201 | - | 201 | 201 |
| picture of 3840x2160 in a 1600x900 view: landed a second (3 runs) | 141 to 201 | - | 115 to 201 | 136 to 172 |
| one frame to the card at 1600x900 / 3360x1320 / 3840x2160 | - | - | 1.2 / 2.4 / 7.6 ms | 1.1 / 3.2 / 4.8 ms |
| 320 ms job on the card before each frame: longest wait of the UI (3 runs) | 10 to 15 ms | - | **300 to 304 ms**; after waiting for the card 122 to 293 ms | 15 ms |

Also: Direct3D 12 and Vulkan write the shared texture with equal pixels (0.6 and 0.4 ms a frame at 1600x900); textures from the Intel chip are refused with an exception that can be caught;
a lost device is back after 29 ms; changing over while running took 59 ms to native and 45 ms to Avalonia; a shared frame never released stops the drawing of the UI here too (1 frame in 1.5 s).

**The five questions**

1. **`info`:** yes, Avalonia and FF are both on the RTX 5080. The screen is at 100 %, so the native window's size is right and this run says nothing about #2437.
2. **`pixels`, `overlay`, `exports`:** no BAD line, no pixel differs.
3. **`pace`, `slow`:** for frames of 50 ms the upload route adds **about 4 ms**, less than one refresh (shared: 9 ms, nearly two). The shorter queue (#2438) gains **10 ms**, two refreshes, when frames are
   ready faster than the screen shows them, and nothing otherwise. New here: frames of 10 ms come at 67 a second instead of 91 on both Avalonia routes, because the next one starts only after this one
   has landed, and landing waits for Avalonia's next turn (15 ms is three refreshes). Starting the next frame earlier gave the full rate back at 50 ms; at 10 ms the probe does not try it.
4. **`big`, `size`:** nearly, not fully. At 3360x1320 the upload route shows 95 to nearly 100 % of 200 frames a second, at the screen's full width about 86 %; it then misses single refreshes (longest wait 10 ms). It is not
   the redraw that held back the GT 710: drawing the same picture again runs at 200 a second, and so do frames of a third of the width and height. It is getting the large frame across, 3.2 of the 5 ms.
   Pictures of 3840x2160 do not reach 200 reliably on any route, native included. **A view of 4K was not measured:** Windows cuts the window to 3840x1428 on this screen. That one was faster on the upload route
   (192 to 195) than 3440x1428, which is not explained.
5. **`busy`:** yes, with the shared route, for as long as the job lasts (300 ms). Waiting for the card first, which was enough on the GT 710 (65 ms), is not reliable here. The upload route and the native window do not hold the UI.

**The go stands.** Pixels are equal, and the upload route adds less than one refresh. The third condition, the full rate at the screen's size, is not met to the letter at 200 Hz: about 173 frames a second
at the screen's full width, where the native window keeps 200. This does not change the decision: it only concerns finished frames of nearly 5 million pixels that come faster than about 170 a second, and the native window stays as the other way.
For slow frames and long jobs on the card the case against the shared texture is stronger than before (§3, §4).

For U4 (#2439): start the next frame before the last has landed, and do not let `auto` go back to the native window because a fast screen misses single refreshes.

Still open: a real 60 Hz screen (§3 expects about 17 ms there), a real 4K view, and the GT 710 at the machine.

## 9. What was built (#2439)

| part | what it does |
|---|---|
| `Abstractions/Render/PictureMailbox.cs` | Three buffers between the thread that calculated the frame and Avalonia's render thread: one being drawn, one waiting, one to write in. Since #2467 one reader per view, and one more buffer for each. The copy sets alpha to 255. Decides who waits for whom. No user interface types, so the rules are tested by themselves. |
| `UI.Avalonia/Controls/RenderSurfaceView.cs` | The control in the main window. Holds the visual that uploads and draws, and the native window (`GpuSurfaceControl`), hidden while Avalonia draws. |
| `Engine/Rendering/SurfaceRenderer.cs` | Stands in front of the native renderer and gives each frame to the way in use. |
| `Abstractions/Render/RenderSurfaceChoice.cs` | `RenderSurfacePolicy`: `FF_RENDER_SURFACE=auto\|native\|composition` and when `auto` changes over. |
| `UI.Avalonia/Input/SurfaceInput.cs` | The mouse for the case that Avalonia draws: an ordinary control, no `NativeMouseForwarder`, positions in picture pixels. |

**The native renderer stays alive.** FF's kernels on the card borrow its Direct3D 11 device. So it keeps its (hidden) window, presents nothing, and is asked on each frame whether its
device is still there (`CheckDevice`), which is what Present did before. The recovery after a driver reset (#1045) is unchanged.

**Pacing.** A calculation that takes less than three quarters of a refresh waits until its frame has been taken, so a fast view runs at the screen's rate and shows the newest input. A slower one
starts the next frame at once, as §8 asked. Nobody waits when the window is not being drawn (minimised, covered: given up after 150 ms) or when vertical sync is off.
The render thread asks for new turns until one second after the last frame, then sleeps.

**When `auto` goes back to the native window.** The view measures how long a turn of the screen lasts with a new frame and without one. When the turns with a frame are 1.6 times as long and longer than 18 ms,
the card cannot redraw a window of this size in time. That is the GT 710 above about 2.8 million pixels (§5: half the rate). A fast screen that misses single refreshes stays below both limits.
Avalonia gets another try when the view is a quarter smaller. `auto` is the native window with Direct3D 12 and on Linux and macOS, where the new way is not tested.

**Avalonia's own device reset.** The visual keeps the last frame and uploads it again when Skia's context has changed.

`Probes/RenderSurface` measures the shipped code as the routes `app`, `appnative` and `auto` (word `auto`); `--rendersurfaceprobe` runs the whole application both ways ([Probes/README.md](../../Probes/README.md)).

### The shipped code on the GT 710, over remote desktop (2026-12-28)

i5-13420H, GT 710, 3440x1440, about 32 frames a second, one refresh is 31 ms. Release build of `61c5d632`. No BAD line.

| 1600x900 unless noted | native window | `app` (Avalonia draws) |
|---|---|---|
| pixels, also with random transparency in the frame | equal | equal |
| frames ready at once: a second / delay | 32 / 64 ms | 32 / 62 ms |
| 10 ms of work each | 32 / 53 ms | 32 / 52 ms |
| 50 ms of work each | 19 / 18 ms | 19 / 49 ms |
| UI thread blocked for 300 ms: longest wait for a picture | 32 ms | 32 ms |
| 3360x1320, not allowed to change over | 32 / 64 ms | 16 / 124 ms |
| nothing new to show while something else in the window moves: processor | 15 % of a core | 36 % of a core |

- **Slow frames** keep their full rate (the spike's upload route had 16 without starting ahead) and arrive 31 ms later than in the native window: one refresh, as expected.
- **`auto`** stays with Avalonia at 1600x900 and 1920x1080, where a turn with a picture lasts as long as one without (31 ms). At 3360x1320 a turn with a picture lasts 62.5 ms; it changed
  to the native window after 1.5 s, and the rate went from 16 to 32.
- **The last row is a cost** of the new way: when anything else in the main window moves, such as a blinking cursor or a progress bar, Avalonia draws the picture again with it. Nothing is drawn while nothing moves.
- **The whole application** (`--rendersurfaceprobe`): at rest, after a drag, after changing over in either direction, in a smaller window, side by side, after Terminal mode, after minimising and after a
  lost device, every pixel on the screen is the calculated one, both ways. 28 to 32 frames a second in a drag with Avalonia, 31 with the native window.

### The shipped code on the RTX 5080, at the machine (2026-12-28)

3440x1440 at 200 Hz, one refresh is 5 ms. Release build of `61c5d632`, run by the user. No BAD line in `--rendersurfaceprobe` or in the measurements, and the smoke test by hand is green.

| 1600x900 unless noted | native window | `app` (Avalonia draws) |
|---|---|---|
| pixels, also with random transparency in the frame | equal | equal |
| frames ready at once: a second / delay | 200 / 10.6 ms | 200 / 9.7 ms |
| 10 ms of work each | 91 / 4.5 ms | 91 / 7.9 ms |
| 50 ms of work each | 20 / 4.4 ms | 20 / 7.9 ms |
| UI thread blocked for 300 ms: longest wait for a picture | 10 ms | 6 ms |
| 3360x1320 | 200 / 10.7 ms | 180 / 9.7 ms |
| nothing new to show while something else in the window moves: processor | 19 % of a core | 19 % of a core |

- **10 ms of work** now comes at the full 91 frames a second. Waiting for each frame to land, as the spike's upload route does, still gives 67. That was the open question of §8.
- **Slow frames** arrive 3.5 ms later, less than one refresh.
- **`auto`** stays with Avalonia at all three sizes, also at 3360x1320, where it shows 180 of 200: single refreshes missed, as in the spike, and no reason to change over.

So the conditions of #2439 are met on both machines, except for the GT 710 at the machine itself.

### The render docked in an editor, on the GT 710 (#2467, 2026-12-28)

`--rendersurfaceprobe`, Color Theme Editor, over remote desktop. On both ways of showing the main window's picture:

- every pixel of the docked view on the screen is the calculated one, at the view's own size (957x228 and 897x228), after opening, resizing, dragging, and with the main window put away;
- a drag moves the view by exactly as many pixels as the mouse, at 29 to 32 frames a second; in the main window it is 27 to 32, and the remote desktop shows no more than about 32;
- the main window comes back by `F7`, by switching the choice off, by floating the render and by closing the editor, and has its own size and picture again.

Left: the GT 710 at the machine, a real 60 Hz screen, a real 4K view.
