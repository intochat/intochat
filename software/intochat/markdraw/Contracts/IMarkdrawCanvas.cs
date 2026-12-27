using IntoChat.Sdk.Storage;
using IntoChat.Sdk.UI.Screens;

namespace IntoChat.Software.Markdraw.Contracts;

[GenerateSerializer, Immutable, Alias("markdraw.node")]
public sealed record MarkdrawNode(
    [property: Id(0)] string Id,
    [property: Id(1)] string Label,
    [property: Id(2)] double X,
    [property: Id(3)] double Y,
    [property: Id(4)] string Shape = "rect");

[GenerateSerializer, Immutable, Alias("markdraw.edge")]
public sealed record MarkdrawEdge(
    [property: Id(0)] string FromNodeId,
    [property: Id(1)] string ToNodeId,
    [property: Id(2)] string Label = "");

[GenerateSerializer, Immutable, Alias("markdraw.snapshot")]
public sealed record MarkdrawSnapshot(
    [property: Id(0)] string BoardId,
    [property: Id(1)] int Revision,
    [property: Id(2)] MarkdrawNode[] Nodes,
    [property: Id(3)] MarkdrawEdge[] Edges);

[GenerateSerializer, Signal("markdraw.changed")]
public sealed record MarkdrawChanged(
    [property: Id(0)] string BoardId,
    [property: Id(1)] int Revision) : Signal;

[GenerateSerializer, Immutable, Alias("markdraw.revision-result")]
public sealed record MarkdrawRevisionResult(
    [property: Id(0)] bool Accepted,
    [property: Id(1)] MarkdrawSnapshot Snapshot,
    [property: Id(2)] string? ConflictError = null);

[NeuronAlias("app.markdraw"), DefaultNeuronType("app.markdraw")]
public interface IMarkdrawScreen : IScreen;

[NeuronAlias(TypeName), DefaultNeuronType(TypeName)]
public interface IMarkdrawCanvas : INeuron
{
    const string TypeName = "markdraw.canvas";

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    Task<MarkdrawSnapshot> GetSnapshotAsync(CancellationToken ct = default);

    Task<MarkdrawSnapshot> UpsertNodeAsync(MarkdrawNode node, CancellationToken ct = default);

    Task<MarkdrawSnapshot> ConnectAsync(string fromNodeId, string toNodeId, string label = "", CancellationToken ct = default);

    Task<MarkdrawSnapshot> RemoveNodeAsync(string nodeId, CancellationToken ct = default);

    Task<MarkdrawRevisionResult> ApplyRevisionAsync(
        int expectedBaseRevision,
        MarkdrawNode[] nodes,
        MarkdrawEdge[] edges,
        CancellationToken ct = default);

    Task<MarkdrawSnapshot> SeedRevisionAsync(
        int revision,
        MarkdrawNode[] nodes,
        MarkdrawEdge[] edges,
        CancellationToken ct = default);

    Task<StorageRef> ExportSvgAsync(StorageUri targetUri, CancellationToken ct = default);
}
