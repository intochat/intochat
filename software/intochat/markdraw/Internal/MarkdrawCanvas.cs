using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Sdk.Storage;
using IntoChat.Software.Markdraw.Contracts;
using IntoChat.Telemetry;
using Microsoft.Extensions.DependencyInjection;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Markdraw.Internal;

[GenerateSerializer, Alias("intochat.markdraw.canvas-state")]
internal sealed record MarkdrawCanvasState
{
    [Id(0)] public MarkdrawNode[] Nodes { get; init; } = [];
    [Id(1)] public MarkdrawEdge[] Edges { get; init; } = [];
    [Id(2)] public int Revision { get; init; }

    public MarkdrawCanvasState UpsertNode(MarkdrawNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentException.ThrowIfNullOrWhiteSpace(node.Id);
        var idx = Array.FindIndex(Nodes, n => string.Equals(n.Id, node.Id, StringComparison.Ordinal));
        MarkdrawNode[] nextNodes;
        if (idx >= 0)
        {
            nextNodes = (MarkdrawNode[])Nodes.Clone();
            nextNodes[idx] = node;
        }
        else
        {
            nextNodes = [.. Nodes, node];
        }

        return this with { Nodes = nextNodes, Revision = Revision + 1 };
    }

    public MarkdrawCanvasState Connect(string fromNodeId, string toNodeId, string label)
    {
        if (!Nodes.Any(n => string.Equals(n.Id, fromNodeId, StringComparison.Ordinal)))
        {
            throw new KeyNotFoundException($"Source node '{fromNodeId}' does not exist.");
        }

        if (!Nodes.Any(n => string.Equals(n.Id, toNodeId, StringComparison.Ordinal)))
        {
            throw new KeyNotFoundException($"Target node '{toNodeId}' does not exist.");
        }

        var edge = new MarkdrawEdge(fromNodeId, toNodeId, label ?? string.Empty);
        var filtered = Edges
            .Where(e => !(string.Equals(e.FromNodeId, fromNodeId, StringComparison.Ordinal)
                && string.Equals(e.ToNodeId, toNodeId, StringComparison.Ordinal)))
            .Append(edge)
            .ToArray();

        return this with { Edges = filtered, Revision = Revision + 1 };
    }

    public MarkdrawCanvasState RemoveNodeAndCascadeEdges(string nodeId)
    {
        var nextNodes = Nodes.Where(n => !string.Equals(n.Id, nodeId, StringComparison.Ordinal)).ToArray();
        var nextEdges = Edges
            .Where(e => !string.Equals(e.FromNodeId, nodeId, StringComparison.Ordinal)
                && !string.Equals(e.ToNodeId, nodeId, StringComparison.Ordinal))
            .ToArray();
        return this with { Nodes = nextNodes, Edges = nextEdges, Revision = Revision + 1 };
    }

    public MarkdrawSnapshot ToSnapshot(string boardId)
        => new(boardId, Revision, Nodes, Edges);
}

[GrainType(IMarkdrawCanvas.TypeName)]
internal sealed class MarkdrawCanvas(
    [PersistentState("markdraw-canvas", "brain-state")] IPersistentState<MarkdrawCanvasState> state,
    IStorageMounts? storageMounts = null) : Neuron<MarkdrawCanvasState>(state), IMarkdrawCanvas
{
    protected override async Task Save(MarkdrawCanvasState next, IReadOnlyList<Signal> signals)
    {
        await base.Save(next, signals);
        if (Services.GetService<IGrainSignalSink>() is { } sink)
        {
            for (var i = 0; i < signals.Count; i++)
            {
                await sink.PublishAsync(Id, signals[i], ephemeral: false);
            }
        }
    }

    public Task<MarkdrawSnapshot> GetSnapshotAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(State.ToSnapshot(Id.Key));
    }

    public async Task<MarkdrawSnapshot> UpsertNodeAsync(MarkdrawNode node, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var next = State.UpsertNode(node);
        await Save(next, new MarkdrawChanged(Id.Key, next.Revision));
        IntoChatTelemetry.MarkdrawRevisions.Add(1, new KeyValuePair<string, object?>("board", Id.Key));
        return next.ToSnapshot(Id.Key);
    }

    public async Task<MarkdrawSnapshot> ConnectAsync(string fromNodeId, string toNodeId, string label = "", CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var next = State.Connect(fromNodeId, toNodeId, label);
        await Save(next, new MarkdrawChanged(Id.Key, next.Revision));
        IntoChatTelemetry.MarkdrawRevisions.Add(1, new KeyValuePair<string, object?>("board", Id.Key));
        return next.ToSnapshot(Id.Key);
    }

    public async Task<MarkdrawSnapshot> RemoveNodeAsync(string nodeId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var next = State.RemoveNodeAndCascadeEdges(nodeId);
        await Save(next, new MarkdrawChanged(Id.Key, next.Revision));
        IntoChatTelemetry.MarkdrawRevisions.Add(1, new KeyValuePair<string, object?>("board", Id.Key));
        return next.ToSnapshot(Id.Key);
    }

    public async Task<MarkdrawRevisionResult> ApplyRevisionAsync(
        int expectedBaseRevision,
        MarkdrawNode[] nodes,
        MarkdrawEdge[] edges,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (expectedBaseRevision != State.Revision)
        {
            return new MarkdrawRevisionResult(
                false,
                State.ToSnapshot(Id.Key),
                $"Rejected stale write: baseRevision {expectedBaseRevision} does not match current Revision #{State.Revision}.");
        }

        var next = State with
        {
            Nodes = nodes ?? [],
            Edges = edges ?? [],
            Revision = State.Revision + 1,
        };
        await Save(next, new MarkdrawChanged(Id.Key, next.Revision));
        IntoChatTelemetry.MarkdrawRevisions.Add(1, new KeyValuePair<string, object?>("board", Id.Key));
        return new MarkdrawRevisionResult(true, next.ToSnapshot(Id.Key));
    }

    public async Task<MarkdrawSnapshot> SeedRevisionAsync(
        int revision,
        MarkdrawNode[] nodes,
        MarkdrawEdge[] edges,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var next = State with
        {
            Nodes = nodes ?? [],
            Edges = edges ?? [],
            Revision = Math.Max(revision, State.Revision),
        };
        await Save(next, new MarkdrawChanged(Id.Key, next.Revision));
        return next.ToSnapshot(Id.Key);
    }

    public async Task<StorageRef> ExportSvgAsync(StorageUri targetUri, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var mountsService = storageMounts ?? Services.GetService<IStorageMounts>()
            ?? throw new InvalidOperationException("IStorageMounts is not registered.");
        var mounts = await mountsService.ListAsync(Id.Brain, ct);
        var (mountName, relativePath) = ParseStorageUri(targetUri);
        var mount = mounts.FirstOrDefault(m =>
                string.Equals(m.Label, mountName, StringComparison.OrdinalIgnoreCase)
                || m.ConnectionKey.Contains(mountName, StringComparison.OrdinalIgnoreCase))
            ?? mounts.FirstOrDefault()
            ?? throw new InvalidOperationException($"No storage mount found for '{targetUri}'.");

        var svgBytes = MarkdrawSvgRenderer.RenderUtf8(State);
        var roots = await mount.Storage.Roots(ct);
        var folderId = roots.Count > 0 ? roots[0].Id : new ItemId(mountName);
        await mount.Storage.Write(
            WritePlan.WriteFile(folderId, relativePath, svgBytes, ConflictPolicy.Overwrite),
            ct);

        return new StorageRef(targetUri, MediaType: "image/svg+xml");
    }

    private static (string MountName, string RelativePath) ParseStorageUri(StorageUri uri)
    {
        var raw = uri.Value ?? string.Empty;
        const string prefix = "storage://";
        var withoutScheme = raw.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? raw[prefix.Length..]
            : raw;
        var slash = withoutScheme.IndexOf('/');
        if (slash < 0)
        {
            return (withoutScheme, "diagram.svg");
        }

        return (withoutScheme[..slash], withoutScheme[(slash + 1)..]);
    }
}
