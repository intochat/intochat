# IntoChat OS — Go-Public Launch Readiness Checklist

Run the automated technical gate check before tagging `v1.0-rc` or `v1.0`:

```powershell
powershell -ExecutionPolicy Bypass -File eng/release/verify-launch-gates.ps1 -RunBuilds
```

---

## 1. Automated Technical Gates

- [ ] **Windows installer & Winget targets:** `eng/install/install.ps1` and `eng/release/winget/IntoChat.OS.yaml` reference the Flutter desktop executable and `IntoChat.Kernel` cleanly.
- [ ] **Security & custody invariants:** Matches [isolation-and-custody.md](../specs/isolation-and-custody.md) (`pin-vault`, `SlotProxyAuthBridge`, fail-closed sandbox verification, zero-retention local-first audio default).
- [ ] **Lottie & motion hygiene:** Every `.lottie` asset in `ui/assets/lottie/` is `<= 51,200 bytes` (`50 KB`), and `0` Rive packages exist in `ui/pubspec.yaml`.
- [ ] **C# build, architecture ratchets & formatting:**
  ```powershell
  dotnet build IntoChat.slnx -c Release
  dotnet test --project tests/IntoChat.Architecture.Tests.Unit/IntoChat.Architecture.Tests.Unit.csproj -c Release
  dotnet format whitespace IntoChat.slnx --verify-no-changes
  ```
- [ ] **Flutter UI & wire parity:**
  ```powershell
  Set-Location ui
  dart run tool/generate_wire.dart --verify
  flutter analyze
  flutter test
  flutter build web --release
  ```

---

## 2. External & Release Gates

- [ ] **Code signing & notarization:** Signed macOS `.dmg` (Apple Developer ID + `notarytool`), signed Windows installer (Artifact Signing + Velopack), and Linux `AppImage` smoke-tested on Ubuntu 24.04.
- [ ] **Production infrastructure & billing:** Cloud nodes, managed DB, R2/blob shard bucket, LiveKit Cloud, Stripe live mode, and `intochat.io` landing page + demo video.
- [ ] **Trademark, legal & handles:** Nice Class 9 & 42 clearance, Privacy Policy, Recording Consent notice, and `@intochat` handles locked.
