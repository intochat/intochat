# IntoChat Vision

> **All the software you need — brought right into chat.**  
> *Solve it once. Your OS remembers forever — privately, locally, in under a millisecond.*

This document is the canonical product and architectural North Star for **IntoChat**, read by human contributors, **Antigravity**, and **Stitch Loop**.

---

## 1. Core Thesis: Crystallized System-1 Experience vs. Stateless System-2 Reasoning

Conventional AI chat apps and cloud IDEs are stateless wrappers: every session resets, every repeated workflow re-burns thousands of tokens, and user knowledge is trapped inside proprietary cloud prompts.

IntoChat separates **reasoning** from **experience**:

- **System 2 (Stateless Reasoning):** Handles genuinely novel synthesis using the user's choice of frontier cloud subscriptions (**Claude CLI**, **Codex**, **Antigravity**, **OpenRouter**) or local models (**Ollama** / `llama.cpp` / hardware-gated **Muse Glimmer 1.5**), with zero token markup.
- **System 1 (Crystallized Experience):** Captures verified solutions — and verified dead ends — inside a local, product-agnostic **`DigitalBrain`** cognitive runtime (`framework/src/DigitalBrain`, 11 files, 307 LOC). Compiled CSR resonance weights, calibrated Venn decision heads, and sandboxed C# `ISkill` scripts execute known workflows locally in **`< 1 ms` at `0` LLM token cost**.
- **Compounded General Intelligence:** Every user grows a personal expertise graph from daily work, can export clean, privacy-scanned `.intochatskill` bundles (`80 KB – 20 MB`, zero PII), and can install verified mastery from other builders or SaaS vendors so any local brain upgrades on Turn 1. See [docs/research/general-intelligence.md](docs/research/general-intelligence.md).

---

## 2. The 4 Orthogonal Data & Capability Invariants

IntoChat enforces four strict boundaries across both v1.0 and v2.0. Conflating any two layers breaks mobile sync, multi-user privacy, or cross-model portability:

| Layer | Role | Storage & Sync Model | Distributable? |
| :--- | :--- | :--- | :--- |
| **1. `Information`** | Immutable raw bytes (`FastCDC` CAS chunks addressed by `Cid`): files, media, call audio/transcripts, DOM snapshots | Local VFS/CAS (`~/.intochat/.../cas`) or encrypted remote shards; lazy-hydrated or evicted on mobile without losing Memory | Replicated per vault ACL / Space capability |
| **2. `Memory`** | Observer-private metadata graph (`RelateDB`) + 384-D vector pointer slab (`~1.5 KB`/entry, zero raw blobs) | Private per `BrainId`; synced across own devices via append-only CRDT `MemoryDeltaEnvelope` WAL | Synced privately across own devices; never exported raw |
| **3. `Knowledge`** | Observer-invariant signed synaptic topology (`BaseWeight + PersonalDelta`, excitatory `+w` & dead-end inhibitory `-w`, Venn heads) | Pure topological graph in pinned 384-D Procrustes gauge; zero PII, zero CLR implementation types | **Yes** — Knowledge Packs / `.intochatskill` via Marketplace & Git `Sources` |
| **4. `Operators`** | **Skills** (atomic `SKILL.md` + C# `IBrain` scripts), **Presets** (composable bundles, depth `<= 3`), **Guards** (non-bypassable `IToolExecutionGate`), and **Apps** (`ISoftware`, `ArtCraft` studios, `Passenger IDE`) | `Apps` run as composable `ISoftware` packages; `Skills`/`Presets` mount onto `IBrain` via Git `Sources` | **Yes** — Separate App & Capability distribution |

**Ring-0 Secret Law:** Plaintext API keys, OAuth tokens, and signing keys stay inside Ring-0 hardware custody (`hanzhad/pin-vault` / `IMasterKeyCustody`) and **never** enter cognitive `Signal`s. Sandboxed software and skills receive only opaque `SecretRef` handles; Ring-0 unseals credentials strictly at the allowlisted TLS socket edge.

---

## 3. v1.0 — Progressive Rollout (`GoLive` → `AfterGoLive`)

IntoChat v1.0 ships in three disciplined cohorts:

1. **Cohort 1 — Self (Internal Dogfooding):** Daily use by the IntoChat team to build IntoChat itself (4+ hour autonomous coding via `IOrchestrator` + `Passenger IDE` MCP + `ArtCraft` studios + `Notes & Recorder`).
2. **Cohort 2 — Developers (`GoLive` Developer Preview):**
   - **Dockerless Local-First Boot:** In-process SQLite WAL + embedded `RelateDB` + local vector slab (zero Docker, zero `.NET SDK` required for desktop users).
   - **Zero-Markup BYO AI + Hardware-Gated Local Models:** Connect existing `Claude CLI`, `Codex`, `Antigravity`, `OpenRouter`, or local `Ollama` / `Muse Glimmer 1.5` with VRAM/RAM fit gating.
   - **Native-First UI (`WarmPaper`):** Chat-first portal (`software/intochat/ui`, rendered by `ui/`) + dedicated native `Settings App` + live built-in `ArtCraft` studios (`GridCraft`, `FigCraft`, `PhotoCraft`).
   - **Curated Dynamic Skills:** 3-tab Marketplace (`Apps`, `Knowledge Packs`, `Skills`) running real sandboxed `ISkill` bundles.
3. **Cohort 3 — Everyday Users (`AfterGoLive` & IntoChat Cloud Pro):**
   - Optional **`IntoChat Cloud`** (`intochat/cloud`, proprietary open-core control plane): hosted GPU compute (`ComputeProxyModule`), sub-400ms Cloud Voice-to-Voice, encrypted `/mesh/v1` multi-device sync, Team/Shared Memory & standalone `Spaces`, Mobile Companion (`iOS`/`Android`), Cloud `SkyDive`, and Open Marketplace publishing.

---

## 4. v2.0 — The Sovereign Decentralized Ecosystem

Building directly on v1.0's `DigitalBrain` kernel, `Orleans` single-node micro-silo, NativeAOT `IntoChat.OS` custody, and `ArtCraft` studios, **v2.0** evolves IntoChat into a complete, sovereign, decentralized Operating System and ecosystem that replaces Big Tech rent-seeking without sacrificing beauty or convenience.

> **The "Mom Test" Golden Law:** Switching from Apple, Microsoft, or Google to IntoChat OS v2.0 must make a non-technical person's daily life **more beautiful, faster, more capable, and cheaper** — with zero CLI commands, zero 24-word seed-phrase terror, and one unified `WarmPaper` design language.

### 3-Stage Escape-Velocity Ladder
1. **Stage A (`HostOsShellMode`):** Installs on Windows, macOS, Linux, iOS, and Android with immediate single-player value (free `ArtCraft` studios, local/BYO AI, private Memory) while quietly booting a sovereign `IntoChat.OS` node.
2. **Stage B (`SovereignBareMetalShellMode`):** Bootable `IntoChat.OS.Kernel --pid1` (`EROFS` + `dm-verity` A/B updates, `TPM2`, `ui/drm` KMS/EGL, Duress `DecoyBrain`) on laptops, PCs, and plug-and-play Home Anchor / `GB10` boxes.
3. **Stage C (`Sovereign Mobile OS`):** ARM64 `ui/drm` mobile runtime with Light-Edge `MemoryDeltaEnvelope` sync.

### Core v2.0 Architectural Pillars
- **4-Ring Object-Capability Micro-OS** surpassing Qubes/Subgraph without VM tax or POSIX ambient authority ([docs/v2/sovereign-os.md](docs/v2/sovereign-os.md)).
- **Decentralized Value vs. Reference Memory Model (`MeshValue<T>`, `MeshRef<T>`, `MeshCow<T>`)** + 3 Cryptographic Visibility Planes + `RS(4,2)` storage reciprocity + 4-Tier Pooled AI Compute Fabric + 3-Posture Oblivious Transport ([docs/v2/memory-and-mesh.md](docs/v2/memory-and-mesh.md)).
- **Immutable AI Agent Auditability (`SovereignCausalLedger`)** using Ring-0 TPM2 monotonic counters, sub-50ms `3-of-5` Witness Entanglement, and Wesolowski VDF + L1 anchoring so autonomous agents can never cover their tracks ([docs/v2/verifiable-agent-ledger.md](docs/v2/verifiable-agent-ledger.md)).
- **Unified Sovereign Daily Ecosystem & 12-Vector Red-Team Hardening** covering Messenger, Anonymous Spaces, Uncensorable Commons, Private Monero/GHOST Wallet, Zero-Telemetry Browser, `ArtCraft` Studios, and Civic Truth ([docs/v2/ecosystem-and-security.md](docs/v2/ecosystem-and-security.md)).

---

## 5. Documentation & Engineering Map

| Document | Purpose |
| :--- | :--- |
| [docs/specs/product-spec.md](docs/specs/product-spec.md) | Normative v1.0 product & UX specification (windowing, messaging, voice, AI fabric, MCP, ArtCraft) |
| [docs/specs/digitalbrain-spec.md](docs/specs/digitalbrain-spec.md) | `DigitalBrain` & DGI specification (frozen kernel, CSR, Venn-Abers, 4-layer hybrid memory) |
| [docs/research/general-intelligence-math.md](docs/research/general-intelligence-math.md) | Knot-based GI mathematical basis, Laplacian eigenbasis, and hardware compute partition |
| [docs/adr/README.md](docs/adr/README.md) | Settled Architecture Decision Records (ADRs) & explicitly rejected alternatives |
| [docs/v2/README.md](docs/v2/README.md) | Complete v2.0 Sovereign Decentralized Ecosystem Manifesto, Replacement Matrix & P0–P4 Roadmap |
| [docs/guides/development-workflow.md](docs/guides/development-workflow.md) | Autonomous Agent Workflow (Antigravity + Stitch Loop), GitHub Milestones/Epics/Sub-issues, and GitHub Packages |
| [AGENTS.md](AGENTS.md) | Universal engineering invariants, 5-layer repo topology, and verification commands for all coding agents |
| [design/DESIGN.md](design/DESIGN.md) & [design/EXPORT.md](design/EXPORT.md) | Canonical V8 `WarmPaper` design language, UI voice, and FigCraft token export runbook |
