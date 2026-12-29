# Hosting, Aspire Projection & Deployment

- **Related:** [getting-started.md](getting-started.md) · [isolation-and-custody.md](../specs/isolation-and-custody.md) · [ADR-0007](../adr/0007-open-core-cloud-boundary.md)

---

## 1. Local & Server Orchestration (`tools/IntoChat.Aspire`)

`tools/IntoChat.Aspire` hosts **`AspireSoftwareProjector`**, projecting the active `ISoftware` graph into a `.NET Aspire` topology with OTLP telemetry when launched via `dotnet run intochat.cs --aspire`.

- **Desktop Default (Dockerless):** Uses embedded SQLite WAL (`software/sqlite/sqlite`) or embedded PostgreSQL 17 (`software/postgres/postgres`), `relatedb/relate`, and native/WASM `ArtCraft` studios.
- **Server / Cluster Mode:** Runs `os/IntoChat.Kernel` (`ghcr.io/intochat/os`) with PostgreSQL, optional `Qdrant` / `LiveKit`, and `IntoChatOS__Topology=cloud`.

---

## 2. Out-of-Process Sandbox Execution Modes (`os/IntoChat.Sandbox`)

`os/IntoChat.Sandbox` supports three deployment postures without requiring expensive dedicated session pools:
1. **In-Bundle Child Process (Default Desktop & Unified Container):** Spawned as an environment-scrubbed, parent-death-bound child process communicating over IPC with zero network sockets.
2. **Isolated Container (`os/IntoChat.Sandbox/Dockerfile`):** Dedicated internal-ingress container (`--read-only`, `--cap-drop=ALL`, `no-new-privileges`) when physical container isolation is desired in cloud deployments.
3. **Bare-Metal Sovereign OS:** Confined via `bubblewrap` (`--unshare-all`, `--unshare-net`, `--cap-drop ALL`) and `seccomp-bpf` alongside networkless GPU namespaces (`intochat-gpu-ns`).

---

## 3. Configuration & Environment Grammar

All software configuration binds strictly to `IntoChatOS:Software:<owner>:<name>` (environment variables: `IntoChatOS__Software__<owner>__<name>__*`). Plaintext secrets are never passed in untrusted environment variables; custody is managed by Ring-0 `os/IntoChat.OS` (`hanzhad/pin-vault`) and `SlotProxyAuthBridge`.

---

## 4. SDK Package Distribution (GitHub Packages)

`.github/workflows/_release-packages.yaml` builds `os/IntoChat.Kernel`, packs `DigitalBrain*` and `IntoChat` / `IntoChat.Sdk.*` NuGet packages, attaches `.nupkg` artifacts to GitHub Releases, and publishes to **GitHub Packages** (`https://nuget.pkg.github.com/intochat/index.json`) for consumption by private `intochat/cloud` and external `ISoftware` authors.
