# Phase 5 — True End-User GitHub Releases E2E Verification (`Release N → Release N+1`)

> **Goal:** Prove the **real production end-user experience** against live GitHub Releases (`https://github.com/intochat/intochat/releases`) with **ZERO** local feed overrides (`INTOCHAT_UPDATE_FEED_URL` unset). Trigger `.github/workflows/release.yaml` via `gh release create` for `Release N`, verify all 3 desktop platform installers are produced, install `Release N` on Windows and WSL2 Linux directly from GitHub, cut `Release N+1`, and verify the running `Release N` apps automatically detect, download, propose, and apply `Release N+1` directly from GitHub!

---

## 1. Pre-Flight: Land Changes on `master` Cleanly

1. Check `git status` — preserve any unrelated user work-in-progress carefully (commit only our scoped changes on a feature branch, open a PR to `master` per `AGENTS.md`, wait for `ci.yaml` to go green, and merge to `master`).
2. Confirm latest existing tag (`git tag --sort=-v:refname | Select-Object -First 5`; currently `v0.44.1`).
3. Choose the next two consecutive SemVer release tags:
   - **`Release N`**: e.g., `v0.45.0`
   - **`Release N+1`**: e.g., `v0.45.1`

---

## 2. Publish `Release N` via `gh` CLI & Verify All 3 Desktop Platforms

1. Create `Release N` on `intochat/intochat`:
   ```powershell
   gh release create v0.45.0 --repo intochat/intochat --target master --title "v0.45.0" --generate-notes
   ```
2. Monitor the triggered `.github/workflows/release.yaml` run until completion:
   ```powershell
   gh run list --repo intochat/intochat --workflow release.yaml --limit 3
   gh run watch <run-id> --repo intochat/intochat --exit-status
   ```
3. **Mandatory 3-Platform Asset Verification (`gh release view v0.45.0 --json assets --jq '.assets[].name'`):**
   - **Windows (`win-x64`):** `IntoChat-Setup-win-x64.exe`, `IntoChat-Setup-0.45.0-win-x64.exe`, `releases.win-x64.json`, `*-full.nupkg`, `intochat-win-x64.zip`, `IntoChat-0.45.0-win-x64.msix`, `IntoChat.yaml`.
   - **Linux (`linux-x64`):** `IntoChat-linux-x86_64.AppImage`, `releases.linux-x64.json`, `*-full.nupkg`, `intochat_amd64.deb`, `intochat-linux-x64.tar.gz`.
   - **macOS (`osx-arm64`):** `IntoChat-macos-arm64.dmg`, `IntoChat-macos-arm64.pkg`, `releases.osx-arm64.json`, `*-full.nupkg`, `intochat-osx-arm64.tar.gz`, `intochat.rb`.
   - **Shared:** `SHA256SUMS`, `VERSION`, `latest.json`, `install.ps1`, `install.sh`.
4. If any platform job fails, **do not proceed** — inspect logs via `gh run view <run-id> --log-failed`, fix the root cause on `master`, and re-release cleanly.

---

## 3. End-User Install of `Release N` Directly from GitHub (Windows + WSL2 Linux)

> **CRITICAL:** Do **NOT** set `INTOCHAT_UPDATE_FEED_URL`. Both installations MUST use the production `GithubSource("https://github.com/intochat/intochat")`.

### 3.1 Windows (`win-x64`)
1. Download `IntoChat-Setup-win-x64.exe` directly from `https://github.com/intochat/intochat/releases/download/v0.45.0/IntoChat-Setup-win-x64.exe` (and verify SHA-256 against `SHA256SUMS`).
2. Run `IntoChat-Setup-win-x64.exe --silent` with an isolated `INTOCHAT_HOME` (`$env:TEMP\intochat-gh-e2e-win`).
3. Launch installed IntoChat OS:
   - Assert `IntoChat.OS.exe --version` == `0.45.0`.
   - Assert Day-0 `app.onboarding` sheet appears on fresh boot; persist a test setting/state into SQLite (`$env:TEMP\intochat-gh-e2e-win\state\orleans.db`).
   - Assert `GET /api/os/updates/status` queries live GitHub Releases and returns `CurrentVersion: "0.45.0"`, `Phase: "UpToDate"`.

### 3.2 Linux via WSL2 (`Ubuntu-24.04`, `linux-x64`)
1. Inside `wsl -d Ubuntu-24.04`, download `IntoChat-linux-x86_64.AppImage` directly from `https://github.com/intochat/intochat/releases/download/v0.45.0/IntoChat-linux-x86_64.AppImage` into `~/Applications/IntoChat-e2e.AppImage` (`chmod +x`) and verify SHA-256.
2. Launch with `INTOCHAT_HOME=/tmp/intochat-gh-e2e-linux/home` and `--headless` (plus `APPIMAGE_EXTRACT_AND_RUN=1` if FUSE is absent in WSL2):
   - Assert `--version` == `0.45.0`.
   - Assert SQLite DB `/tmp/intochat-gh-e2e-linux/home/state/orleans.db` persists test state.
   - Assert `GET /api/os/updates/status` queries live GitHub Releases and returns `CurrentVersion: "0.45.0"`, `Phase: "UpToDate"`.

---

## 4. Publish `Release N+1` via `gh` CLI & Verify Delta Feeds on GitHub

1. Push a minimal clean commit to `master` (e.g., release note / version marker) and create `Release N+1`:
   ```powershell
   gh release create v0.45.1 --repo intochat/intochat --target master --title "v0.45.1" --generate-notes
   ```
2. Monitor `release.yaml` via `gh run watch <run-id> --exit-status` until **all 3 desktop platforms** (`win-x64`, `linux-x64`, `osx-arm64`) succeed.
3. Verify on GitHub Release `v0.45.1` (`gh release view v0.45.1 --json assets`):
   - `releases.win-x64.json`, `releases.linux-x64.json`, and `releases.osx-arm64.json` all advertise `0.45.1`.
   - **Delta `.nupkg` files** exist for all 3 platforms (`0.45.0 → 0.45.1`).

---

## 5. End-User Live GitHub Auto-Update Proof (`0.45.0 → 0.45.1`)

### 5.1 Windows (`win-x64`) — Live GitHub Update
1. On the running `0.45.0` Windows installation (zero manual downloads!):
   - Wait for the background updater poll (or click **Check for Updates** / `POST /api/os/updates/check`).
   - **Assert:** Updater queries live GitHub Releases, detects `0.45.1`, **automatically downloads** the real GitHub delta `.nupkg` (`Downloading` → `ReadyToApply`), and surfaces the UI update proposal (*"Update v0.45.1 ready — Restart to Update"*).
   - Capture & visually inspect a screenshot (`passenger:app_screenshot` + `read_file`) showing the live update proposal in Settings/UI.
   - Trigger **Restart to Update** (`POST /api/os/updates/apply` with `{ "restart": true }`) → confirm clean drain, Velopack delta swap, and automatic relaunch.
   - **Assert:** Relaunched app reports **`0.45.1`**, `Phase: "UpToDate"`, AND the SQLite state written under `0.45.0` is **100% intact**!
   - Capture & inspect post-update screenshot showing `v0.45.1`.

### 5.2 Linux WSL2 (`linux-x64`) — Live GitHub Update
1. On the running `0.45.0` WSL2 AppImage (zero manual downloads!):
   - Trigger/wait for live GitHub check → **Assert:** detects `0.45.1`, automatically downloads the real GitHub Linux delta `.nupkg` (`ReadyToApply`).
   - Trigger autonomous apply + restart → **Assert:** `~/Applications/IntoChat-e2e.AppImage` atomically updates to **`0.45.1`**, relaunches cleanly, and preserves SQLite state from `0.45.0`!

### 5.3 macOS (`osx-arm64`) — CI Integrity + Tomorrow's 1-Command Check
- Download and inspect `releases.osx-arm64.json` from GitHub Release `v0.45.1` to confirm both `0.45.1` full and delta entries are valid and non-empty.
- Output the exact command to run on Mac tomorrow:
  ```bash
  ./eng/verify-macos-update.sh v0.45.0 v0.45.1
  ```

---

## 6. Clean Teardown & Safety Guardrails

- Stop all local test processes and remove temporary test install directories (`$env:TEMP\intochat-gh-e2e-win`, `/tmp/intochat-gh-e2e-linux`, `~/Applications/IntoChat-e2e.AppImage`).
- Never leave a failed release marked `Latest` on GitHub.

---

## 7. Success Criteria (Phase 5)

- [ ] `Release N` (`v0.45.0`) and `Release N+1` (`v0.45.1`) both built and uploaded **all 3 desktop platform installers + RID-scoped Velopack feeds + delta `.nupkg`** via `.github/workflows/release.yaml` with 0 failures.
- [ ] Windows end-user install of `Release N` from GitHub automatically detected, downloaded, proposed, and applied `Release N+1` from live GitHub Releases, relaunching as `Release N+1` with SQLite state intact.
- [ ] WSL2 Linux end-user AppImage of `Release N` from GitHub automatically detected, downloaded, and applied `Release N+1` from live GitHub Releases, relaunching as `Release N+1` with SQLite state intact.
- [ ] macOS `Release N` and `Release N+1` `.pkg`/`.dmg`/`releases.osx-arm64.json`/delta `.nupkg` verified on GitHub, with `eng/verify-macos-update.sh` ready for tomorrow.
