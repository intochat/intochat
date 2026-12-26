using IntoChat.Contracts;
using IntoChat.UI.Protocol.Workspace;

namespace IntoChat.UI.Protocol.Viewport;

[NeuronAlias("viewport"), DefaultNeuronType("viewport")]
public interface IViewport : Orleans.IGrainWithStringKey
{
    Task Set(WorkspaceViewRef? target, long expectedRevision);
    [Orleans.Concurrency.ReadOnly] Task<ViewportState> Read();
}

[GenerateSerializer]
public sealed record ViewportState([property: Id(0)] string Name, [property: Id(1)] long Revision,
    [property: Id(2)] WorkspaceViewRef? Target);

[Signal("ui.viewport-changed")]
public sealed record ViewportChanged(string Name, long Revision) : DigitalBrain.Signal;
