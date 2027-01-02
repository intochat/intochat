# Mesh package (`intochat/mesh`)

Devices screen, records of paired peers, and the transport for traffic between paired machines.

The transport is Iroh QUIC through the native library `native/intochat_net`; the decision is [ADR-0009](../../../../../docs/adr/0009-iroh-native-mesh-transport.md). The kernel does not start an Iroh node for peer traffic yet. Today only the package's specs and the peer model source (`IrohBlobPeerModelSource`) start nodes.

The options `BindAddress`, `MeshPort` and `Tls13Only` belong to an older certificate-based path. Nothing in the kernel listens for that path, and it will be removed.

How to test: `dotnet test -c Release --project software/intochat/mesh/IntoChat.Software.Mesh.csproj`. The specs need the native library, built with `cargo build --release --manifest-path native/intochat_net/Cargo.toml`.

## Configuration

Section: `IntoChatOS:Software:intochat:mesh` (environment prefix `IntoChatOS__Software__intochat__mesh__`).

| Option | Type | Default | Used today |
| --- | --- | --- | --- |
| `BindAddress` | `String` | unset | no |
| `Enabled` | `Boolean` | `False` | `false` keeps the kernel from loading the package; unset or `true` loads it |
| `IrohRelayUrl` | `String` | unset | no |
| `MaxHostedBytesPerPeer` | `Int64` | `10737418240` | no |
| `MaxRetainedDeltas` | `Int32` | `512` | number of changes kept for replication, at least 16 |
| `MaxShardBytes` | `Int64` | `67108864` | no |
| `MeshPort` | `Int32` | `7443` | port written into an invite; nothing listens on it |
| `PreferIrohQuic` | `Boolean` | `True` | no |
| `ShardStorageDirectory` | `String` | unset | no |
| `Socks5ProxyUri` | `String` | unset | proxy for outgoing HTTPS calls to a peer |
| `Tls13Only` | `Boolean` | `True` | TLS version for outgoing HTTPS calls to a peer |

Secrets: none.

Contracts: `IMesh` in `sdk/IntoChat.Sdk.Cloud/Mesh`, `IMeshSync` and `IMeshDevicesScreen` in `software/intochat/mesh/Contracts`.
Hosting: runs in the kernel process.
