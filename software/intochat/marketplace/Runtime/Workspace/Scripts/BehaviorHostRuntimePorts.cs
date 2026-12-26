using IntoChat.Sdk.Sandbox;
namespace IntoChat.Software.Marketplace.Runtime.Workspace.Scripts;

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
        IntoChat.Sdk.Sandbox.ISoftwareHost host,
        CancellationToken ct = default,
        Func<string, IntoChat.Sdk.Sandbox.ISkill?>? skillResolver = null);

    Task<string[]> GetMountedSpecialistHandlesAsync(
        IntoChat.Sdk.Sandbox.ISoftwareHost host,
        CancellationToken ct = default)
        => Task.FromResult<string[]>([]);
}
