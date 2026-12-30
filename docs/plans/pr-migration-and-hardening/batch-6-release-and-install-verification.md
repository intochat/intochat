# Batch 6 — Green CI, Superseded PR Cleanup, Release `v0.47.0` & Live Windows + Linux (WSL2) Install Verification

> **Goal:** Land all hardened batches on `master` with **100% green CI**, close **all 29 open Stitch PRs (`#1069`–`#1097`)** cleanly with full traceability (zero deferred PRs since `#1091` is included in Batch 5), publish **`v0.47.0`** across all 3 desktop platforms (`win-x64`, `linux-x64`, `osx-arm64`) plus container images and SLSA provenance, and run **live end-user install, upgrade (`v0.46.1 -> v0.47.0`), and uninstall verification on BOTH Windows (`win-x64`) AND Linux via WSL2 (`Ubuntu-24.04`, `linux-x64`)** with Postgres 18 (`pgrust`) durable state intact.
>
> **Approved Stage 6 Decisions:**
> 1. **Release Tag:** `v0.47.0` (live upgrade baseline `v0.46.1 -> v0.47.0`).
> 2. **WSL2 `.deb` Verification:** Attempt `sudo -n dpkg -i` / `sudo -n dpkg -r` when passwordless sudo is available, with automatic rootless fallback to `dpkg-deb -I` + `dpkg-deb -x` + `dpkg-deb -e` (`bash -n DEBIAN/prerm`) + extracted binary `--version == 0.47.0` when `sudo -n` requires a password.

---

## 1. Full Pre-PR Sequential Local Verification Gate

Run sequentially on Windows before pushing or opening the PR. Always pass `-p:UseSharedCompilation=false` on solution/publish builds to prevent MSBuild/`VBCSCompiler` file-locking on Windows. Record verbatim pass outputs for every command:

```powershell
# 1. Phase 0 static & hygiene gates
pwsh -NoProfile -File eng/verify-gates.ps1 -Phase 0 -SkipBuilds

# 2. Full solution Release build (TreatWarningsAsErrors=true)
dotnet build IntoChat.slnx -c Release -p:UseSharedCompilation=false

# 3. Architecture ratchets (mandatory)
dotnet test --project tests/IntoChat.Architecture.Tests.Unit/IntoChat.Architecture.Tests.Unit.csproj -c Release --no-build

# 4. Unit tier + colocated Software Specs tier (MTP)
dotnet test --solution IntoChat.slnx -c Release --no-build -p:IntoChatOSNightly=false -p:IntoChatOSOnlyTier=Unit
dotnet test --solution IntoChat.slnx -c Release --no-build -p:IntoChatOSNightly=false -p:IntoChatOSOnlyTier=Software

# 5. Native AOT & Ring-0 Supervisor publish checks
dotnet publish os/IntoChat.OS/IntoChat.OS.csproj -c Release -p:DebugType=none -p:UseSharedCompilation=false
dotnet publish os/IntoChat.Kernel/IntoChat.Kernel.csproj -c Release -r win-x64 -p:IntoChatOSAot=true -p:DebugType=none -p:UseSharedCompilation=false

# 6. Cross-repo Cloud parity (IntoChat.Sdk.Cloud / IntoChat.Sdk.Connectors / IntoChatOS:Software:* keys)
dotnet build E:\intochat\cloud\IntoChat.Cloud.slnx -c Release
dotnet test --project E:\intochat\cloud\tests\IntoChat.Cloud.Tests.Unit\IntoChat.Cloud.Tests.Unit.csproj -c Release --no-build

# 7. Flutter wire, design tokens, static analysis & widget tests
Push-Location ui
dart run tool/generate_wire.dart --verify
flutter analyze
flutter test
Pop-Location
```

**Stop Condition:** Do not push or open the PR if ANY command above exits non-zero or emits a warning.

---

## 2. PR -> Green CI -> Merge to `master` & Close All 29 Superseded PRs (`#1069`–`#1097`)

1. **Push & Open PR (never push directly to `master`):**
   ```powershell
   git push -u origin feat/pgrust-default-and-dynamic-ports
   gh pr create --repo intochat/intochat --base master --head feat/pgrust-default-and-dynamic-ports `
     --title "feat: Orleans 10 multi-silo, security hardening, performance, UI a11y, Cloud/Calendar & CI/CD optimizations" `
     --body "Consolidates and hardens all 30 assessed PRs (#1069-#1097, #1103) across Batches 0-6. See docs/plans/pr-migration-and-hardening/00-index.md."
   ```
2. **Watch CI Until 100% Green:**
   ```powershell
   $prNumber = (gh pr view --repo intochat/intochat --json number -q .number)
   gh pr checks $prNumber --repo intochat/intochat --watch
   ```
   - Required green checks: `lint-workflows` (`actionlint`), `dotnet-lint`, `build`, `test-unit`, `test-software`, `test-framework`, `test-integration-os`, `e2e-os`, `aot-kernel`, `package-dry-run`, `flutter`, `sovereign-os` (if triggered), and `ci` gate.
   - If ANY check fails, fix the root cause on the branch, re-run the affected local gate, push, and re-watch until 100% green.
3. **Merge PR to `master`:**
   ```powershell
   gh pr merge $prNumber --repo intochat/intochat --squash --delete-branch=false
   git checkout master
   git pull --ff-only origin master
   ```
4. **Close All 29 Open Stitch PRs (`#1069`–`#1097`) With Traceability Comments:**
   Every single PR in `#1069`–`#1097` is accounted for across Batches 0–5 (zero deferred PRs):
   ```powershell
   $prUrl = (gh pr view $prNumber --repo intochat/intochat --json url -q .url)
   $batchMap = @{
     1069 = 'Batch 0 (Installer & Updater Hardening)'
     1070 = 'Batch 0 (Installer & Updater Hardening)'
     1071 = 'Batch 0 (Installer & Updater Hardening)'
     1072 = 'Batch 0 (Installer & Updater Hardening)'
     1073 = 'Batch 0 (Installer & Updater Hardening)'
     1074 = 'Batch 4 (UI A11y & Tokenized Errors)'
     1075 = 'Batch 4 (UI A11y & Tokenized Errors)'
     1076 = 'Batch 1 (Security & Cleanup)'
     1077 = 'Batch 1 (Security & Cleanup)'
     1078 = 'Batch 1 (Security & Cleanup)'
     1079 = 'Batch 1 (Security & Cleanup)'
     1080 = 'Batch 3 (Chat UX & Reliability)'
     1081 = 'Batch 1 (Security & Cleanup)'
     1082 = 'Batch 2 (Performance & Concurrency)'
     1083 = 'Batch 3 (Chat UX & Reliability — retryFailedAction cherry-pick)'
     1084 = 'Batch 2 (Performance & Concurrency)'
     1085 = 'Batch 2 (Performance & Concurrency)'
     1086 = 'Batch 4 (UI A11y & Tokenized Errors)'
     1087 = 'Batch 2 (Performance & Concurrency)'
     1088 = 'Batch 4 (UI A11y & Tokenized Errors)'
     1089 = 'Batch 1 (Security & Cleanup)'
     1090 = 'Batch 5 (Cloud & Connectors)'
     1091 = 'Batch 5 (Cloud & Connectors — Google Calendar + MeetingArchiveImporter)'
     1092 = 'Batch 0 (CI & Release Hardening)'
     1093 = 'Batch 3 (Chat UX & Reliability)'
     1094 = 'Batch 4 (UI A11y & Tokenized Errors)'
     1095 = 'Batch 5 (Cloud & Connectors)'
     1096 = 'Batch 5 (Cloud & Connectors)'
     1097 = 'Batch 1 (Security & Cleanup)'
   }
   foreach ($id in ($batchMap.Keys | Sort-Object)) {
     $state = gh pr view $id --repo intochat/intochat --json state -q .state
     if ($state -eq 'OPEN') {
       $msg = "Superseded and gracefully migrated in $prUrl ($($batchMap[$id])) and shipping in release ``v0.47.0``."
       gh pr close $id --repo intochat/intochat --comment $msg
     }
   }
   ```

---

## 3. Publish GitHub Release `v0.47.0` & Verify 3-Platform Pipeline

1. **Create Release `v0.47.0` on `master`:**
   ```powershell
   gh release create v0.47.0 --repo intochat/intochat --target master `
     --title "IntoChat OS v0.47.0" --generate-notes
   ```
2. **Watch `.github/workflows/release.yaml` Until 100% Green:**
   ```powershell
   Start-Sleep -Seconds 10
   $runId = (gh run list --repo intochat/intochat --workflow release.yaml --limit 1 --json databaseId -q '.[0].databaseId')
   gh run watch $runId --repo intochat/intochat --exit-status
   ```
3. **Verify All Required Assets on GitHub Release `v0.47.0`:**
   ```powershell
   $assets = (gh release view v0.47.0 --repo intochat/intochat --json assets -q '.assets[].name')
   $assets | Sort-Object
   ```
   Confirm presence of:
   - **Windows (`win-x64`):** `IntoChat-Setup-win-x64.exe`, `IntoChat-Setup-0.47.0-win-x64.exe`, `releases.win-x64.json`, `RELEASES`, full + delta `.nupkg` (`0.46.1 -> 0.47.0`), `intochat-win-x64.zip`, `IntoChat-0.47.0-win-x64.msix`, `IntoChat.yaml`.
   - **Linux (`linux-x64`):** `IntoChat-linux-x86_64.AppImage`, `releases.linux-x64.json`, full + delta `.nupkg`, `intochat_amd64.deb`, `intochat-linux-x64.tar.gz`.
   - **macOS (`osx-arm64`):** `IntoChat-macos-arm64.dmg`, `IntoChat-macos-arm64.pkg`, `releases.osx-arm64.json`, full + delta `.nupkg`, `intochat-osx-arm64.tar.gz`, `intochat.rb`.
   - **Shared, Containers & Provenance:** `SHA256SUMS`, `SHA256SUMS.packages`, `kernel-bin.tar.gz`, `VERSION`, `latest.json`, `install.ps1`, `install.sh`, `release-manifest.json`.
4. **Verify Velopack Feed Delta Entries & SLSA Provenance:**
   ```powershell
   $tmpCheck = Join-Path $env:TEMP "intochat-rel-check-v0470"
   New-Item -ItemType Directory -Force -Path $tmpCheck | Out-Null
   gh release download v0.47.0 --repo intochat/intochat -D $tmpCheck `
     -p "releases.*.json" -p "SHA256SUMS" -p "SHA256SUMS.packages" -p "release-manifest.json"
   foreach ($feed in Get-ChildItem $tmpCheck -Filter "releases.*.json") {
     $json = Get-Content $feed.FullName -Raw | ConvertFrom-Json
     Write-Host "$($feed.Name): $($json.Assets.Count) assets (Version 0.47.0 present: $(($json.Assets | Where-Object { $_.Version -eq '0.47.0' }).Count))"
   }
   gh attestation verify (Join-Path $tmpCheck "SHA256SUMS") --repo intochat/intochat
   gh attestation verify (Join-Path $tmpCheck "release-manifest.json") --repo intochat/intochat
   ```

---

## 4. Mandatory Live Verification — Windows (`win-x64`)

> **CRITICAL ISOLATION & FIDELITY RULES:**
> - **NEVER** set `INTOCHAT_UPDATE_FEED_URL`. Updates MUST resolve against live GitHub Releases (`GithubSource`).
> - **ALWAYS** set **BOTH** `IntoChatOS__Home` AND `INTOCHAT_HOME` to isolated temp directories so the user's real `%USERPROFILE%\.intochat` is never touched.

### W1 — `install.ps1` Fresh Install & Clean Uninstall (`v0.47.0`)
1. Download `install.ps1` from GitHub Release `v0.47.0` into `$env:TEMP\intochat-w1-v0470`.
2. Set both `$env:IntoChatOS__Home` and `$env:INTOCHAT_HOME` to `$env:TEMP\intochat-w1-home`.
3. Run `pwsh -NoProfile -File install.ps1 -Version 0.47.0` (targeting isolated install dir).
4. Verify installed `IntoChat.OS.exe --version` outputs `0.47.0` and `--status` exits `0`.
5. Run `pwsh -NoProfile -File install.ps1 -Uninstall` and confirm binaries are removed while `secrets/` and `state/` inside the isolated home are preserved.

### W2 — Velopack `IntoChat-Setup-win-x64.exe` Fresh Install, Live Runtime, Visual Screenshot & Clean Uninstall
1. Download `IntoChat-Setup-win-x64.exe` + `SHA256SUMS` from GitHub Release `v0.47.0` and verify `Get-FileHash -Algorithm SHA256` matches `SHA256SUMS`.
2. Set both `$env:IntoChatOS__Home` and `$env:INTOCHAT_HOME` to `$env:TEMP\intochat-w2-home`.
3. Run `IntoChat-Setup-win-x64.exe --silent`.
4. Verify installed `IntoChat.OS.exe --version` == `0.47.0` and `--status` exits `0`.
5. Boot `IntoChat.OS.exe`, wait for Postgres 18 (`pgrust`) sidecar + `IntoChat.Kernel` `/health == 200`, and verify:
   - `GET /api/os/updates/status` reports `CurrentVersion: "0.47.0"` and `Phase: "UpToDate"`.
   - Capture an actual PNG screenshot of the live running `IntoChat` desktop window and visually inspect it with `read_file` to confirm Neuron-First UI rendering, layout geometry, and zero runtime errors.
   - Exercise one live screen/chat `view` + `act` roundtrip.
6. Run Velopack uninstall (`Update.exe --uninstall -s`), then assert:
   - Zero lingering `IntoChat.OS`, `IntoChat.Kernel`, `intochat_os_flutter`, or isolated `postgres` processes.
   - `HKCU\Software\Classes\intochat` URI scheme cleaned up.
   - `secrets/` and `state/` preserved in `$env:TEMP\intochat-w2-home`.

### W3 — Live Velopack Delta Upgrade (`v0.46.1 -> v0.47.0`) Preserving Postgres 18 State
1. Download `IntoChat-Setup-win-x64.exe` from GitHub Release `v0.46.1`.
2. Set both `$env:IntoChatOS__Home` and `$env:INTOCHAT_HOME` to `$env:TEMP\intochat-w3-upgrade-home` (zero `INTOCHAT_UPDATE_FEED_URL` override!).
3. Install `v0.46.1` silently, boot `IntoChat.OS.exe`, confirm `/health == 200` and `CurrentVersion == "0.46.1"`.
4. Persist a durable Postgres 18 marker (e.g., create a conversation or update a durable setting) and record its ID/value.
5. Call `POST /api/os/updates/check` -> confirm live GitHub Releases delta `.nupkg` is discovered and downloaded (`Phase: "ReadyToApply"`, target `0.47.0`).
6. Call `POST /api/os/updates/apply` with `{"restart":true}`.
7. Wait for relaunched `IntoChat.OS.exe` + `IntoChat.Kernel` `/health == 200`, and verify:
   - `GET /api/os/updates/status` reports `CurrentVersion: "0.47.0"`, `Phase: "UpToDate"`.
   - The durable Postgres 18 marker persisted under `v0.46.1` is still intact after upgrade.
8. Uninstall cleanly and stop all spawned processes.

---

## 5. Mandatory Live Verification — Linux via WSL2 (`Ubuntu-24.04`, `linux-x64`)

> **CRITICAL ISOLATION & FIDELITY RULES:**
> - **NEVER** set `INTOCHAT_UPDATE_FEED_URL`.
> - **ALWAYS** set **BOTH** `IntoChatOS__Home` AND `INTOCHAT_HOME` to isolated `/tmp/...` directories.
> - Pass `APPIMAGE_EXTRACT_AND_RUN=1` whenever `/dev/fuse` is absent inside WSL2.

### L1 — `install.sh` Fresh Install & Clean Uninstall (`v0.47.0`)
Inside `wsl -d Ubuntu-24.04`:
1. Download `install.sh` from GitHub Release `v0.47.0` into `/tmp/intochat-l1-v0470`.
2. Export `IntoChatOS__Home=/tmp/intochat-l1-home` and `INTOCHAT_HOME=/tmp/intochat-l1-home`.
3. Run `bash install.sh --version 0.47.0`, verify installed binary `--version == 0.47.0` and `--status` exits `0`.
4. Run `bash install.sh --uninstall`, confirm binaries are removed and `secrets/` + `state/` are preserved.

### L2 — AppImage Fresh `--headless` Boot + Live Upgrade (`v0.46.1 -> v0.47.0`)
Inside `wsl -d Ubuntu-24.04`:
1. **Fresh `v0.47.0`:** Download `IntoChat-linux-x86_64.AppImage` + `SHA256SUMS` from GitHub Release `v0.47.0`, verify `sha256sum -c`, `chmod +x`.
   - Run `APPIMAGE_EXTRACT_AND_RUN=1 ./IntoChat-linux-x86_64.AppImage --version` -> confirm `0.47.0`.
   - Boot `--headless` with `IntoChatOS__Home=/tmp/intochat-l2-home` and `INTOCHAT_HOME=/tmp/intochat-l2-home`.
   - Verify `pgrust` Postgres 18 sidecar + `IntoChat.Kernel` `/health == 200` + `GET /api/os/updates/status` (`CurrentVersion: "0.47.0"`, `Phase: "UpToDate"`).
   - Stop cleanly.
2. **Live Upgrade (`v0.46.1 -> v0.47.0`):** Download `v0.46.1` `IntoChat-linux-x86_64.AppImage` into a separate `/tmp/intochat-l2-upgrade` dir with isolated `IntoChatOS__Home` + `INTOCHAT_HOME` (zero `INTOCHAT_UPDATE_FEED_URL` override!).
   - Boot `--headless`, verify `0.46.1`, persist a durable Postgres 18 marker.
   - Trigger `POST /api/os/updates/check` -> confirm `ReadyToApply` (`0.47.0`) -> trigger `POST /api/os/updates/apply` (`{"restart":true}`).
   - Verify relaunched process reports `0.47.0` with Postgres 18 durable marker intact.

### L3 — Debian `.deb` Install & `prerm` Uninstall (`sudo -n` with Rootless `dpkg-deb -x` Fallback)
Inside `wsl -d Ubuntu-24.04`:
1. Download `intochat_amd64.deb` + `SHA256SUMS` from GitHub Release `v0.47.0` and verify `sha256sum -c`.
2. Execute the approved dual-path check:
   ```bash
   if sudo -n true 2>/dev/null; then
     sudo -n dpkg -i intochat_amd64.deb || sudo -n apt-get install -f -y
     /usr/bin/intochat --version | grep -F "0.47.0"
     sudo -n dpkg -r intochat
     echo "DEB_VERIFY_MODE=sudo-dpkg-full"
   else
     echo "DEB_VERIFY_MODE=rootless-dpkg-deb-fallback (sudo -n requires password)"
     rm -rf /tmp/intochat-deb-verify /tmp/intochat-deb-ctrl
     dpkg-deb -I intochat_amd64.deb
     dpkg-deb -x intochat_amd64.deb /tmp/intochat-deb-verify
     dpkg-deb -e intochat_amd64.deb /tmp/intochat-deb-ctrl
     [ -f /tmp/intochat-deb-ctrl/prerm ] && bash -n /tmp/intochat-deb-ctrl/prerm
     /tmp/intochat-deb-verify/usr/bin/intochat --version | grep -F "0.47.0"
     rm -rf /tmp/intochat-deb-verify /tmp/intochat-deb-ctrl
   fi
   ```
3. Record `DEB_VERIFY_MODE` and verbatim output in the final exit report.

---

## 6. macOS (`osx-arm64`) Release Integrity & Handoff

1. Confirm on GitHub Release `v0.47.0` that `IntoChat-macos-arm64.dmg`, `IntoChat-macos-arm64.pkg`, `releases.osx-arm64.json`, full + delta `.nupkg`, `intochat-osx-arm64.tar.gz`, and `intochat.rb` are all present and listed in `SHA256SUMS`.
2. Print the exact 1-command Mac verification handoff for the user:
   ```bash
   ./eng/verify-macos-update.sh v0.46.1 v0.47.0
   ```

---

## 7. Clean Teardown & Exit Evidence Checklist

1. Stop all spawned processes on Windows (`IntoChat.OS`, `IntoChat.Kernel`, `intochat_os_flutter`, isolated `postgres`) and WSL2 (`Ubuntu-24.04`).
2. Delete all temporary verification directories (`$env:TEMP\intochat-*` on Windows and `/tmp/intochat-*` in WSL2).
3. Report verbatim evidence for:
   - Merged PR URL + green CI run URL + 29 closed Stitch PRs (`#1069`–`#1097`).
   - `v0.47.0` Release URL + green `release.yaml` run URL + SLSA attestation pass.
   - Windows W1, W2 (including visual screenshot inspection), W3 (`v0.46.1 -> v0.47.0` with Postgres 18 state intact).
   - Linux WSL2 L1, L2 (`v0.46.1 -> v0.47.0` with Postgres 18 state intact), L3 (`DEB_VERIFY_MODE` + output).
   - macOS (`osx-arm64`) asset integrity + handoff command.
