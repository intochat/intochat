# ADR-0001: Keep `framework/src/DigitalBrain` Frozen at 11 Files / 307 LOC

- **Status:** Accepted
- **Date:** 2026-12-22
- **Horizon:** v1.0 & v2.0

## Context
Early prototypes accumulated ML math (`Procrustes`, `Venn`, `JacobiSvdSolver`), HTTP/identity plumbing, and product concepts inside `DigitalBrain`, threatening reusability and deterministic replay.

## Decision
Freeze `framework/src/DigitalBrain` permanently at **11 single-concept files (`307 LOC`)** with **0 NuGet dependencies** (`BrainId`, `CauseId`, `NeuronId`, `SynapseId`, `NeuronTarget`, `Outcome`, `Impulse<TSignal>`, `Signal`, `INeuron`, `ISynapse`, `IBrain`). Higher-level CSR physics live in `DigitalBrain.Engine`, Orleans distribution in `DigitalBrain.Runtime.Orleans`, and product capabilities in `sdk/` and `software/`.

## Rejected Alternatives
- **Expanding `DigitalBrain.csproj` to ~4,500 LOC with ML/FastCDC/Identity:** Rejected because it pollutes the pure functional algebra and couples external consumers to OS/AI dependencies.
- **5-file minimal draft collapsing core types:** Rejected because losing `CauseId(UInt128)` and `Outcome` breaks deterministic replay and 3-factor learning.

## Consequences & Ratchet
- **Positive:** Bit-for-bit deterministic replay; clean MIT package usable by any `.NET` project.
- **Ratchet:** `FrameworkArchitectureFacts` & `NamespacePurityFacts` in `IntoChat.Architecture.Tests.Unit`.
