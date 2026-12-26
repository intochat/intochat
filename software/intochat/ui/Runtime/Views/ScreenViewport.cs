using IntoChat.Sdk.UI.Host.Protocol.Viewport;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;
using IntoChat.Sdk.UI.Host.Protocol.Workspace;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.UI.Runtime.Views;

[GenerateSerializer, Alias("ui.viewport-storage")]
internal sealed record ViewportStorage
{
    [Id(0)] public string? Name { get; init; }
    [Id(1)] public long Revision { get; init; }
    [Id(2)] public WorkspaceViewRef? Target { get; init; }
}


[GrainType("viewport")]
internal sealed class ScreenViewport(
    [PersistentState("viewport", "brain-state")] IPersistentState<ViewportStorage> state)
    : Neuron<ViewportStorage>(state), IViewport
{
    public Task<ViewportState> Read()
    {
        _ = this.RequireSameBrain();
        return Task.FromResult(new ViewportState(State.Name ?? Id.Key, State.Revision, State.Target));
    }

    public async Task Set(WorkspaceViewRef? target, long expectedRevision)
    {
        var caller = this.RequireSameBrain();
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
            new ViewportChanged(name, nextRevision));
    }
}
