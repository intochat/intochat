# Immutable AI Auditability (`SovereignCausalLedger`)

> **Parent Index:** [docs/v2/README.md](README.md)

---

## 1. Threat Model: Stopping Autonomous Agents from Covering Their Tracks

Any safety countermeasure or log file that lives inside the same mutable authority domain as an autonomous AI agent can be edited, truncated, or reversed by that agent under prompt injection or misaligned goal-seeking.

- **Mutable local logs** fail as soon as an agent has shell/filesystem access or escapes its sandbox.
- **Writing every log line to a public L1 blockchain** fails on latency (`1–12s`), gas cost, and catastrophic privacy leakage.

IntoChat OS v2.0 uses **Three Orthogonal Cryptographic Barriers** delivering `< 50 ms` witness finality, near-zero amortized anchor cost, and zero plaintext privacy leakage.

---

## 2. The 3-Barrier `SovereignCausalLedger`

```mermaid
sequenceDiagram
    participant Agent as Assistant (Ring-2 / Ring-3)
    participant R0 as Ring-0 Kernel Interceptor + TPM2
    participant Wit as 3-of-5 Mesh Witness Peers<br/>(Phone + Friend/Mesh Nodes)
    participant L1 as Public Decentralized L1<br/>(Taproot / Monero / Anchor)

    Agent->>R0: Request High-Impact Tool / Signal (Shell, HTTP, Wallet, Mount .pe)
    Note over R0: Barrier 1: Agent has ZERO write handle to ledger.<br/>TPM2 monotonic counter increments C_n -> C_n+1.<br/>H_n = BLAKE3(H_n-1 || C_n || CauseId || ActionCid)
    R0->>Wit: Barrier 2: Multicast 64-byte Blinded Root over BlindedRelay (ZERO plaintext)
    Wit-->>R0: Threshold 3-of-5 Co-Signed WitnessQuorumReceipt (< 40 ms)
    R0->>Agent: Release Tool Execution (or Block on Equivocation / Budget Exceeded)
    Note over Wit,L1: Barrier 3 (Hourly): Wesolowski VDF + MMR Rollup of blinded roots -> 1 L1 Anchor Tx
```

### Barrier 1 — Ring-0 Structural Non-Reachability & Hardware `TPM2` Monotonic Sealing
- **Assistant**, `ISoftware` packages, and `.pe` scripts run in Ring-2/3 with **zero capability handle** to `brain.audit.wal`.
- Every `Impulse<TSignal>`, `IToolExecutionGate` decision, outbound socket connect, and file mutation crosses Ring-0 `BrainCallInterceptor`, chaining:
  $$H_n = \text{BLAKE3}\bigl(H_{n-1} \parallel C_{\text{TPM2}}(n) \parallel \text{CauseId} \parallel \text{ActorDid} \parallel \text{PayloadCid}\bigr)$$
- Signed by a non-exportable TPM2 / Secure Enclave Audit Key bound to a hardware forward-only NV monotonic counter $C_{\text{TPM2}}(n)$.

### Barrier 2 — Sub-50ms Off-Box Witness Entanglement (`3-of-5` Quorum)
- Before releasing high-impact side effects (shell exec, external HTTP write, wallet spend, `ISoftwareHost.MountAsync`, permission changes), Ring-0 sends a **blinded `64-byte` commitment** `(EphemeralAuditSlot, n, H_n, Sig)` over `BlindedRelay` to `3-of-5` independent Witness Peers (e.g., owner's phone + friend/diverse mesh nodes).
- Witnesses never see plaintext prompts, files, or tool arguments.
- **Equivocation Kill-Switch:** If a compromised node later rewrites local disk history to `H'_n`, Witnesses detect `H_n != H'_n` at sequence `n`, emit a cryptographic `EquivocationAlert`, freeze the node's mesh `UCAN` capabilities, and alert the owner's phone.

### Barrier 3 — Sequential Proof-of-Time (`Wesolowski VDF`) + Hourly L1 Blockchain Anchor
- A continuous **Wesolowski Verifiable Delay Function** binds consecutive epochs to irreversible sequential squaring time, and hourly Witness Quorums roll up thousands of blinded roots into a single 32-byte Merkle Mountain Range (MMR) root anchored on a decentralized L1 blockchain.

---

## 3. Offline Resilience, Backpressure & Forensic Time-Travel

- **Offline Mode (`OfflineTpmOnly`):** On an airplane with 0 witnesses reachable, Ring-0 continues sealing against the local TPM2 monotonic counter while gating high-risk irreversible actions behind physical confirmation on the Ring-0 Hardware Trust Bar. Reconnecting verifies an unbroken monotonic sequence.
- **Anti-Flooding Backpressure:** Ring-0 enforces a strict per-minute causal action token bucket; runaway agents freeze before saturating disk or witness bandwidth.
- **Forensic Time-Travel Inspector:** Built into Settings/Console so users can scrub backward through **Assistant**'s causal timeline with plain-language tool diffs and green **Witness-Verified / L1-Anchored** badges.
