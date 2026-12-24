using IntoChat.Access;
using IntoChat.UI;
using IntoChat.UI.Protocol.Workspace;
using IntoChat.State;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.UI.Protocol.Viewport;

[GenerateSerializer, Alias("ui.viewport-storage")]
[ExportableState]
internal sealed record ViewportStorage
{
    [Id(0)] public string? Name { get; init; }
    [Id(1)] public long Revision { get; init; }
    [Id(2)] public WorkspaceViewRef? Target { get; init; }
}

internal interface IViewportGrain : IViewport, IGrainWithStringKey;

[GrainType("viewport")]
internal sealed class ViewportNeuron(
    [PersistentState("viewport", "brain-state")] IPersistentState<ViewportStorage> state)
    : AggregateGrainBase<ViewportStorage>(state), IViewportGrain
{
    public Task<ViewportState> Read()
    {
        _ = RequireSameBrain();
        return Task.FromResult(new ViewportState(State.Name ?? Id.Key, State.Revision, State.Target));
    }

    public async Task Set(WorkspaceViewRef? target, long expectedRevision)
    {
        var caller = RequireSameBrain();
        if (caller.Actor is Actor.App app
            && !string.Equals(Id.FullKey(), app.Key, StringComparison.Ordinal)
            && !Id.FullKey().StartsWith(app.Key + "/", StringComparison.Ordinal)
            && !Id.Key.StartsWith(app.Key + "/", StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException($"App '{app.Key}' may not mutate viewport '{Id.FullKey()}'.");
        }

        if (expectedRevision != State.Revision)
        {
            throw new InvalidOperationException($"Viewport revision mismatch: expected {expectedRevision}, current {State.Revision}.");
        }

        var name = State.Name ?? Id.Key;
        var nextRevision = State.Revision + 1;
        await Save(
            new ViewportStorage { Name = name, Revision = nextRevision, Target = target },
            new ViewportChanged(name, nextRevision)).ConfigureAwait(true);
    }
}
