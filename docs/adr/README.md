# Architecture Decision Records (ADRs)

Settled architectural decisions for **IntoChat**. Autonomous coding agents (**Antigravity** and **Stitch Loop**) MUST check this index before proposing architectural changes so previously rejected approaches are never re-introduced.

| ADR | Decision | Status |
| :---: | :--- | :---: |
| [0001](0001-frozen-digitalbrain-kernel.md) | Keep `framework/src/DigitalBrain` frozen at 11 files / 307 LOC / 0 NuGet deps | Accepted |
| [0002](0002-dockerless-desktop-default.md) | Boot desktop Dockerless by default (SQLite WAL + embedded `RelateDB` + local vector slab) | Accepted |
| [0003](0003-host-os-native-shell.md) | Use `HostOsShellMode` native OS windows on Win/macOS/Linux; reserve `LiveDesktopShell` for `PID 1` & Web | Accepted |
| [0004](0004-neuron-first-sdui.md) | Enforce Neuron-First SDUI (`Screen<TState>` → `NeuronWindowScreen` → `IcViewHost`) | Accepted |
| [0005](0005-passenger-ide-over-roslyn.md) | Use Passenger IDE MCP for semantic C# tooling instead of maintaining custom `IntoChat.Roslyn` | Accepted |
| [0006](0006-single-node-orleans-micro-silo.md) | Run one Orleans micro-silo per device; permanently forbid WAN multi-silo Orleans clustering | Accepted |
| [0007](0007-open-core-cloud-boundary.md) | Keep `intochat/intochat` MIT (publishing SDKs via GitHub Packages) and `intochat/cloud` private | Accepted |
| [0008](0008-zero-markup-byo-ai-cut-opencode.md) | Ship zero-markup BYO AI CLIs + local `Ollama`; cut redundant `OpenCode` provider | Accepted |
| [0009](0009-iroh-native-mesh-transport.md) | Use Iroh QUIC through `native/intochat_net` as the only mesh transport; one tunnel to the kernel, access decided at the far end | Accepted |

Use [docs/_templates/adr-template.md](../_templates/adr-template.md) and `.github/ISSUE_TEMPLATE/research-rfc.yml` to propose new ADRs.
