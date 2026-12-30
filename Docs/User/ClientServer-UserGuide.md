---
# Help.Topic keys that open this guide (#2093; moved here from Help/guide/client-server.md in #2226)
contexts: [remote.connection#3-connections-and-remote-renders, form.client#33-render-presets]
---

# FracturingFog Client/Server User Guide

Render fractals on one machine, drive the render from another. The same
`FracturingFog.exe` runs in three modes:

| Mode | What it does | How it's invoked |
|---|---|---|
| UI (default) | Interactive Avalonia explorer | `FracturingFog.exe` |
| Server | Headless renderer accepting remote jobs | `FracturingFog.exe --server [opts]` |
| Batch / remote batch | Headless single render against a remote server | `FracturingFog.exe --batch --remote --connection NAME --render NAME --out PATH` |

All traffic between client and server is **mutual TLS** (both ends present
X.509 certificates). Saved cert passwords on the client are encrypted with
AES-GCM derived from a master password the user enters once per session.

> Companion pages: [User Index](_Index.md) · [Server Admin Guide](ServerAdmin-Guide.md) · [Capture Guide](Capture-Guide.md)

The client side lives in the Control Center's **Remote** section (#2505; before that it was a window of its own).

![Control Center, Remote: the list of connections, the chosen one beside it with its certificates and what its server reports.](../Images/dialogs/remote-connections.png)
*Control Center → Remote. Connections on the left with their state, the chosen one beside them. In a narrow window the list stands above.*

---

## A friendly tour

Think of Client / Server mode as **rendering at a friend's house while you watch from your couch**.

- **The Server** is a copy of Fracturing Fog running on a beefy machine (a desktop with a fast GPU,
  a workstation, a render box). It has no UI — it just sits and waits for someone to ask it to render.
- **The Client** is the Remote section of the Control Center on your laptop. You pick a server, you pick a
  region/theme/quality, and you hit **Render**. The picture is calculated on the server, sent back
  over the network, and saved to *your* disk.

Everything in between travels over **mutual TLS**. The server proves it is who it says it is; the
client proves it has been issued a valid client certificate. No certificate, no render. Saved
connection passwords on your laptop are encrypted with AES-GCM, unlocked once per session with a
master password you choose.

### Worked example — "First-ever connection"

Imagine your desktop is on `192.168.1.50` and you are on a laptop on the same LAN.

**On the desktop:**

1. Open a PowerShell prompt in the Fracturing Fog folder.
2. Run `FracturingFog.exe --server --bind 0.0.0.0`.
3. The server starts, prints its listening address, and writes a fresh certificate bundle to
   `%APPDATA%\FracturingFog\server-certs\`.
4. Copy `client.pfx` and `ca.pfx` from that folder somewhere you can move it — USB stick, OneDrive, Resilio,
   anything.

**On the laptop:**

5. Move both files somewhere private. **Do not put it in source control.**
6. Open Fracturing Fog (regular UI). Control Center → **Remote**.
7. Click **+ Add** and fill in:
   - Name: `desktop`
   - Address and port: `192.168.1.50` and the number the server printed
   - Client certificate: **Choose…** `client.pfx`
   - Its password: leave it empty. The files the server makes have none.
   - Server CA: **Choose…** `ca.pfx`
8. Click **Test connection**. A blue dot and *Connected* mean both sides accept each other.
9. Click **Save**. The connection stays in the list.

If your certificate file does have a password, the first save asks you to choose a *master
password*. You type it once per session to unlock the saved certificate passwords.

**Render a poster remotely:**

10. Pick the connection and open **Render on this server** below it. Mode = `image`. Width × Height = `7680 × 4320`. Fractal = `Mandelbrot`.
    Region = `Seahorse Valley`. Theme = `Fire`.
11. Output path = `C:\Posters\seahorse-8k.png` *on your laptop*.
12. Click **Render**.

Progress streams from the server. When it finishes, the PNG lands on your laptop's disk. Open it.

> [!IMPORTANT]
> The client accepts only a server whose certificate is signed by the **Server CA** file of the
> connection. If someone makes new certificates on the server, the test and every render fail until
> you copy the new files over. Take them from the server yourself; this check is the entire point of
> mutual TLS.

---

## 1. First-time server setup

### 1.1 Start the server

```
FracturingFog.exe --server
```

On first run the server creates a self-signed certificate bundle in:

```
%APPDATA%\FracturingFog\server-certs\
    ca.pfx          # the trust root
    server.pfx      # server identity cert (presented to clients)
    client.pfx      # client identity cert (give one copy to each client)
```

The server prints, e.g.:

```
listening on 127.0.0.1:47823 (loopback only — use --bind 0.0.0.0 to expose)
```

By default the server binds **loopback only** — only the same machine can
connect. To accept connections from other machines, restart with:

```
FracturingFog.exe --server --bind 0.0.0.0
```

### 1.2 Server CLI options

| Flag | Default | Meaning |
|---|---|---|
| `--bind ADDR` | `127.0.0.1` | Network interface to bind. `0.0.0.0` = all interfaces (LAN). |
| `--port N` | `47823` | TCP port. |
| `--max-minutes N` | `240` | Hard ceiling on per-job render time. |
| `--allow-override` | off | Allow client to request a longer per-job timeout (still capped server-side). |
| `--queue-depth N` | `1` | How many render jobs may be queued. Excess connections receive `busy`. |
| `--cert PATH` | auto-gen | Override server identity PFX. |
| `--client-ca PATH` | auto-gen | Override CA used to validate client certs. |
| `--log-dir PATH` | `%APPDATA%\FracturingFog\server-logs\` | Per-session log files. |
| `--work-dir PATH` | `%APPDATA%\FracturingFog\server-work\` | Where render jobs write before streaming back. |

Server config is persisted in `%APPDATA%\FracturingFog\server-config.json` —
the **Server…** admin dialog in the UI edits the same file.

### 1.3 Server status from the UI

When `FracturingFog.exe` starts in UI mode and detects the server already
running on the configured port, the status bar shows a green `● Server`
indicator (grey = down, red = error — hover for the last error string).
Control Center → Remote → **Server…** opens the admin dialog:

* uptime / in-flight count / completed count / last error
* edit max-minutes, allow-override, queue depth (Apply rewrites config)
* edit rate-limit-per-minute + burst (per-IP throttle, 0 disables)
* edit max concurrent TLS sessions (default 32)
* TLS hardening: require TLS 1.3 only · revocation policy (none / online /
  offline) · allowed client cert thumbprints (cert pinning)
* edit cert paths (server cert PFX, client CA PFX, certs dir override)
* edit log + work directory paths
* stale work sweep age (default 1 h — leftover job-* dirs older than this
  delete on startup)
* Start / Restart / Kill — spawn or terminate a local `--server` child process

The Server admin dialog only manages a *local* server; remote server lifecycle
is the responsibility of whoever runs that host.

For deployment + PKI walkthroughs see [ServerAdmin-Guide.md](ServerAdmin-Guide.md).

### 1.4 Status-bar indicator

The Avalonia MainWindow's status bar shows a coloured ● Server pill on the
right edge:

| Color | Meaning |
|---|---|
| Green | Local server is up + listening on the configured port |
| Grey | Local server is down |
| Red | Local server reported an error or management socket unreachable |

Click the pill to open the Server Admin dialog.

---

## 2. Certificate setup

### 2.1 Same machine (loopback)

1. Run `FracturingFog.exe --server` once to generate the bundle.
2. Control Center → **Remote** → **+ Add**. Choose as **Client certificate**
   `%APPDATA%\FracturingFog\server-certs\client.pfx`.
3. Choose as **Server CA** the same folder's `ca.pfx`.
4. **Its password** stays empty — the auto-generated dev certs have no password.

### 2.2 Different machine

1. On the **server host**, run `FracturingFog.exe --server --bind 0.0.0.0` to
   generate the bundle and start listening.
2. Copy `client.pfx` and `ca.pfx` to the client machine over a trusted channel
   (Bitlocker USB, SSH, etc. — do **not** email them).
3. On the **client machine**, place both files somewhere the user can read
   them — `%APPDATA%\FracturingFog\server-certs\` is fine but any path works.
4. In Control Center → **Remote**, choose the copy of `client.pfx` as **Client
   certificate** and the copy of `ca.pfx` as **Server CA**; leave **Its password** empty.

### 2.3 Production / shared deployment

For a multi-user deployment you should generate per-user client certs signed
by the same CA. The dev helper only produces a single client cert. Use
`dotnet` / `openssl` / a corporate PKI to mint additional client certs whose
CA chain ends in the same `ca.pfx`. Each user gets their own client cert; all
trust the same server.

If you store the client `.pfx` with a password (recommended on shared
machines), type that password into **Its password** before saving the
connection — it will be sealed under your master password.

---

## 3. Connections and remote renders

Open: Control Center → **Remote**, or **Connections…** in the command search. **Detach section** gives it
its own window; a saved workspace remembers it.

### 3.1 Master password

A certificate file can have a password. When you save one, it is sealed (encrypted) in the *vault* on
this computer, under a master password you choose. The first such save asks for it, twice.

* **Unlock first.** While the vault holds a sealed password, Remote starts with *Unlock your
  connections*. Type the master password and press Enter. It is needed once per session.
* **Go on without it** shows the connections anyway. Those with a saved certificate password cannot be
  used until you unlock.
* **Lock now**, under the list, forgets the master password and every password typed here. The live
  cluster stops if its connection needs one.
* A saved certificate password is never shown again and never put back into a field. The field says
  *saved in the vault*; type there only to change it.
* There is no recovery. If the master password is forgotten, delete
  `%APPDATA%\FracturingFog\client-connections.json` and start over; your certificate files stay.

The master password is held in process memory only; closing the UI clears it.

### 3.2 Saving a server connection

1. **+ Add**, or choose one in the list. A changed connection says *not saved* until you click **Save**;
   **Discard** goes back to the saved one.
2. **Name** (e.g. `local` or `render-box-2`). Each name can be used once. Changing it renames the
   connection.
3. **Address and port** of the server.
4. **Remark** — free-form note (e.g. `RTX 4090 box in basement`).
5. **Client certificate** — **Choose…** the `.pfx` file. The line says until when it is valid.
6. **Its password** — only if the `.pfx` itself is password-protected.
7. **Server CA** — the `.pfx` whose signature the server's certificate must carry.

**Test connection** connects the way a render does and asks the server for its status. Nothing is
rendered. It uses what is on screen, so you can test before you save. When it fails, the line under the
name says why: nothing listens there, no answer, the server's certificate was not accepted, or the
server refused yours.

The dot and the words beside it tell the state:

| Dot | Words | Meaning |
|---|---|---|
| Blue | Connected · 4 ms | The last test worked; the time is one question and answer. |
| Orange | Testing… | A test is running. |
| Grey | Not tested | Not tested since Fracturing Fog started, or since you changed the address or a certificate. |
| Yellow | Test failed, or a certificate that expires in 30 days or less, has expired or cannot be opened | Look at it before the next render. |

After a good test, **The server reports** shows what the server itself says: jobs running, done and
failed, how long it has been running, and the longest job it allows. It is the state at the time shown;
test again to refresh it.

**Certificate details** shows who each certificate was made for, who signed it, its dates and its
thumbprint. The **…** menu duplicates a connection, forgets its certificate password, or deletes it
(after asking; your certificate files stay).

### 3.3 Render presets

The rest of this chapter is the card **Render on this server**: open it to ask the chosen connection for an
image, a poster or a video.

![Render on this server — the preset, its fields and the output path.](../Images/dialogs/ffclient-middle.png)
*Render on this server — preset, dimensions, output path, iteration field.*

A preset captures every field of a render request (mode, region, theme,
quality, size, video parameters, return mode, optional output path) under a
name. To save: fill the preset form → **Save**. To reuse: pick from the combo
→ fields populate.

* **Mode** = `image` or `video`. The banner under the preset combo turns
  orange (`▶ VIDEO MODE`) when video is selected so you can see at a glance
  what will be produced.
* **Region** + **Theme** are editable comboboxes — pick from the local
  library or type a name the server will resolve. Leave Region blank and
  fill the **Manual coords** rows to specify centerX/Y, zoom, iter directly.
* **Quality** drives the iteration cap and AA strategy on the server.
* **Size** is bounded server-side: 16×16 to 32768×32768, with a default
  64-megapixel ceiling (32K × 32K = 1 G px, configurable).
* **Lossless** picks the encoder: `none` (h264 mp4), `h264`, `ffv1` (mkv),
  `h264hq` (visually lossless h264).

Disallowed fractal types (UserEquation / Sandbox / UserBulb) are not listed
in the Fractal combo and are rejected server-side as `forbidden-fractal`
even if a saved region tags one of them.

### 3.4 Output

* **Output path** is the file the response writes to. Leave blank to pop a
  Save dialog on response.
* **Return mode**:
  * `inline` — server sends bytes back over TLS. The client writes them to
    your chosen path. Use for renders you want to keep on the client.
  * `saved-path` — server keeps the artifact in its work directory and
    returns the absolute path. Use when client + server share a filesystem
    or you'll fetch later.

### 3.5 Rendering

Click **Render Image** or **Render Video** — the button label tracks the
Mode combo. The button is disabled until the response arrives.

Status line shows `Connecting…` → `Rendering…` → `Done (NNN ms, WxH)`.
Errors are shown in yellow below.

### 3.6 Rendering a video

The same card produces both stills and videos. The Mode combo decides
which path runs:

1. Unlock the vault if the connection has a saved certificate password.
2. Choose the connection and open **Render on this server**.
3. Under Render Preset, set **Mode** = `video`. The banner above
   the form turns orange (`▶ VIDEO MODE — output will be an MP4/MKV`)
   and the bottom button relabels to **Render Video**.
4. Pick the **target** of the zoom — either set a Region (recommended,
   gets centerX/Y + end zoom from the saved region) or fill the Manual
   coords rows (centerX, centerY, end-zoom, iter).
5. Fill the **Video options** sub-form near the bottom:
   - **seconds** — duration (0.5–600).
   - **fps** — frame rate (1–240; typical 30 or 60).
   - **start zoom** — how zoomed-out the first frame is. With a Region
     selected, the animation runs from this zoom to the region's stored
     zoom (e.g. `0.5` → full set; the clip zooms in to the region).
   - **reverse** — tick to animate out instead of in.
   - **lossless**:
     - `none` — browser-friendly MP4 via built-in Mp4Writer (default).
     - `h264` — lossless MP4 via ffmpeg.
     - `ffv1` — lossless MKV via ffmpeg.
     - `h264hq` — visually lossless high-bitrate H.264 via ffmpeg.
6. Set **Output path** to a local file ending `.mp4` (or `.mkv` for
   `ffv1`), or leave blank to be prompted on completion.
7. Click **Render Video**.

![Render on this server — video options.](../Images/dialogs/ffclient-bottom.png)
*Render on this server — video options, **Render** and its progress.*

Notes:
* The `h264` / `ffv1` / `h264hq` presets require `ffmpeg.exe` on the
  **server's** PATH. The `none` preset uses the in-process Mp4Writer.
* Inline return streams the file back in 1 MB chunks over the TLS
  socket. Long videos can be hundreds of MB — for multi-GB outputs
  pick **Return mode = saved-path** and fetch the file later (e.g.
  over a share). A 60-second 4K lossless render is multi-GB; the
  `none` preset is usually the right starting point.
* The end zoom comes from the region. To bypass the region pick, blank
  the Region field and use the Manual coords `zoom` field.

### 3.7 Live Cluster block (#2200)

The **Live Cluster** block, under the connections, hands the live
view's heavy frames to the selected connection's render cluster while you
explore: this machine renders its share of each frame's tiles and the
cluster's workers render the rest, drawn as they arrive.

1. Select the saved connection for a cluster **master** (a single server
   with no workers has nobody to share with). Unlock the master password
   first when the connection's cert password is sealed.
2. Tick **Use the chosen connection's cluster for the live view**.
3. Optionally change **Frames slower than** (default 300 ms): only a
   frame this machine took longer than that to render goes to the
   cluster.

The status line under the block, and the status bar, say what happened
to the last heavy frame: its time against this machine's own, the
workers in use and each worker's tiles and milliseconds a tile, or why
the frame stayed here (the family does not split into exact tiles, the
frame rendered on this machine's GPU, no worker is connected, the
cluster was slower). Changing the selected connection while the box is
ticked switches the live view to the new master. The setting lasts for
this session only.

Only the physics families split into exact tiles today; the full rules,
the measured fallback and the limits are in the
[Distributed Rendering User Guide](Distributed-UserGuide.md) §10.1.

---

## 4. Batch / remote batch

Headless single render against a saved connection + saved preset. The
preset's stored Mode (`image` or `video`) decides which protocol method
runs — there is no separate `--mode` flag in the remote path.

Image:
```
FracturingFog.exe --batch --remote ^
    --connection render-box-2 ^
    --render seahorse_4k ^
    --out C:\renders\seahorse.png
```

Video (preset saved with `Mode = video`):
```
FracturingFog.exe --batch --remote ^
    --connection render-box-2 ^
    --render seahorse_video_30s ^
    --out C:\renders\seahorse.mp4
```

* `--remote` switches batch from local to remote path.
* `--connection NAME` resolves a saved entry from `client-connections.json`.
* `--render NAME` resolves a saved entry from `client-render-presets.json`.
* `--out PATH` is where returned bytes land. Match the extension to the
  preset's mode — `.png` for image presets, `.mp4` / `.mkv` for video.
  If you point `.png` at a video preset the file holds video bytes
  regardless.

On startup the CLI prints:
```
batch remote → 127.0.0.1:47823
  preset : seahorse_video_30s
  mode   : video
  size   : 3840x2160
  out    : C:\renders\seahorse.mp4
```
so you can confirm the preset's Mode before the render begins.

The batch path prompts for the master password on stdin (no echo). After
unlocking it runs the same `FFClientConnection` the UI uses and writes the
returned bytes to `--out`. Exit code 0 on success, non-zero on any failure
(connection refused, cert mismatch, server error, timeout).

Local batch (`--batch` without `--remote`) is unchanged.

---

## 5. Error messages

| Error | Cause | Fix |
|---|---|---|
| `forbidden-fractal` | Preset asked for UserEquation / Sandbox / UserBulb, or a saved region tags one. | Pick a different fractal or region. |
| `unknown-region` | Region name not in server's library. | Save the region on the server side first, or use manual coords. |
| `unknown-theme` | Theme name not in server's library. | Pick from the dropdown (lists local themes) or save the theme server-side. |
| `bad-request` | Invalid dimensions, video seconds out of range, etc. | Check the request limits (16-32768 px, 0.5-600 s, 1-240 fps). |
| `timeout` | Render exceeded `--max-minutes`. | Shrink size / lower iterations / raise server `--max-minutes`. |
| `busy` | Server queue full. | Retry; or raise `--queue-depth` server-side. |
| *This connection has no client certificate* | No client certificate chosen. | Control Center → Remote: choose the client `.pfx`, Save. |
| *That is not the master password* (Unlock) | Master pw differs from what sealed entries were encrypted with. | The master pw is set the first time you Save with a non-empty cert password. If forgotten, delete `client-connections.json`. |
| Hangs on Connect | Wrong host/port, firewall blocking TLS, server not bound to a routable interface (loopback-only by default). | Confirm `--bind 0.0.0.0` server-side and the port is reachable. |

---

## 6. Security notes

* Server defaults to **loopback only** (`127.0.0.1`). Setting `--bind 0.0.0.0`
  is a deliberate, conscious step before exposing on a network.
* mTLS is enforced — the server rejects any client that does not present a
  cert chaining to the configured CA.
* User-code fractal types (UserEquation, Sandbox, UserBulb) are blocked at
  the protocol layer to prevent arbitrary code execution from the network.
* Per-job timeouts (`--max-minutes`) prevent runaway renders from monopolising
  the server.
* Connection cap (`--queue-depth` + a hard 32 concurrent TLS sessions) limits
  fan-out abuse.
* Image dimension cap (32768 × 32768) and a 64-megapixel default ceiling
  prevent OOM-by-design.
* Saved client cert passwords are encrypted with AES-GCM, key derived from
  the master password via PBKDF2-SHA256 (200k iterations) with a per-entry
  salt.
* Self-signed dev certs are convenient for `localhost` testing. For any
  network deployment, generate proper certs through your own PKI and pass
  them via `--cert` / `--client-ca`.
* `client-connections.json` is protected by **filesystem ACL** for everything
  except the sealed cert password. Treat the file as sensitive — anyone who
  can read it learns your hostnames and cert paths.

---

## 7. File locations

| File | Purpose |
|---|---|
| `%APPDATA%\FracturingFog\server-config.json` | Server config (port, max-minutes, etc.) |
| `%APPDATA%\FracturingFog\server-certs\*.pfx` | Self-signed dev certs |
| `%APPDATA%\FracturingFog\server-logs\*.log` | One file per accepted session |
| `%APPDATA%\FracturingFog\server-work\` | Temp render output before streaming |
| `%APPDATA%\FracturingFog\client-connections.json` | Saved server connections (AES-GCM sealed) |
| `%APPDATA%\FracturingFog\client-render-presets.json` | Saved render presets (plain JSON) |

---

## 8. See Also

- [ServerAdmin-Guide.md](ServerAdmin-Guide.md) — server deployment, PKI, TLS hardening, rate limiting, protocol-layer validators
- [Avalonia-UserGuide.md](Avalonia-UserGuide.md) — UX walkthrough of the Client + Server admin dialogs
- [Capture-Guide.md](Capture-Guide.md) — remote poster workflow + ffmpeg flag reference
- [Architecture-Overview.md](Architecture-Overview.md) — module-by-module map (Server / ServerHost / Client / Guard layers)
