# Workstream E: Networking spine (one identity, real pairing, per-peer scopes, one tunnel)

- **Status:** Draft, part of [DESIGN.md](DESIGN.md). Nothing in this file is built.
- **Master design:** [DESIGN.md](DESIGN.md). Its section 6 overrides this file wherever they differ.
- **Read at:** DESIGN.md was first written at `05e5e1ffa6`. This file and the other workstream files were read one commit later, at `c12f420992`.
- **Milestones (DESIGN.md section 8):**
  - **M1 Honest preview:** E1, E2, E10.
  - **M2 Daily loop and LAN cluster:** E4b.
  - **M3 Pairing:** E2a, E3, E3a, E4, E4a, E5, E6, E6a, E7, E7a, E8, E9, E12.
  - **M4 Sharing and release:** E11.
  - Step A10 (M1, workstream A) builds the native library. E10 is the review of A10's pull request and closes with it in M1. The status check on packaged builds is a "done when" line of E3.

How to read this file: every "today" fact was read from code at the paths given. Facts about iroh, Kestrel, Apple's local network rule and .NET QUIC were looked up in public documentation or in the published source of those projects, and say so. Nothing was built or run. Where a line says what the code "shows", that is a reading of the code and no test stands behind it.

---

## Goal

One networking spine that IntoChat owns.

- Every install has one durable identity: a device id, a device signing key, a display name and its own brain id.
- Two installs pair by a pasted code. A Spark with no screen pairs by a command run on the box.
- Each side keeps a record of the other: who it is, and which scopes and limits it has.
- Any HTTP, server-sent events or WebSocket client reaches the kernel of a paired peer through one Iroh QUIC tunnel. The far end decides access from its own record of the caller.
- Compute, storage and knowledge sharing all use this one path and differ only in scope.

The aim at the end: a Mac reaches the cluster's kernel on the LAN with no typed address and runs a chat completion through the tunnel. Where a relay is set up, it also reaches it from outside the LAN, with no third-party VPN carrying IntoChat traffic.

## What is true today

Read from code. Line numbers are at the second commit named at the top.

| # | Fact | Evidence |
| :-- | :--- | :--- |
| 1 | The kernel never starts an Iroh node. The transport asks for an optional node service that nothing registers. The only two places that create a node are loopback-only helpers for model blobs. | `software/intochat/mesh/MeshSoftware.cs:111`; `software/intochat/mesh/Runtime/Mesh/Blobs/IrohBlobPeerModelSource.cs:96,105` |
| 2 | With no seed, the node key is derived from the clock. | `native/intochat_net/src/iroh_node.rs:123-141` |
| 3 | The node is built with the `Minimal` preset: no relay, no address lookup. Its reported address is rewritten to `127.0.0.1`. No bind address is set, so the UDP port changes on each start. | `native/intochat_net/src/iroh_node.rs:170-180`, `:232-249` |
| 4 | The envelope protocol accepts any peer, holds up to 1024 frames of up to 16 MiB in memory, and answers only `OK`. The managed side reads into a 1 MiB buffer. | `native/intochat_net/src/iroh_node.rs:34-62`, `:182-191`; `software/intochat/mesh/Runtime/Mesh/Transport/IrohNodeHost.cs:57-62` |
| 5 | `MeshOptions.Enabled` defaults to false and is read only by `ResolveDesktopAware`, which has no caller. Nothing turns mesh on for a desktop. The Spark unit sets it. | `software/intochat/mesh/Contracts/MeshOptions.cs:6`, `:33-54`; `eng/spark/intochat-spark.service:24` |
| 6 | The mTLS listener on port 7443 is never bound. Its helpers have no caller. Every `/mesh/v1` route still asks for a client certificate, so over the kernel's plain listener the code shows a 401 for each. | `os/IntoChat.OS/Custody/Host/Mesh/MeshKestrelExtensions.cs`; `os/IntoChat.OS/Custody/Host/Mesh/MeshHttpEndpoints.cs:21-41`; `os/IntoChat.OS/Custody/Host/Mesh/MeshEndpointFilters.cs:35-39` |
| 7 | The code shows `POST /mesh/v1/envelopes` handing the envelope to the receiver and returning the sealed reply. | `os/IntoChat.OS/Custody/Host/Mesh/MeshHttpEndpoints.cs:149-157` |
| 8 | Every default install has brain id `owner`. A peer is found by comparing its peer id with the remote brain id. Two default installs can therefore never be "remote" to each other. | `sdk/IntoChat/Software/IntoChatOSNames.cs:5`; `os/IntoChat.OS/Custody/Identity/Authority/AuthorityMirror.cs:11-14`; `os/IntoChat.OS/Custody/Identity/Accounts/AccountServices.cs:84-92`; `os/IntoChat.OS/Custody/Identity/Accounts/AccountSession.cs:163-167`; `software/intochat/mesh/Runtime/Mesh/Domain/DynamicMeshTrustStore.cs:234-242` |
| 9 | Brain keys live in a dictionary and are made again after every start. Pinned keys of other brains are in memory too. | `os/IntoChat.OS/Custody/Identity/Keys/BrainKeySigner.cs:30`, `:76-102`; `os/IntoChat.OS/Bus/Relay/BrainRelayKeyDirectory.cs:32`, `:120-121` |
| 10 | Peers are kept in grain state. Grain state is in memory unless a database is present. The Spark unit turns the database package off. | `software/intochat/mesh/Runtime/Mesh/Neurons/MeshNeuron.cs:28`; `os/IntoChat.Kernel/Hosting/RuntimeHostStorageConfiguration.cs:33-37`; `eng/spark/intochat-spark.service:26` |
| 11 | The custody root key comes from a different place depending on how the kernel is launched: a key injected by the boot manifest, or DPAPI, the Keychain or a file when run directly. | `os/IntoChat.OS/Boot/KernelBootstrapHosting.cs:49`; `os/IntoChat.OS/Custody/Host/Custody/CustodyHosting.cs:34-56` |
| 12 | Many places treat a loopback caller as the owner. Two treat a missing address as trusted. | `os/IntoChat.OS/Custody/Identity/Edge/EdgeProofs.cs:59-72`; `os/IntoChat.OS/Boot/RuntimeShutdownEndpoints.cs:51-72`; `os/IntoChat.Kernel/Mcp/Tools/LocalBrainToolAuth.cs:59-64`; `software/nvidia/spark/Internal/NvidiaSparkEndpoints.cs:58-72`; `software/intochat/calls/Internal/CallsVoiceAndEndpoints.cs:2935,2986,3146`; `software/intochat/marketplace/Runtime/Workspace/Marketplace/MarketplaceSkillEndpoints.cs:68` |
| 13 | The sender mints a fresh grant for itself on every message. The verifier accepts a grant whose issuer is the caller, and counts its rate limit per grant id, so the limit never limits. | `software/intochat/mesh/Runtime/Mesh/Transport/IrohMeshTransport.cs:51-64`; `sdk/IntoChat.Sdk.Identity/Mesh/CapabilityGrantVerifier.cs:175-190` |
| 14 | The shard and manifest routes use the grant's issuer as the storage namespace and take the byte limit from the grant itself. | `os/IntoChat.OS/Custody/Host/Mesh/MeshHttpEndpoints.cs:73`, `:80`, `:89-99`, `:124-127` |
| 15 | The Mesh Devices screen shows fixed values: a speed figure, a friend code, a verification string, a storage size, a pairing address with port 7443. | `software/intochat/mesh/Internal/MeshDevicesScreen.cs:35`, `:46`, `:214`, `:232-233`, `:250`, `:260-261`, `:302` |
| 16 | The Settings invite is built from random bytes labelled as a WireGuard key. | `software/intochat/mesh/Runtime/Mesh/KernelMeshSettingsPort.cs:43-76`; called at `software/intochat/settings/Internal/SettingsScreen.cs:994` |
| 17 | The Spark gateway's only check is "the caller's address is private, loopback or in the carrier NAT range". Discovery saves a LAN address to disk. | `software/nvidia/spark/Internal/NvidiaSparkEndpoints.cs:51-72`; `software/intochat/assistant/Internal/Providers/IntoChatClusterDiscovery.cs:34-41` |
| 18 | The Allow-LAN switch writes posture `Paired`. The posture type has only `Open` and `Secured`. The Swift launcher writes the value to a different key. | `sdk/IntoChat.Sdk.Cloud/Boot/KernelBootManifest.cs:17-18`; `os/IntoChat.OS/Custody/Identity/Contracts/IIdentityProvider.cs:15-20`; `ui/macos/Runner/KernelSupervisor.swift:231` |
| 19 | The release tool copies the native library "if present" into `runtime/bin`. The kernel lives in `runtime/os`. No import resolver exists. The package copies the library from the developer's own build folder. | `tools/IntoChat.Release/Distribution/OsBundleStage.cs:116-130`; `tools/IntoChat.Release/Distribution/DistributionModel.cs:38,40`; `software/intochat/mesh/IntoChat.Software.Mesh.csproj:38-54` |
| 20 | The macOS runner has no local network usage text. The iOS runner has one. | `ui/macos/Runner/Info.plist`; `ui/ios/Runner/Info.plist:51-56` |
| 21 | The code shows a test harness that starts kernels as separate processes. The CI workflow has a step that builds the native library before the .NET tests. | `tests/IntoChat.Tests.E2E/Support/KernelProcessHarness.cs:48`; `tests/IntoChat.Tests.E2E/Kernel/KernelProcessFixture.cs`; `.github/workflows/_ci-dotnet.yaml:68,257` |
| 22 | An architecture test pins files and strings that this workstream deletes. | `tests/IntoChat.Architecture.Tests.Unit/WaveCMeshAndCryptoRatchetFacts.cs:39`, `:63-65`, `:72-74`, `:84-89` |
| 23 | The loopback proof and the presence proof mint the same caller: a person with the default login, made by the same call. The MCP endpoint accepts either proof as a presence session. A handler cannot tell a local process from the person. | `os/IntoChat.OS/Custody/Identity/Edge/EdgeProofs.cs:37-48`, `:57-72`; `sdk/IntoChat.Sdk.Identity/Access/CallerAuthority.cs:36-37`; `os/IntoChat.Kernel/Mcp/Tools/LocalBrainToolAuth.cs:40-49` |
| 24 | The gates that mean "the owner in person" today read only that caller, so the code shows a loopback process getting through them: the confirmation answer route, and the gate that lets a caller skip the confirmation of an MCP tool. | `sdk/IntoChat.Sdk.Identity/Access/Caller.cs:69-73`; `software/intochat/ui/Internal/Shell/Shared/ShellPresenceGate.cs:18-20`; `software/intochat/ui/Internal/Shell/Shared/ConfirmationEndpoints.cs:35`; `os/IntoChat.OS/Provisioning/Mcp/Tools/McpConfirmationGate.cs:27` |
| 25 | A presence token can live in an owner-only file under the home (`run/presence`); the kernel writes one when a home or a token file is configured. The token file has its own key, `IntoChatOS:Security:PresenceTokenFile`. The presence proof is registered only when the posture is `Open`. The Spark unit sets no posture key and no token file key; it names the home only through the environment variable `INTOCHAT_HOME`. | `sdk/IntoChat.Sdk.Cloud/Boot/PresenceFile.cs:11-35`; `sdk/IntoChat.Sdk.Cloud/Boot/PresenceProof.cs:17`; `os/IntoChat.OS/Custody/Identity/Accounts/PresenceProofValidator.cs:120-147`; `os/IntoChat.OS/Custody/Identity/Accounts/IdentityAuthenticationHosting.cs:38-41`; `os/IntoChat.OS/Custody/Identity/Accounts/IdentityHosting.cs:77-80`; `eng/spark/intochat-spark.service:19` |
| 26 | Four scope names exist as constants: `mesh.shard.rw`, `mesh.shard.read`, `mesh.envelope.relay` and `mesh.owner.edge`. The last has no other reference in the repository. | `sdk/IntoChat.Sdk.Identity/Mesh/CapabilityGrantVerifier.cs:10-16`; `git grep` at the same commit |
| 27 | The person-only attribute on contracts is enforced by reading the kind of caller, in three places. The code shows a loopback caller satisfying each, because of fact 23. The attribute marks 14 members in 7 contract files. | The attribute: `sdk/IntoChat/Contracts/AccessAttributes.cs:16-20`. Enforcement: `os/IntoChat.OS/Access/AccessGate.cs:15`; `os/IntoChat.OS/Access/AccessQuery.cs:18`; `software/microsoft/orleans/Filters/SiloAccessCallFilter.cs:110`. Marks: `sdk/IntoChat.Sdk.Cloud/DevBox/IDevBox.cs:48`; `sdk/IntoChat.Sdk.Sandbox/BehaviorContracts.cs:101,105,109`; `sdk/IntoChat.Sdk.Sandbox/ISoftwareHost.cs:40,43`; `sdk/IntoChat.Sdk.Sandbox/Marketplace/SkillBundleContracts.cs:69,75`; `sdk/IntoChat.Sdk.Tools/Confirmation/IConfirmations.cs:10,31,34`; `software/intochat/marketplace/Contracts/Behaviors/IBehaviorAuthoring.cs:19,22`; `software/intochat/tasks/Contracts/ITasks.cs:93` |

### Facts looked up in public documentation

| Fact | Source |
| :--- | :--- |
| iroh 1.7 `presets::Minimal` sets only the crypto provider: no relay, no address lookup. `presets::N0` adds n0's DNS and pkarr address lookup (it publishes to and resolves from n0's `iroh.link` server) and n0's four public relays. | iroh 1.7.0 published source: `src/endpoint/presets.rs:62-66`, `103-126`; `src/defaults.rs:22-44` |
| The repository builds iroh with `default-features = false`, so the `portmapper` feature (UPnP and NAT-PMP on home routers) is off. | `native/intochat_net/Cargo.toml:14` (code); iroh 1.7.0 `Cargo.toml` features |
| n0's public relays need no setup. n0 describes them as having no service level, rate limited, for development and hobby use, and unfit for production or confidential data. A relay cannot read traffic. It does see who connects to whom. | https://docs.iroh.computer/iroh-services/relays/public ; https://docs.iroh.computer/add-a-relay |
| LAN discovery comes from a separate crate, `iroh-mdns-address-lookup` (0.6.1). The iroh crate and its presets do not include it. The crate's dependency list on crates.io asks for iroh `^1.0.0`. | iroh 1.7.0 `src/address_lookup.rs:46-51`; https://docs.rs/iroh-mdns-address-lookup ; https://docs.iroh.computer/connecting/local-address-lookup ; crates.io |
| Self-hosting a relay: the `iroh-relay` binary or the `n0computer/iroh-relay` image, a TOML config, a server with a public address and a DNS name, TCP 80 and 443 with built-in Let's Encrypt, UDP 7842 for QUIC address discovery, a `/healthz` check. Access can be limited by an endpoint allowlist, an HTTP callback, or a shared bearer token (`access.shared_token`). Clients send the token with `RelayConfig::with_auth_token` and use `RelayMode::Custom`. `iroh-relay --dev` serves plain HTTP on port 3340. | https://docs.iroh.computer/iroh-services/relays/self-hosted ; iroh-relay 1.7.0 source: `src/main.rs:54-60`, `96-156`, `236-273`; `src/defaults.rs:7`; `src/relay_map.rs:232-262` |
| iroh reports the real path: `Connection::remote_id()`, `Connection::paths()`, `Endpoint::home_relay_status()` with a denial reason, `Endpoint::network_change()`. `Endpoint::net_report()` sits behind the `unstable-net-report` feature, so this design leaves it alone. The builder has `bind_addr`. | iroh 1.7.0 source: `src/endpoint.rs:371`, `1274`, `1469`, `1517-1518`, `1734`; `src/endpoint/connection.rs:1183`, `1200` |
| `System.Net.Quic` depends on MsQuic. macOS is supported only in part, through a Homebrew `libmsquic`, and is outside Microsoft's test matrix. | https://learn.microsoft.com/en-us/dotnet/fundamentals/networking/quic/quic-overview |
| Kestrel applies endpoint defaults, including connection middleware, to addresses given through `UseUrls`. | dotnet/aspnetcore source, `src/Servers/Kestrel/Core/src/Internal/AddressBinder.cs` (the address strategy applies endpoint defaults before it binds). The same pattern is in use at `os/IntoChat.Kernel/Sandbox/SandboxEdgeUnixSocketHost.cs:34-42`. |
| On macOS, a denied Local Network permission blocks unicast, broadcast and multicast traffic to the local network. mDNS is only one part of what it blocks. | Apple TN3179, "Understanding local network privacy" |

## Approach

Keep the Rust Iroh library and finish it. Do not build a second transport.

**The shape**

1. **One identity per install.** At first run the kernel creates four keys, seals each with the existing custody layer and keeps them as separate records in one folder, the key store: a device signing key (P-256), an Iroh seed (32 bytes, Ed25519), the brain key, and a publisher key (an Ed25519 seed) that signs knowledge bundles. The device key and the Iroh seed belong to the device. The brain key and the publisher key belong to the brain, that is to the person. The device id is derived from the device public key. The device key signs a small card that names the Iroh node id and the publisher public key, so the keys are bound: the QUIC handshake proves the node id, and the card proves which device owns it and which publisher it speaks for. The device key signs pairing records. It does not sign bundles. Each install also gets its own brain id.
2. **One peer directory.** A small file beside the key store holds, per paired device: device id, name, device public key, node id, publisher public key, last known addresses, relationship (own device, shared box or another person), scopes and limits, and the brain id and brain public keys it speaks for. It is loaded at kernel start. It does not depend on grain storage. Peers are keyed by device id.
3. **One long-lived node** in the kernel, started when mesh is on.
4. **One protocol, `intochat/tunnel/1`.**
   - Far end: Rust checks the caller's node id against the set of paired node ids, opens a TCP connection to the kernel's own loopback port, writes one preface line (a per-start secret and the authenticated node id) and copies bytes both ways.
   - A Kestrel connection middleware reads the preface, looks the node id up in the peer directory, attaches the peer's identity and scopes to the connection, and **overwrites the connection's remote address with a fixed non-loopback address**. Every existing "loopback means owner" check then fails closed.
   - The first HTTP middleware refuses any request on such a connection unless the matched route declares a scope the peer holds. A request that matches no route is refused too.
   - Near end: a call opens one QUIC stream to a paired peer and hands it to managed code as a stream. There is no local listening port. Callers use one seam that returns an HTTP handler and a WebSocket connection for a device id, and never get an address.
   - No signed grant travels through the tunnel. The far end already knows the caller and reads its own record.
   - The tunnel ends only at the kernel. It cannot forward to any other host or port.
5. **Envelopes stop having their own protocol.** The old protocol is deleted with its `OK`-only reply, its 4 KiB reply buffer, its 1 MiB drop and its unread queue. The route `POST /mesh/v1/envelopes` stays mapped and is admitted only under the internal scope `mesh.envelope`, which only an own device holds. Calls between the brains of different people are not part of this iteration.
6. **The never-bound port 7443 tier is deleted.**
7. **Pairing writes peer records.** One side shows a code, the other pastes it. A shared box with no screen prints the code from a command and is always recorded as a shared box. Revoking deletes the record and closes that peer's connections.
8. **One person-only check.** "In person" means the caller holds the kernel's presence token: the desktop shell, or a command run by the kernel's operating-system user that reads the presence file. A process that merely connects on the loopback address is an agent. Step E4b builds the one check that every workstream calls, and makes the existing person-only attribute require the token. The mark from step C-S1 only keeps the Assistant's screen tool away from a control; it is never the check.

**What a third-party VPN gives today, and what this gives**

| | Third-party VPN | This workstream at the end of the iteration |
| :--- | :--- | :--- |
| Traffic | Any protocol and port to any device | HTTP, server-sent events and WebSocket to the kernel of a paired peer only |
| Access | Reachability only. The Spark gateway trusts any private address. | Decided per device and per scope from the far end's own peer record |
| Setup | Outside the app | Pairing inside the app |
| Path | A relay fleet someone else runs | Direct on the LAN; hole-punched or through one relay outside it; a status line with the measured path |
| Left out | | SSH or any other traffic, device addresses or names, a phone client, a relay with a service level, repair access to a Spark whose kernel is down, the fast Spark-to-Spark link |

The relay operator can see who talks to whom and how much. A way to reach the Sparks that does not depend on IntoChat stays for repairs for good (DESIGN.md 6.11).

**When no relay is reachable**

- Same LAN: no relay is needed. The design relies on mDNS and the addresses stored at pairing for a direct connection.
- Outside the LAN: the node tries the peer's last known addresses. That is expected to succeed only with a manual port forward to the node's fixed UDP port. Otherwise the peer is shown as unreachable with the reason.
- The existing send order for calls between brains, direct first and then the cloud relay if one is configured, is left as it is (`os/IntoChat.OS/Bus/Relay/BrainRelayTransportHosting.cs:87-110`). Chat falls back to the assistant's local or own-key provider.

**Order and size**

ADR and identity first, in M1, where the review of the native library build (E10) also sits. The person-only check in M2. Then, in M3: peer directory, node, test harness, tunnel, default-deny proof, deletions, LAN discovery, relay, pairing, headless management, scopes, consumer proof. Last, in M4, the tests across a real NAT and two machines. The count by size is at the top of the Steps section. The estimate is eight to ten weeks of serial agent work; it comes from reading code, not from doing the work, and it is a size for planning, not a promise. Discovery (E6, E6a) can run beside the tunnel work. `framework/src` is not touched.

## In scope / Not in scope

**In scope**

- ADR-0009 recording Iroh (Rust, over FFI) as the mesh transport, and correcting the mesh package's own README and manifest.
- The identity model of DESIGN.md 6.2: device id, device signing key, display name asked once, a unique brain id for new homes, a move of the file-level items for existing homes, and one key store that also holds the Iroh seed, the brain key and the publisher key, each as its own record.
- The person-only check of DESIGN.md 6.6: presence is not loopback. It covers the handlers of the person-only actions, the existing person-only attribute, and a library call for an offline command.
- A file-backed peer directory keyed by device id, with the three kinds of peer and the brain key pins made at pairing.
- A long-lived Iroh node in the kernel with real addresses, a fixed UDP port, a switch, and a status surface.
- The tunnel protocol, the Kestrel ingress middleware, default deny, the non-loopback mark, and one client seam that returns an HTTP handler and a WebSocket connection for a device id.
- A test over every mapped route and every loopback-trust site.
- Deleting the envelope and blob protocols and the port 7443 tier; keeping the envelope route for own devices only.
- LAN discovery, measured path status, relay modes Off, Custom and Public, and a ready-to-run relay recipe under `eng/relay`.
- Real pairing, a real Mesh Devices screen with its picture fixture, and headless pairing and peer management for a shared box.
- The scope list (`compute.infer`, `compute.voice`, `compute.image`, `storage.backup`, `knowledge.read`, and the internal `mesh.envelope`), per-peer limits, and revocation that closes open streams.
- One consumer proof, landed together with step F15: the cluster's kernel reached by device id, with one streamed chat completion through the tunnel.
- Tests: two real kernel processes, a Linux network-namespace NAT job with a local relay, and a two-machine checklist.
- Making the Allow-LAN switch honest.

**Not in scope**

- Mixnets, blinded relays, WireGuard, DHTs, erasure coding, reputation.
- Any change under `framework/src`.
- Calls between the brains of different people: shared rooms and messages between people. Spaces stays hidden (DESIGN.md section 3).
- The Spark gateway's queue, named callers, per-device use, every scope declaration on the gateway's routes, and the replacement of its address check for direct LAN callers: workstream F (steps F11 to F15a).
- Opening the shard and manifest routes, the backup client, restore and the quota display: workstream H (H1 onward). Until H1 those routes refuse every caller.
- Knowledge bundles, the shelf over paired peers, what a person may read in another brain: workstream G.
- A migration of stored rows keyed `owner`. E2 lands before the first build that keeps data, so there are none.
- MLS group state persistence, multi-device delta sync, the local-file mailbox.
- Transfer of large model files between peers. The current in-memory blob exchange is deleted and nothing replaces it in this iteration.
- A phone client and camera QR scanning. The QR is still drawn; desktop pairing is by paste.
- An operating-system handler for `intochat://` links, a "Shared via Mesh" file location, and a call server that two machines reach. Workstream D asked about them; none is built here.
- Generic TCP or UDP forwarding, SSH over the mesh, addresses or names per device.
- The private cloud repository: the relay server for brains, the `/circle/v1` compute routes.
- More than one relay, relay monitoring, a hosted relay service.
- A desktop client attached to a kernel on another machine. It is not supported in this iteration and no step proves it. The scope name `mesh.owner.edge`, which was kept for it, is deleted in E8.
- Router port mapping (UPnP, NAT-PMP), signed grants on the tunnel path, grant renewal and expiry, a confirmation number at pairing, an address refresh route between peers, a loopback listener on the near end of the tunnel. Each was in an earlier draft and was cut (see the tables below).

## Steps

18 steps: 4 small, 9 medium, 5 large. The first reconciliation pass took the file from 17 steps (4 small, 8 medium, 5 large) to 18 (4 small, 10 medium, 4 large): E4b was added and E5 went from large to medium. The second pass adds no step and changes one size: E4b goes from medium to large, because the person-only attribute it now changes marks 14 members in 7 contract files (fact 27). It also moves E10 from M3 to M1.

Time limits in "done when" lines (one second, 2 seconds, 10 seconds) are thresholds for tests. They are not promised speeds.

| Step | Size | Milestone |
| :--- | :--- | :--- |
| E1 | S | M1 |
| E2 | L | M1 |
| E2a | M | M3 |
| E3 | M | M3 |
| E3a | S | M3 |
| E4 | L | M3 |
| E4a | M | M3 |
| E4b | L | M2 |
| E5 | M | M3 |
| E6 | M | M3 |
| E6a | M | M3 |
| E7 | L | M3 |
| E7a | M | M3 |
| E8 | M | M3 |
| E9 | M | M3 |
| E10 | S | M1 |
| E11 | L | M4 |
| E12 | S | M3 |

### E1. Record the transport decision (ADR-0009) and correct the mesh package's own claims

- **What:** Write `docs/adr/0009-iroh-native-mesh-transport.md`. Content: Iroh QUIC through the Rust library `native/intochat_net` is the mesh transport. One protocol, a stream tunnel that ends at the kernel. Access is decided at the far end from its own peer record; no signed grant travels through the tunnel. WireGuard, `System.Net.Quic`, `BlindMeshRelay`, the LAN beacon on port 41973 and the mTLS listener on port 7443 do not exist as working code and stay out of this iteration. Reasons: the Iroh code exists; it brings QUIC, hole punching, a relay protocol and an Ed25519 node identity in one MIT/Apache dependency; `System.Net.Quic` is outside Microsoft's test matrix on macOS; WireGuard needs a TUN device or admin rights. Costs: a Rust toolchain in CI, one native library per platform, an FFI surface. Fix the mesh package's own documents: the README that lists options which do not exist, and the manifest description and its legacy `IntoChatOS__Modules__mesh__Options__*` keys. Send the correction for `docs/v2/memory-and-mesh.md:65` ("pure .NET ... WireGuard") and any VISION or AGENTS wording to workstream A's step A15 as a written list.
- **Reuse:** ADR format of `docs/adr/0001` to `0008` and the index `docs/adr/README.md`. The correct key grammar is already used at `software/intochat/mesh/MeshSoftware.cs:57-59`.
- **Files:** `docs/adr/0009-iroh-native-mesh-transport.md` (new), `docs/adr/README.md`, `software/intochat/mesh/Runtime/Mesh/README.md`, `software/intochat/mesh/package.manifest.json:8,16-17,22-24`.
- **Done when:** The ADR is merged and listed in the index. `git grep` for `WireGuard`, `BlindMeshRelay`, `41973` and `IntoChatOS__Modules__mesh` in `software/intochat/mesh/Runtime/Mesh/README.md` and `software/intochat/mesh/package.manifest.json` returns nothing. The list of document corrections is attached to step A15. The architecture test project is run and reported.
- **Size:** S
- **Depends on:** Owner decision 4 (transport).

### E2. The identity model: device identity, one key store, unique brain id, display name

This is the "one identity model" step of DESIGN.md 6.2. It lands in M1, right after steps A7 and A7a and before the first build that keeps data: step A6 ships in the same milestone, and the first pre-release (A16a) is cut after both. Because no build keeps data before that, there are no stored rows keyed `owner`. This step has no row migration and takes no backup first. It has six parts that land in this order, each as its own pull request.

- **What:**
  1. **Same custody root on every launch path.** Today the root key differs by launch path (fact 11). Make every way of starting the kernel on one machine open the same root for the same home folder. The launch paths that exist in M1 are the boot manifest path, the kernel run directly and the macOS Swift supervisor. Write one test per path. The bare kernel started by systemd on a shared box is not an installed path until step F18 (M2); F18 adds the test for that path on the same seam. In amnesic mode (an in-memory home) the identity is kept in memory only and status says so.
  2. **One key store and the device identity.** Add the key store of DESIGN.md 6.2: one folder under the home's `custody` folder that holds custody-wrapped, owner-only records, one record per key. It holds four records, all created at first run:
     - the device signing key (P-256);
     - the Iroh seed (32 bytes from the system random source);
     - the brain key;
     - the publisher key, an Ed25519 seed that signs knowledge bundles.

     The first two belong to the device. The last two belong to the brain, that is to the person, and are records separate from the first two, so that step A12's archive can carry them and name the other two on its never-list record by record. The device id is derived from the device public key. The device key signs a device card {device id, Iroh node id, display name, publisher public key}. The device key signs the card and pairing records and nothing else. This step creates and stores the publisher key and exposes a signer for it through the SDK interface; workstream G's step G5 signs bundles with that signer and creates no other key. In Rust, delete the clock fallback; starting without a valid seed returns a null handle. If a record of the key store is present but cannot be opened with the current custody root, start fails with a clear error and no new identity is made.
  3. **Display name, asked once.** On a desktop, first run asks for a display name once, offering the computer's name as the default. It is the same value as the existing display name setting. On a box with no screen it comes from configuration under `IntoChatOS:Software:intochat:mesh`, or the host name if that is empty. Changing it later changes the name in the device card. A software package reads the device id and the display name through the SDK interface; steps F11a and B7 use them as labels.
  4. **Durable brain keys.** `BrainKeySigner` loads and saves its sealed record through the same store instead of keeping it in a dictionary.
  5. **A unique brain id.** A new home's brain id is derived from the brain's own signing public key, so it cannot be claimed without the key. It replaces the shared `owner`. The local login name in Open posture stays `owner`; only the brain id changes. Every place that assumes brain id `owner` resolves the install's brain id instead. For a home that already exists on disk, move the file-level items only: the vault, with any sealed record wrapped under the old id, and the `brains/owner` folder. Record that the move ran and never run it twice.
  6. **The seam for backup and restore (DESIGN.md 6.12).** The key store hands the brain key record and the publisher key record to step A12's archive. It never hands out the device signing key record or the Iroh seed record. It takes the two brain records back in two cases. Restore is A12's offline command, run with the kernel stopped, so both are library calls that need no running kernel.
     - **(a) Into an empty home.** The store creates a new device signing key and a new Iroh seed and takes the two brain records in. The home then has the same brain id and the same publisher key as the source, and a new device id and node id. The machine is a new device and pairs again.
     - **(b) Over a home that holds data**, after A12's person-only confirmation (the library call from E4b). The store replaces the brain key record and the publisher key record and nothing else. The device signing key record, the Iroh seed record and the custody root stay as they are, and so does the peer directory once E2a exists. The machine keeps its device id, its node id and its pairings. The device card is signed again, because it names the publisher public key.
- **Reuse:** Custody wrap and unwrap `IPayloadEnvelopeSealer` (`sdk/IntoChat.Sdk.Secrets/IPayloadEnvelopeSealer.cs`) behind `MasterKeyCustody` (`os/IntoChat.OS/Custody/Host/Custody/MasterKeyCustody.cs:12-38`), with the per-OS root stores chosen at `os/IntoChat.OS/Custody/Host/Custody/CustodyHosting.cs:34-56`. `AtomicKeyFile.WriteOwnerOnly` as used at `os/IntoChat.OS/Custody/Host/Custody/Stores/FileRootKeyStore.cs:40`. `SealedBrainKeyRecord` and its JSON context, defined and never written (`os/IntoChat.OS/Custody/Identity/Keys/BrainKeySigner.cs:14-22`). `DynamicMeshIdentityHelper.DeriveGenesisBrainId` (`software/intochat/mesh/Runtime/Mesh/Domain/DynamicMeshIdentityHelper.cs:13-18`) for both ids; it must move to where `os` can call it. The single resolver `AccountSession.DefaultBrain` (`os/IntoChat.OS/Custody/Identity/Accounts/AccountSession.cs:163-167`), which already feeds the edge proofs (`os/IntoChat.OS/Custody/Identity/Edge/EdgeProofs.cs:31,47,72`). The existing seed argument of `IrohNodeHost` (`software/intochat/mesh/Runtime/Mesh/Transport/IrohNodeHost.cs:15`). The onboarding screen (`software/intochat/settings/Internal/Panes/OnboardingScreen.cs`) and the existing display name field (`software/intochat/settings/Internal/Panes/GeneralSettingsScreen.cs:17`, `:133-144`). In-memory home detection at `sdk/IntoChat.Sdk.Sandbox/Hosting/SovereignHome.cs:116-122`. Ed25519 signing as the repository already does it for offline model packs (`software/intochat/assistant/Internal/Provisioning/OfflinePackCodec.cs:24-40`), for the publisher key.
- **Files:** `os/IntoChat.OS/Custody/Host/Custody/` (the new key store; its interface in `sdk/IntoChat.Sdk.Secrets`); `os/IntoChat.OS/Custody/Host/Custody/CustodyHosting.cs:34-56`; `os/IntoChat.OS/Boot/KernelBootstrapHosting.cs:42-58`; `os/IntoChat.OS/Custody/Identity/Keys/BrainKeySigner.cs:30,76-102`; `native/intochat_net/src/iroh_node.rs:123-141`; `software/intochat/mesh/Runtime/Mesh/Domain/DynamicMeshTrustStore.cs:39-88`; for the brain id: `sdk/IntoChat/Software/IntoChatOSNames.cs:5`, `os/IntoChat.OS/Custody/Identity/Accounts/AccountSession.cs:163-167`, `os/IntoChat.OS/Custody/Identity/Accounts/AccountServices.cs:84-92`, `os/IntoChat.OS/Custody/Host/Runtime/HostOperationsHosting.cs:53`, `sdk/IntoChat.Client/Brain.cs:36`, `sdk/IntoChat.Sdk.Connectors/Http/SoftwareHttpClientExtensions.cs:66,110`, `software/intochat/chat/Internal/Conversation.cs:348`, and the other non-test references that `git grep -n 'DefaultOwnerBrainId\|AccountSession.DefaultLogin\|"owner"'` lists (about 60 lines in 30 files; each is either a brain id and changes, or a login name or memory scope name and stays); the onboarding and general settings panes, through workstream C's pane structure; workstream E makes that change on top of C's latest wave and C's lane reviews it.
- **Done when:**
  - An integration test with a temporary home starts the kernel services twice and gets the same device id, the same device public key, the same Iroh node id, the same brain id, the same brain public keys and the same publisher public key.
  - One test per launch path that exists in M1 (the boot manifest path, the kernel run directly, the macOS Swift supervisor) shows that each path opens the same key store for the same home. Where a path cannot run in Linux CI (Keychain, DPAPI, the Swift supervisor) a person runs it once and the result is recorded in the pull request. The test for the systemd path is step F18's.
  - With the key store present and the custody root changed, start fails with an error that names the key store. No new identity is written.
  - In amnesic mode, status reports the identity as temporary.
  - Rust test: `ic_net_node_start` with an empty or malformed seed returns null.
  - A device card with an altered node id fails verification. So does a card with an altered publisher public key.
  - The key store's export for A12 returns the brain key record and the publisher key record. A test shows it cannot return the device signing key record or the Iroh seed record.
  - Restore case (a): an empty home that takes those two records in has the same brain id and the same publisher public key as the source, and a different device id and node id.
  - Restore case (b): a home that holds data and takes those two records in has the source's brain id and publisher public key, and the device id, device public key and Iroh node id it had before. Its device card verifies and names the new publisher public key. The custody root file is not written.
  - Both cases run from a plain process against a home folder, with no kernel running.
  - First run on a desktop asks for the display name once. A second start does not ask. Changing the name in Settings changes the name in the device card.
  - A software package reads the device id and the display name through the SDK interface.
  - Two fresh homes get different brain ids, and neither is `owner`.
  - Existing-home test: a home folder laid out by the build before this step, holding a vault secret and a `brains/owner` folder, is started on the new build. It has a unique brain id, the secret is readable, and the folder's content is found under the new id. A second start moves nothing.
  - An architecture test fails if non-test code uses the literal `owner` as a brain id outside the one-time move.
- **Size:** L (the largest step in this workstream)
- **Depends on:** E1. Steps A7 and A7a (one home folder on every launch path; this step's move of an existing home runs after A7a). It must merge before a build with step A6's store is handed to anyone (A16a).

### E2a. A file-backed peer directory, loaded at kernel start

- **What:** Store the peer directory in a small file beside the key store. One record per paired device: device id (the key), display name, device public key, Iroh node id, publisher public key, relay address, last known direct addresses, relationship (own device, shared box or another person; DESIGN.md 6.2), scopes with their limits, the brain id and brain public keys the device speaks for, when it was paired, last seen. Also store here what must be known before grains exist: whether mesh is on, and the node's fixed UDP port. Load it at kernel start, before the node accepts its first connection. Persist the brain key pins made at pairing in the same store, so sealed envelopes can be checked after a restart. The `IMesh` grain keeps its public contract and its owner check and reads and writes through this store; its own peer array in grain state is no longer the source. Remove the trust store's cold hydration from a grain keyed by a derived brain id; the store is loaded directly. A file that cannot be read stops the node from accepting tunnels and says so in status. It is never treated as empty and overwritten. Other packages read the directory through its SDK interface. The peer directory is never part of a backup archive (DESIGN.md 6.12). A restore over a home that holds data leaves it as it is (E2 part 6, case b). The internal shape of the file is left to the builder (DESIGN.md section 12).
- **Reuse:** `AtomicKeyFile.WriteOwnerOnly` (`os/IntoChat.OS/Custody/Host/Custody/MachineKeyFile.cs:166`). The key store from E2. The `IMesh` contract and `MeshPeerTarget`, which already carries `IrohNodeId` and `RelayUrl` (`sdk/IntoChat.Sdk.Cloud/Mesh/IMesh.cs:11-24`); new members are optional and additive. The owner check `RequireOwnerOrModule` (`software/intochat/mesh/Runtime/Mesh/Neurons/MeshNeuron.cs:217-225`). The pin interface `PinForAsync` (`sdk/IntoChat.Sdk.Identity/Keys/BrainKeyContracts.cs:59`; in-memory implementation at `os/IntoChat.OS/Bus/Relay/BrainRelayKeyDirectory.cs:101-121`).
- **Files:** `os/IntoChat.OS/Custody/Host/Mesh/` (new peer directory store; its interface in `sdk/IntoChat.Sdk.Identity/Mesh/`); `software/intochat/mesh/Runtime/Mesh/Neurons/MeshNeuron.cs:27-74`; `software/intochat/mesh/Runtime/Mesh/Domain/DynamicMeshTrustStore.cs:150-178,234-242`; `software/intochat/mesh/MeshSoftware.cs:73-82`; `os/IntoChat.OS/Bus/Relay/BrainRelayKeyDirectory.cs:32,101-121`.
- **Done when:**
  - A peer record written through the store is still there after a kernel restart with grain storage explicitly set to memory.
  - The brain key pins written with a peer record are still there after a restart.
  - `IMesh.Status` returns the same peers as the store. `RegisterPeer` and `RevokePeer` write through it. The grain's existing caller check stays (`software/intochat/mesh/Runtime/Mesh/Neurons/MeshNeuron.cs:217-225`); the person-only check of E4b sits in the handlers of E7, E7a and E8.
  - A lookup by Iroh node id returns the record; no lookup is by brain id alone. Two records that name different devices can name the same brain id.
  - With a corrupt file, the kernel starts, status says the peer directory is unreadable, and the file on disk is unchanged.
  - On Linux and macOS the file is readable by its owner only.
  - After the key store takes the two brain records into a home that holds data (E2 part 6, case b), the peer directory file is the same byte for byte. Step A12's own proof that a restore over data keeps the peer store runs once this step exists.
- **Size:** M
- **Depends on:** E2.

### E3. A long-lived Iroh node in the kernel, with real addresses, a switch and a status surface

- **What:** Register one `IrohNodeHost` as a singleton owned by a hosted service in `MeshSoftware.ConfigureServices`. Start it only when mesh is on. The seed comes from E2. Bind the fixed UDP port saved in E2a (chosen once at first start; if it is busy, bind another and say so in status). Replace `ic_net_node_bound_addr`, which rewrites the address to `127.0.0.1`, with `ic_net_node_addr`, which returns the endpoint's real direct addresses and relay address as JSON. Add `ic_net_version` and check it at start. If the native library is missing or its version does not match, the kernel still starts and status says why the node is off. Add a status service and an owner-only loopback route `GET /mesh/v1/status` (device id, node id, addresses, UDP port, relay state, native version, whether the identity is temporary). **In the same change, remove the envelope handler and both blob handlers from the node**, so that between this step and E4 the node accepts no protocol at all. Delete `IrohBlobPeerModelSource`, `native/intochat_net/src/blobs.rs`, the `iroh-blobs` dependency, and the interface `IPeerModelBlobSource` with its one optional parameter, which then has no implementation. Delete the dead `MeshDirectEnvelopeTransport` registration and `MeshOptions.ResolveDesktopAware`. Add the real switch: mesh is on when configuration says so or when the saved switch in E2a is on. On a desktop the saved switch starts off, and the first pairing turns it on (E7; DESIGN.md section 10, item 12). Make sure no long call holds the single lock in `IrohNodeHost`. Hand the kernel's own port and a per-start secret to Rust after the application has started, because the port is not known earlier; E4 uses them. Update the architecture test that pins the deleted files in this same change.
- **Reuse:** `IrohNodeHost` (`software/intochat/mesh/Runtime/Mesh/Transport/IrohNodeHost.cs`). The optional constructor parameter already waiting at `software/intochat/mesh/MeshSoftware.cs:111`. `MeshOptions.Enabled` (`software/intochat/mesh/Contracts/MeshOptions.cs:6`). The `LibraryImport` pattern in `software/intochat/mesh/Runtime/Mesh/Transport/IntoChatNetInterop.cs`. The route group from `MeshHttpEndpoints.MapBrainMesh`, mapped at `os/IntoChat.Kernel/Hosting/RuntimeHostExtensions.cs:293`. The bound address read after start at `os/IntoChat.Kernel/KernelHost.cs:73-81`. iroh's `bind_addr` (public source, see the table above).
- **Files:** `software/intochat/mesh/MeshSoftware.cs:96-118`; `software/intochat/mesh/Runtime/Mesh/Transport/IrohNodeHost.cs`, `software/intochat/mesh/Runtime/Mesh/Transport/IntoChatNetInterop.cs`; `software/intochat/mesh/Runtime/Mesh/Blobs/IrohBlobPeerModelSource.cs` (delete); `software/intochat/mesh/Runtime/Mesh/Domain/MeshDirectEnvelopeTransport.cs` (delete); `software/intochat/mesh/Contracts/MeshOptions.cs:28-71`; `sdk/IntoChat.Sdk.AI/Registry/IPeerModelBlobSource.cs` (delete) and `software/intochat/assistant/Internal/Provisioning/ResumableCasDownloader.cs:44` (the assistant package is workstream C's; workstream E makes the change on top of C's latest wave and C's lane reviews it); `native/intochat_net/src/iroh_node.rs:18-95,143-251`, `native/intochat_net/src/blobs.rs` (delete), `native/intochat_net/src/lib.rs:1`, `native/intochat_net/Cargo.toml:15`, `native/intochat_net/include/intochat_net.h`; `os/IntoChat.OS/Custody/Host/Mesh/MeshHttpEndpoints.cs`; `tests/IntoChat.Architecture.Tests.Unit/WaveCMeshAndCryptoRatchetFacts.cs:39,84-89`.
- **Done when:**
  - Start the kernel on a Mac with mesh on: `GET /mesh/v1/status` returns a node id and a UDP port that are the same after a restart, direct addresses that are real interface addresses (never `127.0.0.1`), and the native library version. (Needs a person on a Mac; the same check runs in Linux CI.)
  - Remove the library file: the kernel still starts and status reports that the native library is missing.
  - With a library whose version does not match, the node is not started and status names both versions.
  - On a packaged build on each OS, and on a kernel started from the linux-arm64 tarball, `GET /mesh/v1/status` shows the native version. (Needs a person per OS and on the cluster. This line moved here from E10, which closes in M1.)
  - With mesh off, no node is started and no UDP socket is opened.
  - Rust test: a connection that asks for the old envelope or blob protocol is refused. The dependency tree has no `iroh-blobs`.
  - `GET /mesh/v1/status` refuses a caller who is not the owner on loopback.
  - The architecture test project is run with the updated pins and reported.
- **Size:** M
- **Depends on:** E2, E2a. No owner decision is waited for: the desktop default is settled (DESIGN.md section 10, item 12).

### E3a. Two-kernel-process test harness

Added by the review: steps E4 and E5 cannot be proved without it, and it was planned only in E11.

- **What:** Extend the existing kernel process harness so that one test can start two kernels with separate home folders, mesh on, and the native library present. Add helpers to read each kernel's status, to seed a peer record with its relationship and brain key pins on each side through the E2a store (so that tunnel and envelope tests do not wait for pairing), and to stop and restart one kernel while keeping its home. The harness takes the storage mode as an option. This workstream's own tests set grain storage to memory, so that they prove the peer directory does not depend on it; workstream H runs its tests on the durable store.
- **Reuse:** `KernelProcessHarness.StartAsync` and its options (`tests/IntoChat.Tests.E2E/Support/KernelProcessHarness.cs:48`), the fixture at `tests/IntoChat.Tests.E2E/Kernel/KernelProcessFixture.cs:11-40`, the relay test host `tests/IntoChat.Tests.E2E/Kernel/LoopbackCloudRelayTestHost.cs`. The native build step already in `.github/workflows/_ci-dotnet.yaml:68,257`.
- **Files:** `tests/IntoChat.Tests.E2E/Support/` (two-kernel fixture and helpers), `tests/IntoChat.Tests.E2E/Kernel/` (first facts).
- **Done when:** A test starts two kernels with separate homes, reads two different device ids and node ids from their status routes, restarts one and reads the same ids again. It runs in the CI job that already builds the native library.
- **Size:** S
- **Depends on:** E3.

### E4. The stream tunnel `intochat/tunnel/1`, with access decided at the far end

- **What:**
  - **Rust, new `native/intochat_net/src/tunnel.rs`, accept side.** Take the authenticated remote node id from the connection. Refuse it at once unless it is in the set of paired node ids that the kernel pushed to Rust. The one exception is the pairing window of E7 (DESIGN.md 6.4): an unpaired node may reach only the pairing hello route, at a limited rate, and only while a person has opened a window. Cap the number of streams per peer. Connect to the kernel's own loopback port, write one preface line (a magic value, the per-start secret, the node id), then copy bytes both ways until either side closes. Refuse every stream until the kernel has handed over its port and secret.
  - **Rust, dial side.** A call opens one QUIC stream on a cached connection to a peer and returns a handle to that stream. No loopback listener is opened on the near end and no port is given out. A second call drops a peer's connections. No call holds the node lock while it waits: the API returns at once and the work runs on the Rust runtime. How stream bytes cross the FFI boundary (read and write calls on the handle, or another way that opens no listening socket) is left to the builder.
  - **Kernel ingress.** A Kestrel connection middleware, applied through the endpoint defaults, accepts the preface only from a loopback source with the right secret. It looks the node id up in the peer directory and attaches a feature {device id, device public key, relationship, scopes, limits}. It then **overwrites the connection's remote address with a fixed address from a reserved documentation range**. That address must be present and must fall outside the loopback, private, link-local and carrier NAT ranges, because two of the existing checks trust a missing address. A connection without a preface goes through untouched.
  - **Default deny.** The first HTTP middleware, before routing-dependent handlers and before the static shell and the `/brains` rewrite, refuses any request on a tunnel connection unless the matched endpoint declares `RequireMeshScope(x)` and the peer holds `x`. No matched endpoint means refused. It also counts requests per peer per minute on every tunnel request. The limit is the one kept in that peer's record for the scope the matched route declares (E8). That holds for `storage.backup` too, which has a high request limit beside its byte quota.
  - **Client seam.** `IMeshTunnel` in the SDK is keyed by device id and by nothing else: it takes no Iroh node id, no brain id and no address. It takes a device id and returns two things: an HTTP message handler whose connections are tunnel streams to that peer, and a WebSocket connection to a path on that peer. There is nothing local to connect to, and callers never get an address or a port. A client that insists on a base address is given a constant placeholder that names no host and is never connected to; the handler ignores the host part. The caller sets its own time limits on the handler. Step F15 and workstream H use this seam.
  - No signed grant is carried. Authorisation needs no callback from Rust into .NET.
  - Add a trivial scoped route `GET /mesh/v1/whoami` for tests.
- **Reuse:** The `Router` and `ProtocolHandler` pattern already used for the two old protocols (`native/intochat_net/src/iroh_node.rs:34-95`, `:182-191`). The connection-marking pattern at `os/IntoChat.Kernel/Sandbox/SandboxEdgeUnixSocketHost.cs:34-42` and its route isolation middleware at `:44-48`. The connect callback of the egress handler, which already returns a stream (`sdk/IntoChat.Sdk.Connectors/Http/MeshEgress.cs:59-76`); the tunnel stream is returned there in place of a socket. `ClientWebSocket.ConnectAsync` accepts an HTTP message invoker (public .NET documentation), so the WebSocket rides the same handler. The peer directory from E2a. The kernel bind at `os/IntoChat.Kernel/KernelHost.cs:117-120`, which stays as it is. The Kestrel fact in the table above removes the need for a spike or a second listener on the far end.
- **Files:** `native/intochat_net/src/tunnel.rs` (new), `native/intochat_net/src/iroh_node.rs`, `native/intochat_net/include/intochat_net.h`; `software/intochat/mesh/Runtime/Mesh/Transport/` (interop, the stream over the handle, the tunnel service); `os/IntoChat.OS/Custody/Host/Mesh/MeshIngress.cs` (new; replaces `os/IntoChat.OS/Custody/Host/Mesh/MeshKestrelExtensions.cs`); `sdk/IntoChat.Sdk.Identity/Mesh/` (`IMeshTunnel`, the peer feature, the `RequireMeshScope` metadata); `sdk/IntoChat.Sdk.Connectors/Http/MeshEgress.cs`; `os/IntoChat.Kernel/Hosting/RuntimeHostExtensions.cs`.
- **Done when:**
  - Rust tests on two nodes: an HTTP request and response; a stream that trickles for 10 minutes; a WebSocket echo; a 1 GiB body with flat memory.
  - Two kernel processes (E3a): a request through the seam's HTTP handler to `/mesh/v1/whoami` on B returns A's device id. A WebSocket opened through the seam reaches B.
  - On B, the HTTP layer sees the fixed non-loopback address as the remote address of a tunnel request, never loopback. This is the first test written, because the design rests on it.
  - A route without scope metadata returns 403 through the tunnel. A path that matches no route returns 403. Neither the static shell nor the `/brains` rewrite handles a tunnel request.
  - A node that is not in the peer directory is refused in Rust; the kernel's log shows no connection for it.
  - A loopback client that sends the preface with a wrong secret is dropped. An ordinary local request without a preface behaves exactly as before: the existing end-to-end suite needs no change.
  - On the near end the tunnel opens no listening socket: a test compares the process's listening TCP ports before a tunnel call and while a stream is open, and finds the same set.
  - The seam's public surface has no member that returns an address or a port (architecture test).
  - More streams from one peer than the cap are refused.
  - While a 10-minute stream is open, a status call returns in under a second.
  - Before the kernel has handed over its port and secret, tunnel streams are refused.
  - Request N+1 from one peer inside a minute returns 429, where N is the limit in that peer's record for the scope the route declares.
- **Size:** L
- **Depends on:** E2a, E3, E3a.

### E4a. Proof of default deny over every mapped route and every loopback-trust site

Added by the review, and it carries workstream E's ownership of kernel HTTP security (DESIGN.md 6.9).

- **What:** A single sample route proves too little. Write a test that reads the kernel's full route table with every built-in package loaded and sends a request to each route through a tunnel connection. Write a checked-in list of every place that treats a caller's address as trust, and a test per place. Add a ratchet so a new address-based trust check cannot be added without a decision. Then run the same walk from a direct non-loopback address, as on a Spark bound to a LAN interface, for the owner-only routes. Anything that answers and should not is fixed in this step, except in the gateway file, which workstream F owns. The list of address-trust sites starts from the code as E4b leaves it. The ratchet also holds for later steps: publishing to a shelf on a shared box (step G11) is a command that the check from E4b accepts, so it adds no entry to the list.
- **Reuse:** The route table (`EndpointDataSource`). The two-kernel harness from E3a. The sites found by the review: `os/IntoChat.OS/Custody/Identity/Edge/EdgeProofs.cs:59-72`; `os/IntoChat.OS/Boot/RuntimeShutdownEndpoints.cs:51-72`; `os/IntoChat.Kernel/Mcp/Tools/LocalBrainToolAuth.cs:59-64`; `software/nvidia/spark/Internal/NvidiaSparkEndpoints.cs:58-72`; `software/intochat/calls/Internal/CallsVoiceAndEndpoints.cs:2935,2986,3146`; `software/intochat/marketplace/Runtime/Workspace/Marketplace/MarketplaceSkillEndpoints.cs:68`; the pre-routing handlers at `os/IntoChat.Kernel/Mcp/McpHosting.cs:58` and `os/IntoChat.OS/Boot/StaticWebShellExtensions.cs:48-49`; the update routes mapped at `os/IntoChat.Kernel/Hosting/RuntimeHostExtensions.cs:290`. The existing architecture test project for the ratchet.
- **Files:** `tests/IntoChat.Tests.E2E/Kernel/` (route walk, per-site facts); `tests/IntoChat.Architecture.Tests.Unit/` (ratchet and the list); any of the files above that the walk shows to be open.
- **Done when:**
  - Through a tunnel connection from a paired peer that holds no scope, every mapped route returns 403. The test lists the routes it walked and fails if the count is zero.
  - From a peer that holds one scope, only routes that declare that scope answer.
  - For each listed loopback-trust site, a test shows a tunnel request is not treated as the owner.
  - The architecture test fails when non-test code outside the listed files reads the remote address or calls a loopback test on it.
  - From a direct non-loopback address, `/mcp`, the update routes and `/runtime` refuse the caller. This runs after workstream A's step A3 has merged the open security pull requests.
  - The routes that step B13 adds are in the walk like any other route.
  - A finding in `software/nvidia/spark/Internal/NvidiaSparkEndpoints.cs` is recorded and handed to workstream F (steps F11, F15 and F15a), which owns that file. This step does not edit it.
- **Size:** M
- **Depends on:** E4. E4b: the list of sites starts from the code as E4b leaves it. Step A3.

### E4b. Presence is not loopback: the person-only check

Added by the reconciliation pass (DESIGN.md 6.6). It lands in M2, before workstream C's step C-A1, which needs it. It does not wait for the tunnel.

- **What:** Build the one check that answers "is this caller the person, in person".
  - **The rule.** In person means the caller holds the kernel's presence token. Two callers do: the desktop shell, and a command run by the kernel's operating-system user that reads the presence file under the home. That second form is how a machine with no screen is managed. A process that merely connects on the loopback address is an agent, not the person. That includes any agent on the MCP endpoint and the built-in Assistant.
  - **The gap today.** The loopback proof and the presence proof mint the same caller (fact 23), so no handler can tell them apart, and the existing in-person gates let a loopback process through (fact 24). The existing person-only attribute has the same gap: it is enforced by reading the kind of caller, which a loopback caller satisfies (fact 27).
  - **The change.** The caller carries one more fact: whether it was proved by the presence token. The presence proof sets it. The loopback proof does not. It stays with the caller only while the call is direct or comes through an owner surface; it is dropped when a call is made on the person's behalf by a turn, an agent, an app or a tool. One method on the caller and one endpoint filter for HTTP routes read it. That method and that filter are the check.
  - **Three mechanisms, and how they relate (DESIGN.md 6.6).**
    1. The presence check in the handler, built here, is the person-only check. There is no other.
    2. The existing person-only attribute on contracts admits a loopback caller today (fact 27). This step changes its enforcement, in the three places that enforce it, so that a marked call requires the presence fact. It also audits the attribute's current uses: the pull request lists each of the 14 marks and says what changes for a local agent. Steps that rely on the attribute (G3, G6 and D6a) get the check once this step has landed, and each depends on this step.
    3. The mark from step C-S1 only keeps the Assistant's screen tool away from a control. It is put on the same controls and is never the check itself.
  - **What must call it.** The handlers of the person-only actions of DESIGN.md 6.6, and no others: answering a tool approval (C-A1); opening a pairing window and confirming a pairing (E7, E7a); changing or revoking a peer's scopes (E8, E7a); consenting to a bundle import (G7); answering the secret prompt (step C-S1a, in `software/intochat/settings/Internal/SecureVaultWindowScreen.cs`); exporting an archive that includes vault secrets (A12); starting a restore (A12, through the library call below); choosing where backups go and deleting a backup held on another machine (workstream H); publishing to a shelf (G11). Nothing else is person-only. "Back up now", listing and checking backups and the daily backup switch are ordinary actions. So is the mesh switch: mesh first turns on as part of opening a pairing window (E7). This step supplies the check. Each workstream calls it in its own handler. Workstream E also reviews the change in C-A1 that marks the chat screen as an owner surface, because it widens where the fact survives. This step itself converts the two gates that already mean "in person" and are open today, the confirmation answer gate and the gate that lets a caller skip an MCP tool confirmation (fact 24), and the enforcement of the attribute.
  - **A library call for an offline command (DESIGN.md 6.12).** A restore is started by step A12's offline command with the kernel stopped, so there is no running kernel to check a token. For such a command, person-only means that it is run by the kernel's operating-system user. This step provides that check as a library call that needs no kernel: it accepts a process that runs as the operating-system user who owns the home's owner-only files (the presence file and the key store), and refuses any other. A12's restore command calls it before it replaces a home that holds data. How ownership is read on each operating system is left to the builder.
  - **What does not change.** Everything else an agent can do today stays as it is. `IsPersonInPerson` and `CanInvokePersonOnly` keep their meaning for the code that reads them directly for things agents do now: the vault, storage writes and tasks. What changes is the enforcement of the attribute, and the handlers named above. This is not a rework of the MCP endpoint. What the kernel itself, or a package's own module, may call is not changed either.
  - **A machine with no screen.** The bare kernel writes its presence token to a presence file and accepts that token, also when no posture is set, which is the case on the cluster today (fact 25). The setting is the existing key `IntoChatOS:Security:PresenceTokenFile` (as an environment variable, `IntoChatOS__Security__PresenceTokenFile`), set to the path `run/presence` under the home. With that key set, and the posture `Open` or not set, the kernel writes the file so that only the user it runs as can read it, and registers the presence proof. Step F18's unit sets the home and this key, so the file is readable only by the unit's service user. E7a's commands, and every other person-only command on the box, run as that user.
  - **Signed-in posture.** Where the posture is `Secured`, the presence proof is off and a person signs in. There the signed-in owner's own session, used directly, counts as in person, as it does now. This step changes nothing in that posture.
- **Reuse:** The presence token and its validator (`os/IntoChat.OS/Custody/Identity/Accounts/PresenceProofValidator.cs`), the presence file (`sdk/IntoChat.Sdk.Cloud/Boot/PresenceFile.cs:11-35`) and its owner-only writer (`os/IntoChat.OS/Custody/Identity/Accounts/PresenceFileWriter.cs`). The two proof sources (`os/IntoChat.OS/Custody/Identity/Edge/EdgeProofs.cs:37-72`). The caller model and its agency rules (`sdk/IntoChat.Sdk.Identity/Access/Caller.cs:63-73`; `sdk/IntoChat.Sdk.Identity/Access/CallerAuthority.cs:36-37`). The existing presence filter for HTTP routes (`os/IntoChat.OS/Boot/RuntimeShutdownEndpoints.cs:11-37`, `:74-80`). The integration harness that starts a kernel with a presence token (`tests/IntoChat.Tests.Integration/Security/EdgeKernelHarness.cs`). The person-only attribute (`sdk/IntoChat/Contracts/AccessAttributes.cs:16-20`) and the three places that enforce it (`os/IntoChat.OS/Access/AccessGate.cs:15`; `os/IntoChat.OS/Access/AccessQuery.cs:18`; `software/microsoft/orleans/Filters/SiloAccessCallFilter.cs:110`). The token file key (`sdk/IntoChat.Sdk.Cloud/Boot/PresenceProof.cs:17`).
- **Files:** `sdk/IntoChat.Sdk.Identity/Access/Caller.cs`, `sdk/IntoChat.Sdk.Identity/Access/CallerAuthority.cs`; `os/IntoChat.OS/Custody/Identity/Edge/EdgeProofs.cs:37-72`; `os/IntoChat.OS/Custody/Identity/Accounts/IdentityAuthenticationHosting.cs:38-41` and `os/IntoChat.OS/Custody/Identity/Accounts/IdentityHosting.cs:77-80` (the presence file on a kernel with no posture); `os/IntoChat.OS/Boot/RuntimeShutdownEndpoints.cs` (the filter); `software/intochat/ui/Internal/Shell/Shared/ShellPresenceGate.cs:18-20` (one line, reviewed by workstream C's lane); `os/IntoChat.OS/Provisioning/Mcp/Tools/McpConfirmationGate.cs:27`; `os/IntoChat.OS/Access/AccessGate.cs:15`, `os/IntoChat.OS/Access/AccessQuery.cs:18` and `software/microsoft/orleans/Filters/SiloAccessCallFilter.cs:110` (the attribute's enforcement); `sdk/IntoChat.Sdk.Cloud/Boot/` (the library call for an offline command, beside `sdk/IntoChat.Sdk.Cloud/Boot/PresenceFile.cs`; additive only); `tests/IntoChat.Tests.Integration/Security/` (facts); `tests/IntoChat.Architecture.Tests.Unit/` (the list of handlers).
- **Done when:**
  - The check accepts a request that carries the presence token.
  - In Open posture with loopback agents trusted, a loopback request without the token is still accepted on an ordinary route, as today, and fails the check.
  - A tool call from a loopback agent on the MCP endpoint fails the check. The existing MCP facts in `tests/IntoChat.Tests.Integration/Security/McpOwnerStandingAndBrainRouteFacts.cs` need no change, or each change is listed in the pull request with its reason.
  - A call made by a turn on the owner's behalf, and a call made by the Assistant's screen tool, fail the check.
  - A confirmation answer from a loopback process without the token is refused. The same answer with the token is accepted.
  - A tool set to ask for confirmation asks when a loopback agent calls it. The pull request lists which tools this changes for local agents.
  - A kernel started bare, with a home, the key `IntoChatOS:Security:PresenceTokenFile` set and no posture set, writes a presence file that only the user it runs as can read. The check accepts a request that carries its token and refuses the same request without it.
  - A call to a member marked with the person-only attribute, made by a loopback caller that does not hold the presence token, is refused in each of the three places that enforce the attribute. The same call with the token is admitted. The pull request holds the audit: each of the 14 marks, and what changes for a local agent.
  - The library call accepts a plain process run by the owner of the home's owner-only files with no kernel running, and refuses when those files belong to another user. (Where CI cannot switch users, a person runs the refusal once and the result is recorded in the pull request.)
  - A checked-in list names the handlers that must call the check. It starts with the two gates converted here. An architecture test fails when a listed handler does not call it. Each later step adds its own handler to the list.
  - Workstream C's line "an approval answer from an outside agent on the MCP endpoint is refused" is proven against this check in C-A1. It does not wait for a later step.
- **Size:** L (was M. The second pass added the change to the person-only attribute with its audit, and the library call. The attribute marks 14 members in 7 contract files, which is more than a handful.)
- **Depends on:** Step A3 (the open security pull requests touch the same identity files). Steps C-A1, C-S1a, D6a, G3 and G6 depend on this step.

### E5. Delete the envelope protocol and the port 7443 tier; keep the envelope route for own devices only

Shrunk by the reconciliation pass. It no longer proves a call between two people, it does not open the shard and manifest routes, and it does not edit `software/intochat/marketplace/Runtime/Workspace/Marketplace/MeshSkillEndpoints.cs`, which is dead code that step G1 deletes.

- **What:**
  - **Keep one route.** `POST /mesh/v1/envelopes` stays mapped. It declares the internal scope `mesh.envelope` and drops its certificate and grant check. The existing constant `mesh.envelope.relay` is renamed to that. Only a peer recorded as an own device holds the scope, so the route refuses every other caller: a peer of any other kind, and any caller that is not on a tunnel connection. `IrohMeshTransport.TryDeliverDirectAsync` finds in the peer directory an own device that speaks for the target brain, posts the envelope through the tunnel and returns the real reply envelope (today it returns the request). It no longer mints a grant per message. No call between the brains of two people is built or proven here.
  - **Leave the shard and manifest routes closed.** This step gives them no scope, so default deny refuses them through the tunnel. Their existing certificate and grant check is left as it is, so a direct caller is refused as well, because no listener can present a certificate (fact 6). Step H1 replaces that check when it rewires the routes to read the data owner from the peer record: H1 removes the grant reading from every shard and manifest handler, the two shard grant scope names and the revocation epoch check. If workstream H is cut the routes stay closed, and E8 removes those three things instead.
  - **Delete what the tunnel replaces.** The `intochat/envelope/1` handler and inbox queue if anything is left after E3, `ic_net_send_envelope` and `ic_net_recv_envelope`, `IrohNodeHost.SendWireFrame` and `TryDequeueInboundFrame`, the drain method, `IrohEnvelopeFrame`, the tier guess from the address text, `MeshKestrelExtensions`, `UseMeshPortIsolation`, the self-signed certificate and mTLS egress options in the mesh package, the options `MeshPort`, `Tls13Only`, `BindAddress` and `PreferIrohQuic`, the 7443 endpoint and environment keys in `MeshSoftware`, the "Direct mTLS Port" settings fields and the mock WireGuard values the mesh package fills, and the unused Dart `intochat_net` bridge with its test. Fix the error text that still names port 7443. Replace the spec titled "behind simulated NAT", which is loopback, with a two-node spec that says what it is. Update the architecture test in the same change.
  - **Keep the wire types (DESIGN.md 6.13).** Nobody has answered for the private cloud repository, so the types under `sdk/IntoChat.Sdk.Cloud/Mesh/` are kept. Those this repository stops filling are marked obsolete in the step that removes their last use here: in this step `HostMeshTunnelMode` with its member `DirectTls7443`, `HostMeshPeerRoute`, `HostMeshTunnelStatus`, the WireGuard members of `IMeshSettingsPort` and `MeshPeerTarget.WireGuardPublicKeyBase64`; in E7 `SovereignPeerCard`. Deleting them waits for the cloud owner and blocks no milestone.
- **Reuse:** `MeshPeerClient.DeliverEnvelopeAsync` (`software/intochat/mesh/Runtime/Mesh/Domain/MeshPeerClient.cs:80-84`), given the tunnel handler from E4 instead of the mTLS one registered at `software/intochat/mesh/MeshSoftware.cs:96-103`. `POST /mesh/v1/envelopes` and the receiver, which the code shows returning the sealed reply (`os/IntoChat.OS/Custody/Host/Mesh/MeshHttpEndpoints.cs:149-157`; `sdk/IntoChat.Sdk.Identity/Relay/BrainEnvelopeReceiver.cs:75-99`). The send order direct-then-relay (`os/IntoChat.OS/Bus/Relay/BrainRelayTransportHosting.cs:87-110`). Peer records and brain key pins seeded through the E3a helpers, since pairing does not exist yet.
- **Files:** `software/intochat/mesh/Runtime/Mesh/Transport/IrohMeshTransport.cs:40-127`, `software/intochat/mesh/Runtime/Mesh/Transport/IrohNodeHost.cs:31-73`, `software/intochat/mesh/Runtime/Mesh/Transport/IntoChatNetInterop.cs:22-34`; `native/intochat_net/src/iroh_node.rs:97-121,253-346`, `native/intochat_net/include/intochat_net.h`; `os/IntoChat.OS/Custody/Host/Mesh/MeshKestrelExtensions.cs` (delete), `os/IntoChat.OS/Custody/Host/Mesh/MeshHttpEndpoints.cs:21-41` (delete), `:149-157` (the envelope route); `sdk/IntoChat.Sdk.Identity/Mesh/CapabilityGrantVerifier.cs:14` (the rename); `sdk/IntoChat.Sdk.Cloud/Mesh/IMeshSettingsPort.cs` and `sdk/IntoChat.Sdk.Cloud/Mesh/IMesh.cs:19` (obsolete marks only); `software/intochat/mesh/MeshSoftware.cs:42,52-63,84-103`; `software/intochat/mesh/Contracts/MeshOptions.cs`; `software/intochat/mesh/Internal/MeshDevicesScreen.cs:214,250`; `software/intochat/mesh/Runtime/Mesh/KernelMeshSettingsPort.cs:21-41`; `os/IntoChat.OS/Bus/Relay/BrainRelayTransportHosting.cs:101`; `software/intochat/mesh/Specs/IrohNatTraversalAndRelayFallback*.{feature,cs}`, `software/intochat/mesh/Specs/PeerTrustAndRevocation.feature`; `tools/IntoChat.Aspire/AppHost/Hosting/AspireSoftwareProjector.cs:25`; `ui/macos/Runner/MainFlutterWindow.swift:294` and `ui/macos/Runner/MenuBarController.swift:6` (through workstream B); `ui/lib/runtime/transport/intochat_net_bridge*.dart`, `ui/test/runtime/intochat_net_bridge_test.dart`; `tests/IntoChat.Architecture.Tests.Unit/WaveCMeshAndCryptoRatchetFacts.cs:63-65,72-74`.
- **Done when:**
  - On the two-kernel harness, with each kernel seeded as the other's own device, an envelope posted through the tunnel to `/mesh/v1/envelopes` comes back as the receiver's sealed reply, and a 5 MiB envelope round-trips. If that cannot be set up before E7, this line is dropped, the refusal tests below are the proof, and the pull request says so.
  - The envelope route refuses, each in its own test: a tunnel peer recorded as another person; a tunnel peer recorded as a shared box; a paired peer that holds every scope except `mesh.envelope`; a direct loopback caller.
  - The envelope route reads no client certificate and no grant.
  - Each of the five shard and manifest routes is refused through the tunnel for a peer that holds every scope, and is refused for a direct caller. None of them declares a scope.
  - No listener, option, setting, environment key or screen text for port 7443 remains. `git grep 7443` outside `docs` returns only the kept enum member at `sdk/IntoChat.Sdk.Cloud/Mesh/IMeshSettingsPort.cs:8`, now marked obsolete.
  - `git grep 'mesh.envelope.relay'` returns nothing.
  - The header and the interop file no longer declare the envelope functions.
  - The spec named "simulated NAT" no longer exists.
  - The Release build has no warning for a use of an obsolete mesh wire type.
  - The architecture tests, the mesh specs and the Flutter analyse and test gates are run with the updated pins and reported.
- **Size:** M (was L; the proof between two people, the rewiring of the shard and manifest routes and one file edit went. The deletions are most of what is left.)
- **Depends on:** E4, E4a. Step G4a, which takes the marketplace write methods off the shareable surface and must merge first.

### E6. LAN discovery and a measured path status

- **What:** Add the crate `iroh-mdns-address-lookup` so that paired devices find each other on a LAN by node id. Add the option `LanDiscovery` (default on when mesh is on) under `IntoChatOS:Software:intochat:mesh`. Dial a peer with a full address {node id, relay address, last known direct addresses} taken from the peer record, so no lookup service is needed. Save the addresses that worked back to the peer record. Report per peer the path iroh measured (direct, relayed, none) with its round-trip time, read from `Connection::paths()`, and feed the existing telemetry counters with those measured values. Tell iroh when the OS reports a network change. On macOS the local network usage text in `ui/macos/Runner/Info.plist` is added by workstream B's step B8, which does not wait for this step; this step checks that text when discovery lands and adds a clear status for "local network access is off for IntoChat", told apart from "peer offline" by the error the OS returns on a LAN send. For Windows, write a note in `docs/guides/getting-started.md` on allowing inbound UDP on the kernel's fixed port. There is no installer rule in this iteration, and workstream A has no step for one. Router port mapping is left out of this iteration.
- **Reuse:** `MeshPeerTarget.IrohNodeId` and `RelayUrl` already on the wire record (`sdk/IntoChat.Sdk.Cloud/Mesh/IMesh.cs:22-23`). `EndpointAddr::from_parts`, already used at `native/intochat_net/src/iroh_node.rs:107`. The iroh calls in the table above. The telemetry counters `MeshConnectionPath` and `MeshQuicRttMs` (`sdk/IntoChat/Telemetry/IntoChatTelemetry.cs:144,146`). The status service from E3 and the fixed UDP port from E2a and E3.
- **Files:** `native/intochat_net/Cargo.toml`, `native/intochat_net/deny.toml`, `native/intochat_net/src/iroh_node.rs:143-205`; `software/intochat/mesh/Contracts/MeshOptions.cs`; `software/intochat/mesh/Runtime/Mesh/Transport/IrohNodeHost.cs`; the status service from E3; `docs/guides/getting-started.md` (the Windows note).
- **Done when:**
  - Two machines on one LAN, with relay off and peer records in place, connect with no typed address and reconnect after one of them gets a new address from DHCP. Status says direct. (Needs a person and two machines.)
  - Status shows, per peer, the path and the round-trip time that iroh measured. The telemetry counters carry the same values.
  - On a Mac, with the usage text from step B8 in place, the first start with mesh on shows the local network prompt with that text. With the permission denied, status says local network access is off. It does not report the peer as offline. (Needs a person on a Mac.)
  - With mesh off, no mDNS traffic is sent.
  - `cargo deny` is run with the new crate and reported.
  - `docs/guides/getting-started.md` holds the Windows note on inbound UDP.
- **Size:** M
- **Depends on:** E3. Step B8 (M2) for the usage text; B8 does not depend on this step. Can run beside E4 and E5.

### E6a. Relay modes and a relay recipe

Split from E6 by the review. This is "the relay part of E6" in the cut list of DESIGN.md section 9.

- **What:** Add `RelayMode` (Off, Custom, Public) under `IntoChatOS:Software:intochat:mesh`. `IrohRelayUrl` already exists and is read here for the first time. The relay token is a vault reference, entered through the secret prompt by a person (the prompt's person-only check is step C-S1a). Off: `Minimal` preset, relay disabled, mDNS only; no packet goes to any outside service. Custom: `Minimal` preset, `RelayMode::Custom` with the token. Public: `presets::N0`, n0's relays and n0's DNS lookup; an explicit opt-in, with a text on the switch that says these relays are for development use and that node ids are published to n0's DNS. Default is Off. Report the relay state and its error from `Endpoint::home_relay_status()`. Add `eng/relay` with a config file, a unit file and a short README: TCP 80 and 443, UDP 7842, the shared token, `/healthz`. Pin the relay server to the same iroh version as the client (1.7). The README says who holds the token (the owner) and how it is changed (on the relay, then on each install).
- **Reuse:** `MeshOptions.IrohRelayUrl` (`software/intochat/mesh/Contracts/MeshOptions.cs:24`). The secret vault for the token. The relay facts in the table above. The relay branch already in the builder at `native/intochat_net/src/iroh_node.rs:170-176`.
- **Files:** `native/intochat_net/src/iroh_node.rs:143-205`; `software/intochat/mesh/Contracts/MeshOptions.cs`; `software/intochat/mesh/Runtime/Mesh/Transport/IrohNodeHost.cs`; `eng/relay/` (new).
- **Done when:**
  - With UDP between two machines blocked and a Custom relay set, status says relayed and a request still goes through the tunnel. (The CI form of this is in E11; the two-machine form needs a person.)
  - With the relay address wrong or the token rejected, status shows the reason within 10 seconds.
  - A Rust test shows that in Off mode the builder has the relay disabled and no address lookup other than mDNS.
  - Public mode is off until a person switches it on, and the switch carries the text described above.
  - `eng/relay` holds a config pinned to iroh-relay 1.7, a unit file and the README. A person deploys it and `/healthz` answers. (Needs a person, a server and a DNS name.)
- **Size:** M
- **Depends on:** E3, E6. Owner decision 4 (which relay).

### E7. Real pairing: show a code, paste a code, both sides keep a record

- **What:** A new pairing code, `intochat://pair/v2?...`, defined in the mesh contracts assembly. It carries the minting side's signed device card (device id, display name, device public key, Iroh node id, publisher public key, relay address, direct addresses, and optionally the brain id and brain public keys), a one-time 16-byte secret and a 10-minute expiry. A code minted by the headless command of E7a also marks its card as a shared box.
  Flow between two desktops: B shows a code and chooses what the joiner will be on B (own device, or another person). Showing a code opens B's pairing window. The window closes when the code is used, expires or is cancelled. A pastes the code and chooses what B will be on A (own device, or another person). If the card is marked as a shared box, A records B as a shared box and is offered no choice (DESIGN.md 6.2). A's node dials B in pairing mode: the tunnel header carries a proof made with the one-time secret. B's Rust side admits a node that is not yet paired only while a window is open, only to `POST /mesh/v1/pairing/hello`, and only at a limited rate: a small fixed number of attempts per window and per node id, after which the window closes. This is the one exception to "no unpaired caller" (DESIGN.md 6.4). A posts its own signed card. B checks the proof, the card's signature, and that the card's node id is the node id the QUIC handshake proved. A makes the same checks on B's card from the code. Each side writes the other's peer record through E2a, with its relationship. Brain keys from a card are pinned for envelope checks only on a record that is an own device. The publisher public key from a card is stored in the record; pairing with a shared box never makes that key a trusted publisher, and for the other kinds workstream G's trust list decides. The code is single use. There is no confirmation number: the pasted code already carries a one-time secret and a signed card.
  Mesh on a desktop is off until the person first shows or enters a code. Turning it on is part of opening the pairing window, or of entering the code on the other side, and the switch is saved (DESIGN.md 6.6; section 10, item 12). The screen keeps a switch that turns it off again. That switch is an ordinary action.
  Rebuild the Mesh Devices screen on real data: the device list from the peer directory and the status service; a pair dialog with "show my code" (QR and copy) and "enter a code"; revoke; the mesh switch. A shared box is a peer row marked as such, and the cluster's kernel is one such row. Workstream F's cluster card stays in Settings (step F14) and F does not edit this screen. Keep the one-time secret out of persisted screen state: hold a pending code in memory and use a new state key. Run native calls off the grain's thread. Live path data comes from a small hosted poller and is read when the screen is opened or refreshed. Four kinds of control on this screen are person-only, and no others (DESIGN.md 6.6): showing a code, which opens a pairing window; entering a code, which confirms a pairing; changing a peer's scopes; and revoking. The handler of each calls the check from E4b, and that call is the check. Each of those controls also carries the mark defined in step C-S1, which only keeps the Assistant's screen tool (step C-A3c) away from it. The mesh switch carries neither. Delete the constants: the fixed verification string, the fixed friend code, the speed figure, the storage size, the benchmark button, the fixed pairing address, and the two share toggles that only flip screen state. Route the Settings invite row to the same mint and delete the random-bytes invite builder; `SovereignPeerCard` loses its last uses here and is marked obsolete (see E5). Add the screen's picture fixture in the format of step B1, with neutral names ("Device A", "Device B"). After this step the screen declares `Ready` through step D1's readiness property.
- **Reuse:** `IMesh.RegisterPeer` and `RevokePeer` (`software/intochat/mesh/Runtime/Mesh/Neurons/MeshNeuron.cs:44-74`, `:217-225`). The signing and canonical-bytes pattern of `SovereignPeerInviteUri` (`sdk/IntoChat.Sdk.Cloud/Mesh/SovereignPeerInviteUri.cs:32-48`, `:146-160`). QR drawing already in the screen (`software/intochat/mesh/Internal/MeshDevicesScreen.cs:377`). The device card and signer from E2, the peer directory and pins from E2a, the paired-set push and pairing window in Rust from E4, the person-only check from E4b. Code expiry and lockout ideas from the friends roster. Existing `Screen<TState>` controls only: `ModalOverlay`, `PropertyGrid`, `TextBox`, `Badge`, `SettingRow`, `Button`. The fixture format of step B1.
- **Files:** `software/intochat/mesh/Contracts/` (pairing card and DTOs); `software/intochat/mesh/Runtime/Mesh/Pairing/` (new); `os/IntoChat.OS/Custody/Host/Mesh/MeshHttpEndpoints.cs`; `native/intochat_net/src/tunnel.rs` (pairing window and its rate limit); `software/intochat/mesh/Internal/MeshDevicesScreen.cs:21-50,90,139-318,354-375`; `software/intochat/mesh/Runtime/Mesh/KernelMeshSettingsPort.cs:43-76`; `software/intochat/settings/Internal/SettingsScreen.cs:994` and `software/intochat/settings/Specs/TeamInviteFacts.cs` (through workstream C's pane structure; workstream E makes the change on top of C's latest wave and C's lane reviews it); `sdk/IntoChat.Sdk.Cloud/Mesh/SovereignPeerInviteUri.cs:13` (obsolete mark only); `software/intochat/mesh/Specs/`; the fixture, in the folder step B1 names.
- **Done when:**
  - On two machines: B shows a code, A pastes it, and each Mesh Devices screen lists the other by its display name with the measured path and last-seen time. (Needs a person and two machines. The same flow runs in CI on the two-kernel harness through the routes.)
  - Restart both: still paired and connected, with grain storage set to memory.
  - An expired code, a reused code and an altered code are each refused, each by its own test.
  - A card whose node id differs from the node id the handshake proved is refused.
  - With no window open, an unpaired node is refused in Rust and the kernel's log shows no connection for it. With a window open it reaches the pairing hello route and no other route. After the fixed number of failed attempts the window is closed.
  - A code whose card is marked as a shared box is recorded as a shared box, whatever the pasting side asks for.
  - A desktop that has never paired has mesh off and no UDP socket. After its first pairing mesh is on, and it is still on after a restart.
  - The one-time secret does not appear in the stored screen state.
  - Revoke on one side closes the other's open stream within 2 seconds. The row shows revoked on the next refresh.
  - No fixed value remains on the screen: a spec asserts the screen renders only data from the peer directory and the status service.
  - A spec shows that the Assistant's screen tool cannot show a code, enter a code, change a scope or revoke, and that each of those four handlers refuses a loopback caller that does not hold the presence token. The mesh switch is not among them.
  - The Settings invite row produces the same pairing code. `KernelMeshSettingsPort` no longer makes keys from random bytes.
  - The screen's fixture exists in B1's format and its picture is in the picture loop.
- **Size:** L
- **Depends on:** E2, E2a, E4, E4b, E5. Steps C-S1 (pane structure and person-only mark) and C-A3c (the screen tool's refusal). Step D1. Step B1. Owner decision 3.

### E7a. Headless pairing and peer management for a shared box

Added by the review: a shared box used by several people cannot be run from a screen it does not have. The cluster runs one kernel, on its head box, so it is one device to pair (DESIGN.md 6.13).

- **What:** Kernel subcommands, in the pattern of the existing `skill` subcommand, that talk to the running kernel on the same box: `mesh pair` (print a code), `mesh peers` (list device id, name, relationship, scopes, limits, path, last seen), `mesh scopes` (turn a scope on or off for a device, with its limit), `mesh revoke`, and `mesh status`. The card in a code printed by `mesh pair` marks this kernel as a shared box, so the machine that pastes it records a shared box (E7). On the box, the joiner is recorded as another person with no share; `mesh scopes` then switches shares on. The command has no "own device" preset: nobody records a shared box as an own device. Pairing, scope changes and revoking are person-only actions. The command proves the person the way DESIGN.md 6.6 defines it for a machine with no screen: it runs as the kernel's operating-system user, which on the cluster is the service user of step F18's unit, reads the presence token from the presence file that only that user can read (the file that the key in E4b names), and sends it. The kernel's handlers call the check from E4b. No route here is trusted by address: a loopback connection without the token is refused, and a tunnel connection can never pass. Changes take effect on the running kernel without a restart. A successful pairing is written to the log with the peer's name and device id.
- **Reuse:** The subcommand entry at `os/IntoChat.Kernel/Program.cs:7-11` and `os/IntoChat.Kernel/Hosting/SkillCliCommand.cs:8-30`; the launcher's pass-through at `os/IntoChat.OS/Boot/IntoChatLauncher.cs:37`. The presence file (`sdk/IntoChat.Sdk.Cloud/Boot/PresenceFile.cs:11-35`) and the check from E4b. The pairing service from E7 and the peer directory from E2a.
- **Files:** `os/IntoChat.Kernel/Program.cs`, `os/IntoChat.Kernel/Hosting/` (new mesh subcommand); `os/IntoChat.OS/Custody/Host/Mesh/MeshHttpEndpoints.cs` (local admin routes); `software/intochat/mesh/Runtime/Mesh/Pairing/`; a short section in `eng/spark/README.md`, which workstream F writes and owns (step F18; the file does not exist at the commit read).
- **Done when:**
  - In the two-kernel harness, one kernel is started with no screen, no posture set and the presence file key of E4b set. `mesh pair` prints a code; the other kernel pastes it through its route and records a shared box; `mesh peers` lists the new peer as another person with no share; `mesh scopes` turns `compute.infer` on and a request that needs it then returns 200; `mesh revoke` closes the open stream within 2 seconds. No restart happens between these.
  - A call to the admin routes without the presence token is refused, from the loopback address too. A call through a tunnel connection is refused.
  - The subcommand offers no way to record a peer as an own device (test over its options).
  - On the real cluster, a person with shell access pairs a Mac this way and the kernel's log names the paired device. (Needs a person and the cluster.)
- **Size:** M
- **Depends on:** E7 (the pairing service), E4b. E8 for the `mesh scopes` part.

### E8. Scopes and limits per peer, and revocation

- **What:** Workstream E owns the scope list. Define it in one place in the SDK. There are six.

  | Scope | Guards | Limit kept in the peer record | Own device | Shared box | Another person |
  | :--- | :--- | :--- | :--- | :--- | :--- |
  | `compute.infer` | The gateway routes step F15 declares it on | Requests per minute | On | Never | Off until switched on |
  | `compute.voice` | The voice route step F15 declares it on | Requests per minute | On | Never | Off until switched on |
  | `compute.image` | The image route step F15 declares it on | Requests per minute | On | Never | Off until switched on |
  | `storage.backup` | The routes step H1 rewires or adds. No route in this workstream. | A byte quota, and requests per minute with a high limit | On | Never | Off until switched on |
  | `knowledge.read` | The shelf routes step G11 adds | Requests per minute | On | Never | Off until switched on |
  | `mesh.envelope` (internal, never shown as a share) | `POST /mesh/v1/envelopes` | Requests per minute | On | Never | Never |

  The three kinds of peer are those of DESIGN.md 6.2. An own device holds everything. A shared box, as a peer of a person's machine, holds nothing, and no switch is offered for it: the box gets no way into that machine's brain. The scopes a person's machine holds on the box live in the box's own record of that machine, where the machine is another person and `mesh scopes` switches its shares on (E7a). Another person gets nothing until the owner switches a share on with its limit, and can never be given `mesh.envelope`.
  The relationship, the scopes and the limits live in the peer record (E2a). The far end reads them there on every request. Nothing is issued, stored by the holder, presented, renewed or expired. A scope is shown as a switch only if a loaded package has registered that it enforces it, so the screen cannot offer "share the GPU" on a machine where nothing checks it. Requests are counted per peer per minute on every tunnel request, in the HTTP middleware from E4, with the limit taken from the scope the route declares. That holds for every scope. `storage.backup` has a high request limit, so that an upload sent in many parts is not cut off, and a byte quota as well. Both are kept in the peer record. The middleware from E4 enforces the request limit, and step H1 enforces the byte quota on the routes it rewires. Turning a scope off closes that peer's open streams. Revoking a peer removes its record, pushes the new paired set to Rust and closes that peer's connections. It no longer raises the brain-wide revocation epoch, so it changes nothing for any other peer. Show each peer's scopes and limits on the Mesh Devices screen. The controls that change them are person-only controls whose handlers call the check from E4b; reading them is an ordinary action.
  Delete the scope name `mesh.owner.edge`: the tier it served is gone and it has no other reference in this repository (fact 26). The two grant scope names for shards (`mesh.shard.rw` and `mesh.shard.read`) are not peer scopes. They stay only as long as the closed shard and manifest routes keep their grant check. Step H1 removes the grant reading from every shard and manifest handler, those two names and the revocation epoch check. If workstream H is cut (DESIGN.md section 9), a last pull request under this step removes the same three things instead, and the routes stay closed: they declare no scope, so default deny refuses them through the tunnel, and the certificate filter that E5 left in place still refuses a direct caller.
- **Reuse:** The scope name constants (`sdk/IntoChat.Sdk.Identity/Mesh/CapabilityGrantVerifier.cs:10-16`). The peer record and its store (E2a). The middleware and `RequireMeshScope` metadata (E4). `MeshOptions.MaxHostedBytesPerPeer` as the default byte limit (`software/intochat/mesh/Contracts/MeshOptions.cs:16`). The revoke path in `software/intochat/mesh/Runtime/Mesh/Neurons/MeshNeuron.cs:63-74`, `:217-225`. The status codes already mapped at `os/IntoChat.OS/Custody/Host/Mesh/MeshEndpointFilters.cs:45-51`. The person-only check from E4b.
- **Files:** `sdk/IntoChat.Sdk.Identity/Mesh/` (scope list, scope registration); `sdk/IntoChat.Sdk.Identity/Mesh/CapabilityGrantVerifier.cs:15` (delete the constant); `sdk/IntoChat.Sdk.Cloud/Mesh/IMesh.cs:11-24` (additive optional members only); `software/intochat/mesh/Runtime/Mesh/Neurons/MeshNeuron.cs:63-74`; `os/IntoChat.OS/Custody/Host/Mesh/MeshIngress.cs`; `software/intochat/mesh/Internal/MeshDevicesScreen.cs`. Only if workstream H is cut: `os/IntoChat.OS/Custody/Host/Mesh/MeshHttpEndpoints.cs:72,79,88,123,143` (the grant reading in the five handlers) and `sdk/IntoChat.Sdk.Identity/Mesh/CapabilityGrantVerifier.cs:12-13,169` (the two names and the epoch check).
- **Done when (two-kernel tests unless it says otherwise):**
  - A peer paired as another person gets 403 on every scoped route, the envelope route included.
  - A peer recorded as a shared box gets 403 on every scoped route. Writing any scope to its record is refused.
  - Writing `mesh.envelope` to a record that is not an own device is refused.
  - After the owner turns `compute.infer` on, a route that needs it returns 200. Request N+1 inside a minute returns 429.
  - After the owner turns the scope off, the next request returns 403 and an open stream under it is closed.
  - After revoke, the open stream is closed within 2 seconds and a new tunnel is refused in Rust.
  - With three peers, revoking one changes nothing for the other two.
  - A peer paired as own device reaches every scope in the table that a loaded package enforces.
  - The peer record keeps a byte quota for `storage.backup`, with the existing option as its default, and a request limit per minute that is higher than the default of the compute scopes. No route in this workstream enforces the byte quota; that proof is step H1's. The request limit is enforced by the middleware from E4, as for any scope.
  - An unknown scope name is refused when it is written to a peer record. `mesh.owner.edge` and the two grant scope names for shards are unknown names here.
  - `git grep 'mesh.owner.edge'` outside `docs` returns nothing.
  - A spec shows a scope switch only when a package has registered the scope, shows no switch on a shared-box row, and shows each peer's scopes and limits as stored.
  - A scope change or a revoke from a loopback caller that does not hold the presence token is refused.
  - No renewal or 30-day expiry code exists.
  - Only if workstream H is cut: `git grep` for `mesh.shard.rw` and `mesh.shard.read` outside `docs` returns nothing, no shard or manifest handler reads a grant, the revocation epoch check is gone, and each of the five routes still refuses a tunnel peer that holds every scope and refuses a direct caller.
- **Size:** M
- **Depends on:** E7, E4b. Owner decision 3.

### E9. Consumer proof: the cluster reached by device id, with chat inference through the tunnel

- **What:** Prove the seam with a real consumer, together with step F15. Let the stored cluster record carry the cluster kernel's device id. When it is set, the assistant's cluster discovery and its chat client use the `IMeshTunnel` seam for that device instead of a saved LAN address. No address is saved for a paired cluster. Discovery by device id replaces the UDP path for a paired cluster here; workstream F keeps and hardens the UDP path for machines that are not paired yet (steps F7 and F10), and F15 then deletes its use for a paired cluster. This step does not edit `software/nvidia/spark/Internal/NvidiaSparkEndpoints.cs`. Step F15 owns every scope declaration in that file and registers the three compute scopes as enforced when the package runs in host mode; the mesh package registers nothing for compute. E9 and F15 land together, in this order so that neither waits on the other: F15's first pull request declares the scopes on the gateway's routes (it needs only E4 and E8); E9 lands next and is proven on F15's first declared route, chat completions under `compute.infer`; the rest of F15 follows. Both steps edit `sdk/IntoChat.Sdk.AI/Registry/SparkClusterStore.cs`: E9 adds the device id to the stored record first, and the rest of F15 builds on that. Add `mesh doctor`, a command and a route that prints device id, node id, relay state, and per peer the path and round-trip time.
- **Reuse:** `SparkClusterStore.Save` and `TryResolveStoredEndpoint` (`sdk/IntoChat.Sdk.AI/Registry/SparkClusterStore.cs`). `IntoChatClusterDiscovery.DiscoverAsync` (`software/intochat/assistant/Internal/Providers/IntoChatClusterDiscovery.cs:29-43`). The provider HTTP client factory in `software/intochat/assistant/Internal/Providers/` (`software/intochat/assistant/Internal/Providers/ProviderHttpClients.cs`, `software/intochat/assistant/Internal/Providers/IRuntimeClientFactory.cs`; named from the folder listing, not read line by line). `IMeshTunnel` from E4, scopes from E8, the subcommand pattern from E7a. The scope declarations of step F15.
- **Files:** `sdk/IntoChat.Sdk.AI/Registry/SparkClusterStore.cs`; `software/intochat/assistant/Internal/Providers/IntoChatClusterDiscovery.cs:34-41` and the cluster chat client beside it (the assistant package is workstream C's; workstream E makes the change on top of C's latest wave and C's lane reviews it); `software/intochat/mesh/Runtime/Mesh/` (doctor).
- **Done when:**
  - In CI on the two-kernel harness, with one kernel in host mode in front of a stub model server and F15's scope declaration on the chat route: a streamed chat completion sent through the tunnel returns its chunks one by one, and the host's log shows the request arrived on a tunnel connection from the caller's device id. A peer without `compute.infer` gets 403 on the same request.
  - On a Mac paired with the real cluster, with no LAN address in the stored cluster record: the assistant's cluster snapshot shows the cluster as reachable and lists its models, and one chat turn in the app streams its answer from the cluster through the tunnel. (Needs a person, a Mac and the cluster.)
  - For a paired cluster the stored cluster file holds a device id and no address (test).
  - A machine that is not paired is refused on the tunnel path in Rust. (Its direct LAN access is unchanged until step F15a; this file does not claim otherwise.)
  - `mesh doctor` prints the measured path and round-trip time for the cluster.
- **Size:** M
- **Depends on:** E8, E7a. Step F15's first pull request (the scope declarations); the two steps land together.

### E10. Review of step A10's pull request: the native library in every package and in the kernel tarball

- **What:** DESIGN.md 6.9 gives the build to step A10 (M1). Workstream E does not build it. This step is the review of A10's pull request. It is done in M1, and A10's "done when" waits for nothing later in this workstream. E reviews every Rust change and checks the pull request against these requirements:
  - build `intochat_net` for macOS arm64, Windows x64, Linux x64 and Linux arm64;
  - build it into both places a kernel ships from: the desktop packages, and the linux-arm64 kernel tarball job in `.github/workflows/_release-packages.yaml`, because the cluster's head box runs the bare kernel from that tarball (DESIGN.md 6.13);
  - build the Linux arm64 library against a glibc no newer than the one on the cluster's head box (the glibc floor); step F2 records that glibc version and the CPU features, and A10 takes its floor from there;
  - stage the library into the kernel's own folder, or add one import resolver, because today it is copied to a folder the kernel does not search (fact 19);
  - change "copy if present" to "fail the release if missing";
  - point the mesh project's copy at the staged folder per runtime identifier instead of the developer's build folder;
  - run `cargo deny` and `cargo test` in CI on every target that has a runner.

  The version check at kernel start is E3's (M3) and is no part of this review. The status check on packaged builds and on the tarball, which used to close this step, is now a "done when" line of E3. Step A11 (M2) boot-checks the tarball as well as the desktop packages. No separate signing task is needed: the code shows the release tool signing every `.dylib`. E also reviews the Rust source change in the open Rust CI pull request that step A5 hands to this workstream; A-base.md names it, and its state was not re-checked.
- **Reuse:** As A10 names them. The staging code is at `tools/IntoChat.Release/Distribution/OsBundleStage.cs:116-130`.
- **Files:** None in this workstream.
- **Done when:** Workstream E has reviewed A10's pull request, every Rust change included, against the list above, and the review is recorded on the pull request. Each requirement is either met there or named there as open. Nothing in this step waits for E3 or A11.
- **Size:** S (review only)
- **Depends on:** A10's pull request being open. This step is its review, and the two close together in M1.

### E11. Tests across a real NAT and two machines

The two-process harness moved to E3a. This step keeps the rest.

- **What:** Three layers.
  - (a) The full suite on the two-kernel harness: pair through the routes, then HTTP, server-sent events, WebSocket, an envelope call between two own devices, a scope change, revoke, restart.
  - (b) A Linux CI job with network namespaces: one "public" namespace running `iroh-relay --dev`, two client namespaces each behind its own masquerading NAT. Case 1, ordinary NAT: the tunnel carries a request and the path ends up direct. Case 2, direct UDP between the clients dropped: the path is relayed and the tunnel still carries a request. Case 3, relay stopped: status reports unreachable with the reason. A Rust test that removes IP transports on one node also proves the relay path without root. This is "the NAT part of E11" in the cut list of DESIGN.md section 9.
  - (c) A written two-machine checklist run with `mesh doctor`: a Mac and a Spark on the LAN; the Mac on a phone hotspot and the Spark at home. The results (path, round-trip time, one streamed chat completion, a 10-minute voice-style stream) are saved in the repository, with no addresses or names in them.
- **Reuse:** The harness from E3a. `iroh-relay --dev` and the builder's `clear_ip_transports` (public iroh source). `mesh doctor` from E9. Test project naming rules from AGENTS.md.
- **Files:** `tests/IntoChat.Tests.E2E/Kernel/` (suite); `native/intochat_net/src/tunnel.rs` tests; `eng/mesh/netns-nat-test.sh` (new); `.github/workflows/_ci-dotnet.yaml` (new job); `eng/mesh/two-machine-checklist.md` and a results file.
- **Done when:** CI shows the two-kernel suite and the three namespace cases on a runner that has real network namespaces (a loopback-only runner does not count). The checked-in two-machine results show a direct path on the LAN and a path from a phone hotspot that carried a streamed chat completion, with numbers. Part (c) needs a person with both machines and a phone hotspot. Running (c) with those results is the condition in DESIGN.md 6.11 for step F15a. Until then the third-party VPN's address range is a visible, switched-on entry in the site configuration, written there by step F18 and not a default in code. At F15a that entry is removed and the gateway stops listening on every interface.
- **Size:** L
- **Depends on:** E6, E6a, E7, E8, E9.

### E12. Make the Allow-LAN switch honest

- **What:** The boot manifest writes posture `Paired` when Allow-LAN is on. The posture type has only `Open` and `Secured` and is bound from configuration, so the code shows that option binding would most likely fail at kernel start (read from code, not run). The Swift launcher writes the value to a different key that nothing reads. Minimal fix: stop writing an invalid posture, stop binding every interface from this switch, and hide the switch. A desktop client attached to a kernel on another machine is not supported in this iteration (DESIGN.md section 3), so nothing replaces the switch.
- **Reuse:** `KernelBootManifest.AuthPosture` and `BindUrl` (`sdk/IntoChat.Sdk.Cloud/Boot/KernelBootManifest.cs:17-18`; the record's shape stays, it is a wire type). `IdentityPosture` (`os/IntoChat.OS/Custody/Identity/Contracts/IIdentityProvider.cs:15-20`).
- **Files:** `sdk/IntoChat.Sdk.Cloud/Boot/KernelBootManifest.cs:17-18`; `os/IntoChat.OS/Boot/KernelBootstrapHosting.cs:51-62`; `ui/macos/Runner/KernelSupervisor.swift:231` (through workstream B); the settings row for the consent key `allow-lan-mobile` (`sdk/IntoChat.Sdk.Identity/Devices/IDeviceAuthority.cs:12`), through workstream C's pane structure; workstream E makes the change on top of C's latest wave and C's lane reviews it.
- **Done when:** With the stored Allow-LAN setting true, the kernel starts, binds loopback only and reports posture `Open`. The switch is not shown. A test covers the manifest value.
- **Size:** S
- **Depends on:** None. The question is settled: a client attached to a kernel on another machine is a non-goal of this iteration.

## Review findings and how each was resolved

The reviewer's verdict was "sound with fixes". Every blocker, major, minor, missing step, cut and size correction is listed. Where the reconciliation pass changed a resolution, the cell says so.

### Problems

| # | Severity | Finding | What the design now does |
| :-- | :--- | :--- | :--- |
| 1 | Blocker | Two default installs share brain id `owner`, so a call between them can never be remote. The E5 proof cannot hold. | Changed E2: it is the whole identity model of DESIGN.md 6.2, with a unique brain id. Peers are keyed by device id (E2a). Changed again by the reconciliation pass: E2 lands in M1 before any build keeps data, so no rows are migrated, and E5 no longer has to prove a call between two people. |
| 2 | Blocker | Pairing does not survive a restart: peers and pins are in grain state or memory, and the trust store hydrates from the wrong grain. | Added E2a, a file-backed peer directory loaded at kernel start, with the pins. Cold hydration is removed. Changed for section 6.5. |
| 3 | Blocker | The tunnel turns a remote peer into a loopback caller, and many places treat loopback as the owner. | Changed E4: the connection's remote address is overwritten with a non-loopback address; the scope check is the first HTTP middleware and denies when no route matches. Added E4a, a test over every route and every loopback-trust site. The reconciliation pass added E4b: a loopback process without the presence token is not the person either. The second pass made E4b also change the existing person-only attribute and supply a library call for an offline command. Changed for sections 6.4 and 6.6. |
| 4 | Blocker | Signed grants on the tunnel are unsafe and break storage routes: a peer can sign itself any scope, flipped grants put every peer's data under the host's id, and one revoke voids every other peer's grant. | Changed E4, E5 and E8: no signed grant travels through the tunnel; scopes and limits are read from the far end's own peer record. Changed again by the reconciliation pass: this workstream does not open the shard and manifest routes at all. They stay closed until step H1 rewires them to the peer record and removes the grant reading. Revoke removes the record and no longer raises the brain-wide epoch. Changed for section 6.4. |
| 5 | Major | The near end's local tunnel port is open to any local process and to any web page through WebSocket. | Changed E4, and changed again by the reconciliation pass: the near end opens no listening port. `IMeshTunnel` returns an HTTP handler and a WebSocket connection for a device id, and callers never get an address. |
| 6 | Major | E3 makes the node reachable while the old open handlers can still hold 1024 frames of 16 MiB. The tunnel has no cheap check in Rust. | Changed E3: the envelope and blob handlers are removed in the same change. Changed E4: the paired node id set is pushed to Rust and others are refused before any loopback connection; streams per peer are capped. |
| 7 | Major | Nothing turns mesh on for a Mac, and the kernel port is not known when the node starts. | Changed E3: a real switch saved in E2a, `ResolveDesktopAware` deleted, port and secret handed to Rust after the application has started. The default is settled: off until the first pairing, which turns it on in E7 (DESIGN.md section 10, item 12). |
| 8 | Major | E5's "done when" and file list do not match the repository; the ratchet test pins deleted files; the envelope client needs a client certificate; the proof needs peers that only exist after pairing. | Changed E5: the missing files and the ratchet test are listed; the grep is narrowed to "no listener, option, setting or text for 7443" with the kept enum member named; the client uses the tunnel handler; peers and pins are seeded through E3a as own devices. The reconciliation pass shrank the step and its size is M again. |
| 9 | Major | E6 has platform facts wrong: a denied macOS permission blocks all LAN traffic; the UDP port changes each start; `net_report` is unstable; port mapping on by default opens a router port unasked. | Changed E6: a "local network access is off" status, with the usage text added by step B8; a fixed UDP port (E2a, E3); only `paths()` and `home_relay_status()`; port mapping left out. Split into E6 and E6a. |
| 10 | Major | E10 stages the library where the kernel will not find it; the signing risk does not exist. | E10 is handed to step A10 (DESIGN.md 6.9). The staging fix and "no separate signing task" are handed on as requirements. The reconciliation pass added the linux-arm64 kernel tarball, the glibc floor and the per-target `cargo test` and `cargo deny` to what A10 builds. The second pass made E10 the review of A10's pull request, in M1. |
| 11 | Major | Pairing does not fit a headless shared box, and the screen plan ignores how screens work. | Changed E7: the confirmation number is cut; the secret stays out of stored state; a new state key; native calls off the grain thread; a hosted poller; "row shows revoked on next refresh". Added E7a for headless pairing and management. The reconciliation pass made the headless command mint shared-box codes and prove the person with the presence file. |
| 12 | Major | E9 stops short: chat, images and voice still return 403 through the tunnel; the "unpaired machine" check is hollow; discovery would save a tunnel port. | Changed E9: one streamed chat completion through the tunnel is the proof; the record stores the device id and no address; the file states that direct LAN access is unchanged until F15a. Changed again by the reconciliation pass: the scope declarations on the gateway's routes are step F15's, which owns that file; E9 and F15 land together. |
| 13 | Major | The custody root differs by launch path on every OS; failing closed then stops the kernel on the second path; amnesic mode is not covered. | Changed E2, part 1: the same root on every launch path, with a test per path that exists in M1 (step F18 adds the systemd path); amnesic mode keeps the identity in memory and says so. |
| 14 | Minor | E1's grep cannot hold inside E1. | Changed E1: the grep is limited to the README and the manifest. |
| 15 | Minor | The Kestrel question is already answered; a check once per connection limits connections, not requests. | Changed E4: no spike, no fallback listener; requests are counted per peer in the HTTP middleware. |
| 16 | Minor | Leaving the blob source "unregistered" breaks the delete rule. | Changed E3: the blob source, `native/intochat_net/src/blobs.rs`, the `iroh-blobs` dependency and the now-empty interface are deleted, and the ratchet test is updated. |

### Missing steps

| Finding | What the design now does |
| :--- | :--- |
| A step that gives each install a unique brain id | E2, part 5, in M1. |
| A durable device-level peer store that needs no database | Added E2a. |
| A decision and a switch for mesh on a desktop | E3 (the switch), E7 (the first pairing turns it on). Settled in DESIGN.md section 10, item 12. |
| Move the two-kernel harness before E4 | Added E3a. |
| A test of default deny across every route and every loopback-trust site | Added E4a. |
| Headless management on the Spark | Added E7a. |
| A fixed UDP port saved with the identity | E2a stores it, E3 binds it. |
| macOS local network text and a "denied" status; a Windows note or rule for inbound UDP | Step B8 adds the text. E6 adds the status and writes the Windows note in `docs/guides/getting-started.md`. There is no installer rule. |
| Update the ratchet test in the same changes that delete what it pins | E3 and E5 both list the file. |
| Pin the relay server version and say who holds the token | E6a. |
| A check that separates the person from a local process (found by the builder check) | Added E4b. |

### Cut as oversized or unneeded

| Finding | What the design now does |
| :--- | :--- |
| Signed grants on the tunnel path | Cut. Scopes are read from the peer record (E4, E8). |
| The 6-digit confirmation number | Cut (E7). |
| The address refresh route between peers | Cut. iroh finds current addresses through mDNS or the relay; addresses that worked are saved to the peer record (E6). |
| Router port mapping as a default | Cut entirely; there is no opt-in either. A manual port forward to the fixed UDP port is the path with no relay. |
| The 10-second throughput figure in `mesh doctor` | Cut. Path and round-trip time remain (E9). |
| Grant renewal and the 30-day expiry | Cut with the grants (E8). |
| The separate dylib signing task | Cut; handed to A10 as a note (E10). |
| A migration of stored rows keyed `owner`, with a backup first | Cut by the reconciliation pass. E2 lands before any build keeps data. |
| The loopback listener on the near end of the tunnel | Cut by the reconciliation pass (E4). |
| A proof of a call between the brains of two people | Cut by the reconciliation pass (E5). Not in this iteration. |

### Size corrections

| Finding | What the design now does |
| :--- | :--- |
| E2: M to L | Applied. It lost the row migration in the reconciliation pass and gained the publisher key and the backup seam; it stays L. |
| E5: M to L | Applied by the review, then shrunk by the reconciliation pass: M. |
| E6: M to L, split in two | Applied as E6 (M) and E6a (M). |
| E8: S or M without grants | M: it also carries the scope list, the registration seam and the three kinds of peer. |
| E7: stays L | Applied. The headless commands are their own step, E7a (M). |
| E9: S or M | M: it includes the chat client over the tunnel and the streamed proof. |
| E4b: M to L (second pass) | Applied. It now also changes the enforcement of the person-only attribute, which marks 14 members in 7 contract files, and supplies the library call for an offline command. |
| Total is low | Applied: eight to ten weeks of serial work, as an estimate. E4b was added after it was made and is now L. |

### From the cross-workstream check

| Finding | What the design now does |
| :--- | :--- |
| Identity: three workstreams each invent one | E2 is the one model, in M1. F uses the device id and display name as a label (F11a). G signs bundles with the publisher key that E2 creates and stores (G5). |
| Port 7443: E deletes it, F names it as a need | Deleted in E5 per DESIGN.md 6.3. F uses the tunnel seam of E4. |
| Native library: A10 and E10 are the same job | A10 builds it, the kernel tarball included. E10 is the review of A10's pull request, in M1. |
| Documents: A15, E1 and G13 edit the same files | E1 writes ADR-0009 and its row in `docs/adr/README.md`, and the mesh package's own files. It sends the rest to A15. |
| Mesh Devices screen has four claimants | E7 owns it and adds its fixture. D hides it until then. The cluster appears there as a peer row. F's cluster card stays in Settings and F does not edit the screen. |
| The screen tool can press pairing and grant controls | E7 and E8 make them person-only with the check from E4b. The mark from C-S1 keeps the screen tool away from them and is not the check. Specs prove both refusals. |
| Kernel HTTP security has no owner | E4 (the mark), E4a (the walk, including direct LAN callers), E4b (the person-only check), E12 (the LAN bind). F stops listening on every interface at F15a. |
| Migration of data keyed `owner` is not covered | Not needed: E2 lands before the first build that keeps data. Existing homes get a file-level move only. |

## Decisions for the owner

The last column is the decision number in DESIGN.md section 10 (1 to 12). Approving the design accepts the recommendations.

| # | Question | Options | Recommendation | DESIGN.md section 10 |
| :-- | :--- | :--- | :--- | :--- |
| 1 | Is Iroh, a Rust library over FFI, the accepted transport, replacing the v2 line "pure .NET with WireGuard"? | (a) Keep Iroh and record it in ADR-0009. (b) Rewrite on `System.Net.Quic`. (c) Stay on a third-party VPN. | (a). The code exists. (b) means writing NAT traversal and a relay on a QUIC stack Microsoft does not test on macOS. (c) keeps the outside VPN. | 4 |
| 2 | Which relay carries traffic when two devices cannot connect directly? | (a) One self-hosted `iroh-relay` on a server already rented: a DNS name, TCP 80 and 443, UDP 7842, a shared token. (b) n0's public relays: no setup, no service level, rate limited, n0 sees connection metadata and node ids go to n0's DNS. (c) No relay: LAN only. | (a) for the team. Ship the default as Off. Keep (b) as an opt-in switch for the first week. One relay is one point of failure and someone must keep it running. | 4 |
| 3 | Delete the port 7443 tier and the mock WireGuard fields in this repository? | (a) Delete the listener helpers, options, settings fields and screen text; keep the wire types in the cloud SDK and mark the unused ones obsolete. (b) Finish mTLS on 7443. | (a). Deleting the wire types themselves is not offered here: it waits for the cloud owner (DESIGN.md 6.13). | 4 and 5 |
| 4 | Confirm the three kinds of peer of DESIGN.md 6.2, and that shared rooms between people wait for a later iteration. | Own device: everything. Shared box: nothing from the person's brain. Another person: (a) nothing until each share is switched on with a limit; (b) the same as an own device. | Own device: everything. Shared box: nothing. Another person: (a). Shared rooms wait. | 3 |

**Settled since the first draft. These are no longer questions.**

- The identity model and existing homes. The model is the designer's call in DESIGN.md 6.2. No stored rows are migrated, because E2 lands before the first build that keeps data.
- Mesh on a desktop: off until the first pairing, which turns it on. It goes ahead as recommended (DESIGN.md section 10, item 12).
- The Allow-LAN switch: E12 hides it and stops it writing an invalid posture. A client attached to a kernel on another machine is a non-goal (DESIGN.md section 3).
- The shared SDK types: kept and marked obsolete (DESIGN.md 6.13).

**Waits for the cloud owner (DESIGN.md section 10, decision 10). None of these blocks a merge or a milestone.**

- Deleting the obsolete mesh wire types under `sdk/IntoChat.Sdk.Cloud/Mesh/`.
- Whether the cloud relay for brains stays the fallback when no direct path exists. The existing order is kept and no code change is planned.
- Whether anything in the cloud repository uses the scope name `mesh.owner.edge`. E8 deletes it; if a use is reported it is restored as an obsolete constant.
- Whether cloud accounts, billing or the brain relay key anything to brain id `owner`, which E2 replaces on every new home.

## Calls the designer made

- No change to `framework/src` is needed anywhere in this workstream.
- One key store holds four separate records. Two belong to the device: the signing key (P-256) and the Iroh seed (Ed25519). Two belong to the brain: the brain key and the publisher key (Ed25519). A card signed with the device key names the node id and the publisher public key, and the QUIC handshake proves the node id.
- E2 stays one step, as DESIGN.md names it, with parts that land as separate pull requests in a fixed order.
- The brain id is derived from the brain's own signing key. The local login name stays `owner`.
- The peer directory is the single source of truth for peers. The `IMesh` grain is a front over it.
- The envelope route is kept for own devices only and gets no protocol of its own.
- The tunnel ends only at the kernel's own loopback port. Other local services, such as model servers on the cluster, stay behind the kernel's own proxy routes.
- Authorisation happens in managed code. Rust moves bytes, hands over the authenticated node id and refuses node ids that are not paired. Authorisation needs no callback from Rust into .NET.
- On the far end a preface on the kernel's existing listener is used instead of a second listener. On the near end there is no listener at all.
- The internal scope is named `mesh.envelope`, as DESIGN.md 6.4 names it. Default deny means the envelope route needs a scope too; it is on for an own device, never given to anyone else, and never presented as a "share".
- The shard and manifest routes are left closed by leaving their existing check in place. Step H1 replaces it.
- A scope switch is shown only for a scope that a loaded package has registered as enforced.
- Pairing is by paste on a desktop. The QR code is still drawn for a later phone client.
- A kernel with no screen always pairs as a shared box, and on the box every joiner is another person whose shares are switched on by command. "Own device" is offered only between two desktops. This follows from the rule that nobody marks a shared box as an own device.
- E4b adds a narrower check beside the existing ones. It leaves `IsPersonInPerson` and `CanInvokePersonOnly` alone for the code that reads them directly, and changes the enforcement of the person-only attribute, as DESIGN.md 6.6 rules.
- In the signed-in posture the owner's own session counts as in person, as it does now; the presence token is the rule where the posture is Open.
- No address lookup service is used in Off and Custom relay modes. Only the opt-in Public mode uses n0's DNS.
- Default relay mode is Off.
- The third-party VPN's address range stays allowed, as a visible entry in the site configuration and not a default in code, until part (c) of E11 has been run (DESIGN.md 6.11). Removing it, and the loopback-only bind of the gateway, are workstream F's step F15a.
- Router port mapping is left out completely.
- The fast Spark-to-Spark link is not routed through the tunnel. Userspace QUIC is for Mac-to-cluster access and control.
- New wire fields are additive and optional. The new pairing card lives in the mesh contracts assembly. The old `SovereignPeerCard` shape is kept and marked obsolete.
- E5 is sized M after it was shrunk. The size was not given by the master design.
- E4b is sized L. The ruling makes it L if the audit of the person-only attribute finds more than a handful of uses, and a search at the commit read finds 14 marks in 7 contract files (fact 27).
- For an offline command, E4b's library call takes the operating-system user who owns the home's owner-only files to be the person. With the kernel stopped there is no token to check.
- The setting that step F18's unit sets for the presence file is the existing key `IntoChatOS:Security:PresenceTokenFile`. No new key is added.
- In a restore over a home that holds data, the key store replaces the two brain records only, and the device card is signed again.
- If workstream H is cut, the shard and manifest routes stay closed by default deny and by the certificate filter that E5 left in place. E8 then removes only the grant reading, the two shard scope names and the epoch check.
- The mesh switch on the Mesh Devices screen is an ordinary action. The person-only actions there are opening a pairing window, confirming a pairing, changing scopes and revoking.

## Risks

- **Size.** The estimate is eight to ten weeks of serial agent work. If time is short, DESIGN.md section 9 cuts E6a and part (b) of E11 first; the third-party VPN then stays for use outside the LAN.
- **E2 slipping behind the first durable build.** The design has no row migration because E2 lands before step A6's store reaches anyone. If E2 slips behind A6, data written by preview builds under brain id `owner` may be reset. A home that was run with a Postgres connection string already holds such rows (`os/IntoChat.Kernel/Hosting/RuntimeHostStorageConfiguration.cs:33-37`); they are not migrated either.
- **The frozen framework and `owner`.** The frozen framework maps a key with no brain prefix to brain `owner` (`framework/src/DigitalBrain.Runtime.Orleans/Neuron.cs:198`). Product code must always pass brain-qualified keys, and the E2 architecture test guards only the literal.
- **Launch paths.** If two ways of starting the kernel still open different custody roots after E2, the kernel refuses to start on one of them. That is the intended failure, and it is loud. The systemd path has no such test until step F18 adds it in M2.
- **The remote address overwrite.** The design rests on the HTTP layer seeing the overwritten address. This was read from public Kestrel source and not run. It is the first test in E4. If it does not hold, the fallback is to drop the "loopback" property at the HTTP layer with a feature that every trust site reads, which is a larger change.
- **The near end without a listener.** Handing a QUIC stream to managed code across the FFI boundary is new surface in `native/intochat_net` and in the interop file. It replaces the loopback listener of the earlier draft. If it proves harder than read, E4 grows; a listener is not the fallback.
- **The person-only check changes one thing for local agents.** After E4b a tool that asks for confirmation also asks when a loopback agent calls it, where today that agent counts as the person (`os/IntoChat.OS/Provisioning/Mcp/Tools/McpConfirmationGate.cs:27`). Local agent workflows and test harnesses that relied on that need the presence token.
- **Ruling against code: the person-only attribute.** DESIGN.md 6.6 says that nothing outside its list is person-only and that everything else an agent can do today is unchanged. It also makes the existing person-only attribute require the presence token. At the commit read that attribute marks 14 members in 7 contract files (fact 27), and most of them are outside the list: pushing a branch from a dev box (`sdk/IntoChat.Sdk.Cloud/DevBox/IDevBox.cs:48`); approving, mounting and unmounting skills and runtime software (`sdk/IntoChat.Sdk.Sandbox/BehaviorContracts.cs:101,105,109`; `sdk/IntoChat.Sdk.Sandbox/ISoftwareHost.cs:40,43`; `software/intochat/marketplace/Contracts/Behaviors/IBehaviorAuthoring.cs:19,22`); installing and inhibiting a skill overlay (`sdk/IntoChat.Sdk.Sandbox/Marketplace/SkillBundleContracts.cs:69,75`); answering a task's ask prompt (`software/intochat/tasks/Contracts/ITasks.cs:93`). After E4b a loopback agent that does not hold the token loses each of these. The ruling is applied as written. E4b's audit lists each mark for the owner and removes none on its own.
- **E4b is the gate for much of M2.** C-A1, C-S1a, D6a and G3 depend on it, and G6 later. It grew from M to L. If it runs late, so do they.
- **Ruling against code: the presence file on a machine with no screen.** The design manages the cluster through the presence file. At the commit read, the presence proof is registered only when the posture is `Open` (`os/IntoChat.OS/Custody/Identity/Accounts/IdentityAuthenticationHosting.cs:38-41`; `os/IntoChat.OS/Custody/Identity/Accounts/IdentityHosting.cs:77-80`), and the unit file sets no posture key and no token file key; it names the home only through `INTOCHAT_HOME` (`eng/spark/intochat-spark.service:19`). E4b closes that gap on the kernel's side with the existing key `IntoChatOS:Security:PresenceTokenFile` (`sdk/IntoChat.Sdk.Cloud/Boot/PresenceProof.cs:17`), and step F18's unit sets it.
- **Ruling against code: the scope name.** The design names the internal scope `mesh.envelope`. The code names it `mesh.envelope.relay` (`sdk/IntoChat.Sdk.Identity/Mesh/CapabilityGrantVerifier.cs:14`). E5 renames it.
- **Ruling against code: the closed routes keep dead checks.** The shard and manifest routes stay mapped behind a client certificate check that nothing can satisfy (`os/IntoChat.OS/Custody/Host/Mesh/MeshHttpEndpoints.cs:57-61`; `os/IntoChat.OS/Custody/Host/Mesh/MeshEndpointFilters.cs:35-39`). E5 leaves that check, the grant reading and `sdk/IntoChat.Sdk.Identity/Mesh/PinnedPeerCertificateTools.cs` in place as the closure until H1. If workstream H is cut, E8 removes the grant reading, the two shard scope names and the epoch check. The certificate filter and `sdk/IntoChat.Sdk.Identity/Mesh/PinnedPeerCertificateTools.cs` then stay as the closure, against the repository's delete rule, until someone removes the routes.
- **Ruling against code: obsolete marks and warnings as errors.** The kept wire types are serialised records (`sdk/IntoChat.Sdk.Cloud/Mesh/IMeshSettingsPort.cs:4-29`; `sdk/IntoChat.Sdk.Cloud/Mesh/IMesh.cs:19`). An obsolete mark on a serialised member may raise a warning in generated serialiser code, and the build treats warnings as errors. If a mark cannot be applied without a suppression, the type is kept unmarked and ADR-0009 lists it as unused.
- **Milestone notes.** The list of M3 steps in the rulings does not name E6a. DESIGN.md section 8 gives M3 as the range E2a to E9, which holds E6a, and E11 in M4 depends on it, so it is placed in M3. E10 is in M1, as DESIGN.md section 8 now has it: it is the review of A10's pull request. The status check that used to close it needs E3 and is now a line of E3.
- **mDNS and permissions.** `iroh-mdns-address-lookup` 0.6.1 with iroh 1.7.0 has not been compiled here. On macOS a denied prompt blocks all LAN traffic for the app. On Windows a firewall prompt appears.
- **Hole punching is not guaranteed.** With carrier NAT on one side and a strict router on the other, traffic stays on the relay and is as fast as the relay server's link. That suits chat and voice and is slow for large files.
- **One relay is one point of failure** for use outside the LAN. Its operator carries its upkeep.
- **Loss of the custody root key means loss of the device identity.** Every peer must be paired again. A backup never holds the device signing key, the Iroh seed or the peer directory (DESIGN.md 6.12). It does hold the brain key and the publisher key, so a restore into an empty home keeps the brain id and the publisher identity, and the machine is a new device. A restore over a home that holds data keeps the machine's own device identity and pairings.
- **A restore over data from another brain's archive.** Case (b) of E2 part 6 keeps the pairings. Each peer's record of this machine still names the brain id, the brain key pins and the publisher public key from before the restore. If the archive belongs to a different brain, an own device refuses this machine's envelopes until the two are paired again, and a peer that trusted the old publisher key does not trust the new one. No step refreshes a peer's record after a restore.
- **Blocking calls.** `IrohNodeHost` serialises every call behind one lock and the Rust side blocks on its runtime. A tunnel call written the same way would stall everything. E4 has a test for it.
- **The namespace NAT test needs root on the CI runner.** Hosted Ubuntu runners are expected to allow it; this was not verified. The self-hosted runner may not.
- **A shell tool.** The headless commands prove a person by the presence file, which any process running as the kernel's operating-system user can read. A tool that can run shell commands as that user could read it. The approval loop in workstream C guards that path; this workstream adds no second guard. The library call for an offline command has the same limit: with the kernel stopped it can only tell which operating-system user runs the command.
- **The cloud repository.** Nobody has said whether it keys anything to brain id `owner` or uses the scope name that E8 deletes. Work goes ahead on the defaults of DESIGN.md 6.13.
- **Repository rule.** Agents take work only from the active milestone. These steps need issues there before anyone starts.
- **Nothing was built or run.** Statements such as "would most likely fail at start" for the `Paired` posture are readings of code.

## Needs from other workstreams

| From | Need |
| :--- | :--- |
| A | Step A3: the open security pull requests merged before E4b starts and before E4a runs its direct-LAN walk. Steps A7 and A7a: the same home folder on every launch path; E2 lands right after them, and E2's move of an existing home runs after A7a. Step A6: nothing is needed from it, but E2 must merge before a build with A6's store is handed out. Step A16a: the first pre-release is cut after E2. Step A10: the native library in every desktop package and in the linux-arm64 kernel tarball job, with the requirements E10 lists. E10 is the review of A10's pull request and closes with it in M1; A10's "done when" waits for nothing later in this workstream. Step A11: the boot check covers that tarball. Step A12: the archive takes the brain key record and the publisher key record from E2's key store. Its never-list names the device signing key record, the Iroh seed record and the peer store, not the key store as a whole. Restore is A12's offline command, run with the kernel stopped; there is no restore screen. Into an empty home it yields a new device that pairs again. Over a home that holds data it keeps the machine's device key, Iroh seed, peer store and root key, replaces only the brain's data, and starts only after the library call from E4b has accepted the caller. A12's proof that the peer store is kept runs once E2a exists. Exporting an archive that includes vault secrets calls the check from E4b. Step A15: the document corrections E1 sends; E1 itself writes ADR-0009 and its row in `docs/adr/README.md`, and A15 leaves that row alone. A15 also keeps the Windows note that E6 writes in `docs/guides/getting-started.md`. Nothing is asked of A for inbound UDP on Windows: there is no installer rule in this iteration. |
| B | Step B1: the fixture format; E7 adds the Mesh Devices fixture itself. Step B8: the local network usage text in `ui/macos/Runner/Info.plist`. B8 does not depend on E6; E6 checks the text when discovery lands. The other macOS runner edits go through B: the 7443 strings in `ui/macos/Runner/MainFlutterWindow.swift` and `ui/macos/Runner/MenuBarController.swift` (E5), and the posture key in `ui/macos/Runner/KernelSupervisor.swift` (E12). Step B13's routes are walked by E4a like any other route. Step B7 reads the display name from E2. |
| C | Step C-S1: the Settings pane structure and the person-only mark, for three rows: the display name ask in onboarding (E2), the invite row (E7), hiding Allow-LAN (E12). The mark only keeps the screen tool away. It is put on the same controls as the check from E4b and is never the check. Step C-A3c: the screen tool refuses a control that carries the mark. Step C-A1 calls the check from E4b; its line about an outside agent on the MCP endpoint is proven against E4b. Step C-S1a: the secret prompt's handler in `software/intochat/settings/Internal/SecureVaultWindowScreen.cs` calls the check from E4b and depends on it. Workstream E reviews the change in C-A1 that marks the chat screen as an owner surface. Changes that workstream E makes in files of C's lane, each on top of C's latest wave and reviewed by C's lane: the one-line change in `software/intochat/ui/Internal/Shell/Shared/ShellPresenceGate.cs` (E4b); the cluster discovery and the cluster chat client in the assistant package (E9); the optional blob-source parameter in the assistant's downloader (E3); the settings rows named above (E2, E7, E12). C's Risks lists them. Step C-A5 takes the brain id from the resolver; there are no stored memory records to migrate. The approval prompt for shell tools. |
| D | Step D1's readiness property. D hides Mesh Devices until E7; E7 then declares it `Ready`. Step D6a relies on the existing person-only attribute; it gets the presence check once E4b has landed, and depends on E4b. |
| F | Step F15: owns every scope declaration in `software/nvidia/spark/Internal/NvidiaSparkEndpoints.cs`, registers the three compute scopes as enforced, maps a tunnel caller to its named caller and fair queue, and uses the client seam of E4, which is keyed by device id. The order is: F15's first pull request, the scope declarations; then E9; then the rest of F15. Both steps edit `sdk/IntoChat.Sdk.AI/Registry/SparkClusterStore.cs`, E9 first. Steps F7 and F10: the UDP discovery path stays F's and is hardened for machines that are not paired; F15 deletes its use for a paired cluster once E9 has replaced it. Step F15a: the gateway stops listening on every interface, and the third-party VPN's address range, until then a visible entry in the site configuration, is removed, after part (c) of E11 has been run and recorded (M4). Step F18: the unit keeps mesh on and sets the home and the key `IntoChatOS:Security:PresenceTokenFile` that E4b names, so that the kernel writes a presence file readable only by the service user. E7a's commands and every person-only command on the box run as that user. F18 also adds the launch-path test for the systemd path on E2's seam, writes the VPN range into the site file as a visible, switched-on entry, documents the headless commands of E7a in `eng/spark/README.md`, and installs from the pre-release of A16a. Step F2: records the head box's glibc version and CPU features; A10 takes its floor from that and E10 reviews against it. Step F14: the cluster card stays in Settings; F does not edit the Mesh Devices screen. Step F11a reads the device id and display name from E2. F keeps Spark-to-Spark traffic on the raw link. |
| G | Step G4a merges before E5. Step G1 deletes `software/intochat/marketplace/Runtime/Workspace/Marketplace/MeshSkillEndpoints.cs`; E5 does not touch it. Step G5 signs bundles with the publisher key from E2's key store and creates no other key. Step G7's import consent calls the check from E4b, and its trust list decides which stored publisher keys are trusted; pairing with a shared box never adds one. Steps G3 and G6 rely on the existing person-only attribute; they get the presence check once E4b has landed, and depend on E4b. Step G11 declares `knowledge.read` on the shelf routes and registers it as enforced; publishing on a shared box is a command run on the box that the check from E4b accepts, and adds no route trusted by address. |
| H | Step H1: rewires the shard and manifest routes to read the data owner from the peer record; removes the grant reading from every shard and manifest handler, the two shard grant scope names and the revocation epoch check (`sdk/IntoChat.Sdk.Identity/Mesh/CapabilityGrantVerifier.cs:169`); declares and registers `storage.backup`; and enforces the byte quota kept in the peer record. The middleware from E4 counts requests on those routes as on any other, under the high request limit of `storage.backup`. Until H1 those routes refuse every caller. If H is cut they stay closed, and E8 removes the grant reading, the two names and the epoch check instead. H's client uses the seam of E4, which is keyed by device id, and sets its own time limit. Person-only in H: choosing where backups go, and deleting a backup held on another machine; those handlers call the check from E4b. "Back up now", listing, checking and the daily switch are ordinary actions. A restore is A12's offline command and goes through E4b's library call; there is no restore screen. H's commands on the box follow the subcommand pattern of E7a. Step H5 shares the two-machine session of E11. |
| Owner | A server and a DNS name for the relay (decision 4). A person with a Mac, the cluster and a phone hotspot for the checks marked "needs a person" (decision 10). Someone who answers for the cloud repository (decision 10); the items that wait are listed under "Decisions for the owner". |

## Changes in the reconciliation pass

### First pass

Each line names the ruling (R1 to R16) or the report item behind it. "C" is the consistency report, "B" is the builder check.

- Header: milestones restated; E2 moved to M1, E4b placed in M2, E10 placed in M3; the two commits named once (R16, R12, C 1.2, C 2.7, C 7.15).
- Facts 23 to 26 added: loopback and presence mint the same caller, the in-person gates that follow from it, the presence file and posture, the four scope constants (R1, R4, B 1).
- Approach: the key file holds four keys; the peer has three kinds; the near end has no listener; the envelope route is kept for own devices only; a person-only check is part of the shape (R1, R2, R3, R5, R9).
- Scope lists: six scopes; calls between people, the shard and manifest routes, gateway scope declarations, a row migration and a remote desktop client named as out of scope (R2, R3, R4, R5, R9, B 3).
- Steps: the count by size and a table of size and milestone per step (R12, R16, C 6).
- E2: moved to M1 after A7; row migration, backup-first and the dependencies on A6's row move and on A12 removed; publisher key added to the key file and the device card; the `bundle` purpose on the device key removed; a seam for A12's archive and restore added; the device id and display name readable by packages (R5, R6, C 1.1, C 1.2, C 3.7, C 4.1, C 4.3, C 4.6, B 2, B 4).
- E2a: relationship has three kinds; the record holds the publisher public key; the directory is never in a backup; the in-person check moved to the handlers (R1, R2, R6).
- E3: bare file names expanded; the desktop default settled; the owner decision removed from "Depends on" (R12, R14, B 7).
- E3a: storage mode is an option; seeded records carry a relationship (R2; workstream H's need).
- E4: the near-end loopback listener removed; `IMeshTunnel` returns an HTTP handler and a WebSocket connection and no address; the pairing exception stated with its window and rate limit; proof lines changed to match (R4, R9, C 1.6, C 3.15).
- E4a: depends on E4b; B13's routes are in the walk; findings in the gateway file go to workstream F (R1, R9, C 1.12, C 3.3).
- E4b: new step, the person-only check (R1, C 1.7, C 4.4, B 1).
- E5: shrunk; envelope route under `mesh.envelope` for own devices only; no proof between two people; shard and manifest routes left closed; `MeshSkillEndpoints` not edited; G4a added to "Depends on"; wire types kept and marked obsolete; size M (R3, R4, R13, C 1.3, C 1.4, C 3.8, C 3.9, C 3.11, B 3, B 6).
- E6: the macOS usage text is step B8's; `ui/macos/Runner/Info.plist` removed from this step's files (R9, C 3.13).
- E7: card carries the publisher public key and a shared-box mark; three kinds of peer; the pairing window and its rate limit; mesh turns on at first pairing; person-only handlers call E4b; the screen fixture in B1's format; the cluster as a peer row; the dead share toggles deleted (R1, R2, R4, R9, R14, C 1.1, C 1.6, C 1.9, C 3.12, C 4.5).
- E7a: the person is proven by the presence file; a headless kernel always pairs as a shared box; "two shared boxes" became one kernel (R1, R2, R7, B 1, B 5).
- E8: six scopes with a column per kind of peer; `mesh.envelope` renamed and own-device only; `mesh.owner.edge` deleted; the byte limit is stored here and enforced in H1; no grant is read (R2, R4, C 1.4, C 1.5).
- E9: no edit to the gateway file; lands together with F15 and is proven on F15's first declared route; discovery by device id replaces UDP for a paired cluster; no address stored (R9, C 3.3, C 3.15).
- E10: the kernel tarball job, the glibc floor and the per-target `cargo test` and `cargo deny` added to the requirements; A11 checks the tarball; placed in M3 (R7, R16, C 2.7, C 3.6, B 5).
- E11: the envelope call is between own devices; its result also starts F15a (R3, R11, C 1.12).
- E12: the reference to a later remote client under `mesh.owner.edge` removed; no owner question (R4, R9, C 3.14).
- Review tables: resolutions updated where the pass changed them; three cuts and one missing step added; sizes restated.
- Decisions for the owner: renumbered against DESIGN.md section 10; the identity migration, the mesh default, the Allow-LAN switch and the SDK types moved to "settled"; the cloud questions moved to "waits for the cloud owner" (R5, R13, R14, B 6, B 7).
- Calls and Risks: the backup line answered; conflicts between rulings and code listed with paths; the note on E6a's milestone; the stale "Milestone order" risk removed (R6, R12, R16, C 3.7).
- Needs: every row names the step on the other side; the Mesh Devices fixture, the usage text, the cluster card, the scope declarations, discovery, F15a, G4a, G1, G5, G11, H1 and A12 corrected (R1, R3, R6, R7, R9, R11, C 1.9, C 3.3, C 3.12, C 3.13).
- Wording: bare file names replaced by repository-relative paths; "plan for about two weeks" and similar removed; "Spark" replaced by "the cluster" or "a shared box" where a kernel is meant (R7, R12).

### Second pass

Each line names the ruling (R17 to R48, and R16 as amended) and the item of the recheck report ("K") behind it.

- Header and Steps: E10 moved from M3 to M1; the count restated as 18 steps, 4 small, 9 medium, 5 large; one line says the time limits in "done when" lines are thresholds for tests (R16 as amended, R43, R12, K 4.1, K 5.7, K 6).
- Facts: fact 25 names the token file key and what the unit sets; fact 27 added, the person-only attribute and its 14 marks; facts 7 and 21 reworded as readings of code (R18, R33, R46, K 7.1, K 7.5).
- Approach, scope lists and Calls: "one key file" became the key store with one record per key; the three person-only mechanisms told apart (R18, R19, K 1.5, K 7.1).
- E2: the key store holds separate records; the restore seam covers both cases, an empty home and a home that holds data, and runs with the kernel stopped; the launch-path tests cover the paths that exist in M1 and F18 adds the systemd path; depends on A7 and A7a (R17, R19, R42, R45, K 1.1, K 1.5, K 3.23, K 4.8, K 7.2).
- E2a: a restore over data leaves the peer directory unchanged, with a proof line; A12's own proof runs once E2a exists (R17, K 4.6).
- E3: the status check on packaged builds and on the kernel tarball moved here from E10 (R43, K 4.1).
- E4: requests are counted on every tunnel request with the limit taken from the scope; the seam is keyed by device id and nothing else (R29, R30, K 3.7, K 3.8, K 7.3).
- E4b: the final person-only list with the step that owns each handler; the secret prompt is step C-S1a; the existing person-only attribute now requires the presence token, with an audit; a library call for an offline command; the presence file key named for F18; size M to L (R17, R18, R33, K 1.3, K 1.4, K 3.9, K 3.13, K 7.1, K 7.5).
- E5: names what H1 removes, and that E8 removes it if H is cut (R28, K 3.6).
- E6: the Windows note is written in `docs/guides/getting-started.md`, with no installer rule and nothing asked of workstream A; B8 does not depend on E6 (R39, R44, K 3.20, K 4.5).
- E7: person-only narrowed to showing a code, entering a code, changing scopes and revoking; the mesh switch is an ordinary action; the mark is not the check (R18, K 1.4, K 7.1).
- E7a: the commands run as the service user of F18's unit; the install notes are named as `eng/spark/README.md` (R33, R46, K 5.5, K 7.5).
- E8: `storage.backup` has a high request limit and a byte quota; H1 removes the grant reading from every shard and manifest handler, the two shard grant scope names and the epoch check, and E8 does so if H is cut (R28, R29, K 3.6, K 3.7).
- E9: the order of the two steps' edits to `sdk/IntoChat.Sdk.AI/Registry/SparkClusterStore.cs` stated (R30, K 7.3).
- E2, E3, E7, E9, E12: each edit in the assistant or settings package says that workstream E makes it on top of C's latest wave and that C's lane reviews it (R26, K 3.4).
- E10: now the review of A10's pull request, in M1; it waits for nothing later; the glibc floor comes from F2 (R16 as amended, R32, R43, K 3.12, K 4.1).
- E11: the VPN range is a visible entry in the site configuration until F15a (R21, K 1.7).
- Review tables: rows 3, 10 and 13, the Windows note, the size of E4b, the native library row and the screen tool row updated (R18, R39, R43, R45).
- Calls: six lines added for the calls this pass made; three lines corrected (R17, R18, R19, R21, R28, R33).
- Risks: the attribute ruling set against code, with paths; E4b as the gate for M2; a restore over data from another brain's archive; the limit of the offline check; the presence file risk names the key; the closed-routes risk says what E8 removes if H is cut; the milestone note for E10 corrected; "Hosted Ubuntu runners allow it" replaced by a statement that it is expected and unverified (R17, R18, R28, R33, R43, R46, K 5.6).
- Needs: rows A, B, C, D, F, G and H brought in line with the lines above, each naming the step on the other side: A7a, A12's two restore cases and its never-list, C-S1a, D6a, G3, G6, F2, F18's presence key and launch-path test, H1's removals and H's person-only handlers (R17 to R19, R21, R26, R28 to R33, R39, R42 to R45, K 3.6, K 3.9, K 3.13, K 3.20, K 3.23).
- Wording: the eight to ten weeks are called a size for planning, not a promise, once (R46, K 5.7).
