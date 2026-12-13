---
id: guide/server-admin
title: Server Admin
aliases: [ServerAdminText, Server Admin]
category: guide/client-server
contexts: [form.server-admin]
related: [User/ServerAdmin-Guide.md]
types: []
---

# Server Admin

## Server Admin Dialog

The Server Admin dialog is the in-shell control surface for the
LOCAL FracturingFog render server — the headless --server worker
that accepts mTLS-protected render jobs from a client (this
program in --batch --remote mode, or another shell's Client
dialog).

Open via:  Floating Menu → "Server…" button.

The dialog manages only the local server. To control a server on
a different host, run the admin tool on that host (or use SSH +
the CLI flags below).

## Sections

```text
  Status            uptime · in-flight job count · completed count
                    · last error · current bind / port · active
                    queue depth.

  Lifecycle         Start · Restart · Kill buttons spawn or
                    terminate a local `FracturingFog --server`
                    child process. Restart applies pending config
                    edits and re-launches.

  Bind / Port       Network interface to bind (default 127.0.0.1
                    — loopback only). Set to 0.0.0.0 to accept
                    LAN connections. Port defaults to 47823.

  Limits            Max minutes / job (default 240) · Allow
                    client to override timeout · Queue depth
                    (default 1) · Max concurrent TLS sessions
                    (default 32) · 64-megapixel pixel ceiling.

  Rate limit        Per-IP accepted-connection rate (default
                    off) + burst allowance. Closes flood attacks
                    fast without harming legitimate retries.

  TLS hardening     Require TLS 1.3 only · Revocation policy
                    (none / online / offline) · Allowed client
                    cert thumbprints (pinning — empty = chain
                    trust alone).

  Paths             Server cert PFX path · Client CA PFX path ·
                    Cert directory override · Log dir · Work dir.

  Stale sweep       Work-dir auto-purge age (default 1 h);
                    leftover job-* dirs from a crash get deleted
                    on next startup.

Apply rewrites %APPDATA%\FracturingFog\server-config.json and
signals the running server to soft-restart on the next idle
window. Cancel discards edits in memory only.
```

## Status-bar indicator

The main window's status bar shows a coloured ● Server pill on
the right edge:

```text
  ● Server  (green)   Local server is up + listening on the
                      configured port.
  ● Server  (grey)    Local server is down.
  ● Server  (red)     Local server reported an error or is
                      unreachable through the management socket.
```

Hover for the last error string.

## Self-signed cert bundle

```text
The first `--server` run with no explicit cert paths generates a
fresh bundle in the configured cert directory:

  ca.pfx       Trust root (give the same one to every client).
  server.pfx   Server identity cert.
  client.pfx   Default client identity cert (copy to each client).
```

Dev certs are convenient for loopback and small LAN deployments.
For production:

```text
  1. Issue per-user client certs from your own CA / corporate PKI.
  2. Drop the server.pfx + ca.pfx into a folder.
  3. Set Cert dir override OR Server cert PFX path + Client CA
     PFX path explicitly.
  4. Optionally enable cert pinning via Allowed client thumbprints.
  5. Optionally require TLS 1.3.
  6. Optionally set Revocation policy to "online".

See Docs\ServerAdmin-Guide.md for a deployment walkthrough.
```

## Client dialog

The Client dialog (Floating Menu → "Client…") drives a remote
server. See the Client / Server tab for the full walkthrough.

## See also

- [ServerAdmin Guide](../../User/ServerAdmin-Guide.md)
