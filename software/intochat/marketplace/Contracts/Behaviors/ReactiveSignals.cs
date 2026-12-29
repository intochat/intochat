using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Software;
using IntoChat.Sdk.Tools;

namespace IntoChat.Software.Marketplace.Contracts.Behaviors;

[Signal("behaviors.social.post")]
internal sealed record SocialPostReceived(
    string Source,
    string Author,
    string PostId,
    string TextPreview,
    DateTimeOffset PublishedAt) : DigitalBrain.Signal;

[Signal("behaviors.agent.routed")]
internal sealed record AgentRequestRouted(
    string ConversationId,
    string EntryId,
    string TargetHandle,
    string Text,
    string? ModelId = null,
    string? OriginPersonAccount = null) : DigitalBrain.Signal;

[NeuronAlias("chart.live"), DefaultNeuronType("chart.live"), DefaultNeuronKey(DefaultKey)]
public interface ILiveChartWriter
{
    const string DefaultKey = "default";

    Task AppendPoint(string series, string label, double value, string? annotation = null, CancellationToken ct = default);
}
