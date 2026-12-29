# IntoChat Design System

Canonical FigCraft UI kit, design tokens, product behavior specification, and Code Connect manifest for **IntoChat OS**. Read [SPEC.md](SPEC.md) for product behavior decisions, [DESIGN.md](DESIGN.md) for the IntoChat design language (tokens, type, layout, components, and states), and [EXPORT.md](EXPORT.md) for syncing FigCraft into `ui/` and `sdk/IntoChat.Sdk.UI/`.

## Layout

| Path | Purpose |
| :--- | :--- |
| `IntoChat.figcraft` | Single canonical FigCraft design system & UI kit (Git LFS tracked; edited natively via FigCraft MCP) |
| `DESIGN.md` | IntoChat design language specification (WarmPaper/WarmInk modes, V8 typography, layout, states) |
| `SPEC.md` | Product behavior specification and interaction decisions |
| `EXPORT.md` | Canonical FigCraft → Flutter (`ui/lib/{theme,controls}`) & .NET (`sdk/IntoChat.Sdk.UI`) export runbook |
| `SCENARIOS.md` | Canonical scripted UX scenarios and card inventory |
| `figcraft.connect.json` | Code Connect manifest mapping FigCraft components to `IntoChat.Sdk.UI.Controls` & Flutter `controls.dart` |
| `exports/` | Read-only exports from `IntoChat.figcraft` (`figcraft_tokens.g.dart`, `figcraft_variables.json`) |
| `assets/` | Brand logos (`brand/`, `brand/artcraft-logos/`), UI icons (`icons/`), and V8 fonts (`fonts/`) |
| `docs/` | Reference copy and supporting design specs |
| `plugins/` | Native FigCraft WASM plugins (`intochat-design-suite`, `intochat-review-badge`) |

## Dual-Agent Design Workflow (Antigravity + Stitch Loop)

- **Antigravity (Local Desktop + FigCraft MCP)**: Edits `design/IntoChat.figcraft` natively via the local `figcraft` MCP (`http://127.0.0.1:31607/servers/figcraft/mcp`), exports tokens (`figcraft_tokens.g.dart` + `figcraft_variables.json`), runs `dart run tool/sync_tokens.dart` in `ui/`, and verifies live visual parity against the running desktop window.
- **Stitch Loop (Cloud Linux Sandbox)**: Cannot reach local `127.0.0.1:31607`, so it consumes the committed design contract directly from this directory (`DESIGN.md`, `SPEC.md`, `figcraft.connect.json`, `exports/figcraft_variables.json`) and verifies token/wire parity via `dart run tool/generate_wire.dart --verify` and Flutter Web tests.

## Rules

- Follow [DESIGN.md](DESIGN.md) and [EXPORT.md](EXPORT.md).
- V8 Typography uses 4 font voices: `Newsreader` (Editorial), `Plus Jakarta Sans` (Display), `Inter` (UI Body), and `JetBrains Mono` (Code/KeyCap); numbers use tabular figures.
- Colours, radii, shadows, density, and motion come exclusively from exported FigCraft tokens (`ui/lib/theme/figcraft_tokens.g.dart` and `sdk/IntoChat.Sdk.UI/Theme/DesignTokens.g.cs`).
- Never parse `IntoChat.figcraft` with ad-hoc Python/shell scripts; always use native FigCraft MCP tools.
