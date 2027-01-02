# Corrections for step A15

Step A15 in [VISION-AND-PLAN.md](VISION-AND-PLAN.md) applies every line here and then deletes this file. Other steps add their lines under their own heading.

One line per correction: file and line, the text today, the true text, the evidence. Line numbers are from the day the line was written, so search for the quoted text. An accepted ADR gets a dated note and no other change.

## E1: mesh transport

"Tunnel" in a true text means the tunnel of ADR-0009. Use that text only if the tunnel was built (step E4); otherwise say that it is planned.

- `docs/v2/memory-and-mesh.md:65` · **Today:** "Implemented in pure `.NET 11` NativeAOT (`:7443` TLS 1.3 mTLS + X25519 WireGuard + `System.Net.Quic` + stateless `BlindMeshRelay` + TCP/TLS fallback):" · **True:** "Peer traffic uses one transport: Iroh QUIC through the Rust library `native/intochat_net`, called from .NET by P/Invoke (ADR-0009). Of the three postures below, only the direct one is built." · **Evidence:** [ADR-0009](../adr/0009-iroh-native-mesh-transport.md); `native/intochat_net/Cargo.toml`; commit `9724e58b68` deleted `BlindMeshRelay` and the WireGuard supervisor
- `docs/v2/memory-and-mesh.md:52` · **Today:** "(E2EE QUIC / WireGuard)" · **True:** "(Iroh QUIC)" · **Evidence:** [ADR-0009](../adr/0009-iroh-native-mesh-transport.md)
- `docs/v2/memory-and-mesh.md:69` · **Today:** "Direct QUIC / WireGuard `:7443`" · **True:** "Direct Iroh QUIC over UDP". Remove "`5–30 ms`" unless a measurement is named · **Evidence:** [ADR-0009](../adr/0009-iroh-native-mesh-transport.md); no measurement found in the repository
- `docs/v2/memory-and-mesh.md:70` · **Today:** `BlindedRelay`, "2-Hop Oblivious QUIC (MASQUE / Sphinx)", listed like the built posture · **True:** mark the row "not built" · **Evidence:** no code for it in `sdk/`, `os/`, `software/`, `native/` or `ui/lib/`
- `docs/v2/memory-and-mesh.md:71` · **Today:** `ParanoidMixnet`, "3-Hop Loopix Mixnet", listed like the built posture · **True:** mark the row "not built" · **Evidence:** no code for it in `sdk/`, `os/`, `software/`, `native/` or `ui/lib/`
- `docs/v2/README.md:67` · **Today:** "3-Posture Transport (Direct/Blinded/Mixnet)" · **True:** "Direct transport (Iroh QUIC); blinded and mixnet postures are later ideas" · **Evidence:** [ADR-0009](../adr/0009-iroh-native-mesh-transport.md)
- `docs/v2/README.md:82` · **Today:** "Pure `.NET 11` NativeAOT 3-posture transport (`DirectFast`, `BlindedRelay`, `ParanoidMixnet`)" · **True:** "Iroh QUIC transport in the Rust library `native/intochat_net` (direct posture only)" · **Evidence:** [ADR-0009](../adr/0009-iroh-native-mesh-transport.md)
- `docs/v2/README.md:94` · **Today:** "3-posture oblivious transport" · **True:** "mesh transport" · **Evidence:** [ADR-0009](../adr/0009-iroh-native-mesh-transport.md)
- `docs/v2/sovereign-os.md:54` · **Today:** "(:7443 mTLS / WG / Mixnet)" · **True:** "(Iroh QUIC)" · **Evidence:** [ADR-0009](../adr/0009-iroh-native-mesh-transport.md)
- `docs/v2/ecosystem-and-security.md:21` · **Today:** "Per-tab network compartments (`Direct`, `WireGuard`, `ParanoidMixnet`)" · **True:** remove `WireGuard`, and mark per-tab compartments "not built" · **Evidence:** [ADR-0009](../adr/0009-iroh-native-mesh-transport.md); no code for it in `sdk/`, `os/`, `software/`, `native/` or `ui/lib/`
- `docs/v2/ecosystem-and-security.md:32` · **Today:** "3-Posture Transport (`BlindedRelay` default; `ParanoidMixnet` 3-hop Loopix + Poisson cover traffic for payments/whistleblowing)" · **True:** "No defence is built. Iroh encrypts the traffic but does not hide who talks to whom." · **Evidence:** [ADR-0009](../adr/0009-iroh-native-mesh-transport.md)
- `docs/v2/ecosystem-and-security.md:37` · **Today:** "`:7443` TCP/TLS fallback" · **True:** "Iroh relay over HTTPS when UDP is blocked, where a relay is set up". If no relay was built (step E6a), "no fallback is built" · **Evidence:** [ADR-0009](../adr/0009-iroh-native-mesh-transport.md); nothing calls `os/IntoChat.OS/Custody/Host/Mesh/MeshKestrelExtensions.cs`
- `docs/adr/0006-single-node-orleans-micro-silo.md:11` · **Today:** "over the decentralized mesh (`:7443`) or IntoChat Cloud relay" · **True:** keep the text and add a dated note: "The mesh transport is Iroh QUIC (ADR-0009). Nothing listens on port 7443." · **Evidence:** [ADR-0009](../adr/0009-iroh-native-mesh-transport.md)
- `docs/specs/isolation-and-custody.md:16` · **Today:** "over P2P Mesh (`:7443`)" · **True:** "over the peer tunnel (ADR-0009)" · **Evidence:** [ADR-0009](../adr/0009-iroh-native-mesh-transport.md)
- `docs/research/general-intelligence-math.md:49` · **Today:** "over `:7443`" · **True:** "over the peer tunnel (ADR-0009)" · **Evidence:** [ADR-0009](../adr/0009-iroh-native-mesh-transport.md)
- `VISION.md:65` · **Today:** "3-Posture Oblivious Transport" · **True:** "one Iroh QUIC transport (ADR-0009)" · **Evidence:** [ADR-0009](../adr/0009-iroh-native-mesh-transport.md)
- `.agents/skills/intochat-loop/SKILL.md:15` · **Today:** "(`0001`–`0008`)" · **True:** "(`0001`–`0009`)", or the last ADR by then · **Evidence:** `docs/adr/README.md`

## C-A7a: command-line model providers

- `docs/adr/0008-zero-markup-byo-ai-cut-opencode.md:11` · **Today:** "Support zero-markup BYO bridges for **`Gemini CLI`**, **`Antigravity`**, **`Claude Code CLI`**, **`Codex CLI`**" · **True:** keep the text and add a dated note: "Gemini CLI was removed (step C-A7a). The Antigravity bridge is built: text only, no tools, no attachments. Claude Code and Codex follow in steps C-A7b and C-A7c." · **Evidence:** `software/intochat/assistant/Internal/Providers/CommandLineProviders.cs`; `software/intochat/assistant/Specs/CommandLineProviders.feature`
- `docs/specs/product-spec.md:47` · **Today:** "First-class bridges for **`Gemini CLI`**, **`Antigravity`**, **`Claude Code CLI`** (`~/.claude`), and **`Codex CLI`** (`~/.codex`)." · **True:** "A text-only bridge for **`Antigravity`**, for use on the person's own computer." Add Claude Code and Codex only if C-A7b and C-A7c are done by then, and name no Gemini CLI · **Evidence:** `software/intochat/assistant/Internal/Providers/CommandLineProviders.cs`
- `docs/research/market-and-persona-validation.md:13` · **Today:** "Zero-markup BYO `Claude CLI` / `Codex` / `Antigravity` / `Gemini CLI` / `OpenRouter`" · **True:** remove `Gemini CLI`, and name `Claude CLI` and `Codex` only if C-A7b and C-A7c are done by then · **Evidence:** `software/intochat/assistant/Internal/Providers/CommandLineProviders.cs`

## A2b: the published Native AOT kernel starts

- `docs/specs/isolation-and-custody.md:52` · **Today:** "(verified by `OrleansAotRegistrationCompletenessFacts`)" · **True:** that test is gone and never looked at suppressions. Say: "Every closed codec Orleans needs in the published kernel is derived by `OrleansAotClosureGenerator` and checked by `OrleansAotClosureFacts`; `AotKernelFacts` starts the published kernel." · **Evidence:** `sdk/IntoChat.Generators/Orleans/OrleansAotClosureGenerator.cs`; `tests/IntoChat.Architecture.Tests.Unit/OrleansAotClosureFacts.cs`; `tests/IntoChat.Tests.E2E/Kernel/AotKernelFacts.cs`
