using System.Collections.Concurrent;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Log;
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

// Runtime bridge between AppNeuron / CodeOrchestrationSynapse and the isolated IntoChat.OS.Sandbox worker, and the
// local-slot IWorkspaceSandbox for scripts: the dedicated cloud sandbox Container App (SandboxOptions.Url) or the
// environment-scrubbed local IntoChat.OS.Sandbox --unit-host child process when SandboxOptions.EnableLocalSandbox is on.
// A consented Paired PC is asked first, by PairedPcWorkspaceAdapter.
internal sealed class HttpSandboxRuntimeBridge : ISandboxRuntimeBridge, ILocalSandboxExecutor, IBehaviorSandboxExecutor, IAsyncDisposable
{
    private readonly IOptions<SandboxOptions> _options;
    private readonly AppTokenService _tokens;
    private readonly IServiceProvider _services;
    private readonly ILogger<HttpSandboxRuntimeBridge> _logger;
    private readonly HttpSandboxWorkerClient _workerClient;
    private readonly SandboxCallbackProxy _callbackProxy;
    private readonly UnitHostTransport _unitHostTransport;
    private readonly ConcurrentDictionary<string, DeployedAppEntry> _deployments = new(StringComparer.Ordinal);
    private int _disposed;

    public HttpSandboxRuntimeBridge(
        IHttpClientFactory httpClientFactory,
        IOptions<SandboxOptions> options,
        AppTokenService tokens,
        IServiceProvider services,
        ILogger<HttpSandboxRuntimeBridge> logger,
        IConfinedProcessRunner? confinedProcessRunner = null)
    {
        _options = options;
        _tokens = tokens;
        _services = services;
        _logger = logger;
        _workerClient = new HttpSandboxWorkerClient(httpClientFactory, options, services, logger);
        _callbackProxy = new SandboxCallbackProxy(options, tokens, services, ForwardSignalAsync, DeploymentKey, logger);
        _unitHostTransport = new UnitHostTransport(options, services, _callbackProxy, logger, confinedProcessRunner);
    }

    internal ConfinementMode? ActiveUnitHostConfinementMode => _unitHostTransport.ActiveConfinementMode;

    internal string? ActiveUnitHostTempDirectory => _unitHostTransport.ActiveTempDirectory;

    internal string? ActiveUnitHostWorkingDirectory => _unitHostTransport.ActiveWorkingDirectory;

    internal Task<IReadOnlyDictionary<string, string>> ProbeUnitHostEnvironmentAsync(CancellationToken cancellationToken = default)
        => _unitHostTransport.ProbeEnvironmentAsync(cancellationToken);

    internal IConfinedProcessRunner ResolveConfinedProcessRunner()
        => _unitHostTransport.ResolveConfinedProcessRunner();

    internal Guid RegisterRemoteCallback(string deploymentKey, string? canonicalOrigin, string? rejectionReason)
        => _callbackProxy.RegisterRemoteCallback(deploymentKey, canonicalOrigin, rejectionReason);

    internal void UnregisterRemoteCallback(string deploymentKey, Guid registrationId)
        => _callbackProxy.UnregisterRemoteCallback(deploymentKey, registrationId);

    internal bool TryGetActiveRemoteCallback(string deploymentKey, out (string? CanonicalOrigin, string? RejectionReason) active)
        => _callbackProxy.TryGetActiveRemoteCallback(deploymentKey, out active);

    internal string? ResolveKernelCallbackUrl()
        => _workerClient.ResolveKernelCallbackUrl();

    internal static ConfinementSpec BuildUnitHostConfinementSpec(
        UnitHostLaunchCommand command,
        string assemblyPath,
        string contractsDirectory,
        string sessionWorkingDirectory,
        string? sandboxId = null)
        => UnitHostTransport.BuildConfinementSpec(command, assemblyPath, contractsDirectory, sessionWorkingDirectory, sandboxId);

    internal static UnitHostLaunchCommand ResolveUnitHostLaunchCommand(
        string assemblyPath,
        string contractsDirectory,
        bool? isWindows = null)
        => UnitHostTransport.ResolveLaunchCommand(assemblyPath, contractsDirectory, isWindows);

    public bool IsRemoteConfigured => !string.IsNullOrWhiteSpace(_options.Value.Url);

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

    internal sealed record BehaviorDeploySettings(string[] Signals);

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
        return result with { ExecutionTarget = hasDedicatedWorkerUrl ? "cloud-sandbox" : "local-unit-host", ExecutedByMachineId = null };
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

    Task<ConnectedSandboxResponse> ILocalSandboxExecutor.ExecuteAsync(
        ConnectedSandboxRequest request,
        CancellationToken ct)
        => _unitHostTransport.ExecuteLocalAsync(request, DeploymentKey, ct);

    public Task<SandboxDispatchResult> DispatchSignalAsync(
        string brainId,
        string appKey,
        string signalName,
        string payloadJson,
        CancellationToken cancellationToken = default)
        => DispatchAsync(brainId, appKey, "signal", signalName, payloadJson, cancellationToken);

    public Task<SandboxDispatchResult> DispatchScheduleAsync(
        string brainId,
        string appKey,
        string cron,
        CancellationToken cancellationToken = default)
        => DispatchAsync(brainId, appKey, "schedule", cron, null, cancellationToken);

    public Task<SandboxDispatchResult> DispatchCommandAsync(
        string brainId,
        string appKey,
        string command,
        string? payloadJson = null,
        CancellationToken cancellationToken = default)
        => DispatchAsync(brainId, appKey, "command", command, payloadJson, cancellationToken);

    public async Task<View?> RenderAsync(
        string brainId,
        string appKey,
        CancellationToken cancellationToken = default)
    {
        var key = DeploymentKey(brainId, appKey);
        if (!_deployments.TryGetValue(key, out var entry))
        {
            return null;
        }

        var result = await DispatchAsync(brainId, appKey, "render", null, null, cancellationToken).ConfigureAwait(false);
        return result.UpdatedView ?? entry.LatestView;
    }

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

        var workerUrl = _options.Value.Url;
        if (string.IsNullOrWhiteSpace(workerUrl))
        {
            await _unitHostTransport.TryUnloadAsync(
                brainId,
                appKey,
                $"Sandbox --unit-host unload failed for '{brainId}/{appKey}'.",
                cancellationToken).ConfigureAwait(false);
            return;
        }

        try
        {
            _ = await _workerClient.UnloadAsync(
                workerUrl,
                new UnloadAppRequest(brainId, appKey),
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogSwallowed(error, $"Sandbox unload failed for '{brainId}/{appKey}'.");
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
            await _unitHostTransport.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            _callbackProxy.Dispose();
        }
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
        var workerUrl = _options.Value.Url;
        var kernelUrl = string.IsNullOrWhiteSpace(workerUrl) ? "pipe://edge" : _workerClient.ResolveKernelCallbackUrl();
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

        DeployAppResponse response;
        if (string.IsNullOrWhiteSpace(workerUrl))
        {
            var frame = await _unitHostTransport.SendAsync(
                new UnitHostFrameRequest(
                    Id: UnitHostTransport.NewFrameId(),
                    Op: "deploy",
                    Deploy: request),
                cancellationToken).ConfigureAwait(false);
            if (!frame.Ok || frame.Deploy is null)
            {
                throw new InvalidOperationException(
                    $"Sandbox --unit-host deploy failed for '{brainValue}/{package.Key}': {frame.Error ?? "Empty deploy response."}");
            }

            response = frame.Deploy;
        }
        else
        {
            response = await _workerClient.DeployAsync(workerUrl, request, cancellationToken).ConfigureAwait(false);
        }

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
            parsedView,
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
        var workerUrl = _options.Value.Url;
        var kernelUrl = string.IsNullOrWhiteSpace(workerUrl) ? "pipe://edge" : _workerClient.ResolveKernelCallbackUrl();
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

        DispatchAppResponse response;
        if (string.IsNullOrWhiteSpace(workerUrl))
        {
            var frame = await _unitHostTransport.SendAsync(
                new UnitHostFrameRequest(
                    Id: UnitHostTransport.NewFrameId(),
                    Op: "dispatch",
                    Dispatch: request),
                cancellationToken).ConfigureAwait(false);
            if (!frame.Ok || frame.Dispatch is null)
            {
                return new SandboxDispatchResult(
                    Handled: false,
                    ResultJson: null,
                    UpdatedStateJson: existing?.StateJson,
                    UpdatedView: existing?.LatestView,
                    Error: frame.Error ?? "Sandbox --unit-host dispatch failed.");
            }

            response = frame.Dispatch;
        }
        else
        {
            response = await _workerClient.DispatchAsync(workerUrl, request, cancellationToken).ConfigureAwait(false);
        }

        var updatedView = DeserializeView(response.UpdatedViewJson);
        if (existing is not null)
        {
            existing.StateJson = response.UpdatedStateJson ?? existing.StateJson;
            if (updatedView is not null)
            {
                existing.LatestView = updatedView;
            }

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
            var owner = identityClient is not null
                ? await identityClient.OwnerOfBrain(brainId.Value).ConfigureAwait(false)
                : null;
            var resolvedAccount = string.IsNullOrWhiteSpace(owner?.AccountId) ? brainId.Value : owner.AccountId;
            var appPrincipal = DigitalBrain.Capabilities.AppPrincipal.Id(appRef.Key);
            var edge = _services.GetService<DigitalBrain.Access.EdgeAuthority>();
            using (edge?.EnterInProcess())
            using (edge?.Enter(edge.App(appRef.Key, new DigitalBrain.Access.Actor.Person(appPrincipal, resolvedAccount), brainId)))
            {
                var viewId = new NeuronId(brainId, IntoChat.OS.Modules.Flutter.UIVocabulary.ViewType, appRef.ViewPath);
                await SiloNeurons.Get<IView>(_services, viewId).Publish(generation, view).WaitAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogSwallowed(error, $"Optional UI view publication skipped for '{entry.BrainId}/{entry.AppKey}'.");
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

    private sealed class DeployedAppEntry(
        string brainId,
        string appKey,
        AppPackage package,
        string[] signals,
        string[] schedules,
        string[] commands,
        string? stateJson,
        string? settingsJson,
        View? latestView,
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
        public View? LatestView { get; set; } = latestView;
        public string[]? AllowedContracts { get; } = allowedContracts;

        public long NextViewGeneration() => Interlocked.Increment(ref _viewGeneration);
    }
}
