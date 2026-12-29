# Knot-Based General Intelligence — Mathematical Basis & Hardware Compute Partition

- **Related:** [general-intelligence.md](general-intelligence.md) · [hardware-and-alternative-compute.md](hardware-and-alternative-compute.md) · [docs/specs/digitalbrain-spec.md](../specs/digitalbrain-spec.md) · [benchmarks.md](benchmarks.md)

---

## 1. Premise: Resonance Topology Over Dense Matrix Multiplication

Biological cortex computes at **~20W total (~3W cortical thinking)** via sparse wave interference, phase resonance, and local Hebbian plasticity, whereas exascale dense-matrix clusters burn megawatts. IntoChat's General Intelligence replaces monolithic weight matrices with a **Split-Graph Fractal Node Architecture** whose workloads are partitioned across CPU cores, GPU Tensor cores, GPU CUDA cores, and out-of-process sandboxes.

---

## 2. The 7-Layer Node GI Architecture

```mermaid
flowchart TB
    L1["Layer 1: Node Ontology<br/>Discrete addressable nodes + 'Shared Sunset' zero-duplication DAG"]
    L2["Layer 2: Multi-Compass Perceptual Interface<br/>Parallel local embedders -> arithmetic centroid"]
    L3["Layer 3: Mathematical Basis & Learning<br/>Graph Laplacian L = D - A + bounded local Hebbian plasticity"]
    L4["Layer 4: Split-Brain Dual-Graph Engine<br/>Graph A (CAS Memory DAG) vs Graph B (CSR Resonance Compute)"]
    L5["Layer 5: Fractal Generative Dynamics<br/>RuleExpression promotion (Level N -> N+1, box-counting D ~ 1.36)"]
    L6["Layer 6: Hardware-Aligned Compute Partition<br/>GPU Tensor (batched cosine) · CPU SIMD (sparse waves) · Background Sleep"]
    L7["Layer 7: Live Observatory & Actuation<br/>Typed [EntityContract] actuation & MCP bindings"]
    L1 --> L2 --> L3 --> L4 --> L5 --> L6 --> L7
```

---

## 3. Core Mathematical Mechanics

1. **"Shared Sunset" Zero-Duplication Ontology:** Raw files/media exist once as content-addressed `FastCDC` nodes (`Cid`). Each participant's experience is a lightweight `ContextNode` linked to that shared content node — experience is phase coincidence across context rays, never duplicated raw blobs.
2. **Graph Laplacian Eigenbasis ($\mathcal{L} = D - A$):** Smooth background structure concentrates in low-frequency spectral modes while sharp object/structural boundaries concentrate in high-frequency eigenmodes, enabling basis reuse across task classes rather than per-input caching.
3. **Bounded Local Hebbian Plasticity (Anti-Seizure Guard):**
   $$\Delta w_{ij} = \begin{cases} +\eta_+ \cdot a_i a_j (w_{\max} - w_{ij}) & \text{if } a_i > \theta \land a_j > \theta \\ -\eta_- \cdot w_{ij} & \text{otherwise (passive decay)} \end{cases}$$
   Enforcing weight caps ($w_{\max}$) and per-node synaptic resource competition ($\sum_j w_{ij} \le C$) prevents unbounded Hebbian saturation.
4. **Non-Destructive Forgetting & Inhibition:** Deprecated facts/rules are muted in 1 turn via inhibitory edges (`-1.0f`) rather than erasing historical lineage.
5. **Fractal Generative Promotion:** Recurring `StablePattern`s (overlap $> 80\%$) promote from Level $N$ to Level $N+1$ as composable `RuleExpression` trees so memory scales with **rule complexity** rather than raw data volume.

---

## 4. Silicon Execution Unit Matrix

| Hardware Unit | Strength | Assigned GI Workload | Strictly Forbidden |
| :--- | :--- | :--- | :--- |
| **GPU Tensor Cores** | Coalesced FP16/BF16/INT8 GEMM | Batched `[N, D]` cosine sweeps (`< 2 ms`); local embedder/LLM forward passes | Branch-heavy sparse graph traversal, AST evaluation |
| **GPU CUDA / SIMD** | Regular parallel reductions | Vector L2 normalization, multi-compass centroid, Top-$K$ filtering, offline sleep CSR decay | Pointer-chasing C# object graphs |
| **Multi-Core CPU (AVX-512 / NEON)** | Deep branch prediction, L1/L2 cache | Hot `ResonanceEngine.Propagate` (~5% active frontier), `HebbianConsolidator`, `RuleExpression` evaluation | Brute-force unindexed dense scans |
| **Out-of-Process Sandbox** | OS namespace / `seccomp` isolation | Runtime compilation & execution of untrusted `.pe` C# skills (`<= 1 MiB`) | Direct filesystem/socket/kernel memory access |
| **Mobile ARM64 SoC** | 3–8W unified memory, NEON | Pocket sparse resonance (`< 500 MB` RAM); bursts heavy compass batches to Home RTX/GB10 over `:7443` | Unbounded raw payload caching |
