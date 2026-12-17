# Latest As-Built Technical Implementation (IntoChat OS v1.0)

**Last Updated:** 2026-12-17  
**Branch / Verified Commit:** `sovereign` @ `b2f0979b5`

This document is the in-repository technical reference for the latest verified implementation of **IntoChat OS v1.0**, covering:
1. **Closed-Loop `@Ino` Cognitive, Day-0 Free Web Search (`SearXNG` / `FreeWebSearch`) & 3-Tier Software-Engineering Pipeline**
2. **Baked-In `hanzhad` Companion Stack (`pin-vault` v2.1.0, `agent-devcontainers-orchestrator` v1.2.0, `self-hosted-ci-runners` v1.1.0) & Single Shared Moby Engine (`IOciEngineSupervisor`)**
3. **macOS `.app` Installer, Velopack + Bare-Metal A/B Updates, Built-In Mesh & Dual-Mode `IntoChat Cloud` VFS, Native Neuron Spaces, 16 Frameless ArtCraft Windows, and Media Gallery**

---

## 1. Closed-Loop `@Ino` Triage, Auto-Mounted Skills & Zero-Config Web Search

### 1.1 Day-0 Free Web Search (`SearchProvider.Free`)
- **Default Configuration:** `WebModuleOptions.Provider` ([src/IntoChat.OS.Core/Contexts/Plugins/Web/WebModuleOptions.cs](file:///E:/intochat/intochat/src/IntoChat.OS.Core/Contexts/Plugins/Web/WebModuleOptions.cs)) defaults to `SearchProvider.Free`. Local and Sovereign profiles in [AIDeployment.cs](file:///E:/intochat/intochat/src/IntoChat.OS.AppHost/Hosting/Composition/AIDeployment.cs) configure `SearchProvider.Free` with `SearxngUrl = http://localhost:8080`.
- **Execution Waterfall ([FreeWebSearch.cs](file:///E:/intochat/intochat/src/IntoChat.OS.Core/Contexts/Plugins/Web/Search/FreeWebSearch.cs)):**
  1. **Local/Configured `SearXNG` JSON API:** Queries `/search?q=...&format=json&safesearch=1` (4s timeout) whenever `SearxngUrl` is reachable.
  2. **Zero-Docker DuckDuckGo HTML Lite Fallback:** Queries `https://html.duckduckgo.com/html/?q=...`, unwraps `uddg=` redirect targets, decodes HTML entities, and filters ad links.
  3. **Zero-Docker Wikipedia Search JSON Fallback:** Queries Wikipedia `action=query&list=search` via AOT-safe `WebJson.Default.WikipediaSearchResponse`.
  4. **Untrusted Fencing:** All outputs pass through `SearchResults.Normalize` (`UntrustedText.Clean`, HTTP/HTTPS validation, 500-char clipping).

### 1.2 Auto-Mounted First-Party C# Skills & 3-Tier `@Ino` Delegation
- **Zero-Click Skill Mounting on Brain Birth:**
  - `ShippedInoBehaviorSeeder` ([src/IntoChat.OS.Core/Features/Shell/ShippedShellAppsModule.cs](file:///E:/intochat/intochat/src/IntoChat.OS.Core/Features/Shell/ShippedShellAppsModule.cs)) idempotently mounts all 14 core C# reactive scripts across `ino/ino-router`, `ino/ino-infra`, `intochat/software-engineering` (`swe/intake`, `swe/architect`, `swe/scrum-master`, `swe/developer`, `swe/qa-release`), `intochat/creative-studio` (`director`, `brand-designer`, `motion-director`, `deck-producer`), `intochat/codebase-guardian`, and `intochat/senior-csharp-ddd-architect`.
  - Triggered automatically for non-Circle, non-Guest Brains in `FeatureReconciler`, `ChatWorkspaceNeuron`, and `InoWorkbenchNeuron.DelegateMission` (entering `EdgeAuthority.EnterKernel(Id.Brain)` when invoked from an owner-authenticated `Actor.Agent` / MCP turn).
- **Specialist Routing & Delegation:**
  - [ino-router.cs](file:///E:/intochat/intochat/src/IntoChat.OS.Core/Features/Experiences/Ino/ino-router.cs) passes `["architect", "software-engineering", "creative-director", "creative-studio"]` to `ISystemOne.RouteConversationAsync` and `IDecisionGate.EvaluateAsync`.
  - [IInoWorkbench.cs](file:///E:/intochat/intochat/src/Modules/Workspace/Contracts/DevBox/IInoWorkbench.cs) exposes `[CoreTool] DelegateMission` (`ino_workbench_delegate_mission`), paired with explicit 3-tier triage instructions in [ChatAssistantDefinition.cs](file:///E:/intochat/intochat/src/IntoChat.OS.Core/Contexts/Workspace/Chat/ChatAssistantDefinition.cs):
    - **Tier 0 (Research & Inspection):** `web_search` → `web_read`, `roslyn_codegraph_*`, `ai_brain_memory_*`.
    - **Tier 1 (`<= 2` files):** Direct isolated `ino/<goal>` worktree/slot coding in `IInoWorkbench`.
    - **Tier 2 (`>= 3` files / Architecture / Creative Campaign):** `ino_workbench_delegate_mission` → publishes `ExperienceRequestRouted` into the durable `IWork`-tracked `@architect` → `@scrum-master` → `@developer` → `@qa` pipeline (or `@creative-director`).

---

## 2. Baked-In `hanzhad` Stack & Self-Dogfooded CI

| Component | Source / Image | IntoChat OS Integration Files |
| :--- | :--- | :--- |
| **Rust `pin-vault` v2.1.0** (`pin-vault4`, Schema v2) | GitHub Releases (`SHA256SUMS.txt` pinned) | [CompanionToolchainBootstrap.cs](file:///E:/intochat/intochat/src/IntoChat.OS.Core/Contexts/Release/Distribution/CompanionToolchainBootstrap.cs), [PinVaultBinaryResolver.cs](file:///E:/intochat/intochat/src/IntoChat.OS.Core/Contexts/Identity/Custody/PinVault/PinVaultBinaryResolver.cs), [PinVaultStatusReader.cs](file:///E:/intochat/intochat/src/IntoChat.OS.Core/Contexts/Identity/Custody/PinVault/PinVaultStatusReader.cs), [PinVaultProvisioner.cs](file:///E:/intochat/intochat/src/IntoChat.OS.Core/Contexts/Identity/Custody/PinVault/PinVaultProvisioner.cs), Keychain/DPAPI/`--custody-wrap` adapters |
| **`agent-devcontainers-orchestrator` v1.2.0** | `ghcr.io/hanzhad/agent-devcontainers-orchestrator` | [DevContainerOrchestratorHosting.cs](file:///E:/intochat/intochat/src/IntoChat.OS.AppHost/Hosting/Modules/DevContainers/DevContainerOrchestratorHosting.cs), [DevBoxBackendRouter.cs](file:///E:/intochat/intochat/src/IntoChat.OS.Core/Contexts/Workspace/DevBox/DevBoxBackendRouter.cs) & [InoWorkbenchNeuron.cs](file:///E:/intochat/intochat/src/IntoChat.OS.Core/Contexts/Workspace/DevBox/InoWorkbenchNeuron.cs) (auto-selects `OrchestratedSlot` whenever connected) |
| **`self-hosted-ci-runners` v1.1.0** | `ghcr.io/hanzhad/self-hosted-ci-runners/{orchestrator,egress,runner}` | [CiRunnerHosting.cs](file:///E:/intochat/intochat/src/Components/CiRunners/Hosting/CiRunnerHosting.cs), [CiRunnerNeuron.cs](file:///E:/intochat/intochat/src/IntoChat.OS.Core/Components/CiRunners/Neurons/CiRunnerNeuron.cs), [CiRunnerControlClient.cs](file:///E:/intochat/intochat/src/IntoChat.OS.Core/Components/CiRunners/Domain/CiRunnerControlClient.cs), [eng/ci-runners/config.yaml](file:///E:/intochat/intochat/eng/ci-runners/config.yaml), [eng/ci-runners/docker-compose.intochat.yml](file:///E:/intochat/intochat/eng/ci-runners/docker-compose.intochat.yml), `.github/workflows/{ci,_ci-dotnet,_ci-flutter,_ci-sovereign-os}.yaml` |
| **Single Shared OCI Engine** | On-demand Moby `dockerd` (`0` containers at cold boot) | [IOciEngineSupervisor.cs](file:///E:/intochat/intochat/src/IntoChat.OS.Core/Contexts/Infrastructure/Platform/OciEngine/IOciEngineSupervisor.cs) (`MacOsLimaEngineSupervisor` `mounts: []`, `WindowsWsl2EngineSupervisor`, `SovereignKvmMobyEngineSupervisor`) |

---

## 3. Core OS Product Pillars

- **macOS `.app` Installer & Unified Updates:** [OsBundleStage.cs](file:///E:/intochat/intochat/src/IntoChat.OS.Core/Contexts/Release/Distribution/OsBundleStage.cs), [ClientDistributionPackager.cs](file:///E:/intochat/intochat/src/IntoChat.OS.Core/Contexts/Release/Distribution/ClientDistributionPackager.cs), `ui/macos/Runner/{KernelSupervisor,MenuBarController}.swift`, `MacOsKeychainMasterKeyCustody`, `VelopackDesktopUpdateApplier`, `BareMetalAbSlotUpdateApplier`, and `:7443` LAN/Mesh peer delta cache (`SystemUpdateCacheEndpoints`).
- **Built-In Mesh & Dual-Mode `IntoChat Cloud` VFS:** Userspace WireGuard + STUN + `:7443 /mesh/v1/edge/{**path}` owner tunnel (`MeshOwnerEdgeEndpoints.cs`) and `IntoChatCloudVfsNeuron` (`IIntoChatCloud`, `IStorage`, `IStorageUpload`) supporting Private Sovereign Mesh (`LocalConfined` + `MeshPeerCas`) and Cloud/BYOC (`CloudMeshShard`, `AzureFileShare`, `S3Compatible`) with `~/IntoChat Cloud` folder projection.
- **Native Neuron Spaces (`ISpace`):** `SpaceNeuron` + `SpaceAggregate` + `ConversationCasPageStore` Merkle pages + `IPosts` feeds + LiveKit voice/screen + Knot-GI reaction learning + `.intochatskill` thread crystallization (`src/IntoChat.OS.Core/Contexts/Workspace/Spaces/*`) + Flutter workspace UI (`ui/lib/workspace/*`).
- **16 Frameless ArtCraft Windows, 3D & Media Gallery:** `ArtCraftHubScreen` (`app.artcraft`), 16 standalone `ArtCraftStudioScreen` windows, `ScultaMcp3dBackend` + `BlenderCompartmentBackend`, and consumer `MediaGalleryApp` (`app.media`, `ui/lib/workspace/media/*`).

---

## 4. Key Commands

```powershell
# Bootstrap & verify SHA-256-pinned companion binaries (pin-vault, ci-runners, devcontainers)
dotnet run -c Release intochat.cs -- ensure-companions --install-user-bin

# Start IntoChat OS locally
dotnet run intochat.cs local

# Start self-hosted CI runners for IntoChat & unlock GitHub PAT in RAM via pin-vault
docker compose -f eng/ci-runners/docker-compose.intochat.yml up -d
pin-vault unlock --gui ci-intochat
```
