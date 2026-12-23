using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Access;
using IntoChat.Contracts;

namespace IntoChat.Modules.Apps.Scripts;

[JsonConverter(typeof(JsonStringEnumConverter<BehaviorMountStatus>))]
[GenerateSerializer, Alias("behavior.mount-status")]
public enum BehaviorMountStatus
{
    Mounted = 0,
    Running = 1,
    Draining = 2,
    Faulted = 3,
}

[GenerateSerializer, Alias("behavior.capabilities")]
public sealed record BehaviorCapabilities(
    [property: Id(0)] string ScriptId,
    [property: Id(1)] string Sha256,
    [property: Id(2)] string[] ScopedContracts,
    [property: Id(3)] string[] SubscribedSignals,
    [property: Id(4)] string[] PersonOnlyCalls,
    [property: Id(5)] bool IsValid,
    [property: Id(6)] string[] ValidationErrors);

[GenerateSerializer, Alias("behavior.signal-cursor")]
public sealed record BehaviorSignalCursor(
    [property: Id(0)] string SignalAlias,
    [property: Id(1)] long CursorPosition,
    [property: Id(2)] long StreamHead,
    [property: Id(3)] string? SourceFilter = null);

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

[GenerateSerializer, Alias("behavior.mount-result")]
public sealed record BehaviorMountResult(
    [property: Id(0)] bool Succeeded,
    [property: Id(1)] BehaviorScriptManifest? Manifest,
    [property: Id(2)] string[] Errors);

[NeuronAlias("behavior.host"), DefaultNeuronType("behavior.host"), DefaultNeuronKey(DefaultKey)]
public interface IBehaviorHost
{
    const string DefaultKey = "main";

    [Orleans.Concurrency.ReadOnly]
    Task<BehaviorCapabilities> InspectCapabilities(string scriptId, string csharpSource, CancellationToken ct = default);

    [PersonOnly("Mounting or hot-reloading behavior scripts requires a Person or Kernel caller.")]
    Task<BehaviorMountResult> Mount(
        string scriptId,
        string csharpSource,
        string approvedSha256,
        string? experienceId = null,
        CancellationToken ct = default);

    [PersonOnly("Unmounting behavior scripts requires a Person or Kernel caller.")]
    Task<bool> Unmount(string scriptId, CancellationToken ct = default);

    [PersonOnly("Refreshing behavior script grants requires a Person or Kernel caller.")]
    Task<bool> RefreshGrants(string scriptId, CancellationToken ct = default)
        => Task.FromResult(false);

    [Orleans.Concurrency.ReadOnly]
    Task<BehaviorScriptManifest[]> ListMounted(CancellationToken ct = default);
}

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

public interface IDefaultBehaviorSeeder
{
    Task EnsureMountedAsync(
        IBehaviorHost host,
        CancellationToken ct = default,
        Func<string, IntoChat.Modules.Behaviors.ISkill?>? skillResolver = null);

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
