# Autonomous `/goal` Prompt — Full Implementation & Live GitHub Release E2E Auto-Update Verification

> Copy and paste everything below into a new `/goal` turn. It skips any interview or Phase-1 grill pause and executes Phases 1 through 5 autonomously end-to-end.

```markdown
/goal Execute the complete 5-phase IntoChat Auto-Update, Cross-Platform Packaging, Desktop Persistence, Day-0 Onboarding, Framework Hygiene, and Live GitHub Release E2E Verification plan documented in `docs/plans/auto-update-and-hardening/` (SKIP INTERVIEW, SKIP PHASE-1 GRILL PAUSE — `MODE: FAST_EXECUTE`).

## Authoritative Blueprint (Read Before Executing)
Read and follow all 5 phase specifications in order:
1. `docs/plans/auto-update-and-hardening/00-index.md`
2. `docs/plans/auto-update-and-hardening/phase-1-runtime-autoupdate.md`
3. `docs/plans/auto-update-and-hardening/phase-2-packaging-persistence-onboarding.md`
4. `docs/plans/auto-update-and-hardening/phase-3-framework-hygiene.md`
5. `docs/plans/auto-update-and-hardening/phase-4-local-and-wsl-verification.md`
6. `docs/plans/auto-update-and-hardening/phase-5-github-release-e2e-verification.md`

## Hard Rules
- Follow `e:\intochat\intochat\AGENTS.md` and `e:\intochat\intochat\GEMINI.md` strictly (zero `IL2xxx`/`IL3xxx` regressions, zero `DateTime.UtcNow`, zero `global::`, CRLF for C#/JSON/MD, LF for Dart/YAML/sh, Passenger MCP for C# exploration, Dart MCP for Flutter).
- Do NOT pause for an interview or clarifying questions. Make pragmatic engineering decisions strictly aligned with the phase docs.
- Keep `framework/src/DigitalBrain` frozen (do NOT edit it) and preserve `IntoChat.Sdk.Cloud` / `E:\intochat\cloud` compatibility.
- Respect any unrelated dirty files currently in `git status` — never discard or overwrite unrelated work.

## Execution & Mandatory Verification Milestones (DO NOT STOP UNTIL ALL 5 PHASES PASS)

### Phase 1 — Runtime Auto-Update Engine (`IntoChat.OS` as Velopack `--mainExe`)
- Add `Velopack` NuGet package to `Directory.Packages.props` and `os/IntoChat.OS/IntoChat.OS.csproj`.
- Make `os/IntoChat.OS/Program.cs` call `VelopackApp.Build().Run()` first, support `--version`, `--headless`/`--kernel-only`, and desktop boot (spawning `IntoChat.Kernel` + `intochat_os_flutter` with clean `/drain` teardown so Windows holds 0 file locks before update apply).
- Implement `VelopackAppUpdater` with `GithubSource("https://github.com/intochat/intochat")` default + `INTOCHAT_UPDATE_FEED_URL` (`SimpleWebSource`) test override, RID-scoped channels, automatic background download, silent install-on-exit (`WaitExitThenApplyUpdates(..., restart: false)`), and one-click/API apply-and-restart (`WaitExitThenApplyUpdates(..., restart: true)`).
- Wire `IAppUpdater` + Kernel `/api/os/updates/*` endpoints + real `GeneralSettingsScreen` UI + `SettingsScreen` `section=updates` routing + `INotificationsInbox` update proposal.

### Phase 2 — Packaging, `release.yaml` Fix, Desktop SQLite Default & Day-0 Onboarding
- Fix `.github/workflows/release.yaml` 0-second workflow graph failure (`publish-sovereign-os` missing `build-and-verify-sovereign-os` job) and add `bundles/*.msix` to `_release-clients.yaml`.
- Switch `ClientPlatformTargets.VelopackChannel()` to RID-scoped tokens (`win-x64`, `linux-x64`, `osx-arm64`, etc.).
- Fix `OsBundleStage.cs` to publish `IntoChat.OS` (root `--mainExe`), `IntoChat.Kernel` (`os/`), and `IntoChat.Sandbox` (`unithost/`) with `-p:IntoChatOSVersion=<version>`.
- Delete colliding `eng/release/inno/IntoChatSetup.iss` and `eng/release/linux/build-appimage.sh`; fix WinGet `IntoChat.yaml` SHA-256 (use `.exe` hash, not `zipSha`) and MSIX icon staging; align `install.ps1` / `install.sh`.
- Fix `SqliteOrleansStorageProvider.CanConfigure` so clean desktop `local`/`sovereign` installs default to SQLite (`~/.intochat/state/orleans.db`) instead of `InMemoryOrleansStorageProvider`.
- Wire `onboardingRequired` in `AppUiEndpoints.Projection.cs` + `ui/lib/shell/intochat_app.dart` so first-run launches `app.onboarding` automatically.
- Add `eng/verify-macos-update.sh` (LF) for tomorrow's 1-command macOS verification.

### Phase 3 — Orleans, MAF, MEAI & .NET 11 Hygiene
- Mark `Assistant` `[StatelessWorker]`; lower Orleans `ResponseTimeout` from 15m to 2m; remove unused alpha `Microsoft.Orleans.DurableJobs`/`Journaling` packages + `ORLEANSEXP` suppressions; guard `OrleansSoftware.MapEndpoints` dashboard with `ICallerAmbient`.
- Replace hand-rolled `AnthropicMessagesSseChatClient` with official `Anthropic` SDK + Ring-0 `AnthropicHttpClient` `.AsIChatClient(model)`.
- Log session persistence errors in `TurnPipeline.cs`; make `CompositeEmbeddingGenerator` implement `IEmbeddingGenerator<string, Embedding<float>>`; fix `PgVectorHybridStore` min-score + bounded fallback + honest ratchet.
- Replace all pre-.NET-11 `(JsonTypeInfo<T>)GetTypeInfo(typeof(T))` casts with `GetTypeInfo<T>()` / `TryGetTypeInfo<T>(out _)`.
- Fix broken `#:project` paths in `examples/*.cs` and lock all fixes with permanent ArchUnit ratchets.

### Phase 4 — Local & WSL2 Verification
- Pass: `dotnet build IntoChat.slnx -c Release` (0 warnings), `IntoChat.Architecture.Tests.Unit`, affected unit/software tests, Native AOT publish (`IntoChat.Kernel` + `IntoChat.OS`), `cd ui && dart run tool/generate_wire.dart --verify && flutter analyze && flutter test`, and `E:\intochat\cloud` parity if present.
- Run and verify `0.99.1 -> 0.99.2` local-feed Velopack delta auto-update E2E on **Windows (`win-x64`)** (including live screenshot inspection via `read_file`) AND on **Linux via WSL2 (`Ubuntu-24.04`, `linux-x64`)** (AppImage + `.deb`), confirming SQLite state survives the update.

### Phase 5 — True End-User Live GitHub Releases E2E (`Release N -> Release N+1`)
- Land changes on `master` (PR -> green CI -> merge).
- Create **Release N** (next SemVer after latest tag, e.g., `v0.45.0`) via `gh release create` on `intochat/intochat` and watch `.github/workflows/release.yaml` until **all 3 desktop platforms (`win-x64`, `linux-x64`, `osx-arm64`)** publish green installers + RID-scoped Velopack feeds.
- Download and install **Release N** directly from GitHub on **Windows** AND **WSL2 Linux** with **ZERO `INTOCHAT_UPDATE_FEED_URL` override** (real `GithubSource`), verify version == `Release N`, verify Day-0 Onboarding + SQLite persistence, and confirm updater reports `UpToDate`.
- Create **Release N+1** (e.g., `v0.45.1`) via `gh release create`, watch `release.yaml` until **all 3 desktop platforms** publish green installers + delta `.nupkg` + updated `releases.<rid>.json`.
- Without manual re-download, verify on BOTH **Windows** and **WSL2 Linux** that the running `Release N` app **automatically detects `Release N+1` from live GitHub Releases**, downloads the real GitHub delta `.nupkg` in the background, surfaces the update proposal (capture & inspect Windows screenshot via `read_file`), and autonomously applies + restarts into **`Release N+1`** with all SQLite user state intact!
- Verify `releases.osx-arm64.json` + macOS delta `.nupkg` on GitHub and print the exact `./eng/verify-macos-update.sh <tagN> <tagN+1>` command for tomorrow.
- Clean up all temporary test directories and stop all spawned processes.

## Final Report
Provide:
1. `git diff --stat` + trash deleted.
2. Verbatim pass/fail evidence for Phase 4 (Build/Tests/AOT/Flutter + Windows & WSL2 local dry-run).
3. Verbatim pass/fail evidence for Phase 5 (GitHub `release.yaml` run URLs for `Release N` & `Release N+1` across all 3 platforms + live GitHub `Release N -> Release N+1` auto-update transcripts on Windows & WSL2 Linux + screenshot confirmation).
4. Exact 1-command macOS verification invocation for tomorrow.
```
