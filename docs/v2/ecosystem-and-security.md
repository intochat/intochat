# Sovereign Daily Ecosystem & 12-Vector Red-Team Hardening

> **Parent Index:** [docs/v2/README.md](README.md)

---

## 1. Unified UX & Zero-Friction Onboarding

- **Single Visual Language (`WarmPaper`):** Every built-in and community app renders through `design/DESIGN.md` tokens (`figcraft_tokens.g.dart` / `DesignTokens.g.cs`) and `Screen<TState>` SDUI primitives.
- **60-Second QR Family Onboarding:** Scan a family member's QR code → hardware-sealed KERI `BrainId` generates silently → auto-joins Family Storage & AI Compute Circle → 1-click Big Tech Exodus Importer (Google Drive/Photos, iCloud, WhatsApp, Chrome, Office archives).
- **Zero-Custodian Social Recovery:** 3-of-5 **Feldman Verifiable Secret Sharing (VSS)** across family/friend devices + 48–72h owner-veto KERI rotation.

---

## 2. The 7 Sovereign Ecosystem Pillars

1. **Sovereign Messenger (`IntoChat.Chat` v2):** Hybrid post-quantum **PQXDH + Double Ratchet** (1:1) and **IETF MLS (TreeKEM)** (groups), zero phone-number KYC, encrypted blind store-and-forward mesh mailboxes, and sovereign mesh backups.
2. **Anonymous Communities & Calls (`IntoChat.Spaces` + `IntoChat.Calls` v2):** Cryptographically unlinkable per-Space `PersonaDid`s, deduplicated CRDT channels (`MeshRef` `1x` storage), and `SFrame` E2EE voice/video calls with `SharedRoomOnly` **Assistant** authority for guests.
3. **Uncensorable Social, Video & Forums (`IntoChat.Commons`):** Signed `PublicCommons` `MeshRef` DAGs streamed over `SwarmEdgeCache`, **Bring-Your-Own Local Algorithm** (`DigitalBrain` Feed Lenses), and subjective **2-Stage `EigenTrust`** anti-spam without central censorship czars.
4. **Private Sovereign Money (`IntoChat.Wallet`):** Native Ring-0 **Monero (`FCMP++`) + GHOST** wallet with non-exportable hardware spend keys, PIR/local pruned balance scanning, in-chat stealth subaddress payments gated by the **Ring-0 Hardware Trust Bar**, and trustless atomic swaps.
5. **Zero-Telemetry Anonymous Browser (`IntoChat.Browser` v2):** Per-tab network compartments (`Direct`, `WireGuard`, `ParanoidMixnet`), deterministic fingerprint uniformity, and opt-in local `RelateDB` memory capture.
6. **Free, Open-Source, Agent-Native Software (`ArtCraft` Studios):** Clean-room native/WASM replacements for Adobe CC, Figma, and Microsoft 365 (`WordCraft`, `GridCraft`, `DeckCraft`, `PdfCraft`, `FigCraft`, `PhotoCraft`, `FilmCraft`, `VectorCraft`, `EffectCraft`, `SoundCraft`, `SolidCraft`, `Sculta`, `Passenger` IDE) speaking typed `INeuron` contracts and `MeshCow<T>` edit DAGs.
7. **Civic Truth & Public Accountability (`IntoChat.Truth`):** Co-indexed public procurement, municipal budgets, and court filings as immutable `PublicCommons` `MeshRef` CIDs analyzed locally with a strict **`VerbatimGroundingGate`** (every claim must link to an immutable verbatim quote).

---

## 3. 12-Vector Adversarial Red-Team Hardening Matrix

| ID | Attack / Failure Vector | Severity | Primary Mitigation |
| :-: | :--- | :---: | :--- |
| **V1** | Legal Frame-Up & Contraband Poisoning on Shared Disks | **CRITICAL** | Keyless `ZeroKnowledgeShardSealer` RS parity in sealed Ring-0 containers (`Planes 0/1`); OFFSystem whitened block tuples + `k <= 2` EigenTrust cache scoping (`Plane 2`) |
| **V2** | Global Passive Adversary (ISP / State) Traffic Correlation | **CRITICAL** | 3-Posture Transport (`BlindedRelay` default; `ParanoidMixnet` 3-hop Loopix + Poisson cover traffic for payments/whistleblowing) |
| **V3** | Deduplication Side-Channels (CoF & Timing Probes) | **HIGH** | Zero cross-user dedup on `Plane 0`; randomized Merkle byte-offset Proof-of-Ownership + constant-time ack pacing on `Plane 1` |
| **V4** | Poisoned Remote GPU Compute & Malicious Knowledge Packs | **HIGH** | Fail-closed `DualSiliconAttestationVerifier` (TEE SPDM) for private prompts; speculative spot-checks; `SkillVerifier` BDD + `PeMetadataSafetyVerifier` + `InhibitorySafetyWins` |
| **V5** | AI Audit-Ledger DoS, Offline Airplanes & Witness Collusion | **HIGH** | TPM2 monotonic offline chain + Ring-0 KMS Trust Bar gate; Ring-0 token-bucket freeze; diverse `3-of-5` witnesses |
| **V6** | Sybil Free-Riders & Sleeping Consumer Laptops | **HIGH** | Age-weighted `ReciprocityLedger` (`0` initial unvouched credit) + Home Anchor delegation / Circle `UCAN` pooling / Monero micro-leases |
| **V7** | CGNAT, Carrier UDP Throttling & Mobile Battery Death | **HIGH** | Mobile Light-Edge (`~1.5 KB` `MemoryDeltaEnvelope` + blind wakeups) + `:7443` TCP/TLS fallback |
| **V8** | Key Loss ("Mom Forgot PIN") vs. Physical Coercion | **CRITICAL** | 3-of-5 Feldman VSS + 48–72h KERI owner-veto recovery; Ring-0 **Duress PIN** booting isolated `DecoyBrain` |
| **V9** | Prompt Injection Draining Wallet or Mounting Spyware | **CRITICAL** | `AgentTurnAuthority.SharedRoomOnly` taint tracking + unspoofable **Ring-0 Hardware KMS Trust Bar** outside Flutter/WebView DOM |
| **V10** | Zero-Day Exploits in Media Parsers (`.mp4`, `.webp`, `.pdf`) | **HIGH** | Ring-3 zero-syscall Wasm (`Wasmtime`/Pulley) / `seccompFd` ephemeral media codec cages |
| **V11** | Unmoderated Social Spam vs. Plutocratic Censorship | **MEDIUM** | Subjective local 2-stage `EigenTrust` + user-steerable `DigitalBrain` Feed Lenses + adaptive micro-PoW for cold strangers |
| **V12** | Hardware Backdoors & Cold-Start Network Effect | **MEDIUM** | Coreboot/audited ARM64/RISC-V OEM roadmap + external USB/NFC Secure Element co-signing; Stage-A single-player utility (`ArtCraft` + local AI) |
