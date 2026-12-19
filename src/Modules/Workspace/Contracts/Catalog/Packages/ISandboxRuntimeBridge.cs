namespace IntoChat.OS.Modules.Apps;

public sealed record SandboxDeploymentResult(
    bool Succeeded,
    string? Error,
    string[] DiscoveredSignals,
    string[] DiscoveredSchedules,
    string[] DiscoveredCommands,
    DigitalBrain.UI.View? InitialView);

public sealed record SandboxDispatchResult(
    bool Handled,
    string? ResultJson,
    string? UpdatedStateJson,
    DigitalBrain.UI.View? UpdatedView,
    string? Error,
    string? ExecutionTarget = null,
    string? ExecutedByMachineId = null);

public interface ISandboxRuntimeBridge : IWorkspaceSandbox
{
    WorkspaceSandboxKind IWorkspaceSandbox.Kind => WorkspaceSandboxKind.LocalSlot;

    async Task<SandboxDispatchResult?> IWorkspaceSandbox.Run(SandboxScript script, CancellationToken ct)
        => await RunOnce(this, script, ct).ConfigureAwait(false);

    static async Task<SandboxDispatchResult> RunOnce(ISandboxRuntimeBridge bridge, SandboxScript script, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(bridge);
        ArgumentNullException.ThrowIfNull(script);
        ArgumentNullException.ThrowIfNull(script.Package);
        await bridge.DeployScopedPackageAsync(
            script.Brain,
            script.Package,
            script.AssemblyBytes,
            stateJson: null,
            settingsJson: null,
            allowedContracts: script.AllowedContracts,
            cancellationToken: ct).ConfigureAwait(false);
        try
        {
            return await bridge.DispatchCommandAsync(script.Brain.Value, script.Package.Key, script.Command, script.PayloadJson, ct).ConfigureAwait(false);
        }
        finally
        {
            await bridge.UnloadAsync(script.Brain.Value, script.Package.Key, CancellationToken.None).ConfigureAwait(false);
        }
    }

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
