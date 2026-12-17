using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain.Access;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.Apps.Scripts;

/// <summary>Execution lifecycle status of a mounted C# behavior script.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<BehaviorMountStatus>))]
[GenerateSerializer, Alias("behavior.mount-status")]
public enum BehaviorMountStatus
{
    Mounted = 0,
    Running = 1,
    Draining = 2,
    Faulted = 3,
}

/// <summary>Static capability and signal inspection summary for a C# behavior script.</summary>
[GenerateSerializer, Alias("behavior.capabilities")]
public sealed record BehaviorCapabilities(
    [property: Id(0)] string ScriptId,
    [property: Id(1)] string Sha256,
    [property: Id(2)] string[] ScopedContracts,
    [property: Id(3)] string[] SubscribedSignals,
    [property: Id(4)] string[] PersonOnlyCalls,
    [property: Id(5)] bool IsValid,
    [property: Id(6)] string[] ValidationErrors);

/// <summary>Durable <c>IHeldSynapses</c> cursor position for one subscribed signal stream of a behavior script.</summary>
[GenerateSerializer, Alias("behavior.signal-cursor")]
public sealed record BehaviorSignalCursor(
    [property: Id(0)] string SignalAlias,
    [property: Id(1)] long CursorPosition,
    [property: Id(2)] long StreamHead,
    [property: Id(3)] string? SourceFilter = null);

/// <summary>Live runtime manifest and cursor telemetry for a mounted behavior script.</summary>
[GenerateSerializer, Alias("behavior.script-manifest")]
public sealed record BehaviorScriptManifest(
    [property: Id(0)] string ScriptId,
    [property: Id(1)] string Sha256,
    [property: Id(2)] string[] ScopedContracts,
    [property: Id(3)] string[] SubscribedSignals,
    [property: Id(4)] BehaviorMountStatus Status,
    [property: Id(5)] BehaviorSignalCursor[] Cursors,
    [property: Id(6)] string? ExperienceId = null,
    [property: Id(7)] DateTimeOffset? MountedAt = null,
    [property: Id(8)] string? LastError = null,
    [property: Id(9)] long ProcessedCount = 0,
    [property: Id(10)] string? CSharpSource = null);

/// <summary>Outcome of mounting or hot-reloading a C# behavior script on <see cref="IBehaviorHost"/>.</summary>
[GenerateSerializer, Alias("behavior.mount-result")]
public sealed record BehaviorMountResult(
    [property: Id(0)] bool Succeeded,
    [property: Id(1)] BehaviorScriptManifest? Manifest,
    [property: Id(2)] string[] Errors);

/// <summary>
/// Plane A behavior host neuron contract: inspects, compiles, hot-mounts, unmounts, and lists
/// reactive C# behavior scripts running over <see cref="DigitalBrain.IBrain"/> and durable
/// <c>IHeldSynapses</c> cursors.
/// </summary>
[NeuronAlias("behavior.host"), DefaultNeuronType("behavior.host"), DefaultNeuronKey(DefaultKey)]
public interface IBehaviorHost
{
    const string DefaultKey = "main";

    /// <summary>
    /// Inspects <paramref name="csharpSource"/> via Roslyn AST and compiler analyzers to extract
    /// exact <c>ScopedContracts</c> (<c>brain.Get&lt;T&gt;</c>), subscribed signal aliases
    /// (<c>brain.On&lt;T&gt;</c>), <c>[PersonOnly]</c> calls, and the SHA-256 source digest.
    /// </summary>
    [ReadOnlyCall]
    Task<BehaviorCapabilities> InspectCapabilities(string scriptId, string csharpSource, CancellationToken ct = default);

    /// <summary>
    /// Compiles and hot-mounts <paramref name="csharpSource"/> after verifying <paramref name="approvedSha256"/>,
    /// enforcing API safety, registering durable <c>IHeldSynapses</c> cursors, and minting a least-privilege
    /// scoped identity. Re-mounting an existing <paramref name="scriptId"/> drains and unloads the previous
    /// collectible load context with zero silo restart.
    /// </summary>
    [PersonOnly("Mounting or hot-reloading behavior scripts requires a Person or Kernel caller.")]
    Task<BehaviorMountResult> Mount(
        string scriptId,
        string csharpSource,
        string approvedSha256,
        string? experienceId = null,
        CancellationToken ct = default);

    /// <summary>
    /// Cancels and drains the active turn for <paramref name="scriptId"/>, unloads its collectible
    /// load context, and releases its durable subscription state.
    /// </summary>
    [PersonOnly("Unmounting behavior scripts requires a Person or Kernel caller.")]
    Task<bool> Unmount(string scriptId, CancellationToken ct = default);

    /// <summary>Returns all mounted behavior scripts, their subscribed signals, scopes, cursors, and status.</summary>
    [ReadOnlyCall]
    Task<BehaviorScriptManifest[]> ListMounted(CancellationToken ct = default);
}

/// <summary>
/// Optional out-of-process execution bridge implemented by the Kernel sandbox transport when a dedicated
/// <c>IntoChat.OS.Sandbox</c> worker is configured.
/// </summary>
public interface IBehaviorSandboxExecutor
{
    bool IsRemoteConfigured { get; }

    Task<SandboxDeploymentResult> DeployBehaviorAsync(
        DigitalBrain.BrainId brainId,
        string scriptId,
        string sha256,
        byte[] assemblyBytes,
        string[] scopedContracts,
        string[] subscribedSignals,
        CancellationToken ct = default);

    Task<SandboxDispatchResult> DispatchBehaviorSignalAsync(
        string brainId,
        string scriptId,
        string signalAlias,
        string payloadJson,
        CancellationToken ct = default);

    Task UnloadBehaviorAsync(
        string brainId,
        string scriptId,
        CancellationToken ct = default);
}

/// <summary>
/// Optional registration wired by <c>ShippedShellAppsModule</c> so headless workspaces (e.g. <c>ChatWorkspaceNeuron</c>)
/// ensure default shipped C# behavior scripts (<c>ino-router.cs</c>, etc.) are mounted on brain connect without
/// depending on the legacy SDUI <c>OsWorkspaceRoot</c> view entry point.
/// </summary>
public interface IDefaultBehaviorSeeder
{
    Task EnsureMountedAsync(
        IBehaviorHost host,
        CancellationToken ct = default,
        Func<string, IntoChat.OS.Modules.Behaviors.ISkill?>? skillResolver = null);

    Task<string[]> GetMountedSpecialistHandlesAsync(
        IBehaviorHost host,
        CancellationToken ct = default)
        => Task.FromResult<string[]>([]);
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, UseStringEnumConverter = true)]
[JsonSerializable(typeof(BehaviorMountStatus))]
[JsonSerializable(typeof(BehaviorCapabilities))]
[JsonSerializable(typeof(BehaviorSignalCursor))]
[JsonSerializable(typeof(BehaviorScriptManifest))]
[JsonSerializable(typeof(BehaviorScriptManifest[]))]
[JsonSerializable(typeof(BehaviorMountResult))]
public sealed partial class BehaviorHostJsonContext : JsonSerializerContext;
