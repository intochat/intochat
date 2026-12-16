using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using DigitalBrain;
using DigitalBrain.Identity.Local.Machine;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.UI;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Flutter.Views;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Kernel.Sandbox;

// Runtime bridge between AppNeuron / BehaviorHostNeuron / IWorkspaceSandbox / RoslynNeuron and the isolated IntoChat.OS.Sandbox worker:
// either the dedicated cloud sandbox Container App (SandboxOptions.Url) or the locally spawned, confined out-of-process
// IntoChat.OS.Sandbox Kestrel worker when SandboxOptions.EnableLocalSandbox is enabled.
// A consented Paired PC is asked first, by PairedPcWorkspaceAdapter.
internal sealed partial class HttpSandboxRuntimeBridge : ISandboxRuntimeBridge, ILocalSandboxExecutor, IBehaviorSandboxExecutor, IRoslynSandboxBridge, IAsyncDisposable
{
    private readonly IOptions<SandboxOptions> _options;
    private readonly AppTokenService _tokens;
    private readonly IServiceProvider _services;
    private readonly ILogger<HttpSandboxRuntimeBridge> _logger;
    private readonly HttpSandboxWorkerClient _workerClient;
    private readonly SandboxCallbackProxy _callbackProxy;
    private readonly LocalConfinedSandboxHost _localHost;
    private readonly ConcurrentDictionary<string, DeployedAppEntry> _deployments = new(StringComparer.Ordinal);
    private int _disposed;

    public HttpSandboxRuntimeBridge(
        IHttpClientFactory httpClientFactory,
        IOptions<SandboxOptions> options,
        AppTokenService tokens,
        IServiceProvider services,
        ILogger<HttpSandboxRuntimeBridge> logger,
        IConfinedProcessRunner? confinedProcessRunner = null,
        ILoggerFactory? loggerFactory = null)
    {
        _options = options;
        _tokens = tokens;
        _services = services;
        _logger = logger;
        _workerClient = new HttpSandboxWorkerClient(httpClientFactory, options, services, logger);
        _callbackProxy = new SandboxCallbackProxy(options, tokens, services, ForwardSignalAsync, DeploymentKey, logger);
        _localHost = new LocalConfinedSandboxHost(options, services, logger, confinedProcessRunner, loggerFactory);
    }

    internal ConfinementMode? ActiveLocalConfinementMode => _localHost.ActiveConfinementMode;
    internal string? ActiveLocalTempDirectory => _localHost.ActiveTempDirectory;
    internal string? ActiveLocalWorkingDirectory => _localHost.ActiveWorkingDirectory;
    internal string? ActiveLocalWorkerUrl => _localHost.ActiveWorkerUrl;

    internal IConfinedProcessRunner ResolveConfinedProcessRunner()
        => _localHost.ResolveConfinedProcessRunner();

    internal Guid RegisterRemoteCallback(string deploymentKey, string? canonicalOrigin, string? rejectionReason)
        => _callbackProxy.RegisterRemoteCallback(deploymentKey, canonicalOrigin, rejectionReason);

    internal void UnregisterRemoteCallback(string deploymentKey, Guid registrationId)
        => _callbackProxy.UnregisterRemoteCallback(deploymentKey, registrationId);

    internal bool TryGetActiveRemoteCallback(string deploymentKey, out (string? CanonicalOrigin, string? RejectionReason) active)
        => _callbackProxy.TryGetActiveRemoteCallback(deploymentKey, out active);

    internal string? ResolveKernelCallbackUrl()
        => _workerClient.ResolveKernelCallbackUrl();

    internal static ConfinementSpec BuildLocalConfinementSpec(
        LocalSandboxLaunchCommand command,
        string assemblyPath,
        string contractsDirectory,
        string sessionWorkingDirectory,
        string enrollKey,
        string? kernelCallbackUrl = null,
        string? sandboxId = null,
        bool? isWindows = null)
        => LocalConfinedSandboxHost.BuildConfinementSpec(
            command,
            assemblyPath,
            contractsDirectory,
            sessionWorkingDirectory,
            enrollKey,
            kernelCallbackUrl,
            sandboxId,
            isWindows);

    internal static LocalSandboxLaunchCommand ResolveLocalLaunchCommand(
        string assemblyPath,
        string contractsDirectory,
        bool? isWindows = null)
        => LocalConfinedSandboxHost.ResolveLaunchCommand(assemblyPath, contractsDirectory, isWindows);

    public bool IsRemoteConfigured => !string.IsNullOrWhiteSpace(_options.Value.Url);

    public async Task<TResponse> CallRoslynAsync<TRequest, TResponse>(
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

        var callbackUrl = _workerClient.ResolveKernelCallbackUrl();
        var worker = await ResolveWorkerAsync(callbackUrl, ct).ConfigureAwait(false);
        try
        {
            return await _workerClient.CallRoslynAsync(
                worker.WorkerUrl,
                operation,
                request,
                requestTypeInfo,
                responseTypeInfo,
                ct,
                worker.EnrollKey).ConfigureAwait(false);
        }
        catch (HttpRequestException) when (string.IsNullOrWhiteSpace(_options.Value.Url) && !ct.IsCancellationRequested)
        {
            var restarted = await ResolveWorkerAsync(callbackUrl, ct).ConfigureAwait(false);
            return await _workerClient.CallRoslynAsync(
                restarted.WorkerUrl,
                operation,
                request,
                requestTypeInfo,
                responseTypeInfo,
                ct,
                restarted.EnrollKey).ConfigureAwait(false);
        }
    }

    public async Task<CompileScriptWireResponse> CompileBehaviorAsync(
        CompileScriptWireRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();

        var callbackUrl = _workerClient.ResolveKernelCallbackUrl();
        var worker = await ResolveWorkerAsync(callbackUrl, ct).ConfigureAwait(false);
        try
        {
            return await _workerClient.CompileBehaviorAsync(
                worker.WorkerUrl,
                request,
                ct,
                worker.EnrollKey).ConfigureAwait(false);
        }
        catch (HttpRequestException) when (string.IsNullOrWhiteSpace(_options.Value.Url) && !ct.IsCancellationRequested)
        {
            var restarted = await ResolveWorkerAsync(callbackUrl, ct).ConfigureAwait(false);
            return await _workerClient.CompileBehaviorAsync(
                restarted.WorkerUrl,
                request,
                ct,
                restarted.EnrollKey).ConfigureAwait(false);
        }
    }

    public async Task<EvaluateRuleWireResponse> EvaluateRuleAsync(
        EvaluateRuleWireRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();

        var callbackUrl = _workerClient.ResolveKernelCallbackUrl();
        var worker = await ResolveWorkerAsync(callbackUrl, ct).ConfigureAwait(false);
        try
        {
            return await _workerClient.EvaluateRuleAsync(
                worker.WorkerUrl,
                request,
                ct,
                worker.EnrollKey).ConfigureAwait(false);
        }
        catch (HttpRequestException) when (string.IsNullOrWhiteSpace(_options.Value.Url) && !ct.IsCancellationRequested)
        {
            var restarted = await ResolveWorkerAsync(callbackUrl, ct).ConfigureAwait(false);
            return await _workerClient.EvaluateRuleAsync(
                restarted.WorkerUrl,
                request,
                ct,
                restarted.EnrollKey).ConfigureAwait(false);
        }
    }

    public async Task<VerifySkillWireResponse> VerifySkillAsync(
        VerifySkillWireRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();

        var callbackUrl = _workerClient.ResolveKernelCallbackUrl();
        var worker = await ResolveWorkerAsync(callbackUrl, ct).ConfigureAwait(false);
        try
        {
            return await _workerClient.VerifySkillAsync(
                worker.WorkerUrl,
                request,
                ct,
                worker.EnrollKey).ConfigureAwait(false);
        }
        catch (HttpRequestException) when (string.IsNullOrWhiteSpace(_options.Value.Url) && !ct.IsCancellationRequested)
        {
            var restarted = await ResolveWorkerAsync(callbackUrl, ct).ConfigureAwait(false);
            return await _workerClient.VerifySkillAsync(
                restarted.WorkerUrl,
                request,
                ct,
                restarted.EnrollKey).ConfigureAwait(false);
        }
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

        var appKey = $"script.{scriptId}";
        var settingsJson = JsonSerializer.Serialize(
            new BehaviorDeploySettings(subscribedSignals ?? []),
            SandboxEdgeJsonContext.Default.BehaviorDeploySettings);

        var package = new AppPackage(
            Key: appKey,
            Version: "1.0.0",
            Title: scriptId,
            Summary: string.Empty,
            Icon: string.Empty,
            Category: "Behavior",
            Author: "kernel",
            SourceFiles: [],
            DefaultSettingsJson: settingsJson,
            Digest: sha256,
            Needs: new AppPackageNeeds([], subscribedSignals ?? [], [], []));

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

    internal sealed partial record BehaviorDeploySettings(string[] Signals);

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

    internal AppTokenService Tokens => _tokens;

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
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.BrainId);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.AppKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Command);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.AppToken);
        ct.ThrowIfCancellationRequested();

        var machineId = _services.GetService<MachineId>()?.Value;
        string? verifiedCallbackOrigin = null;
        if (!string.IsNullOrWhiteSpace(request.KernelCallbackUrl)
            && !request.KernelCallbackUrl.TrimStart().StartsWith("pipe://", StringComparison.OrdinalIgnoreCase))
        {
            if (!SandboxCallbackUrlPolicy.TryValidateAndNormalize(
                request.KernelCallbackUrl,
                _options.Value.AllowLoopbackKernelCallback,
                out verifiedCallbackOrigin,
                out var rejectionReason))
            {
                _logger.LogWarning(
                    "Rejected remote KernelCallbackUrl for connected sandbox job '{JobId}' ({BrainId}/{AppKey}): {Reason}",
                    request.JobId,
                    request.BrainId,
                    request.AppKey,
                    rejectionReason);
                return new ConnectedSandboxResponse(
                    Handled: false,
                    ResultJson: null,
                    UpdatedStateJson: null,
                    Error: rejectionReason ?? "Rejected KernelCallbackUrl.",
                    ExecutedByMachineId: machineId);
            }
        }

        var worker = await ResolveWorkerAsync(verifiedCallbackOrigin, ct).ConfigureAwait(false);
        var deployResponse = await _workerClient.DeployAsync(
            worker.WorkerUrl,
            new DeployAppRequest(
                request.BrainId,
                request.AppKey,
                request.Version,
                request.Digest,
                request.AssemblyBase64,
                request.StateJson,
                request.SettingsJson,
                verifiedCallbackOrigin,
                request.AppToken),
            ct,
            worker.EnrollKey).ConfigureAwait(false);

        try
        {
            var dispatchResponse = await _workerClient.DispatchAsync(
                worker.WorkerUrl,
                new DispatchAppRequest(
                    request.BrainId,
                    request.AppKey,
                    Kind: "command",
                    Name: request.Command,
                    PayloadJson: request.PayloadJson,
                    StateJson: deployResponse.StateJson ?? request.StateJson,
                    SettingsJson: request.SettingsJson,
                    KernelUrl: verifiedCallbackOrigin,
                    AppToken: request.AppToken),
                ct,
                worker.EnrollKey).ConfigureAwait(false);

            return new ConnectedSandboxResponse(
                Handled: dispatchResponse.Handled,
                ResultJson: dispatchResponse.ResultJson,
                UpdatedStateJson: dispatchResponse.UpdatedStateJson,
                Error: dispatchResponse.Error,
                ExecutedByMachineId: machineId);
        }
        finally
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
            if (!string.Equals(entry.BrainId, brainId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!entry.Signals.Any(sig => string.Equals(sig, signalName, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            var result = await DispatchSignalAsync(brainId, entry.AppKey, signalName, payloadJson, cancellationToken)
                .ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(result.Error))
            {
                _logger.LogWarning(
                    "Signal '{Signal}' dispatch to sandbox app '{BrainId}/{AppKey}' reported error: {Error}",
                    signalName,
                    brainId,
                    entry.AppKey,
                    result.Error);
            }
        }
    }

    public async Task UnloadAsync(
        string brainId,
        string appKey,
        CancellationToken cancellationToken = default)
    {
        var key = DeploymentKey(brainId, appKey);
        _deployments.TryRemove(key, out _);

        string workerUrl;
        string? enrollKey;
        if (!string.IsNullOrWhiteSpace(_options.Value.Url))
        {
            workerUrl = _options.Value.Url;
            enrollKey = _options.Value.EnrollKey;
        }
        else if (_localHost.TryGetActiveEndpoint(out var localEndpoint))
        {
            workerUrl = localEndpoint.WorkerUrl;
            enrollKey = localEndpoint.EnrollKey;
        }
        else
        {
            return;
        }

        try
        {
            _ = await _workerClient.UnloadAsync(
                workerUrl,
                new UnloadAppRequest(brainId, appKey),
                cancellationToken,
                enrollKey).ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_Sandbox_unload_failed_for(_logger, error, brainId, appKey);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        try
        {
            await _localHost.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            _workerClient.Dispose();
            _callbackProxy.Dispose();
        }
    }

    private async Task<LocalSandboxEndpoint> ResolveWorkerAsync(string? kernelCallbackUrl, CancellationToken cancellationToken)
    {
        var configuredUrl = _options.Value.Url;
        if (!string.IsNullOrWhiteSpace(configuredUrl))
        {
            return new LocalSandboxEndpoint(configuredUrl, _options.Value.EnrollKey ?? string.Empty);
        }

        if (!_options.Value.EnableLocalSandbox)
        {
            throw new InvalidOperationException(
                "Local desktop sandbox is disabled and no dedicated Sandbox:Url worker is configured.");
        }

        return await _localHost.EnsureStartedAsync(kernelCallbackUrl, cancellationToken).ConfigureAwait(false);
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

        var brainValue = brainId.Value;
        var key = DeploymentKey(brainValue, package.Key);
        var normalizedScope = allowedContracts is null
            ? null
            : IntoChat.OS.Host.Surface.NeuronContractDiscovery.NormalizeScopeList(allowedContracts);
        var token = normalizedScope is null
            ? _tokens.Issue(brainValue, package.Key)
            : _tokens.IssueScoped(brainId, package.Key, normalizedScope);
        var kernelUrl = _workerClient.ResolveKernelCallbackUrl();
        var worker = await ResolveWorkerAsync(kernelUrl, cancellationToken).ConfigureAwait(false);

        var request = new DeployAppRequest(
            brainValue,
            package.Key,
            package.Version,
            package.Digest,
            Convert.ToBase64String(assemblyBytes),
            stateJson,
            settingsJson,
            kernelUrl,
            token);

        var response = await _workerClient.DeployAsync(worker.WorkerUrl, request, cancellationToken, worker.EnrollKey).ConfigureAwait(false);

        var parsedView = DeserializeView(response.InitialViewJson);
        var entry = new DeployedAppEntry(
            brainValue,
            package.Key,
            package,
            response.Signals,
            response.Schedules,
            [.. response.Commands.Select(c => c.Name)],
            response.StateJson ?? stateJson,
            settingsJson,
            normalizedScope);
        _deployments[key] = entry;

        await PublishViewAsync(entry, parsedView, cancellationToken).ConfigureAwait(false);

        return new SandboxDeploymentResult(
            Succeeded: true,
            Error: null,
            response.Signals,
            response.Schedules,
            [.. response.Commands.Select(c => c.Name)],
            parsedView);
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

        var key = DeploymentKey(brainId, appKey);
        _deployments.TryGetValue(key, out var existing);

        var token = existing?.AllowedContracts is { } scopedContracts
            ? _tokens.IssueScoped(ParseBrain(brainId), appKey, scopedContracts)
            : _tokens.Issue(brainId, appKey);
        var kernelUrl = _workerClient.ResolveKernelCallbackUrl();
        var worker = await ResolveWorkerAsync(kernelUrl, cancellationToken).ConfigureAwait(false);

        var request = new DispatchAppRequest(
            brainId,
            appKey,
            kind,
            name,
            payloadJson,
            existing?.StateJson,
            existing?.SettingsJson,
            kernelUrl,
            token);

        var response = await _workerClient.DispatchAsync(worker.WorkerUrl, request, cancellationToken, worker.EnrollKey).ConfigureAwait(false);

        var updatedView = DeserializeView(response.UpdatedViewJson);
        if (existing is not null)
        {
            existing.StateJson = response.UpdatedStateJson ?? existing.StateJson;
            await PublishViewAsync(existing, updatedView, cancellationToken).ConfigureAwait(false);
        }

        return new SandboxDispatchResult(
            response.Handled,
            response.ResultJson,
            response.UpdatedStateJson,
            updatedView,
            response.Error);
    }

    private async Task PublishViewAsync(DeployedAppEntry entry, View? view, CancellationToken cancellationToken)
    {
        if (view is null || _services.GetService<Orleans.IGrainFactory>() is null)
        {
            return;
        }

        try
        {
            var generation = entry.NextViewGeneration();
            var brainId = new BrainId(entry.BrainId);
            var appRef = IntoChat.OS.Host.Primitives.AppRef.TryParse(brainId, entry.AppKey, out var parsed)
                ? parsed
                : IntoChat.OS.Host.Primitives.AppRef.Of(brainId, entry.AppKey);
            var identityClient = _services.GetService<IntoChat.OS.Modules.Identity.Contracts.Accounts.IIdentityClient>();
            var stamp = await IntoChat.OS.Modules.Identity.Contracts.Accounts.BrainOwners
                .ResolveOrFallbackStampAsync(identityClient, brainId, cancellationToken)
                .ConfigureAwait(false);
            var edge = _services.GetService<DigitalBrain.Access.EdgeAuthority>();
            using (edge?.EnterInProcess())
            using (edge?.Enter(stamp.ToAppCaller(edge, appRef.Key)))
            {
                var viewId = new NeuronId(brainId, IntoChat.OS.Modules.Flutter.UIVocabulary.ViewType, appRef.ViewPath);
                await SiloNeurons.Get<IView>(_services, viewId).Publish(generation, view).WaitAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_Optional_UI_view_publication_skipped(_logger, error, entry.BrainId, entry.AppKey);
        }
    }

    private static View? DeserializeView(string? viewJson)
        => string.IsNullOrWhiteSpace(viewJson)
            ? null
            : JsonSerializer.Deserialize(viewJson, SandboxEdgeJsonContext.Default.View);

    private static BrainId ParseBrain(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        return value.StartsWith('@') ? BrainId.System(value[1..]) : new BrainId(value);
    }

    private static string DeploymentKey(string brainId, string appKey)
        => new NeuronId(brainId is ['@', .. var sys] ? BrainId.System(sys) : new BrainId(brainId), "app", appKey).FullKey();

    private sealed partial class DeployedAppEntry(
        string brainId,
        string appKey,
        AppPackage package,
        string[] signals,
        string[] schedules,
        string[] commands,
        string? stateJson,
        string? settingsJson,
        string[]? allowedContracts = null)
    {
        private long _viewGeneration;

        public string BrainId { get; } = brainId;
        public string AppKey { get; } = appKey;
        public AppPackage Package { get; } = package;
        public string[] Signals { get; } = signals;
        public string[] Schedules { get; } = schedules;
        public string[] Commands { get; } = commands;
        public string? StateJson { get; set; } = stateJson;
        public string? SettingsJson { get; set; } = settingsJson;
        public string[]? AllowedContracts { get; } = allowedContracts;

        public long NextViewGeneration() => Interlocked.Increment(ref _viewGeneration);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Local sandbox unload failed for connected sandbox job '{Value0}'.")]
    private static partial void Warn_Local_sandbox_unload_failed_for_conn(ILogger logger, Exception exception, object Value0);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Sandbox unload failed for '{brainId}/{appKey}'.")]
    private static partial void Warn_Sandbox_unload_failed_for(ILogger logger, Exception exception, string brainId, string appKey);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Optional UI view publication skipped for '{Value0}/{Value1}'.")]
    private static partial void Warn_Optional_UI_view_publication_skipped(ILogger logger, Exception exception, object Value0, object Value1);
}
