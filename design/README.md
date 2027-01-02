# IntoChat Design System

Canonical FigCraft UI kit, V8 visual design language, design tokens, and Code Connect manifest for **IntoChat OS**. Read [DESIGN.md](DESIGN.md) for visual tokens, typography, and UI voice, [EXPORT.md](EXPORT.md) for syncing FigCraft into `ui/` and `sdk/IntoChat.Sdk.UI/`, and [docs/specs/product-spec.md](../docs/specs/product-spec.md) for product behavior.

## Layout

| Path | Purpose |
| :--- | :--- |
| `IntoChat.figcraft` | Single canonical FigCraft design system & UI kit (Git LFS tracked; edited natively via FigCraft MCP) |
| `DESIGN.md` | Canonical V8 visual design language (4 collections, 12 modes, 4 font voices, Neuron-First `Ic*` rules, UI voice) |
| `EXPORT.md` | Canonical FigCraft → Flutter (`ui/lib/{theme,controls}`) & .NET (`sdk/IntoChat.Sdk.UI`) export runbook |
| `MOTION.md` | Canonical FigCraft → EffectCraft → Flutter `IcLottie` state-marker & `.lottie` authoring runbook |
| `figcraft.connect.json` | Code Connect manifest mapping FigCraft components to `IntoChat.Sdk.UI.Controls` & Flutter `controls.dart` |
| `exports/` | Read-only exports from `IntoChat.figcraft` (`figcraft_tokens.g.dart`, `figcraft_variables.json`) |
| `assets/` | Brand logos (`brand/`, `brand/artcraft-logos/`), UI icons (`icons/`), and V8 fonts (`fonts/`) |
| `plugins/` | Native FigCraft WASM plugins (`intochat-design-suite`, `intochat-review-badge`) |

## Dual-Agent Design Workflow (Antigravity + Stitch Loop)

- **Antigravity (Local Desktop + FigCraft MCP):** Edits `design/IntoChat.figcraft` natively via the local `figcraft` MCP (`/mcp/figcraft` on the running IntoChat kernel), exports tokens (`figcraft_tokens.g.dart` + `figcraft_variables.json`), runs `dart run tool/sync_tokens.dart` in `ui/`, and verifies live visual parity against the running desktop window.
- **Stitch Loop (Cloud Linux Sandbox):** Consumes the committed design contract directly from this directory (`DESIGN.md`, `figcraft.connect.json`, `exports/figcraft_variables.json`) and [docs/specs/product-spec.md](../docs/specs/product-spec.md), verifying token/wire parity via `dart run tool/generate_wire.dart --verify` and Flutter Web tests.

## Rules

- Follow [DESIGN.md](DESIGN.md) and [EXPORT.md](EXPORT.md).
- V8 Typography uses 4 font voices: `Newsreader` (Editorial), `Plus Jakarta Sans` (Display), `Inter` (UI Body), and `JetBrains Mono` (Code/KeyCap); numbers use tabular figures.
- Colours, radii, shadows, density, and motion come exclusively from exported FigCraft tokens (`ui/lib/theme/figcraft_tokens.g.dart` and `sdk/IntoChat.Sdk.UI/Theme/DesignTokens.g.cs`).
- Never parse `IntoChat.figcraft` with ad-hoc Python/shell scripts; always use native FigCraft MCP tools.
