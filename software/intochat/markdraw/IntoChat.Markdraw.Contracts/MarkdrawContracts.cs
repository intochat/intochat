using IntoChat.Contracts;
using Orleans;

namespace IntoChat.UI.Host.Contracts.WorkspaceApps;

[GenerateSerializer, Alias("intochat.markdraw.node")]
public sealed record MarkdrawNode(
    [property: Id(0)] string Id,
    [property: Id(1)] string Label,
    [property: Id(2)] double X,
    [property: Id(3)] double Y,
    [property: Id(4)] string Shape = "rectangle",
    [property: Id(5)] string? Color = null);

[GenerateSerializer, Alias("intochat.markdraw.edge")]
public sealed record MarkdrawEdge(
    [property: Id(0)] string Id,
    [property: Id(1)] string FromId,
    [property: Id(2)] string ToId,
    [property: Id(3)] string? Label = null);

[GenerateSerializer, Alias("intochat.markdraw.snapshot")]
public sealed record MarkdrawSnapshot(
    [property: Id(0)] int Revision,
    [property: Id(1)] MarkdrawNode[] Nodes,
    [property: Id(2)] MarkdrawEdge[] Edges);

[NeuronAlias("markdraw.canvas"), DefaultNeuronType("markdraw.canvas"), DefaultNeuronKey("default")]
public interface IMarkdrawCanvas : IGrainWithStringKey
{
    Task<MarkdrawSnapshot> GetSnapshot(CancellationToken ct = default);

    Task<MarkdrawSnapshot> UpsertNode(MarkdrawNode node, CancellationToken ct = default);

    Task<MarkdrawSnapshot> RemoveNode(string nodeId, CancellationToken ct = default);

    Task<MarkdrawSnapshot> Connect(string fromId, string toId, string? label = null, CancellationToken ct = default);

    Task<MarkdrawSnapshot> Clear(CancellationToken ct = default);
}
