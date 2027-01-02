using System.Diagnostics;
using ArtCraft.Software.Suite.Contracts;
using IntoChat.Sdk.Tools;
using ArtCraft.Software.Suite.Internal.Codecs;
using IntoChat.Sdk.Storage.Cas;
using IntoChat.Sdk.Storage.Confinement;
using IntoChat.Sdk.Storage.Mesh;
using IntoChat.Sdk.Storage;
using IntoChat.Telemetry;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Sdk.Orleans;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Orleans.Runtime;

namespace ArtCraft.Software.Suite.Internal;

[GenerateSerializer]
internal sealed class ArtCraftStudioState
{
    [Id(0)] public StorageRef? ActiveDocument { get; set; }
    [Id(1)] public long Revision { get; set; }
    [Id(2)] public DateTimeOffset UpdatedAtUtc { get; set; }
    [Id(3)] public List<string> RollbackShardCids { get; set; } = [];
}

[GrainType(IArtCraftStudio.TypeName)]
internal sealed class ArtCraftStudio(
    [PersistentState("artcraft-studio", "brain-state")] IPersistentState<ArtCraftStudioState> state,
    IStorageMounts storageMounts,
    ISoftwareMcpToolProvider mcpTools,
    IArtCraftCodecRegistry codecs,
    IFastCdcInformationStore casStore,
    TimeProvider clock,
    ILocalFolderLeaseBroker? leaseBroker = null)
    : Neuron<ArtCraftStudioState>(state), IArtCraftStudio
{
    private const int MaxRollbackHistory = 32;

    private void RecordRollbackCid(string cid)
    {
        State.RollbackShardCids.Add(cid);
        if (State.RollbackShardCids.Count > MaxRollbackHistory)
        {
            State.RollbackShardCids.RemoveRange(0, State.RollbackShardCids.Count - MaxRollbackHistory);
        }
    }
    public async Task<StudioSnapshot> OpenDocumentAsync(StorageRef documentRef, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(documentRef);
        var studioId = ExtractStudioId(Id.Key);
        State.ActiveDocument = documentRef;
        State.UpdatedAtUtc = clock.GetUtcNow();
        await Store(State);
        IntoChatTelemetry.ArtCraftOpens.Add(1, new KeyValuePair<string, object?>("studio", studioId));
        return ToSnapshot();
    }

    public async Task<StudioSaveResult> SaveLeasedDocumentAsync(
        string filePath,
        byte[] bytes,
        string? saveId = null,
        bool saveAs = false,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentNullException.ThrowIfNull(bytes);

        var startTick = Stopwatch.GetTimestamp();
        var trimmed = filePath.Trim();
        if (trimmed.Contains("..", StringComparison.Ordinal))
        {
            throw new ConfinementDenied(ConfinementReason.Outside);
        }

        var fullPath = Path.GetFullPath(trimmed);
        foreach (var seg in fullPath.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
        {
            if (string.Equals(seg, ".ssh", StringComparison.OrdinalIgnoreCase)
                || string.Equals(seg, ".intochat", StringComparison.OrdinalIgnoreCase))
            {
                throw new ConfinementDenied(ConfinementReason.Outside);
            }
        }

        var studioId = ExtractStudioId(Id.Key);
        var brainId = ExtractBrainId(Id.Key);
        if (leaseBroker is not null)
        {
            fullPath = await leaseBroker.AuthorizePathAsync(brainId, null, fullPath, writeAccess: true, ct);
        }

        string? rollbackCid = null;
        if (File.Exists(fullPath))
        {
            var existingBytes = await File.ReadAllBytesAsync(fullPath, ct);
            var rollback = await casStore.PutAsync(existingBytes, "application/octet-stream", ct);
            rollbackCid = rollback.Manifest.RootCid.Value;
            RecordRollbackCid(rollbackCid);
        }

        var dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var tmpPath = $"{fullPath}.tmp.{Guid.NewGuid():N}";
        await File.WriteAllBytesAsync(tmpPath, bytes, ct);
        File.Move(tmpPath, fullPath, overwrite: true);

        var putResult = await casStore.PutAsync(bytes, "application/octet-stream", ct);
        var elapsedMs = Stopwatch.GetElapsedTime(startTick).TotalMilliseconds;
        return await CommitLeasedSaveMetadataAsync(
            studioId,
            brainId,
            fullPath,
            bytes.LongLength,
            putResult.Manifest.RootCid.Value,
            rollbackCid,
            saveId,
            saveAs,
            elapsedMs,
            ct);
    }

    public Task<StudioSaveResult> RecordLeasedSaveAsync(
        string filePath,
        long bytesWritten,
        string contentCid,
        string? rollbackCid = null,
        string? saveId = null,
        bool saveAs = false,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentCid);

        var studioId = ExtractStudioId(Id.Key);
        var brainId = ExtractBrainId(Id.Key);
        if (!string.IsNullOrWhiteSpace(rollbackCid))
        {
            RecordRollbackCid(rollbackCid);
        }

        return CommitLeasedSaveMetadataAsync(
            studioId,
            brainId,
            Path.GetFullPath(filePath.Trim()),
            bytesWritten,
            contentCid.Trim(),
            rollbackCid,
            saveId,
            saveAs,
            elapsedMs: 0,
            ct);
    }

    private async Task<StudioSaveResult> CommitLeasedSaveMetadataAsync(
        string studioId,
        BrainId brainId,
        string fullPath,
        long bytesWritten,
        string contentCid,
        string? rollbackCid,
        string? saveId,
        bool saveAs,
        double elapsedMs,
        CancellationToken ct)
    {
        var docRef = new StorageRef(
            new StorageUri($"storage://local/{fullPath.Replace('\\', '/')}"),
            ContentCid: new ShardCid(contentCid));

        State.Revision++;
        State.ActiveDocument = docRef;
        State.UpdatedAtUtc = clock.GetUtcNow();
        await Store(State);

        IntoChatTelemetry.StorageIoBytes.Add(bytesWritten, new KeyValuePair<string, object?>("source", "artcraft"));
        IntoChatTelemetry.ArtCraftSaveLatencyMs.Record(elapsedMs, new KeyValuePair<string, object?>("studio", studioId));

        await Get<IWebViewBridge>(this.PeerId<IWebViewBridge>(IWebViewBridge.DefaultKey)).NotifyDocumentUpdatedAsync(studioId, docRef, ct);
        var signal = new StudioDocumentUpdated(studioId, docRef, docRef, State.Revision);
        await Emit(signal, ct);
        if (Services.GetService<IGrainSignalSink>() is { } sink)
        {
            await sink.PublishAsync(Id, signal, ephemeral: false, ct);
        }

        _ = saveAs;
        await TryRecordRecentInHubAsync(brainId, studioId, fullPath, "Saved via craft-web-host");
        return new StudioSaveResult(true, studioId, fullPath, bytesWritten, rollbackCid, State.Revision, saveId);
    }

    private async Task TryRecordRecentInHubAsync(BrainId brainId, string studioId, string fullPath, string statusLabel)
    {
        try
        {
            var resolvedBrain = !Id.Brain.IsEmpty ? Id.Brain : brainId;
            var hubId = new NeuronId(resolvedBrain, "app.artcraft", "default");
            var hub = Services.GetService<INeuronProxies>() is { } proxies
                ? proxies.Get<IArtCraftHubScreen>(hubId)
                : GrainFactory.GetGrain<IArtCraftHubScreen>(hubId.ToString());
            await hub.RecordRecentFileAsync(studioId, fullPath, statusLabel);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ = ex;
        }
    }

    public async Task<StudioToolResult> InvokeToolAsync(
        string tool,
        StorageRef documentRef,
        string paramsJson = "{}",
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tool);
        ArgumentNullException.ThrowIfNull(documentRef);

        var studioId = ExtractStudioId(Id.Key);
        var brainId = ExtractBrainId(Id.Key);
        IntoChatTelemetry.ArtCraftToolInvocations.Add(
            1,
            new KeyValuePair<string, object?>("studio", studioId),
            new KeyValuePair<string, object?>("tool", tool));
        var bridge = Get<IWebViewBridge>(this.PeerId<IWebViewBridge>(IWebViewBridge.DefaultKey));
        var workspace = await storageMounts.TryGetWorkspaceAsync(brainId, ct);

        // Pre-edit FastCDC rollback snapshot if existing file is present
        ReadOnlyMemory<byte> existingBytes = ReadOnlyMemory<byte>.Empty;
        if (workspace is not null)
        {
            var relativePath = ExtractRelativePath(documentRef.Uri);
            var existingItem = await workspace.ResolvePath(relativePath, ct);
            if (existingItem is { Kind: ItemKind.File })
            {
                var content = await workspace.Read(existingItem.Id, null, ct);
                existingBytes = content.Bytes;
                var rollback = await casStore.PutAsync(existingBytes, "application/octet-stream", ct);
                RecordRollbackCid(rollback.Manifest.RootCid.Value);
            }
        }

        // Tier 1: Live WebView2 / Browser WASM Studio over IWebViewBridge JSON-RPC
        if (await bridge.HasActiveSessionAsync(studioId, ct))
        {
            var json = await bridge.InvokeDomToolAsync(studioId, tool, paramsJson, TimeSpan.FromSeconds(30), ct);
            return await CommitResultAsync(studioId, tool, documentRef, documentRef, json, ct);
        }

        // Tier 2: Native *-cli --mcp binary via upstream ArtCraft MCP server or ISoftwareMcpToolProvider
        var artCraftOptions = Services.GetService<IOptions<ArtCraftOptions>>()?.Value;
        var upstreamUrl = artCraftOptions?.ResolveMcpUrl(studioId);
        if (!string.IsNullOrWhiteSpace(upstreamUrl) && Services.GetService<INeuronProxies>() is { } proxies)
        {
            var descriptor = ArtCraftCatalog.Find(studioId);
            var conn = proxies.Get<IMcpToolConnection>(IMcpToolConnection.NeuronIdOf(brainId, studioId));
            if (await conn.ReadState(ct) is not { Connected: true } connState
                || !string.Equals(connState.Url, upstreamUrl, StringComparison.Ordinal))
            {
                await conn.ConnectServer(new McpConnectionConfig(upstreamUrl, descriptor?.Title ?? studioId, ConfirmationMode: McpConfirmationMode.None), ct);
            }

            var upstreamResult = await conn.Run(tool, string.IsNullOrWhiteSpace(paramsJson) ? "{}" : paramsJson, ct);
            return upstreamResult.IsError
                ? throw new InvalidOperationException($"{studioId} could not run '{tool}': {upstreamResult.Text}")
                : await CommitResultAsync(studioId, tool, documentRef, documentRef, upstreamResult.Text, ct);
        }

        try
        {
            var mcp = await mcpTools.InvokeToolAsync(new SoftwareId("artcraft", studioId), tool, paramsJson, ct: ct);
            if (mcp.Succeeded)
            {
                return await CommitResultAsync(studioId, tool, documentRef, documentRef, mcp.Content, ct);
            }
        }
        catch (KeyNotFoundException)
        {
            // No standalone artcraft/<studioId> MCP package registered; fall through to Tier 3 embedded codec.
        }

        // Tier 3: Real embedded artifact codec writing verifiable bytes to IStorageMounts
        if (!codecs.Supports(studioId, tool))
        {
            throw new InvalidOperationException($"'{tool}' did not run: {studioId} has no open window to run it in and no offline version of it.");
        }

        var outputBytes = await codecs.ExecuteAsync(studioId, tool, documentRef, existingBytes, paramsJson, ct);
        var putResult = await casStore.PutAsync(outputBytes, documentRef.MediaType ?? "application/octet-stream", ct);
        var outputRef = documentRef with { ContentCid = putResult.Manifest.RootCid };

        if (workspace is not null)
        {
            var roots = await workspace.Roots(ct);
            if (roots.Count > 0)
            {
                var fileName = ExtractFileName(documentRef.Uri);
                await workspace.Write(WritePlan.WriteFile(roots[0].Id, fileName, outputBytes, ConflictPolicy.Overwrite), ct);
            }
        }

        return await CommitResultAsync(studioId, tool, documentRef, outputRef, "{}", ct);
    }

    public Task<StudioSnapshot> ReadStateAsync(CancellationToken ct = default)
        => Task.FromResult(ToSnapshot());

    private async Task<StudioToolResult> CommitResultAsync(
        string studioId,
        string tool,
        StorageRef inputRef,
        StorageRef outputRef,
        string payloadJson,
        CancellationToken ct)
    {
        State.Revision++;
        State.ActiveDocument = outputRef;
        State.UpdatedAtUtc = clock.GetUtcNow();
        await Store(State);
        await Get<IWebViewBridge>(this.PeerId<IWebViewBridge>(IWebViewBridge.DefaultKey)).NotifyDocumentUpdatedAsync(studioId, outputRef, ct);
        var signal = new StudioDocumentUpdated(studioId, inputRef, outputRef, State.Revision);
        await Emit(signal, ct);
        if (Services.GetService<IGrainSignalSink>() is { } sink)
        {
            await sink.PublishAsync(Id, signal, ephemeral: false, ct);
        }

        return new StudioToolResult(true, studioId, tool, outputRef, State.Revision, payloadJson);
    }

    private StudioSnapshot ToSnapshot()
        => new(ExtractStudioId(Id.Key), State.ActiveDocument, State.Revision, State.UpdatedAtUtc, State.RollbackShardCids.Count);

    private static string ExtractStudioId(string key)
    {
        var slash = key.LastIndexOf('/');
        return slash >= 0 && slash + 1 < key.Length ? key[(slash + 1)..] : key;
    }

    private BrainId ExtractBrainId(string key)
    {
        if (!Id.Brain.IsEmpty)
        {
            return Id.Brain;
        }

        var slash = key.IndexOf('/');
        var brain = slash > 0 ? key[..slash] : "owner";
        return new BrainId(brain);
    }

    private static string ExtractRelativePath(StorageUri uri)
    {
        var raw = uri.Value ?? string.Empty;
        const string prefix = "storage://";
        if (raw.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            var rest = raw[prefix.Length..];
            var slash = rest.IndexOf('/');
            return slash >= 0 && slash + 1 < rest.Length ? rest[(slash + 1)..] : rest;
        }

        return raw.TrimStart('/');
    }

    private static string ExtractFileName(StorageUri uri)
    {
        var path = ExtractRelativePath(uri);
        var slash = path.LastIndexOf('/');
        return slash >= 0 && slash + 1 < path.Length ? path[(slash + 1)..] : (path.Length > 0 ? path : "output.bin");
    }
}
