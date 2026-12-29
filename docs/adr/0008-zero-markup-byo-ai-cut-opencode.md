# ADR-0008: Zero-Markup BYO AI CLIs & Local Models (Cut `OpenCode`)

- **Status:** Accepted
- **Date:** 2026-12-20
- **Horizon:** v1.0 GoLive

## Context
Developers already pay for frontier AI subscriptions (`Claude`, `Codex`, `Gemini`, `Antigravity`, `OpenRouter`) or run local models (`Ollama` / `llama.cpp`). Supporting redundant overlapping providers bloats maintenance and settings UI.

## Decision
Support zero-markup BYO bridges for **`Gemini CLI`**, **`Antigravity`**, **`Claude Code CLI`**, **`Codex CLI`**, and **`OpenRouter`**, plus hardware-gated local **`Ollama` / `llama.cpp`** (`Muse Glimmer 1.5` up to 1M context). Explicitly **cut `OpenCode`** as redundant with `OpenRouter`.

## Rejected Alternatives
- **Maintaining a separate `OpenCode` provider adapter:** Rejected as redundant with `OpenRouter` multi-provider routing.
- **Forcing users onto a mandatory paid IntoChat cloud proxy at GoLive:** Rejected because developers demand zero-markup BYO keys and local-first privacy.

## Consequences & Ratchet
- **Positive:** 10-second developer onboarding with zero token markup and smaller provider surface area.
- **Ratchet:** `docs/specs/product-spec.md` §4 & `AiProvider` unit tests.
