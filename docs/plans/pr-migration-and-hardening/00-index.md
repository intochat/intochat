# IntoChat OS — 30-PR Manual Migration, Framework Hardening & Live Release Verification Plan

> **Location:** `docs/plans/pr-migration-and-hardening/`
> **Active Branch:** `feat/pgrust-default-and-dynamic-ports`
> **Target Release:** `v0.47.0` (following `v0.46.1`, with live `v0.46.1 -> v0.47.0` upgrade + fresh install/uninstall verification on Windows `win-x64` and Linux WSL2 `Ubuntu-24.04` `linux-x64`)
> **Desktop Persistence Baseline:** Postgres 18 (`pgrust` sidecar, landed in commit `eaf4272d5f` replacing SQLite Orleans storage).

---

## 1. Why Manual Migration Instead of Merging Automated PRs

An audit of all **30 PRs** (`#1069`–`#1097` from the Dec 29 Stitch Loop batch + `#1103`) showed that merging the automated PRs directly would break the current branch and introduce regressions:

1. **Branch Evolution:** `feat/pgrust-default-and-dynamic-ports` already landed Postgres 18 (`pgrust`) default storage, dynamic ports, `AppUiEndpoints` decomposition (`CompanionEndpoints`, `ScreenActionEndpoints`, `ScreenViewEndpoints`, `UiNodeEndpoints`, `WorkspaceEventStream`, `WorkspaceProjectionEndpoints`), `FilesViewBuilder` / `OnboardingViewBuilder`, `IcEditableText` selection, and `ArtCraft` `WebAssets/` extraction.
2. **Defects & Breaking Changes Caught During Grill:**
   - `#1076` (`CapabilityGrantVerifier`) breaks `E:\intochat\cloud` compilation by removing the default `trustPolicy` constructor parameter.
   - `#1079` (`ArtCraftWebEndpoints`) breaks desktop WebView2 studio bridges because `WebAssets/host.html` opens `new WebSocket("/artcraft/{studio}/bridge")` without first exchanging `hostPresenceToken` for the `HttpOnly; SameSite=Strict` presence cookie via `POST /identity/presence/exchange`.
   - `#1078` vs `#1089` conflict on `RuntimeShutdownEndpoints.IsLoopbackRequest` (`#1089` leaves `remoteIp is null` fail-open).
   - `#1080` and `#1083` are direct duplicates (both implement failed chat message retention + inline retry/edit).
   - `#1086` updates `figcraft_tokens.g.dart` without updating `sdk/IntoChat.Sdk.UI/Theme/DesignTokens.g.cs` (C#/Dart token drift).
   - `#1092` reformats 667 `.cs` files (merge-conflict bomb across every open PR).
3. **Group 1 & 2 Already Migrated & Hardened:** Commits `4b453a4bb1` (Orleans 10 multi-silo `AgentTurnCoordinator`, stateless `OrleansChatHistoryProvider` via `AgentSession.StateBag`, `TurnPipeline.ComputeHistoryFingerprint`, hardened `VelopackAppUpdater` & `PlatformIntegration`) and `0600f41b3b` (fail-closed desktop/mobile split in `_release-clients.yaml`, SLSA provenance on immutable artifacts, `actionlint`, dynamic Aspire DCP, `verify-gates.ps1` fix, `lefthook.yml`) already landed on `feat/pgrust-default-and-dynamic-ports`.

---

## 2. Complete 30-PR Disposition Ledger

| PR | Nature | Companion PRs | Disposition |
| :---: | :--- | :--- | :--- |
| **#1103** | Installer/updater/uninstaller + Orleans/MAF/MEAI hygiene | — | **Already Merged + Hardened (`4b453a4bb1`)** |
| **#1069** | Scope workflow write tokens per job | `cloud#112`, `design#27` | **Superseded (`0600f41b3b`) — Close in Batch 6** |
| **#1070** | Bind workflow expressions via `env:` + `actionlint` | — | **Migrated (`0600f41b3b`) — Close in Batch 6** |
| **#1071** | Restore `nuget.config` + dynamic Aspire DCP | — | **Migrated (`0600f41b3b`) — Close in Batch 6** |
| **#1072** | Fail-closed release gates + SLSA provenance | `cloud#115` | **Migrated & Improved (`0600f41b3b`) — Close in Batch 6** |
| **#1073** | `nightly-e2e.yaml` permissions + `YamlDotNet` CVE comment | — | **Migrated (`0600f41b3b`) — Close in Batch 6** |
| **#1092** | `lefthook.yml` + `verify-gates.ps1` + 667-file reformat | `cloud#123`, `design#29` | **Gems Migrated (`0600f41b3b`), 667-file reformat dropped — Close in Batch 6** |
| **#1097** | Delete unreferenced `NonDestructiveBrainCustodyMigrator` & `LiveHttpProber` | — | **[Batch 1](batch-1-security-and-cleanup.md)** |
| **#1081** | Deduplicate `ORLEANSEXP005` from 15 child `.csproj` files | `cloud#124` | **[Batch 1](batch-1-security-and-cleanup.md)** |
| **#1078** | Fail-closed `RuntimeShutdownEndpoints.IsLoopbackRequest` | — | **[Batch 1](batch-1-security-and-cleanup.md)** (consolidated with `#1089`) |
| **#1089** | Reject `/0` wildcard `KnownNetworks` + `/drain` loopback gate | `cloud#128` | **[Batch 1](batch-1-security-and-cleanup.md)** (consolidated with `#1078`) |
| **#1079** | Gate ArtCraft studio data, lease & bridge routes | — | **[Batch 1](batch-1-security-and-cleanup.md)** (+ WebView2 cookie exchange) |
| **#1076** | Fail-closed `CapabilityGrantVerifier` + manifest owner pinning | `cloud#119` | **[Batch 1](batch-1-security-and-cleanup.md)** (Cloud-compatible fail-closed) |
| **#1077** | Trusted Ed25519 publisher keys for Marketplace skills (CWE-347) | — | **[Batch 1](batch-1-security-and-cleanup.md)** |
| **#1082** | Async `KernelCapabilityConnections.Bind` (remove sync-over-async) | — | **[Batch 2](batch-2-performance-and-concurrency.md)** |
| **#1084** | Bounded parallel `IInstanceDirectory.List()` in `OsKernel.InstancesIn` | — | **[Batch 2](batch-2-performance-and-concurrency.md)** |
| **#1085** | `[ReadOnly]` `IStorage`, Drive parent memoization, `Files` parallelism | — | **[Batch 2](batch-2-performance-and-concurrency.md)** |
| **#1087** | Bounded parallel fan-out for tool-source & MCP discovery | — | **[Batch 2](batch-2-performance-and-concurrency.md)** |
| **#1080** | Retain failed chat sends with inline Retry, Edit, Remove | — | **[Batch 3](batch-3-chat-ux-and-reliability.md)** |
| **#1083** | Duplicate of `#1080` (failed sends + transport catch) | — | **Drop Duplicate in Batch 3 — Close in Batch 6** |
| **#1093** | Inline message Copy, Edit (+ reply rerun), Delete, Up-Arrow | — | **[Batch 3](batch-3-chat-ux-and-reliability.md)** |
| **#1088** | `<html lang="en">` + Flutter Web semantics bootstrap | `design#34` | **[Batch 4](batch-4-ui-a11y-and-errors.md)** |
| **#1074** | Icon-backed status cues, tokenized radii & design-system lint | — | **[Batch 4](batch-4-ui-a11y-and-errors.md)** |
| **#1094** | Shared `IcModalFocusScope` & `IcLiveStatus` primitives | `design#37` | **[Batch 4](batch-4-ui-a11y-and-errors.md)** |
| **#1086** | Rebalance 12 FigCraft palettes for WCAG 2.2 AA contrast | `design#33` | **[Batch 4](batch-4-ui-a11y-and-errors.md)** (synced to C# `DesignTokens.g.cs`) |
| **#1075** | `IcErrorBanner` / `IcErrorBoundaryCard` + friendly error copy | — | **[Batch 4](batch-4-ui-a11y-and-errors.md)** (right-sized Neuron-First) |
| **#1096** | Propagate Cloud compute quota signals & recovery CTAs | `cloud#133` | **[Batch 5](batch-5-cloud-and-connectors.md)** (Tier 1 — backed by Cloud `master`) |
| **#1090** | Cloud subscription & Stripe Checkout/Portal billing controls | `cloud#131` | **[Batch 5](batch-5-cloud-and-connectors.md)** (Tier 2 — graceful offline/404 fallback) |
| **#1095** | Cloud team invite modal, pending invites & local fallback | `cloud#132` | **[Batch 5](batch-5-cloud-and-connectors.md)** (Tier 2 — graceful offline/404 fallback) |
| **#1091** | Google Calendar OAuth connector + `.ics`/`.sqlite` memory importer | — | **[Batch 5](batch-5-cloud-and-connectors.md)** (Tier 3 — split or defer) |

---

## 3. Execution Dependency DAG

```mermaid
flowchart TD
    B0["Batch 0 (Done: 4b453a4bb1 + 0600f41b3b)\nOrleans 10 Multi-Silo Turns, Velopack & CI/Release Split"]
    B1["Batch 1: Security Hardening & Code Cleanup\n(#1097, #1081, #1078+#1089, #1079, #1076, #1077)"]
    B2["Batch 2: Performance & Concurrency\n(#1082, #1084, #1085, #1087)"]
    B3["Batch 3: Chat UX & Reliability\n(#1080 + #1093, drop #1083)"]
    B4["Batch 4: UI Design System, A11y & Error Hygiene\n(#1088, #1074, #1094, #1086, #1075)"]
    B5["Batch 5: Cloud Quota, Billing, Invites & Connectors\n(#1096, #1090, #1095, optional #1091)"]
    B6["Batch 6: Green CI, Close Superseded PRs, Release v0.47.0\n& Live Windows + Linux WSL2 Install/Upgrade Verification"]

    B0 --> B1
    B1 --> B2
    B2 --> B3
    B3 --> B4
    B4 --> B5
    B5 --> B6
```

---

## 4. Non-Negotiable Framework & Engineering Guardrails

Every batch must satisfy:

- **Orleans 10.4.2:** Standard `CancellationToken` (never legacy `GrainCancellationToken`); `[ReadOnly]` / `[Reentrant]` / `[AlwaysInterleave]` only after auditing state across `await`; **zero `.ConfigureAwait(false)` inside grains/neurons (`DB0050`)**; no `Grain`/`Neuron` suffix on domain classes.
- **Microsoft Agent Framework 1.29.0 & MEAI 11.1.0:** Stateless shared `ChatHistoryProvider` using `AgentSession.StateBag`; `IChatClient` / `DelegatingChatClient` pipelines; OpenTelemetry & bounded resilience without stacked retries.
- **.NET 11 & Native AOT:** `TreatWarningsAsErrors=true`; zero `IL2xxx`/`IL3xxx` suppressions; `JsonSerializerOptions.GetTypeInfo<T>()` / `TryGetTypeInfo<T>()`; `[OptionsValidator]`; `CryptographicOperations.FixedTimeEquals` for secrets/tokens/keys; `TimeProvider` (zero `DateTime.UtcNow`/`DateTimeOffset.Now`, `RS0030`); zero `global::`.
- **Neuron-First UI Law:** Every UI surface driven by C# `Screen<TState>` -> SDUI wire -> Flutter `IcViewHost`; zero Material/Cupertino imports in `ui/lib/controls/**`; C# `DesignTokens.g.cs` and Dart `figcraft_tokens.g.dart` kept in sync.
- **Cloud Parity (`E:\intochat\cloud`):** Never break `IntoChat.Sdk.Cloud`, `IntoChat.Sdk.Connectors`, or `IntoChat.Sdk.Identity` public signatures used by `E:\intochat\cloud`.
- **Line Endings:** CRLF for `.cs`/`.csproj`/`.props`/`.slnx`/`.json`/`.md`/`.ps1`; LF for `.dart`/`.yaml`/`.yml`/`.sh`/`Dockerfile*`.

---

## 5. Batch Index

| Batch | Specification | Primary Scope | Hard Exit Gate |
| :---: | :--- | :--- | :--- |
| **1** | [batch-1-security-and-cleanup.md](batch-1-security-and-cleanup.md) | Dead OS utilities, `ORLEANSEXP005` dedup, loopback/`/drain`/CIDR, ArtCraft auth + WebView2 cookie, fail-closed Mesh grant verifier, Marketplace Ed25519 trust | `IntoChat.slnx` Release build (0w), ArchUnit + security specs pass, `E:\intochat\cloud` build + unit tests pass |
| **2** | [batch-2-performance-and-concurrency.md](batch-2-performance-and-concurrency.md) | Async capability binding, parallel `OsKernel.InstancesIn`, `[ReadOnly]` `IStorage` + Drive memoization + `Files` parallelism, bounded tool/MCP fan-out | Build (0w), zero `DB0050` in grains, all concurrency unit tests pass |
| **3** | [batch-3-chat-ux-and-reliability.md](batch-3-chat-ux-and-reliability.md) | Unified failed-send retention + inline Copy/Edit/Delete/Rerun + Up-Arrow quick-edit | Wire parity (`generate_wire --verify`), C# + Reqnroll + Flutter tests pass, live screenshot check |
| **4** | [batch-4-ui-a11y-and-errors.md](batch-4-ui-a11y-and-errors.md) | Web semantics, icon-backed status guardrails, `IcModalFocusScope` + `IcLiveStatus`, WCAG 2.2 AA C#/Dart tokens, `IcErrorBanner` | `flutter analyze` (0 issues), `flutter test` (0 failures), C#/Dart token parity, live screenshot check |
| **5** | [batch-5-cloud-and-connectors.md](batch-5-cloud-and-connectors.md) | Cloud compute quota signals (`#1096`), graceful Stripe billing (`#1090`) & team invites (`#1095`), optional split `#1091` | Build (0w), Native AOT publish, `E:\intochat\cloud` unit tests pass, Flutter Calls quota tests pass |
| **6** | [batch-6-release-and-install-verification.md](batch-6-release-and-install-verification.md) | PR -> green CI -> merge -> close superseded PRs -> cut `v0.47.0` -> live Windows & WSL2 (`Ubuntu-24.04`) install, upgrade (`v0.46.1 -> v0.47.0`), and uninstall verification | Green CI + 3-platform `release.yaml` + verbatim Windows & WSL2 install/upgrade/uninstall transcripts |
| **Run** | [GOAL_PROMPT.md](GOAL_PROMPT.md) | Standalone copy-paste `/goal` prompt (`MODE: FAST_EXECUTE`) | Autonomous end-to-end execution of Batches 1–6 |
