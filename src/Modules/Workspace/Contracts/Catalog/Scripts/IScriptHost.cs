using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.Apps.Scripts;

/// <summary>Lifecycle state of a named C# script skill hosted by <see cref="IScriptHost"/>.</summary>
public enum HostedScriptStatus
{
    Deployed = 0,
    Running = 1,
    Stopped = 2,
    Faulted = 3,
}

/// <summary>Declarative descriptor for a first-party or user-authored C# script skill.</summary>
public sealed record SkillManifest(
    string Name,
    string Title,
    string Summary,
    string EntryScript,
    string[] AllowedContracts,
    string[] SubscribedSignals,
    string Version = "1.0.0");

/// <summary>Projected runtime view of a hosted C# script skill.</summary>
public sealed record HostedScriptView(
    string Name,
    string Title,
    string Summary,
    string Version,
    string[] AllowedContracts,
    string[] SubscribedSignals,
    HostedScriptStatus Status,
    DateTimeOffset? StartedAt = null,
    string? LastError = null);

/// <summary>One journaled signal delivered to a hosted script: its id is the brain journal position.</summary>
public sealed record ScriptEvent<T>(long Id, string Publisher, T Signal) where T : Signal;

/// <summary>
/// Scoped brain handle passed to a hosted C# script. Mirrors <c>IntoChat.OS.Cli.Brain</c> while enforcing
/// <see cref="SkillManifest.AllowedContracts"/> least-privilege grants and binding the script's held synapse.
/// </summary>
public interface IScriptBrain : IDisposable
{
    /// <summary>The brain this hosted script is bound to.</summary>
    BrainId BrainId { get; }

    /// <summary>The script's unique name within the brain.</summary>
    string ScriptName { get; }

    /// <summary>A typed proxy for the neuron behind <typeparamref name="T"/> at its <see cref="DefaultNeuronKeyAttribute"/> key.</summary>
    T Get<T>() where T : class;

    /// <summary>A typed proxy for the neuron behind <typeparamref name="T"/> at <paramref name="key"/>.</summary>
    T Get<T>(string key) where T : class;

    /// <summary>Every <typeparamref name="T"/> the brain publishes after this script's cursor, optionally filtered to a single publisher.</summary>
    IAsyncEnumerable<ScriptEvent<T>> On<T>(NeuronId? from = null, CancellationToken ct = default) where T : Signal;

    /// <summary>Every <typeparamref name="T"/> the brain publishes after this script's cursor, optionally filtered to a single publisher NeuronId string.</summary>
    IAsyncEnumerable<ScriptEvent<T>> On<T>(string? from, CancellationToken ct = default) where T : Signal;

    /// <summary>Multiple signal types in causal journal order on one durable cursor.</summary>
    IAsyncEnumerable<ScriptEvent<Signal>> On(params Type[] signalTypes);

    /// <summary>Multiple signal types in causal journal order on one durable cursor, optionally filtered to a single publisher.</summary>
    IAsyncEnumerable<ScriptEvent<Signal>> On(NeuronId? from, Type[] signalTypes, CancellationToken ct = default);
}

/// <summary>Emitted when a hosted C# script skill is deployed, started, stopped, or faulted.</summary>
[Signal("workspace.scripts.changed")]
public sealed record HostedScriptsChanged(string Name, HostedScriptStatus Status) : Signal;

/// <summary>
/// Sandboxed named C# script host neuron for a brain: compiles, deploys, starts, stops, and lists
/// least-privilege hosted C# script skills with unloadable collectible load-context isolation.
/// </summary>
[NeuronAlias("workspace.scripts"), DefaultNeuronType("workspace.scripts"), DefaultNeuronKey(DefaultKey)]
public interface IScriptHost
{
    const string DefaultKey = "scripts/main";

    Task<HostedScriptView> DeployAsync(SkillManifest manifest, string scriptSource, bool autoStart = true, CancellationToken cancellationToken = default);
    Task<HostedScriptView> StartAsync(string name, CancellationToken cancellationToken = default);
    Task<HostedScriptView> StopAsync(string name, CancellationToken cancellationToken = default);
    [ReadOnlyCall] Task<HostedScriptView[]> ListAsync(CancellationToken cancellationToken = default);
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, UseStringEnumConverter = true)]
[JsonSerializable(typeof(SkillManifest))]
[JsonSerializable(typeof(HostedScriptView))]
[JsonSerializable(typeof(HostedScriptView[]))]
[JsonSerializable(typeof(HostedScriptStatus))]
[JsonSerializable(typeof(HostedScriptsChanged))]
public sealed partial class ScriptHostJsonContext : JsonSerializerContext;
