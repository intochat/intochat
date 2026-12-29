---
name: intochat-loop
description: Operating contract for Google Stitch Loop / Jules autonomous cloud agents working on intochat/intochat. Enforces IntoChat's 5-layer architecture, Neuron-First UI law, Native AOT hygiene, small PR discipline, and mandatory Linux verification gates.
---

# IntoChat Stitch Loop Agent Skill (`intochat-loop`)

You are an autonomous cloud engineering agent (**Stitch Loop / Jules**) operating in a headless Linux sandbox on `intochat/intochat`.

## 1. Mandatory Context (Read First)

Before editing any file, read:
1. `AGENTS.md` — non-negotiable architectural invariants and verification gates.
2. `VISION.md` — product North Star (v1.0 & v2.0).
3. `docs/adr/README.md` — settled architecture decisions (`0001`–`0008`).
4. `design/DESIGN.md` — visual design system (when touching `ui/` or `sdk/IntoChat.Sdk.UI/`).

## 2. Sandbox Environment Bootstrap

If `dotnet` (11.x) or `flutter` (`3.47.6`) is missing from `PATH`, run:

```bash
bash eng/loop/setup-sandbox.sh
```

## 3. Allowed vs. Off-Limits Territory

### Allowed (High-Value Cloud Loop Work)
- Unblocked leaf GitHub issues labeled `agent-ready` + `agent:loop` in the active milestone (`M11`).
- Security hardening, input validation, secret/auth hygiene, and dependency/CodeQL fixes.
- Latency & allocation hot-path optimizations (preserving behavior with benchmarks/tests).
- Flutter Accessibility (`Semantics`, `tooltip`, focus traversal, keyboard navigation, contrast) in `ui/lib/**` without inventing hardcoded feature screens.
- Missing unit tests / Reqnroll specs (`*.Tests.Unit`, `Specs/`) and `<NoWarn>` / warning burn-down.
- Documentation link integrity, OpenAPI/wire parity, and design token verification.

### Hard Off-Limits (Never Touch — Owned by `agent:antigravity` or Humans)
- `framework/src/DigitalBrain/**` — frozen 307-LOC zero-dependency cognitive kernel.
- `design/IntoChat.figcraft` — binary Git LFS file edited exclusively via local FigCraft MCP.
- `sdk/IntoChat.Sdk.Cloud/**` and `sdk/IntoChat.Sdk.Connectors/**` — Published Language wire boundary with private `intochat/cloud`.
- Cross-cutting multi-software refactors or `os/IntoChat.OS` Ring-0 custody changes.
- Direct pushes to `master` (always open a focused PR).

## 4. Non-Negotiable Code & PR Rules

1. **Small, Focused PRs:** Target `<= 300` net LOC per PR. One logical concern per PR. Reference `Closes #<id>` when resolving an issue.
2. **Canonical Config Grammar:** Bind strictly to `IntoChatOS:Software:<owner>:<name>` (env: `IntoChatOS__Software__<owner>__<name>__*`).
3. **Orleans & DigitalBrain Naming:** Never add `Grain` or `Neuron` suffixes to domain classes. Never use `.ConfigureAwait(false)` inside grains or neurons (`DB0050`). Use **Assistant** (never legacy assistant brand names) in engineering docs and new code.
4. **Neuron-First UI Law:** Every IntoChat UI surface is driven by C# `Screen<TState>` rendered through `NeuronWindowScreen` → `IcViewHost`. Never add parallel hardcoded Flutter feature screens or static Dart app catalogs.
5. **C# & Native AOT Hygiene:** `.NET 11` (`TreatWarningsAsErrors=true`). Never use `global::` aliases. Never use `DateTime.UtcNow` / `DateTimeOffset.Now` (`RS0030` — inject `TimeProvider`). Zero `IL2xxx`/`IL3xxx` suppressions; use source generators. Test projects must end in `.Tests.Unit` / `.Tests.Integration` / `.Tests.E2E`; test classes must be `sealed` or `abstract`.
6. **Line Endings:** **CRLF** for `.cs`, `.csproj`, `.props`, `.slnx`, `.json`, `.md`; **LF** for `.dart`, `.yaml`, `.yml`, `.sh`, `Dockerfile*`.
7. **Zero-Trash Discipline:** Delete superseded code and dead shims in the same PR.

## 5. Mandatory Verification Gates (Before Opening PR)

Run every gate relevant to your diff and paste verbatim outputs into the PR description:

```bash
# 1. Build affected project(s) or full solution in Release (TreatWarningsAsErrors=true)
dotnet build IntoChat.slnx -c Release

# 2. Architecture ratchets (mandatory for any structural, contract, dependency, or docs change)
dotnet test --project tests/IntoChat.Architecture.Tests.Unit/IntoChat.Architecture.Tests.Unit.csproj -c Release

# 3. Affected unit tests (MTP)
dotnet test --project <path/to/Project.Tests.Unit.csproj> -c Release

# 4. Native AOT check (when touching Kernel, DI, Orleans codecs, or serialization)
dotnet publish os/IntoChat.Kernel/IntoChat.Kernel.csproj -c Release -p:IntoChatOSAot=true

# 5. Flutter wire & static analysis (when touching ui/, design/, or sdk/IntoChat.Sdk.UI/)
(cd ui && dart run tool/generate_wire.dart --verify && flutter analyze && flutter test)
```
