---
description: IntoChat workspace architecture, invariants, tooling, and verification harness for refactoring and development.
---

# IntoChat — Antigravity Engineering & Refactoring Harness

> **Shared Contract:** Always follow [AGENTS.md](AGENTS.md) (universal agent invariants), [VISION.md](VISION.md) (v1.0 & v2.0 North Star), [design/EXPORT.md](design/EXPORT.md) (FigCraft sync), and [.agents/skills/intochat-issue/SKILL.md](.agents/skills/intochat-issue/SKILL.md) (GitHub Issue `INTAKE` / `GRILL` / `EXECUTE` workflow).

## Stack & Repository Topology

- **Stack**: `.NET 11` (`net11.0`, `TreatWarningsAsErrors=true`, `PublishAot=true` for Kernel, `EnableConfigurationBindingGenerator`), `Microsoft.Orleans.* 10.4.2`, frozen `DigitalBrain` kernel (`framework/src/DigitalBrain`, 0 NuGet deps), `xunit.v3.mtp-v2` + `Reqnroll.xunit.v3`, Flutter (`ui/`).
- **Layers (`IntoChat.slnx`)**:
  - `framework/src/` — Frozen product-agnostic `DigitalBrain` cognitive runtime (`DigitalBrain`, `DigitalBrain.Engine`, `DigitalBrain.Runtime.Orleans`, `DigitalBrain.Testing`). Zero product references.
  - `sdk/` — OS-agnostic modular SDK (`IntoChat`, `IntoChat.Sdk.{AI,Cloud,Connectors,Identity,Orleans,Sandbox,Secrets,Settings,Storage,Tools,UI}`, `IntoChat.Generators`, `IntoChat.Testing`, `IntoChat.Client`). Zero `DigitalBrain.Engine`, MEAI, OS, Host, or Kernel leaks.
  - `os/IntoChat.OS` — Ring-0 Native-AOT custody & supervisor. **Zero** `Microsoft.Orleans.*`, `DigitalBrain.Runtime.Orleans`, DB, AI, or `software/*` references.
  - `os/IntoChat.Kernel` — Native-AOT composition root (`CompiledSoftwareCatalog`). **Zero** Roslyn / collectible `AppLoadContext`.
  - `os/IntoChat.Sandbox` — Out-of-process `.pe` compiler & reactive script runner (`/compiler/compile`, `/apps/{deploy,dispatch,unload}`, `/rules/evaluate`, `/skills/verify`).
  - `software/<owner>/<name>/` — Independent bounded-context `ISoftware` packages (including separate packages for independently updatable apps such as `tasks`, `markdraw`, `calculator`, `gallery`) + pure `*.Contracts` + isolated `*.Tests.{Unit,Integration}`.
  - `tools/` — `IntoChat.Aspire` (`AspireSoftwareProjector`) and `IntoChat.Release`.
  - `tests/` — `IntoChat.Architecture.Tests.Unit` (permanent ratchets), `IntoChat.Tests.{Unit,Integration,E2E,Support}`.

## Non-Negotiable Architectural Invariants

1. **Canonical Config Grammar**: Bind strictly to `IntoChatOS:Software:<owner>:<name>` (env: `IntoChatOS__Software__<owner>__<name>__*`). Never introduce `LegacyModuleKey`, `ModuleConfiguration`, or legacy `Modules:*` config keys.
2. **Pure `*.Contracts`**: Every `*.Contracts` assembly sets `<IntoChatOSContractsHost>true</IntoChatOSContractsHost>` and `IsAotCompatible=true`, exposes `[NeuronAlias]`/`[Signal]`/`[GenerateSerializer]` DTOs and `: IGrainWithStringKey` domain contracts, and has **zero** implementation references. Never copy-paste `Contracts/External/**` or fake `*HostShims*`.
3. **Orleans + DigitalBrain Separation & Naming**:
   - Stateful domain aggregates are native Orleans `Grain`s (`IPersistentState<TState>`, native timers/reminders) hosted via `software/microsoft/orleans` (`OrleansSoftware : ISoftware`).
   - **Never add `Grain` or `Neuron` postfix** to domain classes (e.g., `ArtCraftStudio`, `Conversation`, `Assistant` — never `ArtCraftStudioGrain`); SDK base classes use `Entity<TState>` (`IntoChat.Sdk.Orleans`) and `Screen<TState>` (`IntoChat.Sdk.UI`).
   - Reactive routing, inhibition, and plasticity live in `DigitalBrain` (`IBrain`, stateless `INeuron`, `BrainGraphGrain`, `.pe` `Brain.On<T>()` scripts).
   - No `.ConfigureAwait(false)` inside grains/neurons.
4. **Cloud Boundary (`E:\intochat\cloud`)**: `sdk/IntoChat.Sdk.Cloud` and `sdk/IntoChat.Sdk.Connectors` form the Published Language for the 3-container topology (`IntoChat.Cloud.Host`, `IntoChat.OS.Kernel`, `IntoChat.OS.Sandbox`). Any wire or config-key change must preserve Cloud compatibility and pass `E:\intochat\cloud` unit tests.
5. **C# & AOT Hygiene**:
   - Never use `global::` namespace aliases; use normal `using` directives or clean `using` aliases.
   - Never use `DateTime.UtcNow` / `DateTimeOffset.Now` (`RS0030`); inject `TimeProvider`.
   - Zero `IL2xxx`/`IL3xxx` reflection workarounds or suppressions; use source generators (`[JsonSerializable]`, `[OptionsValidator]`, `IntoChat.Generators`).
   - All test projects MUST end in `.Tests.Unit`, `.Tests.Integration`, `.Tests.E2E`, `.Tests.Browser`, or `.Tests.Hosting` (never bare `.Tests`, which maps to `Legacy` and is skipped in CI). Test classes must be `sealed` or `abstract`.
6. **Zero-Trash Discipline ("New in, old out")**: Never leave unused abstractions, dead shims, or unmigrated callers behind. Delete superseded code in the same slice and report `git diff --stat`.

## Tooling, Grilling & Skills Routing

- **C# Exploration (Primary)**: Always use **Passenger MCP** (`find_symbol`, `usages`, `definition`, `outline`, `hierarchy`, `clones`, scoped `diagnostics` with explicit `path`/`project`) before grilling or editing.
- **Grilling & Refactoring Proposal Style (Code-First, Less Text)**:
  - Always load and apply the **`orleans`** skill + relevant **`.NET` skills** (`csharp-refactoring`, `csharp-expert`, `dotnet-breaking-changes`, `system-text-json-net11`, `dotnet-test-runner`, `dotnet-testability`) alongside Passenger MCP when grilling or proposing refactors.
  - Keep prose minimal. Always show concrete **Deleted / Renamed / Changed** file lists and side-by-side **`Old Code -> New Code`** C# examples so every change is unambiguous before execution.
- **Installed Skills (Load On Demand)**:
  - `intochat-refactor` — End-to-end IntoChat refactoring runbook and verification gates.
  - `csharp-refactoring` — Behavior-preserving C# refactoring safety gates.
  - `csharp-expert` — Idiomatic C# / .NET / Native AOT guidance.
  - `orleans` — Microsoft Orleans 10.x grain, persistence, serialization, streaming, and testing patterns.
  - `dotnet-breaking-changes` — Public API / `*.Contracts` / `IntoChat.Sdk.Cloud` compatibility checks.
  - `system-text-json-net11` — .NET 11 AOT `System.Text.Json` source generation.
  - `dotnet-test-runner` & `dotnet-testability` — MTP test execution and test isolation patterns.

## Verification Gates (Required Before Reporting Done)

Register local pre-commit hooks once per clone (`lefthook install`) and run `lefthook run pre-commit` before committing. Run the narrowest matching gates and never claim done with warnings or failing tests:

```powershell
# 1. Static hygiene & full C# formatting gates (matches .github/workflows/_ci-dotnet.yaml)
pwsh eng/verify-gates.ps1 -Phase 0 -SkipBuilds
dotnet restore IntoChat.slnx -v quiet -p:RestoreUseStaticGraphEvaluation=true
dotnet format IntoChat.slnx --verify-no-changes --no-restore --verbosity minimal

# 2. Solution Release build (TreatWarningsAsErrors=true)
dotnet build IntoChat.slnx -c Release

# 3. Architecture ratchets (mandatory for any structural/dependency/contract change)
dotnet test --project tests/IntoChat.Architecture.Tests.Unit/IntoChat.Architecture.Tests.Unit.csproj -c Release

# 4. Affected software or repo tests (MTP)
dotnet test --project <path/to/Project.Tests.Unit.csproj> -c Release
dotnet test --solution IntoChat.slnx -c Release --no-build -p:IntoChatOSNightly=false -p:IntoChatOSOnlyTier=Unit

# 5. Native AOT check (when touching Kernel, DI, Orleans codecs, or serialization)
dotnet publish os/IntoChat.Kernel/IntoChat.Kernel.csproj -c Release -p:IntoChatOSAot=true

# 6. Flutter format, analyzer & tests (when touching ui/)
Set-Location ui
dart format --output=none --set-exit-if-changed lib test
dart analyze --fatal-infos
flutter test --no-pub --exclude-tags golden --concurrency=4

# 7. Cross-repo Cloud parity (when touching IntoChat.Sdk.Cloud/Connectors or IntoChatOS:Software:* env keys)
dotnet build E:\intochat\cloud\IntoChat.Cloud.slnx -c Release
dotnet format E:\intochat\cloud\IntoChat.Cloud.slnx --include src/ tests/ --verify-no-changes --no-restore --verbosity minimal
dotnet test --project E:\intochat\cloud\tests\IntoChat.Cloud.Tests.Unit\IntoChat.Cloud.Tests.Unit.csproj -c Release
```
