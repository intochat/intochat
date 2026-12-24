namespace IntoChat.Modules.Apps.Scripts;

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

public interface IBehaviorGrantPort
{
    Task GrantAsync(
        DigitalBrain.BrainId brainId,
        string scriptId,
        string[] scopedContracts,
        CancellationToken ct = default);

    Task RevokeAsync(
        DigitalBrain.BrainId brainId,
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
