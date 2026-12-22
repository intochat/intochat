<p align="center">
  <img src="docs/assets/ic-mark.svg" alt="IntoChat" width="76" height="76" />
</p>
<h1 align="center">IntoChat — Sovereign Operating System &amp; DGI Agent Harness</h1>
<p align="center">
  <strong>A personal and enterprise Operating System powered by <code>DigitalBrain</code> — built for Decentralized General Intelligence (DGI), zero-setup consumer instruments, and self-learning multi-agent execution.</strong>
</p>

<p align="center">
  <a href="https://github.com/intochat/intochat/actions/workflows/ci.yaml"><img src="https://github.com/intochat/intochat/actions/workflows/ci.yaml/badge.svg" alt="CI" /></a>
  <a href="LICENSE"><img src="https://img.shields.io/github/license/intochat/intochat" alt="License" /></a>
  <img src="https://img.shields.io/badge/.NET-11_Preview-512BD4" alt=".NET 11" />
  <img src="https://img.shields.io/badge/Native_AOT-Ready-2563EB" alt="Native AOT" />
  <img src="https://img.shields.io/badge/RelateDB-Cypher_25-0EA5E9" alt="RelateDB Cypher 25" />
  <img src="https://img.shields.io/badge/Flutter-3.x-02569B" alt="Flutter" />
</p>

<p align="center">
  <a href="CONTRIBUTING.md"><strong>🤖 Agent &amp; Contributor Guide (<code>CONTRIBUTING.md</code>)</strong></a> &nbsp;·&nbsp;
  <a href="docs/index.md"><strong>📖 Documentation</strong></a> &nbsp;·&nbsp;
  <a href="docs/architecture.md"><strong>🏛️ Architecture</strong></a> &nbsp;·&nbsp;
  <a href="LICENSE"><strong>⚖️ MIT License</strong></a>
</p>

---

## 1. What IntoChat Is

Centralized frontier AI collapses raw bytes, personal memory, procedural tools, safety rules, and reasoning strategies into one opaque weight matrix—discarding the **epistemic trajectory** (hypotheses, verified dead-ends, and tool chains) after every prompt.

**IntoChat** factors intelligence into a clean, sovereign architecture built on **`DigitalBrain`** (`framework/`):

1. **Sovereign Operating System Mode (`IntoChat.OS`)**:
   - **Consumer Desktop, Mobile &amp; Web (`Windows`, `macOS`, `Linux`, `iOS`, `Android`, Browser)**: A complete personal workspace where your files, live voice/video calls, browser history, connected accounts, and **Ino** (your sovereign AI agent) live inside your own encrypted **Brain** (`~/.intochat`), paired with zero-setup professional **Apps** (`ArtCraft` creative/data studios and `DevBox` engineering workbenches) rendered side-by-side with chat.
   - **Bare-Metal Sovereign Appliance (`Spark` / `PID 1` OS)**: Boots `IntoChat.OS.Kernel` directly as Linux `PID 1` (with `dm-verity` rootfs verification, hardware TPM2 / `PinVault` custody, local GPU inference, and hardware-isolated workloads) or scales horizontally across `.NET Aspire` + `Microsoft Orleans` clusters.
2. **Self-Learning Agent Harness Mode (`Harness` / `MCP` / `Sandbox`)**:
   - **IntoChat is its own native agent harness**—requiring zero third-party dotfile folders or external prompt wrappers.
   - Exposes a zero-trust, session-authenticated **MCP &amp; gRPC/HTTP Edge** (`/mcp`, `/brains/{brainId}/mcp`), a unified multi-agent **`IOrchestrator`** (`Brain.Get<IOrchestrator>(id)`), an out-of-process **Roslyn &amp; Process Sandbox** (`IntoChat.OS.Sandbox`), deterministic **Hard Guards** (*"бить по рукам"* pre/post synaptic vetoes), and universal C# reactive skill scripts (`skills/intochat/engineering/scripts/`).
   - Agents (whether **Ino** inside the OS, a local 14B `Ollama` model, or an external coding agent attached to `/mcp`) execute against real compiler, analyzer, Roslyn `ICodeGraph`, and `.NET Aspire` telemetry oracles—closing the loop via `await Brain.LearnAsync(cause, outcome)` so verified patterns strengthen (`+PersonalDelta`) and build-breaking dead-ends are inhibited (`-PersonalDelta`).

---

## 2. Dual Operating Modes at a Glance

```mermaid
flowchart TB
    subgraph Modes["One Sovereign Kernel — Two Seamless Execution Modes"]
        direction LR
        OSMode["🖥️ OPERATING SYSTEM MODE\n- Native Flutter Desktop / Mobile / Web Shell (ui/)\n- Bare-Metal Sovereign Linux PID 1 ('Spark' Appliance)\n- 1:1 & Group LiveKit Calls + Voice-to-Voice Ino\n- 16+ ArtCraft WASM / Native Studios (GridCraft, FigCraft, FilmCraft, ...)\n- Sovereign Vault, OAuth Connections & Cross-Device Mesh"]
        HarnessMode["⚙️ AGENT HARNESS MODE\n- Authenticated MCP Server (/mcp & /brains/{brainId}/mcp)\n- Unified Parallel/Nested IOrchestrator & Isolated Worktrees\n- Out-of-Process IntoChat.OS.Sandbox & C# Reactive Skill Scripts\n- Hard-Veto Guard Synapses (IResonanceSynapse) & Path Confinement\n- Closed-Loop Compiler / Verifier Learning (Brain.LearnAsync)"]
    end

    subgraph OS["IntoChat.OS (src/ — Strict IntoChat.OS.* Namespace Domain)"]
        Kernel["IntoChat.OS.Kernel & IntoChat.OS.Host\n(Ring-0 Custody, EdgeAuthority, SQLite/Postgres Brain Persistence, gRPC/HTTP/MCP)"]
        Domains["OS Modules, Components & Features\n(AI & RelateDB Memory · Workspace & Marketplace · Identity · Plugins · Studios · Shell)"]
    end

    subgraph FW["Pure DigitalBrain DGI Framework (framework/src/ — Zero Product Coupling)"]
        DB["1. DigitalBrain (11 files, 307 LOC, 0 dependencies)\nIBrain · INeuron · ISynapse · Signal · Impulse<T> · CauseId · Outcome"]
        DBE["2. DigitalBrain.Engine\nCSR Resonance · Myelinated (Pin) vs. Plastic Conduction · Zero-Crossing 3-Factor Hebbian Plasticity · Causal-STDP · BrainNeuron · KnowledgeMerger"]
        DBO["3. DigitalBrain.Runtime.Orleans\nBrainAffinePlacement Virtual Actors · Single-RPC BrainGraphGrain · Durable Signal Streams"]
    end

    OSMode --> Kernel
    HarnessMode --> Kernel
    Kernel --> Domains
    Domains --> DBE
    Kernel --> DBO
    DBO --> DBE
    DBE --> DB
```

| Dimension | Operating System Mode | Agent Harness Mode |
| :--- | :--- | :--- |
| **Primary Surface** | Flutter Desktop/Mobile/Web (`ui/`), RelateDB Studio (`/relate/`), or bare-metal DRM/KMS `PID 1` appliance | HTTP/SSE MCP (`/mcp`, `/brains/{id}/mcp`), `IntoChat.OS.Client`, `IntoChat.OS.Sandbox`, CLI (`intochat.cs`) |
| **Who Drives It** | Everyday users, teams on calls, creators, scientists, and sysadmins | **Ino**, sub-agent worktree swarms (`spawn-agent.cs`), CI verifiers, or external MCP clients |
| **Execution Units** | System apps (`Screen<TState>`), `ArtCraft` studios, LiveKit voice rooms, RelateDB recall | `IOrchestrator`, `ICodeGraph`, `BrainEngineTools`, `TrainingGymTools`, C# `Brain.On<TSignal>()` scripts |
| **Safety Enforcement** | `EdgeAuthority`, `SiloAccessCallFilter`, `PinVault` / hardware key custody, human `IConfirmation` | `IResonanceSynapse` Hard Vetoes, `PathConfinement`, `ChangePolicy`, `--unshare-net` / JobObject sandbox |

---

## 3. First-Principles DGI Architecture

### A. The 3-Tier `DigitalBrain` Framework (`framework/src/`)
`framework/` is **100% product-agnostic** (policed on every build by `FrameworkArchitectureFacts` and `NamespacePurityFacts` — zero `IntoChat.*` references in `framework/`, and zero `namespace DigitalBrain*` declarations in `src/` or `tests/`):

1. **`DigitalBrain` (`11` single-concept files, `307 LOC`, `0` NuGet/BCL JSON/Crypto dependencies)**:
   - **The 4 Irreducible Pillars**: `Signal` (immutable value perturbation), `INeuron` (topologically blind `ReadOnlyMemory<Signal> -> IAsyncEnumerable<Signal>` operator), `ISynapse` (directed connection `Source -> Target`), and `IBrain` (self-contained aggregate root: `MountAsync`, `ConnectAsync`, `SendAsync`, `AskAsync<TReply>`, `PropagateAsync`, `On<TSignal>`, `LearnAsync`).
   - **Referential Transparency**: `Impulse<TSignal>(CauseId Cause, NeuronId? Source, TSignal Signal)` carries zero wall-clock timestamps or random GUIDs; identical inputs over a fixed topology produce bit-for-bit deterministic impulses.
2. **`DigitalBrain.Engine` (Flat `namespace DigitalBrain.Engine;`)**:
   - **Myelinated vs. Plastic Conduction**: `WeightedSynapse.Pin<TSignal>` conducts deterministic `1:1` OS commands without hub damping or homeostatic drift (while remaining vetoable by inhibitory guards), whereas `WeightedSynapse.Plastic<TSignal>` competes via graded $\tanh$ dendritic summation, signal-scoped hub damping, and `RowExcitatoryBudget` homeostasis.
   - **Compounding Learning (`BaseWeight + PersonalDelta`)**: Zero-crossing Three-Factor Hebbian plasticity gated on `Outcome.Valence` ($[-1, +1]$), type-safe **Causal-STDP** shortcut synaptogenesis (*"fire together, wire together"*), **`BrainNeuron : INeuron`** fractal sub-brain composition with hierarchical causal credit forwarding, and **`KnowledgeMerger`** (`Merge`, `ExtractDiff`, `SelectForRemoval`) for Git-diffable epistemic packs (`KnowledgeId`).
3. **`DigitalBrain.Runtime.Orleans`**:
   - Distributes `DigitalBrain.Engine.Brain` across virtual actors using `[BrainAffinePlacement]`, single-RPC `OrleansBrain` + `BrainGraphGrain` with incremental dirty-synapse persistence (`SqliteBrainPersistenceStore` locally; `PostgresBrainPersistenceStore` in server/cloud profiles), cancellable `NeuronActivationGrain` turns, and durable cursor-backed `OrleansSignalStream`.

### B. The 4 Orthogonal Data &amp; Capability Invariants in `IntoChat.OS` (`src/`)

| Layer | Invariant | Representation in IntoChat | Rule |
| :--- | :--- | :--- | :--- |
| **I. Information** | Physical Matter (Immutable Bytes) | Content-addressed `FastCdcChunker` chunks &amp; Merkle manifests (`Cid = sha256(bytes)`) in sovereign CAS / VFS | Raw files (`.xlsx`, PDFs, code, call audio/transcripts, DOM snapshots) are stored once out-of-band; never duplicated in vector or graph rows. |
| **II. Memory** | Observer Reference Frame | Per-brain embedded **`RelateDB`** (`relate.rl`, Cypher 25) + 384-D vector pointers + `MemoryDeltaEnvelope` WAL | Private per-brain entity/episode/decision lineage (`[:SUPERSEDES]`, `[:PRODUCED_ACTION]`) indexing `Information` byte spans. Shared calls share one `Information` stream while each participant keeps an independent private `Memory` graph. |
| **III. Knowledge** | Portable Reasoning Topology | Pure signed `WeightedSynapse` circuits (`BaseWeight + PersonalDelta`) tagged by `KnowledgeId` | Zero PII, zero chat logs, zero CLR implementation leaks. Distilled from verified trajectories (`+w`) and counterfactual dead-ends (`-w`); forkable and locally adaptable (`fork + дообучить`). |
| **IV. Operators &amp; Laws** | Execution &amp; Conservation Bounds | **Apps** (`ArtCraft` / `DevBox`), **Skills &amp; Presets** (`skill.json` + C# / polyglot scripts, depth `<= 3`), and **Hard Guards** | **Apps $\neq$ Skills**: Apps are centrally versioned WASM/native MCP instruments; Skills &amp; Knowledge distribute via Git `Sources` (`Local`, `Private GitHub`, `Official`). Hard Guards enforce deterministic pre/post invariants outside LLM prompts. |

### C. Ring-0 vs. Brain-Space Boundary
- **Ring 0 (Kernel Substrate)**: Hardware/OS key unwrap (`IMasterKeyCustody`, `PinVault`, DPAPI/TPM2), raw `FastCDC` / SQLite / `RelateDB` byte stores, Kestrel/gRPC/QUIC sockets, `EdgeAuthority` session admission, process sandboxes, and `DigitalBrain.Engine` CSR physics.
- **Ring 1 &amp; Ring 2 (Inside `IBrain`)**: System capability neurons (`VaultNeuron` emitting opaque `SecretRef` handles—never plaintext secrets in `Signal`s!, `OutboundHttpNeuron`, `VfsNeuron`, `LlmNeuron`), cortical `BrainNeuron` regions, UI `Screen<TState>` trees, and reactive `Brain.On<TSignal>()` scripts.
- **Multi-Brain Isolation**: `BrainId("system")` (machine lifecycle &amp; local models), `BrainId("user:*")` (private user memory, vault, and personal deltas), and `BrainId("space:*")` (shared room/call `Information` &amp; workflows) are strictly isolated across `SiloAccessCallFilter` and explicit consent bridges.

---

## 4. Quick Start

### Prerequisites
- **.NET 11 Preview SDK** (pinned in [`global.json`](global.json))
- **[Ollama](https://ollama.com)** *(optional — for 100% local zero-key LLM &amp; embeddings; or bring your own OpenAI / Anthropic / Gemini / OpenRouter key in Settings)*
- **Flutter 3.x SDK** *(optional — required only when building or hot-reloading the native desktop/mobile Flutter shell in [`ui/`](ui))*
- **Docker** *(optional — used only when enabling container-backed server/studio profiles via `.NET Aspire`)*

### A. Inspect Embedded `RelateDB` Memory in 5 Seconds *(Zero Docker, Zero API Keys)*
```bash
dotnet run examples/relate/inspect-demo.cs
dotnet run examples/relate/inspect-demo.cs "MATCH (p:Person)-[:ATTENDED]->(m:Meeting) RETURN p.name, m.title"
```

### B. Launch IntoChat OS Locally
```bash
dotnet run intochat.cs preflight   # Verify .NET SDK, ports, local models, and environment readiness
dotnet run intochat.cs local       # Start IntoChat.OS via .NET Aspire (Web UI + Kernel + RelateDB Studio)
dotnet run intochat.cs             # Launch full stack with native Flutter desktop shell
```
Once running:
- **Workspace &amp; Web Shell**: `http://localhost:5080`
- **RelateDB Cypher 25 Studio**: `http://localhost:5080/relate/`
- **Native Agent Harness MCP Endpoint**: `http://localhost:5080/mcp` (and brain-scoped `/brains/{brainId}/mcp`)

### C. Use IntoChat in Agent Harness Mode
1. **In-Brain Universal Engineering Skills**: Invoke `@engineering`, `@grill`, `@plan`, or `@spawn-agent` inside IntoChat (backed by [`skills/intochat/engineering/`](skills/intochat/engineering/skill.json)) to run grounded `ICodeGraph` exploration, multi-perspective design critique, disjoint-path planning with human `IConfirmation` gates, and isolated git-worktree execution tracked live by `IOrchestrator`.
2. **Direct MCP Attachment**: Connect any MCP-capable client or verifier to the running Kernel's `/mcp` endpoint to drive `CodeGraphTools`, `CodebaseTools`, `BrainEngineTools` (`brain_mount_neuron`, `brain_connect_synapse`, `brain_propagate_signal`, `brain_learn_outcome`, `brain_merge_knowledge`), `NeuronTools`, `ScreenTools`, `ArtCraftTools`, and `ReactiveWaitTools` under full `EdgeAuthority` admission control.
3. **Standalone `DigitalBrain` NuGet / Library Usage**: Reference [`framework/src/DigitalBrain`](framework/src/DigitalBrain/DigitalBrain.csproj) and [`framework/src/DigitalBrain.Engine`](framework/src/DigitalBrain.Engine/DigitalBrain.Engine.csproj) directly in any .NET 11 / Native AOT application, game, robot, or scientific solver with zero web, UI, LLM, or Orleans dependencies (see [`framework/examples/Calculator`](framework/examples/Calculator/CalculatorBrain.cs)).

---

## 5. Repository Map

| Path | Role | Key Projects &amp; Contents |
| :--- | :--- | :--- |
| **[`framework/src/`](framework/src)** | **Pure DGI Framework** (`0` `IntoChat.*` dependencies) | `DigitalBrain` (frozen 11-file 4-pillar kernel), `DigitalBrain.Engine` (CSR resonance, plasticity, `BrainNeuron`, `KnowledgeMerger`), `DigitalBrain.Runtime.Orleans`, `DigitalBrain.Analyzers` (`DB0003`, `DB0050`), `DigitalBrain.Testing` |
| **[`framework/tests/`](framework/tests)** | Framework Verification | `DigitalBrain.Architecture.Tests.Unit` (`FrameworkArchitectureFacts`), `DigitalBrain.Tests.Unit`, `DigitalBrain.Runtime.Orleans.Tests.*`, `DigitalBrain.Framework.Tests.E2E` |
| **[`src/IntoChat.OS.Contracts`](src/IntoChat.OS.Contracts)** | OS Domain Contracts | 32 clean `IntoChat.OS.*` domain folders (`Access`, `Brains`, `Capabilities`, `Confirmation`, `Identity`, `Invocation`, `Kernel`, `Modules`, `Neurons`, `Signals`, `Synapses`, ...) |
| **[`src/IntoChat.OS.Generators`](src/IntoChat.OS.Generators)** | OS Source Generators &amp; Analyzers | AOT `NeuronProxy` &amp; module registry emitters + compile-time repo/security analyzers (`DB0052`, `DB0060`–`DB0064`) |
| **[`src/IntoChat.OS.Host`](src/IntoChat.OS.Host)** | Shared OS Host Substrate | Custody (`DPAPI` / `TPM2` / `PinVault`), `SqliteBrainPersistenceStore` &amp; `PostgresBrainPersistenceStore`, confined child processes, HTTP/OAuth/Webhook surfaces, Orleans hosting |
| **[`src/IntoChat.OS.Kernel`](src/IntoChat.OS.Kernel)** | Sovereign OS Kernel (`PID 1` &amp; Server) | Module composition, gRPC `NeuronsGrpcService`, `/mcp` server &amp; tools (`Mcp/Tools/*`), RelateDB Studio, Native AOT entrypoint |
| **[`src/IntoChat.OS.Sandbox`](src/IntoChat.OS.Sandbox)** &amp; **[`Client`](src/IntoChat.OS.Client)** | Out-of-Process Sandbox &amp; SDK | Confined runtime script/app worker (`IntoChatClient.IBrain`) and client SDK (`Brain.IBrain`) |
| **[`src/IntoChat.OS.UI`](src/IntoChat.OS.UI)** | Server-Driven UI Protocol | Typed `Screen<TState>`, `View` trees, controls, commands, and Warm Paper styling tokens |
| **[`src/Modules/`](src/Modules)** | Bounded-Context OS Modules | `AI` (Ino, `IOrchestrator`, `RelateDB` memory, local/cloud models), `Workspace` (Apps, Marketplace, Scripts, Shell), `Identity`, `Infrastructure`, `Plugins` (`GitHub`, `ArtCraft`, ...), `Roslyn` |
| **[`src/Components/`](src/Components)** &amp; **[`Contexts/`](src/Contexts)** | Vertical Components &amp; Engines | `Aspire`, `CiRunners`, `ComputeFabric`, `Mesh` (`FastCdcChunker`, P2P), `SystemLifecycle` (bare-metal installer/OTA), `IntoChat.Roslyn`, `IntoChat.Browser` |
| **[`src/Features/`](src/Features)** | Built-In System Apps &amp; Studios | `Shell` (`Settings`, `Marketplace`, `Tasks`, `Codebase`, `Gallery`, ...) and `Studios` (`CreativeStudio` / `ArtCraft`, `Creator`, `Data`, `Markdraw`, `SoftwareEngineering`) |
| **[`src/IntoChat.OS.AppHost`](src/IntoChat.OS.AppHost)** | `.NET Aspire` &amp; IaC Orchestrator | Local/Cluster/Cloud profiles, Pulumi deployment synthesis, candidate verification, and OS packaging pipelines |
| **[`skills/`](skills)** | Native IntoChat Skill Packs | `skills/intochat/engineering` (`brainstorming.cs`, `grilling.cs`, `planning.cs`, `spawn-agent.cs`) &amp; `remove-background` |
| **[`ui/`](ui)** | Cross-Platform Flutter Shell | Desktop (`Windows`, `macOS`, `Linux`), Mobile (`iOS`, `Android`), Web, and bare-metal `drm`/`halium` targets |
| **[`eng/`](eng)** &amp; **[`openapi/`](openapi)** | Release, OS Image &amp; Wire Contracts | Bare-metal Linux kernel/initramfs/ukify image tooling (`eng/os-image`), installers, `eng/verify-gates.ps1`, `eng/openapi.cs`, committed `openapi/openapi.json` |
| **[`tests/`](tests)** | Multi-Tier OS Verification | `IntoChat.OS.Architecture.Tests.Unit`, `IntoChat.OS.Tests.Unit`, `IntoChat.OS.Tests.Integration`, `IntoChat.OS.Tests.E2E`, `IntoChat.OS.Tests.Browser` |

---

## 6. Contributing &amp; Agent Onboarding

This repository contains **zero external agent-harness clutter**—everything an autonomous coding agent or human engineer needs to understand architectural invariants, analyzer codes (`DB0003`–`DB0064`), build inner loops, and verification gates is documented in **[`CONTRIBUTING.md`](CONTRIBUTING.md)**.

## License

MIT — see **[`LICENSE`](LICENSE)**.
