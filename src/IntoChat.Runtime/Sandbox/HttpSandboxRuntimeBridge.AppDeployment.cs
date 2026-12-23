using IntoChat.Modules.Apps;
using IntoChat.Sandbox.Wire;

namespace IntoChat.Kernel.Sandbox;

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
        var canonicalAppKey = CanonicalBridgeAppKey(ParseBrain(brainId), appKey);
        _deployments.TryRemove(DeploymentKey(brainId, canonicalAppKey), out _);
        if (!TryGetActiveUnloadTarget(out var workerUrl, out var enrollKey))
        {
            return;
        }

        try
        {
            _ = await _workerClient.UnloadAsync(workerUrl, new UnloadAppRequest(brainId, canonicalAppKey), cancellationToken, enrollKey).ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_Sandbox_unload_failed_for(_logger, error, brainId, canonicalAppKey);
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

        var canonicalAppKey = CanonicalBridgeAppKey(brainId, package.Key);
        var normalizedScope = allowedContracts is null ? null : IntoChat.Contracts.ContractCatalog.NormalizeScopeList(allowedContracts);
        var token = normalizedScope is null ? _tokens.Issue(brainId.Value, canonicalAppKey) : _tokens.IssueScoped(brainId, canonicalAppKey, normalizedScope);
        var kernelUrl = _workerClient.ResolveKernelCallbackUrl();
        var worker = await ResolveWorkerAsync(kernelUrl, cancellationToken).ConfigureAwait(false);
        var request = new DeployAppRequest(
            brainId.Value, canonicalAppKey, package.Version, package.Digest,
            Convert.ToBase64String(assemblyBytes), stateJson, settingsJson, kernelUrl, token);
        var response = await _workerClient.DeployAsync(worker.WorkerUrl, request, cancellationToken, worker.EnrollKey).ConfigureAwait(false);
        return await RecordDeploymentAsync(brainId.Value, canonicalAppKey, package, stateJson, settingsJson, normalizedScope, response, cancellationToken).ConfigureAwait(false);
    }

    private async Task<SandboxDeploymentResult> RecordDeploymentAsync(
        string brainValue,
        string canonicalAppKey,
        AppPackage package,
        string? stateJson,
        string? settingsJson,
        string[]? normalizedScope,
        DeployAppResponse response,
        CancellationToken cancellationToken)
    {
        var parsedView = DeserializeView(response.InitialViewJson);
        var commands = response.Commands.Select(static c => c.Name).ToArray();
        var signals = response.Signals
            .Concat(package.Needs.Signals)
            .Where(static s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var entry = new DeployedAppEntry(
            brainValue, canonicalAppKey, package, signals, response.Schedules,
            commands, response.StateJson ?? stateJson, settingsJson, normalizedScope);
        _deployments[DeploymentKey(brainValue, canonicalAppKey)] = entry;
        await PublishViewAsync(entry, parsedView, cancellationToken).ConfigureAwait(false);
        return new SandboxDeploymentResult(true, null, signals, response.Schedules, commands, parsedView);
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

        var canonicalAppKey = CanonicalBridgeAppKey(ParseBrain(brainId), appKey);
        _deployments.TryGetValue(DeploymentKey(brainId, canonicalAppKey), out var existing);
        var token = existing?.AllowedContracts is { } scoped ? _tokens.IssueScoped(ParseBrain(brainId), canonicalAppKey, scoped) : _tokens.Issue(brainId, canonicalAppKey);
        var kernelUrl = _workerClient.ResolveKernelCallbackUrl();
        var worker = await ResolveWorkerAsync(kernelUrl, cancellationToken).ConfigureAwait(false);
        var request = new DispatchAppRequest(
            brainId, canonicalAppKey, kind, name, payloadJson, existing?.StateJson, existing?.SettingsJson, kernelUrl, token);
        var response = await _workerClient.DispatchAsync(worker.WorkerUrl, request, cancellationToken, worker.EnrollKey).ConfigureAwait(false);
        return await ApplyDispatchResponseAsync(existing, response, cancellationToken).ConfigureAwait(false);
    }

    private static string CanonicalBridgeAppKey(BrainId brainId, string appKey)
    {
        if (string.IsNullOrWhiteSpace(appKey)
            || appKey.StartsWith("script.", StringComparison.Ordinal))
        {
            return appKey;
        }

        if (IntoChat.Host.Primitives.AppRef.TryParse(brainId, appKey, out var parsed))
        {
            return parsed.Key;
        }

        return IntoChat.Host.Primitives.AppRef.IsValidName(appKey)
            ? IntoChat.Host.Primitives.AppRef.Of(brainId, appKey).Key
            : appKey;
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
