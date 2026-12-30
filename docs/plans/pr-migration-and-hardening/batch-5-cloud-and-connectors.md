# Batch 5 — Cloud Compute Quota, Billing, Team Invites, Google Calendar & Memory Importer

> **Execution Mode:** `EXECUTE` *(when run by `/goal`; already grilled and approved)*
> **PRs Migrated Manually (Never Merge Directly):** `#1096`, `#1090`, `#1095`, `#1091` *(all 4 PRs included; drop `#1090`'s stray `.github/workflows/_ci-dotnet.yaml` hunk)*
> **Target Branch:** `feat/pgrust-default-and-dynamic-ports`
> **Commit Message:** `feat(cloud,ai,settings,calendar,memory): compute quota propagation, Stripe billing & team invites with offline fallback, Google Calendar OAuth & meeting archive importer`
> **Approved Decisions:**
> 1. **Include `#1091` (YES):** Migrate ALL of `#1091` (`software/google/calendar/` read-only OAuth connector + `.ics`/`.sqlite` Meeting Archive Importer + `MemoryAttachmentValidator` + UI/script wiring), hardened with `< 350 LOC` split files and `SqliteOpenMode.ReadOnly` / `Pooling = false`.
> 2. **MEAI `QuotaCapturingChatClient` + `IHttpClientFactory` (YES):** Replace `#1096`'s `brainId: null` tracker with MEAI `DelegatingChatClient` + `AsyncLocal<QuotaCaptureSlot?>` + `AdditionalProperties`, and replace `#1090`'s unsynchronized lazy `new HttpClient()` with `IHttpClientFactory`.
> **Out of Scope:** Frozen `framework/src/DigitalBrain`, editing `E:\intochat\cloud` source (`E:\intochat\cloud` must compile and pass unit tests untouched), `#1090`'s `.github/workflows/_ci-dotnet.yaml` hunk.

---

## 1. Framework, MEAI, Orleans 10, .NET `HttpClient` & Cloud Parity Grill Findings

### Part A — `#1096` (Compute Quota Propagation & Recovery CTAs — Backed by `E:\intochat\cloud` `master`)
- Verified live on `E:\intochat\cloud` `master`: `InferenceProxyEndpoints.cs:155` emits `X-IntoChat-Quota-Warning: soft-80 | hard-100`, `ComputeProxyOptions.cs:160` returns HTTP `402` `ComputeErrorResponse("quota_exceeded", "byo_key", utilizationRatio)`, and `CloudTalkGatewayEndpoints.cs:114` / `CloudSkyDiveSessionEndpoints.cs:112` send WebSocket `{"type":"error","message":"quota_exceeded","fallback":"byo_key"}` + `PolicyViolation`.
- Add AOT-safe `sdk/IntoChat.Sdk.AI/Compute/ComputeQuotaContracts.cs` (`ComputeQuotaNotice` with `[GenerateSerializer, Immutable]`, `ComputeQuotaParser`, `ComputeQuotaExceededException`, `IComputeQuotaTracker`), extend `AgentTurnEventKind.QuotaUpdated = 6` and `AgentTurnStreamEvent` (`[Id(9)] ComputeQuotaNotice? Quota = null`) in `AiAgentContracts.cs`, and extend `CloudRtcWire.cs`.
- **Approved Decision #2 — MEAI `QuotaCapturingChatClient : DelegatingChatClient`:**
  - Wire `QuotaCapturingChatClient : DelegatingChatClient` inside `SmartRoutingChatClientFactory.BuildGuardedChatClient` (`ProviderHttpClients.cs`) owning an `AsyncLocal<QuotaCaptureSlot?>` carrying `(BrainId Brain, Action<ComputeQuotaNotice> OnNotice)` and attaching captured notices to `ChatResponse.AdditionalProperties[ComputeQuotaNotice.PropertyKey]` and `ChatResponseUpdate.AdditionalProperties[ComputeQuotaNotice.PropertyKey]`.
  - `QuotaCapturingDelegatingHandler` reads the active `AsyncLocal` slot (strict per-brain isolation — never `brainId: null`) and attaches to `IntoChatInferenceHttpClient` and `CloudProHttpClient` in `AssistantSoftware.cs` (preserving `resilience: HttpResilienceProfile.None`; `PollyResilienceChatClient` does not retry HTTP 402).
- Propagate quota notices & plain-language CTAs (**Upgrade plan**, **Add BYO key**, **Raise cap**, **Switch to local**) across `TurnPipeline.cs`, `Conversation.cs`, `ChatTypes.cs` (`[Id(11)] ComputeQuotaNotice? ActiveQuota`), `ChatScreen.cs` (`[Id(5)] ActiveQuota`, `[Id(6)] DismissedSoftWarningPeriodKey`, integrated with Stage 3's `_errorByThread` — never reviving deleted `_errorMessage`), `CallsScreen.cs`, `UsageApp.cs`, `ICompute.cs`, `AiProvidersScreen.cs`, `talk_socket.dart`, and `call_media_controller.dart`.
- In `talk_socket.dart` & `call_media_controller.dart`: parse structured WebSocket `quota_exceeded` frames FIRST before falling back to Stage 4's `FriendlyErrorFormatter` for generic errors.

### Part B — `#1090` (Stripe Billing) & `#1095` (Team Invites) — Graceful Offline / 404 Fallback + `IHttpClientFactory`
- Audited `E:\intochat\cloud` `master`: `GET /billing/v1/usage` (`EntitlementEndpoints.cs:16`) is live on `master`; `POST /billing/v1/checkout`, `POST /billing/v1/portal`, and `GET/POST/DELETE /organisation/invites` live in companion `cloud#131`/`cloud#132`.
- **Approved Decision #2 — `IHttpClientFactory`:** In `sdk/IntoChat.Sdk.Cloud/Compute/CloudBillingWire.cs`, replace `HttpCloudBillingClient`'s unsynchronized lazy `_ownedHttpClient ??= new HttpClient()` with `IHttpClientFactory` (named `"intochat.cloud.billing"`, `Timeout = TimeSpan.FromSeconds(10)`), keeping optional `HttpClient? httpClient` for unit tests. Use source-generated `CloudBillingJsonContext` (`[JsonSerializable]`, zero `IL2xxx`/`IL3xxx`). Register via `services.AddHttpClient("intochat.cloud.billing", ...)` + `services.TryAddSingleton<ICloudBillingClient, HttpCloudBillingClient>()` in `software/intochat/settings/Software.cs` and `software/intochat/ui/UiHostPackage.cs`.
- **Mandatory 404 Fix in `#1095` (`sdk/IntoChat.Sdk.Cloud/Organisations/ICloudInvitePort.cs`):** Only emit `"INVITE_NOT_FOUND"` when the JSON response explicitly supplies `{"code":"INVITE_NOT_FOUND"}`; map bare HTTP `404` or `501` (no JSON error code, as returned by current `cloud` `master`) to `"ENDPOINT_UNAVAILABLE"`. In `SettingsScreen.TryFetchPendingInvitesAsync` / `On(SendTeamInviteSignal)`, treat `"ENDPOINT_UNAVAILABLE"` as `CloudInvitesAvailable = false` and fall back cleanly to 24h local friend invite codes (`MintLocalFriendCodeFallbackAsync`). Register `ICloudInvitePort` via `services.AddHttpClient<ICloudInvitePort, CloudInviteHttpClient>(...)` using source-generated `CloudInviteJsonContext`.
- **Direct Cross-PR Reconciliation:**
  - `UsageAppState`: Assign non-overlapping sequential `[Id(N)]` across `#1090` (`[Id(6)]..[Id(16)]`) and `#1096`; unify quota banner + Cloud billing section.
  - `AiProvidersScreen`: Deduplicate hard-stop banner between `#1096` and `#1090` into one cohesive Cloud Subscription & Quota section.
  - `SettingsScreen.NormalizePane`: Merge `#1090` (`"billing" | "subscription" => "ai"`) and `#1095` (`"people" | "team" | "friends" | "invites" => "people"`).

### Part C — `#1091` (Included — Google Calendar OAuth Connector + `.ics`/`.sqlite` Meeting Archive Importer)
- **5C-1 (`software/google/calendar/`):** Add `Google.Software.Calendar.csproj` (`<IntoChatOSSoftware>true</IntoChatOSSoftware>`, matching `Google.Software.Drive.csproj`), wire into `IntoChat.slnx`, `os/IntoChat.Kernel/IntoChat.Kernel.csproj`, and `os/IntoChat.Kernel/Connections/OrleansOAuthBridge.cs` (`"google-calendar"` -> `IGoogleCalendarConnection`). Enforce fail-closed SNI allowlist (`["www.googleapis.com", "oauth2.googleapis.com"]`), read-only OAuth scope `https://www.googleapis.com/auth/calendar.readonly`, incremental `syncToken` with `410 Gone` full-resync fallback, `[ReadOnly]` on `IGoogleCalendarSync.ListEventsAsync` / `GetSyncTokensAsync`, canonical `cal:{EventId}` keys into `IMemory`, and wire `"google-calendar"` (Sign in / Probe / Sync now / Disconnect) in `ConnectionsScreen.cs`.
- **5C-2 (`.ics`/`.sqlite` Meeting Archive Importer):** Add `Microsoft.Data.Sqlite` (`11.0.1`, already in `Directory.Packages.props`) to `software/intochat/memory/IntoChat.Software.Memory.csproj` strictly for reading external user-uploaded `.sqlite` archives (desktop Orleans persistence remains Postgres 18 `pgrust`).
- **Mandatory Hardening Over Raw `#1091`:**
  - Split `#1091`'s 697-LOC `MeetingArchiveImporter.cs` into cohesive `< 350 LOC` files (`MeetingArchiveImporter.cs`, `IcsCalendarParser.cs`, `SqliteMeetingArchiveReader.cs`) alongside `MemoryAttachmentValidator.cs`.
  - Open external SQLite archives strictly read-only with pooling disabled: `new SqliteConnectionStringBuilder { DataSource = tempPath, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString()`, and call `SqliteConnection.ClearAllPools()` in `finally` before deleting the temp file so Windows never leaves locked temp files behind.
  - Wire `MemoryScreenImportFile` + `"meeting"` filter chip in `BrainMemoryScreen.cs`, merge `#1091`'s `EmptyState` Suggestions (`Connect Google Calendar`, `Import meeting history (.ics / .sqlite)`) + `.ics`/`.sqlite` attach status into `ChatScreen.cs` (preserving Stage 3 + `#1096`), update `ic_chat_composer.dart` attach tooltip (preserving Stages 3 & 4), and update `software/intochat/marketplace/Runtime/Shell/Experiences/Ino/ino-memory-import.cs` and `ino-router.cs` to route `text/calendar` alongside `application/vnd.sqlite3`.
- **Grain & AOT Hygiene Across All 4 PRs:** Zero `.ConfigureAwait(false)` inside any Orleans grain (`ChatScreen`, `Conversation`, `CallsScreen`, `AiProvidersScreen`, `SettingsScreen`, `UsageApp`, `BrainMemoryScreen`, `ConnectionsScreen`, `GoogleCalendarConnection`, `GoogleCalendarSync` — `DB0050`); zero `DateTime.UtcNow`/`DateTimeOffset.Now` (`RS0030` — use `TimeProvider`/`Clock`); zero `IL2xxx`/`IL3xxx` warnings under Native AOT publish.

---

## 2. Exact File Delta

### Delete
- None

### Add
- **Quota, Billing & Invites (`#1096`, `#1090`, `#1095`):**
  - `sdk/IntoChat.Sdk.AI/Compute/ComputeQuotaContracts.cs`
  - `software/intochat/assistant/Internal/Providers/QuotaCapturingDelegatingHandler.cs` *(includes `QuotaCapturingChatClient : DelegatingChatClient`)*
  - `sdk/IntoChat.Sdk.Cloud/Compute/CloudBillingWire.cs`
  - `sdk/IntoChat.Sdk.Cloud/Organisations/ICloudInvitePort.cs`
- **Google Calendar Connector & Meeting Archive Importer (`#1091`):**
  - `software/google/calendar/Google.Software.Calendar.csproj`
  - `software/google/calendar/GoogleCalendarSoftware.cs`
  - `software/google/calendar/Contracts/GoogleCalendarContracts.cs`
  - `software/google/calendar/Internal/{GoogleCalendarApiClient,GoogleCalendarConnection,GoogleCalendarContributors,GoogleCalendarOptionsValidator,GoogleCalendarSync}.cs`
  - `software/intochat/memory/Internal/{MeetingArchiveImporter,IcsCalendarParser,SqliteMeetingArchiveReader,MemoryAttachmentValidator}.cs`
- **Tests & Specs:**
  - `tests/IntoChat.Tests.Unit/ComputeQuotaPropagationFacts.cs`
  - `tests/IntoChat.Tests.Unit/Cloud/CloudBillingClientFacts.cs`
  - `tests/IntoChat.Tests.Unit/CalendarAndMemoryImportFacts.cs`
  - `software/intochat/settings/Specs/AiBillingSettingsFacts.cs`
  - `software/intochat/settings/Specs/TeamInviteFacts.cs`
  - `software/intochat/ui/Specs/UsageCloudBillingFacts.cs`
  - `software/google/calendar/Specs/{GoogleCalendarConnectorSteps.cs,google-calendar-connector.feature}`
  - `ui/test/runtime/talk_socket_quota_test.dart`
  - `ui/test/calendar_and_memory_import_test.dart`

### Change
- `IntoChat.slnx`, `os/IntoChat.Kernel/IntoChat.Kernel.csproj`, `os/IntoChat.Kernel/Connections/OrleansOAuthBridge.cs`
- `sdk/IntoChat.Sdk.AI/Agents/AiAgentContracts.cs`, `sdk/IntoChat.Sdk.Cloud/Compute/CloudRtcWire.cs`
- `software/intochat/assistant/{AssistantSoftware.cs,Internal/Providers/ProviderHttpClients.cs,Internal/TurnPipeline.cs}`
- `software/intochat/calls/Internal/CallsScreen.cs`
- `software/intochat/chat/{Contracts/ChatTypes.cs,Internal/ChatScreen.cs,Internal/Conversation.cs}`
- `software/intochat/marketplace/Runtime/Shell/Experiences/Ino/{ino-memory-import.cs,ino-router.cs}`
- `software/intochat/memory/{IntoChat.Software.Memory.csproj,Internal/BrainMemoryScreen.cs}`
- `software/intochat/settings/{Software.cs,Internal/SettingsScreen.cs,Internal/Panes/AiProvidersScreen.cs,Internal/Panes/ConnectionsScreen.cs,Internal/Panes/SettingsWorkspaceAndSystemPanes.cs}`
- `software/intochat/ui/{Contracts/ICompute.cs,UiHostPackage.cs,Runtime/Shell/Usage/UsageApp.cs}`
- `ui/lib/controls/inputs/ic_chat_composer.dart`, `ui/lib/runtime/media/{call_media_controller.dart,talk_socket.dart}`

---

## 3. Core `Old Code -> New Code`

```csharp
// software/intochat/assistant/Internal/Providers/QuotaCapturingDelegatingHandler.cs (#1096 — MEAI DelegatingChatClient)
internal sealed class QuotaCapturingChatClient(IChatClient inner, BrainId brain, IComputeQuotaTracker tracker)
    : DelegatingChatClient(inner)
{
    // Owns AsyncLocal<QuotaCaptureSlot?> carrying (brain, onNotice);
    // attaches captured ComputeQuotaNotice to ChatResponse.AdditionalProperties / ChatResponseUpdate.AdditionalProperties.
}
```

```csharp
// sdk/IntoChat.Sdk.Cloud/Compute/CloudBillingWire.cs (#1090 — IHttpClientFactory instead of lazy new HttpClient())
private HttpClient ResolveHttpClient()
    => _injectedHttpClient ?? _httpClientFactory?.CreateClient(HttpClientName)
        ?? throw new InvalidOperationException("HttpCloudBillingClient requires IHttpClientFactory or HttpClient.");
```

```csharp
// sdk/IntoChat.Sdk.Cloud/Organisations/ICloudInvitePort.cs (#1095 — bare 404/501 -> ENDPOINT_UNAVAILABLE)
code ??= statusCode switch
{
    401 => "UNAUTHORIZED",
    403 => "FORBIDDEN",
    404 or 501 => "ENDPOINT_UNAVAILABLE",
    409 => "MEMBERSHIP_CONFLICT",
    _ => $"HTTP_{statusCode}",
};
```

```csharp
// software/intochat/memory/Internal/SqliteMeetingArchiveReader.cs (#1091 — read-only, non-pooled SQLite reader)
var csb = new SqliteConnectionStringBuilder
{
    DataSource = tempPath,
    Mode = SqliteOpenMode.ReadOnly,
    Pooling = false,
};
// In finally: SqliteConnection.ClearAllPools(); File.Delete(tempPath);
```

---

## 4. Mandatory 100% Delivery Verification Gate & Pitfalls

```powershell
# 1. C# Release build (sequential)
dotnet build IntoChat.slnx -c Release -p:UseSharedCompilation=false

# 2. Architecture ratchets & targeted unit/software tests
dotnet test --project tests/IntoChat.Architecture.Tests.Unit/IntoChat.Architecture.Tests.Unit.csproj -c Release --no-build
dotnet test --project tests/IntoChat.Tests.Unit/IntoChat.Tests.Unit.csproj -c Release --no-build -- --filter-class "*ComputeQuotaPropagation*" --filter-class "*CloudBillingClient*" --filter-class "*CalendarAndMemoryImport*"
dotnet test --project software/intochat/settings/IntoChat.Software.Settings.csproj -c Release --no-build -- --filter-class "*AiBillingSettings*" --filter-class "*TeamInvite*"
dotnet test --project software/intochat/ui/IntoChat.Software.UI.csproj -c Release --no-build -- --filter-class "*UsageCloudBilling*"
dotnet test --project software/google/calendar/Google.Software.Calendar.csproj -c Release --no-build
dotnet test --project software/intochat/memory/IntoChat.Software.Memory.csproj -c Release --no-build

# 3. Native AOT check (verifies Microsoft.Data.Sqlite + Google.Software.Calendar + JSON contexts)
dotnet publish os/IntoChat.Kernel/IntoChat.Kernel.csproj -c Release -r win-x64 -p:IntoChatOSAot=true -p:DebugType=none -p:UseSharedCompilation=false

# 4. Cross-repo Cloud parity
dotnet build E:\intochat\cloud\IntoChat.Cloud.slnx -c Release -p:UseSharedCompilation=false
dotnet test --project E:\intochat\cloud\tests\IntoChat.Cloud.Tests.Unit\IntoChat.Cloud.Tests.Unit.csproj -c Release --no-build

# 5. Flutter analysis & tests
cd ui
flutter analyze
flutter test test/runtime/talk_socket_quota_test.dart test/calendar_and_memory_import_test.dart
```

- **Live Runtime Check:** Boot `intochat (IntoChat.Launcher)`, verify Settings -> AI Billing offline fallback, Settings -> People local 24h friend-code fallback, Settings -> Connections Google Calendar card, Memory `.ics`/`.sqlite` import flow, and Chat quota banner.
- **Pitfalls:**
  - Zero `.ConfigureAwait(false)` in any Orleans grain (`DB0050`); zero `DateTime.UtcNow` (`RS0030`).
  - Always open external `.sqlite` archives with `Mode = SqliteOpenMode.ReadOnly, Pooling = false` and clear pools before deleting temp files on Windows.
  - Never revive `_errorMessage` in `ChatScreen.cs` (use Stage 3's `_errorByThread`).
