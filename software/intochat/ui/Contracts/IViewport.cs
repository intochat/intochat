using Orleans.Concurrency;
using Orleans;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Tools;
using IntoChat.Software.UI.Contracts;

namespace IntoChat.Software.UI.Contracts;

[NeuronAlias("viewport"), DefaultNeuronType("viewport")]
internal interface IViewport : IGrainWithStringKey
{
    Task Set(WorkspaceViewRef? target, long expectedRevision);
    [ReadOnly] Task<ViewportState> Read();
}

[GenerateSerializer]
internal sealed record ViewportState([property: Id(0)] string Name, [property: Id(1)] long Revision,
    [property: Id(2)] WorkspaceViewRef? Target);

[Signal("ui.viewport-changed")]
internal sealed record ViewportChanged(string Name, long Revision) : DigitalBrain.Signal;
