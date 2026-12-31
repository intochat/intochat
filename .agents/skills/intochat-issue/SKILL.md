---
name: intochat-issue
description: Universal GitHub Issue-driven development skill for IntoChat (INTAKE, GRILL, EXECUTE, FAST_EXECUTE, AUDIT) with Passenger MCP, Dart MCP, and full live verification gates.
---

# IntoChat Universal Issue & Delivery Skill

> **Harness baseline:** Follow [AGENTS.md](../../../AGENTS.md), [GEMINI.md](../../../GEMINI.md), [VISION.md](../../../VISION.md), and [design/EXPORT.md](../../../design/EXPORT.md).

## Modes
- **`INTAKE`**: Turn a raw user idea or bug into structured GitHub Issue(s) — Milestone → Epic → Sub-issues (`blocked by` dependencies) → `agent-ready` + executor label (`agent:antigravity` or `agent:loop`).
- **`GRILL`** *(default)*: Phase 1 discovery & code-first proposal ONLY. **STOP before editing.**
- **`EXECUTE`**: Implement an approved slice or `agent-ready` GitHub Issue, verify 100% live, and prepare PR (`Closes #<id>`).
- **`FAST_EXECUTE`**: Skip Phase 1 for clear, low-risk, well-scoped leaf tasks.
- **`AUDIT`**: Read-only findings, zero edits.

---

## Mode 1 — `INTAKE` (Universal Entry Point)
1. Ground against [VISION.md](../../../VISION.md), [docs/v2/README.md](../../../docs/v2/README.md), and [docs/specs/product-spec.md](../../../docs/specs/product-spec.md) (read only what is relevant).
2. Inspect affected code via **Passenger MCP** (`find_symbol`, `usages`, `outline`) or **Dart MCP** (`lsp`, `analyze_files`).
3. Create structured GitHub Issue(s) in `intochat/intochat` under the active Milestone (`M11` / `M12` / `M13`):
   - Multi-feature initiatives → **Epic** + child **Sub-issues** (`github-mcp-server:sub_issue_write` or `gh`).
   - Link prerequisites via native **`blocked by`** dependencies.
   - Label unblocked leaf tasks `agent-ready` + `agent:antigravity` (local IDE/FigCraft/Windows/multi-software) or `agent:loop` (cloud Linux/Security/Latency/A11y/small fixes) + `area:*`.

---

## Mode 2 — `GRILL` (Phase 1 — Discover & Propose, STOP Before Editing)
1. **Trace with MCP/LSP before proposing:**
   - **C#:** Passenger MCP (`find_symbol`, `usages`, `definition`, `outline`, `hierarchy`, scoped `diagnostics`) and `IntoChat.Architecture.Tests.Unit` ratchets.
   - **Flutter / Dart:** Dart MCP (`lsp`, `analyze_files`) and, when touching UI, `widget_inspector` (`get_widget_tree`) to confirm screens are neuron-driven (`NeuronWindowScreen` → `IcViewHost`).
2. **Load matching skills:** `orleans`, `csharp-refactoring`, `dotnet-breaking-changes`, `system-text-json-net11`, `intochat-refactor`, `technology-selection` as applicable.
3. **Present a code-first proposal (minimal prose):**
   - **Trash & Hallucination Findings:** dead widgets, fake mocks, non-existent routes, non-neuron UI bypasses.
   - **File Delta:** exact `Delete` / `Rename` / `Change` paths.
   - **`Old Code -> New Code`:** concise C# / Dart snippets for core structural changes.
   - **Open Decisions:** at most 3 concrete questions (only if genuine ambiguity exists).
4. **STOP** and wait for approval before modifying any file.

---

## Mode 3 — `EXECUTE` / `FAST_EXECUTE` (Phase 2 — Deliver & Verify 100%)
1. **Stay strictly scoped:** Apply only the approved slice. Migrate all callers, delete superseded code/trash, and add/update architecture ratchets in the same slice.
2. **Stop Conditions (halt and ask instead of guessing):**
   - Breaks or alters `IntoChat.Sdk.Cloud`, `IntoChat.Sdk.Connectors`, or `IntoChatOS:Software:*` config keys without `../cloud` parity.
   - Requires modifying frozen `framework/src/DigitalBrain`.
   - Introduces Native AOT (`IL2xxx`/`IL3xxx`) warnings, reflection workarounds, or analyzer suppressions.
   - Uncovers unexpected cross-software blast radius outside scope.
3. **Mandatory Verification Gate (NEVER report done until ALL applicable checks pass AFTER the final edit):**
   - **C# Build, Arch & Tests:** Scoped `passenger:diagnostics` (0 errors), `dotnet build IntoChat.slnx -c Release`, `IntoChat.Architecture.Tests.Unit`, affected `*.Tests.{Unit,Integration}`.
   - **Native AOT:** `dotnet publish os/IntoChat.Kernel/IntoChat.Kernel.csproj -c Release -p:IntoChatOSAot=true` (when touching Kernel, DI, Orleans codecs, or serialization).
   - **Cloud Parity:** `../cloud` build + unit tests (when `../cloud` is present locally and touching `IntoChat.Sdk.Cloud`, `IntoChat.Sdk.Connectors`, or `IntoChatOS:Software:*`).
   - **Flutter, Wire & Live UI:** `dart run tool/generate_wire.dart --verify`, `flutter analyze`, `flutter test`, plus live `widget_inspector`, OS-native desktop behavior checks (macOS/Windows/Linux windowing, WebView, shortcuts, identity), and screenshot parity against `design/IntoChat.figcraft` when touching UI.
   - **Clean Teardown:** Stop all launched background processes (`passenger:stop`) before exiting.

## Exit Report
1. **Delta:** `git diff --stat` + net LOC + trash deleted.
2. **Verification (Verbatim Evidence):** exact commands and pass/fail counts run after the final edit.
3. **PR / Issue Link:** `Closes #<id>` + any follow-ups/risks (or `None`).
