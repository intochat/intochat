# Sculta 3D Integration Plan for IntoChat (ArtCraft + Flutter)

This document summarizes the licensing, technical architecture, and cross-platform Flutter 3D visualization options for integrating [`wrong-nebula/sculta`](https://github.com/wrong-nebula/sculta) into IntoChat alongside existing ArtCraft studios.

---

## 1. What Is Sculta?

- **Repository:** <https://github.com/wrong-nebula/sculta>
- **License:** **GNU General Public License v3.0 (GPL-3.0)** (free and open-source, strong copyleft)
- **Tech Stack:** ~1.2 MB pure-Rust, headless 3D B-rep modeling and CAD engine designed for AI agents, providing both a **CLI** and an **MCP server**.
- **Supported Formats:**
  - **Mesh / 3D Web:** `.glb`, `.gltf` (glTF 2.0 with PBR materials and auto-generated LSCM UVs), `.stl`, `.obj`
  - **CAD / Other:** `.step`, `.3mf`, `.svg`, `.png` (rendered preview), `.blend` (export-only)

---

## 2. Licensing Considerations (MIT vs. GPL-3.0)

IntoChat is **MIT-licensed** (`LICENSE`), while `sculta` is **GPL-3.0**:

- **Keep `sculta` out-of-process:** Do **not** compile or link `sculta`'s Rust code directly into IntoChat's own binaries, as that would trigger GPL-3.0 copyleft on the combined work.
- **Aggregate / Container Isolation:** Running `sculta` as a separate container or sidecar process communicating over standard CLI, stdio MCP, or HTTP (matching IntoChat's existing ArtCraft container hosting in `src/IntoChat.OS.AppHost/Hosting/Modules/ArtCraft/ArtCraftModuleHosting.cs`) keeps it cleanly separated so IntoChat itself can remain MIT-licensed.
- **Distribution Obligations:** If IntoChat distributes `sculta` binaries or Docker images containing `sculta`, you must comply with GPL-3.0 for `sculta` itself:
  - Include the GPL-3.0 license text and copyright notices.
  - Provide or offer the corresponding source code for the exact `sculta` build shipped (including any modifications made to `sculta`).

*(Note: This is standard GPL-3.0 engineering guidance, not formal legal advice.)*

---

## 3. End-to-End Integration Architecture

Because `sculta` is headless (no GUI of its own), it pairs with a lightweight 3D viewer using **`.glb`** as the live exchange format:

1. **Backend (`sculta` Container + MCP):**
   - Host `sculta` as an isolated ArtCraft studio container.
   - Expose its modeling tools through IntoChat's MCP layer (similar to `src/IntoChat.OS.Kernel/Mcp/Tools/ArtCraftTools.cs`).
   - When an agent creates or edits a 3D model, `sculta` evaluates the script and writes `model.glb` (plus an optional `preview.png`) into the studio workspace.
2. **Live Update Notification:**
   - The kernel notifies the Flutter shell via `IStudioDocumentNotifier` whenever `model.glb` updates.
3. **Frontend 3D Viewport:**
   - The viewport reloads the updated `.glb` in-place while preserving camera orbit/zoom state.

---

## 4. Cross-Platform Flutter 3D Visualization Options

IntoChat's Flutter shell (`ui/pubspec.yaml`) targets multiple platforms including **Windows** (`webview_windows`) and **Web** (`web`). Below is how the main free, open-source visualization approaches compare across all 6 Flutter platforms.

### Platform Support Matrix

| Approach | License | Windows | macOS | Linux | Web | iOS | Android | Trade-offs |
| :--- | :--- | :---: | :---: | :---: | :---: | :---: | :---: | :--- |
| **ArtCraft Web Studio** (Three.js / `<model-viewer>` web bundle in WebView / iframe) | MIT / Apache-2.0 | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | **Most reliable across all devices.** Zero native C++/GPU build issues in Flutter, identical WebGL rendering everywhere, matches existing ArtCraft web studios. |
| **`three_js`** (`pub.dev`) | MIT | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | **Pure Flutter/Dart API** across all 6 platforms (via `flutter_angle` on desktop/mobile and WebGL2 on Web). Needs native ANGLE bindings on desktop/mobile and `gles_bindings.js` on Web. |
| **`thermion_flutter`** (`pub.dev`) | Apache-2.0 | ✅ | ✅ | ⚠️ | ✅ | ✅ | ✅ | **Best PBR visual quality** (Google Filament C++/WASM engine). Ships larger native/WASM binaries; Linux support is less turnkey. |
| **`model_viewer_plus` / `flutter_3d_controller` / `o3d`** (`pub.dev`) | Apache-2.0 / MIT | ❌ | ⚠️ | ❌ | ✅ | ✅ | ✅ | Easy drop-in on mobile/web, but relies on `webview_flutter`, which does not support Windows desktop out of the box. |

### Option Details

1. **ArtCraft Web Studio Bundle (Recommended for Studio Tabs)**
   - Serve a small static **Three.js** (or `<model-viewer>` / Online 3D Viewer) web bundle alongside the `sculta` container.
   - Provides a full Blender-style viewport (orbit/pan/zoom, grid & axes, wireframe/solid/matcap shading, scene hierarchy, measurements) with zero native Flutter dependencies.
   - Plugs directly into IntoChat's existing ArtCraft web studio hosting and `webview_windows` / `web` / mobile WebView shell.

2. **`three_js` (`pub.dev`, MIT — Recommended for Native Flutter / Inline Chat Previews)**
   - Pure Dart port of Three.js supporting `GLTFLoader`, `STLLoader`, `OBJLoader`, orbit controls, grid/axis helpers, wireframe toggles, and object picking.
   - Covers all 6 Flutter platforms under an MIT license, allowing Flutter UI overlays directly on top of the 3D canvas or inline 3D previews inside chat messages.

3. **`thermion_flutter` (`pub.dev`, Apache-2.0 — Best for High-Fidelity PBR)**
   - Wraps Google's **Filament** real-time physically based rendering engine.
   - Ideal if photorealistic PBR lighting, IBL/skyboxes, and native scene-graph performance are top priorities (with the caveat of larger native/WASM binaries and limited Linux support).

---

## 5. Summary Recommendation

- **For an ArtCraft 3D Studio tab:** Run `sculta` in an isolated ArtCraft container (respecting GPL-3.0 separation) and serve a lightweight **Three.js web studio bundle** that hot-reloads `model.glb` across Windows, macOS, Linux, Web, iOS, and Android.
- **For inline 3D previews in chat or native Flutter overlays:** Use **`three_js`** (`pub.dev`, MIT) to render `.glb` / `.stl` / `.obj` natively across all 6 platforms.
