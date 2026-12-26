using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Sandbox.Software;
using IntoChat.Sdk.Tools;

namespace IntoChat.Sdk.Sandbox;

[NeuronAlias("script.cursor"), DefaultNeuronType("script.cursor")]
public interface IScriptCursor
{
    const string SubscriberType = "script";

    static string Key(string brain, string script) => $"{brain}/{script}";

    static string Name(string script)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(script);
        return script.Contains('@', StringComparison.Ordinal)
            ? throw new ArgumentException($"A script name has no '@': '{script}'.", nameof(script)) : script;
    }

    static NeuronId Subscriber(string brain, string script, NeuronId? from)
        => new(new BrainId(brain), SubscriberType, from is { } publisher ? $"{Name(script)}@{publisher}" : Name(script));

    static string ScriptOf(NeuronId subscriber) => subscriber.Key.Split('@', 2)[0];

    static NeuronId? Publisher(string? from)
        => string.IsNullOrWhiteSpace(from) ? null
            : NeuronId.TryParse(from, out var id) ? id : throw new ArgumentException($"'{from}' is not a valid NeuronId.", nameof(from));

    Task Open(string[] aliases, string? from = null);

    Task Ack(long position, string[] aliases, string? from = null);
}
