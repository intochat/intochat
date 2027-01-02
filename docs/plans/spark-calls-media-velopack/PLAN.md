# PGX Spark, Inline Media, Calls Redesign & Linux ARM64 Velopack Plan

> **Status:** Active Execution Plan (`mac-optimizations`)
> **Scope:** Five coordinated slices covering Assistant inline media generation via `IntoChat.Sdk.Storage`, prompt/reasoning/context hardening, PersonaPlex multi-call reliability + macOS audio teardown & live device switching, FigCraft-first Calls UI redesign (`CallsScreen.cs`), and Linux ARM64 Velopack packaging for PGX Spark auto-update.

---

## Slice 1 — SDK-Backed `generate_image` Tool, Cross-Platform Chat Image Cards, Prompt Guardrails, `delta.reasoning`, `ResponseSchemaJson`, and PGX Context Clamping

- **CAS Media Serving & SDK Storage:**
  - Expose `GET /ai/media/cas/{cid}` in `software/intochat/assistant/` backed by `IFastCdcInformationStore` (`sdk/IntoChat.Sdk.Storage/Cas/`) with strict hex/CID validation so Desktop (`Windows`/`macOS`/`Linux`) and Flutter Web load generated media cleanly without embedding raw bytes in Orleans state.
  - Add `generate_image` (`AIFunction`) in `DigitalBrainToolFunctions.cs`, registered in `CapabilityRoutingContextProvider.cs` and `CapabilityIndex.cs` (`BuiltInCapabilities`) with high-recall keywords (`image`, `generate`, `logo`, `draw`, `picture`, `art`, `illustration`, `icon`, `flux`, `render`).
  - Persist PNGs into `IFastCdcInformationStore` (`/ai/media/cas/{cid}`) and best-effort write to default `IStorage` (`Generated Images/{yyyyMMdd-HHmmss}-{slug}.png`).
- **Inline Chat Image Cards & Flutter Cross-Platform Relative URL Resolution:**
  - Extend `TurnPipeline` (`TryAppendToolCard`) to emit `UiCardPayload("image_gallery", title, json)` on `generated_image` results so `ChatScreen.RenderCardNode` -> `IcImageGalleryCard` renders the image and lightbox inline in chat.
  - Teach `ui/lib/controls/media/ic_local_image_{io,stub}.dart` and `control_view_host.dart` to resolve relative `/ai/media/cas/...` URLs against the active kernel base URL + presence headers on both Desktop and Web.
- **Prompt, `ResponseSchemaJson`, `delta.reasoning` & Context Headroom:**
  - Harden `LiveBrainContextProvider.cs` to forbid simulated/bracketed tool placeholders (`[Generating...]`) and steer voice call requests to *Call Ino*.
  - Thread `ResponseSchemaJson` through `AgentTurnRequested` -> `AgentAsk.cs` -> `TurnPipeline.cs` (`ChatOptions.ResponseFormat`).
  - Map `delta.reasoning` / `delta.reasoning_content` in `IntoChatInferenceHttpClient` stream handling so `ReasoningStreamSanitizerChatClient` emits `TextReasoningContent` without altering Spark's OpenAI wire format.
  - Raise PGX `vllm` `--max-model-len` to `16384` in `eng/spark/docker-compose.pgx1.yml` and clamp `max_tokens` against remaining context in `NvidiaSparkEndpoints.RewriteChatPayload`.

---

## Slice 2 — PersonaPlex Multi-Call Reliability, macOS Dead-Channel Fix, Live Mid-Call Device Switching & Incremental Captions

- **PGX Spark PersonaPlex Bridge (`NvidiaSparkPersonaPlexBridge.cs` & `NvidiaSparkEndpoints.cs`):**
  - Serialize active voice bridges via `SemaphoreSlim` + previous-session cancellation so overlapping reconnects never collide on `pgx-2` Moshi.
  - Ensure `finally` ALWAYS cancels linked CTS and closes both `upstream` (`CloseAsync` with short timeout / `Abort()`) and `clientSocket`, catching disconnect exceptions cleanly without crashing Kestrel or wedging Moshi.
- **macOS `"Communicating on a dead channel."` & Audio Output/Input Switching (`ui/lib/runtime/media/`):**
  - Reorder `CallMediaController._teardownActiveSession()` and `RecordMicStream.stop()` so `recorder.stop()` finishes *before* cancelling the `EventChannel` stream subscription.
  - Guard `AudioPlayersAudioOut` timers/callbacks on `flush()`/`stop()`.
  - Add camera enumeration plus live mid-call `select-mic` (hot-swap `MicStream` on `/ai/talk` or LiveKit), `select-speaker`, and `select-camera` handling in `CallMediaController` & `LiveKitCallBridge`; refresh device lists whenever opening the device picker or starting a call.
  - Flush PersonaPlex `TalkReplySocketEvent` deltas incrementally on sentence boundaries or short debounce timer so live captions stream immediately into the Transcript rail under speaker `'Ino'`.

---

## Slice 3 — Calls UI Redesign (FigCraft-First -> C# `CallsScreen` + Canonical V8 `Ic*` Kit)

- Align with `design/DESIGN.md` & `design/EXPORT.md` (`WarmPaperLight` / `WarmInkDark`, V8 typography/tokens, icon-backed status pills, Neuron-First `Screen<TState>` -> `IcViewHost`).
- Check native FigCraft MCP availability (`dirty: false`) to design & export `Calls` previews when available; otherwise adhere strictly to committed `design/DESIGN.md` and `design/figcraft.connect.json` tokens without parsing `.figcraft` via scripts.
- Upgrade `software/intochat/calls/Internal/CallsScreen.cs`:
  - Resolve assistant name (`Ino`, never hardcoded `"Assistant"`).
  - Add `SelectedCamera`, `_availableCameras`, and `calls.screen.select-camera`.
  - Center & balance Lobby (hero voice card, active engine badge, pre-call device summary + `Devices` picker trigger, `Call Ino` CTA, `Voice Settings` link, group room strip).
  - Upgrade Active Call stage (responsive balanced participant cards, mute/speaking cues, instant **Mute** toggle on `btn:mic`, dedicated **Devices** popover button `btn:devices` for Mic/Speaker/Camera mid-call switching, accurate Transcript rail status).

---

## Slice 4 — Linux ARM64 Velopack Packaging & PGX Spark Auto-Update

- Fix `tools/IntoChat.Release/Distribution/FlutterToolchain.cs` to resolve `build/linux/arm64` for `ClientPlatform.LinuxArm64`.
- Add `linux-arm64` (`ubuntu-24.04-arm`) to `.github/workflows/_release-clients.yaml` and `kernel-bin-linux-arm64.tar.gz` to `.github/workflows/_release-packages.yaml`.
- Add `eng/spark/intochat-spark.service` running unified `IntoChat-linux-arm64.AppImage --headless` so `pgx-1` uses standard `VelopackAppUpdater` (`INTOCHAT_CHANNEL=stable|prerelease`).
- Add Release unit coverage in `tests/IntoChat.Tests.Unit/Release/`.

---

## Slice 5 — PGX Deployment, End-to-End Live Verification & Visual Parity Gate

- Deploy updated `--max-model-len 16384` compose + `linux-arm64` `IntoChat.Kernel` to `pgx-1`.
- Pass full Release build (`0 warnings`), Architecture, Spark, Assistant, Calls, Release unit tests, Native AOT publish, and Flutter wire/analyze/test.
- Run live macOS `dotnet intochat.cs --dev` verification:
  1. `"generate logo of intochat"` renders FLUX PNG inline in chat (`image_gallery`) + saved via `IFastCdcInformationStore`; inspect live screenshot via `read_file`.
  2. 3 consecutive PersonaPlex `/ai/talk` calls succeed cleanly with zero `"Communicating on a dead channel."` spam and live captions.
  3. Redesigned `Calls` studio Lobby, Active Stage, and `Devices` popover (`Mic` / `Speaker` / `Camera`) verified via live screenshot inspection.
- Tear down local dev processes cleanly (leaving PGX cluster running), normalize line endings, verify git hygiene, and commit on `mac-optimizations`.
