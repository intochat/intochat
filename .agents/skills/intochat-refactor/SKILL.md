---
name: intochat-refactor
description: >-
  Structured refactoring runbook for the IntoChat .NET 11 + Orleans + DigitalBrain codebase.
  Use when refactoring, simplifying, extracting contracts/software, removing dead code, or
  verifying architectural ratchets across Windows, macOS, and Linux.
---

# IntoChat Refactoring Runbook

Follow this runbook for every refactoring slice in the `intochat` repository.

## 1. Ground Context Before Editing

1. Check `../RND/` (if present locally) or `VISION.md` / `docs/specs/product-spec.md` for product vision and architecture constraints when the slice touches domain boundaries, `DigitalBrain`, or `ISoftware` contracts.
2. Load companion skills as needed:
   - `csharp-refactoring` for structural, behavior-preserving C# edits.
   - `orleans` for grain/silo/persistence/serialization/timer/reminder work.
   - `dotnet-breaking-changes` if modifying `sdk/IntoChat*`, `*.Contracts`, or `IntoChat.Sdk.Wire`.
   - `system-text-json-net11` for AOT JSON serializer context changes.

## 2. Semantic Impact Analysis (Passenger MCP)

Before modifying or deleting any symbol:
1. Trace all references with `passenger:find_symbol`, `passenger:usages`, `passenger:hierarchy`, and `passenger:clones`.
2. Run scoped `passenger:diagnostics` on the target `path` or `project` (never empty solution-wide diagnostics).
3. Check `tests/IntoChat.Architecture.Tests.Unit/` (`NamespacePurityFacts`, `ContractBoundaryFacts`, `OsTestTierFacts`, `ZeroTrashArchitectureFacts`, `OrleansAotRegistrationCompletenessFacts`) so edits respect all ratchets.

## 3. Execute Minimal, Zero-Trash Edits

- **New in, old out**: Migrate all callers and delete the old implementation/shim/dead files in the same change.
- **No `global::` aliases**, **no `DateTime.UtcNow`** (inject `TimeProvider`), **no `.ConfigureAwait(false)`** inside grains/neurons (`DB0050`), **no `IL2xxx`/`IL3xxx` suppressions**.
- Keep `os/IntoChat.OS` free of Orleans/DB/AI/Software references and `os/IntoChat.Kernel` free of Roslyn/ALC.
- Keep `*.Contracts` pure (`<IntoChatOSContractsHost>true</IntoChatOSContractsHost>`, `IsAotCompatible=true`, exposing `[NeuronAlias]`/`[Signal]`/`[GenerateSerializer]` DTOs and `: IGrainWithStringKey` domain contracts, with zero implementation references).

## 4. Verification Checklist

Run in order (stop and fix all errors before re-running):

1. **Build**: `dotnet build IntoChat.slnx -c Release` (0 warnings, 0 errors).
2. **Architecture Ratchets**:
   `dotnet test --project tests/IntoChat.Architecture.Tests.Unit/IntoChat.Architecture.Tests.Unit.csproj -c Release`
3. **Affected Unit & Integration Tests**:
   `dotnet test --project <affected.Tests.Unit.csproj> -c Release`
   (and `*.Tests.Integration.csproj` when touching grains, persistence, or sandbox `.pe` flows).
4. **Native AOT Check** (if touching Kernel, serialization, or source generators):
   `dotnet publish os/IntoChat.Kernel/IntoChat.Kernel.csproj -c Release -p:IntoChatOSAot=true`
5. **Cloud Parity** (if touching `sdk/IntoChat.Sdk.Wire`, `sdk/IntoChat.Sdk.Cloud`, or `IntoChatOS:Software:*` config, when `../cloud` is present):
   `dotnet test --project ../cloud/tests/IntoChat.Cloud.Tests.Unit/IntoChat.Cloud.Tests.Unit.csproj -c Release`
6. **Delta Report**: Run `git diff --stat` and report exact files changed, net LOC delta, and test pass counts.
