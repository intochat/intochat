using DigitalBrain;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.Behaviors;

/// <summary>
/// Typed signal emitted by external social/feed connectors (e.g. X / RSS / webhooks)
/// so reactive C# behavior scripts (such as an Elon X tracker) update charts at 0 LLM tokens per event.
/// </summary>
[Signal("behaviors.social.post")]
public sealed record SocialPostReceived(
    string Source,
    string Author,
    string PostId,
    string TextPreview,
    DateTimeOffset PublishedAt) : DigitalBrain.Signal;

/// <summary>
/// Typed signal emitted on a recurring schedule for reactive C# behavior scripts.
/// </summary>
[Signal("behaviors.cron.tick")]
public sealed record CronTick(
    string ScheduleId,
    DateTimeOffset FiredAt) : DigitalBrain.Signal;

/// <summary>
/// Unified routing signal shared by Marketplace C# script skills and declarative <c>AgentAppPolicy</c> specialists.
/// </summary>
[Signal("behaviors.agent.routed")]
public sealed record AgentRequestRouted(
    string ConversationId,
    string EntryId,
    string TargetHandle,
    string Text,
    string? ModelId = null,
    string? OriginPersonAccount = null) : DigitalBrain.Signal;

/// <summary>
/// Reactive chart-mutation contract allowing C# behavior scripts to append live data points
/// to a named chart widget at 0 LLM tokens per event.
/// </summary>
[NeuronAlias("chart.live"), DefaultNeuronType("chart.live"), DefaultNeuronKey(DefaultKey)]
public interface ILiveChartWriter
{
    const string DefaultKey = "default";

    Task AppendPoint(string series, string label, double value, string? annotation = null, CancellationToken ct = default);
}
