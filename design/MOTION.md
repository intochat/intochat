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

## 4. EffectCraft MCP Authoring Sequence

```text
1. open_project { new: true }
2. execute_command "comp.new" { name: "WelcomeIntoChat", width: 240, height: 240, frameRate: 60, duration: 4.4 }
3. execute_command "edit.pasteSvg" / "layer.newShape" + add_keyframe (V8 colors & 60fps easing)
4. execute_command "comp.addMarker" { time: 0.0, comment: "intro" } (repeat for morph, idle, ready)
5. render_frame at each state timestamp and visually inspect PNGs
6. save_project { path: "/workspaces/brains/owner/workspace/design/assets/motion/<name>.ecproj" }
7. execute_command "file.exportLottie" { path: "/workspaces/brains/owner/workspace/ui/assets/lottie/<name>.lottie" }
8. Sync both files to E:\intochat\intochat\, verify <= 50 KB, and run `flutter test test/ic_lottie_state_test.dart`
```
