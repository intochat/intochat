# IntoChat.Mesh

Zero-trust peer-to-peer Sovereign Mesh shard backup, capability grants, DynamicMeshTrustStore, and native :7443 TLS 1.3 mTLS WireGuard transport.

Module id: `mesh`.

How to test: this module has no tests project yet.

Documentation: `docs/modules.md` at the repository root.

<!-- BEGIN GENERATED options -->
Configuration section: `IntoChatOS:Modules:mesh:Options` (environment prefix `IntoChatOS__Modules__mesh__Options__`).

Options:

| Option | Type | Default | Required |
| --- | --- | --- | --- |
| `BindAddress` | `String` | unset | no |
| `Enabled` | `Boolean` | `False` | no |
| `EnableLanDiscovery` | `Boolean` | `True` | no |
| `LanDiscoveryPort` | `Int32` | `41973` | no |
| `MaxHostedBytesPerPeer` | `Int64` | `10737418240` | no |
| `MaxShardBytes` | `Int64` | `67108864` | no |
| `MeshPort` | `Int32` | `7443` | no |
| `ShardStorageDirectory` | `String` | unset | no |
| `Socks5ProxyUri` | `String` | unset | no |
| `StunServerUri` | `String` | `stun:stun.cloudflare.com:3478` | no |
| `Tls13Only` | `Boolean` | `True` | no |

Secrets (names only; values are sealed per brain, never configuration):

None.

Contracts: assembly `IntoChat.Mesh.Contracts` (`IMesh`).
Hosting: runs in process.
<!-- END GENERATED -->
