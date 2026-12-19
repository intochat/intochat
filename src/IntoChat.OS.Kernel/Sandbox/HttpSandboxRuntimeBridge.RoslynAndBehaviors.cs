using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using DigitalBrain;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Sandbox.Wire;

namespace IntoChat.OS.Kernel.Sandbox;

internal sealed partial class HttpSandboxRuntimeBridge
{
    internal sealed partial record BehaviorDeploySettings(string[] Signals);

    public Task<TResponse> CallRoslynAsync<TRequest, TResponse>(
        string operation,
        TRequest request,
        JsonTypeInfo<TRequest> requestTypeInfo,
        JsonTypeInfo<TResponse> responseTypeInfo,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operation);
        ArgumentNullException.ThrowIfNull(requestTypeInfo);
        ArgumentNullException.ThrowIfNull(responseTypeInfo);
        ct.ThrowIfCancellationRequested();

        return ExecuteWithLocalRestartRetryAsync(
            (worker, token) => _workerClient.CallRoslynAsync(
                worker.WorkerUrl, operation, request, requestTypeInfo, responseTypeInfo, token, worker.EnrollKey),
            ct);
    }

    public Task<CompileScriptWireResponse> CompileBehaviorAsync(
        CompileScriptWireRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();

        return ExecuteWithLocalRestartRetryAsync(
            (worker, token) => _workerClient.CompileBehaviorAsync(worker.WorkerUrl, request, token, worker.EnrollKey),
            ct);
    }

    public Task<EvaluateRuleWireResponse> EvaluateRuleAsync(
        EvaluateRuleWireRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();

        return ExecuteWithLocalRestartRetryAsync(
            (worker, token) => _workerClient.EvaluateRuleAsync(worker.WorkerUrl, request, token, worker.EnrollKey),
            ct);
    }

    public Task<VerifySkillWireResponse> VerifySkillAsync(
        VerifySkillWireRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();

        return ExecuteWithLocalRestartRetryAsync(
            (worker, token) => _workerClient.VerifySkillAsync(worker.WorkerUrl, request, token, worker.EnrollKey),
            ct);
    }

    public Task<SandboxDeploymentResult> DeployBehaviorAsync(
        BrainId brainId,
        string scriptId,
        string sha256,
        byte[] assemblyBytes,
        string[] scopedContracts,
        string[] subscribedSignals,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId.Value);
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptId);
        ArgumentNullException.ThrowIfNull(assemblyBytes);

        var (package, settingsJson) = BuildBehaviorPackage(scriptId, sha256, subscribedSignals);
        return DeployScopedPackageAsync(
            brainId,
            package,
            assemblyBytes,
            stateJson: null,
            settingsJson: settingsJson,
            scopedContracts ?? [],
            cancellationToken);
    }

    public Task<SandboxDispatchResult> DispatchBehaviorSignalAsync(
        string brainId,
        string scriptId,
        string signalAlias,
        string payloadJson,
        CancellationToken cancellationToken = default)
        => DispatchSignalAsync(brainId, $"script.{scriptId}", signalAlias, payloadJson, cancellationToken);

    public Task UnloadBehaviorAsync(
        string brainId,
        string scriptId,
        CancellationToken cancellationToken = default)
        => UnloadAsync(brainId, $"script.{scriptId}", cancellationToken);

    private static (AppPackage Package, string SettingsJson) BuildBehaviorPackage(
        string scriptId,
        string sha256,
        string[]? subscribedSignals)
    {
        var signals = subscribedSignals ?? [];
        var settingsJson = JsonSerializer.Serialize(
            new BehaviorDeploySettings(signals),
            SandboxEdgeJsonContext.Default.BehaviorDeploySettings);
        var package = new AppPackage(
            Key: $"script.{scriptId}",
            Version: "1.0.0",
            Title: scriptId,
            Summary: string.Empty,
            Icon: string.Empty,
            Category: "Behavior",
            Author: "kernel",
            SourceFiles: [],
            DefaultSettingsJson: settingsJson,
            Digest: sha256,
            Needs: new AppPackageNeeds([], signals, [], []));
        return (package, settingsJson);
    }

    private async Task<TResponse> ExecuteWithLocalRestartRetryAsync<TResponse>(
        Func<LocalSandboxEndpoint, CancellationToken, Task<TResponse>> call,
        CancellationToken ct)
    {
        var callbackUrl = _workerClient.ResolveKernelCallbackUrl();
        var worker = await ResolveWorkerAsync(callbackUrl, ct).ConfigureAwait(false);
        try
        {
            return await call(worker, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException) when (string.IsNullOrWhiteSpace(_options.Value.Url) && !ct.IsCancellationRequested)
        {
            var restarted = await ResolveWorkerAsync(callbackUrl, ct).ConfigureAwait(false);
            return await call(restarted, ct).ConfigureAwait(false);
        }
    }
}
