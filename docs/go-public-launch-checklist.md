# IntoChat OS — Go-Public Launch Readiness Checklist

Run the automated technical gate check before tagging `v1.0-rc` or `v1.0`:

```powershell
powershell -ExecutionPolicy Bypass -File eng/release/verify-launch-gates.ps1 -RunBuilds
```

---

## 1. Automated Technical Gates (Phases 0–3)

- [ ] **Windows installer & Winget targets:** `eng/install/install.ps1` and `eng/release/winget/IntoChat.OS.yaml` reference `intochat_os_flutter.exe` / `IntoChat.OS.Kernel.exe` with `0` references to `IntoChat.OS.Desktop.exe`.
- [ ] **Security & custody spec:** `ARCHITECTURE-SECURITY.md` is present at repo root and matches `DefaultCloudVfsBackendResolver` (HKDF `vfs-v1`), `pin-vault4`, `SpaceInviteUri` per-space HMAC secrets, fail-closed `SandboxedRuleExpressionEvaluator`, and zero-retention local-first audio default.
- [ ] **Lottie & motion hygiene:** `ui/assets/lottie/orbit.lottie` is removed, **100%** of `ui/assets/lottie/*` assets are `<= 51,200 bytes` (`50 KB`), and `0` Rive packages exist in `ui/pubspec.yaml`.
- [ ] **C# build & formatting:**
  ```powershell
  dotnet build src/IntoChat.OS.Core/IntoChat.OS.Core.csproj -c Release
  dotnet format whitespace Intochat.OS.slnx --verify-no-changes
  ```
- [ ] **Flutter UI quality:**
  ```powershell
  cd ui
  flutter pub get --enforce-lockfile
  dart format --output=none --set-exit-if-changed lib test
  dart analyze --fatal-infos
  flutter test --exclude-tags golden
  flutter build web --release
  ```

---

## 2. Human-Only External & Release Gates

- [ ] **Code signing & notarization:**
  - macOS universal/arm64 `.dmg` + `.pkg` signed with Apple Developer ID and cleared via `xcrun notarytool submit --wait` (`0` Gatekeeper warnings).
  - Windows installer signed via Microsoft Artifact Signing (`signtool`, `0` SmartScreen blocks) and Velopack delta path verified.
  - Linux `AppImage` + `install.sh` smoke-tested on Ubuntu 24.04.
- [ ] **Production infrastructure & billing:**
  - Hetzner Cloud prod nodes + managed DB, Cloudflare R2 shard bucket, Groq zero-retention Whisper key, LiveKit Cloud, and Stripe live mode (`$12/mo` vs `$15/mo` A/B, `$120/yr`, `$24/seat/mo` Pro+, 1-click cancel & 30-day refund portal).
  - `intochat.io` landing page + 2-minute unedited demo + GitHub Releases / R2 CDN mirror live.
- [ ] **Trademark, legal & handles:** USPTO/CIPO/EUIPO/UKIPO Nice Class 9 & 42 clearance, Privacy Policy, Recording Consent notice, and `@intochat` handles locked.
- [ ] **14-Day `$0`-Ad-Spend Real-World Proof Gate (Strict Go/No-Go before `L0` / `$500` paid spend):**
  - `>= 250` signed local installs, **AND**
  - `>= 40%` Day-1 activation (`>= 100` users import `>= 1` calendar/call or export Markdown), **AND**
  - `>= 10` real paid Founding Builder signups (`>= 4%` of activated installs).
