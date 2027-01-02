---
# Help.Topic keys that open this guide (#2093, contexts: key or key#section)
contexts: [remote.cluster#8-the-cluster-page]
---

# Distributed Rendering User Guide

Spread expensive Mandelbrot renders across a small cluster of machines on
your LAN. One **master** plans + merges; N **workers** chew through tiles
in parallel; the **admin UI** and the **client** both speak to the master
over mutual TLS. The same `FracturingFog.exe` plays every role — only the
CLI flag differs.

> Companion pages:
> [User Index](_Index.md) · [Client / Server Guide](ClientServer-UserGuide.md) ·
> [Server Admin Guide](ServerAdmin-Guide.md)

---

## Table of Contents

1. [Overview](#1-overview)
2. [Architecture at a Glance](#2-architecture-at-a-glance)
3. [First-Time Master Launch](#3-first-time-master-launch)
4. [The Cluster Cert Bundle](#4-the-cluster-cert-bundle)
5. [Sharing Keys Between Hosts](#5-sharing-keys-between-hosts)
6. [Production PKI — Per-Role Certificates](#6-production-pki--per-role-certificates)
7. [Launching Workers](#7-launching-workers)
8. [The cluster page](#8-the-cluster-page)
9. [Master settings](#9-master-settings)
10. [Submitting Jobs as a Client](#10-submitting-jobs-as-a-client)
11. [Rate Limits + Admin Audit Log](#11-rate-limits--admin-audit-log)
12. [Crash Recovery](#12-crash-recovery)
13. [Logs, Metrics, and Troubleshooting](#13-logs-metrics-and-troubleshooting)
14. [CLI Reference](#14-cli-reference)
15. [Config File Reference](#15-config-file-reference)
16. [File Locations](#16-file-locations)
17. [See Also](#17-see-also)

---

## 1. Overview

The cluster mode layered onto FracturingFog turns a stack of LAN machines
into a single virtual render farm. The user-visible win is wall-clock
time: a Bird-of-Paradise 8K poster that takes 8 minutes on one box
finishes in under 3 minutes across four workers. The mechanism is
deliberately small:

- One **master** process accepts client jobs, slices each image into
  tiles, dispatches them to whichever workers are free, merges the
  returned pixels into a final artifact, and serves the artifact back to
  the client.
- N **worker** processes dial *out* to the master, register, and then
  long-poll for tile work. Workers never accept inbound connections, so
  only the master needs an open port.
- An **admin UI** opens a tab inside the regular Avalonia shell. From it
  you watch workers heartbeat, drill into a job's tile map, quiesce a
  worker for maintenance, or live-edit cluster knobs.
- A **client** is unchanged — Control Center → **Remote** uses the same
  `FracturingFog.exe` binary and the same mTLS handshake as the
  single-server path, but the master replies with a `JobId` and the
  client polls until the artifact is ready.

Everything below assumes a trusted LAN. Cluster mode is **not** designed
for WAN or Internet operation: there is no NAT traversal, no rate-
limited public ingress, and the dev cert bundle uses empty-password
PFX files.

> [!IMPORTANT]
> The cluster shares almost every safety mechanism with the single-
> server path — forbidden fractal types, payload validators, image-
> dimension caps, mTLS. The only new attack surface is the worker
> registration channel, which is protected by a separate set of
> role-tagged certificates (§4).

### 1.1 Which fractal types tile (#2199)

An image job is split into tiles one of two ways:

- **Classic tiles** — Mandelbrot, Burning Ship, Tricorn, Multibrot,
  Julia, Phoenix, Newton, Nova and Buddhabrot. Each tile is rendered as
  a small image with its own centre and zoom.
- **Exact sub-rect tiles** — the physics and basin families: black hole
  shadows, Hénon–Heiles, three-body, the magnetised black hole, spinning
  binaries, Mixmaster, black hole + ring (Fates view), User Potential,
  User Hamiltonian, User System basins and the Wada mirror spheres. Every
  tile keeps the whole image's view and renders only its own rows and
  columns of it, so the merged image is the single-machine image pixel
  for pixel.

Some settings read neighbouring pixels or the whole frame, so a job
that uses them is refused with `untileable-fractal` and a reason
(render it on a single server instead):

- solid blocks (Hénon–Heiles and the other physics basin types, black hole shadows);
- the black hole's double-double edge fix-up past double precision;
- the black hole + ring section view;
- GPU render on the black hole shadow or the mirror spheres (their GPU
  trace renders whole frames);
- Relief 3D;
- adaptive anti-aliasing with High quality or above;
- the moiré layer;
- a checkerboard, gradient or image interior backdrop;
- stereo and depth outputs.

Every other type, including the microlensing map (it shoots rays across
the whole frame), is refused as before. Video and slideshow jobs still
take only the classic types. With GPU render on, an ODE family's tile
runs on whatever the worker picks (its GPU or its CPU), so tiles match
the single-machine image only where the workers pick the same route.

---

## 2. Architecture at a Glance

```
                         ┌────────────────────────┐
                         │  Avalonia Admin UI     │
                         │  (cluster.* RPC)       │
                         └──────────┬─────────────┘
                                    │ mTLS
                                    ▼
┌────────────┐    mTLS    ┌────────────────────────┐    mTLS    ┌────────────┐
│  Client    │──submit───▶│  Master Server         │◀──register─│  Worker N  │
│  (FFClient)│◀──poll─────│  job queue · planner   │            │  (dial out)│
│            │            │  dispatcher · merger   │──tile job─▶│            │
└────────────┘            └────────────────────────┘◀──chunks───└────────────┘
```

The three roles map to three cert OUs (`role-client`, `role-worker`,
`role-admin`). The master examines the OU on the presented client cert
and routes RPC calls accordingly — a worker cert cannot call
`job.submit`; a client cert cannot call `worker.kill`. Role parsing is
in [`CertRole.cs`](../../Server/Tls/CertRole.cs); the role check is
applied by `FFServer.DispatchClusterAsync` before any method handler
runs.

### A friendly tour

Think of the master as a **kitchen pass**. Clients drop tickets on it
("render this Bird-of-Paradise"); workers stand at stations and grab the
next ticket whenever they're free; the master plates the dish (merges
the tiles into the final PNG or video) and hands it back to the client
who ordered it. The admin UI is the **chef's view** — it watches every
ticket and every station at once.

### Worked example — "First-ever cluster"

Imagine three desktops on the same LAN:

| Host          | IP            | Role            |
|---------------|---------------|-----------------|
| `tower-1`     | `192.168.1.50`| Master + Admin  |
| `tower-2`     | `192.168.1.51`| Worker          |
| `laptop`      | `192.168.1.52`| Client          |

You will:

1. Start the master on `tower-1` (it auto-generates a cluster cert
   bundle on first run).
2. Copy `ca.pfx` + `worker.pfx` to `tower-2`. Start a worker that dials
   `tower-1:47823`.
3. Copy `ca.pfx` + `cluster-client.pfx` to `laptop`. Open Control
   Center → **Remote**, add a connection to `tower-1:47823`, submit a render.
4. On `tower-1`, open Control Center → **Remote** → **Cluster** and
   watch the tiles drain.

The rest of this guide is detail on each of those steps.

---

## 3. First-Time Master Launch

```
FracturingFog.exe --master
```

Defaults match the dev plan §6: bind `127.0.0.1`, port `47823`. On
first run the master:

1. Creates `%APPDATA%\FracturingFog\cluster-certs\` if missing.
2. Generates **five** PFX files (the cluster bundle — see §4).
3. Creates `%APPDATA%\FracturingFog\master\jobs\` for on-disk job state.
4. Creates `%APPDATA%\FracturingFog\master-logs\` for the cluster
   NDJSON log.
5. Calls `RecoverFromDisk()` to replay any in-flight jobs left over from
   a previous master process (§12).
6. Prints the bundle paths so you can hand them out:

```
cluster dev bundle:
  certs dir : C:\Users\me\AppData\Roaming\FracturingFog\cluster-certs
  ca        : ...\ca.pfx
  master pfx: ...\master.pfx
  worker pfx: ...\worker.pfx
  client pfx: ...\cluster-client.pfx
  admin  pfx: ...\admin.pfx
master listening on 127.0.0.1:47823
```

The first line of `master listening on …` is your confirmation that the
JSON-RPC listener is up. `Ctrl-C` stops the master cleanly — any
in-flight job is left on disk and resumes on next startup.

> [!NOTE]
> The cluster cert bundle lives in a **separate** directory from the
> single-server bundle (`server-certs/` vs `cluster-certs/`). This is
> deliberate: a cluster CA must never be confused with the single-server
> CA, even though both start out as self-signed dev material.

To bind the master to a routable address so other LAN hosts can reach
it:

```
FracturingFog.exe --master --bind 0.0.0.0
```

For a non-default cert directory (e.g. you minted certs in your own
PKI):

```
FracturingFog.exe --master --bind 0.0.0.0 --cluster-certs-dir D:\pki\fog-cluster
```

The full CLI is in §14.

---

## 4. The Cluster Cert Bundle

The auto-generated bundle has **five** files:

| File                  | Subject                                            | Used by             |
|-----------------------|----------------------------------------------------|---------------------|
| `ca.pfx`              | `CN=fracturingfog-cluster-ca`                      | Trust root (everyone) |
| `master.pfx`          | `CN=fracturingfog-server`                          | Master only         |
| `worker.pfx`          | `CN=fracturingfog-worker, OU=role-worker`          | Each worker         |
| `cluster-client.pfx`  | `CN=fracturingfog-client, OU=role-client`          | Each client         |
| `admin.pfx`           | `CN=fracturingfog-admin, OU=role-admin`            | The admin operator  |

The `OU=role-*` markers are the **only** thing distinguishing one cert
from another at the protocol layer. The master reads
[`CertRoleParser.FromCertificate`](../../Server/Tls/CertRole.cs) for
every presented client cert and refuses out-of-band RPC calls:

- `role=worker` may call `worker.register`, `worker.heartbeat`,
  `tile.next`, `tile.deliver`, `tile.error`. It **cannot** call
  `job.submit` or `cluster.*`.
- `role=client` may call `job.submit`, `job.status`, `job.fetch`,
  `job.cancel`. It **cannot** call worker RPCs or any `cluster.*` admin
  call. It may also call the live cluster mode calls, `live.*` (§10.1).
- `role=admin` may call everything the client can, plus `cluster.*`,
  `worker.kill`, `worker.quiesce`, `master.config.*`, `job.list`, and
  cross-user `job.cancel`.

A cert with **no** role OU resolves to `Client` (backwards-compatible
with the single-server dev bundle).

All five PFX files have **empty passwords**. On Windows the cluster-
certs directory is locked to the launching user's SID; on POSIX it is
chmod 0700. See the security trade-off note at the top of
[`CertSelfSignedHelper.cs`](../../Server/Tls/CertSelfSignedHelper.cs)
for what these ACLs do and do not protect against.

> [!WARNING]
> Empty-password PFX files are convenient for first-time LAN setup but
> are **not** suitable for any shared machine. For multi-user
> deployments mint your own bundle (§6) with PFX passwords and keep
> them in the OS credential store.

### Cert validity

The auto-generated bundle is valid for **10 years** from the day the
master first runs. The CA's `notBefore` is one day in the past to absorb
small clock skew. If you regenerate the bundle (by deleting any one of
the five files and restarting the master) every existing worker /
client / admin distribution becomes invalid; redistribute.

---

## 5. Sharing Keys Between Hosts

### 5.1 What each role needs

| Role on remote host | Files to copy from the master host           |
|---------------------|----------------------------------------------|
| Worker              | `ca.pfx` + `worker.pfx`                      |
| Client              | `ca.pfx` + `cluster-client.pfx`              |
| Admin (remote)      | `ca.pfx` + `admin.pfx`                       |

The remote host **never** needs `master.pfx` (that is the master's
identity) or any role PFX it does not play.

### 5.2 Copying the files safely

The dev bundle has no password, so the channel you use to move it is
the **only** thing keeping the keys out of an attacker's hands.
Acceptable channels:

- **Encrypted USB stick** (BitLocker To Go, FileVault, LUKS).
- **SCP / SSH** over the LAN (`scp ca.pfx worker.pfx me@tower-2:/path/`).
- **A shared folder protected by SMB-over-Kerberos**.

Channels you should **not** use:

- Plain email. Once a message is on a mail server it is forever.
- Public chat (Slack DM, Teams) — same problem.
- An unencrypted file share. Cleartext on the wire.

> [!IMPORTANT]
> Treat `ca.pfx` as sensitive. Anyone who has it can mint additional
> role certs and join the cluster. If the CA is exposed, delete the
> bundle and restart the master — five new files appear and every
> distribution must be repeated.

### 5.3 Step-by-step: adding a new worker host

On the master host:

```powershell
$src = "$env:APPDATA\FracturingFog\cluster-certs"
$dst = "\\tower-2\share\fog-keys"   # or use scp / sneakernet
Copy-Item $src\ca.pfx     $dst
Copy-Item $src\worker.pfx $dst
```

On the worker host (`tower-2`):

```powershell
$dst = "$env:APPDATA\FracturingFog\cluster-certs"
New-Item -ItemType Directory -Force $dst | Out-Null
Move-Item "\\share\fog-keys\ca.pfx"     $dst
Move-Item "\\share\fog-keys\worker.pfx" $dst
icacls $dst /inheritance:r /grant:r "$($env:USERNAME):(OI)(CI)F"
```

The `icacls` line restricts the cert directory to the launching user so
a co-resident process under a different local account cannot lift the
empty-password PFX files.

Then launch the worker — see §7.

### 5.4 Step-by-step: handing the admin role to another operator

The `admin` role is the most powerful in the cluster — it can quiesce
workers, cancel arbitrary jobs, and live-edit cluster config. Hand it
out deliberately.

1. Copy `ca.pfx` + `admin.pfx` to the operator over a trusted channel.
2. Have them place both files in their own
   `%APPDATA%\FracturingFog\cluster-certs\`.
3. From the Avalonia shell on their host, Control Center → Remote → **Cluster**.
   It asks the master on this computer first; put the master's address into the
   **Master** field.

The admin operator's actions are recorded — see §11.

---

## 6. Production PKI — Per-Role Certificates

For any deployment beyond a single-operator LAN, replace the dev bundle
with certs minted by your own CA. The master only requires that:

- The presented cert chains to the CA in `ca.pfx`.
- The cert's Subject DN includes one of
  `OU=role-worker`, `OU=role-client`, or `OU=role-admin`.

### 6.1 Mint the CA

```bash
openssl req -new -x509 -newkey rsa:4096 -nodes -days 3650 \
    -keyout ca.key -out ca.crt \
    -subj "/CN=fracturingfog-cluster-ca"

openssl pkcs12 -export \
    -inkey ca.key -in ca.crt -name "Fracturing Fog Cluster CA" \
    -out ca.pfx -passout pass:""
```

The `ca.pfx` produced this way is distributed to **every** host (as the
trust root). The `ca.key` stays on a single trusted machine — issuing
certs is the only operation that needs it.

### 6.2 Mint the master cert

```bash
openssl req -new -newkey rsa:4096 -nodes \
    -keyout master.key -out master.csr \
    -subj "/CN=fog-master.example.com"

openssl x509 -req -in master.csr \
    -CA ca.crt -CAkey ca.key -CAcreateserial \
    -out master.crt -days 365 -sha256 \
    -extfile <(printf "subjectAltName=DNS:fog-master.example.com,IP:10.0.0.42\nextendedKeyUsage=serverAuth")

openssl pkcs12 -export \
    -inkey master.key -in master.crt -certfile ca.crt \
    -name "Fracturing Fog Master" \
    -out master.pfx -passout pass:"STRONG-PASSWORD"
```

> [!NOTE]
> The master cert needs `extendedKeyUsage=serverAuth` so .NET's TLS
> stack accepts it as a server identity. The dev bundle generator sets
> this automatically; the openssl invocation above does it via the
> `-extfile` heredoc.

### 6.3 Mint a worker cert

```bash
openssl req -new -newkey rsa:4096 -nodes \
    -keyout worker-tower2.key -out worker-tower2.csr \
    -subj "/CN=tower-2/OU=role-worker"

openssl x509 -req -in worker-tower2.csr \
    -CA ca.crt -CAkey ca.key -CAcreateserial \
    -out worker-tower2.crt -days 365 -sha256 \
    -extfile <(printf "extendedKeyUsage=clientAuth")

openssl pkcs12 -export \
    -inkey worker-tower2.key -in worker-tower2.crt -certfile ca.crt \
    -name "Fracturing Fog Worker (tower-2)" \
    -out worker-tower2.pfx -passout pass:"STRONG-PASSWORD"
```

Repeat for every worker host. The **CN can be anything you find useful
for log-grepping** — typically the hostname; the OU is what gates the
RPC surface.

### 6.4 Mint a client cert

```bash
openssl req -new -newkey rsa:4096 -nodes \
    -keyout alice.key -out alice.csr \
    -subj "/CN=alice@example.com/OU=role-client"

openssl x509 -req -in alice.csr \
    -CA ca.crt -CAkey ca.key -CAcreateserial \
    -out alice.crt -days 365 -sha256 \
    -extfile <(printf "extendedKeyUsage=clientAuth")

openssl pkcs12 -export \
    -inkey alice.key -in alice.crt -certfile ca.crt \
    -name "Fracturing Fog Client (alice)" \
    -out alice.pfx -passout pass:"STRONG-PASSWORD"
```

### 6.5 Mint an admin cert

```bash
openssl req -new -newkey rsa:4096 -nodes \
    -keyout admin-alice.key -out admin-alice.csr \
    -subj "/CN=alice-admin@example.com/OU=role-admin"

openssl x509 -req -in admin-alice.csr \
    -CA ca.crt -CAkey ca.key -CAcreateserial \
    -out admin-alice.crt -days 365 -sha256 \
    -extfile <(printf "extendedKeyUsage=clientAuth")

openssl pkcs12 -export \
    -inkey admin-alice.key -in admin-alice.crt -certfile ca.crt \
    -name "Fracturing Fog Admin (alice)" \
    -out admin-alice.pfx -passout pass:"STRONG-PASSWORD"
```

### 6.6 Lay out the PFX files

The cluster code expects the cert directory to contain these five files
under their **exact** names so the bundle loader (`EnsureClusterBundle`)
recognises them:

```
<cert dir>\
    ca.pfx
    master.pfx
    worker.pfx                 # used only by --worker hosts
    cluster-client.pfx         # used only by --batch --remote callers
    admin.pfx                  # used only by the admin operator's host
```

A given host only needs the files for the roles it plays.

### 6.7 Pin worker thumbprints (optional, recommended)

`server-config.json` has an `allowedClientThumbprints` field. When
non-empty, the master refuses any presented client cert whose
SHA-1 thumbprint is not on the list, even if the chain validates. This
lets you mint many certs from one CA but only authorise a known subset
to join the cluster. The field is documented in
[Server Admin Guide §7](ServerAdmin-Guide.md#7-tls-hardening).

> [!TIP]
> If you minted a worker cert and the worker says
> `chain validation error`, double-check the OU — `OU=role-worker`
> exactly, case-insensitive, no trailing spaces. Anything else hits the
> `unrecognised role` throw in `CertRoleParser`.

---

## 7. Launching Workers

```
FracturingFog.exe --worker --master-host tower-1 --master-port 47823
```

Required:

- `--master-host` — DNS name or IP of the master.

Common options:

- `--master-port N` (default `47823`).
- `--worker-name NAME` — shows up in the table of workers. Defaults to
  the machine's hostname.
- `--max-concurrent-tiles N` — how many tiles the worker chews on at
  once. Default 1; raise for CPU-rich hosts to let SIMD parallelism
  overlap with network I/O. Above ~`Environment.ProcessorCount / 2` you
  start trading throughput for latency.
- `--preferred-tile-pixels N` — the side length the master prefers to
  cut tiles to for this worker. Default 512. Smaller = more tiles =
  finer load balancing but more overhead; larger = fewer tiles =
  better SIMD utilisation per tile.
- `--cluster-certs-dir PATH` — override the default cert location.
- `--work-dir PATH` — per-tile scratch dir (default
  `%APPDATA%\FracturingFog\worker-work`).

A successful launch prints:

```
worker 'tower-2' → tower-1:47823
```

…and then waits for the master to assign tiles. The worker stays alive
across master restarts: it reconnects + re-registers automatically.
`Ctrl-C` stops it cleanly — any tile in flight is rolled back to the
dispatcher and re-assigned to another worker.

### Workers running as a service

The worker is a long-lived process with no UI. For unattended boxes,
wrap it in:

- Windows: `nssm` or a scheduled task with "Run whether user is logged
  on or not".
- Linux: a `systemd` unit (the binary runs on .NET 10 on Linux via
  `dotnet FracturingFog.dll --worker …`).
- macOS: `launchd`.

The worker's logs go to stdout (capture them with the service manager).
A future patch will add a `--log-dir` flag mirroring the master's.

### What capabilities does a worker advertise?

On `worker.register` the worker tells the master:

| Field                   | Value                                          |
|-------------------------|------------------------------------------------|
| `WorkerName`            | `--worker-name` or hostname                    |
| `OsPlatform`            | `win` / `linux` / `macos`                      |
| `LogicalCores`          | `Environment.ProcessorCount`                   |
| `TotalRamBytes`         | `GC.GetGCMemoryInfo().TotalAvailableMemoryBytes` |
| `Gpus`                  | empty list in v1 (CPU-only tile path)          |
| `SupportedFractalTypes` | hard-coded: the classic types (Mandelbrot, BurningShip, Tricorn, Multibrot, Julia, Phoenix, Newton, Nova, BuddhaBrot) and the sub-rect families of §1.1 |
| `MaxConcurrentTiles`    | from `--max-concurrent-tiles`                  |
| `PreferredTilePixels`   | from `--preferred-tile-pixels`                 |
| `EngineBuildSha`        | `InformationalVersion` of the engine assembly  |
| `ProtocolVersion`       | `"1"`                                          |

The `EngineBuildSha` check is the load-bearing one for fidelity: the
master refuses any worker whose engine build differs from its own. This
defends against subtle pixel drift from a worker running an older or
patched binary (risk #7 in the dev plan).

---

<a id="8-admin-ui-tour"></a>
## 8. The cluster page

Control Center → **Remote** → **Cluster** shows one master, its workers and its jobs. Until
#2508 these were the windows Cluster Dashboard, Job List, Job Detail, Worker Detail and Master
Config. It needs `admin.pfx` and `ca.pfx` in `%APPDATA%\FracturingFog\cluster-certs\`; a master
makes them on its first start (§4). Without them the page says so and asks nobody.

![Control Center → Remote → Cluster: the master's state, the workers with one open, and the jobs with the tile map of one.](../Images/dialogs/remote-cluster.png)

Every state is a dot with words. Blue is well, orange is at work, grey is at rest, **yellow**
needs you. No colour stands alone, and there is no red or green: the project's author is
red/green colour-blind.

<a id="81-cluster-dashboard"></a>
### 8.1 Master

The dot says whether the master answers and how many workers are live. The tiles below it show the
live workers, the tiles in flight, the jobs that are not finished, the time between heartbeats and the
master's clock.

**Master** holds its address and port. The page asks every 5 seconds while it is on screen, and every 2 seconds
while the job you opened runs. **Pause** stops that; **Refresh** asks at once. When the master does not
answer, the last answer stays readable and the dot turns yellow.

<a id="82-worker-detail"></a>
### 8.2 Workers

| Column | Meaning |
|-------------|---------|
| Worker | Its name; the ID is in the tip |
| State | *ready*, *busy, 3 tiles*, *quiesced*, or *heartbeat late* when a worker without tiles was silent for three heartbeats |
| CPU | The load of its computer since the last heartbeat (Windows and Linux) |
| Tiles | Tiles it has now, counted by the master |
| ms/kpx | Running average of the time for 1,000 pixels |
| Heartbeat | Time since the last one. A worker sends none while it renders a tile |
| System, Threads, Memory | Of its computer |

A click on a column's title sorts by it, a second one turns the order round, a third one goes back
to the master's order. Columns that do not fit are left out; the details have everything.

A click on a worker opens its **details** beside the table, or below it in a narrow window: what it
told the master about its computer, the fractal types it renders, its build, and its last figures. There:

- **Quiesce** gives it no new tiles; it finishes those it has. **Resume** gives it tiles
  again. This is the **safe** way to take a computer out for maintenance.
- **…** → **Remove from the cluster…** takes it off the master's list, after a question. Its tiles go
  to other workers. The program on the worker's computer goes on, and registers again by itself
  a little later, as a new worker. Use it for a worker that misbehaves.

<a id="84-job-list"></a>
### 8.3 Jobs

The jobs in the master's store, newest first. The box above the table picks all jobs, those not finished, or
those in one state; the number beside it is the most the master sends (up to 500). A finished
job is deleted after the time in the master settings (§9).

<a id="83-job-detail"></a>
A click on a job opens its details: times, frames of a video, the size of the result, why it
failed, and its **tile map**. Each tile has the colour of the worker that rendered it, paler while it is
at work and dark while it waits. Rest the pointer on a tile for its number and worker.

A job is cancelled by the client that sent it (§10). The log of each job, `events.ndjson`, is in its
folder on the master (§13).

---

<a id="9-master-config-dialog"></a>
## 9. Master settings

**Master settings…** beside the master's state opens the limits that can be changed while the master runs:

| Setting | Default | Meaning |
|--------------------------------|--------:|---------|
| Jobs at once | 0 | Most jobs that are not finished. 0 = no limit. A job beyond it is refused with `queue-full`. |
| Keep results for | 60 min | Jobs that are done, failed or cancelled are deleted from the master's disk after this time. 0 = always kept. |
| Tile size | 0 | Side of a tile in pixels when neither the client nor the speed of the workers says otherwise. 0 = the usual 512. The master keeps it between 64 and 8192. |
| Client requests | 600 | Requests a minute from one client address, and how many in one burst (30). 0 = no limit. See §11. |
| Worker tile requests | 600 | How often a minute one worker may ask for a tile, and how many in one burst (30). 0 = no limit. See §11. |

The values are read from the master each time the settings open. Below them stands a list of what **Apply** would
change, each with its old and new value. **Apply** sends only those; the master uses them at once, writes
them to its `server-config.json`, and the message says where it stayed within bounds of its own.
**Reload from the master** drops your changes.

> [!TIP]
> "Jobs at once" is the operator's first line of defence against
> a flood of poster requests OOM-ing the master's merge buffer. A 32K
> poster's merge buffer is roughly 4 GB — set this conservatively for
> RAM-constrained masters.

---

## 10. Submitting Jobs as a Client

A client adds the master's `host:port` as a connection in Control Center → **Remote** and uses the **cluster-client.pfx** cert. From the user's
perspective it behaves identically to the single-server path
([Client / Server Guide](ClientServer-UserGuide.md) §3).

The protocol difference is hidden inside `FFClientConnection`:

1. The client sends `job.submit` with the same `RenderRequestDto` it
   would have sent to a single server. The master returns a `JobId`
   immediately (no bytes).
2. The client polls `job.status(jobId)` until `JobState == "ready"` or
   `"failed"`.
3. On success, the client calls `job.fetch(jobId)` and the master
   streams the merged artifact back over the same TLS socket.
4. On cancel, the client (or an admin) calls `job.cancel(jobId)`.

The poll cadence is 1 Hz — well below the per-call rate limit (§11) so
a normal render session never gets throttled.

### Batch mode against a cluster

```
FracturingFog.exe --batch --remote ^
    --connection fog-cluster ^
    --region "Seahorse Valley" --width 7680 --height 4320 ^
    --out C:\renders\seahorse.png
```

is identical to the single-server batch path. The saved connection
named `fog-cluster` points at the master's address and uses
`cluster-client.pfx`.

### 10.1 Live cluster mode (#2200)

The job path above is built for renders you wait for: submit, poll once
a second, fetch the merged picture. Live cluster mode is for the frame
on screen. When it is on, the live view hands its heavy frames to the
cluster: this machine renders its share of the tiles, the workers render
the rest, and each tile is drawn the moment it lands (over the quick
preview the view always shows first).

**Setup.** Start a master and at least one worker as in §3 and §7. Open
Control Center → **Remote**, choose the saved connection
for the master (unlock the master password first if its cert password is
sealed), and tick **Use the chosen connection's cluster for the live view** in
the **Live Cluster** block. **Frames slower than** (default 300 ms)
sets the threshold. The block's status line, and the status bar, report
each cluster frame: its time against this machine's own, the workers in
use, and each worker's tiles and milliseconds a tile. Live cluster mode
is for this session only: it is off again the next time Fracturing Fog
starts.

**Which frames go to the cluster.** A frame goes only when all of these
hold, so a cheap frame never touches the network:

- live cluster mode is on and a worker is connected to the master;
- this machine's last full frame with the same family, size and
  iteration cap took longer than the threshold;
- that frame ran on this machine's CPU (the cluster renders on CPUs, so a
  frame this machine renders on its GPU stays here);
- the family splits into exact tiles (§1.1: the physics families, such as
  the Henon-Heiles, three-body, spinning-binary and Mixmaster basins, the
  black-hole views and the mirror spheres), and the view uses no setting
  that reads neighbouring pixels (Relief 3D, adaptive histogram
  equalisation, stereo, a turned view and the others §1.1 lists);
- the cluster has not been measured slower than this machine for this
  view.

**Never slower than this machine.** A cluster frame that takes longer
than this machine's own time twice in a row parks the cluster for that
view's settings for 30 seconds. No worker connected, or a lost
connection, parks it for 10 seconds; the frame in hand finishes here.
This machine's share follows the measured speeds: it keeps about its
fraction of the cluster's tiles a second. When it runs out of its own
tiles it takes back tiles no worker has claimed yet, renders any tile a
worker failed, and finally renders the tiles still in a worker's hands
as well; whichever copy lands first is drawn (the "backup tasks" of
MapReduce, Dean and Ghemawat, OSDI 2004; see the
[bibliography](../Resources-Bibliography.md#dean-ghemawat-2004)). A slow, hung or lost worker
therefore never holds a frame up longer than this machine needs for the
tiles it held.

**A frame that is superseded.** A pan, zoom or settings change cancels
the frame: the master drops its queued tiles at once, a tile a worker is
already rendering is refused when it lands (so no worker spends more
than one tile's time on a dropped frame), and no tile of the old frame
is ever drawn. If this machine stops polling (it closed or lost its
connection), the master drops the frame after 3 seconds.

**Same pixels.** The workers and this machine render every tile through
the same worker code from one request (the view captured as an inline
region, plus the theme on screen), and the exact tiles of §1.1 make the
merged frame equal to the same frame rendered in one piece. The cluster
frame is a final frame: it uses the same arithmetic as a saved image of
the view.

**Limits.**

- Mandelbrot and the other classic families do not use live cluster
  mode yet: their tiles do not split exactly (the deep-zoom reference
  orbit is per tile). The job path (§10) still tiles them. Tracked in
  #2336.
- The animation look-ahead cache (App Settings) renders on this machine
  only (#2337).
- User-authored equation, sandbox and bulb code never renders on a
  cluster (the server refuses it).
- Live frames are queued ahead of batch tiles, so a batch job on the same
  cluster slows down while the live view is busy.

Under the hood the client uses four calls the job path does not:
`live.submit` (plan the frame; the client names the tiles it keeps),
`live.poll` (tiles delivered since the last poll, as raw pixels),
`live.take` (take back unclaimed tiles) and `live.cancel`.

To time the live path without a cluster, run
`FracturingFog.com --liveclusterprobe 1280 720 2` from a Release build:
it starts a coordinator and two workers inside one process, renders a
Hénon–Heiles frame here and through the live calls, and checks that the
merged frame equals the frame in one piece. Its workers share this
machine's cores and no network, so its speed-up says little about
separate machines; for those, read the Remote Render form's status line.

---

## 11. Rate Limits + Admin Audit Log

D-6c layered a per-role token-bucket limiter on top of the existing
per-IP TCP-accept limiter. The defaults are tight enough to catch a
runaway loop but invisible under normal use.

### 11.1 Client-role limiter

Keyed by the caller's IP. Caps dispatched calls per minute inside an
authenticated session. Defaults:

| Field                  | Default | Meaning |
|------------------------|--------:|---------|
| `clientCallPerMinute`  | 600     | Sustained 10 calls/sec per IP. 0 disables. |
| `clientCallBurst`      | 30      | Standing token allowance. |

Refusals reply with the `rate-limited` error code (distinct from
`busy`, which means "queue full"). A refused client should back off ~5
seconds before retrying.

`server.status` bypasses the limiter — uptime probes will not get
throttled.

`live.poll` and `live.take` (live cluster mode, §10.1) bypass it too: a
live frame polls several times a second while it is open. `live.submit`,
which opens a frame, is counted, so the frames themselves stay bounded.

### 11.2 Worker-role limiter

Keyed by the worker's cert thumbprint. Caps only `tile.next` long-poll
calls; other worker methods (`heartbeat`, `deliver`, `error`,
`register`) bypass — their volume is already bounded by cadence or by
the dispatcher's tile supply.

| Field                       | Default | Meaning |
|-----------------------------|--------:|---------|
| `workerTileNextPerMinute`   | 600     | Sustained 10 calls/sec per worker. 0 disables. |
| `workerTileNextBurst`       | 30      | Standing token allowance. |

A worker that gets `rate-limited` on `tile.next` should treat it
identically to a `wait-again` reply — back off and retry.

### 11.3 Admin role

Never rate-limited. Every `cluster.*` method called by an admin cert is
recorded in the cluster log as a `kind:"admin-call"` event so the
"unlimited" surface stays accountable:

```
{"ts":"2026-06-28T18:42:11Z","kind":"admin-call",
 "method":"cluster.config.set","thumb":"3a7b1c…"}
```

The log is in `%APPDATA%\FracturingFog\master-logs\cluster.ndjson`.

### 11.4 Editing the knobs

The rate-limit fields are persisted in `server-config.json` and read at
master startup. To change them:

1. Stop the master (`Ctrl-C` or kill).
2. Edit `%APPDATA%\FracturingFog\server-config.json`. The four cluster
   rate-limit fields are at the top of the file alongside the
   single-server `rateLimitPerMinute` / `rateLimitBurst`.
3. Restart the master.

Or change them while the master runs, in the master settings (§9).

---

## 12. Crash Recovery

D-6a added **image-job replay** to the master. On `--master` startup,
`ClusterCoordinator.RecoverFromDisk()` walks
`%APPDATA%\FracturingFog\master\jobs\` and:

- Replays every on-disk tile of every non-terminal image job back into a
  freshly-instantiated `ArtifactMerger`.
- Re-enqueues every missing tile under its original tile id, so the
  dispatcher hands them out to whatever workers connect first.
- Finalises any job whose tiles were all on disk already (e.g. the
  master crashed during merge).
- Flips video + slideshow jobs to `failed` with reason
  `master-restart` (their streaming pipelines aren't replayable in v1).

The recovery line prints on startup:

```
recovery: considered=4 resumedImage=3 failedUnsupported=1 failed=0
```

If the count is non-zero you'll also see the resumed jobs in the
table of jobs (§8.3) with their original ID.

### A worker lost mid-render

If a worker's connection closes while it holds tiles (the worker
crashed, its machine slept, the network dropped), the master hands those
tiles back to the queue and another worker renders them, so the job
still finishes. The cluster log records a `tile-reclaimed` event for
each one.

- A reclaim counts as one of the tile's attempts. A tile that keeps
  killing workers fails its job after the retry budget instead of
  looping forever.
- If the lost worker reconnects and delivers the tile anyway, the first
  delivery wins and any later copy is ignored. At worst, a tile renders
  twice.
- Only a closed connection triggers this. A worker that is still
  connected but slow keeps its tiles; the last-10 % work-stealing covers
  stragglers.

### What is *not* recovered

- **In-flight video renders** — the streaming ffmpeg ingest path is
  rebuilt at submit time, not on disk. A video job that was rendering
  when the master died goes straight to `failed`.
- **In-flight slideshow renders** — same reason. The per-slide PNGs
  are on disk, but the slide manifest's finaliser is one step past the
  per-slide store.
- **Worker tile output that was in the middle of being written** — the
  PNG/RGBA sniff in `ClusterCoordinator.TryResumeImageJob` is
  corruption-tolerant; a half-written `.bin` is dropped from the done
  set and the tile is re-enqueued for re-rendering.

The fail-on-restart fallback also fires if the master encounters any
unhandled exception during the resume walk — better to fail the job
explicitly than to silently leave it in a stuck state.

---

## 13. Logs, Metrics, and Troubleshooting

### 13.1 Where to look

| File / Dir                                                    | What lives there |
|---------------------------------------------------------------|------------------|
| `%APPDATA%\FracturingFog\master-logs\cluster.ndjson`          | Cluster events: job lifecycle, worker register/heartbeat/lost, admin-call audit, tile delivery + retry, ref-orbit attach/fail. |
| `%APPDATA%\FracturingFog\server-logs\*.log`                   | One file per accepted session (single-server lineage; still emitted by the master's underlying `FFServer`). |
| `%APPDATA%\FracturingFog\master\jobs\<jobid>\request.json`    | Original `RenderRequestDto` as submitted. |
| `%APPDATA%\FracturingFog\master\jobs\<jobid>\plan.json`       | Tile list + per-tile dispatch history. |
| `%APPDATA%\FracturingFog\master\jobs\<jobid>\status.json`     | Current persisted `JobStatusDto`. |
| `%APPDATA%\FracturingFog\master\jobs\<jobid>\events.ndjson`   | Per-job event log: state transitions, tile arrivals, retries, worker swaps. |
| `%APPDATA%\FracturingFog\master\jobs\<jobid>\tiles\*.bin`     | Raw tile output as delivered by workers (PNG or BGRA). |
| `%APPDATA%\FracturingFog\master\jobs\<jobid>\artifact.<ext>`  | Final merged output. |
| `%APPDATA%\FracturingFog\worker-work\`                        | Per-tile scratch on the worker side. |

The `events.ndjson` per-job file is the single most useful artifact for
"why is this job stuck?" — it has timestamps for every tile dispatch,
delivery, retry, and the final merge.

### 13.2 Common errors

| Error             | Where you see it                | Likely cause |
|-------------------|---------------------------------|--------------|
| `forbidden-fractal` | client | Preset asks for UserEquation / Sandbox / UserBulb. Pick a built-in family. |
| `queue-full`      | client | `clusterMaxJobs` cap hit. Wait for in-flight jobs to drain or raise the cap. |
| `rate-limited`    | client / worker | Per-role bucket exhausted. Back off; retune §11 if legitimate. |
| `chain validation error` | worker dial-out / client dial-out | Cert does not chain to the configured CA, or the CN/SAN mismatches. Check the OU + the DN. |
| `unrecognised role 'X'`  | master log on TLS handshake | A presented client cert has `OU=role-X` for an unknown `X`. Fix the cert. |
| `master-restart`  | job `failReason` | The master died during a video/slideshow render. Resubmit; in v1 only image jobs auto-resume. |
| `worker engine SHA mismatch` | master log on `worker.register` | The worker is a different build of the engine than the master. Update the worker binary. |
| `tile-deadline`   | tile retry | The worker held a tile too long. Reassigned to another worker; happens once and you see no failure. Repeated occurrences mean the worker is overcommitted — lower `--max-concurrent-tiles`. |
| `worker-disappeared` | tile retry | Heartbeat timeout. Master assumes the worker is dead and reassigns its in-flight tiles. |

### 13.3 Diagnostics walkthrough — "my 4-worker cluster is rendering at 1-worker speed"

1. Open Control Center → Remote → **Cluster**. Count the *live workers* — if three are
   missing or late, you have a connectivity problem (firewall, master rebound to
   loopback after restart, etc.). Fix that first.
2. If all four are live, check the **CPU** column. A worker at 0–5 %
   while a job is in flight is starved — either its `tile.next` is
   getting `rate-limited`, or its `engine SHA mismatch` rejected it
   without an obvious banner.
3. Click the running job. Its tile map should be a roughly
   even spread of colours across the four workers; if one colour
   dominates, the planner ran before the others registered. Cancel and
   resubmit.
4. The **events.ndjson** has timestamps. Compute the median
   `tile-delivered` interval — if it's >1 s the tiles are too big and
   you have low effective parallelism. Lower `clusterTileTargetPixels`
   (**Tile size** in the master settings, §9) to 256 or 384 and resubmit.

### 13.4 Self-tests built into the binary

```
FracturingFog.exe --cluster-parity
FracturingFog.exe --cluster-scale --mode image --workers 4
FracturingFog.exe --cluster-video-parity
```

The first asserts byte-for-byte pixel parity between a single-worker
and an N-worker render of the same input — useful for confirming a new
worker host produces identical output.

The second is the scale harness behind the D-3 exit criteria — it
reports walltime and speedup vs. a single-worker baseline. `--fractal`
picks the fractal type (#2199: a physics family runs as exact sub-rect
tiles). All its workers run in one process on one machine, and a
physics frame already uses every core, so expect little speedup there:
the gain comes from adding machines.

The third checks per-frame PNG SHA-256 + ffprobe stream parity for
video renders (D-4d's load-bearing fidelity guard).

---

## 14. CLI Reference

### Master

```
FracturingFog.exe --master [options]
```

| Flag                    | Default                                              | Meaning |
|-------------------------|------------------------------------------------------|---------|
| `--bind ADDR`           | `127.0.0.1`                                          | Listen interface. `0.0.0.0` exposes to LAN. |
| `--port N`              | `47823`                                              | TCP port. |
| `--cluster-certs-dir P` | `%APPDATA%\FracturingFog\cluster-certs`              | Override cert bundle dir. |
| `--log-dir P`           | `%APPDATA%\FracturingFog\server-logs`                | Per-session log dir (single-server lineage). |
| `--work-dir P`          | `%APPDATA%\FracturingFog\server-work`                | Master scratch dir. |
| `--jobs-dir P`          | `%APPDATA%\FracturingFog\master\jobs`                | On-disk job state root. |

### Worker

```
FracturingFog.exe --worker --master-host HOST [options]
```

| Flag                          | Default                                  | Meaning |
|-------------------------------|------------------------------------------|---------|
| `--master-host HOST`          | (required)                               | Master DNS name or IP. |
| `--master-port N`             | `47823`                                  | Master port. |
| `--cluster-certs-dir P`       | `%APPDATA%\FracturingFog\cluster-certs`  | Override cert bundle dir. |
| `--work-dir P`                | `%APPDATA%\FracturingFog\worker-work`    | Per-tile scratch dir. |
| `--worker-name NAME`          | `MachineName`                            | Display name in the table of workers. |
| `--max-concurrent-tiles N`    | `1`                                      | Tiles in flight per worker. |
| `--preferred-tile-pixels N`   | `512`                                    | Preferred tile side length. |

### Self-tests

| Flag                       | Purpose |
|----------------------------|---------|
| `--cluster-parity`         | Single-worker vs. N-worker pixel parity (image). |
| `--cluster-video-parity`   | Per-frame PNG SHA-256 + ffprobe + framemd5 parity (video). |
| `--cluster-scale --mode image|video --workers N` | Walltime + speedup vs. baseline. |

---

## 15. Config File Reference

The `server-config.json` keys that govern cluster behaviour:

```json
{
  "port": 47823,
  "bindAddress": "0.0.0.0",
  "rateLimitPerMinute": 30,
  "rateLimitBurst": 10,

  "clientCallPerMinute": 600,
  "clientCallBurst": 30,
  "workerTileNextPerMinute": 600,
  "workerTileNextBurst": 30,

  "clusterMaxJobs": 4,
  "clusterArtifactRetentionMinutes": 60,
  "clusterTileTargetPixels": 0,

  "requireTls13": true,
  "revocationCheckMode": "none",
  "allowedClientThumbprints": [
    "3A:7B:1C:..."
  ]
}
```

The single-server fields (`maxMinutes`, `allowOverride`, `queueDepth`,
`maxConcurrentConnections`, etc.) also apply when the master is running
— it is, after all, an `FFServer` underneath.

`clusterMaxJobs`, `clusterArtifactRetentionMinutes`,
`clusterTileTargetPixels` and the four cluster rate limits can be changed
while the master runs, in the master settings (§9); **Apply** also writes
them to this file, so they survive a restart.

---

## 16. File Locations

| File / Dir                                                  | Purpose |
|-------------------------------------------------------------|---------|
| `%APPDATA%\FracturingFog\cluster-certs\`                    | Cluster cert bundle (ca / master / worker / cluster-client / admin). |
| `%APPDATA%\FracturingFog\server-config.json`                | Single source of truth for master + single-server config. |
| `%APPDATA%\FracturingFog\master\jobs\<jobid>\`              | Per-job state (request / plan / status / events / tiles / artifact). |
| `%APPDATA%\FracturingFog\master-logs\cluster.ndjson`        | Cluster event log (admin audit, registrations, tile arrivals). |
| `%APPDATA%\FracturingFog\server-logs\*.log`                 | Per-session log files (one per accepted TLS session). |
| `%APPDATA%\FracturingFog\worker-work\`                      | Per-tile scratch on each worker host. |

---

## 17. See Also

- [Client / Server Guide](ClientServer-UserGuide.md) — single-server
  mode, connections, render presets, batch mode.
- [Server Admin Guide](ServerAdmin-Guide.md) — TLS hardening,
  per-IP rate limiting, payload validators, stale-work sweep, status-
  bar indicator. The cluster master inherits every knob there.
- [Avalonia User Guide](Avalonia-UserGuide.md) — UX walkthrough of the
  Control Center, Client + Server admin dialogs.
- [Distributed Rendering Development Plan](../Technical/DistributedRendering-DevelopmentPlan.md)
  — design rationale, wire protocol, sharding strategy, risk register.
- D-6 Session Notes (not published in the repository) — the
  hardening + polish phase that produced this guide.

---

*Distributed Rendering User Guide · Fracturing Fog · © 2026*
