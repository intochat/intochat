# ADR-0009: Iroh QUIC in a Native Rust Library Is the Mesh Transport

- **Status:** Accepted
- **Date:** 2027-01-02
- **Horizon:** v1.0 & v2.0

## Context
Two IntoChat installs must reach each other's kernel without a typed address, at home and from another network. The repository described several transports at once: WireGuard, `System.Net.Quic`, a relay named `BlindMeshRelay`, a LAN beacon on port 41973 and an mTLS listener on port 7443. None of them exists as working code:

- `BlindMeshRelay`, the LAN beacon and the WireGuard tunnel supervisor were deleted on 2026-12-23 (commit `9724e58b68`). Only field and enum names are left. The invite fills its WireGuard key field with random bytes.
- No code uses `System.Net.Quic`.
- `MeshKestrelExtensions` can configure an mTLS endpoint on port 7443, but nothing calls it, so the kernel does not listen there. The package still registers the client half, which therefore has no kernel to answer it.

What does exist is the Rust library `native/intochat_net` on Iroh 1.7.0. Its tests and the mesh package's specs pass messages between two nodes on one machine. The kernel does not yet start a node for peer traffic.

## Decision
- **One transport.** Peer traffic runs over Iroh QUIC through `native/intochat_net`, called from C# by source-generated P/Invoke.
- **One protocol.** `intochat/tunnel/1` is a stream tunnel that carries HTTP, server-sent events and WebSocket. It ends only at the far kernel's own loopback port. It forwards to no other port, and the near end opens no listening port. The tunnel is still to be built. The protocols in the library today (`intochat/envelope/1`, `intochat/blob/1` and the `iroh-blobs` protocol) are removed as it is built.
- **Access is decided at the far end.** The QUIC handshake proves the caller's node id. The far kernel looks that id up in its own peer record and applies the scopes and limits written there. The caller sends no signed grant. Rust moves bytes and refuses nodes that are not paired; managed code decides what a paired node may use.
- **These stay out:** WireGuard, `System.Net.Quic`, `BlindMeshRelay`, the LAN beacon on port 41973 and the mTLS listener on port 7443. What is left of them in code is deleted, not finished.

**Not decided here:** whether the project runs a relay server. Without a relay, two devices connect only when one can reach the other directly, as on the same network.

### Reasons
- The code exists, builds and is tested. No alternative has working code here.
- One dependency, licensed MIT or Apache-2.0, brings QUIC, UDP hole punching, a relay protocol and node identity by Ed25519 key.
- It runs in user space, so it needs no TUN device and no administrator rights.

## Rejected Alternatives
- **WireGuard:** Needs a TUN device or administrator rights. It also joins whole machines at the IP level, where this product needs one port and access per scope.
- **`System.Net.Quic`:** Microsoft ships its native library only for Windows, asks for a package on Linux, and [leaves other platforms outside its test matrix](https://learn.microsoft.com/en-us/dotnet/fundamentals/networking/quic/quic-overview). macOS support is partial and goes through Homebrew. It has no hole punching, relay or node identity.
- **`BlindMeshRelay`:** A relay protocol of our own to design, secure and run. Iroh already has one, and its relay carries only encrypted traffic.
- **LAN beacon on port 41973:** An unauthenticated broadcast, useful only on one network.
- **mTLS listener on port 7443:** Needs an open TCP port and a typed address, and does not cross NAT.

## Consequences & Ratchet
- **Positive:** One way in to secure and test. A device's network identity is its key, not its address. A package cannot open a path to any other port on a peer.
- **Trade-offs:**
  - Continuous integration needs a Rust toolchain.
  - Each platform needs its own native library. CI builds only linux-x64 today. The release packager copies the library when it finds one and says nothing when it does not.
  - The C interface is a hand-kept boundary: the Rust exports, the C header and the C# imports must change together, and a mistake there can crash the process.
- **Wire types kept but unused.** Published types in `sdk/IntoChat.Sdk.Cloud/Mesh` keep these members so that older readers still work. None of them selects a transport. The kernel still reports `DirectTls7443` and still puts random bytes in the invite's WireGuard key; both stop when the port 7443 leftovers are deleted.
  - `MeshPeerTarget.WireGuardPublicKeyBase64` and `WireGuardEndpointHint`
  - `HostMeshTunnelMode.UserspaceWireGuard`, `DirectTls7443` and `BlindRelayFallback`
  - `HostMeshPeerRoute.WireGuardEndpointHint`
  - `HostMeshTunnelStatus.LocalWireGuardPublicKeyBase64` and `IMeshSettingsPort.LocalWireGuardPublicKeyBase64`
  - `SovereignPeerCard.WireGuardCurve25519PublicKeyBase64`
- **Permanent Ratchet / Verification:** `WaveCMeshAndCryptoRatchetFacts` holds the Iroh crate, its permissive license list and source-generated P/Invoke. `MeshPackageFacts` holds the package's README, descriptor and manifest to what the code has and keeps WireGuard, `BlindMeshRelay` and the beacon port out of them.
