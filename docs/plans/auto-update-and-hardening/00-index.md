# IntoChat OS — Cross-Platform Auto-Updates, Packaging, Persistence & Framework Hardening Plan

> **Location:** `docs/plans/auto-update-and-hardening/`
> **Target Platforms:** Windows (`win-x64`), Linux (`linux-x64`, verified via WSL2 `Ubuntu-24.04`), macOS (`osx-arm64`, CI-built + `eng/verify-macos-update.sh` for Mac verification).
> **Release Verification:** `v0.45.0` published across all 3 desktop platforms (`win-x64`, `linux-x64`, `osx-arm64`); `v0.45.1` triggers live GitHub Releases delta `.nupkg` generation and end-user auto-update verification.
> **End-to-End Standard:** Real GitHub Releases (`Release N` → `Release N+1`) produced by `.github/workflows/release.yaml`, installed directly from GitHub on Windows & WSL2 Linux with **zero** local feed overrides, proving autonomous background delta download, UI update proposal, and restart/exit-apply survival with SQLite grain state intact.

---

## 1. Executive Summary of Current Forensic Findings

An audit of `HEAD` uncovered **nine critical blockers** preventing production-ready desktop delivery and autonomous auto-updates, plus **framework hygiene drift** across Orleans, Microsoft Agent Framework (MAF), Microsoft.Extensions.AI (MEAI), and .NET 11:

1. **Zero Runtime Auto-Updater (All 3 Platforms):** `vpk 1.2.161` packs Velopack installers at build time, and [DownloadHubEndpoints.cs](../../../os/IntoChat.OS/Custody/Host/Http/DownloadHubEndpoints.cs) advertises *"Velopack Installer · Delta Auto-Update"*, but the `Velopack` NuGet runtime package is absent from [Directory.Packages.props](../../../Directory.Packages.props). `VelopackApp.Build().Run()` and `UpdateManager` do not exist anywhere in the codebase. [GeneralSettingsScreen.cs](../../../software/intochat/settings/Internal/Panes/GeneralSettingsScreen.cs) has a no-op `bool AutoUpdates` toggle, [MenuBarController.swift](../../../ui/macos/Runner/MenuBarController.swift) routes to a non-existent `section=updates` pane, and [RollingSoftwareUpdater.cs](../../../os/IntoChat.OS/RollingSoftwareUpdater.cs) has zero callers.
2. **Broken GitHub Release Workflow (0-Second Failure):** `.github/workflows/release.yaml` currently fails in `0s` on every trigger because `publish-sovereign-os` declares `needs: [gate, build-and-verify-sovereign-os]`, but `build-and-verify-sovereign-os` is not defined in `release.yaml`.
3. **Installed Desktop Binary Does Not Boot Kernel:** `DesktopDistributionPackager.ResolveVelopackPackTarget` sets `--mainExe` to `intochat_os_flutter[.exe]`, which does **not** spawn `IntoChat.Kernel`. Making `IntoChat.OS` the `--mainExe` launcher solves both desktop Kernel+UI orchestration and cross-platform C# Velopack runtime integration in one place.
4. **Installer Collisions & Broken WinGet Manifest:**
   - Windows: Inno Setup (`IntoChatSetup.iss`) overwrites Velopack's `IntoChat-Setup-{version}-win-x64.exe` when `ISCC.exe` is present; [DistributionAliases.cs](../../../tools/IntoChat.Release/Distribution/DistributionAliases.cs) stamps `eng/release/winget/IntoChat.yaml` with `zipSha` instead of the `.exe` SHA-256.
   - Linux: `eng/release/linux/build-appimage.sh` overwrites Velopack's `IntoChat-linux-x86_64.AppImage`.
   - Channels: [ClientPlatformTargets.cs](../../../tools/IntoChat.Release/Release/ClientPlatformTargets.cs) maps `x64` and `arm64` to the same Velopack channel (`win`, `linux`, `osx`), causing multi-arch feed overwrites.
   - Sandbox missing: [OsBundleStage.cs](../../../tools/IntoChat.Release/Distribution/OsBundleStage.cs) publishes `IntoChat.OS` into `unithost/` instead of `os/IntoChat.Sandbox`.
   - MSIX: [MsixDistributionPackager.cs](../../../tools/IntoChat.Release/Distribution/MsixDistributionPackager.cs) references unstaged `Assets/*.png` icons, and `_release-clients.yaml` never uploads `*.msix`.
5. **Silent Desktop Data Loss on Restart:** On a fresh desktop `local` boot, `OsTopologyDefaults` disables `postgres:postgres`, `appsettings.json` sets no storage provider, and [SqliteOrleansStorageProvider.cs](../../../software/sqlite/sqlite/Internal/SqliteOrleansStorageProvider.cs) only auto-enables on iOS/Android — causing [RuntimeHostStorageConfiguration.cs](../../../os/IntoChat.Kernel/Hosting/RuntimeHostStorageConfiguration.cs) to silently fall back to `InMemoryOrleansStorageProvider`.
6. **Orphaned Day-0 Onboarding:** [OnboardingScreen.cs](../../../software/intochat/settings/Internal/Panes/OnboardingScreen.cs) (`app.onboarding`) has a complete hardware-tier + model picker + Ollama detection + Cloud BYOK flow, but is never opened by Flutter/shell on first launch.
7. **Framework & .NET 11 Hygiene Gaps:** Non-reentrant `Assistant` grain blocking `CancelTurnAsync` (forcing 15-minute Orleans RPC timeouts), unused `10.4.2-alpha.1` Orleans `DurableJobs`/`Journaling` packages + global `ORLEANSEXP001..005` suppressions, unguarded `OrleansSoftware.MapEndpoints` dashboard, hand-rolled `AnthropicMessagesSseChatClient` ignoring tools & multimodal `DataContent`, fake throwing `: VectorStore` subclass on `PgVectorHybridStore`, unimplemented Ollama claim in `CompositeEmbeddingGenerator`, 15+ pre-.NET-11 `(JsonTypeInfo<T>)GetTypeInfo(typeof(T))` casts, and broken `examples/` project paths.

---

## 2. Platform Readiness Scorecard (Current vs Target)

| Capability | Windows (`win-x64`) | Linux (`linux-x64`) | macOS (`osx-arm64`) |
| :--- | :--- | :--- | :--- |
| **GitHub Release CI (`release.yaml`)** | Broken (0s) → **Green** | Broken (0s) → **Green** | Broken (0s) → **Green** |
| **Canonical Auto-Updating Installer** | Velopack `IntoChat-Setup-win-x64.exe` (single producer) | Velopack `IntoChat-linux-x86_64.AppImage` (single producer) | Velopack `IntoChat-macos-arm64.pkg` + `.dmg` |
| **Secondary Packages (Non-Colliding)** | `.msix`, `.zip`, WinGet (`IntoChat.yaml`) | `.deb`, `.tar.gz` | `.tar.gz`, Homebrew (`intochat.rb`) |
| **RID-Scoped Delta Feed** | `releases.win-x64.json` + delta `.nupkg` | `releases.linux-x64.json` + delta `.nupkg` | `releases.osx-arm64.json` + delta `.nupkg` |
| **Runtime Auto-Update (Background + Autonomous Apply)** | **0% → 100% E2E Verified (Local + Live GitHub)** | **0% → 100% E2E Verified (WSL2 + Live GitHub)** | **0% → 100% CI Verified + `verify-macos-update.sh`** |
| **Desktop Durable Persistence (SQLite Default)** | InMemory → **SQLite (`~/.intochat/state/orleans.db`)** | InMemory → **SQLite (`~/.intochat/state/orleans.db`)** | InMemory → **SQLite (`~/.intochat/state/orleans.db`)** |
| **Day-0 Onboarding Sheet on First Boot** | Orphaned → **Auto-opened when `!Completed`** | Orphaned → **Auto-opened when `!Completed`** | Orphaned → **Auto-opened when `!Completed`** |

---

## 3. Execution Dependency DAG

```mermaid
flowchart TD
    P1["Phase 1: Runtime Auto-Update Engine\n(IntoChat.OS --mainExe + Velopack + IPC + Settings/Toast UI)"]
    P2["Phase 2: Packaging, CI Fix, SQLite Default & Onboarding\n(release.yaml + RID channels + Sandbox + SQLite + app.onboarding)"]
    P3["Phase 3: Framework & .NET 11 Hygiene\n(Orleans + MAF + MEAI + Anthropic SDK + GetTypeInfo<T> + Ratchets)"]
    P4["Phase 4: Local & WSL2 Verification\n(Build/Tests/AOT/Flutter + 0.99.1->0.99.2 Win & WSL2 Local Feed)"]
    P5["Phase 5: Live GitHub Release E2E\n(PR->master -> gh release N -> Install -> gh release N+1 -> Live Auto-Update)"]

    P1 --> P2
    P2 --> P4
    P3 --> P4
    P4 --> P5
```

---

## 4. Phase Index

| Phase | Document | Primary Scope | Hard Exit Gate |
| :---: | :--- | :--- | :--- |
| **1** | [phase-1-runtime-autoupdate.md](phase-1-runtime-autoupdate.md) | `IntoChat.OS` Velopack `--mainExe` launcher, `VelopackAppUpdater`, Kernel IPC, Settings/Tray/Toast UX | Unit + integration tests pass; `IntoChat.OS` publishes AOT with Velopack |
| **2** | [phase-2-packaging-persistence-onboarding.md](phase-2-packaging-persistence-onboarding.md) | `release.yaml` fix, RID channels, Sandbox staging, Inno/AppImage cleanup, WinGet/MSIX fix, SQLite desktop default, Day-0 Onboarding wiring, `verify-macos-update.sh` | Packaging unit tests + SQLite restart persistence test + Onboarding boot test pass |
| **3** | [phase-3-framework-hygiene.md](phase-3-framework-hygiene.md) | Orleans `[StatelessWorker]`/timeouts/alpha cleanup/auth filter, Anthropic SDK, `TurnPipeline` logging, `CompositeEmbeddingGenerator`, `PgVectorHybridStore`, `.NET 11` `GetTypeInfo<T>()`, `examples/`, ArchUnit ratchets | Full `IntoChat.slnx` Release build (0 warnings), ArchUnit + affected specs pass |
| **4** | [phase-4-local-and-wsl-verification.md](phase-4-local-and-wsl-verification.md) | Full build/AOT/Flutter gates + `0.99.1 → 0.99.2` local-feed E2E auto-update proof on Windows AND WSL2 Linux (`Ubuntu-24.04`) + live screenshot inspection | Verbatim `0.99.1 → 0.99.2` upgrade transcripts on Win & WSL2 with SQLite state intact |
| **5** | [phase-5-github-release-e2e-verification.md](phase-5-github-release-e2e-verification.md) | PR → `master` → `gh release create` Release `N` (all 3 platforms green) → real end-user install → `gh release create` Release `N+1` → live GitHub auto-update E2E on Windows & WSL2 Linux | Verbatim live GitHub `N → N+1` auto-update transcripts on Win & WSL2 + 3-platform CI green |
| **Run** | [GOAL_PROMPT.md](GOAL_PROMPT.md) | Standalone copy-paste `/goal` prompt (skip interview) | Autonomous execution of Phases 1–5 |
