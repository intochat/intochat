# Decentralized Memory Model, Fair-Share Reciprocity & Pooled AI Compute

> **Parent Index:** [docs/v2/README.md](README.md)

---

## 1. Value vs. Reference vs. Copy-on-Write (`MeshValue`, `MeshRef`, `MeshCow`)

Naive decentralized networks duplicate viral media `N` times (`1,000` viewers × `500 MB` = `500 GB`), while naive global convergent encryption leaks possession via Confirmation-of-a-File (CoF) attacks.

IntoChat OS v2.0 applies C#'s value/reference/CoW memory model at mesh scale across **three cryptographic visibility planes**:

- **`MeshValue<T>` (`<= 16 KiB`):** Inline immutable payload copied directly inside `Signal`s and deltas (zero DHT lookup, instant offline access).
- **`MeshRef` (`> 16 KiB` to multi-TB):** `96-byte` immutable capability-bearing fat pointer referencing `FastCDC` (`BLAKE3-256`) Merkle-DAG chunks in distributed CAS.
- **`MeshCowManifest` (Copy-on-Write):** Stores only parametric edit recipes (`ArtCraft`) or changed `FastCDC` chunks referencing an immutable `BaseRef` (editing 10s of a `500 MB` video saves `99.6%` storage).

```mermaid
flowchart LR
    A["Creator Alice<br/>500 MB Video"] -->|"FastCDC (~500 x 1 MiB chunks)<br/>+ 8 KB MediaMerkleManifest"| B["PinnedCustody Floor<br/>RS(4,2) = 750 MB (1.5x)<br/>Permanent Durability"]
    B -->|"96-byte MeshRef<br/>passed to 1,000 viewers"| C["Viewers 1..1,000<br/>RelateDB Memory stores<br/>ONLY 96-byte MeshRef"]
    C -->|"Streaming playback populates<br/>Fixed-Size LRU SwarmEdgeCache"| D["Parallel QUIC Swarm<br/>Auto-evicts via LRU when cool"]
    C -->|"User edits 10s<br/>in FilmCraft"| E["MeshCowManifest<br/>4 KB Recipe + 2 MB audio<br/>(99.6% space saved)"]
```

### Three Cryptographic Visibility Planes

| Plane | Use Cases | Sealing | Deduplication Scope | CoF Resistance |
| :--- | :--- | :--- | :--- | :--- |
| **Plane 0: `PrivateSovereign`** | Personal backups, private `RelateDB` Memory, personal photos | `ZeroKnowledgeShardSealer` (`HMAC(macKey, brainId \|\| shardIndex \|\| plaintext)` + AEAD) | Same-owner devices only (`0%` cross-user dedup) | **100% Immune** |
| **Plane 1: `CircleConvergent`** | Family Vaults, Team Workspaces, Private `Spaces` | Circle-scoped MLE + mandatory Merkle byte-offset Proof-of-Ownership + constant-time ack pacing | Within Circle only | Immune to outsiders; PoW blocks hash probing inside Circle |
| **Plane 2: `PublicCommons`** | Social posts, public video, open LLM weights, `PortableKnowledgeGraph` packs, civic evidence | `PublicSignedV1` (`BLAKE3-256` Merkle-DAG) + **OFFSystem Whitened Block Tuples** ($B_{\text{disk}} = B_{\text{data}} \oplus P_1 \oplus P_2$) | Global (`1.5x` floor + LRU swarm cache) | N/A (public); Whitened Tuples + `k <= 2` EigenTrust cache scoping |

---

## 2. Storage Reciprocity (`RS(4,2)`) & Sleeping Laptops

Systematic Reed-Solomon erasure coding cuts naive 3-copy mirroring (`3.0x`) in half while preserving 2-peer failure tolerance:

- **`RS(4,2)` (Default `>= 64 KiB`):** 4 data + 2 parity shards = **`1.5x`** total space, tolerating 2 simultaneous dead peers.
- **`RS(6,4)` (High-churn global mesh):** 6 data + 4 parity shards = **`1.67x`** total space, tolerating 4 simultaneous dead peers.
- **Anti-Free-Rider Enforcement:** Unpredictable `4 KiB` **`CompactPoR`** spot-checks + automatic parity healing + age-weighted anti-Sybil credit ramp (`0 bytes` initial unvouched credit for strangers until PoR uptime, Friend `UCAN` voucher, or refundable micro-bond).
- **Sleeping Laptops & Phones:** Delegated cleanly via a plug-and-play **Home Anchor Node** (`Spark` / `GB10` / ARM+NVMe box), **Family Circle `UCAN` quota delegation**, or automated private Monero/GHOST micro-leases.

---

## 3. 4-Tier Pooled AI Compute Fabric (Beyond NVIDIA PAIR)

```mermaid
flowchart TD
    REQ["User / Assistant Compute Request"] --> T0["Tier 0 (< 1 ms, 0 GPU W)<br/>Local DigitalBrain System-1 CSR + Compiled C# Skills"]
    T0 -->|"Novel / System-2 needed"| T1["Tier 1: Local Silicon<br/>llama.cpp / MLX / SherpaOnnx / RTX / GB10 (Air-Gapped netns=none)"]
    T1 -->|"Model too large / mobile battery"| T2["Tier 2: Trusted Circle Compute Pool<br/>Family & Friends GB10 / RTX Boxes (E2EE QUIC / WireGuard)"]
    T2 -->|"Circle busy / burst needed"| T3A["Tier 3A (Private Prompts): Confidential TEEs<br/>AMD SEV-SNP / Intel TDX + NVIDIA SPDM (Fail-Closed Attestation)"]
    T2 -->|"Sanitized public / code / render"| T3B["Tier 3B (Consumer GPUs): Redacted Split-Exec<br/>Ring-0 PII Redactor + Local Speculative Verify"]
```

- Private prompts with personal `Memory` are **hard-blocked** from non-TEE strangers and route strictly to peers passing fail-closed `DualSiliconAttestationVerifier`.
- Untrusted consumer GPUs (`Tier 3B`) receive only Ring-0 redacted public subtasks or speculative draft tokens verified mathematically by the local model, with randomized spot-check slashing.
- **Post-Silicon Horizon:** For supply-chain chokepoints and future photonic/memristive/phononic accelerator alignment, see [docs/research/hardware-and-alternative-compute.md](../research/hardware-and-alternative-compute.md).

---

## 4. 3-Posture Oblivious Network Transport

Implemented in pure `.NET 11` NativeAOT (`:7443` TLS 1.3 mTLS + X25519 WireGuard + `System.Net.Quic` + stateless `BlindMeshRelay` + TCP/TLS fallback):

| Posture | Routing | Latency | Metadata Privacy | Default Scope |
| :--- | :--- | :---: | :--- | :--- |
| **`DirectFast`** | Direct QUIC / WireGuard `:7443` | `5–30 ms` | Encrypted payload; IP pair visible | Own devices, LAN, Family `GB10` GPU pool |
| **`BlindedRelay`** | 2-Hop Oblivious QUIC (MASQUE / Sphinx) | `40–120 ms` | Hides Alice↔Bob social graph from ISPs & relays | Messenger, Spaces, Witness Receipts, `PublicCommons` |
| **`ParanoidMixnet`** | 3-Hop Loopix Mixnet (`2 KiB` Sphinx cells + Poisson cover) | `300–900 ms` | Defeats global passive ISP timing correlation | Payments, Whistleblowing, Anonymous Spaces, Sensitive Browser tabs |
