# Batch 4 — UI Design System, Accessibility (WCAG 2.2 AA) & Error Hygiene

> **PRs Migrated:** `#1088`, `#1074`, `#1094`, `#1086`, `#1075` *(5 PRs; companion `intochat/design` `#33`, `#34`, `#37`)*
> **Target Branch:** `feat/pgrust-default-and-dynamic-ports`
> **Commit Message:** `feat(ui,a11y): WCAG 2.2 AA synced tokens, modal focus scope, live status, web semantics & error banners`

---

## 1. Grill Findings & Architectural Corrections

1. **`#1088` (Flutter Web Semantics & `lang="en"`):**
   - Set `<html lang="en">` in `ui/web/index.html` (WCAG 2.2 SC 3.1.1).
   - Add `ui/lib/shell/web_semantics.dart` (`ensureWebSemantics()` + `@visibleForTesting resetWebSemanticsForTesting()`) and invoke it in `ui/lib/main.dart`.
2. **`#1074` (Icon-Backed Status Cues, Tokenized Radii & Guardrail Tests):**
   - Replace color-only status dots with icon-backed cues and swap hardcoded radii for design tokens across `IcBadge`, `IcStatusPill`, `IcBanner`, `IcToast`, `IcChatBubble`, `IcListItem`, `IcMarkdown`, `IcEmptyState`, `IcChatComposer`, `IcVoiceClipCard`, `IcMobilePillDock`, `IcNavigationView`, `IcActivityCenter`, `FloatingCompanionScreen`.
   - Add `ui/test/architecture/design_system_guardrails_test.dart` and wire it into `.github/workflows/_ci-flutter.yaml`.
3. **`#1094` (`IcModalFocusScope` & `IcLiveStatus` Primitives):**
   - Add Sovereign `ui/lib/controls/overlays/ic_modal_focus_scope.dart` (Tab/Shift+Tab focus trap + `FocusManager.instance.primaryFocus` restore on dispose) and `ui/lib/controls/feedback/ic_live_status.dart` (screen-reader live regions), exported from `ui/lib/controls.dart`.
   - Zero Material/Cupertino imports (`sovereign_ui_purity_test.dart` compliant).
   - Wire into `IcBanner`, `IcToast`, `IcDrawer`, `IcModalOverlay`, `IcHydrationBanner`, `IcInlineSave`, and `IcTextBox` — **preserving `IcEditableText` selection (`ca154ee9ca`)**.
4. **`#1086` (WCAG 2.2 AA Palette Contrast — Fix C#/Dart Drift!):**
   - Rebalance all 12 `IcSemantic*` palettes in `ui/lib/theme/figcraft_tokens.g.dart` and `design/exports/figcraft_tokens.g.dart` for WCAG 2.2 AA (SC 1.4.3 >= 4.5:1 text contrast, SC 1.4.11 >= 3.0:1 non-text contrast).
   - **Mandatory Fix Over `#1086`:** Also sync `sdk/IntoChat.Sdk.UI/Theme/DesignTokens.g.cs` and `sdk/IntoChat.Sdk.UI/Theme/figcraft_variables.json` so C# and Flutter design tokens remain 100% identical (zero drift). Lock with `ui/test/design/palette_contrast_test.dart`.
5. **`#1075` (Right-Sized Error Hygiene — Neuron-First):**
   - Adopt Sovereign `IcErrorBanner` (plain summary + expandable diagnostics modal) and `IcErrorBoundaryCard` in `ui/lib/controls/feedback/`.
   - Keep `FriendlyErrorFormatter` focused on Flutter transport/WebView/media errors (`neuron_window_screen.dart`, `ic_child_neuron_host.dart`, `artcraft_embed_io.dart`, `call_media_controller.dart`, `talk_socket.dart`) rather than duplicating C# domain error formatting in Dart. Coordinate `call_media_controller.dart` and `talk_socket.dart` cleanly with Batch 5 (`#1096`).

---

## 2. File Delta

- **Add:**
  - `ui/lib/shell/web_semantics.dart`
  - `ui/lib/controls/overlays/ic_modal_focus_scope.dart`
  - `ui/lib/controls/feedback/ic_live_status.dart`
  - `ui/lib/controls/feedback/ic_error_banner.dart`
  - `ui/lib/controls/feedback/ic_error_boundary_card.dart`
  - `ui/lib/runtime/errors/friendly_error_formatter.dart`
  - `ui/test/web_semantics_test.dart`
  - `ui/test/architecture/design_system_guardrails_test.dart`
  - `ui/test/controls/modal_focus_and_live_status_test.dart`
  - `ui/test/design/palette_contrast_test.dart`
  - `ui/test/controls/friendly_error_test.dart`
  - `ui/test/architecture/ui_copy_and_error_hygiene_test.dart`
- **Change:**
  - `ui/web/index.html`, `ui/lib/main.dart`, `ui/lib/controls.dart`
  - `design/exports/figcraft_tokens.g.dart`, `ui/lib/theme/figcraft_tokens.g.dart`, `sdk/IntoChat.Sdk.UI/Theme/DesignTokens.g.cs`, `sdk/IntoChat.Sdk.UI/Theme/figcraft_variables.json`
  - `ui/lib/theme/ic_icon.dart`, `ui/lib/theme/ic_tokens.dart`
  - `ui/lib/controls/{display,feedback,inputs,media,navigation,overlays}/ic_*.dart`
  - `ui/lib/features/studios/artcraft_embed_io.dart`, `ui/lib/runtime/host/ic_child_neuron_host.dart`, `ui/lib/runtime/media/{call_media_controller,talk_socket}.dart`, `ui/lib/shell/{floating_companion_screen,neuron_window_screen}.dart`
  - `.github/workflows/_ci-flutter.yaml`

---

## 3. Verification Gate (Mandatory Before Commit)

```powershell
dotnet build IntoChat.slnx -c Release -p:UseSharedCompilation=false
cd ui; dart run tool/generate_wire.dart --verify; flutter analyze; flutter test
```
- **Live Visual Check:** Capture & visually inspect Windows desktop screenshot (`read_file`) verifying contrast across Warm Paper / Obsidian Ink, icon-backed status pills, and modal focus trap with zero runtime errors via `dart-mcp-server:get_runtime_errors`.
