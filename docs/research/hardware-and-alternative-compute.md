# Hardware Market, Supply-Chain Chokepoints & Alternative Computation Substrates

- **Related:** [general-intelligence-math.md](general-intelligence-math.md) · [benchmarks.md](benchmarks.md) · [docs/v2/memory-and-mesh.md](../v2/memory-and-mesh.md)

---

## 1. Silicon Supply-Chain & Hardware Market Chokepoints

Modern AI scaling is constrained less by algorithms than by concentrated physical supply chains:

- **Engineered Substrates & Photonic Wafers:** **Soitec** controls roughly `~91%` of the global engineered SOI / photonic substrate market.
- **High-Bandwidth Memory (HBM) & Advanced Packaging:** HBM3E/HBM4 yields, thermal-compression bonding, and packaging capacity remain the primary bottleneck for scaling dense-matrix GPU clusters.
- **Specialty Materials & Photoresists:** **Lithium niobate** (critical for thin-film photonics and GHz phononic waveguides) and advanced photoresists (**JSR**, **Shin-Etsu**) represent tight upstream concentration points.
- **Open-Hardware Counter-Paths:**
  - **Free-Space Optics:** Liquid-crystal Spatial Light Modulators (SLMs), polarizers, and cameras eliminate engineered waveguide substrates entirely.
  - **Hobbyist Optical VMMs:** Open designs using commodity `650 nm` laser diodes (`ML101J27`), an `ECP5` FPGA driver, and `FDS010` photodiodes demonstrate `~25 ns` vector-matrix multiplication at low cost.
  - **Open Lithography:** Carnegie Mellon's **Hacker Fab** (`$3k` DLP UV stepper at `2 µm` resolution) and OpenSilicon (`semiconductor.diy`, CERN open license) demonstrate accessible small-scale fabrication.

> **Core Market Thesis:** *Every alternative computation substrate converges on one chokepoint — signal conversion between physical domains (ADC/DAC, light-to-electric, wave-to-number, qubit-to-bit). Whoever controls the domain-conversion interface controls computation.*

---

## 2. Comparative Matrix: 6 Alternative Computation Substrates

No single post-silicon substrate dominates across all axes (speed, energy, precision, programmability, and supply independence):

| Substrate | Key Players & Milestones | Strengths | Bottlenecks & Trade-offs |
| :--- | :--- | :--- | :--- |
| **Photonic (Optical)** | **Q.ANT** (thin-film lithium niobate NPU, ~30W vs. 700–1000W GPU; Leibniz/Jülich supercomputing centers, IONOS pilot); **Lightmatter** (*Nature* 2025: `65.5 TOPS @ 78W` running ResNet/BERT/Atari without retraining); **Lightelligence PACE** (`64×64`, `3 ns`); **Neurophos** (2M modulators on `5×5 mm`, targeting 2028); 3-layer free-space SLM optical processors | Speed-of-light propagation, THz bandwidth, attojoule-scale optical matmul at large matrix sizes | Laser, modulator, and ADC/DAC conversion overhead; inference-first (weights trained electronically); photon shot-noise precision floor; Soitec & lithium niobate supply |
| **Memristor / ReRAM** | **Weebit ReRAM** (`~0.8W` modeled vs. `69W` RTX 4090; `~4 aJ`/switch; ~80× lower energy than GPU, ~280× vs. FPGA) | In-memory compute (device = weight), zero static power | Device-to-device variability, sneak currents, `~10⁶` write-cycle endurance, `4–6 bit` practical precision, still tied to silicon memory fabs |
| **Phononic & Spin-Wave (Acoustic / Magnonic)** | **Tsinghua / WUST** giant-atom superconducting qubit coupled to lithium-niobate phononic waveguide (`125 ns` delay, Purcell factor `> 40`, `arXiv:2512.16582`); GHz phononic ICs ($f \cdot Q \approx 4.22 \times 10^{13}$); **Tianjin Univ.** SAW + 2D-material multi-bit synapses; **Univ. of Arizona** topological acoustic synapse (`96.7%` on 39 params); **ARQC** acoustic resonators | GHz acoustic wavelengths are `~10⁵×` smaller than EM waves; immune to EM interference; non-reciprocal one-way routing | Lithium niobate concentration; cryogenics required for quantum acoustic regimes |
| **Mechanical Elastic-Wave** | **Univ. of Michigan** (*Science Advances*, Dec 2026): 121-cell mechanical analog network recognizing shapes/digits by resonance (`56/60` digits in simulation) | Zero silicon required; pure physical resonance | kHz operating frequency; macroscopic physical size; no clear miniaturization path |
| **Fluid / Water Reservoir** | `$100` tank + Arduino servos + camera solving XOR and short-term wave memory | Ultra-low barrier to entry; strong short-term wave dynamics | Millisecond latency, unpredictability, zero density scaling (educational/PoC only) |
| **Quantum** | **Quantinuum** (`56` qubits, `~5×10⁻⁶` error rate), **PsiQuantum** (photonic fault-tolerance roadmap) | Exponential Hilbert-space parallelism for niche algebraic/simulation problems | No fault tolerance at practical AI scale yet; extreme cryogenics & corporate/state centralization |

### Companion Foundation: 5D Optical Quartz Storage
- **SPhotonix:** Femtosecond laser voxels in fused quartz encoding 5 dimensions (3D coordinates + polarization + intensity) — **`360 TB` per DVD-sized disc** with multi-billion-year thermal stability.
- **Microsoft Project Silica:** `4.84 TB` glass plates for zero-power, immutable cold archival storage.

---

## 3. Biological Wave Computation & the `DigitalBrain` Mathematical Pivot

Neuroscience research by **Miller, Brincat & Roy** (*Journal of Neuroscience* 46(33), Aug 2026 — *Analog Cognition and Consciousness*) models cortical computation not as sequential digital switching, but as **analog wave interference across traveling cortical waves** (10–30 Hz alpha/beta templates, source/sink/spiral waves):

- **Energy Efficiency Gap:** The human brain operates at **`~20 W` total (`~3 W` cortex)** — reaching roughly **`~79%` of the Landauer thermodynamic limit** — whereas an exascale dense-matrix supercomputer (Frontier) consumes **`20 MW`** ($10^6\times$ more power).
- **Why IntoChat Solves This at the Mathematical Layer First:**
  - Dense matrix multiplication ($Y = WX$) became dominant because CMOS transistors multiply dense grids cheaply — not because it is the optimal algebra for intelligence.
  - Instead of waiting for post-silicon fabs, **`DigitalBrain`** replaces dense-matrix brute force at the **mathematical layer**: **Graph Laplacian eigenbasis ($\mathcal{L} = D - A$)**, **Hamiltonian attractor evolution**, **sparse local Hebbian resonance (`CsrSynapseField`)**, and **fractal `RuleExpression` promotion** (see [general-intelligence-math.md](general-intelligence-math.md)).
  - This runs **today** on commodity CPUs/GPUs (Tensor cores for batched cosine compass, CPU SIMD for sparse wave propagation) while remaining structurally aligned to map cleanly onto photonic, memristive, or phononic accelerators as they mature.

---

## 4. Open Simulation Tooling & Verified Primary References

### Simulation Sandboxes (Zero Hardware Cost)
- **`torchonn`** (PyTorch Optical Neural Network simulator): https://pypi.org/project/torchonn/ · https://github.com/JeremieMelo/pytorch-onn
- **`PhotonForge` Community Edition** (Photonic circuit PDK simulation): https://docs.flexcompute.com/photonforge/latest/
- **SciPy Spectral Graph Solvers:** Local CPU/GPU prototyping of Laplacian eigenbases and sparse resonance graphs.

### Verified Primary Sources
- Miller, Brincat & Roy, *"Analog Cognition and Consciousness"*, *Journal of Neuroscience* 46(33), Aug 2026: https://www.jneurosci.org/content/jneuro/46/33/e0711262026.full.pdf
- Lightmatter, *"Universal photonic artificial intelligence acceleration"*, *Nature* (Apr 2025): https://lightmatter.co/blog/a-new-kind-of-computer
- Q.ANT Photonic AI Processor (Leibniz Supercomputing Centre & IONOS pilot): https://qant.com/press-releases/leibniz-supercomputing-centre-computes-with-light-worlds-first-photonic-ai-processor-from-q-ant-goes-into-operation/ · https://www.ionos.com/newsroom/news/ionos-and-q-ant-launch-photonic-computing-pilot
- SPhotonix 5D Optical Quartz Storage: https://sphotonix.com/faq
- Tsinghua / WUST Giant-Atom Phononic Waveguide (`arXiv:2512.16582`): https://arxiv.org/abs/2512.16582
- Univ. of Michigan Mechanical Wave Intelligence (*Science Advances*, Dec 2026): https://techxplore.com/news/2026-12-mechanical-intelligence-phononic-dynamics.html
- Weebit ReRAM Next-Gen AI Architectures: https://www.weebit-nano.com/researchers-explore-next-generation-ai-architectures-using-weebit-reram
- Spectral Image Processing via Graph Laplacian Eigenvectors: https://arxiv.org/html/1801.04749v2
