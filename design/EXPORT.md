# IntoChat Design → Flutter & .NET Export Runbook

Canonical, repeatable workflow for syncing [IntoChat.figcraft](IntoChat.figcraft) into `ui/lib/{theme,controls,wire}` and `sdk/IntoChat.Sdk.UI/` using **native FigCraft MCP** (`/mcp/figcraft` on the running IntoChat kernel).

> **Dual-Agent Note**: Local agents (Antigravity) run live FigCraft MCP commands directly against `design/IntoChat.figcraft`. Cloud agents (Stitch Loop) read the committed text/JSON contract (`design/DESIGN.md`, `docs/specs/product-spec.md`, `design/figcraft.connect.json`, `sdk/IntoChat.Sdk.UI/Theme/figcraft_variables.json`) and run the verification gates below.

> **Hard Rules**
> 1. **Never export raw Flutter widget code from canvas layers.** Generate *data* (tokens, SVG assets, Code Connect map, structured property diffs) and apply targeted, token-bound updates to `ui/lib/controls/` and `sdk/IntoChat.Sdk.UI/`.
> 2. **Never parse `.figcraft` archives with Python or shell scripts.** Always use native `figcraft` MCP tools.
> 3. **Never save or mutate `IntoChat.figcraft` while `dirty: true`** (designer has active unsaved edits). Run read-only exports only.
> 4. **Motion & Lottie assets belong in EffectCraft:** See [design/MOTION.md](MOTION.md) for the FigCraft → EffectCraft → `IcLottie` state-marker pipeline and `artcraft-mcp` container sync rule.

---

## 1. Order of Operations (Styling First → UI Kit → App Screens)

Always migrate in this exact order so every downstream layer inherits the right foundation with zero rework:

### Stage 1 — Styling & Foundations (Pages `01`–`04`, `09`) — **ALWAYS FIRST**
1. **Variables & Modes** (`IcFoundation`, `IcDensity`, `IcSemantic`, `IcTypography`) → `ui/lib/theme/figcraft_tokens.g.dart` + `ui/lib/theme/{ic_palette,ic_palette_presets,ic_tokens,ic_typography}.dart` + `sdk/IntoChat.Sdk.UI/Theme/*.cs`.
2. **Fonts** (4 V8 voices: `Newsreader`, `Plus Jakarta Sans`, `Inter`, `JetBrains Mono`) → `ui/assets/fonts/` + `ui/pubspec.yaml`.
3. **Icons & Brand Assets** (Phosphor UI SVGs, Devicons, AI Brand SVGs, App Tiles) → `ui/assets/icons/` + `sdk/IntoChat.Sdk.UI/Theme/Icons.cs`.

### Stage 2 — UI Kit Controls Page-by-Page (Pages `05a` → `05b` → `06a` → `06b` → `07a` → `07b` → `08`)
For each page, sync controls cleanly one domain at a time:
- `05a` Actions, Buttons & Menus → `ui/lib/controls/actions/` + `sdk/IntoChat.Sdk.UI/Controls/Actions.cs`
- `05b` Inputs, Pickers & Composer → `ui/lib/controls/inputs/` + `sdk/IntoChat.Sdk.UI/Controls/Inputs.cs`
- `06a` Settings, Disclosure, Status & Identity → `ui/lib/controls/{layout,display}/`
- `06b` Feedback, Loading & Overlays → `ui/lib/controls/overlays/` + `ui/lib/controls/display/`
- `07a` Navigation, Trees & Shell Chrome → `ui/lib/controls/{navigation,dataviz}/`
- `07b` OS Overlays (Provider Popover, Tray, Cmd Center, SecureWindow) → `ui/lib/shell/`
- `08` Data, Code, Media & AI Workflow Cards → `ui/lib/controls/{dataviz,media}/`

### Stage 3 — Full App Screens (Pages `10`–`19`) — **LAST**
Once the underlying `Ic*` controls match FigCraft pixel-for-pixel, update C# `software/*/Internal/*Screen.cs` (and native `ui/lib/features/chat/`) to compose those controls. Every app screen automatically inherits exact V8/V8.1 visuals with zero custom styling code.

---

## 2. Native FigCraft MCP Export Commands

### A. Export Visual Tokens (Dart + JSON)
Filter strictly to the **4 canonical `Ic*` collections** (excluding legacy `Theme`, `Sizes`, `IntoChat Surfaces & Ink`, `Semantic`, `Foundation`, `Density`):

```json
// 1. Dart tokens for Flutter (ui/lib/theme/figcraft_tokens.g.dart)
Tool: figcraft:run_command
{
  "command": "variable.export",
  "params": {
    "collections": ["IcFoundation", "IcDensity", "IcSemantic", "IcTypography"],
    "format": "dart"
  }
}

// 2. JSON tokens for diffing / C# semantic token audit
Tool: figcraft:run_command
{
  "command": "variable.export",
  "params": {
    "collections": ["IcFoundation", "IcDensity", "IcSemantic", "IcTypography"],
    "format": "json"
  }
}
```
Write outputs to `design/exports/figcraft_tokens.g.dart` and `design/exports/figcraft_variables.json` first, inspect the diff, then promote into `ui/lib/theme/figcraft_tokens.g.dart` and `sdk/IntoChat.Sdk.UI/Theme/figcraft_variables.json`.

### B. Export SVG Icons & Visual Assets
```json
Tool: figcraft:run_command
{
  "command": "file.exportLayers",
  "params": {
    "ids": ["<icon-or-frame-id>"],
    "assets": true,
    "dir": "design/exports/assets"
  }
}
```
Copy new SVGs into `ui/assets/icons/{phosphor,brands-svg,devicons,apps}/` and add slug constants to `sdk/IntoChat.Sdk.UI/Theme/Icons.cs`.

### C. Inspect Exact Design Changes (Change-Driven Sync)
```json
// 1. Diff a Ready-for-Dev frame or section since last sync
Tool: figcraft:run_command
{ "command": "dev.compare", "params": { "id": "<frame-or-section-id>" } }

// 2. Inspect exact node properties & bound variable tokens
Tool: figcraft:get_node
{ "id": "<node-id>", "depth": 3 }

// 3. After code is updated & verified, mark synced with commit SHA
Tool: figcraft:run_command
{ "command": "dev.resolveChange", "params": { "ids": ["<frame-id>"], "reason": "synced in commit <sha>" } }
```

### D. Export Visual Parity Reference PNGs
```json
Tool: figcraft:export
{
  "ids": ["<frame-id>"],
  "format": "png",
  "size": "1600w",
  "path": "design/exports/previews/<page-name>.png"
}
```
Compare exported FigCraft PNGs side-by-side against rendered Flutter widget tests / `IcDesktopFrameExporter` in **WarmPaper (Light)** and **WarmInk (Dark)**.

### E. Sync Code Connect (`figcraft.connect.json`)
Once `IntoChat.figcraft` is saved (`dirty: false`) and controls are formalized as FigCraft Component Sets:
```json
Tool: figcraft:run_command
{
  "command": "codeConnect.import",
  "params": { "path": "design/figcraft.connect.json" }
}
```

---

## 3. Canonical Token Standard (Synced in `IntoChat.figcraft`)

1. **Exactly 4 canonical variable collections**: `IcFoundation`, `IcDensity`, `IcSemantic`, `IcTypography` (all 6 legacy collections removed).
2. **`IcSemantic` defines all 12 V8 modes (7 curated presets in Light/Dark)** with zero `Color(0xFF000000)` placeholders and native alias/alpha bindings (`focusRing/outer` → `accent/primary`):
   - `WarmPaperLight`, `WarmInkDark`, `NordicSlateDark`, `NordicSlateLight`, `ForestMossDark`, `ForestMossLight`, `TerracottaLight`, `TerracottaDark`, `AmethystDark`, `AmethystLight`, `MonochromeLight`, `MonochromeDark`.
3. **Zero-Split Export Workflow**:
   - Export `dart` → `ui/lib/theme/figcraft_tokens.g.dart` (verbatim, zero hand-edits).
   - Export `json` → `sdk/IntoChat.Sdk.UI/Theme/figcraft_variables.json`.
   - Run `dart run tool/sync_tokens.dart` in `ui/` to generate `sdk/IntoChat.Sdk.UI/Theme/DesignTokens.g.cs`.
   - Verified automatically by `dart run tool/generate_wire.dart --verify` and `DesignTokenParityFacts.cs`.

---

## 4. Required Verification Gates

```powershell
# Flutter wire parity, static analysis, layer purity ratchets & widget tests
Set-Location ui
dart run tool/generate_wire.dart --verify
flutter analyze
flutter test

# C# Release build & Architecture ratchets (1:1 C# Node <-> Flutter parser parity)
Set-Location ..
dotnet build IntoChat.slnx -c Release
dotnet test --project tests/IntoChat.Architecture.Tests.Unit/IntoChat.Architecture.Tests.Unit.csproj -c Release --no-build
```
