# Phase 4 — Local & WSL2 Pre-Release Verification (Build, AOT, Flutter, Windows & Linux Auto-Update Dry-Run)

> **Goal:** Prove every single build gate, AOT publish, Flutter check, and **real `0.99.1 → 0.99.2` Velopack delta auto-update** locally on **Windows (`win-x64`)** and **Linux via WSL2 (`Ubuntu-24.04`, `linux-x64`)** *before* cutting live GitHub Releases in Phase 5.

---

## 1. Static, Build, Test, AOT & Flutter Gates

Run all of the following after completing Phases 1–3 and record verbatim pass/fail counts:

```powershell
# 1. Full Release build (TreatWarningsAsErrors=true)
dotnet build IntoChat.slnx -c Release

# 2. Architecture ratchets
dotnet test --project tests/IntoChat.Architecture.Tests.Unit/IntoChat.Architecture.Tests.Unit.csproj -c Release

# 3. Affected unit & software test suites
dotnet test --project tests/IntoChat.Tests.Unit/IntoChat.Tests.Unit.csproj -c Release
dotnet test --project software/intochat/settings/IntoChat.Software.Settings.csproj -c Release
dotnet test --project software/intochat/assistant/IntoChat.Software.Assistant.csproj -c Release
dotnet test --project software/intochat/memory/IntoChat.Software.Memory.csproj -c Release
dotnet test --project software/sqlite/sqlite/Sqlite.Software.Sqlite.csproj -c Release
dotnet test --project software/microsoft/orleans/Microsoft.Software.Orleans.csproj -c Release

# 4. Native AOT publish checks
dotnet publish os/IntoChat.Kernel/IntoChat.Kernel.csproj -c Release -p:IntoChatOSAot=true
dotnet publish os/IntoChat.OS/IntoChat.OS.csproj -c Release -p:IntoChatOSAot=true

# 5. Flutter wire, static analysis & widget tests
Set-Location ui
dart run tool/generate_wire.dart --verify
flutter analyze
flutter test
Set-Location ..

# 6. Cross-repo Cloud parity (if E:\intochat\cloud exists)
if (Test-Path E:\intochat\cloud\IntoChat.Cloud.slnx) {
    dotnet build E:\intochat\cloud\IntoChat.Cloud.slnx -c Release
    dotnet test --project E:\intochat\cloud\tests\IntoChat.Cloud.Tests.Unit\IntoChat.Cloud.Tests.Unit.csproj -c Release
}
```

---

## 2. Windows (`win-x64`) Local-Feed Auto-Update E2E Proof (`0.99.1 → 0.99.2`)

1. **Pack `0.99.1` and `0.99.2` into a shared feed directory** (`artifacts/e2e-feed/win-x64`):
   ```powershell
   $feed = "e:\intochat\intochat\artifacts\e2e-feed\win-x64"
   if (Test-Path $feed) { Remove-Item $feed -Recurse -Force }

   dotnet tool run aspire -- do package-desktop --apphost tools/IntoChat.Aspire/IntoChat.Aspire.csproj --non-interactive --nologo -- --Release:Platform=win-x64 --Release:Version=0.99.1 --Release:OutputDir=$feed
   dotnet tool run aspire -- do package-desktop --apphost tools/IntoChat.Aspire/IntoChat.Aspire.csproj --non-interactive --nologo -- --Release:Platform=win-x64 --Release:Version=0.99.2 --Release:OutputDir=$feed
   ```
   - **Assert:** `$feed` contains `releases.win-x64.json`, `IntoChat-Setup-0.99.1-win-x64.exe`, `IntoChat-Setup-0.99.2-win-x64.exe`, full `.nupkg`, AND a **delta `.nupkg`** for `0.99.2`.
   - **Assert:** `winget/IntoChat.yaml` SHA-256 matches `(Get-FileHash IntoChat-Setup-0.99.2-win-x64.exe -Algorithm SHA256).Hash`.
2. **Serve `$feed` over loopback HTTP** (e.g., `http://127.0.0.1:18991/`).
3. **Install `0.99.1` silently** (`IntoChat-Setup-0.99.1-win-x64.exe --silent`) using an isolated `INTOCHAT_HOME` (`$env:TEMP\intochat-e2e-win-home`).
4. **Launch installed `0.99.1`** with `INTOCHAT_UPDATE_FEED_URL=http://127.0.0.1:18991/` and `INTOCHAT_UPDATE_CHECK_DELAY_MS=1000`:
   - Confirm `IntoChat.OS.exe --version` reports `0.99.1`.
   - Confirm SQLite database `$env:TEMP\intochat-e2e-win-home\state\orleans.db` is created and persists a test setting/onboarding state.
   - Confirm `/api/os/updates/status` automatically transitions: `Checking` → `Downloading` → `ReadyToApply` (`AvailableVersion: "0.99.2"`, `ApplyOnExitArmed: true`).
   - Capture & inspect a live desktop screenshot (`passenger:app_screenshot` + `read_file`) verifying the UI renders cleanly (Onboarding sheet / Settings Updates section).
   - Trigger `POST /api/os/updates/apply` with `{ "restart": true }` → confirm graceful Kernel drain, Velopack delta apply, and automatic relaunch reporting **`0.99.2`** with SQLite state intact.
5. **Clean teardown:** Stop all test processes, uninstall test app, and remove `$env:TEMP\intochat-e2e-win-home` and `artifacts/e2e-feed`.

---

## 3. Linux WSL2 (`Ubuntu-24.04`, `linux-x64`) Local-Feed Auto-Update E2E Proof (`0.99.1 → 0.99.2`)

1. **Check WSL2 toolchain** (`wsl -d Ubuntu-24.04`):
   - Verify `dotnet --list-sdks` (install `.NET 11` locally into `~/.dotnet` via official `dotnet-install.sh` if missing), `dotnet tool restore` (`vpk` + `aspire`), `dpkg-deb`, and `fuse`/`libfuse2` (or use `APPIMAGE_EXTRACT_AND_RUN=1` if FUSE is unavailable in WSL2).
   - Note whether Flutter Linux SDK is present in WSL2; if not, pass `--Release:SkipFlutter=true` for the WSL2 local dry-run (CI in Phase 5 builds the full Flutter Linux desktop AppImage on `ubuntu-latest`!).
2. **Pack `0.99.1` and `0.99.2`** inside WSL2 into `/tmp/intochat-e2e-feed/linux-x64`:
   - **Assert:** `releases.linux-x64.json`, `IntoChat-linux-x86_64.AppImage`, `intochat_0.99.2_amd64.deb`, full `.nupkg`, and **delta `.nupkg`** exist.
   - **Assert:** `dpkg-deb --info` and `dpkg-deb --contents` on the `.deb` show `/usr/lib/intochat-os/IntoChat.OS`, `os/IntoChat.Kernel`, and `unithost/IntoChat.Sandbox`.
3. **Run live `0.99.1 → 0.99.2` AppImage auto-update inside WSL2:**
   - Copy `0.99.1` AppImage to `/tmp/intochat-e2e-linux/IntoChat.AppImage` (`chmod +x`), serve `/tmp/intochat-e2e-feed/linux-x64` via `python3 -m http.server 18992`.
   - Launch with `INTOCHAT_HOME=/tmp/intochat-e2e-linux/home`, `INTOCHAT_UPDATE_FEED_URL=http://127.0.0.1:18992/`, `INTOCHAT_UPDATE_CHECK_DELAY_MS=1000`, `--headless`:
     - Confirm version `0.99.1` and SQLite state file `/tmp/intochat-e2e-linux/home/state/orleans.db`.
     - Confirm automatic background download of `0.99.2` delta (`ReadyToApply`).
     - Trigger `POST /api/os/updates/apply` → confirm AppImage swaps atomically and relaunches reporting **`0.99.2`** with SQLite state intact.
4. **Clean teardown:** Stop WSL HTTP server and test processes, delete `/tmp/intochat-e2e-*`.

---

## 4. Success Criteria (Phase 4)

- [ ] All build, ArchUnit, unit/software, Native AOT, and Flutter gates pass with 0 warnings / 0 failures.
- [ ] Windows `0.99.1 → 0.99.2` local-feed E2E succeeds with delta `.nupkg`, SQLite persistence, and live screenshot verified.
- [ ] WSL2 Linux `0.99.1 → 0.99.2` local-feed AppImage E2E succeeds with delta `.nupkg`, SQLite persistence, and `.deb` verified.
