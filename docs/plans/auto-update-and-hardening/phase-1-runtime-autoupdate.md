# Phase 1 — Runtime Auto-Update Engine, `IntoChat.OS` Launcher & Autonomous Update UX

> **Goal:** Deliver a single, native C# Velopack runtime auto-update engine inside `os/IntoChat.OS` that works identically across Windows (`win-x64`), Linux (`linux-x64` AppImage), and macOS (`osx-arm64`), supporting autonomous background delta downloads, silent install-on-exit, and one-click/API restart-to-update.

---

## 1. Architectural Decision: `IntoChat.OS` as Velopack `--mainExe`

Today, `intochat_os_flutter[.exe]` is configured as Velopack's `--mainExe`, but Flutter has no Velopack SDK and does not spawn `IntoChat.Kernel`. Promoting `os/IntoChat.OS` to `--mainExe` solves both problems cleanly:

```text
User launches IntoChat OS (Start Menu / Desktop / AppImage / macOS .app)
  └─> IntoChat.OS[.exe]  (Velopack --mainExe)
        1. VelopackApp.Build().Run()          <-- handles install/uninstall/update hooks
        2. Starts loopback Updater IPC server <-- serves status / check / apply to Kernel
        3. Spawns os/IntoChat.Kernel[.exe]    <-- with PresenceProof hash + INTOCHAT_UPDATER_URL
        4. Polls Kernel /health
        5. Spawns intochat_os_flutter[.exe]   <-- with INTOCHATOS_UI_BASE + INTOCHAT_PRESENCE_TOKEN
        6. Runs VelopackAppUpdater in background (GithubSource or INTOCHAT_UPDATE_FEED_URL)
        7. On exit or ApplyAndRestart:
             a) Closes Flutter shell cleanly
             b) Drains Kernel (POST /drain + graceful exit, 0 file locks!)
             c) Velopack WaitExitThenApplyUpdates(info, silent: true, restart: true|false)
             d) Environment.Exit(0)
```

---

## 2. Exact File Delta & Implementation Details

### 2.1 Package Dependencies
- **`Directory.Packages.props`**: Add `<PackageVersion Include="Velopack" Version="0.0.1298" />` (or exact latest NuGet version compatible with `vpk 1.2.161` in `.config/dotnet-tools.json`; verify via `dotnet restore` and `dotnet publish -p:IntoChatOSAot=true`).
- **`os/IntoChat.OS/IntoChat.OS.csproj`**: Add `<PackageReference Include="Velopack" />`.

### 2.2 `os/IntoChat.OS/Program.cs` — Canonical Launcher Entry Point
- **First statement** (before any host/DI/file I/O):
  ```csharp
  VelopackApp.Build().Run();
  ```
- **Supported CLI flags**:
  - `--version`: prints current SemVer (`VelopackAppUpdater.ResolveCurrentVersion()`) and exits `0`. Used by automated E2E tests to assert exact installed version before and after update.
  - `--status`: existing supervisor lock store status.
  - `--pid1`: existing bare-metal sovereign OS mode.
  - `--kernel-only` / `--headless`: spawns `IntoChat.Kernel` + `VelopackAppUpdater` **without** spawning `intochat_os_flutter` (essential for headless Linux/WSL2 E2E auto-update verification and server mode).
  - Default (desktop launch): spawns `IntoChat.Kernel` + `intochat_os_flutter` + `VelopackAppUpdater`.
- **Graceful Child Teardown (Critical for Windows File Locks)**:
  - Before invoking `UpdateManager.WaitExitThenApplyUpdates(...)` and `Environment.Exit(0)`, `IntoChat.OS` MUST:
    1. Send `POST /drain` to `IntoChat.Kernel` and wait for clean exit (up to 10s, then `Kill(entireProcessTree: true)`).
    2. Close/terminate `intochat_os_flutter` and any child `IntoChat.Sandbox` processes.
    3. Confirm all child handles are disposed so Velopack's `Update.exe` (Windows) can replace the directory without `ERROR_SHARING_VIOLATION`.

### 2.3 `os/IntoChat.OS/Updates/VelopackAppUpdater.cs` — Autonomous Update Service
- **Source Resolution**:
  ```csharp
  private static IUpdateSource ResolveUpdateSource(string channel)
  {
      var overrideUrl = Environment.GetEnvironmentVariable("INTOCHAT_UPDATE_FEED_URL");
      if (!string.IsNullOrWhiteSpace(overrideUrl))
      {
          return new SimpleWebSource(overrideUrl.Trim());
      }

      var prerelease = !string.Equals(channel, "stable", StringComparison.OrdinalIgnoreCase);
      return new GithubSource("https://github.com/intochat/intochat", accessToken: null, prerelease: prerelease);
  }
  ```
- **Channel Resolution**: Use RID-scoped channel (`win-x64`, `win-arm64`, `linux-x64`, `linux-arm64`, `osx-arm64`, `osx-x64`) passed via `new UpdateOptions { ExplicitChannel = currentRid }`.
- **State Machine (`AppUpdateStatusDto`, source-generated JSON)**:
  - `Phase`: `Idle` | `NotInstalled` | `Checking` | `Downloading` | `ReadyToApply` | `Applying` | `UpToDate` | `Error`
  - `CurrentVersion`: string
  - `AvailableVersion`: string?
  - `DownloadProgress`: int (0–100)
  - `AutoUpdatesEnabled`: bool
  - `ApplyOnExitArmed`: bool
  - `LastCheckedUtc`: DateTimeOffset? (via injected `TimeProvider`)
  - `Error`: string?
- **Autonomous Update Loop**:
  1. Initial delay: `15_000 ms` (overridable via `INTOCHAT_UPDATE_CHECK_DELAY_MS`, e.g., `1000` in E2E tests).
  2. Periodic interval: `4 hours` (overridable via `INTOCHAT_UPDATE_CHECK_INTERVAL_MS`).
  3. When `AutoUpdatesEnabled == true` and `mgr.IsInstalled`:
     - Calls `CheckForUpdatesAsync()`.
     - If `UpdateInfo` is returned, **automatically** calls `DownloadUpdatesAsync(info, progress => ...)` in the background.
     - Upon download completion, sets `Phase = ReadyToApply`, `ApplyOnExitArmed = true`, and notifies Kernel/UI.
  4. **Autonomous Apply on Exit**: When the user closes the app normally and `ApplyOnExitArmed == true`, `IntoChat.OS` drains children, calls `mgr.WaitExitThenApplyUpdates(pendingInfo, silent: true, restart: false)`, and exits cleanly — next launch is automatically on the new version.
  5. **Immediate Apply & Restart**: When the user clicks **"Restart to Update"** (or `POST /api/os/updates/apply` is called with `{ "restart": true }`), `IntoChat.OS` drains children, calls `mgr.WaitExitThenApplyUpdates(pendingInfo, silent: true, restart: true)`, and calls `Environment.Exit(0)`.
- **Platform Specifics**:
  - **Windows**: `Update.exe` sits one level above `current/`. Graceful child drain guarantees zero locked DLLs.
  - **Linux AppImage**: Velopack replaces `$APPIMAGE` atomically via `/var/tmp`. When installed in user-writable `~/Applications/IntoChat.AppImage` or `~/.local/bin`, updates require **zero `sudo`/`pkexec`**.
  - **macOS**: Velopack's `UpdateMac` swaps `IntoChat OS.app` atomically.

### 2.4 Kernel IPC Bridge & SDK Contract
- **`sdk/IntoChat/Updates/IAppUpdater.cs`**: Define `AppUpdateStatus`, `AppUpdatePhase`, and `IAppUpdater` (`GetStatusAsync`, `CheckForUpdatesAsync`, `ApplyUpdateAsync(bool restart)`, `SetAutoUpdatesAsync(bool enabled)`). Register AOT JSON context (`[JsonSerializable(typeof(AppUpdateStatus))]`).
- **`os/IntoChat.Kernel/Hosting/AppUpdaterEndpoints.cs`**:
  - Proxy `IAppUpdater` to `IntoChat.OS`'s loopback IPC endpoint (`INTOCHAT_UPDATER_URL` + bearer token `INTOCHAT_UPDATER_TOKEN`). When running without `IntoChat.OS` (e.g., `dotnet run` in dev), return `Phase = NotInstalled` cleanly with zero errors.
  - Map endpoints:
    - `GET /api/os/updates/status`
    - `POST /api/os/updates/check`
    - `POST /api/os/updates/apply` (accepts `{ "restart": true|false }`)
    - `POST /api/os/updates/auto-updates` (accepts `{ "enabled": true|false }`)

### 2.5 Settings & Shell Proposal UI (Neuron-First)
- **`software/intochat/settings/Internal/Panes/GeneralSettingsScreen.cs`**:
  - Inject `IAppUpdater?` (optional for unit tests).
  - Hydrate real version & update status on activate.
  - Wire `SetAutoUpdatesSignal` → `updater.SetAutoUpdatesAsync(msg.Enabled)`.
  - Add `CheckForUpdatesSignal` → `updater.CheckForUpdatesAsync()` and `ApplyUpdateAndRestartSignal` → `updater.ApplyUpdateAsync(restart: true)`.
  - Render:
    - Current version badge (`v{CurrentVersion}`)
    - Live status pill (`Up to date`, `Downloading v{AvailableVersion} ({Progress}%)…`, `Update v{AvailableVersion} ready — installs on quit or restart now`)
    - **"Check for Updates"** button + conditional primary **"Restart to Update"** button when `Phase == ReadyToApply`.
- **`software/intochat/settings/Internal/SettingsScreen.cs`**:
  - Update `NormalizePane` to recognize `"updates"` → `"general"` (or dedicated `"updates"` anchor) and ensure deep link `intochat://open?app=settings&section=updates` from macOS [MenuBarController.swift](../../../ui/macos/Runner/MenuBarController.swift#L339) focuses Updates cleanly.
- **Update Proposal Notification**: When `Phase` transitions to `ReadyToApply`, publish a notification via `INotificationsInbox` (e.g. *"IntoChat OS vX.Y.Z is ready — click Restart to Update or it will install automatically when you quit"*) with action `app://settings/updates`.

---

## 3. Success Criteria (Phase 1)

- [ ] `VelopackApp.Build().Run()` is the first line of `os/IntoChat.OS/Program.cs`.
- [ ] `dotnet publish os/IntoChat.OS/IntoChat.OS.csproj -c Release -p:IntoChatOSAot=true` succeeds with 0 errors.
- [ ] `IntoChat.OS --version` prints the exact stamped SemVer.
- [ ] `GeneralSettingsScreen` reflects live `IAppUpdater` state (no fake static `bool`), and `SettingsScreen` handles `section=updates`.
- [ ] Unit tests cover `VelopackAppUpdater` source selection (`INTOCHAT_UPDATE_FEED_URL` vs `GithubSource`), RID channel resolution, state transitions, and graceful child drain before apply.
