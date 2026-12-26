using Orleans.Concurrency;
using System.Text.Json.Serialization;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Tools;

namespace IntoChat.Sdk.AI.Ino;

[JsonConverter(typeof(JsonStringEnumConverter<PresenceState>))]
public enum PresenceState { Idle, Listening, Working, Searching, Waiting, Attention, Paused, Disconnected }

[JsonConverter(typeof(JsonStringEnumConverter<FocusTone>))]
public enum FocusTone { Info, Success, Warning, Critical }

public sealed record FocusAction(string Kind, string Argument);

public sealed record Focus(string Target, FocusTone Tone, string Reason, FocusAction? Action);

public sealed record Presence(
    PresenceState State,
    string? FlowId,
    string? Step,
    string? FlowType,
    string? NeuronKind,
    string? TraceId,
    Focus? Focus,
    string? Reason,
    long Revision)
{
    public Presence() : this(PresenceState.Idle, null, null, null, null, null, null, null, 0) { }
}

[IntoChat.Signal("ino.presence.changed")]
public sealed record PresenceChanged(long Revision) : DigitalBrain.Signal;

[NeuronAlias("ino.presence"), DefaultNeuronType("ino.presence"), DefaultNeuronKey(DefaultKey)]
public interface IPresence
{
    const string DefaultKey = "ino/presence";

    static DigitalBrain.NeuronId Key(string brain) => new(new DigitalBrain.BrainId(brain), "ino.presence", DefaultKey);

    [ReadOnly]
    Task<Presence> Read(CancellationToken ct = default);
}
