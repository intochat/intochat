# DigitalBrain & DGI Specification

- **Status:** Active
- **Owner / Area:** `area:framework`
- **Related:** [VISION.md](../../VISION.md) · [docs/research/general-intelligence.md](../research/general-intelligence.md) · [docs/research/general-intelligence-math.md](../research/general-intelligence-math.md)

---

## 1. Frozen 4-Pillar `DigitalBrain` Kernel

`framework/src/DigitalBrain` is **100% product-agnostic** and permanently frozen at **11 single-concept files (`307 LOC`)** with zero external NuGet dependencies:
- **Deterministic Causality:** Every `Signal` receives a deterministic 128-bit `CauseId` (`CauseHasher` / `ICanonicalSignal`). Replaying `AskAsync<TReply>` or `PropagateAsync` at fixed synaptic state produces bit-for-bit identical `Impulse<TSignal>` traces (`BrainReplayTester`).
- **Fractal `BrainNeuron`:** Any nested `IBrain` mounts as an `INeuron` inside a parent brain, linking `(parentCause -> childCause)` in `CausalMemory` for hierarchical credit propagation.
- **CSR Membrane Conduction (`DigitalBrain.Engine`):**
  1. **Myelinated (`WeightedSynapse.Pin<T>`, `IsPlastic = false`):** Deterministic `1:1` OS conduction immune to hub damping and drift, still vetoable by hard guards (`IResonanceSynapse.Block`) or conducted inhibition.
  2. **Plastic (`WeightedSynapse.Plastic<T>`, `IsPlastic = true`):** Competitive $\tanh$ activation with signal-scoped hub damping and `RowExcitatoryBudget` homeostasis.
  3. **Inhibitory (`WeightedSynapse.Inhibit<T>`):** Undamped conduction triggering immediate hard veto at $I^-_{u \to v} \le -0.15$.

---

## 2. Unified Orleans Runtime & Durable Cognitive State

- Host a live `DigitalBrain.Engine.Brain` + compiled `CsrSynapseField` inside `[BrainAffinePlacement]` `BrainGraphGrain` backed by `Orleans IPersistentState` dirty-synapse journaling and durable `.gbcs` snapshots (retiring volatile in-memory CSR stores so 100% of learned weights, `-1.0f` inhibitions, `stdp:*` shortcuts, and Venn heads survive restarts).
- Preserve single-RPC `OrleansBrain` turns, durable `Microsoft.Orleans.Streaming` cursors, and the fail-closed `MaxHopCount = 16` circuit breaker.

---

## 3. Resonance, Venn-Abers Calibration & Closed-Loop Plasticity

- **384-D Procrustes Universal Semantic Gauge:** Aligns local and cloud embedders into one canonical 384-D space via orthogonal Procrustes SVD over a 128-landmark reference matrix.
- **Venn Triple-Intersection ($R \cap D \cap C$) & Calibrated Abstention:** Compact `Rank16BilinearAwr` decision heads output calibrated Venn-Abers intervals $[p_0, p_1]$:
  - High confidence & narrow interval ($\Delta p < 0.12$) → `< 1 ms`, `0`-token System-1 reflex dispatch.
  - Low confidence or wide interval → clean System-2 escalation with `<= 3` crisp Zettel-Knots and a focused `<= 12`-tool `CapabilityBelt`.
- **Verification-Gated 3-Factor Plasticity:** `IBrain.LearnAsync` is gated strictly by deterministic external `VerificationReward` $R \in [-1, +1]$ (build/test/AOT exit codes, Passenger diagnostics, BDD `.feature` results, `IToolExecutionGate` blocks, or explicit owner feedback) — zero ungated LLM self-praise.
- **`CausalStdpRule` & Sleep Consolidation:** Repeatedly verified multi-hop chains synthesize direct `stdp:*` shortcuts; idle consolidation distills verified sequences into Zettel-Knots and sandbox-verified `.pe` C# reflexes.

---

## 4. Turn Receipt Telemetry & Closed-Loop Venn Recompilation

Every Assistant turn emits an immutable **`GiTurnReceipt`** recording:
- **Routing & latency:** `TurnId`, `UsedSystemOneFastPath`, `ExecutionPath` (`system-1-fast-path` vs `system-2-assisted`), `DecisionGateMode`, `ActiveVennHeadId`, `SelectedRoute`, `Confidence`, and `GateLatencyMs`.
- **Memory & offload:** `WokenZettelCount`, `EstimatedTokensOffloaded`, and `ActiveSkillIds`.
- **Closed-loop compilation:** `OutcomeStatus`, `TriggeredRecompile`, and `AutoCompileVersion`.

Every `+1.0` or `-1.0` verdict flows through `IDecisionGate.RecordOutcomeWithReceiptAsync` and `IResonanceField`:
- Positive feedback (`+1.0`) records a `KnotObservation` via `IResonanceField.Observe`; negative feedback (`-1.0`) writes a `-1.0f` `KnotInhibition` via `IResonanceField.Inhibit`.
- Automatic Venn head recompilation (`CompileHeadAsync`) triggers at the cold-start threshold (`3` outcomes without a personal head) and every `8` outcomes thereafter.

## 5. 4-Layer Hybrid Memory & `DevContainer` SWE Loop

| Layer | Substrate | Invariant |
| :--- | :--- | :--- |
| **1. `Information`** | `FastCDC` CAS (`PersonalAeadV2`) | Immutable raw bytes addressed by `Cid`; lazy-hydrated on demand |
| **2. `Memory`** | `Orleans IPersistentState` + `RelateDB` + `Qdrant` / local vector slab | Single-writer transactional authority; Zettelkasten slip-box across 8 verbatim-grounded types; vector store holds only `(MemoryId, float[384], filterTags)` pointers (zero raw PII blobs) |
| **3. `Knowledge`** | `PortableKnowledgeGraph` + `KnowledgeMerger` | Observer-invariant signed topology (`BaseWeight + PersonalDelta`, Venn heads, external `groundingCids`); zero PII or CLR types |
| **4. `Operators`** | `os/IntoChat.Sandbox` `.pe` scripts, `Presets` (`<= 3`), `IToolExecutionGate`, `ISoftware` | Bound strictly to abstract `[NeuronAlias]` contracts; Ring-0 `SlotProxyAuthBridge` injects secrets only at SNI-allowlisted TLS edges |

## 6. Verification Gates
- `dotnet test --project framework/tests/DigitalBrain.Tests/DigitalBrain.Tests.csproj -c Release`
- `dotnet test --project tests/IntoChat.Architecture.Tests.Unit/IntoChat.Architecture.Tests.Unit.csproj -c Release`
