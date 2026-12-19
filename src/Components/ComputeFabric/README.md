# IntoChat.ComputeFabric

Unified Sovereign ComputeFabric component: 4-tier LocalPriorityScheduler, ThermalBatteryGate, offline intochat-gpu-ns JailedLocalGpuBackend, NvidiaPairClusterBackend, SovereignMeshPeerBackend, and CloudRelayBackend.

Module id: `compute-fabric`.

How to test: this module has no tests project yet.

Documentation: `docs/modules.md` at the repository root.

<!-- BEGIN GENERATED options -->
Configuration section: `IntoChatOS:Modules:compute-fabric:Options` (environment prefix `IntoChatOS__Modules__compute-fabric__Options__`).

Options:

| Option | Type | Default | Required |
| --- | --- | --- | --- |
| `GpuNamespaceName` | `String` | `intochat-gpu-ns` | no |
| `JailHostIp` | `String` | `10.254.0.2` | no |
| `NvidiaPairJailPort` | `Int32` | `11434` | no |
| `OllamaJailPort` | `Int32` | `11435` | no |
| `VerifiedModelsDirectory` | `String` | `/var/lib/intochat/models` | no |

Secrets (names only; values are sealed per brain, never configuration):

None.

Contracts: assembly `IntoChat.ComputeFabric.Contracts` (`IComputeNode`).
Hosting: runs in process.
<!-- END GENERATED -->
