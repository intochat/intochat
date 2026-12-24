using IntoChat.Contracts;
using IntoChat.UI.Protocol.Workspace;

namespace IntoChat.UI.Protocol.Viewport;

[NeuronAlias("viewport"), DefaultNeuronType("viewport")]
public interface IViewport : Orleans.IGrainWithStringKey
{
    Task Set(WorkspaceViewRef? target, long expectedRevision);
    [Orleans.Concurrency.ReadOnly] Task<ViewportState> Read();
}

public sealed record ViewportState(string Name, long Revision,
    WorkspaceViewRef? Target);

[Signal("ui.viewport-changed")]
public sealed record ViewportChanged(string Name, long Revision) : DigitalBrain.Signal;
