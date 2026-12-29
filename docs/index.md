# IntoChat Documentation

IntoChat is an AI-native Operating System built on the product-agnostic **`DigitalBrain`** cognitive runtime (`framework/`).

## North Star & Strategy

- [Product Vision (v1.0 & v2.0)](../VISION.md): core thesis, 4 orthogonal invariants, GoLive → AfterGoLive rollout, and v2.0 sovereign horizon.
- [Compounded General Intelligence](general-intelligence.md): `DigitalBrain` physics, Procrustes gauge, Venn-Abers calibration, `.intochatskill` bundles, and `AccessGate`.
- [IntoChat OS v2.0 Blueprint](v2/README.md): Sovereign Decentralized Ecosystem manifesto, 4-Ring micro-OS, `MeshValue`/`MeshRef`/`MeshCow`, `SovereignCausalLedger`, and 12-vector red-team hardening.
- [Autonomous Development Workflow](development-workflow.md): GitHub Milestones/Epics/Sub-issues, Antigravity + Stitch Loop division of labor, FigCraft sync, and GitHub Packages.
- [Design System & Product Spec](../design/README.md): canonical `WarmPaper` design language ([DESIGN.md](../design/DESIGN.md)), product behavior ([SPEC.md](../design/SPEC.md)), and FigCraft export runbook ([EXPORT.md](../design/EXPORT.md)).

## Technical Reference

- [Getting started](getting-started.md): run IntoChat from a clone.
- [Concepts](concepts.md): brain, where it runs, connection, capability, friends and groups, app, Ino.
- [Architecture](architecture.md): 5-layer topology and runtime composition.
- [Modules & Software](modules.md): `ISoftware` packages, connectors, and capabilities.
- [Ino and memory](ino-and-memory.md): the agent and `RelateDB` private memory.
- [Calls](calls.md): LiveKit rooms, live speaker-attributed transcription, and group assistant.
- [Sandbox and live behaviors](sandbox-and-live-behaviors.md): out-of-process `.pe` scripts and reactive behaviors.
- [Self-hosting and .NET Aspire](self-hosting.md): container hosting, Aspire Software Projector, and package distribution.
- [Deployment and Pulumi IaC](deployment.md): environment deployment and Pulumi synthesis.
- [Native AOT readiness](native-aot-readiness.md): Native AOT compilation (`PublishAot=true`) and desktop packaging.
- [Go-public launch checklist](go-public-launch-checklist.md): pre-release automated & external gates.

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
