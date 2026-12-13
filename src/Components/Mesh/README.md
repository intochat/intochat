# IntoChat.Mesh

Zero-trust peer-to-peer Mesh shard backup, capability grants, opt-in compute routing, and Headscale userspace Tailscale Aspire orchestration.

Module id: `mesh`.

How to test: this module has no tests project yet.

Documentation: `docs/modules.md` at the repository root.

<!-- BEGIN GENERATED options -->
Configuration section: `IntoChatOS:Modules:mesh:Options` (environment prefix `IntoChatOS__Modules__mesh__Options__`).

Options:

| Option | Type | Default | Required |
| --- | --- | --- | --- |
| `Enabled` | `Boolean` | `False` | no |
| `MaxHostedBytesPerPeer` | `Int64` | `10737418240` | no |
| `MeshPort` | `Int32` | `7443` | no |
| `ShardStorageDirectory` | `String` | unset | no |
| `Socks5ProxyUri` | `String` | unset | no |

Secrets (names only; values are sealed per brain, never configuration):

None.

Contracts: assembly `IntoChat.Mesh.Contracts` (`IMesh`).
Hosting: runs in process.
<!-- END GENERATED -->
