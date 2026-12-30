# IntoChat Motion & Lottie Authoring Runbook (`MOTION.md`)

Canonical workflow for authoring 60fps vector animations, state machines, and transitions in **IntoChat OS** using **FigCraft MCP** (`http://127.0.0.1:31607/servers/figcraft/mcp`), **EffectCraft MCP** (`http://127.0.0.1:31607/servers/effectcraft/mcp`), and Flutter's **`IcLottie`** (`ui/lib/controls/media/ic_lottie.dart`).

---

## 1. Separation of Concerns: FigCraft vs. EffectCraft

| Tool | MCP Endpoint | Owns | Output Artifacts |
| :--- | :--- | :--- | :--- |
| **FigCraft** | `http://127.0.0.1:31607/servers/figcraft/mcp` | V8 visual tokens (`IcFoundation`, `IcDensity`, `IcSemantic`, `IcTypography`), reusable UI Kit components, responsive Light/Dark screen layouts, Code Connect (`figcraft.connect.json`), and **static SVG vector masters** (`file.exportLayers`). | `design/IntoChat.figcraft`, `ui/lib/theme/figcraft_tokens.g.dart`, `sdk/IntoChat.Sdk.UI/Theme/DesignTokens.g.cs`, `design/exports/assets/*.svg` |
| **EffectCraft** | `http://127.0.0.1:31607/servers/effectcraft/mcp` | 60fps motion rigs (`.ecproj`), easing curves matching V8 `IcMotion`, **named Bodymovin state markers** (`comp.addMarker`), frame-level visual verification (`render_frame`), and `.lottie` / Bodymovin v5.7.4 export (`file.exportLottie`). | `design/assets/motion/*.ecproj`, `ui/assets/lottie/*.lottie` |

> **Hard Rule:** FigCraft does **not** export Lottie animations. Author static vector artwork and UI specs in FigCraft, then animate and export `.lottie` rigs in EffectCraft.

---

## 2. Container Workspace Sync Rule (`artcraft-mcp`)

The local `artcraft-mcp` container (`127.0.0.1:31607`) binds `C:\Users\vhorb\.intochat-aspire` to `/workspaces`.

Whenever **FigCraft** (`save_file`) or **EffectCraft** (`save_project` / `file.exportLottie`) writes under `/workspaces/brains/owner/workspace/...`, you **MUST** copy the saved artifact back into the Git repository (`E:\intochat\intochat\...`) and verify its byte size and timestamp:

```powershell
# Example: sync FigCraft design system & EffectCraft motion artifacts back to repo
Copy-Item "C:\Users\vhorb\.intochat-aspire\brains\owner\workspace\design\IntoChat.figcraft" "design\IntoChat.figcraft" -Force
Copy-Item "C:\Users\vhorb\.intochat-aspire\brains\owner\workspace\design\assets\motion\welcome_intochat.ecproj" "design\assets\motion\welcome_intochat.ecproj" -Force
Copy-Item "C:\Users\vhorb\.intochat-aspire\brains\owner\workspace\ui\assets\lottie\welcome_intochat.lottie" "ui\assets\lottie\welcome_intochat.lottie" -Force
```

---

## 3. Canonical State-Marker & Transition Contract

1. **Asset Budget (`launch-checklist.md`):**
   - Every `.lottie` file under `ui/assets/lottie/` **MUST** be `<= 51,200 bytes` (`50 KB`).
   - **Zero** Rive packages in `ui/pubspec.yaml`.
   - Frame rate: **60 fps** (`fr: 60`), V8 motion curves (`120ms` fast, `220ms Spring(380, 32)` standard, `260ms` overlay).
2. **Named Bodymovin `markers`:**
   - Every multi-state animation encodes named markers (`{"cm": "<state>", "tm": <startFrame>, "dr": <durationFrames>}`) inside the Bodymovin JSON:
     - **Welcome Hero (`ui/assets/lottie/welcome_intochat.lottie`):**
       - `intro` (`0–48f`, one-shot): IntoChat vertical bar `|` scales in and blinks like a typing cursor.
       - `morph` (`48–84f`, transition): `|` blooms into the orbital companion halo ring.
       - `idle` (`84–204f`, seamless loop): Gentle 2s breathing pulse + 360° orbital spark.
       - `ready` (`204–264f`, one-shot): Emerald (`#12A150`) confirmation pulse.
     - **Living Mascot Rigs (`ui/assets/lottie/mascots/<id>/`):**
       - Canonical mood states: `idle`, `listening`, `thinking`, `speaking`, `acting`, `happy`, `sleeping`, `error`.
3. **Neuron-First SDUI & Flutter Runtime (`IcLottie`):**
   - C# screens emit `new Lottie(key, "assets/lottie/welcome_intochat.lottie", StateMarker: "intro", Loop: false)` ([Display.cs](../sdk/IntoChat.Sdk.UI/Controls/Display.cs)).
   - Flutter `IcLottie` ([ic_lottie.dart](../ui/lib/controls/media/ic_lottie.dart)) resolves `markerName` via `LottieComposition.getMarker(name)` (with automatic point-marker fallback to the next marker's start frame) and smoothly animates when `markerName` changes across renders.
   - **Reduced-Motion Safe:** When `UiMotion` reports reduced motion (`t.motion.micro == Duration.zero`), `IcLottie` jumps immediately to the target marker's settled frame with `0ms` animation.

---

## 4. Dynamic Runtime Color-Slot Contract (`IcLottie` / LottieFiles-Style Palettes)

Every IntoChat `.lottie` animation that adapts to the 12 V8 semantic modes (`IcSemantic`) or custom user palettes names its themeable layers/groups using these canonical slot names (resolved at runtime via `IcLottie.buildThemeDelegates` / `ValueDelegate.color` + `ValueDelegate.strokeColor`):

| Slot Name | Default Theme Binding (`IcThemeData`) | Typical Usage |
| :--- | :--- | :--- |
| `SlotInk` | `t.colors.ink` | Hero typography (`Welcome to IntoChat`), high-contrast ink |
| `SlotAccent` | `t.colors.accent` | Typing cursor `\|`, Ino's floating 3D crest, active highlights |
| `SlotAccentSoft` | `Color.lerp(t.colors.accent, t.colors.surface, 0.62)` | Soft companion shell / secondary halo tint |
| `SlotAccentDeep` | `Color.lerp(t.colors.accent, Black, 0.30)` | 3D underside bevels & deep accent shadows |
| `SlotSurface` | `t.colors.surface` | Speech bubbles & surface fills |
| `SlotDone` | `t.colors.done` | Emerald celebration / `excited` eyes |
| `SlotWarn` | `t.colors.thinking` | Golden sleeping `Z z` / thinking pulse |
| `SlotFault` | `t.colors.fault` | Coral/red `error` inverted crest & alert ring |

---

## 5. Mandatory Closed-Loop Visual QA Protocol (EffectCraft -> Flutter -> FigCraft -> Codebase)

Never ship a `.lottie` asset or update FigCraft screenshots without verifying the **actual Flutter `LottieDrawable` render**:

```text
1. Author/refactor `.ecproj` in EffectCraft (explicit `dr > 0` markers, true feature pivots — never scale eyes around canvas center `(350,350)` or parent `[0,0]` under `[350,350]`).
2. Save `.ecproj` to `design/assets/motion/<name>.ecproj` and export `.lottie` (`<= 51,200 bytes`) to `ui/assets/lottie/...`.
3. Run the git-ignored Flutter ground-truth render harness:
     cd ui && flutter test test/tools/lottie_visual_qa_test.dart --dart-define=EXPORT_LOTTIE_QA=true
4. Visually inspect every contact sheet in `ui/test/.lottie_qa/` (`welcome_intochat_sheet.png`, `mascot_<id>_sheet.png`, `ino_themes_sheet.png`, `onboarding_step1_{light,dark}.png`) across both WarmPaper Light and WarmInk Dark.
5. Only after visual QA passes 6/6: promote verified `hero_<id>.png` into `ui/assets/icons/mascots/` and sync `design/IntoChat.figcraft` via FigCraft MCP.
6. Run `flutter test test/ic_lottie_state_test.dart` (enforces size, explicit `dr > 0`, zero `PARENT_OFFSET_BUG` / `ROOT_OFFSET_BUG` / `BLINK_ANCHOR_CENTER`, and `LottieComposition` decode).
```
