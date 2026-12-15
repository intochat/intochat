using System.Collections.Concurrent;
using Azure.Storage.Blobs;
using DigitalBrain;
using IntoChat.OS.Modules.LocalDisk;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.RelateDb;

// One embedded store per brain, opened on fast local SSD ({temp}/intochat-relate/{brain}/relate.rl on cloud/container runs,
// or {home}/brains/{brain}/relate.rl locally) and hydrated/checkpointed to Azure Blob Storage / Azurite with ETag optimistic concurrency.
internal sealed class RelateGraphs(
    BrainWorkspaceRoots? roots,
    BlobContainerClient? checkpointContainer = null,
    ILogger<RelateGraphService>? logger = null,
    bool isSovereignTopology = false) : IRelateGraphs, IDisposable
{
    internal const string CheckpointContainerName = "relate-graphs";

    private readonly ConcurrentDictionary<BrainId, Lazy<RelateGraphService>> _stores = new();

    public IRelateGraphStore For(BrainId brain)
        => _stores.GetOrAdd(brain, b => new Lazy<RelateGraphService>(() =>
        {
            var localPath = roots?.Relate(b);
            if (localPath is null && isSovereignTopology)
            {
                throw new InvalidOperationException("Sovereign OS forbids opening RelateDB on Path.GetTempPath() or without an encrypted BrainWorkspaceRoots mount.");
            }

            if (localPath is null && checkpointContainer is not null)
            {
                localPath = Path.Combine(Path.GetTempPath(), "intochat-relate", b.Value, "relate.rl");
            }
            var blob = checkpointContainer?.GetBlobClient($"{b.Value}/relate.rl");
            return new RelateGraphService(localPath, blob, checkpointContainer, logger);
        })).Value;

    public async Task FlushCheckpointAsync(BrainId brain, CancellationToken ct = default)
    {
        if (_stores.TryGetValue(brain, out var lazy) && lazy.IsValueCreated)
        {
            await lazy.Value.FlushCheckpointToBlobAsync(ct).ConfigureAwait(false);
        }
    }

    public void Dispose()
    {
        foreach (var store in _stores.Values.Where(static s => s.IsValueCreated)) { store.Value.Dispose(); }
        _stores.Clear();
    }
}
