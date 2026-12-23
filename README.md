<p align="center">
  <img src="docs/assets/ic-mark.svg" alt="IntoChat" width="68" height="68" />
</p>
<h1 align="center">IntoChat</h1>
<h3 align="center">
  All your software, skills, and private memory inside chat.
</h3>
<p align="center">
  A local-first desktop and web workspace for <strong>Windows, macOS, and Linux</strong> where external tools, databases, creative studios, and your personal memory run inside one chat interface.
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

IntoChat opens as a chat-first desktop or web window with a conversation pane on one side and an interactive canvas dock on the other. When you or **Ino** (the built-in assistant) open a tool—such as Tasks, GridCraft, Data Studio, Markdraw, or Calculator—its declarative `IntoChat.UI` screen renders in that split-pane dock while staying live-bound to chat signals.

- **Bring Your Own AI Providers + Local Models**: Connect your existing **Claude**, **Codex**, **Gemini**, or **OpenRouter** credentials, or run offline with local **Ollama** models.
- **Private On-Device Memory**: Conversations, call transcripts, documents, and decisions are stored locally under `~/.intochat` using native embedded PostgreSQL 17 (`software/postgres/postgres`) and the `RelateDB` property graph.
- **Hardware-Backed Secret Custody**: API keys, Git tokens, and signing keys stay inside `hanzhad/pin-vault` and `IntoChat.Custody`. Sandboxed scripts, MCP tools, and containers never receive raw secrets; outbound requests pass through `SlotProxyAuthBridge`, which injects credentials only for allowlisted TLS SNI hostnames.
- **Owner-Namespaced Software Packages**: Creative studios (`artcraft/gridcraft`, `artcraft/figcraft`, `artcraft/photocraft`, `artcraft/filmcraft`), developer tools (`zaneris/passenger`, `hanzhad/devcontainers`), and first-party apps (`intochat/spaces`, `intochat/calls`, `intochat/memory`, `intochat/tasks`, `intochat/data-studio`) all share one package format under `software/<owner>/<name>/`.

---

## Quick Start

Requires the **.NET 11 Preview SDK** pinned in [`global.json`](global.json) (plus optional [Ollama](https://ollama.com) for local models and [Flutter 3.x](https://flutter.dev) if building the native desktop shell from source):

```bash
git clone https://github.com/intochat/intochat.git
cd intochat

dotnet run intochat.cs preflight   # Check SDK, ports, and local readiness
dotnet run intochat.cs             # Boot IntoChat.Runtime directly
dotnet run intochat.cs --aspire    # Optional: launch with Aspire OTLP telemetry
```

---

## How IntoChat Works Under the Hood

### Turn & Signal Routing (`DigitalBrain`)

Under the chat UI, IntoChat runs on **`DigitalBrain`** (`framework/src/DigitalBrain`, 11 files, 307 LOC). `DigitalBrain.Engine` compiles active `WeightedSynapse` routes into a Compressed Sparse Row (CSR) lookup table ("membrane") for `O(out-degree)` signal routing without reflection:

1. **Direct Synapse Route (Deterministic, 0 LLM Tokens)**: Every user action, call event, or UI event enters `DigitalBrain` as a typed `Signal`. When a pinned or high-weight `WeightedSynapse` matches above threshold (and is not blocked by a negative-weight inhibitory synapse), `DigitalBrain` dispatches directly to the target C# script or neuron without invoking an LLM.
2. **LLM + MCP Turn Route**: When a message requires open-ended reasoning, the Turn Engine invokes the configured AI provider, exposing only the MCP tools and `[NeuronAlias]` capabilities permitted in that space and ranked by active `WeightedSynapse` weights (`BaseWeight + PersonalDelta`).
3. **Reactive Signal Emission**: Completed turns and tool actions emit follow-up `Signal` records (such as `TurnCompleted` or `SpeechTranscribed`), triggering downstream reactive scripts (such as 90-second windowed memory extraction) asynchronously behind a `MaxHopCount = 16` circuit breaker.

### Repository & Architecture Topology

```text
intochat.cs                        # Canonical CLI launcher (boots IntoChat.Runtime; --aspire optional)

framework/src/                     # Frozen cognitive runtime (5 projects)
├── DigitalBrain                   # 11 files, 307 LOC: IBrain, INeuron, ISynapse, Signal, Impulse
├── DigitalBrain.Engine            # CSR membrane, WeightedSynapse, CausalStdpRule, KnowledgeMerger
├── DigitalBrain.Runtime.Orleans   # OrleansBrain, BrainGraphGrain, IBrainPersistenceStore
├── DigitalBrain.Analyzers         # Compile-time analyzer rules (DB0003, DB0050)
└── DigitalBrain.Testing           # TestBrainHost, BrainReplayTester

sdk/                               # Public authoring SDK referenced by software/<owner>/<name>
├── IntoChat                       # SoftwareDescriptor, SoftwareOverride, SoftwareIsolation, [NeuronAlias]
├── IntoChat.UI                    # Screen<TState>, View, Kit, stateless Nodes, domain Screen contracts
├── IntoChat.Generators            # Roslyn generator & IC0100 safety analyzer
└── IntoChat.Client                # External CLI / IPC IBrain client

src/                               # Security-bounded OS runtime rings
├── IntoChat.Custody               # Ring-0 secrets only: pin-vault bridge, SlotProxyAuthBridge, grants
├── IntoChat.Persistence           # Unified Npgsql (Embedded PostgreSQL 17 / Cloud Postgres), CAS, DeltaEnvelope sync
├── IntoChat.Provisioning          # Stage-0 bootstrapper, software.lock, ISandboxProvider, MCP supervisor
├── IntoChat.BrainHost             # Ino Turn Engine, HopCount circuit breaker, Flight Recorder, ViewHost
├── IntoChat.Runtime               # Thin Native-AOT composition root
├── IntoChat.Worker                # Sandboxed collectible AssemblyLoadContext host for .pe packages
└── IntoChat.Aspire                # Optional --aspire OTLP adapter & release packager

software/<owner>/<name>/           # 23 owner-namespaced software packages
├── postgres/postgres              # Stage-0 native embedded PostgreSQL 17 engine (zero Docker, zero JS)
├── hanzhad/{pin-vault,devcontainers,ci-runners}
├── relatedb/relate                # IRelate property graph tailing delta_envelopes
├── zaneris/passenger              # Passenger IDE MCP + engineering scripts & synapses
├── artcraft/{gridcraft,figcraft,photocraft,filmcraft}
├── qdrant/qdrant                  # Optional high-scale external IVectorIndex
├── intochat/{roslyn-compiler,spaces,calls,memory,engineering,browser,tasks,markdraw,data-studio,calculator}
├── linear/linear                  # Linear MCP + board app
└── github/github                  # GitHub MCP + PR review scripts
```

### Unified Storage & Encrypted Sync

- **One PostgreSQL Dialect Locally and in Cloud**: IntoChat runs `Npgsql` against `software/postgres/postgres` locally (native embedded PostgreSQL 17 binaries per RID with zero Docker and zero JavaScript/Node.js) and managed PostgreSQL in Cloud. Orleans grain state (`AdoNetGrainStorage`), reminders (`AdoNetReminderService`), `digitalbrain_synapses`, `digitalbrain_stream_cursors`, and `delta_envelopes` share one schema.
- **Single Atomic WAL + Rebuildable Graph Projection**: Postgres `delta_envelopes` is the single crash-recovery commit log. `software/relatedb/relate` (`IRelate`) tails `delta_envelopes` by monotonic `SequenceId` as an idempotent property-graph projection.
- **FastCDC CAS & Snapshot-Compacted Sync**: Payloads larger than 64 KB, audio segments, and signed `.pe` script assemblies live in `~/.intochat/cas/` addressed by FastCDC `Cid`. Device-to-device Mesh (`:7443`) and Cloud (`/mesh/v1`) replicate periodic `PersonalAeadV2` encrypted snapshots plus tail `delta_envelopes`.

### `SoftwareIsolation` 5-Tier Confinement Matrix

| Isolation Tier | Process & Filesystem Rights | Network & Secret Rights | Primary Use Cases |
| :--- | :--- | :--- | :--- |
| **`SandboxScript`** *(Default)* | Isolated script worker with zero direct `System.IO` or process-spawn rights; interacts only via `IBrain` signals and granted `[NeuronAlias]` interfaces. | No raw sockets; outbound HTTP only via declared connector contracts. | `intochat/calculator`, `intochat/tasks`, `intochat/memory`, UI apps, community skill overlays. |
| **`OsNativeSandbox`** *(Zero-Docker Default)* | Confined child process via Windows `AppContainer` + `JobObject`, macOS Seatbelt, or Linux `Landlock` + namespaces, scoped to the active worktree. | Loopback to `SlotProxyAuthBridge` only; no access to `~/.ssh`, `~/.aws`, or `~/.intochat/custody`. | `zaneris/passenger`, `artcraft/*`, `intochat/browser` on laptops without Docker. |
| **`DevContainer`** *(Full Rootfs Isolation)* | OCI container slot managed by `hanzhad/devcontainers` with pinned Linux rootfs and worktree bind-mount. | Egress strictly via `SlotProxyAuthBridge` with per-secret TLS SNI allowlisting. | Autonomous multi-branch coding, `hanzhad/ci-runners`, `qdrant/qdrant`. |
| **`HostReadOnly`** | Read-only filesystem access to an explicitly selected folder; write/exec MCP tools rejected at the dispatcher. | Loopback MCP transport only. | Fallback code inspection when neither `DevContainer` nor `OsNativeSandbox` is available. |
| **`HostTrusted`** | Direct host execution permitted only for root-signed Stage-0 infrastructure or explicit owner elevation. | Managed by `IntoChat.Custody`. | `hanzhad/pin-vault`, `postgres/postgres`, `relatedb/relate`. |

---

## Developer Workflow

Authoring, testing, and distributing a new `software/<owner>/<name>` package follows five steps:

1. **Scaffold**: `intochat new <owner>/<name>` creates `software/<owner>/<name>/` with a typed `SoftwareDescriptor`, `scripts/main.cs`, and `tests/main.Tests.cs`.
2. **Test**: `intochat test` runs deterministic signal replay tests in `DigitalBrain.Testing.BrainReplayTester` with zero live network or Docker required.
3. **Pack**: `intochat pack` enforces `IC0100` / `DB0003` / `DB0050`, pre-compiles scripts into deterministic `.pe` blobs, computes the package Merkle root `Cid`, emits `package.manifest.json`, and signs the Merkle root with your Ed25519 key in `pin-vault`.
4. **Publish**: Push the package repository or release bundle to GitHub or any Git host.
5. **Install**: Users install with `intochat install https://github.com/<owner>/<name>` (verified by publisher Ed25519 signature and Merkle `Cid` before activation).

---

## License

[MIT](LICENSE)
