using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using Azure.Storage.Blobs;
using DigitalBrain;
using DigitalBrain.Capabilities.Mesh;
using DigitalBrain.Identity.Local.Custody;
using DigitalBrain.State;
using IntoChat.Mesh;
using IntoChat.Mesh.Domain;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Storage;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.Infrastructure.Qdrant;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Modules.Infrastructure.Storage;

public sealed record LegacyGrainStateBlob(string StoreName, string OwnerKey, string StateName, byte[] Payload, string? StateType);

public interface ILegacyBlobMigrationSource
{
    IAsyncEnumerable<LegacyGrainStateBlob> StreamGrainBlobsAsync(CancellationToken ct = default);
}

public sealed record StorageMigrationDetectionReport(
    bool HasLegacyQdrant,
    bool HasLegacyAzurite,
    bool HasUnsealedRelateFiles,
    string[] DetectedQdrantCollections,
    string[] UnsealedRelatePaths);

public sealed record StorageMigrationResult(
    int MigratedQdrantPoints,
    int MigratedAzuriteBlobs,
    int SealedRelateCheckpoints,
    string[] CompletedCursors);

public sealed class StorageMigrationDetector(
    SovereignHome home,
    SqliteBrainStateStore stateStore,
    SlabBrainVectorStore vectorStore,
    IQdrant? qdrant = null,
    IMasterKeyCustody? custody = null,
    ILegacyBlobMigrationSource? blobSource = null,
    ContinuousMeshBackupCoordinator? meshCoordinator = null)
{
    private static readonly string[] DefaultCollections =
    [
        "brain_episodic_summaries",
        "brain_transcript_chunks",
        "gi_episodes",
        "gi_zettels",
        "gi_episode_journal",
        "gi_overrides",
        "gi_commits",
    ];

    private readonly SovereignHome _home = home ?? throw new ArgumentNullException(nameof(home));
    private readonly SqliteBrainStateStore _stateStore = stateStore ?? throw new ArgumentNullException(nameof(stateStore));
    private readonly SlabBrainVectorStore _vectorStore = vectorStore ?? throw new ArgumentNullException(nameof(vectorStore));

    public StorageMigrationDetectionReport Detect(IConfiguration? configuration = null)
    {
        var hasQdrant = qdrant is QdrantStore { IsRemoteConfigured: true }
            || (qdrant is not null && qdrant is not QdrantStore)
            || !string.IsNullOrWhiteSpace(QdrantStore.ResolveEndpoint(configuration));
        var azuriteCs = ResolveLegacyBlobConnectionString(configuration);
        var hasAzurite = blobSource is not null || !string.IsNullOrWhiteSpace(azuriteCs);
        var unsealedRelate = FindUnsealedRelateFiles();
        return new StorageMigrationDetectionReport(
            hasQdrant,
            hasAzurite,
            unsealedRelate.Length > 0,
            hasQdrant ? DefaultCollections : [],
            unsealedRelate);
    }

    public async Task<StorageMigrationResult> MigrateIdempotentlyAsync(
        BrainId brain,
        IConfiguration? configuration = null,
        IReadOnlyList<string>? collections = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var cursorDbPath = Path.Combine(_home.RootPath, "neurons.atomic.db");
        var completed = new List<string>();
        var qdrantCount = await MigrateQdrantAsync(brain, cursorDbPath, collections ?? DefaultCollections, completed, ct).ConfigureAwait(false);
        var azuriteCount = await MigrateAzuriteBlobsAsync(brain, cursorDbPath, configuration, completed, ct).ConfigureAwait(false);
        var relateCount = await SealUnsealedRelateFilesAsync(cursorDbPath, completed, ct).ConfigureAwait(false);
        return new StorageMigrationResult(qdrantCount, azuriteCount, relateCount, [.. completed]);
    }

    public Task<ContinuousBackupTickResult> TriggerMeshSyncAsync(
        BrainId brain,
        string snapshotFilePath,
        ReadOnlyMemory<byte> ownerMasterKey,
        ECDsa ownerSigningKey,
        MeshPeerTarget cloudPeer,
        CancellationToken ct = default)
    {
        if (meshCoordinator is null)
        {
            throw new InvalidOperationException("ContinuousMeshBackupCoordinator is not configured for /mesh/v1 sync.");
        }

        return meshCoordinator.ReplicateToCloudMeshAsync(
            brain, snapshotFilePath, ownerMasterKey, ownerSigningKey, cloudPeer, ct: ct);
    }

    private async Task<int> MigrateQdrantAsync(
        BrainId brain, string cursorDbPath, IReadOnlyList<string> collections, List<string> completed, CancellationToken ct)
    {
        if (qdrant is null) { return 0; }
        var total = 0;
        foreach (var collection in collections)
        {
            var cursorName = $"migration:qdrant:{collection}";
            if (await HasCursorAsync(cursorDbPath, cursorName, ct).ConfigureAwait(false)) { continue; }
            var points = await qdrant.ScrollAsync(collection, 256, ct).ConfigureAwait(false);
            if (points.Length > 0)
            {
                var entries = points.Select(ToVectorEntry).ToArray();
                await _vectorStore.UpsertBatchAsync(brain, collection, entries, ct).ConfigureAwait(false);
                total += entries.Length;
            }

            await WriteCursorAsync(cursorDbPath, cursorName, total.ToString(CultureInfo.InvariantCulture), ct).ConfigureAwait(false);
            completed.Add(cursorName);
        }

        return total;
    }

    private async Task<int> MigrateAzuriteBlobsAsync(
        BrainId brain, string cursorDbPath, IConfiguration? configuration, List<string> completed, CancellationToken ct)
    {
        const string cursorName = "migration:azurite";
        if (await HasCursorAsync(cursorDbPath, cursorName, ct).ConfigureAwait(false)) { return 0; }
        var source = ResolveBlobSource(configuration);
        if (source is null) { return 0; }

        var count = 0;
        await foreach (var blob in source.StreamGrainBlobsAsync(ct).ConfigureAwait(false))
        {
            _ = await _stateStore.WriteRecordAsync(
                brain, blob.StoreName, blob.OwnerKey, blob.StateName, blob.Payload, blob.StateType,
                new BrainRecordStamp(false, 0, "*"), ct).ConfigureAwait(false);
            count++;
        }

        await WriteCursorAsync(cursorDbPath, cursorName, count.ToString(CultureInfo.InvariantCulture), ct).ConfigureAwait(false);
        completed.Add(cursorName);
        return count;
    }

    private async Task<int> SealUnsealedRelateFilesAsync(string cursorDbPath, List<string> completed, CancellationToken ct)
    {
        if (_home.IsInMemory || custody is null) { return 0; }
        var count = 0;
        foreach (var relatePath in FindUnsealedRelateFiles())
        {
            var brainName = Path.GetFileName(Path.GetDirectoryName(relatePath)) ?? "owner";
            var cursorName = $"migration:relate:{brainName}";
            if (await HasCursorAsync(cursorDbPath, cursorName, ct).ConfigureAwait(false)) { continue; }
            var bytes = await File.ReadAllBytesAsync(relatePath, ct).ConfigureAwait(false);
            var sealedBytes = CustodySealedFileStore.WrapPayload(custody, "sovereign-graph", $"IntoChatOS.RelateCheckpoint.v1:{brainName}", bytes);
            await CustodySealedFileStore.WriteAtomicAsync(relatePath + ".sealed", sealedBytes, ct).ConfigureAwait(false);
            await WriteCursorAsync(cursorDbPath, cursorName, "sealed", ct).ConfigureAwait(false);
            completed.Add(cursorName);
            count++;
        }

        return count;
    }

    private ILegacyBlobMigrationSource? ResolveBlobSource(IConfiguration? configuration)
    {
        if (blobSource is not null) { return blobSource; }
        var cs = ResolveLegacyBlobConnectionString(configuration);
        return string.IsNullOrWhiteSpace(cs) ? null : new AzureBlobMigrationSource(cs);
    }

    private string[] FindUnsealedRelateFiles()
    {
        if (_home.IsInMemory || !Directory.Exists(_home.RootPath)) { return []; }
        var brainsDir = Path.Combine(_home.RootPath, "brains");
        if (!Directory.Exists(brainsDir)) { return []; }
        return [.. Directory.EnumerateFiles(brainsDir, "relate.rl", SearchOption.AllDirectories)
            .Where(static p => !File.Exists(p + ".sealed"))];
    }

    private async Task<bool> HasCursorAsync(string dbPath, string cursorName, CancellationToken ct)
    {
        if (_home.IsInMemory) { return false; }
        var store = await OpenInitializedCursorStoreAsync(dbPath, ct).ConfigureAwait(false);
        return await store.ReadSyncCursorAsync(cursorName, ct).ConfigureAwait(false) is not null;
    }

    private async Task WriteCursorAsync(string dbPath, string cursorName, string value, CancellationToken ct)
    {
        if (_home.IsInMemory) { return; }
        _ = await OpenInitializedCursorStoreAsync(dbPath, ct).ConfigureAwait(false);
        var cs = new SqliteConnectionStringBuilder { DataSource = dbPath, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false }.ToString();
        _ = await SqliteConnectionHelper.ExecuteNonQueryAsync(
            cs,
            "INSERT INTO sync_cursor (cursor_name, cursor_value) VALUES ($name, $val) ON CONFLICT(cursor_name) DO UPDATE SET cursor_value = excluded.cursor_value;",
            ct, ("$name", cursorName), ("$val", value)).ConfigureAwait(false);
    }

    private async Task<AtomicSqliteNeuronStore> OpenInitializedCursorStoreAsync(string dbPath, CancellationToken ct)
    {
        if (Path.GetDirectoryName(dbPath) is { Length: > 0 } dir) { _ = Directory.CreateDirectory(dir); }
        var store = new AtomicSqliteNeuronStore(dbPath);
        await store.InitializeAsync(ct).ConfigureAwait(false);
        return store;
    }

    private static string? ResolveLegacyBlobConnectionString(IConfiguration? configuration)
        => configuration?[IntoChatOSNames.CloudStorageConfigurationKey]
            ?? configuration?.GetConnectionString(IntoChatOSNames.GrainState);

    private static VectorCompassEntry ToVectorEntry(QdrantPoint p)
    {
        var entryId = p.Payload.GetValueOrDefault("entryId") ?? p.Id.ToString("N");
        var kind = p.Payload.GetValueOrDefault("kind") ?? "memory";
        var title = p.Payload.GetValueOrDefault("title") ?? string.Empty;
        var text = p.Payload.GetValueOrDefault("text") ?? string.Empty;
        var ts = long.TryParse(p.Payload.GetValueOrDefault("occurredAtUnixMs"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0L;
        return new VectorCompassEntry(entryId, kind, title, text, p.Vector, ts, p.Payload);
    }

    private sealed class AzureBlobMigrationSource(string connectionString) : ILegacyBlobMigrationSource
    {
        public async IAsyncEnumerable<LegacyGrainStateBlob> StreamGrainBlobsAsync([EnumeratorCancellation] CancellationToken ct = default)
        {
            var client = new BlobServiceClient(connectionString);
            var container = client.GetBlobContainerClient(IntoChatOSNames.GrainStateContainer);
            if (!await container.ExistsAsync(ct).ConfigureAwait(false)) { yield break; }
            await foreach (var item in container.GetBlobsAsync(cancellationToken: ct).ConfigureAwait(false))
            {
                var download = await container.GetBlobClient(item.Name).DownloadContentAsync(ct).ConfigureAwait(false);
                yield return new LegacyGrainStateBlob(IntoChatOSNames.PlatformGrainStorage, item.Name, "state", download.Value.Content.ToArray(), null);
            }
        }
    }
}
