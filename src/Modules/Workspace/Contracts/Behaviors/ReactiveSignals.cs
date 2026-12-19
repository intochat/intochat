using DigitalBrain;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.Behaviors;

[Signal("behaviors.social.post")]
public sealed record SocialPostReceived(
    string Source,
    string Author,
    string PostId,
    string TextPreview,
    DateTimeOffset PublishedAt) : DigitalBrain.Signal;

[Signal("behaviors.agent.routed")]
public sealed record AgentRequestRouted(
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
