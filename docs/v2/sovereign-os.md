# Sovereign OS Architecture: Beyond Qubes OS & Subgraph OS

> **Parent Index:** [docs/v2/README.md](README.md)

---

## 1. Why IntoChat OS Does Not Need Qubes OS or Subgraph OS Underneath

High-security Linux distros like **Qubes OS** (Xen VM-per-domain) and **Subgraph OS** (Debian + `oz` namespaces) were built to contain **legacy POSIX applications with ambient authority**. That legacy assumption creates fatal trade-offs:

- **Qubes OS:** `4–8 GB` idle RAM before opening a browser, fragile GPU passthrough (crippling 4K video editing, 3D CAD, and local LLM inference), ambient POSIX authority *inside* each VM, and heavy UX ceremony (`qvm-copy`, colored borders).
- **Subgraph OS:** Brittle syscall/namespace whack-a-mole around legacy C/GTK apps with no semantic capability layer to distinguish human intent from prompt injection.

### The IntoChat v2.0 Breakthrough: Zero Ambient Authority by Construction
Every first-party and third-party IntoChat application (`ISoftware`, `.pe` reactive script, `.cwasm` studio) is built against **Object-Capability** boundaries from day one:

- **No raw POSIX filesystem paths** → Only scoped `IStorage` / `MeshRef` capabilities.
- **No raw TCP/UDP sockets** → Only declared `EgressPolicy` SNI allowlists routed through Ring-1 `MeshTransport` / `RingZeroSlotProxyHttpFilter`.
- **No plaintext secrets in app memory** → Only opaque `SecretRef` handles; Ring-0 stamps credentials strictly at the TLS socket edge.
- **No untyped IPC** → Only strongly-typed `[NeuronAlias]` contracts mediated by Ring-0 `AccessGate`, `UCAN` chains, and `DigitalBrain` synaptic guards.

| Dimension | Qubes OS | Subgraph OS | macOS / Windows | **IntoChat OS v2.0** |
| :--- | :--- | :--- | :--- | :--- |
| **Security Model** | Coarse VM-per-domain | Namespaces around POSIX apps | Ambient userland | **4-Ring Object-Capability + `DigitalBrain` Synaptic Guards** |
| **Compartment Cost** | `~1–2 GB` RAM, `3–8 s` boot | `~50–150 MB` RAM | Full user process | **`~64 KB` Neuron / `~2 MB` Wasm / `< 5 ms` spawn** |
| **Secret Isolation** | Secrets in VM RAM | Secrets in app RAM | Keychain read into app RAM | **Ring-0 Custody only (`SecretRef`; 0 plaintext in Ring-2/3)** |
| **GPU & Studios** | Severely degraded | Shared X11/Wayland risks | Full GPU, zero isolation | **Full Vulkan/EGL `ui/drm` + Air-Gapped Networkless GPU Namespace** |
| **AI Auditability** | None | None | Mutable local logs | **Ring-0 `SovereignCausalLedger` + TPM2 + `3-of-5` Witnesses** |

---

## 2. The 4-Ring Sovereign Architecture

On bare metal (`SovereignBareMetalShellMode`), `IntoChat.OS.Kernel --pid1` boots directly atop a reproducible, stripped `~25 MB` Linux 6.12+ LTS hardware-abstraction kernel (drivers, `IOMMU`, `KVM`, `Landlock`, `seccomp`, `nftables`) — with **zero systemd, zero X11, and zero glibc/GTK userland**.

```mermaid
flowchart TB
    subgraph HW["Hardware & Verified Boot Root"]
        BOOT["User-Owned UEFI Secure Boot + IOMMU/VT-d<br/>TPM2_PolicyAuthorize (PCR 7+11) + Dual-Slot A/B EROFS + dm-verity<br/>LUKS2 State Partition (Normal PIN vs Duress DecoyBrain PIN)"]
    end

    subgraph R0["RING 0 — IntoChat.OS.Kernel (--pid1, .NET 11 NativeAOT, W^X)"]
        direction LR
        K1["PID 1 Supervisor<br/>& Watchdog"]
        K2["IMasterKeyCustody<br/>& Vault Slot-Proxy"]
        K3["SovereignCausalLedger<br/>(TPM2 + Witness Audit)"]
        K4["Single-Node Orleans<br/>Micro-Silo + SealedCas"]
        K5["ui/drm KMS/EGL/Vulkan<br/>+ Hardware Trust Bar"]
    end

    subgraph R1["RING 1 — System Capability Neurons (Guarded by AccessGate)"]
        direction LR
        S1["IStorageMounts<br/>(Local/Circle/Mesh)"]
        S2["MeshTransport<br/>(:7443 mTLS / WG / Mixnet)"]
        S3["RingZeroSlotProxy<br/>Egress HTTP"]
        S4["Audio/Camera Pipe<br/>(DMA Kill-Switches)"]
        S5["Air-Gapped Local GPU<br/>Inference (netns=none)"]
    end

    subgraph R2["RING 2 — Isolated ISoftware Bounded Contexts (0 POSIX, 0 Plaintext Secrets)"]
        direction LR
        A1["Chat & Spaces"]
        A2["Commons & Truth"]
        A3["Wallet (XMR/GHOST)"]
        A4["ArtCraft Studios"]
        A5["Assistant & DigitalBrain"]
    end

    subgraph R3["RING 3 — Ephemeral Zero-Trust Sandboxes (Out-of-Process)"]
        direction LR
        U1["IntoChat.Sandbox<br/>(.cwasm Wasmtime + .pe bwrap/seccompFd)"]
        U2["Media Codec Cages<br/>(Zero-Syscall Wasm Decoders)"]
        U3["SkillVerifier<br/>(Untrusted .feature BDD)"]
        U4["kata-dragonball Micro-VMs<br/>(Optional Legacy Binaries)"]
    end

    HW --> R0 --> R1 --> R2 --> R3
```

### Key Hardware & Runtime Guarantees
1. **Immutable A/B Root (`EROFS` + `dm-verity`):** Updates write to the inactive slot (`OS-B`) and arm `LoaderEntryOneShot`. Failed health checks roll back automatically to `OS-A`.
2. **Duress PIN (`DecoyBrain`):** Entering a configured Duress PIN derives an independent LUKS2 slot booting a believable `DecoyBrain`, while the primary sovereign partition remains cryptographically indistinguishable from uniform random free space.
3. **Ring-0 Unspoofable Hardware Trust Bar (KMS Lock Curtain):** `[PersonOnly]` operations (wallet spend, mounting `.pe` code, KERI key rotation, folder leases) freeze Ring-2/3 input and render confirmation directly on a Ring-0 hardware KMS plane outside the Flutter/WebView DOM.
4. **Air-Gapped Local GPU Namespace:** Local inference daemons run with `netns=none` and only a typed Unix-socket RPC pipe to Ring-0, preventing model/driver 0-days from exfiltrating memory over the network.
5. **Ring-3 Media Codec Cages:** Untrusted `.mp4`, `.webp`, `.png`, `.pdf`, and `.ttf` decoders run inside zero-syscall Wasm (`Wasmtime`/Pulley) or `seccompFd` cages outputting only validated RGBA/PCM frames, respawning in `< 5 ms` on crash.
