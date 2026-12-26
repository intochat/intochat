using Orleans.Concurrency;
using Orleans;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Tools;
using IntoChat.Sdk.UI.Host.Protocol.Workspace;

namespace IntoChat.Sdk.UI.Host.Protocol.Viewport;

[NeuronAlias("viewport"), DefaultNeuronType("viewport")]
public interface IViewport : IGrainWithStringKey
{
    Task Set(WorkspaceViewRef? target, long expectedRevision);
    [ReadOnly] Task<ViewportState> Read();
}

[GenerateSerializer]
public sealed record ViewportState([property: Id(0)] string Name, [property: Id(1)] long Revision,
    [property: Id(2)] WorkspaceViewRef? Target);

[Signal("ui.viewport-changed")]
public sealed record ViewportChanged(string Name, long Revision) : DigitalBrain.Signal;
