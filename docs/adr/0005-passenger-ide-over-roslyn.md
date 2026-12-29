# ADR-0005: Use Passenger IDE MCP Instead of Custom `IntoChat.Roslyn`

- **Status:** Accepted
- **Date:** 2026-12-22
- **Horizon:** v1.0 GoLive

## Context
Maintaining a bespoke in-house Roslyn workspace and `CodeGraph` engine inside IntoChat duplicated full IDE semantics (symbol resolution, usages, call hierarchies, diagnostics, refactoring, test execution) and created heavy maintenance burden.

## Decision
Adopt **Passenger IDE MCP** (`software/zaneris/passenger`) as the canonical semantic engineering backend for **Assistant** and autonomous coding agents, retiring custom in-house `IntoChat.Roslyn` / `CodeGraph` maintenance.

## Rejected Alternatives
- **Maintaining custom `IntoChat.Roslyn` & `CodeGraph`:** Rejected due to high maintenance cost and inferior fidelity compared to a dedicated IDE MCP server.

## Consequences & Ratchet
- **Positive:** True IDE-grade symbol lookup, diagnostics, refactoring, and test execution with zero custom Roslyn workspace debt.
- **Ratchet:** `AGENTS.md` & `GEMINI.md` Passenger-first exploration rules.
