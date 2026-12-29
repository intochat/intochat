# IntoChat Product & Feature Specification

- **Status:** Active
- **Related:** [VISION.md](../../VISION.md) · [design/DESIGN.md](../../design/DESIGN.md) · [digitalbrain-spec.md](digitalbrain-spec.md)

---

## 1. Dual Windowing Posture & Workspace Ergonomics

- **Host OS Native-First Mode (`HostOsShellMode` — Windows, macOS, Linux):** Launches directly into **Main Chat** without trapping users inside a desktop-in-desktop shell. Respects native `Alt+Tab` / `Cmd+Tab`, OS window snapping, and multi-monitor workflows.
- **Sovereign Desktop / Web Mode (`LiveDesktopShell` & `ui/drm`):** Full self-contained window manager (draggable/resizable cards, Dock, notification/token/job widgets, `<1024px` Focus Mode, `Alt+\`` window cycling) for browser tabs and bare-metal Linux `PID 1` KMS/EGL appliances.
- **Split-Pane Canvas + True Native Windows:**
  - Right Split-Pane Canvas (`Cmd+\` / `Ctrl+\`) docks any tool, artifact, or studio beside Chat (`Preview | Diff | Logs`) with an active context chip (`Editing: <document>`).
  - 1-click Pop-Out opens any `ISoftware` app (`GridCraft`, `PhotoCraft`, `FigCraft`, `FilmCraft`, `Codebase`, `Files`, `Data Studio`, `Notes & Recorder`, `Marketplace`, `Settings` `Cmd+,`) in its own independent native OS window with live bidirectional `DigitalBrain` state sync.
- **System Tray, Companion Orb & 100% Keyboard Control:** Native menu bar / tray popover, opt-in floating Companion Orb, and full keyboard reachability across sidebars, CommandPalette, and inline cards.

---

## 2. Universal Command Palette (`CommandPalette`)

- Instant summon via `Cmd+K` / `Ctrl+K`, `/` (when no text input has focus), or global OS hotkey (`Ctrl+/+/`).
- Unified fuzzy hub for launching `ISoftware` apps/studios, jumping across Chat sessions/history, searching local & Cloud files (`Enter` opens, `Shift+Enter` attaches), toggling Settings rows in place, quick commands (`>`), inline math (`=`), pasting `owner/app` links for install review, and direct `"Ask Ino"` dispatch (`Cmd+Enter`).

---

## 3. Unified Chat, Voice/Video Calling & Co-Presence

> **Product Persona Note:** The built-in **Assistant** (`software/intochat/assistant`) ships with the default user-facing persona name **`Ino`** (customizable by the user). Engineering specs and docs refer to it simply as **Assistant**.

### 5 Unified Messaging Modes with Explicit `ThreadTrustPosture`
Every thread displays an immutable trust badge (**`OwnerTrusted`** vs. **`CrossBrainShared · E2EE`**):
1. **Direct **Assistant** (`OwnerTrusted`):** Sovereign assistant with `@` file/image attachments, `VoiceClipCard`, right-side live artifact drawer, and keyboard-docked interactive cards (`Choice`, `Approval` with inline-editable pre-filled fields, `Change Preview`, `Table`, `Chart`, `Job Progress`, `Credential Request`, `App Install`).
2. **Custom `@Specialist` Bots (`OwnerTrusted`):** Purpose-built assistants (`+ New Specialist / Import SKILL.md`) with scoped tool permissions and isolated `memory/bots/{handle}` overlays.
3. **Multi-Agent Squad Rooms (`OwnerTrusted`):** Collaborative rooms seating **Assistant** Lead with specialist agents, `@mention` pills, parallel `JobCard` progress bars, and a Squad Plan drawer.
4. **1:1 Friend DMs (`CrossBrainShared · E2EE`):** End-to-end encrypted messaging with 24h tabular Friend Codes, `@handle` lookup, voice clips, attachments, replies, and reactions.
5. **Encrypted Group Rooms & Native `Spaces` (`CrossBrainShared · E2EE`):** Multi-human rooms and community/team Spaces (`#text`, threads, `Posts`, LiveKit voice/screen-share) where `SharedRoomAgentPolicy` confines **Assistant** strictly to room-only tools — never exposing the host's private Memory, files, or Vault.

### Full-Duplex Voice Mode, Calling & Notes Recorder
- **Live 1:1 Voice Mode:** Sub-400ms full-duplex voice with `<150ms` barge-in, supporting cloud realtime (`ModelRole.Talk`) and 100% offline local cascaded voice (`Silero VAD` → `Whisper` STT → **Assistant** → `Kokoro 82M` / `Supertonic 3` TTS).
- **Multi-Party Calls (`intochat/calls` + LiveKit):** WebRTC rooms, shareable invite codes, per-participant live captions, speaker-attributed **Assistant** tool authority, and idempotent per-participant memory sync.
- **Notes & Meeting Recorder:** 1-click live local transcription; recordings `> 20s` auto-save structured notes to Memory (`source: recorder`), while `< 20s` act as ephemeral dictation.

---

## 4. Universal AI Model Fabric

- **Zero-Markup BYO CLI Subscriptions:** First-class bridges for **`Gemini CLI`**, **`Antigravity`**, **`Claude Code CLI`** (`~/.claude`), and **`Codex CLI`** (`~/.codex`). *(`OpenCode` is explicitly excluded as redundant with `OpenRouter`.)*
- **BYO API Keys & Optional IntoChat Cloud:** Google Gemini API, Anthropic, OpenAI, xAI, Azure AI Foundry, OpenRouter, custom OpenAI-compatible servers, and optional IntoChat Cloud Pro (`ComputeProxyModule` keeping secret custody & approvals strictly local).
- **Hardware-Gated Local Models:** Built-in `Ollama`, `llama.cpp`, `FoundryLocal`, and `SherpaOnnx` management with pause/resume HTTP `Range` downloads, `1.15x` disk preflight, 4-tier VRAM fit cards (`Fit.Good`, `Fit.Slow`, `Fit.WontFit` supporting `1.7B–15B` up to `Muse Glimmer 1.5` 30B / 1M context), dynamic `<= 12`-tool `CapabilityBelt`, and `ToolCallRecoveryChatClient`.

---

## 5. Bidirectional MCP Architecture & `ArtCraft` Studio Suite

- **Outbound MCP Supervisor:** Unified `McpClientPool` supporting `stdio`, Streamable-HTTP/SSE, and zero-Docker WebView loopback RPC with auto-wake handshakes (`WindowMounted`/`WebBridgeReady`) and granular `McpConfirmationGate` policies.
- **Inbound `IntoChat MCP` Server:** Production Streamable-HTTP `POST /mcp` and `/brains/{brainId}/mcp` exposing `NeuronSurface` (`neurons_list`, `neurons_search`, `neurons_get`, `neurons_call`), signal watches, memory, orchestration, and mounted `ISoftware` contracts with strict `CallerAuthority` isolation.
- **Clean-Room `ArtCraft` Studios (Zero Docker Required):** `GridCraft`, `PhotoCraft`, `FigCraft`, `FilmCraft`, `VectorCraft`, `LightCraft`, `EffectCraft`, `DesignCraft`, `PdfCraft`, `WordCraft`, `DeckCraft`, `SoundCraft`, `SolidCraft`, `Sculta`, and `Passenger` IDE — each opening in split-pane or native windows and exposing typed contracts + MCP tools to **Assistant**.
