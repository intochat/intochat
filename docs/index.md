# IntoChat Documentation

IntoChat is an AI-native Operating System built on the product-agnostic **`DigitalBrain`** cognitive runtime (`framework/`).

## 1. North Star & Strategy

- [Product Vision (v1.0 & v2.0)](../VISION.md) — core thesis, 4 orthogonal invariants, GoLive → AfterGoLive rollout, and v2.0 sovereign horizon.
- [Compounded General Intelligence](general-intelligence.md) — `DigitalBrain` physics, Procrustes gauge, Venn-Abers calibration, `.intochatskill` bundles, and `AccessGate`.
- [IntoChat OS v2.0 Blueprint](v2/README.md) — Sovereign Decentralized Ecosystem manifesto, 4-Ring micro-OS, `MeshValue`/`MeshRef`/`MeshCow`, `SovereignCausalLedger`, and 12-vector red-team hardening.

## 2. Normative Specs (`docs/specs/`)

- [Product & Feature Specification](specs/product-spec.md) — dual windowing, CommandPalette, 5 messaging modes, voice/calls, AI fabric, bidirectional MCP, and `ArtCraft` studios.
- [DigitalBrain & DGI Specification](specs/digitalbrain-spec.md) — frozen kernel, CSR conduction, unified Orleans persistence, Venn-Abers calibration, and 4-layer hybrid memory.
- [ISoftware & SDK Authoring Standard](specs/software-sdk-standard.md) — `software/<owner>/<name>/` layout, `ISoftware<TOptions, TValidator>`, `SecretSlotAuthHandler`, and `AddSoftwareHttpClient`.
- [Isolation Tiers & Ring-0 Custody](specs/isolation-and-custody.md) — mechanism glossary, `SoftwareIsolation` confinement matrix, and Stage-0 bootstrap invariants.

## 3. Research, Math & ADRs (`docs/research/`, `docs/adr/`)

- [Knot-Based GI Math & Hardware Compute Partition](research/general-intelligence-math.md) — 7-layer node architecture, Graph Laplacian, bounded Hebbian plasticity, and Silicon Execution Unit Matrix.
- [Empirical Benchmarks & Hardware Proofs](research/benchmarks.md) — local Qwen 14B cognitive gym (`5.3% → 100% Pass@1`), cold-brain transfer, and zero-drop rolling kernel proofs.
- [Market, Persona & Founding Routing Validation](research/market-and-persona-validation.md) — persona beachhead fit, pricing validation, and *Jeff vs. Van* empirical routing origin.
- [Architecture Decision Records (ADRs)](adr/README.md) — settled decisions (`0001`–`0008`) with explicit rejected alternatives.
- [Authoring Templates](_templates/adr-template.md) — reusable templates for ADRs, specs, and research notes (`docs/_templates/`).

## 4. Design System & Guides

- [Design System (`design/DESIGN.md`)](../design/DESIGN.md) & [FigCraft Export Runbook (`design/EXPORT.md`)](../design/EXPORT.md)
- [Autonomous Development Workflow](development-workflow.md) — GitHub Milestones/Epics/Sub-issues, Antigravity + Stitch Loop, and GitHub Packages.
- [Getting started](getting-started.md) · [Concepts](concepts.md) · [Architecture](architecture.md) · [Modules & Software](modules.md) · [Ino and memory](ino-and-memory.md) · [Calls](calls.md) · [Sandbox and live behaviors](sandbox-and-live-behaviors.md) · [Self-hosting and .NET Aspire](self-hosting.md) · [Deployment and Pulumi IaC](deployment.md) · [Native AOT readiness](native-aot-readiness.md) · [Go-public launch checklist](go-public-launch-checklist.md)

## 5-Layer Repository Topology

| Layer | Purpose | Location |
| :--- | :--- | :--- |
| **1. Framework** | Frozen product-agnostic `DigitalBrain` cognitive runtime (`11` files, `307` LOC) | `framework/src/` |
| **2. SDK** | Public `ISoftware` SDK (`IntoChat`, `IntoChat.Sdk.*`, `IntoChat.Generators`, `IntoChat.Testing`, `IntoChat.Client`) | `sdk/` |
| **3. OS & Sandbox** | Native-AOT supervisor (`IntoChat.OS`), composition root (`IntoChat.Kernel`), out-of-process `.pe` runner (`IntoChat.Sandbox`) | `os/` |
| **4. Software** | Independent owner-namespaced `ISoftware` packages + pure `*.Contracts` | `software/<owner>/<name>/` |
| **5. Tools, UI & Design** | Aspire projector & release packager (`tools/`), Flutter renderer (`ui/`), canonical FigCraft design system (`design/`) | `tools/`, `ui/`, `design/` |

## Contributing & Agent Instructions

- Human & external contributors: [CONTRIBUTING.md](../CONTRIBUTING.md)
- All coding agents (Antigravity, Stitch Loop, Jules, Codex, Claude): [AGENTS.md](../AGENTS.md)
