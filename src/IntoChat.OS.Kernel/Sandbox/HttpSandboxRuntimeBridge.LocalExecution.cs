using DigitalBrain.Identity.Local.Machine;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Kernel.Sandbox;

internal sealed partial class HttpSandboxRuntimeBridge
{
    async Task<SandboxDispatchResult?> IWorkspaceSandbox.Run(SandboxScript script, CancellationToken ct)
    {
        ValidateScript(script);
        ct.ThrowIfCancellationRequested();
        var hasDedicatedWorkerUrl = !string.IsNullOrWhiteSpace(_options.Value.Url);
        if (!hasDedicatedWorkerUrl && !_options.Value.EnableLocalSandbox)
        {
            throw new InvalidOperationException(
                "Local desktop sandbox is disabled and no dedicated Sandbox:Url worker is configured.");
        }

        var scoped = script with { AllowedContracts = IntoChat.OS.Host.Surface.NeuronContractDiscovery.NormalizeScopeList(script.AllowedContracts) };
        var result = await ISandboxRuntimeBridge.RunOnce(this, scoped, ct).ConfigureAwait(false);
        return result with { ExecutionTarget = hasDedicatedWorkerUrl ? "cloud-sandbox" : "local-sandbox", ExecutedByMachineId = null };
    }

    internal static void ValidateScript(SandboxScript script)
    {
        ArgumentNullException.ThrowIfNull(script);
        ArgumentException.ThrowIfNullOrWhiteSpace(script.Brain.Value);
        ArgumentNullException.ThrowIfNull(script.Package);
        ArgumentNullException.ThrowIfNull(script.AssemblyBytes);
        ArgumentException.ThrowIfNullOrWhiteSpace(script.Command);
        ArgumentNullException.ThrowIfNull(script.AllowedContracts);
    }

    async Task<ConnectedSandboxResponse> ILocalSandboxExecutor.ExecuteAsync(
        ConnectedSandboxRequest request,
        CancellationToken ct)
    {
        ValidateConnectedRequest(request);
        ct.ThrowIfCancellationRequested();

        var machineId = _services.GetService<MachineId>()?.Value;
        if (!TryValidateConnectedCallbackOrigin(request, out var verifiedOrigin, out var rejectionReason))
        {
            return new ConnectedSandboxResponse(false, null, null, rejectionReason ?? "Rejected KernelCallbackUrl.", machineId);
        }

        var worker = await ResolveWorkerAsync(verifiedOrigin, ct).ConfigureAwait(false);
        return await ExecuteConnectedOnWorkerAsync(request, worker, verifiedOrigin, machineId, ct).ConfigureAwait(false);
    }

    private static void ValidateConnectedRequest(ConnectedSandboxRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.BrainId);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.AppKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Command);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.AppToken);
    }

    private bool TryValidateConnectedCallbackOrigin(
        ConnectedSandboxRequest request,
        out string? verifiedCallbackOrigin,
        out string? rejectionReason)
    {
        verifiedCallbackOrigin = null;
        rejectionReason = null;
        if (string.IsNullOrWhiteSpace(request.KernelCallbackUrl)
            || request.KernelCallbackUrl.TrimStart().StartsWith("pipe://", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (SandboxCallbackUrlPolicy.TryValidateAndNormalize(
            request.KernelCallbackUrl,
            _options.Value.AllowLoopbackKernelCallback,
            out verifiedCallbackOrigin,
            out rejectionReason))
        {
            return true;
        }

        _logger.LogWarning(
            "Rejected remote KernelCallbackUrl for connected sandbox job '{JobId}' ({BrainId}/{AppKey}): {Reason}",
            request.JobId,
            request.BrainId,
            request.AppKey,
            rejectionReason);
        return false;
    }

    private async Task<ConnectedSandboxResponse> ExecuteConnectedOnWorkerAsync(
        ConnectedSandboxRequest request,
        LocalSandboxEndpoint worker,
        string? verifiedCallbackOrigin,
        string? machineId,
        CancellationToken ct)
    {
        var deployRequest = new DeployAppRequest(
            request.BrainId, request.AppKey, request.Version, request.Digest, request.AssemblyBase64,
            request.StateJson, request.SettingsJson, verifiedCallbackOrigin, request.AppToken);
        var deployResponse = await _workerClient.DeployAsync(worker.WorkerUrl, deployRequest, ct, worker.EnrollKey).ConfigureAwait(false);

        try
        {
            var dispatchRequest = new DispatchAppRequest(
                request.BrainId, request.AppKey, Kind: "command", Name: request.Command, PayloadJson: request.PayloadJson,
                StateJson: deployResponse.StateJson ?? request.StateJson, SettingsJson: request.SettingsJson,
                KernelUrl: verifiedCallbackOrigin, AppToken: request.AppToken);
            var dispatchResponse = await _workerClient.DispatchAsync(worker.WorkerUrl, dispatchRequest, ct, worker.EnrollKey).ConfigureAwait(false);
            return new ConnectedSandboxResponse(
                dispatchResponse.Handled, dispatchResponse.ResultJson, dispatchResponse.UpdatedStateJson, dispatchResponse.Error, machineId);
        }
        finally
        {
            await TryUnloadConnectedAsync(request, worker).ConfigureAwait(false);
        }
    }

    private async Task TryUnloadConnectedAsync(ConnectedSandboxRequest request, LocalSandboxEndpoint worker)
    {
        try
        {
            _ = await _workerClient.UnloadAsync(
                worker.WorkerUrl,
                new UnloadAppRequest(request.BrainId, request.AppKey),
                CancellationToken.None,
                worker.EnrollKey).ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_Local_sandbox_unload_failed_for_conn(_logger, error, request.JobId);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Local sandbox unload failed for connected sandbox job '{Value0}'.")]
    private static partial void Warn_Local_sandbox_unload_failed_for_conn(ILogger logger, Exception exception, object Value0);
}
