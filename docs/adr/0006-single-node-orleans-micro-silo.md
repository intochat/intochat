# ADR-0006: Single-Node Orleans Micro-Silo Per Device (Zero WAN Clustering)

- **Status:** Accepted
- **Date:** 2026-12-22
- **Horizon:** v1.0 & v2.0

## Context
Running multi-silo Microsoft Orleans clustering directly across consumer WANs/CGNATs causes split-brain membership failures, NAT traversal instability, and unacceptable operational complexity.

## Decision
Each device embeds **one** `Orleans 10.4.2` NativeAOT micro-silo inside `os/IntoChat.Kernel`. WAN multi-silo Orleans clustering is **permanently forbidden**. All cross-device brain invocation, state deltas (`MemoryDeltaEnvelope`), and signal streaming traverse `IStreamingBrainTransport` over the decentralized mesh (`:7443`) or IntoChat Cloud relay.

## Rejected Alternatives
- **WAN multi-silo Orleans cluster across user devices:** Rejected due to CGNAT/churn split-brain failure modes.
- **Rewriting a custom actor runtime from scratch:** Rejected because single-node Orleans already provides battle-tested single-writer turn scheduling, reminders, and streams.

## Consequences & Ratchet
- **Positive:** Rock-solid local actor guarantees + clean transport separation for P2P mesh and mobile Light-Edge devices.
- **Ratchet:** `docs/specs/digitalbrain-spec.md` & `docs/v2/memory-and-mesh.md`.
