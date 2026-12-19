using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.UI;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Views;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Kernel.Sandbox;

internal sealed partial class HttpSandboxRuntimeBridge
{
    public Task<SandboxDeploymentResult> DeployPackageAsync(
        string brainId,
        AppPackage package,
        byte[] assemblyBytes,
        string? stateJson,
        string? settingsJson,
        CancellationToken cancellationToken = default)
        => DeployPackageCoreAsync(ParseBrain(brainId), package, assemblyBytes, stateJson, settingsJson, allowedContracts: null, cancellationToken);

    public Task<SandboxDeploymentResult> DeployScopedPackageAsync(
        BrainId brainId,
        AppPackage package,
        byte[] assemblyBytes,
        string? stateJson,
        string? settingsJson,
        IReadOnlyList<string> allowedContracts,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(allowedContracts);
        return DeployPackageCoreAsync(brainId, package, assemblyBytes, stateJson, settingsJson, allowedContracts, cancellationToken);
    }

    public Task<SandboxDispatchResult> DispatchSignalAsync(
        string brainId,
        string appKey,
        string signalName,
        string payloadJson,
        CancellationToken cancellationToken = default)
        => DispatchAsync(brainId, appKey, "signal", signalName, payloadJson, cancellationToken);

    public Task<SandboxDispatchResult> DispatchCommandAsync(
        string brainId,
        string appKey,
        string command,
        string? payloadJson = null,
        CancellationToken cancellationToken = default)
        => DispatchAsync(brainId, appKey, "command", command, payloadJson, cancellationToken);

    public async Task ForwardSignalAsync(
        string brainId,
        string signalName,
        string payloadJson,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        ArgumentException.ThrowIfNullOrWhiteSpace(signalName);

        foreach (var entry in _deployments.Values)
        {
            if (string.Equals(entry.BrainId, brainId, StringComparison.OrdinalIgnoreCase)
                && entry.Signals.Any(sig => string.Equals(sig, signalName, StringComparison.OrdinalIgnoreCase)))
            {
                await DispatchSignalToEntryAsync(brainId, entry.AppKey, signalName, payloadJson, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    public async Task UnloadAsync(string brainId, string appKey, CancellationToken cancellationToken = default)
    {
        _deployments.TryRemove(DeploymentKey(brainId, appKey), out _);
        if (!TryGetActiveUnloadTarget(out var workerUrl, out var enrollKey))
        {
            return;
        }

        try
        {
            _ = await _workerClient.UnloadAsync(workerUrl, new UnloadAppRequest(brainId, appKey), cancellationToken, enrollKey).ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_Sandbox_unload_failed_for(_logger, error, brainId, appKey);
        }
    }

    private async Task DispatchSignalToEntryAsync(
        string brainId,
        string appKey,
        string signalName,
        string payloadJson,
        CancellationToken cancellationToken)
    {
        var result = await DispatchSignalAsync(brainId, appKey, signalName, payloadJson, cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(result.Error))
        {
            _logger.LogWarning(
                "Signal '{Signal}' dispatch to sandbox app '{BrainId}/{AppKey}' reported error: {Error}",
                signalName,
                brainId,
                appKey,
                result.Error);
        }
    }

    private bool TryGetActiveUnloadTarget(out string workerUrl, out string? enrollKey)
    {
        if (!string.IsNullOrWhiteSpace(_options.Value.Url))
        {
            workerUrl = _options.Value.Url;
            enrollKey = _options.Value.EnrollKey;
            return true;
        }

        if (_localHost.TryGetActiveEndpoint(out var localEndpoint))
        {
            workerUrl = localEndpoint.WorkerUrl;
            enrollKey = localEndpoint.EnrollKey;
            return true;
        }

        workerUrl = string.Empty;
        enrollKey = null;
        return false;
    }

    private async Task<SandboxDeploymentResult> DeployPackageCoreAsync(
        BrainId brainId,
        AppPackage package,
        byte[] assemblyBytes,
        string? stateJson,
        string? settingsJson,
        IReadOnlyList<string>? allowedContracts,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId.Value);
        ArgumentNullException.ThrowIfNull(package);
        ArgumentNullException.ThrowIfNull(assemblyBytes);
        cancellationToken.ThrowIfCancellationRequested();

        var normalizedScope = allowedContracts is null ? null : IntoChat.OS.Host.Surface.NeuronContractDiscovery.NormalizeScopeList(allowedContracts);
        var token = normalizedScope is null ? _tokens.Issue(brainId.Value, package.Key) : _tokens.IssueScoped(brainId, package.Key, normalizedScope);
        var kernelUrl = _workerClient.ResolveKernelCallbackUrl();
        var worker = await ResolveWorkerAsync(kernelUrl, cancellationToken).ConfigureAwait(false);
        var request = new DeployAppRequest(
            brainId.Value, package.Key, package.Version, package.Digest,
            Convert.ToBase64String(assemblyBytes), stateJson, settingsJson, kernelUrl, token);
        var response = await _workerClient.DeployAsync(worker.WorkerUrl, request, cancellationToken, worker.EnrollKey).ConfigureAwait(false);
        return await RecordDeploymentAsync(brainId.Value, package, stateJson, settingsJson, normalizedScope, response, cancellationToken).ConfigureAwait(false);
    }

    private async Task<SandboxDeploymentResult> RecordDeploymentAsync(
        string brainValue,
        AppPackage package,
        string? stateJson,
        string? settingsJson,
        string[]? normalizedScope,
        DeployAppResponse response,
        CancellationToken cancellationToken)
    {
        var parsedView = DeserializeView(response.InitialViewJson);
        var commands = response.Commands.Select(static c => c.Name).ToArray();
        var entry = new DeployedAppEntry(
            brainValue, package.Key, package, response.Signals, response.Schedules,
            commands, response.StateJson ?? stateJson, settingsJson, normalizedScope);
        _deployments[DeploymentKey(brainValue, package.Key)] = entry;
        await PublishViewAsync(entry, parsedView, cancellationToken).ConfigureAwait(false);
        return new SandboxDeploymentResult(true, null, response.Signals, response.Schedules, commands, parsedView);
    }

    private async Task<SandboxDispatchResult> DispatchAsync(
        string brainId,
        string appKey,
        string kind,
        string? name,
        string? payloadJson,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        ArgumentException.ThrowIfNullOrWhiteSpace(appKey);
        cancellationToken.ThrowIfCancellationRequested();

        _deployments.TryGetValue(DeploymentKey(brainId, appKey), out var existing);
        var token = existing?.AllowedContracts is { } scoped ? _tokens.IssueScoped(ParseBrain(brainId), appKey, scoped) : _tokens.Issue(brainId, appKey);
        var kernelUrl = _workerClient.ResolveKernelCallbackUrl();
        var worker = await ResolveWorkerAsync(kernelUrl, cancellationToken).ConfigureAwait(false);
        var request = new DispatchAppRequest(
            brainId, appKey, kind, name, payloadJson, existing?.StateJson, existing?.SettingsJson, kernelUrl, token);
        var response = await _workerClient.DispatchAsync(worker.WorkerUrl, request, cancellationToken, worker.EnrollKey).ConfigureAwait(false);
        return await ApplyDispatchResponseAsync(existing, response, cancellationToken).ConfigureAwait(false);
    }

    private async Task<SandboxDispatchResult> ApplyDispatchResponseAsync(
        DeployedAppEntry? existing,
        DispatchAppResponse response,
        CancellationToken cancellationToken)
    {
        var updatedView = DeserializeView(response.UpdatedViewJson);
        if (existing is not null)
        {
            existing.StateJson = response.UpdatedStateJson ?? existing.StateJson;
            await PublishViewAsync(existing, updatedView, cancellationToken).ConfigureAwait(false);
        }

        return new SandboxDispatchResult(response.Handled, response.ResultJson, response.UpdatedStateJson, updatedView, response.Error);
    }
}
