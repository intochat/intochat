using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.Sandbox.Packages;
namespace IntoChat.Sdk.Sandbox;

public sealed record SandboxDeploymentResult(
    bool Succeeded,
    string? Error,
    string[] DiscoveredSignals,
    string[] DiscoveredSchedules,
    string[] DiscoveredCommands,
    IntoChat.Sdk.UI.View? InitialView);

public sealed record SandboxDispatchResult(
    bool Handled,
    string? ResultJson,
    string? UpdatedStateJson,
    IntoChat.Sdk.UI.View? UpdatedView,
    string? Error,
    string? ExecutionTarget = null,
    string? ExecutedByMachineId = null);

public interface ISandboxRuntimeBridge : ISandboxSignalForwarder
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

    Task UnloadAsync(
        string brainId,
        string appKey,
        CancellationToken cancellationToken = default);
}

public sealed class NullSandboxRuntimeBridge : ISandboxRuntimeBridge
{
    public Task<SandboxDeploymentResult> DeployPackageAsync(
        string brainId, AppPackage package, byte[] assemblyBytes, string? stateJson, string? settingsJson, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new SandboxDeploymentResult(true, null, package.Needs.Signals, package.Needs.Schedules,
            [.. package.Needs.Commands.Select(c => c.Name)], new IntoChat.Sdk.UI.View(package.Title, new IntoChat.Sdk.UI.Controls.Column([new IntoChat.Sdk.UI.Controls.Text(package.Summary)]))));
    }

    public Task<SandboxDispatchResult> DispatchSignalAsync(string brainId, string appKey, string signalName, string payloadJson, CancellationToken cancellationToken = default)
        => Task.FromResult(new SandboxDispatchResult(false, null, null, null, "External sandbox URL is not configured."));

    public Task<SandboxDispatchResult> DispatchCommandAsync(string brainId, string appKey, string command, string? payloadJson = null, CancellationToken cancellationToken = default)
        => Task.FromResult(new SandboxDispatchResult(false, null, null, null, "External sandbox URL is not configured."));

    public Task ForwardSignalAsync(string brainId, string signalName, string payloadJson, CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task UnloadAsync(string brainId, string appKey, CancellationToken cancellationToken = default) => Task.CompletedTask;
}
