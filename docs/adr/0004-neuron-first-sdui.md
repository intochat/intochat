# ADR-0004: Enforce Neuron-First Server-Driven UI (SDUI)

- **Status:** Accepted
- **Date:** 2026-12-22
- **Horizon:** v1.0 & v2.0

## Context
Building parallel hardcoded Flutter feature screens duplicates business logic, breaks cross-platform consistency, and prevents **Assistant** and runtime `.pe` scripts from inspecting or composing UIs uniformly.

## Decision
Every IntoChat UI surface MUST be driven by a C# `Screen<TState>` (`sdk/IntoChat.Sdk.UI`) rendered in Flutter strictly through `NeuronWindowScreen` → `IcViewHost` → `Ic*` controls styled exclusively by exported FigCraft tokens (`figcraft_tokens.g.dart` / `DesignTokens.g.cs`).

## Rejected Alternatives
- **Hardcoded Flutter feature screens & static Dart app catalogs:** Rejected because they bypass `DigitalBrain` state/signals and duplicate app metadata.

## Consequences & Ratchet
- **Positive:** 100% parity across desktop, web, and bare-metal `ui/drm`; live **Assistant** UI inspection and app forking.
- **Ratchet:** `DesignTokenParityFacts`, `ZeroEmojiInScreenTreesFacts`, and `dart run tool/generate_wire.dart --verify`.
