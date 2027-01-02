# IntoChat Documentation

IntoChat is an AI-native Operating System built on the frozen, product-agnostic **`DigitalBrain`** cognitive runtime (`framework/`).

## 1. North Star & Strategy

- [Product Vision (v1.0 & v2.0)](../VISION.md) — Core thesis, 4 orthogonal invariants, GoLive → AfterGoLive rollout, and v2.0 sovereign horizon.
- [Vision and Implementation Plan](plans/VISION-AND-PLAN.md) — The one plan being built: milestones M0–M4, step cards, app cards and owner decisions.
- [IntoChat OS v2.0 Blueprint](v2/README.md) — Sovereign Decentralized Ecosystem manifesto, 4-Ring micro-OS, `MeshValue`/`MeshRef`/`MeshCow`, `SovereignCausalLedger`, and 12-vector red-team hardening.

## 2. Normative Specs (`docs/specs/`)

- [Product & Feature Specification](specs/product-spec.md) — Dual windowing, CommandPalette, 5 messaging modes, voice/calls, AI fabric, bidirectional MCP, and `ArtCraft` studios.
- [DigitalBrain & DGI Specification](specs/digitalbrain-spec.md) — Frozen kernel, CSR conduction, unified Orleans persistence, Venn-Abers calibration, `GiTurnReceipt`, and 4-layer hybrid memory.
- [Assistant, Memory & Voice Specification](specs/assistant-and-memory.md) — Assistant turn lifecycle, typed tools, contexts, `MemoryScope` lattice, 3-rung recall, and voice mode.
- [ISoftware & SDK Authoring Standard](specs/software-sdk-standard.md) — `software/<owner>/<name>/` layout, `ISoftware<TOptions, TValidator>`, `SecretSlotAuthHandler`, and `AddSoftwareHttpClient`.
- [Isolation Tiers, Custody, Sandbox & Native AOT](specs/isolation-and-custody.md) — Mechanism glossary, `SoftwareIsolation` matrix, `os/IntoChat.Sandbox` `.pe` safety, and Native AOT invariants.

## 3. Guides (`docs/guides/`)

- [Getting Started](guides/getting-started.md) — Prerequisites, `intochat.cs` CLI profiles, and `IntoChatOS:Software:*` config.
- [Autonomous Development Workflow](guides/development-workflow.md) — GitHub Milestones/Epics/Sub-issues, Antigravity + Stitch Loop division of labor, and GitHub Packages.
- [Google Stitch Loop Playbook](guides/stitch-loop-playbook.md) — Cloud sandbox setup (`eng/loop/setup-sandbox.sh`), Built-In & Custom Loop prompts, Skills config, and PR review checklist.
- [Hosting, Aspire Projection & Deployment](guides/hosting-and-deployment.md) — `tools/IntoChat.Aspire`, `os/IntoChat.Sandbox` modes, Pulumi, and GitHub Packages.
- [Go-Public Launch Checklist](guides/launch-checklist.md) — Pre-release automated and external gates.

## 4. Research, Math & ADRs (`docs/research/`, `docs/adr/`)

- [Compounded General Intelligence](research/general-intelligence.md) — Expertise graphs, `DigitalBrain` physics, `.intochatskill` bundles, and `AccessGate`.
- [Knot-Based GI Math & Hardware Compute Partition](research/general-intelligence-math.md) — 7-layer node architecture, Graph Laplacian, bounded Hebbian plasticity, and Silicon Execution Unit Matrix.
- [Hardware Market & Alternative Computation Substrates](research/hardware-and-alternative-compute.md) — Supply-chain chokepoints, 6 post-silicon substrates (photonic, ReRAM, phononic, mechanical, fluid, quantum), 5D quartz storage, and biological wave computation.
- [Empirical Benchmarks & Hardware Proofs](research/benchmarks.md) — Local Qwen 14B cognitive gym (`5.3% → 100% Pass@1`), cold-brain transfer, and zero-drop rolling kernel proofs.
- [Market, Persona & Founding Routing Validation](research/market-and-persona-validation.md) — Persona beachhead fit, pricing validation, and *Jeff vs. Van* routing origin.
- [Architecture Decision Records (ADRs)](adr/README.md) — Settled decisions (`0001`–`0008`) with explicit rejected alternatives.
- [Authoring Templates](_templates/adr-template.md) — Reusable templates for ADRs, specs, and research notes (`docs/_templates/`).

## 5. Design System & Agent Contracts

- [Design System (`design/DESIGN.md`)](../design/DESIGN.md) · [FigCraft Export Runbook (`design/EXPORT.md`)](../design/EXPORT.md)
- [Universal Agent Instructions (`AGENTS.md`)](../AGENTS.md) · [Contributing (`CONTRIBUTING.md`)](../CONTRIBUTING.md)
