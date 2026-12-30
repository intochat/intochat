# Batch 5 — Cloud Compute Quota, Billing, Team Invites & Connectors

> **PRs Migrated:** `#1096` (Tier 1), `#1090` + `#1095` (Tier 2), optional split `#1091` (Tier 3) *(4 PRs; companion `intochat/cloud` `#131`, `#132`, `#133`)*
> **Target Branch:** `feat/pgrust-default-and-dynamic-ports`
> **Commit Message:** `feat(cloud,ai,settings,ui): propagate compute quota signals, billing & team invite ports with offline fallback`

---

## 1. Tiered Scope & Cloud Parity Contract

### Tier 1 — Always Migrate: `#1096` (Compute Quota Signals & Recovery CTAs)
- **Already backed by `E:\intochat\cloud` `master`:** `InferenceProxyEndpoints.cs` emits `X-IntoChat-Quota-Warning: soft-80 | hard-100`, `ComputeProxyOptions.cs` returns HTTP 402 `ComputeErrorResponse("quota_exceeded", "byo_key", utilizationRatio)`, and `CloudTalkGatewayEndpoints.cs` / `CloudSkyDiveSessionEndpoints.cs` send WebSocket `quota_exceeded`.
- Add AOT-safe `sdk/IntoChat.Sdk.AI/Compute/ComputeQuotaContracts.cs`, `QuotaCapturingDelegatingHandler.cs` in `software/intochat/assistant/Internal/Providers/`, and propagate quota signals + plain-language recovery CTAs (**Upgrade plan**, **Add BYO key**, **Raise cap**, **Switch to local**) to `ChatScreen`, `CallsScreen`, `UsageApp`, `AiProvidersScreen`, `talk_socket.dart`, and `call_media_controller.dart`.
- Audit zero `.ConfigureAwait(false)` inside Orleans grains (`DB0050`) and zero raw `HTTP 402` / exception leakage.

### Tier 2 — Migrate With Graceful Offline / 404 Fallback: `#1090` (Stripe Billing) & `#1095` (Team Invites)
- `#1090` (`CloudBillingWire.cs`): `GET /billing/v1/usage` already exists on `E:\intochat\cloud` `master`; `POST /billing/v1/checkout` and `POST /billing/v1/portal` live in companion `cloud#131`.
- `#1095` (`ICloudInvitePort.cs`): `POST /organisation/invites`, `GET /organisation/invites`, and `DELETE /organisation/invites/{inviteId}` live in companion `cloud#132`.
- **Mandatory Resilience Rule:** Both `HttpCloudBillingClient` and `CloudInviteHttpClient` MUST use source-generated `JsonSerializerContext` (zero `IL2xxx`/`IL3xxx` AOT warnings) and degrade gracefully on offline, unlinked, or HTTP 404/501 responses so local-only desktop users and current `intochat/cloud` deployments never see broken controls or crashes.
- Reconcile `UsageApp.cs` and `AiProvidersScreen.cs` cleanly between `#1096` and `#1090`. Drop `#1090`'s stray `_ci-dotnet.yaml` hunk.

### Tier 3 — Split / Defer Decision: `#1091` (Google Calendar OAuth + `.ics`/`.sqlite` Memory Importer)
- `#1091` jams two unrelated features (+2,431 LOC across 24 files) into one PR:
  - **5C-1:** `software/google/calendar/` (`Google.Software.Calendar` read-only OAuth connector with fail-closed SNI allowlist `www.googleapis.com`, `oauth2.googleapis.com`).
  - **5C-2:** `software/intochat/memory/Internal/MeetingArchiveImporter.cs` (+697 LOC) + `MemoryAttachmentValidator.cs` + UI wiring in `BrainMemoryScreen`, `ChatScreen`, `ConnectionsScreen`, and `Ino`.
- **Default `/goal` Rule:** Defer `#1091` out of the `v0.47.0` release train (leave a clean follow-up note in the final report) unless explicitly requested, keeping `v0.47.0` focused, cohesive, and low-risk.

---

## 2. File Delta (Tiers 1 & 2)

- **Add:**
  - `sdk/IntoChat.Sdk.AI/Compute/ComputeQuotaContracts.cs`
  - `software/intochat/assistant/Internal/Providers/QuotaCapturingDelegatingHandler.cs`
  - `sdk/IntoChat.Sdk.Cloud/Compute/CloudBillingWire.cs`
  - `sdk/IntoChat.Sdk.Cloud/Organisations/ICloudInvitePort.cs`
  - `tests/IntoChat.Tests.Unit/ComputeQuotaPropagationFacts.cs`
  - `tests/IntoChat.Tests.Unit/Cloud/CloudBillingClientFacts.cs`
  - `software/intochat/settings/Specs/AiBillingSettingsFacts.cs`
  - `software/intochat/settings/Specs/TeamInviteFacts.cs`
  - `software/intochat/ui/Specs/UsageCloudBillingFacts.cs`
  - `ui/test/runtime/talk_socket_quota_test.dart`
- **Change:**
  - `sdk/IntoChat.Sdk.AI/Agents/AiAgentContracts.cs`, `sdk/IntoChat.Sdk.Cloud/Compute/CloudRtcWire.cs`
  - `software/intochat/assistant/{AssistantSoftware.cs,Internal/TurnPipeline.cs}`
  - `software/intochat/calls/Internal/CallsScreen.cs`, `software/intochat/chat/{Contracts/ChatTypes.cs,Internal/ChatScreen.cs,Internal/Conversation.cs}`
  - `software/intochat/settings/{Software.cs,Internal/SettingsScreen.cs,Internal/Panes/AiProvidersScreen.cs,Internal/Panes/SettingsWorkspaceAndSystemPanes.cs}`
  - `software/intochat/ui/{Contracts/ICompute.cs,UiHostPackage.cs,Runtime/Shell/Usage/UsageApp.cs}`
  - `ui/lib/runtime/media/{call_media_controller.dart,talk_socket.dart}`

---

## 3. Verification Gate (Mandatory Before Commit)

```powershell
dotnet build IntoChat.slnx -c Release -p:UseSharedCompilation=false
dotnet test --project tests/IntoChat.Architecture.Tests.Unit/IntoChat.Architecture.Tests.Unit.csproj -c Release --no-build
dotnet test --project tests/IntoChat.Tests.Unit/IntoChat.Tests.Unit.csproj -c Release --no-build -- --filter-class "*ComputeQuotaPropagation*" --filter-class "*CloudBillingClient*"
dotnet test --project software/intochat/settings/IntoChat.Software.Settings.csproj -c Release --no-build -- --filter-class "*AiBillingSettings*" --filter-class "*TeamInvite*"
dotnet test --project software/intochat/ui/IntoChat.Software.UI.csproj -c Release --no-build -- --filter-class "*UsageCloudBilling*"
dotnet publish os/IntoChat.Kernel/IntoChat.Kernel.csproj -c Release -r win-x64 -p:IntoChatOSAot=true -p:DebugType=none -p:UseSharedCompilation=false
dotnet build E:\intochat\cloud\IntoChat.Cloud.slnx -c Release
dotnet test --project E:\intochat\cloud\tests\IntoChat.Cloud.Tests.Unit\IntoChat.Cloud.Tests.Unit.csproj -c Release --no-build
cd ui; flutter analyze; flutter test test/runtime/talk_socket_quota_test.dart
```
