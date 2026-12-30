# Batch 2 — Performance & Concurrency Hardening

> **PRs Migrated:** `#1082`, `#1084`, `#1085`, `#1087` *(4 PRs)*
> **Target Branch:** `feat/pgrust-default-and-dynamic-ports`
> **Commit Message:** `perf(orleans,storage,ai,os): async capability bindings, [ReadOnly] storage & bounded parallel discovery`

---

## 1. Grill Findings & Orleans 10 Best-Practice Audits

1. **`#1082` (`KernelCapabilityConnections.Bind<TCapability>`):**
   - Eliminates sync-over-async `.AsTask().GetAwaiter().GetResult()` inside `EnsureAuthorizedOwnerOrBinding` (which blocked threads across up to 5 sequential Orleans grain RPCs).
   - Change `Bind<TCapability>` to `async Task<TCapability>` and `EnsureAuthorizedOwnerOrBindingAsync`. Clean, minimal (`+20/-8` prod LOC).
2. **`#1084` (`OsKernel.InstancesIn`):**
   - Replaces sequential `foreach` over `IInstanceDirectory.List()` grain RPCs with bounded `Parallel.ForEachAsync` (`MaxDirectoryReadConcurrency = 12`) when `type is null`.
   - Preserves fast paths for filtered (`type is not null`), empty, and single-type calls, deterministic indexed output order, and `CancellationToken` propagation. Zero `.ConfigureAwait(false)` inside grains.
3. **`#1085` (`IStorage` `[ReadOnly]`, Drive Parent Memoization & `Files` Parallelism):**
   - Marks `IStorage.Describe` and `IStorage.Ancestors` with `[ReadOnly]` (`Orleans.Concurrency.ReadOnlyAttribute`) so Orleans storage grains interleave concurrent read lookups.
   - **Mandatory Orleans Audit:** Before applying `[ReadOnly]`, inspect `LocalDiskStorage`, `GoogleDriveStorage`, and `CloudDriveStorage` to confirm `Describe` and `Ancestors` perform **zero** unsafe mutable field/state writes across `await`.
   - Add `StorageExtensions.ResolveAncestorsBatchAsync` (default `SemaphoreSlim` cap = 8, index-preserving).
   - Add thread-safe parent-chain memoization in `GoogleDriveApiClient.cs`.
   - **Branch Adaptation:** `FilesCatalogBuilder.cs` and `FilesExplorer.cs` were heavily refactored on `feat/pgrust-default-and-dynamic-ports` (native FS, `FilesViewBuilder.cs`, `DigitalBrain` file signals). Adapt parallel mount discovery cleanly to the current `FilesCatalogBuilder` / `FilesExplorer` structure without regressing `FilesPickerAndOpenIntentFacts`.
4. **`#1087` (Bounded Parallel Tool-Source & MCP Discovery):**
   - Replaces sequential discovery waterfalls in `NeuronTypeSearch.cs`, `ToolCapabilitySource.cs`, `CapabilityIndex.cs`, and `CapabilityRoutingContextProvider.cs` with bounded `SemaphoreSlim(8)` parallel fan-out preserving deterministic positional ordering, first-wins name deduplication, cross-brain security enforcement, and failure isolation.
   - **CRITICAL ORLEANS FIX (`DB0050`):** Our diff audit flagged 11 `.ConfigureAwait(false)` occurrences in `#1087`. Verify **zero** `.ConfigureAwait(false)` are placed inside Orleans grain `CapabilityIndex` (only allowed in non-grain `os/IntoChat.OS` classes `NeuronTypeSearch` and `ToolCapabilitySource`!).

---

## 2. File Delta

- **Add:**
  - `tests/IntoChat.Tests.Unit/Kernel/Capabilities/KernelCapabilityConnectionsFacts.cs`
  - `tests/IntoChat.Tests.Unit/Kernel/OsKernelInstancesInFacts.cs`
  - `tests/IntoChat.Tests.Unit/Storage/StorageParallelAncestorsFacts.cs`
  - `software/google/drive/Specs/GoogleDriveAncestorsAndSearchFacts.cs`
  - `software/intochat/files/Specs/FilesParallelismFacts.cs`
  - `software/intochat/assistant/Specs/ToolSourceDiscoveryConcurrencyFacts.cs`
  - `tests/IntoChat.Tests.Unit/Modules/Tools/ToolCapabilitySourceConcurrencyFacts.cs`
- **Change:**
  - `os/IntoChat.OS/Provisioning/Capabilities/KernelCapabilityConnections.cs`
  - `software/microsoft/orleans/Kernel/OsKernel.cs`
  - `sdk/IntoChat.Sdk.Storage/IStorage.cs`
  - `software/google/drive/Internal/GoogleDriveApiClient.cs`
  - `software/intochat/files/Internal/FilesCatalogBuilder.cs`
  - `software/intochat/files/Internal/FilesExplorer.cs`
  - `os/IntoChat.OS/Custody/Host/Kernel/NeuronTypeSearch.cs`
  - `os/IntoChat.OS/Provisioning/Mcp/Tools/ToolCapabilitySource.cs`
  - `software/intochat/assistant/Internal/Capabilities/CapabilityIndex.cs`
  - `software/intochat/assistant/Internal/Context/CapabilityRoutingContextProvider.cs`

---

## 3. Verification Gate (Mandatory Before Commit)

```powershell
dotnet build IntoChat.slnx -c Release -p:UseSharedCompilation=false
dotnet test --project tests/IntoChat.Architecture.Tests.Unit/IntoChat.Architecture.Tests.Unit.csproj -c Release --no-build
dotnet test --project tests/IntoChat.Tests.Unit/IntoChat.Tests.Unit.csproj -c Release --no-build -- --filter-class "*KernelCapabilityConnections*" --filter-class "*OsKernelInstancesIn*" --filter-class "*StorageParallelAncestors*" --filter-class "*ToolCapabilitySourceConcurrency*"
dotnet test --project software/google/drive/Google.Software.Drive.csproj -c Release --no-build -- --filter-class "*GoogleDriveAncestorsAndSearch*"
dotnet test --project software/intochat/files/IntoChat.Software.Files.csproj -c Release --no-build
dotnet test --project software/intochat/assistant/IntoChat.Software.Assistant.csproj -c Release --no-build -- --filter-class "*ToolSourceDiscoveryConcurrency*"
```
