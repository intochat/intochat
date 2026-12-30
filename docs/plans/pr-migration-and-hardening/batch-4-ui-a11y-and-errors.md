# Batch 4 — UI Design System, Accessibility (WCAG 2.2 AA) & Error Hygiene

> **Execution Mode:** `EXECUTE` *(when run by `/goal`; already grilled and approved)*
> **PRs Migrated Manually (Never Merge Directly):** `#1088`, `#1074`, `#1094`, `#1086`, `#1075` *(5 PRs; companion `intochat/design` `#33`, `#34`, `#37`)*
> **Target Branch:** `feat/pgrust-default-and-dynamic-ports`
> **Commit Message:** `feat(ui,a11y): WCAG 2.2 AA synced tokens, modal focus scope, live status, web semantics & error banners`
> **Approved Decisions:**
> 1. **Sync `figcraft_variables.json` (YES):** Sync `#1086`'s rebalanced RGBA color values back into `sdk/IntoChat.Sdk.UI/Theme/figcraft_variables.json` in addition to both `design/exports/figcraft_tokens.g.dart` and `ui/lib/theme/figcraft_tokens.g.dart`.
> 2. **Keep Full `FriendlyErrorFormatter` (YES):** Keep `#1075`'s `FriendlyErrorFormatter` (`ui/lib/runtime/errors/friendly_error_formatter.dart` + `friendly_error_formatter_helpers.dart`) + `IcErrorBanner` + `IcErrorBoundaryCard`.
> **Out of Scope:** Frozen `framework/src/DigitalBrain`, `E:\intochat\cloud`, C# domain error formatting.

---

## 1. Framework, Sovereign Purity & Cross-Stage Grill Findings (Mandatory Fixes Over Raw PRs)

1. **`#1088` (Flutter Web Semantics & `lang="en"`):**
   - Set `<html lang="en">` in `ui/web/index.html` (WCAG 2.2 SC 3.1.1).
   - Add `ui/lib/shell/web_semantics.dart` (`ensureWebSemantics()` retaining a single `SemanticsHandle` on web + `@visibleForTesting resetWebSemanticsForTesting()`) and invoke `ensureWebSemantics()` in `ui/lib/main.dart` (replacing the `?semantics=true` query-param gate).

2. **`#1074` + `#1094` Mandatory Unification (Status Cues, Tokenized Radii, `IcModalFocusScope` & `IcLiveStatus`):**
   - `#1094`'s `ic_banner.dart` and `ic_toast.dart` diffs were generated against pre-`#1074` code and still contain 8px color-only dots and `BorderRadius.circular(2)`. **Unify BOTH:** wrap `IcBanner` and `IcToast` in `IcLiveStatus` AND replace color-only dots with `IcIcon.statusIconForTone(tone)` (`done->check`, `thinking->circle-notch`, `fault->warning`, `accent->hand`, `neutral->dots-three`), add `IcToast.icon`, and use `t.radii.bar` on the toast progress bar.
   - Add `bubble = fc.IcFoundation.radiusBubble` (18) and `panel = fc.IcFoundation.radiusPanel` (20) to `IcRadii` in `ui/lib/theme/ic_tokens.dart` (both constants already exist in `ui/lib/theme/figcraft_tokens.g.dart`).
   - Replace hardcoded radii (`2`, `9`, `14`, `16`, `20`, `28`, `999`) with `t.radii.{bar,button,card,bubble,panel,pill}` across `IcBadge`, `IcStatusPill`, `IcBanner`, `IcToast`, `IcChatBubble` (including all Stage 3 inline edit + deleted pill containers), `IcListItem`, `IcMarkdown`, `IcEmptyState`, `IcChatComposer`, `IcVoiceClipCard`, `IcMobilePillDock`, `IcNavigationView`, `IcActivityCenter`, and `FloatingCompanionScreen`.
   - Add Sovereign `ui/lib/controls/overlays/ic_modal_focus_scope.dart` (captures `FocusManager.instance.primaryFocus` on mount and restores on dispose, wraps in `FocusScope` + `FocusTraversalGroup`, sets `Semantics(scopesRoute: true, namesRoute: true, explicitChildNodes: true)`, binds `Escape` via `CallbackShortcuts`) and `ui/lib/controls/feedback/ic_live_status.dart` (`Semantics(liveRegion: true, container: true)`), exported from `ui/lib/controls.dart`.
   - Wire `IcModalFocusScope` into `IcModalOverlay` and `IcDrawer`; wire `IcLiveStatus` into `IcBanner`, `IcToast`, `IcHydrationBanner`, `IcInlineSave`, `IcTextBox` (preserving our branch's `IcEditableText`), and upgrade Stage 3's raw `Semantics(liveRegion: true)` in `IcChatBubble` to `IcLiveStatus`.

3. **`#1086` (WCAG 2.2 AA Palette Contrast — Approved Decision #1: Sync `figcraft_variables.json`):**
   - Rebalance all 12 `IcSemantic*` palettes in `design/exports/figcraft_tokens.g.dart` and `ui/lib/theme/figcraft_tokens.g.dart` for WCAG 2.2 AA (SC 1.4.3 >= 4.5:1 text contrast, SC 1.4.11 >= 3.0:1 non-text contrast).
   - Sync the matching rebalanced RGBA values back into `sdk/IntoChat.Sdk.UI/Theme/figcraft_variables.json` (`DesignTokens.g.cs` only exports mode/preset/density/space/font names, verified by `dart run tool/sync_tokens.dart --verify`).
   - Lock permanently with `ui/test/design/palette_contrast_test.dart`.

4. **`#1075` (Sovereign Error Hygiene — Approved Decision #2 + Stage 3 Composition):**
   - Add pure Sovereign `ui/lib/controls/feedback/ic_error_banner.dart` (218 LOC, plain summary + `Try again` + `Details` modal via `IcModalOverlay`, zero `runtime/` imports -> `sovereign_ui_purity_test.dart` compliant) and `ui/lib/controls/feedback/ic_error_boundary_card.dart` (67 LOC), exported from `ui/lib/controls.dart`. Because `IcModalOverlay` uses `IcModalFocusScope`, the diagnostics modal automatically gets full WCAG 2.2 AA focus trapping and restoration.
   - Add `ui/lib/runtime/errors/friendly_error_formatter.dart` (311 LOC) and `friendly_error_formatter_helpers.dart` (193 LOC) — both under the 620-LOC purity cap, strictly scoped to Flutter HTTP/gRPC/ProblemDetails/WebView/media transport errors, and honoring Orleans at-most-once timeout invariants (never falsely claiming `"Nothing changed."` on timeouts or 5xx).
   - **Mandatory Stage 3 Composition in `ui/lib/shell/neuron_window_screen.dart`:** Wire Stage 3's transport retry into `IcErrorBanner`: `onRetry: _vm.failedCommand != null ? () => unawaited(_vm.retryFailedAction()) : null`.
   - Update `ic_child_neuron_host.dart`, `ic_web_viewport_io.dart`, `artcraft_embed_io.dart` (preserving Stage 1 `${studio}:auth` + `storage://` lease handling while removing internal jargon `'craft-web-host · Direct Ctrl+S'` -> `'Ready · Direct save'`), `ic_turn_activity.dart`, `floating_companion_screen.dart` (combining `#1074` icon/radii + `#1075` `'Drop › Open or Ask'`), `call_media_controller.dart`, and `talk_socket.dart` (coordinated with Batch 5 `#1096` structured quota parsing).

5. **CI Ratchet (`.github/workflows/_ci-flutter.yaml`):**
   - Add `dart run tool/sync_tokens.dart --verify` and `dart run tool/generate_wire.dart --verify` before `dart format`, `dart analyze --fatal-infos`, and `flutter test`.

---

## 2. Exact File Delta

### Delete
- None

### Add (13 files)
- `ui/lib/shell/web_semantics.dart`
- `ui/lib/controls/overlays/ic_modal_focus_scope.dart`
- `ui/lib/controls/feedback/ic_live_status.dart`
- `ui/lib/controls/feedback/ic_error_banner.dart`
- `ui/lib/controls/feedback/ic_error_boundary_card.dart`
- `ui/lib/runtime/errors/friendly_error_formatter.dart`
- `ui/lib/runtime/errors/friendly_error_formatter_helpers.dart`
- `ui/test/web_semantics_test.dart`
- `ui/test/architecture/design_system_guardrails_test.dart`
- `ui/test/controls/modal_focus_and_live_status_test.dart`
- `ui/test/design/palette_contrast_test.dart`
- `ui/test/controls/friendly_error_test.dart`
- `ui/test/architecture/ui_copy_and_error_hygiene_test.dart`

### Change (30 files)
- `ui/web/index.html`, `ui/lib/main.dart`, `ui/lib/controls.dart`
- `design/exports/figcraft_tokens.g.dart`, `ui/lib/theme/figcraft_tokens.g.dart`, `sdk/IntoChat.Sdk.UI/Theme/figcraft_variables.json`
- `ui/lib/theme/ic_icon.dart`, `ui/lib/theme/ic_tokens.dart`
- `ui/lib/controls/display/{ic_badge,ic_chat_bubble,ic_list_item,ic_markdown,ic_status_pill,ic_turn_activity}.dart`
- `ui/lib/controls/feedback/{ic_banner,ic_empty_state,ic_toast}.dart`
- `ui/lib/controls/inputs/{ic_chat_composer,ic_inline_save,ic_text_box}.dart`
- `ui/lib/controls/media/{ic_voice_clip_card,ic_web_viewport_io}.dart`
- `ui/lib/controls/navigation/{ic_mobile_pill_dock,ic_navigation_view}.dart`
- `ui/lib/controls/overlays/{ic_activity_center,ic_drawer,ic_hydration_banner,ic_modal_overlay}.dart`
- `ui/lib/features/studios/artcraft_embed_io.dart`, `ui/lib/runtime/host/ic_child_neuron_host.dart`, `ui/lib/runtime/media/{call_media_controller,talk_socket}.dart`, `ui/lib/shell/{floating_companion_screen,neuron_window_screen}.dart`
- `.github/workflows/_ci-flutter.yaml`

---

## 3. Core `Old Code -> New Code`

```dart
// ui/lib/shell/web_semantics.dart (#1088)
SemanticsHandle? ensureWebSemantics({
  bool isWeb = kIsWeb,
  SemanticsHandle Function()? ensureSemantics,
}) {
  if (!isWeb) return null;
  return _retainedWebSemanticsHandle ??=
      (ensureSemantics ?? SemanticsBinding.instance.ensureSemantics)();
}
```

```dart
// ui/lib/controls/feedback/ic_banner.dart (unified #1074 + #1094)
return IcLiveStatus(
  child: Container(
    // ...
    child: Row(
      spacing: t.space.p8,
      children: [
        IcIcon(
          name: (icon != null && icon!.isNotEmpty) ? icon! : IcIcon.statusIconForTone(tone),
          size: 15,
          color: fg,
        ),
        // ...
      ],
    ),
  ),
);
```

```dart
// ui/lib/shell/neuron_window_screen.dart (unified Stage 3 retry + #1075 IcErrorBanner)
child: IcErrorBanner(
  title: 'Action failed',
  summary: friendlyActionError.summary,
  technicalDetails: friendlyActionError.technicalDetails,
  statusCode: friendlyActionError.statusCode,
  retryable: friendlyActionError.retryable,
  onRetry: _vm.failedCommand != null ? () => unawaited(_vm.retryFailedAction()) : null,
  onDismiss: _vm.clearActionError,
),
```

```yaml
# .github/workflows/_ci-flutter.yaml (#1074)
- name: Verify token parity, format, analyze, and test
  working-directory: ui
  run: |
    dart run tool/sync_tokens.dart --verify
    dart run tool/generate_wire.dart --verify
    dart format --output=none --set-exit-if-changed lib test
    dart analyze --fatal-infos
    flutter test --no-pub --exclude-tags golden --concurrency=4
```

---

## 4. Widget, Architecture & Contrast Test Matrix

| Test File | Required Assertions |
| --- | --- |
| `ui/test/web_semantics_test.dart` | `ensureWebSemantics` is no-op off-web, retains single handle on web, resets cleanly in tests. |
| `ui/test/architecture/design_system_guardrails_test.dart` | Zero color-only status dots and zero forbidden hardcoded radii across `ui/lib/controls/**` and `ui/lib/shell/**`. |
| `ui/test/controls/modal_focus_and_live_status_test.dart` | `IcModalFocusScope` traps Tab/Shift+Tab, dismisses on Escape, restores prior focus on dispose, sets route semantics; `IcLiveStatus` exposes `liveRegion: true`. |
| `ui/test/design/palette_contrast_test.dart` | All 12 `IcSemantic*` palettes meet WCAG 2.2 AA (SC 1.4.3 >= 4.5:1 text, SC 1.4.11 >= 3.0:1 non-text). |
| `ui/test/controls/friendly_error_test.dart` | `FriendlyErrorFormatter` redacts release diagnostics, respects Orleans timeout invariants (never claims `"Nothing changed."` on timeout/5xx), and `IcErrorBanner` / `IcErrorBoundaryCard` render cleanly. |
| `ui/test/architecture/ui_copy_and_error_hygiene_test.dart` | Zero leaked internal jargon (`craft-web-host`, raw `err.toString()` in error surfaces). |
| `ui/test/architecture/sovereign_ui_purity_test.dart` | Existing ratchet remains green: zero Material/Cupertino, zero `controls -> runtime` imports, every file <= 620 LOC. |

---

## 5. Mandatory 100% Delivery Verification Gate & Pitfalls

```powershell
# 1. C# Release build
dotnet build IntoChat.slnx -c Release -p:UseSharedCompilation=false

# 2. Flutter token/wire parity, format, analyze & full test suite
cd ui
dart run tool/sync_tokens.dart --verify
dart run tool/generate_wire.dart --verify
dart format --output=none --set-exit-if-changed lib test
dart analyze --fatal-infos
flutter test
```

- **Live Desktop & Visual Verification:** Boot `intochat (IntoChat.Launcher)`, run `dart-mcp-server:analyze_files` (0 issues), confirm `dart-mcp-server:get_runtime_errors` returns `No runtime errors found`, inspect `dart-mcp-server:widget_inspector`, and capture + visually inspect a PNG screenshot (`read_file`) verifying contrast across Warm Paper / Warm Ink, icon-backed status pills, and modal focus trap.
- **Pitfalls:**
  - LF line endings for `.dart`/`.yaml`/`.html`; CRLF for `.md`/`.json`/`.cs`.
  - Never violate `sovereign_ui_purity_test.dart` (620-LOC cap, zero `controls -> runtime` imports, zero Material/Cupertino).
  - Never regress `IcEditableText` in `IcTextBox` or `IcChatBubble`.
  - Keep `neuron_window_screen.dart` wired to `_vm.retryFailedAction()`.
