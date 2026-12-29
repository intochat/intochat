# Phase 2 — Packaging Pipeline, GitHub Release CI Fix, Desktop SQLite Default & Day-0 Onboarding

> **Goal:** Make `.github/workflows/release.yaml` build and publish clean, non-colliding, auto-updating installers for **all 3 desktop platforms (Windows, Linux, macOS)**, fix desktop default persistence so grain state survives restarts/updates, and wire Day-0 `OnboardingScreen` on first boot.

---

## 1. Fix GitHub Release Workflow (`.github/workflows/release.yaml` & `_release-clients.yaml`)

### 1.1 Fix the 0-Second Graph Failure in `.github/workflows/release.yaml`
- **Root Cause:** `publish-sovereign-os` declares `needs: [gate, build-and-verify-sovereign-os]`, but `build-and-verify-sovereign-os` is not defined in `release.yaml`, causing GitHub Actions to reject the workflow in `0s` on every trigger.
- **Fix:** Either add the `build-and-verify-sovereign-os` reusable workflow call (`uses: ./.github/workflows/_ci-sovereign-os.yaml`) gated appropriately, or decouple `publish-sovereign-os` so `release.yaml` validates cleanly and runs `gate` → `containers`, `packages`, `clients`, `deploy-cloud` without failing.
- **Verify:** Validate YAML syntax and confirm `gh workflow view release.yaml` + a real PR/push passes with zero workflow graph errors.

### 1.2 Ensure Complete 3-Platform Asset Upload in `.github/workflows/_release-clients.yaml`
- Confirm matrix builds `win-x64`, `linux-x64`, `osx-arm64` (plus mobile `android`, `ios`).
- Add `bundles/*.msix` to the `assets=(...)` array in `publish-client-assets`.
- Ensure `bundles/releases.*.json`, `bundles/assets.*.json`, `bundles/*.nupkg`, `bundles/*.exe`, `bundles/*.pkg`, `bundles/*.dmg`, `bundles/*.AppImage`, `bundles/*.deb`, `bundles/*.zip`, `bundles/*.tar.gz`, `SHA256SUMS`, `VERSION`, `latest.json`, `IntoChat.yaml`, `intochat.rb`, `install.ps1`, `install.sh` are all uploaded with `--clobber`.

---

## 2. Packaging & Installer Consolidation (`tools/IntoChat.Release/`)

### 2.1 RID-Scoped Velopack Channels (`ClientPlatformTargets.cs`)
```csharp
// OLD — win-x64 & win-arm64 collide on releases.win.json
public static string VelopackChannel(this ClientPlatform platform)
{
    if (platform.IsWindowsDesktop()) { return "win"; }
    if (platform.IsLinuxDesktop()) { return "linux"; }
    if (platform.IsMacOsDesktop()) { return "osx"; }
    ...
}

// NEW — RID-scoped channels prevent multi-arch feed overwrites
public static string VelopackChannel(this ClientPlatform platform) => platform switch
{
    ClientPlatform.WinX64 or ClientPlatform.WinArm64
    or ClientPlatform.LinuxX64 or ClientPlatform.LinuxArm64
    or ClientPlatform.OsxArm64 or ClientPlatform.OsxX64 => platform.ToToken(),
    _ => throw new InvalidOperationException($"Platform '{platform}' is not a Velopack desktop target."),
};
```
Update `tests/IntoChat.Tests.Unit/Contexts/Release/MacOsBundleVelopackAndUnifiedUpdateFacts.cs` to assert RID-scoped channels.

### 2.2 Fix `OsBundleStage.cs` & `OsBundleLaunchers.cs`
- Publish **all three** OS binaries cleanly with `-p:IntoChatOSVersion=<options.Stamp.Version>`:
  1. `os/IntoChat.OS/IntoChat.OS.csproj` → bundle root (Windows/Linux `--mainExe`) or `Contents/MacOS` / launcher slot on macOS.
  2. `os/IntoChat.Kernel/IntoChat.Kernel.csproj` → `layout.KernelDir` (`os/`).
  3. `os/IntoChat.Sandbox/IntoChat.Sandbox.csproj` → `layout.UnitHostDir` (`unithost/`) — **fixes the bug where `IntoChat.OS` was published into `unithost/` instead of `IntoChat.Sandbox`**.
- Update `DesktopDistributionPackager.ResolveVelopackPackTarget`:
  - Windows: `(bundleDir, "IntoChat.OS.exe")`
  - Linux: `(bundleDir, "IntoChat.OS")`
  - macOS: `(appDir, ResolveMacMainExecutable(appDir))` (aligned with `IntoChat.OS` launcher inside `IntoChat OS.app`).
- Update `OsBundleLaunchers.cs`: root shims (`intochat.cmd` / `intochat`) invoke `IntoChat.OS[.exe]`.

### 2.3 Delete Colliding Legacy Packagers & Fix WinGet / MSIX / Install Scripts
- **Delete** `eng/release/inno/IntoChatSetup.iss` and `eng/release/linux/build-appimage.sh`.
- **Remove** `TryBuildInnoInstallerAsync` and `TryBuildLinuxAppImageAsync` from [DesktopDistributionPackager.PlatformSigners.cs](../../../tools/IntoChat.Release/Distribution/DesktopDistributionPackager.PlatformSigners.cs) (and `BuildInnoSetupArguments` from `DesktopDistributionPackager.cs`). Velopack is now the **single** authoritative producer of `IntoChat-Setup-{rid}.exe` and `IntoChat-linux-{arch}.AppImage`, while `.deb`, `.msix`, `.dmg`, `.zip`, and `.tar.gz` remain clean non-colliding outputs.
- **Fix WinGet ([DistributionAliases.cs](../../../tools/IntoChat.Release/Distribution/DistributionAliases.cs) & [eng/release/winget/IntoChat.yaml](../../../eng/release/winget/IntoChat.yaml))**:
  - Compute `setupSha = ComputeSha256(versionedSetup)` and pass `(shaToken, setupSha)` — **not** `zipSha`!
  - Set `InstallerType: exe` and Velopack silent switches (`Silent: --silent`, `SilentWithProgress: --silent`).
- **Fix MSIX ([MsixDistributionPackager.cs](../../../tools/IntoChat.Release/Distribution/MsixDistributionPackager.cs))**:
  - Stage `Assets\StoreLogo.png`, `Assets\Square150x150Logo.png`, `Assets\Square44x44Logo.png` from `ui/web/icons/Icon-512.png` (or repo assets) into `bundleDir\Assets\` before running `makeappx.exe`.
  - Default `mainExecutable` to `"IntoChat.OS.exe"`.
- **Update [eng/install/install.ps1](../../../eng/install/install.ps1) & [eng/install/install.sh](../../../eng/install/install.sh)**:
  - In `install.ps1 -UseSetupExe`, pass Velopack `--silent` instead of Inno `/VERYSILENT /DIR=...`.
  - Ensure GitHub Releases (`https://github.com/intochat/intochat/releases/latest/download/...`) is supported cleanly as default or fallback when `releases.intochat.io` is not configured.

---

## 3. Fix Desktop Default Persistence (`SqliteOrleansStorageProvider.cs`)

- **Root Cause:** On a clean desktop install (`IntoChatOS:Topology = "local"`), `OsTopologyDefaults` disables `postgres:postgres`, `appsettings.json` sets no `IntoChatOS:Storage:Provider`, and `SqliteOrleansStorageProvider.CanConfigure` only returns `true` on iOS/Android → silent fallback to `InMemoryOrleansStorageProvider` (all state lost on restart/update!).
- **Fix ([software/sqlite/sqlite/Internal/SqliteOrleansStorageProvider.cs](../../../software/sqlite/sqlite/Internal/SqliteOrleansStorageProvider.cs)):**
  ```csharp
  if (OperatingSystem.IsIOS() || OperatingSystem.IsAndroid())
  {
      return true;
  }

  var explicitProvider = configuration["IntoChatOS:Storage:Provider"];
  if (string.Equals(explicitProvider, "sqlite", StringComparison.OrdinalIgnoreCase))
  {
      return true;
  }

  if (!string.IsNullOrWhiteSpace(explicitProvider))
  {
      return false;
  }

  return !string.IsNullOrWhiteSpace(configuration["IntoChatOS:Software:sqlite:sqlite:DatabasePath"])
      || string.IsNullOrWhiteSpace(configuration["IntoChatOS:Topology"])
      || string.Equals(configuration["IntoChatOS:Topology"], "local", StringComparison.OrdinalIgnoreCase)
      || string.Equals(configuration["IntoChatOS:Topology"], "sovereign", StringComparison.OrdinalIgnoreCase);
  ```
- **Test:** Add a unit/integration test proving that with default desktop `appsettings.json` (no explicit `Storage:Provider`), `RuntimeHostStorageConfiguration` selects `SqliteOrleansStorageProvider` (`~/.intochat/state/orleans.db`), and grain state persists across silo restart.

---

## 4. Wire Day-0 `OnboardingScreen` on First Boot

- **Backend ([software/intochat/ui/Internal/Shell/Shared/AppUiEndpoints.Projection.cs](../../../software/intochat/ui/Internal/Shell/Shared/AppUiEndpoints.Projection.cs)):**
  - Read `IOnboardingScreen` state (or lightweight completion flag) and include `"onboardingRequired": true|false` in the desktop projection JSON (`UiShellJsonContext`).
- **Flutter Shell ([ui/lib/shell/intochat_app.dart](../../../ui/lib/shell/intochat_app.dart) & `kernel_client.dart`):**
  - Parse `onboardingRequired` from `fetchDesktopProjection()`.
  - When `onboardingRequired == true` and `_windowApp == null && !_isOrb && !_isConsole && !_isTray`, automatically open `app.onboarding` via `_openApp('onboarding')` so first-time users see hardware detection + curated local model picker / existing Ollama detection / Cloud BYOK setup immediately.

---

## 5. Create macOS Verification Script (`eng/verify-macos-update.sh`)

Create a self-contained, executable (LF line endings) script `eng/verify-macos-update.sh` that takes `<tagN> <tagN+1>` (e.g., `v0.45.0 v0.45.1`), downloads `IntoChat-macos-arm64.pkg` from GitHub Release `<tagN>`, verifies SHA-256 against `SHA256SUMS`, installs/launches `IntoChat OS.app`, confirms version `<verN>` + live GitHub update detection of `<verN+1>` + delta download + apply-and-restart to `<verN+1>`, so macOS verification tomorrow is a single command.

---

## 6. Success Criteria (Phase 2)

- [ ] `.github/workflows/release.yaml` has zero broken `needs:` references and passes workflow validation.
- [ ] `VelopackChannel()` returns RID-scoped channels; `MacOsBundleVelopackAndUnifiedUpdateFacts` updated and green.
- [ ] `OsBundleStage` stages `IntoChat.OS`, `IntoChat.Kernel`, and `IntoChat.Sandbox` with exact `IntoChatOSVersion` stamping.
- [ ] `eng/release/inno/IntoChatSetup.iss` and `eng/release/linux/build-appimage.sh` are deleted; `IntoChat.yaml` stamps the actual `.exe` SHA-256.
- [ ] Clean desktop boot defaults to SQLite (`~/.intochat/state/orleans.db`), verified by automated restart-persistence test.
- [ ] Fresh desktop boot with `!OnboardingState.Completed` automatically opens `app.onboarding` sheet.
- [ ] `eng/verify-macos-update.sh` created with LF line endings.
