# The picture drawn by Avalonia itself (U-S1, #2433)

Issue: #2433 (Phase 4 spike), epic #2432. Probe: `Probes/RenderSurface/` ([Probes/README.md](../../Probes/README.md)), a program of its own.
Sources: [Resources-Bibliography.md](../Resources-Bibliography.md#render-surface), *Render surface inside Avalonia*.
Machine: i5-13420H, GT 710, 3440x1440 **over remote desktop**, which shows about 32 frames a second. The RTX 5080 run is still to come (§8).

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
- **The lock has no time limit.** A frame handed over and never released stops the drawing of the whole UI (1 frame in 1.5 s, while the UI thread itself went on). A 400 ms job on the card before the copy held the UI for 332 ms; waiting for the card first cut that to 65 ms.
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

A card of the last ten years should not notice, but that is an expectation until §8 is done.

## 6. Two faults of today's path

- **#2437, screens not set to 100 %.** `GpuSurfaceControl` reports its size in Avalonia's units, not in screen pixels. At 150 % a window of 1600x900 pixels makes FF calculate 1066x600, and Windows stretches the picture. Measured with the shipped control: 1280x720 at 125 %, 1066x600 at 150 %, 914x514 at 175 %, 800x450 at 200 %.
- **#2438, two refreshes of delay for nothing.** The swap chain has no limit on waiting frames, so Windows keeps up to three. One line cut the delay from 126 to 64 ms at the same frame rate (§3).

Also, at some scales the native window itself comes out one pixel short, because Avalonia cuts its size to a whole number (899 rows instead of 900 at 175 %). A frame of the intended size is then stretched over nearly every row. The Avalonia routes do not have this.

## 7. Decision: go, with another U4

- **U4 (#2439): the upload route**, not the shared texture. It replaces `IFractalRenderer` behind a switch `FF_RENDER_SURFACE=auto|native|composition`.
- **The native window stays**, as a choice and as the way out: `auto` must go back to it when Avalonia cannot keep up. Changing over while running took 67 ms to native and 132 ms to Avalonia, without a fault.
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
| 5 | a long job before the copy stops the whole UI; waiting first avoids it | right |
| 6 | the extra copy costs 1 to 2 ms at 1080p, 4 to 8 ms at 4K | too high: 0.8 and 2.4 ms. But the redraw of the window, which I had not thought of, is what limits large views |
| 7 | texture from another adapter refused without a crash | right |
| 8 | Direct3D 12 and Vulkan can write it | right |
| 9 | panels over the picture and a second window work | right |
| 10 | back to native in under 100 ms | right (67 ms) |

## 8. Runs still to do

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
