namespace IntoChat.OS.Modules.Apps;

/// <summary>Response from deploying a compiled <see cref="AppPackage"/> into the sandbox runtime.</summary>
public sealed record SandboxDeploymentResult(
    bool Succeeded,
    string? Error,
    string[] DiscoveredSignals,
    string[] DiscoveredSchedules,
    string[] DiscoveredCommands,
    DigitalBrain.UI.View? InitialView);

/// <summary>Response from dispatching a signal, schedule tick, or UI/command invocation in the sandbox.</summary>
public sealed record SandboxDispatchResult(
    bool Handled,
    string? ResultJson,
    string? UpdatedStateJson,
    DigitalBrain.UI.View? UpdatedView,
    string? Error,
    string? ExecutionTarget = null,
    string? ExecutedByMachineId = null);

/// <summary>Bridge between OS Catalog/Apps and the hardened container worker (<c>IntoChat.OS.Sandbox</c>).</summary>
/// <remarks>
/// It is the local-slot <see cref="IWorkspaceSandbox"/> for scripts: a script deploys with a scoped AppToken, runs its
/// command once and unloads.
/// </remarks>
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

    /// <summary>
    /// Deploys a compiled <see cref="AppPackage"/> into the sandbox with a least-privilege scoped <c>AppToken</c>
    /// restricted strictly to <paramref name="allowedContracts"/>.
    /// </summary>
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

    Task<SandboxDispatchResult> DispatchScheduleAsync(
        string brainId,
        string appKey,
        string cron,
        CancellationToken cancellationToken = default);

    Task<SandboxDispatchResult> DispatchCommandAsync(
        string brainId,
        string appKey,
        string command,
        string? payloadJson = null,
        CancellationToken cancellationToken = default);

    Task<DigitalBrain.UI.View?> RenderAsync(
        string brainId,
        string appKey,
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
