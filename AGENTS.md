# IntoChat — Universal Agent Instructions (`AGENTS.md`)

This file is the canonical engineering contract for **all autonomous coding agents** (Google Stitch Loop, Jules, Antigravity, Codex, Claude, Cursor) working in `intochat/intochat`.

> **Start here for context:**
> - Product Vision (v1.0 & v2.0): [VISION.md](VISION.md) · [docs/v2/README.md](docs/v2/README.md) · [docs/research/general-intelligence.md](docs/research/general-intelligence.md)
> - Specs, ADRs & Research: [docs/specs/product-spec.md](docs/specs/product-spec.md) · [docs/adr/README.md](docs/adr/README.md) · [docs/research/benchmarks.md](docs/research/benchmarks.md)
> - Design System: [design/DESIGN.md](design/DESIGN.md) · [design/EXPORT.md](design/EXPORT.md)
> - Autonomous Workflow: [docs/guides/development-workflow.md](docs/guides/development-workflow.md)

---

## 1. 5-Layer Repository Topology (`IntoChat.slnx`)

- **`framework/src/`** — Frozen, product-agnostic `DigitalBrain` cognitive runtime (`DigitalBrain` [11 files, 307 LOC, 0 NuGet deps], `DigitalBrain.Engine`, `DigitalBrain.Runtime.Orleans`, `DigitalBrain.Testing`). **Zero product references.**
- **`sdk/`** — Public `ISoftware` SDK (`IntoChat`, `IntoChat.Sdk.*`, `IntoChat.Generators`, `IntoChat.Testing`, `IntoChat.Client`). Zero `DigitalBrain.Engine`, MEAI, OS, Host, or Kernel leaks.
- **`os/`** — Native-AOT Ring-0 supervisor (`os/IntoChat.OS`, zero Orleans/DB/AI/`software/*` refs), Native-AOT composition root (`os/IntoChat.Kernel`, zero Roslyn/collectible `AssemblyLoadContext`), and out-of-process `.pe` runner (`os/IntoChat.Sandbox`).
- **`software/<owner>/<name>/`** — Independent bounded-context `ISoftware` packages + pure `*.Contracts` + isolated `*.Tests.{Unit,Integration}` / Reqnroll `Specs/`.
- **`tools/`**, **`ui/`**, **`design/`**, **`tests/`** — Aspire projector & release packager (`tools/`), Flutter renderer (`ui/`), canonical FigCraft design system (`design/`), and architecture/integration/E2E tests (`tests/`).

---

## 2. Non-Negotiable Architectural Invariants

1. **Canonical Config Grammar:** Bind strictly to `IntoChatOS:Software:<owner>:<name>` (env: `IntoChatOS__Software__<owner>__<name>__*`). Never introduce `LegacyModuleKey`, `ModuleConfiguration`, or legacy `Modules:*` config keys.
2. **Pure `*.Contracts`:** Every `*.Contracts` assembly sets `<IntoChatOSContractsHost>true</IntoChatOSContractsHost>` and `IsAotCompatible=true`, exposes `[NeuronAlias]`/`[Signal]`/`[GenerateSerializer]` DTOs and `: IGrainWithStringKey` contracts, and has **zero** implementation references.
3. **Orleans + `DigitalBrain` Separation & Naming:**
   - Stateful domain aggregates are native Orleans `Grain`s (`Entity<TState>` in `IntoChat.Sdk.Orleans`, `Screen<TState>` in `IntoChat.Sdk.UI`). **Never** add a `Grain` or `Neuron` suffix to domain classes.
   - Reactive routing, inhibition, and plasticity live in `DigitalBrain`.
   - **Never** use `.ConfigureAwait(false)` inside grains or neurons (`DB0050`).
4. **Neuron-First UI Law:**
   - Every IntoChat UI surface MUST be driven by a C# `Screen<TState>` rendered in Flutter through `NeuronWindowScreen` → `IcViewHost`.
   - Never build parallel hardcoded Flutter feature screens, duplicate static Dart app catalogs, or hallucinated HTTP routes. Colours, radii, density, and typography come exclusively from exported FigCraft tokens (`ui/lib/theme/figcraft_tokens.g.dart` / `sdk/IntoChat.Sdk.UI/Theme/DesignTokens.g.cs`).
5. **Cloud Published Language (`intochat/cloud`):** `sdk/IntoChat.Sdk.Cloud` and `sdk/IntoChat.Sdk.Connectors` form the wire boundary with private `intochat/cloud`. Preserve backward compatibility on wire DTOs and `IntoChatOS:Software:*` keys.
6. **C#, Native AOT & Hygiene:**
   - `.NET 11` (`net11.0`, `TreatWarningsAsErrors=true`).
   - Never use `global::` aliases; never use `DateTime.UtcNow`/`DateTimeOffset.Now` (`RS0030` — inject `TimeProvider`).
   - Zero `IL2xxx`/`IL3xxx` reflection workarounds or suppressions; use source generators (`[JsonSerializable]`, `[OptionsValidator]`, `IntoChat.Generators`).
   - Test projects MUST end in `.Tests.Unit`, `.Tests.Integration`, `.Tests.E2E`, `.Tests.Browser`, or `.Tests.Hosting`. Test classes MUST be `sealed` or `abstract`.
   - Line endings: **CRLF** for `.cs`/`.csproj`/`.props`/`.slnx`/`.json`/`.md`, **LF** for `.dart`/`.yaml`/`.yml`/`.sh`/`Dockerfile*`.
7. **Zero-Trash Discipline ("New in, old out"):** Delete superseded code, dead shims, and unreferenced controls in the same PR.

---

## 3. GitHub Issue & PR Rules

- Work only on **unblocked leaf issues** (`state == open`, `blocked_by == 0`, label `agent-ready`) in the **current active Milestone**.
- Never push directly to `master`; open a PR referencing `Closes #<id>` with net LOC / trash deleted and verbatim verification outputs.
- **Dual-Agent Routing:**
  - `agent:antigravity`: Local Windows IDE (Passenger MCP, Dart MCP, live FigCraft MCP on `127.0.0.1:31607`, Windows desktop visual parity, Cloud cross-repo parity).
  - `agent:loop`: Cloud Linux sandbox (Stitch Loop / Jules — Security, Latency, Accessibility, headless `.NET 11` / Flutter Web tests, small self-contained tasks).

---

## 4. Pre-Commit Hooks & Verification Gates (Run Before Reporting Done)

Register local pre-commit hooks once per clone via [Lefthook](https://github.com/evilmartians/lefthook):

```bash
lefthook install
# Run pre-commit checks manually at any time:
lefthook run pre-commit
```

Run the matching CI gates before opening or updating a PR:

```bash
# 1. Static hygiene & formatting gates (matches .github/workflows/_ci-dotnet.yaml)
pwsh eng/verify-gates.ps1 -Phase 0 -SkipBuilds
dotnet restore IntoChat.slnx -v quiet -p:RestoreUseStaticGraphEvaluation=true
dotnet format IntoChat.slnx --verify-no-changes --no-restore --verbosity minimal
# Auto-fix C# formatting:
# dotnet format IntoChat.slnx

# 2. Targeted build (fast inner loop) or full Release build
dotnet build IntoChat.slnx -c Release

# 3. Architecture ratchets (mandatory for any structural, contract, or dependency change)
dotnet test --project tests/IntoChat.Architecture.Tests.Unit/IntoChat.Architecture.Tests.Unit.csproj -c Release

# 4. Affected unit / software tests (MTP)
dotnet test --project <path/to/Project.Tests.Unit.csproj> -c Release

# 5. Native AOT check (when touching Kernel, DI, Orleans codecs, or serialization)
dotnet publish os/IntoChat.Kernel/IntoChat.Kernel.csproj -c Release -p:IntoChatOSAot=true

# 6. Flutter format, analyzer, wire/token parity & tests (matches .github/workflows/_ci-flutter.yaml)
cd ui
dart format --output=none --set-exit-if-changed lib test
dart analyze --fatal-infos
dart run tool/generate_wire.dart --verify
flutter test --no-pub --exclude-tags golden --concurrency=4
```
