# Napkin Runbook — IntoChat OS

> **Memory Plugin Status (`claude-mem`):** `claude-mem` persistence and recall are currently unavailable due to an active provider credential refusal (`ANTHROPIC_API_KEY` not set / org subscription disabled). Do **NOT** restart or suggest restarting the `claude-mem` worker; rely on this curated napkin runbook and verified repo files until credentials are restored.

## Curation Rules
- Re-prioritize on every read (highest priority categories and rules first).
- Keep recurring, high-value operational guidance only (no one-off logs).
- Maximum **10** items per category.
- Every item includes `[YYYY-MM-DD]` and an explicit `Do instead:` action.

---

## 1. Execution, Build & CI Formatting Gates (Highest Priority)

1. **[2026-12-17] Windows full-solution builds (`dotnet build Intochat.OS.slnx`) are slow and unsupported as the routine inner loop**
   Do instead: Build individual changed `.csproj` projects and their direct dependents on Windows (`dotnet build <project>.csproj -c Release`), reserving full `.slnx` validation for CI.
2. **[2026-12-17] Newly created C# / config files frequently break CI on CRLF line endings before any test runs**
   Do instead: Run `dotnet format whitespace Intochat.OS.slnx --verify-no-changes` across the tree before pushing (`.editorconfig` / `.gitattributes` require CRLF).
3. **[2026-12-17] Single-file Flutter analyzer checks miss repo-wide `dart format` wrapping diffs**
   Do instead: From `ui/`, run `flutter pub get --enforce-lockfile`, `dart format --output=none --set-exit-if-changed lib test`, `dart analyze --fatal-infos`, `flutter test --exclude-tags golden`, and `flutter build web --release`.
4. **[2026-12-17] Kernel AOT and Sovereign OS image regressions bypass standard classlib builds**
   Do instead: Run `dotnet publish src/IntoChat.OS.Kernel/IntoChat.OS.Kernel.csproj -c Release -r <rid> -p:IntoChatOSAot=true` when Kernel/AOT closure changes, and `dotnet run intochat.cs verify-os-iso` when kernel, host, components, `ui/drm`, or `eng/os-image` change.
5. **[2026-12-17] Changing HTTP routes or DTOs without regenerating OpenAPI breaks the `openapi` CI job**
   Do instead: Run `dotnet run eng/openapi.cs -- --update` and commit `openapi/openapi.json` in the same pull request.
6. **[2026-12-17] Assessment and documentation runs forbid starting the OS or executing product tests**
   Do instead: During assessment/doc-only tasks, inspect source, git metadata, ZIP/JSON, and schemas read-only—never launch `intochat.cs local`, AppHost, `dotnet test`, or `flutter test`.
7. **[2026-12-17] Flaky tests must never be silenced with `Skip` or retry attributes**
   Do instead: Quarantine timing-dependent facts strictly with `[Fact(Explicit = true)]` + GitHub issue link (`flaky` label) and fix root causes with deterministic seams.
8. **[2026-12-17] Post-merge CI polling wastes turns and violates repo workflow**
   Do instead: Once a PR is green, merge and report the result; never `gh run watch`, sleep-poll checks, or re-verify `master` unless a check is already red.

---

## 2. Repository Boundaries & Documentation Hygiene

1. **[2026-12-17] Dated plans, audits, and go-public reports pollute `e:\intochat\intochat` if saved inside the product repo**
   Do instead: Write all dated plans, audits, and reports exclusively under `E:\intochat\cloud\web\docs\plans\`; keep `docs/` and `framework/docs/` strictly for evergreen reference pages.
2. **[2026-12-17] `src/Modules/` holds Contracts/Generators only—actual implementations moved to `IntoChat.OS.Core`**
   Do instead: Look for module implementations in `src/IntoChat.OS.Core/Contexts/{AI,Identity,Infrastructure,Plugins,Release,Workspace}/` and `src/IntoChat.OS.Core/Features/*`, and update stale `README.md` / `docs/` paths in the same PR.
3. **[2026-12-17] `IntoChat.OS.Desktop.csproj` was removed (`b160060c4`) and still breaks stale scripts**
   Do instead: Target `intochat_os_flutter.exe` / `IntoChat.OS.Kernel.exe` (including `eng/install/install.ps1` and `eng/release/winget/IntoChat.OS.yaml`) and remove dead `IntoChat.OS.Desktop` references.
4. **[2026-12-17] `E:\intochat\cloud` carries pre-existing uncommitted work (`CloudBrowserRouting.cs` + `2026-12-13-*.md`)**
   Do instead: Never revert, stage, or overwrite pre-existing dirty files in `E:\intochat\cloud` when writing planning artifacts under `web/docs/plans/`.
5. **[2026-12-17] `E:\intochat\design\intochat-ui-kit.figcraft` is a tracked binary asset with an offline MCP fallback**
   Do instead: Leave `.figcraft` untouched during read-only audits; if `POST http://localhost:5080/mcp` times out because the OS is offline, inspect `document.json` inside the `.figcraft` ZIP read-only without modifying its SHA-256.
6. **[2026-12-17] Never leave dead code or parallel old/new implementations behind ("New in, old out")**
   Do instead: Remove superseded paths in the same PR or record an explicit tracked owner list before calling work done.

---

## 3. DigitalBrain, Orleans Actors & Code-Size Guardrails

1. **[2026-12-17] `framework/` (`DigitalBrain`) must remain 100% product-agnostic (`FrameworkBoundaryFacts`)**
   Do instead: Never reference `IntoChat` (or any product type/namespace) inside `framework/src/*`; put OS-specific shared hosting in `src/IntoChat.OS.Host` (which never references modules or Kernel).
2. **[2026-12-17] `DB0050` forbids `ConfigureAwait(false)` inside `[Neuron]` actor turns**
   Do instead: Always `await` directly on the Orleans/DigitalBrain synchronization context inside neuron methods so turn-context provenance is preserved (`Rules.cs:62`).
3. **[2026-12-17] `DB0053` forbids cross-context implementation coupling outside the allowed DAG**
   Do instead: Depend only on `src/Modules/*/Contracts` and `src/Components/*/Contracts` interfaces across bounded contexts, never concrete context implementation types (`Rules.cs:98`).
4. **[2026-12-17] Persisted actor state breaks serialization or locks up grains on collections and self-calls**
   Do instead: Use concrete arrays in persisted state, avoid self-calls on non-reentrant grains, and renew observer leases cleanly (`CLAUDE.md` L17).
5. **[2026-12-17] Core `[Neuron]` actors and Flutter shell files have drifted to `1,000–2,500+` LOC**
   Do instead: Enforce `<= 250 LOC` per `[Neuron]` (extract git/regex/parsing helpers into stateless `Domain/` services) and `<= 350 LOC` per `ui/lib` Dart file.
6. **[2026-12-20] Static extension-method classes return `0` class-name hits in text grep and look falsely dead**
   Do instead: Always use `codegraph_explore` / LSP symbol references on every extension method declared inside a `static class` (`CapabilityIdentity.Identity()`, `ConnectionTransitions`, `MeteredHttpClients`) before deleting any `0`-class-name-match file.
7. **[2026-12-22] Semantic code navigation (`codegraph`, `passenger`, `dart-mcp-server`) and `context-mode` beat raw grep**
   Do instead: Use `codegraph_explore` (`projectPath: "E:\\intochat\\intochat"`), `dart-mcp-server` (`roots` + `analyze_files`), and `context-mode` (`ctx_execute` with explicit `Set-Location 'E:\intochat\intochat'` at line 1); configure Passenger IDE MCP headless with `Passenger.exe --mcp E:\intochat\intochat` (since `--mcp-attach` blocks waiting for GUI approval on Antigravity's binary directory).

---

## 4. Native AOT, Security, Custody & Sovereign OS Guardrails

1. **[2026-12-17] Native AOT (`PublishAot=true`) rejects runtime reflection serialization**
   Do instead: Register all wire, state, and MCP JSON types in `System.Text.Json` source-generation contexts (`JsonSerializerContext`) and verify `OrleansAotRegistrationCompletenessFacts`.
2. **[2026-12-17] Deterministic public strings (`brainId`, `spaceId`) must NEVER be used as cryptographic keys**
   Do instead: Derive VFS encryption keys from `IMasterKeyCustody` / `BrainKeys` via HKDF, store random 32-byte per-space HMAC secrets in `SpaceState`, persist `CipherCid` on `VfsChunkRef`, and fail closed on missing custody/trust stores (`DB0052`).
3. **[2026-12-17] Untrusted `.intochatskill` and `RuleExpression` evaluation must fail closed**
   Do instead: Require an active `IRoslynSandboxBridge` / `IntoChat.OS.Sandbox` (`--unshare-net`, `PeMetadataSafetyVerifier <= 1 MiB`) and return `(Valid: false, Abstained: true)` if the bridge is null.
4. **[2026-12-17] `PinVaultReceiverServer` socket/pipe loops can hang on stalled clients or die silently on `SocketException`**
   Do instead: Bound every `pin-vault4` (Schema v2) connection read with a short timeout (e.g., 5s) and handle `SocketException` in `TryBindUnixListener`.
5. **[2026-12-17] Bare-Metal Sovereign OS runs `IntoChat.OS.Kernel` as `PID 1` with zero `systemd`**
   Do instead: Never invoke `systemctl` inside Sovereign OS supervisors (`SovereignKvmMobyEngineSupervisor`); supervise `containerd` and `dockerd` directly from `PART4`, and ensure `PID 1` shutdown drains Orleans/RelateDB before invoking `libc` `sync()` + `reboot(2)`.
6. **[2026-12-20] `IntoChat.OS.Release` is strictly build-time packaging tooling, never a runtime Kernel/Component dependency**
   Do instead: Put shared release/verity/zero-shell primitives (`Sha256Digest`, `SecurityEpoch`, `DmVerityHashCalculator`, `ZeroShellRootfsPolicy`, `CanonicalReleaseSigningPayload`, `ClientPlatform`) in `IntoChat.OS.Contracts` and never reference `IntoChat.OS.Release` from `IntoChat.OS.Kernel` or `IntoChat.Components.SystemLifecycle`.

---

## 5. FigCraft, Design System & Ino Motion Contract

1. **[2026-12-17] `sync-figcraft.ps1` splits source-of-truth authority between FigCraft and code**
   Do instead: Treat FigCraft as authority for visual variables (`figcraft_tokens.g.dart` via `Pull`), and C# `[DesignComponent]` + Flutter UI barrel as authority for `figcraft.connect.json` (via `Push`—never hand-edit `figcraft_tokens.g.dart`).
2. **[2026-12-17] Component set names in `document.json` and `figcraft.connect.json` drift silently if renamed**
   Do instead: Keep `Actions/OverflowSafeActionRow` (`node 706`) and `Media/LottieMotionSlot` (`node 968`) aligned identically across `document.json` and `figcraft.connect.json`, and exclude legacy `#1F6F5C` `S:1..S:10` styles in favor of `IcSemantic` Warm Paper tokens.
3. **[2026-12-17] `orbit.lottie` (`13.04 MB`) violates the `<50 KB` Lottie budget by >260×**
   Do instead: Keep every file in `ui/assets/lottie/` `<= 51,200 bytes` (`v: "5.7.4"`, 60fps), wire `InoOrbV2` to resolve `defaultAssetFor(state)` dynamically, and **never** add the Rive runtime (use `rive.app` links for style reference only).
4. **[2026-12-17] Animations that bypass `UiMotion.effectiveDuration` break accessibility and reduced-motion contracts**
   Do instead: Route every transition (`OsBar`, `WindowFrame`, `PresenceLayer`, `WholeBrainScene`, `UiHeroShellWrapper`) through `UiMotion.effectiveDuration(context, duration)` and ensure `UiLottie` / `InoOrbV2` freeze to `FallbackIcon` + semantic `OrbPalette` color when reduced motion is enabled.
5. **[2026-12-17] Consumer UI minimalism requires Warm Paper flagship, 9-role typography, and `44px` compact touch targets**
   Do instead: Default Day-0 shell to `WarmPaper` + `DesktopTone.cream`, consolidate half-pixel sizes into 9 semantic roles (`UiType`), tuck secondary themes under `"More themes"`, fold telemetry/LAN pills into `SovereignControlCenterPopover`, and enforce `>= 44px` touch floors on `<600px` compact mode.

---

## 6. Model Policy, Tooling & Founder Quantitative Rules

1. **[2026-12-18] `R4` model policy bans `hydrogen`, high reasoning, and `flash` / `flash_lite` (maps to legacy Gemini 3.5 Flash) on subagents/workflows**
   Do instead: Run all orchestrator, worker, and subagent execution strictly on **`neon` models with `low` reasoning** (or `Model: "inherit"` when `neon` is not in the Antigravity subagent enum—never `flash`, `flash_lite`, or `hydrogen`).
2. **[2026-12-17] Founder skill financial and panel metrics must never be hand-calculated or embellished**
   Do instead: Always run the Python tools (`panel.py`, `van_westendorp.py`, `unit_economics.py`, `compile.py`) in `C:\Users\vhorb\.gemini\config\skills\founder-*\`, cite real `search_web` URLs in `competitors.md`, and never present simulated buyer panel quotes as real customer testimonials.
3. **[2026-12-17] Simulated `$0` + free-trial offers routinely return `0%` Month-1 buys (`Not yet` in `compile.py`)**
   Do instead: Treat `Not yet` as an early diagnostic signal—fix privacy/trust/bridge objections first and run a `$0`-ad-spend 14-day real-world checkout test (`>= 250` installs, `>= 40%` activation, `>= 10` paid signups) before unlocking paid marketing spend.
