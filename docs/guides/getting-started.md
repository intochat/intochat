# Getting Started

Run **IntoChat** locally from a clone of `intochat/intochat`.

---

## 1. Prerequisites

- **.NET 11 SDK** pinned in [global.json](../../global.json) (`11.0.100`).
- **Optional:** [Ollama](https://ollama.com) for local models, **Flutter `3.47+`** when building the native desktop UI (`ui/`) from source, and **Docker/Podman** only if you opt into `DevContainer` coding slots or containerized services. Default desktop boot is **100% Dockerless** (see [ADR-0002](../adr/0002-dockerless-desktop-default.md)).

---

## 2. Quick Start

Run from the repository root:

```bash
dotnet run intochat.cs preflight   # Verify SDK, ports, disk, and local readiness
dotnet run intochat.cs             # Boot IntoChat.OS directly (default local profile)
dotnet run intochat.cs --aspire    # Optional: launch via Aspire Software Projector + OTLP dashboard
dotnet run intochat.cs headless    # Headless kernel + /mcp without Flutter shell
```

Additional CLI profiles include `reset` (clears local checkout state after confirmation), `package-os`, `boot-vm`, `verify-os-iso`, and `test-mesh-vms` for Sovereign OS image builds.

---

## 3. Key Configuration (`IntoChatOS:Software:<owner>:<name>`)

- **Local State:** Stored under `~/.intochat` (override with `IntoChatOS:Home`).
- **Topology:** `IntoChatOS:Topology` (`local`, `local+cloud`, or `cloud`; default `local`).
- **Software Options:** Every `ISoftware` package binds strictly to `IntoChatOS:Software:<owner>:<name>` (env: `IntoChatOS__Software__<owner>__<name>__*`).
- **Ports & Public URL:** Kernel serves the shell on `:5080` and MCP (`/mcp`, `/brains/{brainId}/mcp`) on `:5081` by default (`IntoChatOS:Http:UiPort`, `IntoChatOS:Http:McpPort`). Set `IntoChatOS:PublicUrl` when exposing invite links on a public domain.

---

## 4. Next Steps

- [Product Vision](../../VISION.md) · [Documentation Index](../README.md)
- [Autonomous Development Workflow](development-workflow.md) · [Contributing](../../CONTRIBUTING.md)
