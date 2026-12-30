# Autonomous `/goal` Prompt — 6-Batch PR Migration, Framework Hardening & Live Release `v0.47.0` Verification

> Copy and paste everything below into a new `/goal` turn. It skips any interview or Phase-1 grill pause and executes Batches 1 through 6 autonomously end-to-end on `feat/pgrust-default-and-dynamic-ports`.

```markdown
/goal Execute the complete 6-batch PR Migration, Security/Performance/UI/Cloud Hardening, Green CI, and Live GitHub Release `v0.47.0` (Windows + Linux WSL2 Install/Upgrade/Uninstall) Verification plan documented in `docs/plans/pr-migration-and-hardening/` (SKIP INTERVIEW, SKIP PHASE-1 GRILL PAUSE — `MODE: FAST_EXECUTE`).

## Authoritative Blueprint (Read Before Executing)
Read and follow all specifications in order:
1. `docs/plans/pr-migration-and-hardening/00-index.md`
2. `docs/plans/pr-migration-and-hardening/batch-1-security-and-cleanup.md`
3. `docs/plans/pr-migration-and-hardening/batch-2-performance-and-concurrency.md`
4. `docs/plans/pr-migration-and-hardening/batch-3-chat-ux-and-reliability.md`
5. `docs/plans/pr-migration-and-hardening/batch-4-ui-a11y-and-errors.md`
6. `docs/plans/pr-migration-and-hardening/batch-5-cloud-and-connectors.md`
7. `docs/plans/pr-migration-and-hardening/batch-6-release-and-install-verification.md`

## Hard Rules
- Work on `feat/pgrust-default-and-dynamic-ports` (never push directly to `master`; never merge the stale Stitch PRs directly — migrate cleanly by hand).
- Follow `e:\intochat\intochat\AGENTS.md` and `e:\intochat\intochat\GEMINI.md` strictly:
  - Orleans 10.4.2: native `CancellationToken`, zero `.ConfigureAwait(false)` inside grains/neurons (`DB0050`), audit `[ReadOnly]`/`[Reentrant]` across `await`.
  - MAF 1.29.0 & MEAI 11.1.0: stateless shared `ChatHistoryProvider` + `AgentSession.StateBag`, `IChatClient` pipelines.
  - .NET 11 & Native AOT: `TreatWarningsAsErrors=true`, zero `IL2xxx`/`IL3xxx` suppressions, `GetTypeInfo<T>()`, `[OptionsValidator]`, `CryptographicOperations.FixedTimeEquals`, `TimeProvider` (zero `DateTime.UtcNow`), zero `global::`.
  - Neuron-First UI Law: C# `Screen<TState>` -> SDUI wire -> Flutter `IcViewHost`, zero Material/Cupertino imports in `ui/lib/controls/**`, C# `DesignTokens.g.cs` and Dart `figcraft_tokens.g.dart` kept in sync.
  - Cloud Parity: preserve `E:\intochat\cloud` compilation and unit tests on every SDK/contract change.
  - Line endings: CRLF for `.cs`/`.csproj`/`.props`/`.slnx`/`.json`/`.md`/`.ps1`; LF for `.dart`/`.yaml`/`.yml`/`.sh`/`Dockerfile*`.
- Keep `framework/src/DigitalBrain` frozen (do NOT edit it).
- Do NOT pause for clarifying questions — execute each batch, pass its full verification gate, commit cleanly, and proceed to the next batch.

## Mandatory Milestones (DO NOT STOP UNTIL ALL 6 BATCHES PASS)
1. **Batch 1 (Security & Cleanup):** Migrate `#1097`, `#1081`, `#1078`+`#1089`, `#1079` (with `WebAssets/host.html` `/identity/presence/exchange` cookie fix), `#1076` (Cloud-compatible fail-closed `DenyAllCapabilityGrantTrustPolicy`), and `#1077` (Ed25519 trust store). Verify `IntoChat.slnx` + ArchUnit + `E:\intochat\cloud` unit tests pass. Commit cleanly.
2. **Batch 2 (Performance & Concurrency):** Migrate `#1082`, `#1084`, `#1085` (adapted to native-FS `FilesCatalogBuilder`/`FilesExplorer`), and `#1087` (zero `.ConfigureAwait(false)` in `CapabilityIndex` grain). Verify build + concurrency tests pass. Commit cleanly.
3. **Batch 3 (Chat UX & Reliability):** Consolidate `#1080` + `#1093` (drop duplicate `#1083`, strip stray `_ci-dotnet.yaml` hunks), preserving `IcEditableText` selection and `TurnPipeline.ComputeHistoryFingerprint`. Verify wire parity, C#/Reqnroll/Flutter tests, and live screenshot. Commit cleanly.
4. **Batch 4 (UI Design System, A11y & Error Hygiene):** Migrate `#1088`, `#1074`, `#1094`, `#1086` (syncing BOTH `figcraft_tokens.g.dart` AND `DesignTokens.g.cs`), and right-sized `#1075` (`IcErrorBanner`/`IcErrorBoundaryCard`). Verify `flutter analyze`, `flutter test`, and live screenshot. Commit cleanly.
5. **Batch 5 (Cloud Quota, Billing & Invites):** Migrate `#1096` (Tier 1) and `#1090` + `#1095` (Tier 2 with graceful offline/404 fallback; drop `#1090`'s stray `_ci-dotnet.yaml` hunk). Defer `#1091` (Tier 3) cleanly. Verify build, Native AOT publish, `E:\intochat\cloud` unit tests, and Flutter quota tests. Commit cleanly.
6. **Batch 6 (Green CI, Close Superseded PRs, Release `v0.47.0` & Live Win + WSL2 Install Verification):**
   - Pass full local gates (`verify-gates.ps1 -Phase 0`, Release build, ArchUnit, Unit tier, AOT publish, Flutter, Cloud).
   - Open PR to `master`, watch CI until 100% green, merge to `master`, and close superseded PRs `#1069`–`#1097` with traceability comments.
   - Cut GitHub Release `v0.47.0`, watch `.github/workflows/release.yaml` until all 3 desktop platforms (`win-x64`, `linux-x64`, `osx-arm64`) publish green installers, SLSA provenance attestations, and RID-scoped Velopack delta feeds (`0.46.1 -> 0.47.0`).
   - Run **live end-user install, upgrade (`v0.46.1 -> v0.47.0`), and uninstall verification** on BOTH **Windows (`win-x64`)** (including live screenshot inspection via `read_file`) AND **Linux via WSL2 (`Ubuntu-24.04`, `linux-x64`)** (both AppImage and `.deb`), proving Postgres 18 (`pgrust`) durable state survives and zero orphan processes remain.
   - Verify macOS `releases.osx-arm64.json` + `.dmg`/`.pkg`/`intochat.rb` on GitHub and print the exact `./eng/verify-macos-update.sh v0.46.1 v0.47.0` command.
   - Clean up all temporary test directories and stop all spawned processes.

## Final Exit Report
Provide verbatim evidence for:
1. All batch commit SHAs, `git diff --stat`, and trash deleted.
2. Build, ArchUnit, Unit, AOT, Flutter, and `E:\intochat\cloud` pass counts.
3. Green CI PR URL, closed superseded PR list, and `v0.47.0` `release.yaml` run URL across all 3 desktop platforms.
4. Verbatim Windows (`win-x64`) and Linux WSL2 (`Ubuntu-24.04`, `linux-x64`) fresh install, live `v0.46.1 -> v0.47.0` upgrade, and clean uninstall transcripts + screenshot confirmation.
```
