<p align="center">
  <img src="docs/assets/ic-mark.svg" alt="IntoChat" width="68" height="68" />
</p>
<h1 align="center">IntoChat</h1>
<h3 align="center">
  All your software, skills, and private memory inside chat.
</h3>
<p align="center">
  A local-first desktop and web workspace for <strong>Windows, macOS, and Linux</strong> where external tools, databases, creative studios, and your personal memory run as composable <code>ISoftware</code> packages on <strong>IntoChat.OS</strong>.
</p>

<p align="center">
  <a href="https://github.com/intochat/intochat/actions/workflows/ci.yaml"><img src="https://github.com/intochat/intochat/actions/workflows/ci.yaml/badge.svg" alt="CI" /></a>
  <a href="LICENSE"><img src="https://img.shields.io/github/license/intochat/intochat" alt="MIT License" /></a>
  <a href="https://github.com/intochat/intochat/releases/latest"><img src="https://img.shields.io/badge/Desktop-Windows_%C2%B7_macOS_%C2%B7_Linux-0EA5E9" alt="Desktop Platforms" /></a>
</p>

<p align="center">
  <a href="#quick-start"><strong>Quick Start</strong></a> &nbsp;·&nbsp;
  <a href="#what-you-see-on-screen"><strong>Workspace</strong></a> &nbsp;·&nbsp;
  <a href="#how-intochat-works-under-the-hood"><strong>Architecture</strong></a> &nbsp;·&nbsp;
  <a href="#developer-workflow"><strong>Build Software</strong></a> &nbsp;·&nbsp;
  <a href="VISION.md"><strong>Vision</strong></a> &nbsp;·&nbsp;
  <a href="docs/README.md"><strong>Docs</strong></a> &nbsp;·&nbsp;
  <a href="CONTRIBUTING.md"><strong>Contributing</strong></a>
</p>

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/assets/intochat-hero-dark.svg" />
    <source media="(prefers-color-scheme: light)" srcset="docs/assets/intochat-hero-light.svg" />
    <img src="docs/assets/intochat-hero-dark.svg" alt="IntoChat — Chat Workspace, Private Memory, and Built-In Tools" width="100%" />
  </picture>
</p>

---

## What You See on Screen

IntoChat opens as a chat-first desktop or web window (`software/intochat/ui`, rendered by `ui/` over the Flutter toolchain `software/flutter/flutter`) with a conversation pane on one side and an interactive canvas dock on the other. When you or the **Assistant** (`software/intochat/assistant`) open a tool—such as Tasks, GridCraft, Data Studio, Markdraw, or Calculator—its declarative `IntoChat.UI` screen (`SoftwareScreenSpec` / `SoftwareAppPackage`) renders in that split-pane dock while staying live-bound to chat signals.

- **Bring Your Own AI Providers + Local Models**: Connect your existing **Claude**, **Codex**, **Gemini**, or **OpenRouter** credentials, or run offline with local **Ollama** models.
- **Swappable State & Private Memory**: Local state runs out of the box on embedded SQLite (`software/sqlite/sqlite`) or native embedded PostgreSQL 17 (`software/postgres/postgres`) alongside the `RelateDB` property graph (`software/relatedb/relate`), with optional sovereign device-to-device sync (`software/intochat/mesh`).
- **Hardware-Backed Secret Custody**: API keys, Git tokens, and signing keys stay inside `hanzhad/pin-vault` and the `IntoChat.OS` custody supervisor. Sandboxed software, MCP tools, and containers never receive raw secrets; outbound requests pass through `SlotProxyAuthBridge`, which injects credentials only for allowlisted TLS SNI hostnames.
- **Everything Is `ISoftware`**: First-party apps (`intochat/chat`, `intochat/assistant`, `intochat/memory`, `intochat/calls`, `intochat/tasks`, `intochat/marketplace`, `intochat/settings`, `intochat/ui`), storage providers (`sqlite/sqlite`, `postgres/postgres`, `relatedb/relate`), creative studios (`artcraft/gridcraft`, `artcraft/figcraft`, `artcraft/photocraft`, `artcraft/filmcraft`), and developer toolchains (`zaneris/passenger`, `flutter/flutter`, `hanzhad/devcontainers`) all share one `ISoftware` model under `software/<owner>/<name>/`.

---

## Quick Start

Requires the **.NET 11 Preview SDK** pinned in [`global.json`](global.json) (plus optional [Ollama](https://ollama.com) for local models and [Flutter 3.x](https://flutter.dev) if building the native desktop UI from source):

```bash
git clone https://github.com/intochat/intochat.git
cd intochat

dotnet run intochat.cs preflight   # Check SDK, ports, and local readiness
dotnet run intochat.cs             # Boot IntoChat.OS directly
dotnet run intochat.cs --aspire    # Optional: launch via Aspire Software Projector + OTLP dashboard
```

---

## How IntoChat Works Under the Hood

### Turn & Signal Routing (`DigitalBrain`)

Under the UI, `IntoChat.OS` hosts **`DigitalBrain`** (`framework/src/DigitalBrain`, 11 files, 307 LOC). `DigitalBrain.Engine` compiles active `WeightedSynapse` routes into a Compressed Sparse Row (CSR) lookup table ("membrane") for `O(out-degree)` signal routing without reflection:

1. **Direct Synapse Route (Deterministic, 0 LLM Tokens)**: Every user action, call event, or UI event enters `DigitalBrain` as a typed `Signal`. When a pinned or high-weight `WeightedSynapse` matches above threshold (and is not blocked by a negative-weight inhibitory synapse), `DigitalBrain` dispatches directly to the target `ISoftware` neuron without invoking an LLM.
2. **LLM + MCP Turn Route**: When a message requires open-ended reasoning, the Turn Engine invokes the configured AI provider, exposing only the MCP tools and `[NeuronAlias]` capability ports permitted in that context and ranked by active `WeightedSynapse` weights (`BaseWeight + PersonalDelta`).
3. **Reactive Signal Emission**: Completed turns and tool actions emit follow-up `Signal` records (such as `TurnCompleted` or `SpeechTranscribed`), triggering downstream reactive software (such as `intochat/memory` 90-second windowed extraction) asynchronously behind a `MaxHopCount = 16` circuit breaker.

### 5-Layer Software-First Repository Topology

```text
intochat.cs                        # Canonical CLI launcher (boots os/IntoChat.OS; --aspire optional)

framework/src/                     # Layer 1 — Frozen cognitive runtime (5 projects)
├── DigitalBrain                   # 11 files, 307 LOC: IBrain, INeuron, ISynapse, Signal, Impulse
├── DigitalBrain.Engine            # CSR membrane, WeightedSynapse, CausalStdpRule, KnowledgeMerger
├── DigitalBrain.Runtime.Orleans   # OrleansBrain, BrainGraphGrain, IBrainPersistenceStore
├── DigitalBrain.Analyzers         # Compile-time analyzer rules (DB0003, DB0050)
└── DigitalBrain.Testing           # TestBrainHost, BrainReplayTester

sdk/                               # Layer 2 — Public Software Development Kit (IntoChat.SDK)
├── IntoChat                       # ISoftware, ISoftwareContext, SoftwareDescriptor, universal Capabilities/*
├── IntoChat.Sdk.Wire              # Shared AOT-safe wire & cryptographically signed SoftwareAllowanceToken contracts
├── IntoChat.UI                    # Screen<TState>, View, Kit, stateless Nodes, UIVocabulary protocol
├── IntoChat.Generators            # CompiledSoftwareCatalog & neuron proxy source generators + IC0100 analyzer
├── IntoChat.Sdk.Testing           # TestOS.BootAsync<TSoftware...>() deterministic in-memory test harness
└── IntoChat.Client                # External CLI / IPC IBrain client

os/                                # Layer 3 — Native-AOT Operating System Kernel
└── IntoChat.OS                    # Native-AOT supervisor (-p:IntoChatOSAot=true), custody, CAS, rolling updater

software/<owner>/<name>/           # Layer 4 — 37 owner-namespaced ISoftware packages (IntoChat.Software)
├── sqlite/sqlite                  # Embedded WAL ISoftwareStateProvider for instant zero-daemon local boot
├── postgres/postgres              # Native embedded PostgreSQL 17 engine & state provider (zero Docker, zero JS)
├── relatedb/relate                # Idempotent IRelate property graph tailing delta_envelopes
├── flutter/flutter                # Build-time Flutter toolchain package (BuildRequires of intochat/ui)
├── hanzhad/{pin-vault,devcontainers,ci-runners}
├── zaneris/passenger              # Passenger IDE MCP + semantic engineering neuron & synapses
├── artcraft/{gridcraft,figcraft,photocraft,filmcraft}
├── intochat/{ui,chat,assistant,memory,calls,tasks,marketplace,settings,mesh,cloud,browser,markdraw,data-studio,calculator}
├── searxng/searxng                # Local private metasearch container descriptor & settings.yml
├── vaultwarden/server             # Local Vaultwarden container descriptor
├── livekit/livekit                # WebRTC SFU media server descriptor
├── qdrant/qdrant                  # Optional external vector index descriptor
├── linear/linear                  # Linear MCP + board app
└── github/github                  # GitHub MCP + PR review workflows

tools/                             # Layer 5 — Dev Orchestration & Release Tooling
├── IntoChat.Aspire                # Optional --aspire topology projector (AspireSoftwareProjector, UiDevHosting)
└── IntoChat.Release               # Standalone cross-platform release packager, Velopack & macOS bundle builder

ui/                                # Flutter cross-platform renderer executable for software/intochat/ui
tests/                             # Architecture ratchets, TestOS unit conformance suites, integration & E2E tests
```

### Swappable State, Governance & Rolling Self-Update

- **OS Host vs. Storage Software**: `IntoChat.OS` provides process supervision, capability enforcement, hardware secret custody, and FastCDC content-addressed blob storage (`~/.intochat/cas/`), while relational/key-value state is provided by swappable `ISoftware` packages (`sqlite/sqlite` or `postgres/postgres` implementing `ISoftwareStateProvider`) and graph projection (`relatedb/relate`).
- **Cryptographic Marketplace & Enterprise Allowance**: Distribution is governed by P-256 signed `SoftwareAllowanceToken` claims and `SoftwareReleaseEnvelope` signatures issued by IntoChat Cloud, supporting closed-organization allowlists (`AllowedSoftwarePatterns`), version revocation (`RevokedSoftwareVersions`), and offline grace windows.
- **Atomic Rolling Updates**: `RollingSoftwareUpdater` and `AtomicSoftwareLockStore` stage candidate software revisions, drain active signals, health-probe the activated revision, and atomically roll back to the previous revision on failure.

### `SoftwareIsolation` 5-Tier Confinement Matrix

| Isolation Tier | Process & Filesystem Rights | Network & Secret Rights | Primary Use Cases |
| :--- | :--- | :--- | :--- |
| **`SandboxScript`** *(Default)* | Isolated worker with zero direct `System.IO` or process-spawn rights; interacts only via `IBrain` signals and granted `[NeuronAlias]` capability ports. | No raw sockets; outbound HTTP only via declared connector contracts. | `intochat/calculator`, `intochat/tasks`, `intochat/memory`, `intochat/chat`, `intochat/assistant`, UI apps, `SoftwareSkillPackage` overlays. |
| **`OsNativeSandbox`** *(Zero-Docker Default)* | Confined child process via Windows `AppContainer` + `JobObject`, macOS Seatbelt, or Linux `Landlock` + namespaces, scoped to the active worktree. | Loopback to `SlotProxyAuthBridge` only; no access to `~/.ssh`, `~/.aws`, or `~/.intochat/custody`. | `zaneris/passenger`, `artcraft/*`, `intochat/browser` on laptops without Docker. |
| **`DevContainer`** *(Full Rootfs Isolation)* | OCI container slot managed by `hanzhad/devcontainers` with pinned Linux rootfs and worktree bind-mount. | Egress strictly via `SlotProxyAuthBridge` with per-secret TLS SNI allowlisting. | Autonomous multi-branch coding, `hanzhad/ci-runners`, `qdrant/qdrant`. |
| **`HostReadOnly`** | Read-only filesystem access to an explicitly selected folder; write/exec MCP tools rejected at the dispatcher. | Loopback MCP transport only. | Fallback code inspection when neither `DevContainer` nor `OsNativeSandbox` is available. |
| **`HostTrusted`** | Direct host execution permitted only for root-signed Stage-0 infrastructure or explicit owner elevation. | Managed by `IntoChat.OS` custody supervisor. | `hanzhad/pin-vault`, `sqlite/sqlite`, `postgres/postgres`, `relatedb/relate`, `intochat/mesh`. |

---

## Developer Workflow

Authoring, testing, and distributing a new `software/<owner>/<name>` package follows five steps:

1. **Author `ISoftware`**: Implement `ISoftware` (`Descriptor` + `Mount(ISoftwareContext)`) in `software/<owner>/<name>/package.cs` referencing only `IntoChat` (and `IntoChat.UI` for declarative screens).
2. **Test on `TestOS`**: Boot your software deterministically in milliseconds with `await using var os = await TestOS.BootAsync<SqliteSoftware, MyPackage>();` (`IntoChat.Sdk.Testing`)—with fake clocks, swappable storage, and zero live network or Docker required.
3. **Pack & Sign**: Pre-compile scripts, compute the FastCDC Merkle `Cid`, and sign the `SoftwareReleaseEnvelope` for distribution.
4. **Publish**: Publish to the IntoChat Marketplace or a private organization feed governed by `SoftwareAllowanceToken`.
5. **Install & Hot-Reload**: `IntoChat.OS` verifies the release signature and allowance policy, stages the package in CAS, and mounts or hot-rolls the software without restarting the OS kernel.

---

## License

[MIT](LICENSE)
