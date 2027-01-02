---
# Help.Topic keys that open this guide (#2093; moved here from Help/guide/client-server.md in #2226)
contexts: [remote.connection#3-connections-and-remote-renders]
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

10. Pick the connection and click **Open in Command panel** below it. The Command panel opens with **Remote
    render** ticked and your connection filled in.
11. Set `--region` = `Seahorse Valley`, `--theme` = `Fire`, `--width` = `7680`, `--height` = `4320`.
12. Set `--out` = `C:\Posters\seahorse-8k.png` *on your laptop*.
13. Click **Run**.

When the server is done, the PNG lands on your laptop's disk. Open it.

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
running on the configured port, the status bar shows a blue `● Server: running`
(grey `● Server: off` when none does). Click it to open the server's page.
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
| Blue | A server listens on the configured port of this computer |
| Grey | None does |

Click the pill to open Control Center → Remote → [This computer as server](ServerAdmin-Guide.md#3-this-computer-as-server).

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

<a id="33-render-presets"></a>
### 3.3 Render on this server

A render on a server is a command, like every other render without a window. You compose it in the
[Command panel](Avalonia-UserGuide.md#command-panel), which checks it, runs it and shows the line to copy into
a script. The card **Render on this server** in Remote opens the panel for the chosen connection:

* **Render the live view** puts the picture on screen into the command: its place, colours, quality, Relief 3D
  and lighting. Set the size and the output file, then **Run**.
* **Open in Command panel** keeps the command the panel already has and points it at this connection.
* **Saved render preset** appears when the older request form saved presets on this computer. **Open** turns the
  chosen one into ordinary options, and the panel says which of its settings have no option. The preset stays saved.

![The Command panel with Remote render on.](../Images/dialogs/remote-command.png)
*The Command panel with **Remote render** on: the connection, the size and the output file are options like the others.*

In the panel, **Remote render** makes the command a remote one; **Image** and **Video** are the modes a server
renders. The saved connection is used, so save your changes to it first.

If the connection's certificate password is in the vault, unlock the vault in Remote before you press **Run**.
The panel says so when it is locked. The master password goes to the run directly and is never part of the
command, the log or a saved script; a command you run yourself asks for it.

### 3.4 Output

`--out` is a file or a folder on **your** computer. The server sends the finished file back over the encrypted
connection and keeps no copy for you. It writes `.png` for an image and `.mp4` for a video (`.mkv` with
`--lossless ffv1`); another extension is refused before anything is sent.

`--max-minutes N` sets the longest time the render may take on the server. The server's own limit still holds.

<a id="35-rendering"></a>
### 3.5 What differs from a render here

Your saved regions, themes and lighting are sent with the request, so the server does not need to have them. The
view, the fractal's options, Relief 3D, Lighting & FX, quality, size, print density and the quarter turn (`--rotate`) all work. These do not:

* **User Equation, Sandbox and User Bulb.** A server never runs equations sent to it.
* **What this computer does around the render:** brightness, contrast, gamma and warp, a turned view
  (`--view-turn`), math overlays, QR codes, EXR data files, `--no-watermark` and more. The panel keeps such options, leaves them out of the command and lists
  them as *A server cannot do these*. In a command you type, they are an error that names them.
* **Relief 3D and what builds on it, in a video.** A server draws video frames flat.
* **A theme that is code, not data** (some built-in ones) is sent by its name. The run says so.

A server's still has no temporal smoothing pass and does not raise a too-low iteration count, so set `--iter`
if the picture comes out too dark. Whose watermark is drawn is the server's choice; `--watermark-name` offers
yours. `FracturingFog --batch --help` lists the options that do not go with `--remote`.

### 3.6 Rendering a video

1. Unlock the vault if the connection has a saved certificate password.
2. Choose the connection and click **Render the live view**, or **Open in Command panel** and pick a `--region`.
3. Choose **Video** in the panel. The clip zooms from `--start-zoom` to the zoom of the view.
4. Set the length and the rest:
   - `--seconds` (0.5 to 600) and `--fps` (1 to 240, usually 30 or 60).
   - `--start-zoom`: how far out the first frame is (e.g. `0.5` shows the full set).
   - `--reverse`: zoom out instead of in.
   - `--lossless`: `h264` or `ffv1` (lossless), `h264hq` (visually lossless). Without it you get a normal MP4.
5. Set `--out` to a file ending `.mp4` (`.mkv` for `ffv1`), then **Run**.

Notes:
* The `--lossless` choices need `ffmpeg.exe` on the **server's** PATH.
* The file comes back in 1 MB pieces. A 60-second lossless 4K clip is several GB; start without `--lossless`.
* A server renders a plain zoom. Camera paths, sweeps, loops and sound are for a render on this computer.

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

Add `--remote` and a saved connection to a batch command, and a server renders it. What works and what does not
is in [3.5](#35-what-differs-from-a-render-here).

Image:
```
FracturingFog.exe --batch --remote ^
    --connection render-box-2 ^
    --region "Seahorse Valley" --theme Fire ^
    --width 3840 --height 2160 ^
    --out C:\renders\seahorse.png
```

Video:
```
FracturingFog.exe --batch --remote ^
    --connection render-box-2 ^
    --mode video --region "Seahorse Valley" --theme Fire ^
    --seconds 30 --fps 30 ^
    --out C:\renders\seahorse.mp4
```

* `--remote` sends the job to a server instead of rendering here.
* `--connection NAME` is a connection saved in Control Center → Remote.
* `--out PATH` is where the file lands on this computer.
* `--max-minutes N` is the longest time to allow on the server.
* `--render NAME` uses a render preset of the older request form (`client-render-presets.json`). The preset is
  then the whole request, its image or video mode included; the run says which other options it did not read.
  Scripts that use it keep working.

On startup the CLI prints what it asks for, and notes such as a theme the server has to know:
```
batch remote → 127.0.0.1:47823
  mode   : image
  fractal: Mandelbrot  region: Seahorse Valley
  theme  : Fire    quality: Standard
  size   : 3840x2160
  out    : C:\renders\seahorse.png
```

When the connection's certificate password is in the vault, the batch asks for the master password without
showing it. In a script, pipe it in as one line of standard input; never put it on the command line. Exit code 0
on success, non-zero on any failure (connection refused, cert mismatch, server error, timeout).

Local batch (`--batch` without `--remote`) is unchanged.

---

## 5. Error messages

| Error | Cause | Fix |
|---|---|---|
| `forbidden-fractal` | The render asked for UserEquation / Sandbox / UserBulb, or a saved region tags one. | Pick a different fractal or region. |
| `unknown-region` | A render preset names a region that is not in the server's library. | Open the preset in the Command panel and run it from there: your region is sent along. |
| `unknown-theme` | Theme name not in server's library, and it is code or not on this computer, so its colours could not be sent. | Pick another theme, or save the theme server-side. |
| `bad-request` | Invalid dimensions, video seconds out of range, etc. | Check the request limits (16-32768 px, 0.5-600 s, 1-240 fps). |
| `timeout` | Render exceeded `--max-minutes`. | Shrink size / lower iterations / raise `--max-minutes`, here and on the server. |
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
| `%APPDATA%\FracturingFog\client-render-presets.json` | Render presets of the older request form (plain JSON); still read |

---

## 8. See Also

- [ServerAdmin-Guide.md](ServerAdmin-Guide.md) — server deployment, PKI, TLS hardening, rate limiting, protocol-layer validators
- [Avalonia-UserGuide.md](Avalonia-UserGuide.md) — UX walkthrough of the Client + Server admin dialogs
- [Capture-Guide.md](Capture-Guide.md) — remote poster workflow + ffmpeg flag reference
- [Architecture-Overview.md](Architecture-Overview.md) — module-by-module map (Server / ServerHost / Client / Guard layers)
