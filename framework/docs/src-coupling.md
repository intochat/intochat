# `src/` Coupling & Migration Inventory

This document tracks how `src/` (and `tests/`) in `Intochat.OS.slnx` currently couple to `framework/src/*`, which framework contracts are preserved for `src/`, and what remains to decouple IntoChat.OS from legacy framework projects.

## 1. Project References from `src/`

| Framework Project | Solution Membership | `src/` Consumers |
|---|---|---|
| `DigitalBrain` | `DigitalBrain.slnx`, `Intochat.OS.slnx` | All `src/IntoChat.OS.*`, `src/Contexts/*`, `src/Components/*`, `src/Features/*`, `src/Modules/*` |
| `DigitalBrain.Runtime.Orleans` | `DigitalBrain.slnx`, `Intochat.OS.slnx` | `IntoChat.OS.Host`, `IntoChat.OS.Kernel`, `IntoChat.OS.Plugins.Media`, `IntoChat.Mesh`, `IntoChat.Roslyn`, `Components/{Aspire,CiRunners,ComputeFabric,SystemLifecycle}`, `Modules/{AI,Identity,Plugins,Workspace}` |
| `DigitalBrain.Analyzers` | `DigitalBrain.slnx`, `Intochat.OS.slnx` | Applied globally via `Directory.Build.props` (except `DigitalBrain`, `DigitalBrain.Analyzers`, and `IntoChat.OS.Modules.AI.Generators`) |
| `DigitalBrain.Testing` | `DigitalBrain.slnx`, `Intochat.OS.slnx` | `IntoChat.OS.SkillVerifier` |
| `DigitalBrain.Identity.Local` *(legacy)* | `Intochat.OS.slnx` only | `IntoChat.OS.Host`, `IntoChat.OS.Kernel`, `IntoChat.Mesh`, `Features/Shell`, `Modules/{Identity,Workspace}` |
| `DigitalBrain.Runtime.Http` *(legacy)* | `Intochat.OS.slnx` only | `IntoChat.OS.Host`, `IntoChat.OS.Kernel`, `IntoChat.OS.Sandbox`, `IntoChat.OS.SkillVerifier`, `IntoChat.OS.Plugins.Media`, `IntoChat.Mesh`, `Components/{ComputeFabric,SystemLifecycle}`, `Modules/{AI,Identity,Plugins,Workspace}` |

## 2. Preserved `DigitalBrain` & Legacy Contracts

- **Core `DigitalBrain` types preserved for `src/`**: `BrainId`, `NeuronId`, `Signal`, `SignalEnvelope`, `BrainEvent<TSignal>`, `IBrain` (with `GetSynapsesAsync` replacing 0-caller `GetSynapses()`), `INeuron`, `Synapse`.
- **`DigitalBrain.Identity.Local`**: Kept in `Intochat.OS.slnx` with all `src/`-referenced custody (`MasterKeyCustody`, `MachineKeyFile`), vault (`LocalVaultPort`, `LocalSecretSealer`, `MasterKeyWrapper`, `SecretCipher`, `VaultNeuron`, `VaultPolicy`, `CachingSecretValueSource`), directory (`DirectoryNeuron`, `DirectoryState`, `IDirectory`, `LocalDirectoryModule`), and machine (`MachineId`) types intact. Dead 0-caller hosting/session types (`LocalIdentityHosting`, `LocalConnections`, `LocalDirectoryPort`, `ISessionStore`, `SessionsNeuron`, `LocalOwner`, `MachineKeyFile.CopyNew`) were removed.
- **`DigitalBrain.Runtime.Http`**: Kept in `Intochat.OS.slnx` with `BrainRoutes`, `BrainRouteGroups`, `ModuleHttpSurface`, `JournalTailEndpoints`, `SessionPrincipal`, `WebhookGate`, OAuth connections, and `NeuronSurface` / `NeuronSurfaceResolver` (including the `IScreen` fallback tested by `IntoChat.OS.Tests.Unit/Host/NeuronSurfaceFacts.cs`). Dead 0-caller `IRuntimeInvocationDispatcher`, `NeuronsService`, and `NeuronSurface.Call(string brainId, ...)` were removed.

## 3. Namespace-Squatting in `src/`

Several `src/` projects declare types inside `DigitalBrain.*` namespaces rather than `IntoChat.*`:

- `DigitalBrain.Runtime.Http.Mesh` (`src/IntoChat.OS.Host/Mesh/*`: `MeshEndpointFilters`, `MeshHttpEndpoints`, `MeshKestrelExtensions`, `MeshPeerClient`)
- `DigitalBrain.Runtime.Http.Storage` (`src/Modules/Workspace/Files/Http/*`: `ContentUploadLog`, `StorageContentEndpoints`, `StorageContentGateway`, `StorageDownload`, `UploadPlanBook`, `UploadTicket`)
- `DigitalBrain.Graph` (`src/IntoChat.OS.Contracts/Graph/*`, `src/Features/Shell/Marketplace/TrustGraphRanking.cs`, `src/Modules/Workspace/Contracts/Catalog/Marketplace/MarketplaceListing.cs`)
- `DigitalBrain.Capabilities.Mesh` (`src/IntoChat.OS.Contracts/Mesh/*`)
- `DigitalBrain.Capabilities.Tools` (`src/Modules/Plugins/Contracts/Mcp/ITool.cs`)
- `DigitalBrain.Invocation` (`src/IntoChat.OS.Contracts/Relay/*`)
- `DigitalBrain.Runtime.Orleans.Azure` (`src/IntoChat.OS.Kernel/Composition/Cloud/*`)
- `DigitalBrain.Testing.Bdd` (`src/IntoChat.OS.SkillVerifier/Bdd/*`)
- `DigitalBrain.Deployment.Pulumi` (`src/IntoChat.OS.AppHost/Deployment/Pulumi/*`)

## 4. Legacy Pre-Rewrite `src/` Migration Checklist

To decouple `Intochat.OS.slnx` completely from `DigitalBrain.Identity.Local`, `DigitalBrain.Runtime.Http`, and legacy `IntoChat.OS.Contracts` shims:

1. **Move HTTP edge & identity ownership into `src/`**: Relocate active types from `DigitalBrain.Runtime.Http` (into `IntoChat.OS.Host` / `IntoChat.OS.Kernel`) and `DigitalBrain.Identity.Local` (into `Modules/Identity` / `IntoChat.OS.Kernel`), then remove both projects from `framework/src/`.
2. **Eliminate `DigitalBrain.*` namespace squatting in `src/`**: Move `DigitalBrain.Runtime.Http.Mesh`, `DigitalBrain.Runtime.Http.Storage`, `DigitalBrain.Capabilities.*`, `DigitalBrain.Graph`, `DigitalBrain.Invocation`, `DigitalBrain.Runtime.Orleans.Azure`, `DigitalBrain.Testing.Bdd`, and `DigitalBrain.Deployment.Pulumi` into `IntoChat.*` namespaces.
3. **Adopt 4-pillar `DigitalBrain` directly**: Replace legacy `IntoChat.OS.Contracts` neuron/screen/module/relay shims with direct `{IBrain, INeuron, ISynapse, Signal}` and `DigitalBrain.Runtime.Orleans` abstractions as each module is modernized.
4. **Update `IntoChat.OS.SkillVerifier`**: Migrate `Bdd/*` off `DigitalBrain.Testing.Bdd` / legacy `TestOS` patterns onto `TestBrainHost` or an IntoChat-owned harness.
