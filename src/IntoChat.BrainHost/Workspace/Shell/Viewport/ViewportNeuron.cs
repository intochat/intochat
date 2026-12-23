using IntoChat.Access;
using IntoChat.Modules.Flutter.Workspace;
using IntoChat.State;

namespace IntoChat.Modules.Flutter.Viewport;

[ExportableState]
internal sealed record ViewportStorage
{
    public string? Name { get; init; }
    public long Revision { get; init; }
    public WorkspaceViewRef? Target { get; init; }
}

[Neuron("viewport", State = "viewport")]
internal sealed class ViewportNeuron : Neuron<ViewportStorage>, IViewport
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
