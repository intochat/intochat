namespace IntoChat.Modules.Apps;

public sealed record SandboxDeploymentResult(
    bool Succeeded,
    string? Error,
    string[] DiscoveredSignals,
    string[] DiscoveredSchedules,
    string[] DiscoveredCommands,
    IntoChat.UI.View? InitialView);

public sealed record SandboxDispatchResult(
    bool Handled,
    string? ResultJson,
    string? UpdatedStateJson,
    IntoChat.UI.View? UpdatedView,
    string? Error,
    string? ExecutionTarget = null,
    string? ExecutedByMachineId = null);

public interface ISandboxRuntimeBridge
{
    Task<SandboxDeploymentResult> DeployPackageAsync(
        string brainId,
        AppPackage package,
        byte[] assemblyBytes,
        string? stateJson,
        string? settingsJson,
        CancellationToken cancellationToken = default);

    Task<SandboxDeploymentResult> DeployScopedPackageAsync(
        DigitalBrain.BrainId brainId,
        AppPackage package,
        byte[] assemblyBytes,
        string? stateJson,
        string? settingsJson,
        IReadOnlyList<string> allowedContracts,
        CancellationToken cancellationToken = default)
        => DeployPackageAsync(brainId.Value, package, assemblyBytes, stateJson, settingsJson, cancellationToken);

    Task<SandboxDispatchResult> DispatchSignalAsync(
        string brainId,
        string appKey,
        string signalName,
        string payloadJson,
        CancellationToken cancellationToken = default);

    Task<SandboxDispatchResult> DispatchCommandAsync(
        string brainId,
        string appKey,
        string command,
        string? payloadJson = null,
        CancellationToken cancellationToken = default);

    Task ForwardSignalAsync(
        string brainId,
        string signalName,
        string payloadJson,
        CancellationToken cancellationToken = default);

    Task UnloadAsync(
        string brainId,
        string appKey,
        CancellationToken cancellationToken = default);
}
