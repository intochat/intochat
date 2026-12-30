# Autonomous `/goal` Prompt — 7-Batch PR Migration, Framework Hardening, CI/CD Optimization & Live Release `v0.47.0` Verification

> Copy and paste everything below into a **new session** as a `/goal` turn. It skips any interview or Phase-1 grill pause and executes all 7 batches autonomously end-to-end on `feat/pgrust-default-and-dynamic-ports`.

```markdown
/goal Execute the complete 7-batch PR Migration, Security/Performance/UI/Cloud Hardening, CI/CD Optimization, Green CI, and Live GitHub Release `v0.47.0` (Windows + Linux WSL2 Install/Upgrade/Uninstall) Verification plan documented in `docs/plans/pr-migration-and-hardening/` (SKIP INTERVIEW, SKIP PHASE-1 GRILL PAUSE — `MODE: FAST_EXECUTE`).

## Authoritative Blueprint (Read Before Executing, In Exact Execution Order)
Start with `docs/plans/pr-migration-and-hardening/00-index.md`, then execute every batch spec in this exact order:
1. `docs/plans/pr-migration-and-hardening/batch-1-security-and-cleanup.md`
2. `docs/plans/pr-migration-and-hardening/batch-2-performance-and-concurrency.md`
3. `docs/plans/pr-migration-and-hardening/batch-3-chat-ux-and-reliability.md`
4. `docs/plans/pr-migration-and-hardening/batch-4-ui-a11y-and-errors.md`
5. `docs/plans/pr-migration-and-hardening/batch-5-cloud-and-connectors.md`
6. `docs/plans/pr-migration-and-hardening/batch-7-ci-cd-optimizations.md` *(runs BEFORE Release so PR CI and `v0.47.0` get fixed `ghcr.io` containers, parallel `aot-kernel`, `test-software`, and fast Windows caching)*
7. `docs/plans/pr-migration-and-hardening/batch-6-release-and-install-verification.md` *(PR -> green CI -> merge -> close all 29 Stitch PRs `#1069`-`#1097` -> cut `v0.47.0` -> live Windows + WSL2 install/upgrade/uninstall verification)*

## Hard Rules
- Work on `feat/pgrust-default-and-dynamic-ports` (never push directly to `master`; never merge the stale Stitch PRs directly — migrate cleanly by hand per each batch spec).
- Follow `e:\intochat\intochat\AGENTS.md` and `e:\intochat\intochat\GEMINI.md` strictly:
  - Orleans 10.4.2: native `CancellationToken`, zero `.ConfigureAwait(false)` inside grains/neurons (`DB0050`), `[ReadOnly]` on read-only grain methods.
  - MAF 1.29.0 & MEAI 11.1.0: stateless shared `ChatHistoryProvider` + `AgentSession.StateBag`, `DelegatingChatClient` pipelines (`QuotaCapturingChatClient`), batch `IEmbeddingGenerator`.
  - .NET 11 & Native AOT: `TreatWarningsAsErrors=true`, zero `IL2xxx`/`IL3xxx` suppressions, `GetTypeInfo<T>()`, `[OptionsValidator]`, `CryptographicOperations.FixedTimeEquals`, `TimeProvider` (zero `DateTime.UtcNow`), zero `global::`.
  - Neuron-First UI Law: C# `Screen<TState>` -> SDUI wire -> Flutter `IcViewHost`, zero Material/Cupertino imports in `ui/lib/controls/**`, `figcraft_variables.json` + C# `DesignTokens.g.cs` + Dart `figcraft_tokens.g.dart` kept in sync.
  - Cloud Parity: preserve `E:\intochat\cloud` compilation and unit tests on every SDK/contract change.
  - Line endings: CRLF for `.cs`/`.csproj`/`.props`/`.slnx`/`.json`/`.md`/`.ps1`; LF for `.dart`/`.yaml`/`.yml`/`.sh`/`Dockerfile*`.
- Keep `framework/src/DigitalBrain` frozen (do NOT edit it).
- Do NOT pause for clarifying questions — every design decision is already approved in the batch specs. Execute each batch, pass its full verification gate, commit cleanly, and proceed to the next batch.

## Mandatory Milestones (DO NOT STOP UNTIL ALL 7 BATCHES PASS)
1. **Batch 1 (Security & Cleanup):** Migrate `#1097`, `#1081` (14 `.csproj`), `#1078`+`#1089`, `#1079` (with `WebAssets/host.html` `/identity/presence/exchange` cookie fix), `#1076` (Cloud-compatible `DenyAllCapabilityGrantTrustPolicy` + manifest SPKI pinning), and `#1077` (Ed25519 trust store). Verify `IntoChat.slnx` + ArchUnit + `E:\intochat\cloud` unit tests pass. Commit cleanly.
2. **Batch 2 (Performance & Concurrency):** Migrate `#1082`, `#1084`, `#1085` (`[ReadOnly]` on 7 `IStorage` methods, parallel `FilesCatalogBuilder`, `GoogleDriveApiClient` `Parallel.ForEachAsync` + 5-min `TimeProvider` TTL), and `#1087` (shared `McpToolDiscovery` + MEAI batch embeddings, zero `.ConfigureAwait(false)` in grains). Verify build + concurrency tests pass. Commit cleanly.
3. **Batch 3 (Chat UX & Reliability):** Consolidate `#1080` + `#1093` + `#1083` 20-line `ScreenViewModel.retryFailedAction()` + optimistic `Sending…`, preserving `IcEditableText` selection and `TurnPipeline.ComputeHistoryFingerprint`. Verify wire parity, C#/Reqnroll/Flutter tests, and live screenshot. Commit cleanly.
4. **Batch 4 (UI Design System, A11y & Error Hygiene):** Migrate `#1088`, `#1074`+`#1094` (`IcLiveStatus`, `IcModalFocusScope`, icon-backed status cues, tokenized radii), `#1086` (syncing `figcraft_variables.json` + both `figcraft_tokens.g.dart`), and full `#1075` (`FriendlyErrorFormatter` + `IcErrorBanner` wired to `retryFailedAction()` + `IcErrorBoundaryCard`) + `_ci-flutter.yaml` token/wire verify ratchet. Verify `flutter analyze`, `flutter test`, and live screenshot. Commit cleanly.
5. **Batch 5 (Cloud Quota, Billing, Invites & Google Calendar):** Migrate `#1096` (MEAI `QuotaCapturingChatClient : DelegatingChatClient` + `AsyncLocal`), `#1090` (`IHttpClientFactory`), `#1095` (`"ENDPOINT_UNAVAILABLE"` 24h local fallback), and full `#1091` (`software/google/calendar/` + split `< 350 LOC` `MeetingArchiveImporter`/`IcsCalendarParser`/`SqliteMeetingArchiveReader`). Verify build, Native AOT publish, `E:\intochat\cloud` unit tests, and Flutter Calls quota tests. Commit cleanly.
6. **Batch 7 (CI/CD Optimizations & Cleanups):** Apply all 14 `.github/` optimizations (`ghcr.io` container fallback, parallel `aot-kernel`, new parallel `test-software`, Windows Flutter cache fix, parallel `gh release upload` & `package-dry-run`, `postgres:18-alpine`, tightened path filters, CodeQL & dead trash cleanup). Verify `actionlint`, Phase 0, LF line endings, and local `IntoChatOSOnlyTier=Software` tests. Commit cleanly.
7. **Batch 6 (Green CI, Close All 29 PRs, Release `v0.47.0` & Live Windows + WSL2 Verification):**
   - Pass full local gates (`verify-gates.ps1 -Phase 0`, Release build, ArchUnit, Unit + Software tiers, `IntoChat.OS` + `IntoChat.Kernel` Native AOT publish, `E:\intochat\cloud`, Flutter).
   - Open PR to `master`, watch CI until 100% green, merge to `master`, and close all 29 open Stitch PRs (`#1069`–`#1097`) with traceability comments.
   - Cut GitHub Release `v0.47.0`, watch `.github/workflows/release.yaml` until containers, packages, and all 3 desktop platforms (`win-x64`, `linux-x64`, `osx-arm64`) publish green with SLSA provenance and Velopack delta feeds (`0.46.1 -> 0.47.0`).
   - Run **live end-user install, upgrade (`v0.46.1 -> v0.47.0`), and uninstall verification** (zero `INTOCHAT_UPDATE_FEED_URL` override; set both `IntoChatOS__Home` and `INTOCHAT_HOME`) on BOTH **Windows (`win-x64`)** (W1 `install.ps1`, W2 Velopack setup + live screenshot via `read_file`, W3 live delta upgrade) AND **Linux via WSL2 (`Ubuntu-24.04`, `linux-x64`)** (L1 `install.sh`, L2 AppImage fresh + live upgrade, L3 `.deb` via `sudo -n dpkg -i`/`dpkg -r` with rootless `dpkg-deb -x` fallback), proving Postgres 18 (`pgrust`) durable state survives and zero orphan processes remain.
   - Verify macOS (`osx-arm64`) release assets and print `./eng/verify-macos-update.sh v0.46.1 v0.47.0`.
   - Clean up all temporary test directories and stop all spawned processes.

## Final Exit Report
Provide verbatim evidence for:
1. All batch commit SHAs, `git diff --stat`, and trash deleted.
2. Build, ArchUnit, Unit, Software `Specs/`, AOT, Flutter, `actionlint`, and `E:\intochat\cloud` pass counts.
3. Green CI PR URL, all 29 closed Stitch PRs (`#1069`–`#1097`), and `v0.47.0` `release.yaml` run URL across containers, packages, and all 3 desktop platforms.
4. Verbatim Windows (`W1`–`W3` + screenshot confirmation) and Linux WSL2 (`L1`–`L3` + `DEB_VERIFY_MODE`) fresh install, live `v0.46.1 -> v0.47.0` upgrade, and clean uninstall transcripts.
```
