# Batch 6 — Green CI, Superseded PR Cleanup, Release `v0.47.0` & Live Windows + Linux (WSL2) Install Verification

> **Goal:** Land all hardened batches on `master` with **100% green CI**, close all superseded Stitch PRs cleanly with traceability, publish **`v0.47.0`** across all 3 desktop platforms (`win-x64`, `linux-x64`, `osx-arm64`), and run **live end-user install, upgrade (`v0.46.1 -> v0.47.0`), and uninstall verification on BOTH Windows (`win-x64`) AND Linux via WSL2 (`Ubuntu-24.04`, `linux-x64`)** with Postgres 18 (`pgrust`) durable state intact!

---

## 1. Full Pre-PR Local Verification Gate

Run and record verbatim pass outputs:
```powershell
pwsh -NoProfile -File eng/verify-gates.ps1 -Phase 0 -SkipBuilds
dotnet build IntoChat.slnx -c Release -p:UseSharedCompilation=false
dotnet test --project tests/IntoChat.Architecture.Tests.Unit/IntoChat.Architecture.Tests.Unit.csproj -c Release --no-build
dotnet test --solution IntoChat.slnx -c Release --no-build -p:IntoChatOSNightly=false -p:IntoChatOSOnlyTier=Unit
dotnet publish os/IntoChat.OS/IntoChat.OS.csproj -c Release -p:DebugType=none -p:UseSharedCompilation=false
dotnet publish os/IntoChat.Kernel/IntoChat.Kernel.csproj -c Release -r win-x64 -p:IntoChatOSAot=true -p:DebugType=none -p:UseSharedCompilation=false
dotnet build E:\intochat\cloud\IntoChat.Cloud.slnx -c Release
dotnet test --project E:\intochat\cloud\tests\IntoChat.Cloud.Tests.Unit\IntoChat.Cloud.Tests.Unit.csproj -c Release --no-build
cd ui; dart run tool/generate_wire.dart --verify; flutter analyze; flutter test
```

---

## 2. PR -> Green CI -> Merge to `master` & Close Superseded PRs

1. Push `feat/pgrust-default-and-dynamic-ports` and open a PR to `master` (never push directly to `master`).
2. Watch all GitHub Actions checks (`lint-workflows` / `actionlint`, `dotnet`, `flutter`, `sovereign-os`, `aot-kernel`, `e2e-os`) via `gh pr checks <pr> --watch` until **100% green**. If any check fails, fix the root cause and re-verify.
3. Merge the PR to `master`.
4. Close all superseded Stitch PRs (`#1069`–`#1090`, `#1092`–`#1097`) with a concise traceability comment referencing the merged PR & `v0.47.0` (and leave `#1091` either closed-as-deferred or split per Batch 5 Tier 3).

---

## 3. Publish GitHub Release `v0.47.0` & Verify 3-Platform Pipeline

1. Cut `v0.47.0`:
   ```powershell
   gh release create v0.47.0 --repo intochat/intochat --target master --title "IntoChat OS v0.47.0" --generate-notes
   ```
2. Watch `.github/workflows/release.yaml` until completion:
   ```powershell
   gh run list --repo intochat/intochat --workflow release.yaml --limit 3
   gh run watch <run-id> --repo intochat/intochat --exit-status
   ```
3. Verify `publish-desktop` (fail-closed) succeeded across **all 3 desktop platforms** (`gh release view v0.47.0 --json assets --jq '.assets[].name'`):
   - **Windows (`win-x64`):** `IntoChat-Setup-win-x64.exe`, `IntoChat-Setup-0.47.0-win-x64.exe`, `releases.win-x64.json`, `RELEASES`, full + delta `.nupkg` (`0.46.1 -> 0.47.0`), `intochat-win-x64.zip`, `IntoChat-0.47.0-win-x64.msix`, `IntoChat.yaml`.
   - **Linux (`linux-x64`):** `IntoChat-linux-x86_64.AppImage`, `releases.linux-x64.json`, full + delta `.nupkg`, `intochat_amd64.deb`, `intochat-linux-x64.tar.gz`.
   - **macOS (`osx-arm64`):** `IntoChat-macos-arm64.dmg`, `IntoChat-macos-arm64.pkg`, `releases.osx-arm64.json`, full + delta `.nupkg`, `intochat-osx-arm64.tar.gz`, `intochat.rb`.
   - **Shared & Provenance:** `SHA256SUMS`, `SHA256SUMS.packages`, `kernel-bin.tar.gz`, `VERSION`, `latest.json`, `install.ps1`, `install.sh`, plus SLSA build provenance attestations (`gh attestation verify`).

---

## 4. Mandatory Live Install, Upgrade & Uninstall Verification — Windows (`win-x64`)

> **CRITICAL:** Do **NOT** set `INTOCHAT_UPDATE_FEED_URL`. Verify against live GitHub Releases (`GithubSource`).

1. **Fresh Install (`v0.47.0`):**
   - Download `IntoChat-Setup-win-x64.exe` + `SHA256SUMS` from GitHub Release `v0.47.0` and verify SHA-256 matches.
   - Install silently (`IntoChat-Setup-win-x64.exe --silent`) with isolated `INTOCHAT_HOME=$env:TEMP\intochat-rel-v0470-win`.
   - Verify `IntoChat.OS.exe --version` == `0.47.0` and `--status` exits 0.
   - Launch `IntoChat.OS.exe`, confirm Postgres 18 (`pgrust`) sidecar + `IntoChat.Kernel` `/health == 200`, confirm `GET /api/os/updates/status` reports `CurrentVersion: "0.47.0"`, `Phase: "UpToDate"`.
   - Capture and visually inspect a live screenshot (`read_file`) confirming Neuron-First shell + zero runtime errors.
2. **Live Upgrade (`v0.46.1 -> v0.47.0`):**
   - Install `v0.46.1` from GitHub Releases into an isolated `INTOCHAT_HOME`, persist durable state in Postgres 18, trigger `POST /api/os/updates/check`, confirm live GitHub delta `.nupkg` download (`ReadyToApply`), trigger `POST /api/os/updates/apply` (`restart: true`), and verify relaunched app reports **`0.47.0`** with Postgres 18 state intact.
3. **Clean Uninstall:**
   - Run Velopack uninstall / `install.ps1 -Uninstall`, verify zero lingering `IntoChat.OS` / `IntoChat.Kernel` / `intochat_os_flutter` / `postgres` processes, `HKCU\Software\Classes\intochat` cleaned up, and `secrets/` + `state/` preserved.

---

## 5. Mandatory Live Install, Upgrade & Uninstall Verification — Linux via WSL2 (`Ubuntu-24.04`, `linux-x64`)

1. **AppImage Fresh Install & Live Boot (`v0.47.0`):**
   - Inside `wsl -d Ubuntu-24.04`, download `IntoChat-linux-x86_64.AppImage` + `SHA256SUMS` from GitHub Release `v0.47.0`, verify SHA-256, `chmod +x`.
   - Run `--version` == `0.47.0` (with `APPIMAGE_EXTRACT_AND_RUN=1` if FUSE is absent in WSL2).
   - Boot `--headless` with `INTOCHAT_HOME=/tmp/intochat-rel-v0470-linux`, verify `pgrust`/Postgres 18 + `IntoChat.Kernel` `/health == 200`, and verify `GET /api/os/updates/status` == `0.47.0` / `UpToDate`.
2. **Debian `.deb` Install & `prerm` Uninstall (`v0.47.0`):**
   - Download `intochat_amd64.deb` from GitHub Release `v0.47.0`, verify SHA-256, install in WSL2 `Ubuntu-24.04` (`sudo dpkg -i intochat_amd64.deb && sudo apt-get install -f -y`), verify `/usr/bin/intochat --version` == `0.47.0`, then remove (`sudo dpkg -r intochat`) verifying `DEBIAN/prerm` stops processes cleanly and preserves `~/.intochat/secrets` & `state`.
3. **Live AppImage Upgrade (`v0.46.1 -> v0.47.0`):**
   - Download `v0.46.1` AppImage in WSL2, persist durable state, trigger live GitHub update check/apply (zero `INTOCHAT_UPDATE_FEED_URL` override), verify transition to **`0.47.0`** with state intact.
4. **Teardown:** Stop all spawned processes and delete temporary test directories on both Windows and WSL2.

---

## 6. macOS (`osx-arm64`) CI Integrity & Handoff

- Verify `releases.osx-arm64.json`, `.dmg`, `.pkg`, delta `.nupkg`, and `intochat.rb` SHA-256 on GitHub Release `v0.47.0`.
- Print the exact 1-command Mac verification command:
  ```bash
  ./eng/verify-macos-update.sh v0.46.1 v0.47.0
  ```
