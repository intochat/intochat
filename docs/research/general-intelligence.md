# Compounded General Intelligence & `DigitalBrain` Architecture

<p align="center">
  <img src="../assets/general-intelligence-loop.svg" alt="General Intelligence by IntoChat — Users grow personal skill graphs, combine into General Intelligence, and share back via Marketplace" width="100%" />
</p>

---

## 1. Why Compounded Expertise Graphs Beat Closed Weight Matrices

Large model providers attempt to build General Intelligence inside one closed, multi-terabyte cloud weight matrix. That approach burns massive compute, traps user knowledge inside ephemeral prompts, and cannot learn new skills on a local machine.

IntoChat takes a different path: **separate knowledge and orchestration from raw LLM text generation**.

1. **Every user grows a local expertise graph:** As you write code, run meetings, edit spreadsheets/images, or operate tools, IntoChat distills what worked — and what failed — into connected knowledge nodes, calibrated decision heads, and executable C# skills.
2. **Everyone can publish solved problems:** Any developer, domain expert, or SaaS vendor can export a verified expertise graph into a signed `.intochatskill` bundle (`80 KB – 20 MB`, zero private data).
3. **One install upgrades any local brain on Turn 1:** Installing a `.intochatskill` bundle immediately equips a local brain (even a 14B local model) with verified rules, routing heads, and C# procedures without cloud fine-tuning.

---

## 2. The Frozen 4-Pillar `DigitalBrain` Kernel

`framework/src/DigitalBrain` is **100% product-agnostic** and frozen at **11 single-concept files (`307 LOC`)** with zero external NuGet dependencies:

- **`Signal` & `Impulse<TSignal>(CauseId, NeuronId?, TSignal)`:** Immutable value-equality records. `CauseId` is a deterministic 16-byte `UInt128` computed via `CauseHasher.FromSignal(signal)`.
- **`INeuron`:** Topologically blind actor (`ProcessAsync(ReadOnlyMemory<Signal>, ct)` → `IAsyncEnumerable<Signal>`).
- **`ISynapse`:** Pure directed edge (`SynapseId`, `NeuronTarget Source`, `NeuronTarget Target`).
- **`IBrain`:** Self-contained aggregate root (`MountAsync`, `ConnectAsync`, `SendAsync`, `AskAsync<TReply>`, `PropagateAsync`, `On<TSignal>`, `LearnAsync(CauseId, Outcome)`).

### `DigitalBrain.Engine` — Membrane Physics & Plasticity

`framework/src/DigitalBrain.Engine` compiles active `WeightedSynapse` routes into a Compressed Sparse Row (CSR) lookup table (`CsrSynapseField`) for `O(out-degree)` reflection-free conduction:

- **Myelinated (`WeightedSynapse.Pin<T>`):** Deterministic `1:1` conduction immune to hub damping and homeostatic drift, ensuring OS commands never silently drop — while remaining vetoable by `IResonanceSynapse` guards or inhibition.
- **Plastic (`WeightedSynapse.Plastic<T>`):** Competes via $\tanh$ activation, signal-scoped excitatory hub damping, and `RowExcitatoryBudget` homeostasis.
- **Inhibitory (`WeightedSynapse.Inhibit<T>`):** Conducted undamped; triggers a hard veto (`-1.0f`) so deprecated tools or rules are muted in **1 turn** without erasing audit history.
- **Zero-Crossing 3-Factor Hebbian Plasticity & `CausalStdpRule`:** Eligibility traces are independent of $|w_{uv}|$ so weights cross smoothly between positive and negative polarity under `VerificationReward` $R \in [-1, +1]$. On positive outcomes, `CausalStdpRule` synthesizes direct shortcut edges ($A \to D$) across multi-hop chains ($A \to B \to C \to D$), collapsing slow LLM reasoning into `< 1 ms` System-1 reflexes.
- **Fractal `BrainNeuron` & `KnowledgeMerger`:** Any `IBrain` can be mounted as an `INeuron` inside a parent brain with hierarchical credit propagation, and `KnowledgeMerger` rebases incoming `KnowledgeId` packs while preserving `PersonalDelta` and enforcing `InhibitorySafetyWins`.

---

## 3. Universal Gauge & Venn-Abers Calibration

To share expertise graphs across different local and cloud embedding models without retraining:

- **384-D Procrustes Coordinate Gauge:** Every embedder aligns into a single canonical 384-D semantic space via Procrustes SVD against an immutable 128-landmark matrix.
- **Venn Triple-Intersection ($R \cap D \cap C$) & Venn-Abers $[p_0, p_1]$:** Candidates are scored across Resonance ($R$), Domain/Skill ($D$), and Active Context ($C$). Compact `Rank16BilinearAwr` decision heads output calibrated probability intervals $[p_0, p_1]$ and escalate cleanly to System-2 LLM reasoning whenever confidence falls below threshold or interval width $\Delta p = p_1 - p_0$ is too wide.

---

## 4. Safe Execution of External C# Skills (`AccessGate` & `[EntityContract]`)

A `.intochatskill` bundle contains untrusted external C# scripts (`ISkill`). IntoChat isolates them across five strict boundaries:

```mermaid
sequenceDiagram
    participant SKILL as Sandboxed C# Skill (os/IntoChat.Sandbox)
    participant GATE as AccessGate & NeuronSurface (os/IntoChat.Kernel AOT)
    participant CONTRACT as [EntityContract] Facade (Docs / Code / UI / VCS)
    participant NEURON as Internal Orleans Domain Grains

    NEURON->>GATE: 1. Emit durable Signal (e.g. UserMessagePosted)
    GATE->>SKILL: 2. Stream Signal to Brain.On<TSignal>() cursor
    SKILL->>GATE: 3. Call Brain.Get<IDocumentationEntity>() over IPC
    GATE->>GATE: 4. Verify consented [EntityContract]; block [Internal] & pin-vault
    GATE->>CONTRACT: 5. Route call to user's bound local MCP or CLI adapter
    CONTRACT->>NEURON: 6. Execute single-writer Orleans turn & commit state
```

1. **Native AOT Kernel Isolation:** `os/IntoChat.Kernel` compiles with `PublishAot=true` and zero Roslyn/collectible `AssemblyLoadContext`. External skills never load DLLs into the kernel process.
2. **Out-of-Process Sandbox:** `os/IntoChat.Sandbox` compiles and executes `.pe` scripts out-of-process with metadata safety verification (size limits, zero P/Invoke, allowlisted `*.Contracts` only).
3. **Two Primitives:** Skill scripts subscribe via `Brain.On<TSignal>()` and invoke domain capabilities via `Brain.Get<TContract>()`.
4. **Zero-Trust `AccessGate`:** Blocks `[Internal]` neurons, `[PersonOnly]` confirmations, `pin-vault` secrets, and any unconsented contract.
5. **Install-Time Adaptation (`SkillMastery`):** Verifies Ed25519 signatures, binds abstract `[EntityContract]`s to local tools, runs BDD `.feature` verification in isolation, and mounts the skill cleanly.

---

## 5. Anatomy of a `.intochatskill` Bundle (`80 KB – 20 MB`)

```text
intochat/codebase-guardian@1.0.0  (Ed25519 Signed, 0 Private Data)
├── Manifest & EvalCertificate    # Publisher signature, consented contracts, verified Pass@1
├── ExpertiseGraph                # Distilled principles, fast routing weights & C# rules
├── Scripts/ (C# ISkill)          # Sandboxed Brain.On<TSignal>() / Brain.Get<TContract>() workflows
└── Features/ (BDD Proof)         # Executable .feature scenarios verified before activation
```
