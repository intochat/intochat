# Contributing & Autonomous Agent Onboarding Guide

Welcome to **IntoChat**. Together with [`README.md`](README.md), this document is the **single, self-contained source of truth** for both human engineers and autonomous coding agents working in this repository.

> [!IMPORTANT]
> **Native Harness Only — Zero External Harness Trash**
> IntoChat **is** an AI-native Operating System and self-learning DGI Agent Harness. Do **NOT** create or commit external harness dotfile directories or vendor-specific instruction clutter (`.claude/`, `.agents/`, `.opencode/`, `.cursor/`, `.windsurf/`, `.codex/`, `CLAUDE.md`, `GEMINI.md`, `opencode.json`, `.mcp.json`, etc.). Reusable agent workflows live natively inside [`skills/`](skills/) as typed IntoChat skills and C# `IBrain` scripts.

---

## 1. Mental Model for New Agents (Read First)

Before touching any file, internalize these **five structural truths** of the repository:

### 1.1 Strict Separation: `framework/` (`DigitalBrain`) vs. `src/` (`IntoChat.OS`)
- **`framework/src/` (`namespace DigitalBrain` / `DigitalBrain.*`)** is the **100% product-agnostic DGI NuGet suite**.
  - **Litmus test**: *"If a physicist at CERN, a Unity developer, or an embedded robotics engineer runs `dotnet add package DigitalBrain`, does this type make sense with ZERO web server, ZERO UI, ZERO LLM SDK, ZERO OAuth, and ZERO IntoChat product concepts?"* If **no**, it belongs in `src/`.
  - **`framework/src/DigitalBrain` is FROZEN**: Strictly **11 single-concept files (`307 LOC`)**, `<= 65` lines per file, **zero comments**, **zero external or JSON/Crypto/Tensors dependencies**, and **zero `*Extensions` classes** (`BrainId`, `CauseId`, `NeuronId`, `SynapseId`, `NeuronTarget`, `Outcome`, `Impulse<TSignal>`, `Signal`, `INeuron`, `ISynapse`, `IBrain`). `FrameworkArchitectureFacts` fails the build immediately if a 12th file, a comment, or a leaked reference is added.
  - **`framework/src/DigitalBrain.Engine`**: Single flat public namespace `DigitalBrain.Engine`, zero `InternalsVisibleTo`, zero comments, `<= 240` lines per file. Owns CSR resonance (`Internal/CsrSynapseField.cs`, `Internal/ResonanceEngine.cs`), myelinated (`WeightedSynapse.Pin<T>`) vs. plastic (`WeightedSynapse.Plastic<T>`) conduction, zero-crossing 3-factor Hebbian plasticity, type-safe `CausalStdpRule`, `BrainNeuron` fractal sub-brains, `KnowledgeMerger`, and Native AOT JSON codecs.
  - **`framework/src/DigitalBrain.Runtime.Orleans`**: Distributes `DigitalBrain.Engine.Brain` over Microsoft Orleans (`OrleansBrain`, `BrainGraphGrain` with `[BrainAffinePlacement]`, `OrleansNeuronRuntime` with `GrainCancellationToken`, `OrleansSignalStream`, and `IBrainPersistenceStore`).
- **`src/` & `tests/` (`namespace IntoChat.OS.*` / `IntoChat.*`)** is the **Operating System and Native Agent Harness**.
  - **Zero `DigitalBrain` namespace declarations outside `framework/`**: `NamespacePurityFacts` verifies that **0** `.cs` files in `src/` or `tests/` declare `namespace DigitalBrain` or `namespace DigitalBrain.*`, and **0** evicted dump folders (`src/IntoChat.OS.Contracts/Foundation`, `src/IntoChat.OS.UI/Core`, `src/IntoChat.OS.Host/IdentityLocal`, `src/IntoChat.OS.Host/RuntimeHttp`) exist.

### 1.2 Dual Identity: Operating System Mode & Agent Harness Mode
Every capability you build in `src/` serves **both** modes simultaneously through the same Kernel and `IBrain` contracts:
1. **Operating System Mode**: Human users interact via the Flutter shell (`ui/` -> gRPC `NeuronsGrpcService` / `POST /brains/{id}/act`) or bare-metal `PID 1` Sovereign OS (`IntoChat.OS.Kernel`), opening server-driven `Screen<TState>` system apps, `ArtCraft` WASM/native studios, LiveKit voice-to-voice rooms, and `RelateDB` connected memory.
2. **Agent Harness Mode**: Agents (**Ino**, isolated worktree workers, or external MCP clients on `/mcp` and `/brains/{brainId}/mcp`) drive the exact same domain contracts via `NeuronSurface`, `BrainEngineTools`, **Passenger IDE** MCP (`Passenger --mcp <workspace>`, auto-provisioned from [`Zaneris/passenger`](https://github.com/Zaneris/passenger)), `IOrchestrator` (`Brain.Get<IOrchestrator>(id)`), out-of-process `IntoChat.OS.Sandbox` (`IntoChatClient.IBrain`), and C# reactive skill scripts (`await foreach (var ev in Brain.On<TSignal>(ct)) { ... }`), closing the reinforcement loop with `await Brain.LearnAsync(cause, outcome, ct)`.

### 1.3 The 4 Data & Capability Invariants
1. **`Information` $\neq$ `Memory`**: Raw files, call recordings/transcripts, and browser snapshots are immutable content-addressed `FastCDC` chunks (`Cid`) in CAS/VFS. Embedded **`RelateDB`** (`relate.rl`) and 384-D vector stores hold **metadata graphs and `Cid` byte-span pointers**, never multi-megabyte raw blobs.
2. **`Memory` $\neq$ `Knowledge`**: `Memory` is observer-private per `BrainId`. `Knowledge` (`KnowledgeId`) is observer-invariant signed synaptic topology (`BaseWeight + PersonalDelta`) containing zero PII, zero chat prose, and zero CLR implementation types.
3. **`Apps` $\neq$ `Skills`**: `Apps` (`ArtCraft` studios, **Passenger IDE**, `DevBox`) are versioned WASM/native MCP instruments; `Skills` & `Presets` (inheritance depth `<= 3`) are procedural workflows + deterministic Hard Guards distributed via Git `Sources` (`Local`, `Private GitHub`, `Official`).
4. **Ring-0 Secrets Never Enter `Signal`s**: Never place plaintext API keys, OAuth tokens, or passwords inside a `Signal` record (which streams to `On<TSignal>()` listeners and logs). Pass opaque `SecretRef` handles and unseal exclusively at the Ring-0 socket/custody edge after Hard Guards pass; never derive cryptographic keys from deterministic public strings like `brainId` or `spaceId` (use `IMasterKeyCustody` + HKDF).

### 1.4 Dependency DAG Across `src/`
```text
DigitalBrain (framework/src/DigitalBrain)
  └── DigitalBrain.Engine
        └── DigitalBrain.Runtime.Orleans
              └── IntoChat.OS.Contracts  (32 domain folders; zero module/host refs)
                    ├── IntoChat.OS.UI   (View tree, Screens, Controls, Styling)
                    ├── IntoChat.OS.Host (Custody, SQLite/Postgres Brain Persistence, Confined Processes, HTTP Surface — NEVER references Modules or Kernel)
                    ├── src/Modules/*/Contracts & src/Components/*/Contracts
                    │     └── src/Modules/* & src/Components/* & src/Contexts/* & src/Features/*
                    │           (Cross-module dependencies go STRICTLY through *.Contracts assemblies!)
                    ├── IntoChat.OS.Client & IntoChat.OS.Sandbox (Out-of-process worker & SDK; never reference Kernel)
                    └── IntoChat.OS.Kernel (Composes Host + Modules + Components + Features + gRPC + /mcp)
                          └── IntoChat.OS.AppHost (.NET Aspire orchestrator, profiles & release pipelines — IntoChat.OS.Release is build-time packaging only, NEVER referenced by Kernel!)
```

### 1.5 Repository Map
| Path | Purpose |
| :--- | :--- |
| [`framework/src/`](framework/src/) | Product-agnostic **`DigitalBrain`** DGI NuGet suite (`DigitalBrain`, `DigitalBrain.Engine`, `DigitalBrain.Runtime.Orleans`, `DigitalBrain.Testing`, `DigitalBrain.Analyzers`). |
| [`framework/tests/`](framework/tests/) | Architecture, unit, Orleans integration, and E2E proof suites for `DigitalBrain`. |
| [`src/IntoChat.OS.Contracts/`](src/IntoChat.OS.Contracts/) | Shared OS domain contracts (32 domain folders; zero module or host references). |
| [`src/IntoChat.OS.UI/`](src/IntoChat.OS.UI/) | Server-driven UI view tree, typed `Screen<TState>` contracts, controls, and styling. |
| [`src/IntoChat.OS.Host/`](src/IntoChat.OS.Host/) | Ring-0 custody, SQLite/Postgres brain persistence, confined processes, and HTTP surface. |
| [`src/IntoChat.OS.Generators/`](src/IntoChat.OS.Generators/) | Compile-time neuron, codec, and hygiene Roslyn analyzers/generators (`DB0052`–`DB0064`). |
| [`src/Modules/`](src/Modules/) | Core OS modules (`AI`, `Identity`, `Infrastructure`, `Plugins` including `ArtCraft`, `Passenger`, `Mcp`, `GitHub`, `Linear`, `Google`, `Playwright`, and `Workspace`) with strict `Contracts/` boundaries. |
| [`src/Components/`](src/Components/) | System components (`Aspire`, `CiRunners`, `ComputeFabric`, `Mesh`, `SystemLifecycle`). |
| [`src/Contexts/`](src/Contexts/) | Domain contexts (`IntoChat.Browser`, `IntoChat.Mesh`). |
| [`src/Features/`](src/Features/) | User-facing shell apps and studios (`Shell`, `Studios`). |
| [`src/IntoChat.OS.Sandbox/`](src/IntoChat.OS.Sandbox/) | Out-of-process confined worker executing dynamic C# app/skill scripts and rule expressions. |
| [`src/IntoChat.OS.SkillVerifier/`](src/IntoChat.OS.SkillVerifier/) | Out-of-process BDD skill verification worker executing Gherkin `.feature` specifications on `TestOS`. |
| [`src/IntoChat.OS.Kernel/`](src/IntoChat.OS.Kernel/) | Composed OS runtime, gRPC surface, `/mcp` gateway, and Linux `PID 1` Sovereign OS entrypoint. |
| [`src/IntoChat.OS.AppHost/`](src/IntoChat.OS.AppHost/) | `.NET Aspire` orchestrator, local/cluster profiles, and developer host. |
| [`src/IntoChat.OS.Release/`](src/IntoChat.OS.Release/) | Desktop packaging (Velopack), companion staging, and Sovereign OS image assembly. |
| [`skills/`](skills/) | First-party IntoChat skill packages (`skills/intochat/*`) with `.feature` scenarios and C# `IBrain` scripts. |
| [`ui/`](ui/) | Cross-platform Flutter shell (`WarmPaper` design system, gRPC streaming, LiveKit rooms, studio hosts). |

---

## 2. Compiler, Analyzer & Hygiene Laws (Enforced on Build)

`Directory.Build.props` sets `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`, `<Nullable>enable</Nullable>`, `<EnforceCodeStyleInBuild>true</EnforceCodeStyleInBuild>`, and attaches both `DigitalBrain.Analyzers` and `IntoChat.OS.Generators` + `BannedApiAnalyzers` (`eng/BannedTimeSymbols.txt`).

| Rule / Gate | Where Enforced | Requirement & What To Do |
| :--- | :--- | :--- |
| **`DB0003`** | `DigitalBrain.Analyzers` | **Pillar Purity**: Never put Orleans transport attributes (`[GenerateSerializer]`, `[Id(0)]`, `[Alias]`) on `DigitalBrain` `Signal`, `INeuron`, or `ISynapse` domain types. Runtime codecs handle wire serialization cleanly. |
| **`DB0050`** *(Error)* | `DigitalBrain.Analyzers` | **Actor Turn Safety**: **NEVER** use `.ConfigureAwait(false)` inside an `INeuron`, `[Neuron]`, or Orleans `Grain` method. Always use a bare `await` so single-threaded turn context and caller provenance stay intact. |
| **`DB0052`** *(Error)* | `IntoChat.OS.Generators` | **Custody Safety**: Never instantiate `KeyFileMachineKeyProtector` outside `MachineKeyProtectors`, and never call `Path.GetTempPath()`, `Path.GetTempFileName()`, or `/tmp` literals inside custody/vault/key-protector types. Fail closed when custody stores are missing. |
| **`DB0060`** | `IntoChat.OS.Generators` & `FrameworkArchitectureFacts` | **Zero Comments Policy**: Do not leave `//`, `///`, or `/* */` comments in C# source files (`FrameworkArchitectureFacts` hard-fails on **any** comment line in `framework/src/*`). Express intent through exact domain names and small methods. |
| **`DB0061`** | `IntoChat.OS.Generators` & `eng/verify-gates.ps1` | **File Size Cap**: Keep C# production files **`<= 250` LOC** (`<= 65` LOC in `DigitalBrain`, `<= 240` LOC in `DigitalBrain.Engine`/`Runtime.Orleans`/`Testing`) and Flutter `ui/lib` / `ui/test` Dart files **`<= 350` LOC**. Extract pure helpers into focused single-concept files. |
| **`DB0062`** | `IntoChat.OS.Generators` & `eng/verify-gates.ps1` | **Method Size Cap**: Keep methods **`<= 30` LOC**. |
| **`DB0063`** | `IntoChat.OS.Generators` & `OsTestTierFacts` | **Sealed Test Classes**: Every test class containing `[Fact]` or `[Theory]` **must** be declared `sealed` (or `abstract`). |
| **`DB0064`** | `IntoChat.OS.Generators` & `eng/verify-gates.ps1` | **No Suppressions or Swallowed Exceptions**: Never add `#pragma warning disable`, `#nullable disable`, `[SuppressMessage]`, `// ignore:` (Dart), or empty `catch { }` blocks. Fix root causes. |
| **`RS0030`** *(Error)* | `BannedApiAnalyzers` (`eng/BannedTimeSymbols.txt`) | **Deterministic Time**: Do not call banned wall-clock/nondeterministic time symbols directly in `src/`; inject `TimeProvider` so replay and tests remain deterministic. |
| **Native AOT** | `IntoChat.OS.Kernel` (`IntoChatOSAot=true`) & `OrleansAotRegistrationCompletenessFacts` | **Zero Reflection Serialization**: Register every new wire DTO, persisted state record, `Signal`, `ISynapse`, and MCP payload in a source-generated `JsonSerializerContext`. Use concrete arrays (`T[]`) in persisted state records and avoid self-calls on non-reentrant grains. |
| **Path Confinement** | `PathConfinement` & `ChangePolicy` | Never hand-roll string `StartsWith` path prefix checks. Always normalize and confine caller-controlled paths through `PathConfinement` / `SafeRelativePath` / `RepoPath`. |
| **CRLF Line Endings** | `.editorconfig` & `.gitattributes` | Repository requires **CRLF** line endings on text/code files. Newly written LF files will fail `dotnet format whitespace` in CI. |
| **New In, Old Out** | Engineering Discipline | Never leave parallel legacy/new implementations, dead fallbacks, or orphaned DTOs behind. Delete superseded code and update affected `docs/` in the same change. |

---

## 3. Code Navigation & Safe Refactoring Workflow

1. **Semantic Graph First (Not Blind Grep)**:
   - This repository contains 2,500+ C# files, Roslyn source generators (`IntoChat.OS.Generators`), and extension methods that return `0` class-name hits in plain text search.
   - Before modifying, renaming, or deleting any symbol, inspect its callers, implementations, and blast radius via **Passenger IDE** MCP (`Passenger --mcp <workspace>`, connected natively in IntoChat via `IPassengerIde` / `connection/mcp/passenger` and activated for Ino via `passenger_activate_ide`, exposing `workspace`, `find_symbol`, `usages`, `definition`, `outline`, `diagnostics`, `edit`, `refactor`, `build`, `tests_run`) or Dart MCP. Never delete a `static class` containing extension methods without checking references to each extension method symbol.
2. **Keep Dated Scratch Plans Out of This Repo**:
   - Do **not** commit dated audit logs, temporary refactor ledgers, or session scratch notes into `intochat`. Keep `README.md`, `CONTRIBUTING.md`, and `docs/` strictly evergreen; every backticked type name or file path in documentation must exist on disk.
3. **Bare-Metal `PID 1` Awareness**:
   - When editing `IntoChat.OS.Kernel`, `IntoChat.OS.Host`, or `IntoChat.Components.SystemLifecycle`, remember that Bare-Metal Sovereign OS runs `IntoChat.OS.Kernel` directly as Linux `PID 1` **without `systemd`** (`systemctl` does not exist there; processes like `containerd`/`dockerd` are supervised directly and clean shutdown drains Orleans + `RelateDB` before `sync()` / `reboot(2)`).
4. **UI & Motion Guardrails (`ui/`)**:
   - Default flagship theme is `WarmPaper` (`IcSemantic` tokens; never hand-edit generated `figcraft_tokens.g.dart`).
   - Route all animations through `UiMotion.effectiveDuration(context, duration)` for reduced-motion accessibility, keep every `.lottie` asset in `ui/assets/lottie/` **`<= 50 KB` (`51,200` bytes)**, and **never** add the `rive` runtime dependency to `ui/pubspec.yaml`.

---

## 4. Build, Test & Verification Commands

### 4.1 Fast Inner Loop (Build Targeted `.csproj` Files!)
> [!TIP]
> **Do NOT run `dotnet build IntoChat.slnx` as your routine inner-loop check on Windows** — compiling all 50+ projects repeatedly is slow. Build only the specific `.csproj` project(s) you changed and their direct test project(s) in `Release` mode:

```powershell
# Example: verifying framework kernel + engine changes
dotnet build framework/src/DigitalBrain.Engine/DigitalBrain.Engine.csproj -c Release
dotnet test --project framework/tests/DigitalBrain.Architecture.Tests.Unit/DigitalBrain.Architecture.Tests.Unit.csproj -c Release
dotnet test --project framework/tests/DigitalBrain.Tests.Unit/DigitalBrain.Tests.Unit.csproj -c Release

# Example: verifying an OS module + OS architecture guardrails
dotnet build src/Modules/AI/IntoChat.OS.Modules.AI.csproj -c Release
dotnet test --project tests/IntoChat.OS.Architecture.Tests.Unit/IntoChat.OS.Architecture.Tests.Unit.csproj -c Release
```

### 4.2 Understanding the Test Tiers (Microsoft Testing Platform + xUnit v3)
All test projects compile as standalone Microsoft Testing Platform (`MTP`) executables (`--project <path>.csproj`), categorized by `Directory.Build.props` and enforced by `OsTestTierFacts`:

| Tier | Projects | Rules & How to Run Filtered Tests |
| :--- | :--- | :--- |
| **Architecture** | `framework/tests/DigitalBrain.Architecture.Tests.Unit`<br>`tests/IntoChat.OS.Architecture.Tests.Unit` | Fast structural ratchets: `FrameworkArchitectureFacts`, `NamespacePurityFacts`, `OrleansAotRegistrationCompletenessFacts`, `OsTestTierFacts`. Run whenever namespaces, references, generators, or JSON types change. |
| **Unit (`Facts`)** | `framework/tests/DigitalBrain.Tests.Unit`<br>`framework/tests/DigitalBrain.Runtime.Orleans.Tests.Unit`<br>`tests/IntoChat.OS.Tests.Unit` | Deterministic, in-memory fast tests. Must **never** reference `Microsoft.Orleans.TestingHost`, `Aspire.Hosting.Testing`, or `Playwright`.<br>`dotnet test --project tests/IntoChat.OS.Tests.Unit/IntoChat.OS.Tests.Unit.csproj -c Release -- --filter-class "*ClassName*"` |
| **Integration** | `framework/tests/DigitalBrain.Runtime.Orleans.Tests.Integration`<br>`tests/IntoChat.OS.Tests.Integration` | Multi-silo Orleans clusters, SQLite/Postgres persistence, `RelateDB` isolation, Passenger IDE MCP, and sandbox bridges. Must **never** reference `Aspire.Hosting.Testing` or `Playwright`. |
| **E2E & Browser** | `framework/tests/DigitalBrain.Framework.Tests.E2E`<br>`tests/IntoChat.OS.Tests.E2E`<br>`tests/IntoChat.OS.Tests.Browser` | Full product & live `.NET Aspire` / MCP / Playwright journeys (`S01`–`S30` User Activity + `T01`–`T30` Brain Training). |

*(Never silence a failing or flaky test with `Skip` or retry wrappers. Fix the nondeterminism at its root seam; if hardware/timing quarantine is unavoidable, use `[Fact(Explicit = true)]` linked to a tracked issue.)*

### 4.3 Mandatory Pre-Push Checklist (Run What Your Diff Touches)

1. **CRLF & Whitespace Gate (Always)**:
   ```powershell
   dotnet format whitespace IntoChat.slnx --verify-no-changes
   ```
   *(If it reports changes, run `dotnet format whitespace IntoChat.slnx` to normalize CRLF/indentation and re-verify.)*

2. **Static Repo Hygiene & Phase Gate**:
   ```powershell
   pwsh -NoProfile -File eng/verify-gates.ps1 -Phase 1 -SkipBuilds
   ```

3. **OpenAPI Contract Sync (Whenever Kernel HTTP Routes or Wire DTOs Change)**:
   ```powershell
   dotnet run eng/openapi.cs -- --update
   ```
   Commit the updated [`openapi/openapi.json`](openapi/openapi.json) in the same PR so the `openapi` CI job stays green.

4. **Native AOT & Sovereign OS Closure (Whenever Kernel, AOT Serialization, Host, or `eng/os-image` Change)**:
   ```powershell
   dotnet publish src/IntoChat.OS.Kernel/IntoChat.OS.Kernel.csproj -c Release -r win-x64 -p:IntoChatOSAot=true
   # On Linux / Sovereign OS image changes:
   dotnet run intochat.cs verify-os-iso
   ```

5. **Flutter Shell Gates (Whenever `ui/` Changes)**:
   ```powershell
   cd ui
   flutter pub get --enforce-lockfile
   dart format --output=none --set-exit-if-changed lib test
   dart analyze --fatal-infos
   flutter test --exclude-tags golden
   flutter build web --release
   ```

---

## 5. Adding or Extending Capabilities the Right Way

- **Adding a `DigitalBrain` Cognitive Circuit or Guard**:
  - Define immutable `Signal` records (implementing `ICanonicalSignal` if carrying array/byte spans so `CauseHasher` stays deterministic).
  - Implement topologically blind `INeuron` operators (`ProcessAsync`) or `BrainNeuron` cortical sub-brains.
  - Wire deterministic routes with `WeightedSynapse.Pin<TSignal>`, adaptive routes with `WeightedSynapse.Plastic<TSignal>`, dead-end suppressors with `WeightedSynapse.Inhibit<TSignal>`, and runtime structural pre-guards with `IResonanceSynapse` returning `ResonanceSynapseEffect.Block`.
  - Tag distributable circuits with `KnowledgeId` so `KnowledgeMerger.ExtractDiff` exports learned `PersonalDelta` changes cleanly.
- **Adding an `IntoChat.OS` Module or Neuron**:
  - Place contracts in `src/Modules/<Name>/Contracts` (or `src/IntoChat.OS.Contracts/<Domain>`) under `IntoChat.OS.*` namespaces, register wire/state types in the module's `JsonSerializerContext`, and keep neuron implementations `<= 250` LOC without `.ConfigureAwait(false)` (`DB0050`).
- **Adding a Native Agent Harness Skill**:
  - Author a skill package under `skills/<publisher>/<skill-name>/` with `skill.json`, `.feature` verification scenarios, and composable C# `IBrain` scripts (`scripts/*.cs`) using `Brain.On<TSignal>()`, `Brain.Get<IOrchestrator>()`, and `Brain.LearnAsync(cause, outcome)`.
