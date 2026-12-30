# Batch 2 — Performance & Concurrency Hardening

> **Execution Mode:** `EXECUTE` *(when run by `/goal`; already grilled and approved)*
> **PRs Migrated Manually (Never Merge Directly):** `#1082`, `#1084`, `#1085`, `#1087` *(4 PRs)*
> **Target Branch:** `feat/pgrust-default-and-dynamic-ports`
> **Commit Message:** `perf(orleans,storage,ai,os): async capability bindings, [ReadOnly] storage, MEAI batch embeddings & bounded parallel discovery`
> **Approved Decisions:**
> 1. **MEAI Batch Embedding Fix (YES):** Batch uncached embeddings in `CompositeEmbeddingGenerator.GenerateAsync` and `CapabilityIndex.HybridSearchAsync`.
> 2. **Orleans `[ReadOnly]` Scope on `IStorage` (YES):** Apply `[ReadOnly]` to all **7** read-only methods (`Describe`, `Roots`, `List`, `Stat`, `Read`, `Search`, `Ancestors`).
> **Out of Scope:** Frozen `framework/src/DigitalBrain`, `E:\intochat\cloud`, `ui/`, `IntoChat.Sdk.Wire`.

---

## 1. Framework & Tech Grill Findings (Passenger MCP + Orleans 10 + MEAI + Microsoft Learn)

1. **`#1082` (`KernelCapabilityConnections.Bind<TCapability>`):**
   - Eliminates sync-over-async `bindings.IsBound(key, ct).AsTask().GetAwaiter().GetResult()` at `os/IntoChat.OS/Provisioning/Capabilities/KernelCapabilityConnections.cs:156`.
   - Change `Bind<TCapability>` to `async Task<TCapability>` and replace `EnsureAuthorizedOwnerOrBinding` with `ValueTask EnsureAuthorizedOwnerOrBindingAsync` (zero-allocation `ValueTask.CompletedTask` fast path for same-brain, `async ValueTask EnsureCrossBrainBindingAsync` only on cross-brain).
   - `KernelCapabilityConnections` is an OS singleton (not an Orleans grain), so `.ConfigureAwait(false)` is idiomatic library code.

2. **`#1084` (`OsKernel.InstancesIn`):**
   - Passenger verified `IInstanceDirectory.List()` and `IInstanceTypes.List()` in `software/microsoft/orleans/Kernel/KernelGrains.cs:16-28` already have `[ReadOnly]`.
   - `OsKernel` is a plain `IKernel` singleton (not a grain), but `InstancesIn` can be called from inside a grain turn. Use bounded `SemaphoreSlim(MaxDirectoryReadConcurrency = 12)` + `Task.WhenAll` when `type is null` and `types.Length > 1` (avoiding `Parallel.ForEachAsync` grain `TaskScheduler` capture).
   - Preserves zero-overhead fast paths for `type is not null`, `types.Length == 0`, and `types.Length == 1`; preserves deterministic `types[]` ordering via `batches[index]`; flows `AsyncLocal` (`OrleansCallerAmbient`) via `ExecutionContext`.

3. **`#1085` (Orleans `[ReadOnly]` `IStorage`, Branch-Adapted `Files` Parallelism & Google Drive `Ancestors`/`Search`):**
   - **YAGNI / Zero-Trash Cut:** Passenger `usages` on `IStorage.Ancestors` proved ONLY 2 production call sites exist (`StorageWriteRunner.cs:66, 142`), both single-item lookups. **DO NOT add** `#1085`'s 60-line `StorageExtensions.ResolveAncestorsBatchAsync` to `sdk/IntoChat.Sdk.Storage/IStorage.cs`.
   - **Approved Decision #2 — Orleans 10 `[ReadOnly]` on all 7 read methods of `IStorage`:** Passenger `hierarchy` audited all 3 concrete Orleans `IStorage` grains (`LocalDiskStorage`, `GoogleDriveStorage`, `CloudDriveStorage`): `Describe`, `Roots`, `List`, `Stat`, `Read`, `Search`, and `Ancestors` perform zero mutations on grain `IPersistentState<T>`. Add `using ReadOnlyAttribute = Orleans.Concurrency.ReadOnlyAttribute;` and decorate all 7 read methods with `[ReadOnly]` in `sdk/IntoChat.Sdk.Storage/IStorage.cs` (keep `Write`, `OpenRead`, `OpenWrite` non-`[ReadOnly]`). Verify via unit/reflection test that Orleans 10 source generation emits `InvokeMethodOptions.ReadOnly` on generated `Invokable_I*Storage_*` classes. *(Follow-up: `CloudDriveStorage` stores raw `byte[]` blobs in `IPersistentState`; track externalizing blobs to CAS/object storage separately.)*
   - **Branch Adaptation in `FilesCatalogBuilder.cs` & `FilesExplorer.cs`:** Our branch refactored `FilesCatalogBuilder.HydrateAsync` to delegate to `BrowseDirectoryAsync(brain, mounts, localDisk, "all", string.Empty, ct)` (old `TryAddFileEntryAsync`/`subPage` no longer exist). Manually parallelize `CollectOverviewEntriesAsync` across `mountList` in `BrowseDirectoryAsync` using `Task.WhenAll` over per-mount isolated `List<FilesEntryRecord>` results, then merge into `seenIds` in deterministic `mountList` order and `OrderEntries(entries)` (grain-safe when called from `FilesScreen`, zero `.ConfigureAwait(false)`). Also parallelize `FilesExplorer.ListMountsAsync` with `Task.WhenAll` (zero `.ConfigureAwait(false)` inside `FilesExplorer` grain — `DB0050`).
   - **`GoogleDriveApiClient.cs` Bug Fixes + Orleans `TaskScheduler.Default` + Monotonic TTL:**
     - Fixes current branch's broken `GetAncestorsAsync` stub (`return [await StatAsync(id, ct)]`) and ignored `query.Within` in `SearchAsync`.
     - Include `parents` in `ItemFields = "id,name,mimeType,size,modifiedTime,parents"`, implement real parent-chain traversal with `visited` cycle guard and `MaxAncestorDepth = 64`, implement `query.Within` descendant check in `SearchAsync`, and add bounded singleflight node/root caching (`Lazy<Task<DriveNode>>` inside `ConcurrentDictionary` to prevent `GetOrAdd` double-fetch races).
     - **Mandatory Orleans Scheduler Fix:** In `GoogleDriveApiClient.SearchAsync`, replace manual `SemaphoreSlim` + `Task[]` with `Parallel.ForEachAsync` configured with `MaxDegreeOfParallelism = 8`, `TaskScheduler = TaskScheduler.Default` (critical Microsoft Learn Orleans rule: `GoogleDriveApiClient` executes inside `GoogleDriveStorage` grain, so without `TaskScheduler.Default`, `Parallel.ForEachAsync` would serialize/deadlock on the grain's single-threaded scheduler), and `CancellationToken = ct`.
     - **Mandatory Cache TTL & Invalidation Fix:** Record `DateTimeOffset CachedAtUtc` on `DriveNode` and `_cachedRoot` using injected `_time` (`TimeProvider`, zero `RS0030`), expire entries after `TimeSpan.FromMinutes(5)` (`NodeCacheTtl`), keep `MaxCachedNodes = 1024`, and invalidate `_nodeCache.Clear()` on `WriteKind.Move`/`Rename`/`Delete` (or `_nodeCache.TryRemove(item.Id.Value, out _)` on single-file write) in `ExecuteWriteAsync`.

4. **`#1087` (Bounded Parallel Capability/MCP Discovery + Approved Decision #1 MEAI Batch Embedding):**
   - Eliminate `#1087`'s 4x duplicated `SemaphoreSlim` + `Task[]` boilerplate:
     - Extract ONE shared internal helper `software/intochat/assistant/Internal/Capabilities/McpToolDiscovery.cs` (`ListToolsBoundedAsync(ISoftwareMcpToolProvider, int maxConcurrency, CancellationToken)`) using `Parallel.ForEachAsync` with `TaskScheduler = TaskScheduler.Default`, `MaxDegreeOfParallelism = 8`, and `CancellationToken = ct` — used by BOTH `CapabilityIndex.cs` (`[StatelessWorker]` grain, zero `.ConfigureAwait(false)`) and `CapabilityRoutingContextProvider.cs` (MAF `AIContextProvider`), preserving deterministic `mcpSoftware` order and per-source failure isolation while propagating `OperationCanceledException` when `ct.IsCancellationRequested`.
     - Use `Parallel.ForEachAsync` (`MaxDegreeOfParallelism = 8`, `CancellationToken = ct`) cleanly in `os/IntoChat.OS/Custody/Host/Kernel/NeuronTypeSearch.cs` (`Capabilities`) and `os/IntoChat.OS/Provisioning/Mcp/Tools/ToolCapabilitySource.cs` (`Read`, adding internal test constructor `Func<Type, NeuronId, IToolSource> resolveSource` for AOT-safe unit tests). Both are host services (not grains); preserve cross-brain check BEFORE dispatching any RPCs.
   - **Approved Decision #1 — MEAI Batch Embedding Fix:**
     - `software/intochat/assistant/Internal/Capabilities/CompositeEmbeddingGenerator.cs`: Fix `GenerateAsync(IEnumerable<string> values, ...)` to send all non-whitespace inputs in a SINGLE batched `primaryOnnx.GenerateAsync(nonEmptyTexts, new EmbeddingGenerationOptions { Dimensions = Dimensions }, cancellationToken)` call (falling back to zero vectors on non-cancellation exception or blank inputs), instead of looping `foreach` calling `EmbedAsync` 1-by-1.
     - `software/intochat/assistant/Internal/Capabilities/CapabilityIndex.cs`: In `HybridSearchAsync`, collect all uncached capabilities (`missing`), call `await embedder.GenerateAsync(missingTexts, cancellationToken: ct)` ONCE to populate `_embeddingCache` (matching `NeuronTypeSearch.Vectors`), then score all capabilities without N sequential ONNX awaits (zero `.ConfigureAwait(false)` in `CapabilityIndex` grain).

---

## 2. Exact File Delta

### Delete
- None

### Add (7 files)
- `software/intochat/assistant/Internal/Capabilities/McpToolDiscovery.cs`
- `tests/IntoChat.Tests.Unit/Kernel/Capabilities/KernelCapabilityConnectionsFacts.cs`
- `tests/IntoChat.Tests.Unit/Kernel/OsKernelInstancesInFacts.cs`
- `software/google/drive/Specs/GoogleDriveAncestorsAndSearchFacts.cs`
- `software/intochat/files/Specs/FilesParallelismFacts.cs`
- `software/intochat/assistant/Specs/ToolSourceDiscoveryConcurrencyFacts.cs`
- `tests/IntoChat.Tests.Unit/Modules/Tools/ToolCapabilitySourceConcurrencyFacts.cs`

### Change (11 files)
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
- `software/intochat/assistant/Internal/Capabilities/CompositeEmbeddingGenerator.cs`

---

## 3. Core `Old Code -> New Code`

### 3.1 Async Capability Binding (`#1082`)

```csharp
// os/IntoChat.OS/Provisioning/Capabilities/KernelCapabilityConnections.cs
// OLD:
private void EnsureAuthorizedOwnerOrBinding(BrainId brain, string owner, string key, CancellationToken ct)
{
    var bindings = services.GetService<IConnectionBindings>();
    var isBound = owner != brain.Value && bindings is not null && bindings.IsBound(key, ct).AsTask().GetAwaiter().GetResult();
    if (owner != brain.Value && !isBound) { throw new ArgumentException("The connection belongs to another brain.", nameof(key)); }
}

// NEW:
private ValueTask EnsureAuthorizedOwnerOrBindingAsync(BrainId brain, string owner, string key, CancellationToken ct)
    => string.Equals(owner, brain.Value, StringComparison.Ordinal)
        ? ValueTask.CompletedTask
        : EnsureCrossBrainBindingAsync(key, ct);

private async ValueTask EnsureCrossBrainBindingAsync(string key, CancellationToken ct)
{
    var bindings = services.GetService<IConnectionBindings>();
    if (bindings is null || !await bindings.IsBound(key, ct).ConfigureAwait(false))
    {
        throw new ArgumentException("The connection belongs to another brain.", nameof(key));
    }
}
```

### 3.2 Bounded Parallel `OsKernel.InstancesIn` (`#1084`)

```csharp
// software/microsoft/orleans/Kernel/OsKernel.cs
internal const int MaxDirectoryReadConcurrency = 12;

var batches = new BrainInstance[types.Length][];
await Parallel.ForEachAsync(
    Enumerable.Range(0, types.Length),
    new ParallelOptions
    {
        MaxDegreeOfParallelism = MaxDirectoryReadConcurrency,
        CancellationToken = cancellationToken,
    },
    async (index, ct) =>
    {
        batches[index] = await grains.GetGrain<IInstanceDirectory>($"{brain}/{types[index]}").List().WaitAsync(ct);
    });
```

### 3.3 Orleans `[ReadOnly]` on `IStorage` + `Files` Parallelism + `GoogleDriveApiClient` (`#1085`)

```csharp
// sdk/IntoChat.Sdk.Storage/IStorage.cs (NO ResolveAncestorsBatchAsync!)
using ReadOnlyAttribute = Orleans.Concurrency.ReadOnlyAttribute;

[Capability("storage", 1), NeuronAlias("storage")]
public interface IStorage
{
    [ReadOnly] Task<StorageDescriptor> Describe(CancellationToken ct = default);
    [ReadOnly] Task<IReadOnlyList<Item>> Roots(CancellationToken ct = default);
    [ReadOnly] Task<Page<Item>> List(ItemId folder, ListQuery query, CancellationToken ct = default);
    [ReadOnly] Task<Item> Stat(ItemId id, CancellationToken ct = default);
    [ReadOnly] Task<Content> Read(ItemId id, ByteRange? range, CancellationToken ct = default);
    Task<OperationId> Write(WritePlan plan, CancellationToken ct = default);
    [ReadOnly] Task<Page<Item>> Search(SearchQuery query, CancellationToken ct = default);
    [ReadOnly] Task<IReadOnlyList<Item>> Ancestors(ItemId id, CancellationToken ct = default);
    Task<StorageReadStream> OpenRead(ItemId item, ByteRange? range, CancellationToken ct = default);
    Task<StorageWriteStream> OpenWrite(WritePlan plan, CancellationToken ct = default);
}
```

```csharp
// software/intochat/files/Internal/FilesCatalogBuilder.cs (BrowseDirectoryAsync overview branch)
if (normMount == "all" && string.IsNullOrEmpty(normFolder))
{
    var mountTasks = mountList
        .Select(m => CollectOverviewEntriesAsync(m, ResolveMountId(m), ct))
        .ToArray();
    var mountResults = await Task.WhenAll(mountTasks);
    foreach (var batch in mountResults)
    {
        foreach (var entry in batch)
        {
            if (seenIds.Add(entry.Id)) { entries.Add(entry); }
        }
    }
}

// software/intochat/files/Internal/FilesExplorer.cs (ListMountsAsync — zero ConfigureAwait(false))
var summaries = await Task.WhenAll(list.Select(m => DescribeMountAsync(m, ct)));
return summaries;
```

```csharp
// software/google/drive/Internal/GoogleDriveApiClient.cs
private static readonly TimeSpan NodeCacheTtl = TimeSpan.FromMinutes(5);
private sealed record DriveNode(Item Item, string[] Parents, DateTimeOffset CachedAtUtc);

// In SearchAsync (escape GoogleDriveStorage grain scheduler via TaskScheduler.Default!):
await Parallel.ForEachAsync(
    Enumerable.Range(0, nodes.Count),
    new ParallelOptions
    {
        MaxDegreeOfParallelism = 8,
        TaskScheduler = TaskScheduler.Default,
        CancellationToken = ct,
    },
    async (index, token) =>
    {
        matched[index] = await IsDescendantOfAsync(nodes[index], targetFolderId, root.Id.Value, token);
    });

// Singleflight via Lazy<Task<DriveNode>> + TTL check against _time.GetUtcNow();
// ExecuteWriteAsync clears _nodeCache on Move/Rename/Delete and removes item.Id.Value on WriteFile.
```

### 3.4 Shared `McpToolDiscovery` + Parallel Host Discovery + MEAI Batch Embedding (`#1087`)

```csharp
// software/intochat/assistant/Internal/Capabilities/McpToolDiscovery.cs
internal static class McpToolDiscovery
{
    internal const int DefaultMaxConcurrency = 8;

    internal static async Task<(SoftwareId SoftwareId, IReadOnlyList<SoftwareMcpToolInfo>? Tools)[]> ListToolsBoundedAsync(
        ISoftwareMcpToolProvider provider,
        int maxConcurrency,
        CancellationToken ct)
    {
        var software = provider.ListMcpSoftware();
        if (software.Count == 0) { return []; }

        var results = new (SoftwareId, IReadOnlyList<SoftwareMcpToolInfo>?)[software.Count];
        await Parallel.ForEachAsync(
            Enumerable.Range(0, software.Count),
            new ParallelOptions
            {
                MaxDegreeOfParallelism = maxConcurrency,
                TaskScheduler = TaskScheduler.Default,
                CancellationToken = ct,
            },
            async (i, token) =>
            {
                var id = software[i].Id;
                try { results[i] = (id, await provider.ListToolsAsync(id, ct: token)); }
                catch (Exception ex) when (ex is not OperationCanceledException || !token.IsCancellationRequested)
                { results[i] = (id, null); }
            });
        return results;
    }
}
```

```csharp
// software/intochat/assistant/Internal/Capabilities/CompositeEmbeddingGenerator.cs (MEAI batch fix)
public async Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
    IEnumerable<string> values,
    EmbeddingGenerationOptions? options = null,
    CancellationToken cancellationToken = default)
{
    ArgumentNullException.ThrowIfNull(values);
    var inputs = values as IReadOnlyList<string> ?? [.. values];
    var results = new Embedding<float>[inputs.Count];
    // Collect non-whitespace indices, call primaryOnnx.GenerateAsync(nonEmptyTexts, ...) ONCE,
    // normalize each returned vector, and fill blank/failed slots with zero vectors.
    return [.. results];
}

// software/intochat/assistant/Internal/Capabilities/CapabilityIndex.cs (HybridSearchAsync)
// Collect all uncached capabilities into `missing`, batch-embed via `await embedder.GenerateAsync(missingTexts, cancellationToken: ct)` ONCE,
// populate `_embeddingCache`, then compute cosine + lexical scores without N sequential awaits.
```

---

## 4. Unit & Concurrency Test Matrix

| Test Class | Required Assertions |
| --- | --- |
| `KernelCapabilityConnectionsFacts.cs` | Cross-brain `Bind` awaits `IConnectionBindings.IsBound` asynchronously without blocking and rejects unbound cross-brain keys. |
| `OsKernelInstancesInFacts.cs` | Bounded concurrency (`<= 12`), deterministic ordering, `OrleansCallerAmbient` propagation across parallel tasks, fast paths (`type != null`, 0, 1), and cancellation propagation. |
| `GoogleDriveAncestorsAndSearchFacts.cs` | Multi-level ancestor chain, cycle protection, `query.Within` descendant filtering, singleflight deduplication, 5-min `FakeTimeProvider` TTL expiration, and cache invalidation on `WriteKind.Move`/`Delete`. |
| `FilesParallelismFacts.cs` | `FilesCatalogBuilder.BrowseDirectoryAsync("all", "")` and `FilesExplorer.ListMountsAsync` execute mounts concurrently while preserving deterministic order and failure isolation. |
| `ToolSourceDiscoveryConcurrencyFacts.cs` | `McpToolDiscovery`, `CapabilityIndex.ListAllAsync`, `CapabilityRoutingContextProvider`, and MEAI batch `CompositeEmbeddingGenerator.GenerateAsync` + `CapabilityIndex.HybridSearchAsync` issue a single batched embedding call for N uncached capabilities and isolate failing MCP sources while propagating cancellation. |
| `ToolCapabilitySourceConcurrencyFacts.cs` | `NeuronTypeSearch.Capabilities` and `ToolCapabilitySource.Read` run with bounded concurrency (`<= 8`), enforce cross-brain rejection BEFORE dispatching any RPCs, isolate failing sources, and propagate `OperationCanceledException`. |

---

## 5. Mandatory 100% Delivery Verification Gate & Pitfalls

```powershell
# 1. Full Release build (sequential, never overlap builds on Windows)
dotnet build IntoChat.slnx -c Release -p:UseSharedCompilation=false

# 2. Architecture ratchets
dotnet test --project tests/IntoChat.Architecture.Tests.Unit/IntoChat.Architecture.Tests.Unit.csproj -c Release --no-build

# 3. Affected unit & software tests (MTP — repeat --filter-class, never use |)
dotnet test --project tests/IntoChat.Tests.Unit/IntoChat.Tests.Unit.csproj -c Release --no-build -- --filter-class "*KernelCapabilityConnections*" --filter-class "*OsKernelInstancesIn*" --filter-class "*ToolCapabilitySourceConcurrency*"
dotnet test --project software/google/drive/Google.Software.Drive.csproj -c Release --no-build -- --filter-class "*GoogleDriveAncestorsAndSearch*"
dotnet test --project software/intochat/files/IntoChat.Software.Files.csproj -c Release --no-build
dotnet test --project software/intochat/assistant/IntoChat.Software.Assistant.csproj -c Release --no-build -- --filter-class "*ToolSourceDiscoveryConcurrency*"

# 4. Native AOT check
dotnet publish os/IntoChat.Kernel/IntoChat.Kernel.csproj -c Release -p:IntoChatOSAot=true -p:UseSharedCompilation=false -p:DebugType=none
```

- **Live Runtime Check:** Boot `intochat (IntoChat.Launcher)`, open `Files` (`all` mounts overview), and trigger an Assistant tool-routing turn; confirm zero Orleans activation/scheduler errors or deadlocks.
- **Pitfalls:**
  - Never omit `TaskScheduler = TaskScheduler.Default` on `Parallel.ForEachAsync` called from inside Orleans grains (`GoogleDriveStorage`, `CapabilityIndex`).
  - Zero `.ConfigureAwait(false)` inside `CapabilityIndex`, `FilesExplorer`, `FilesScreen`, `LocalDiskStorage`, or `GoogleDriveStorage` (`DB0050`).
  - Zero `DateTime.UtcNow` / `DateTimeOffset.Now` (`RS0030` — use injected `TimeProvider`).
  - Never add unused `StorageExtensions.ResolveAncestorsBatchAsync`.
