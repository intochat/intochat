# IntoChat.SystemLifecycle

Sovereign OS lifecycle component: Ed25519 + dm-verity A/B SystemUpdateNeuron, P2P :7443 update cache, Bare-Metal NVMe OsInstallerApp, Split-Knowledge Recovery Kit, and Silicon Self-Test.

Module id: `system-lifecycle`.

How to test: this module has no tests project yet.

Documentation: `docs/modules.md` at the repository root.

<!-- BEGIN GENERATED options -->
Configuration section: `IntoChatOS:Modules:system-lifecycle:Options` (environment prefix `IntoChatOS__Modules__system-lifecycle__Options__`).

Options:

| Option | Type | Default | Required |
| --- | --- | --- | --- |
| `EspMountPath` | `String` | `/boot` | no |
| `ReleaseManifestUrl` | `String` | `https://releases.intochat.com/sovereign-os/stable/manifest.json` | no |

Secrets (names only; values are sealed per brain, never configuration):

None.

Contracts: assembly `IntoChat.SystemLifecycle` (`IBareMetalBlockTarget`, `IPartitionLayoutProbe`, `ISiliconProbeSource`, `ISystemUpdatePayloadSource`, `ISystemUpdate`).
Hosting: runs in process.
<!-- END GENERATED -->
