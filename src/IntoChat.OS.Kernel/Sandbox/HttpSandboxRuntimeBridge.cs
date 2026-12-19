using System.Collections.Concurrent;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Kernel.Sandbox;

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
    internal AppTokenService Tokens => _tokens;
    public bool IsRemoteConfigured => !string.IsNullOrWhiteSpace(_options.Value.Url);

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

    private static BrainId ParseBrain(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        return value.StartsWith('@') ? BrainId.System(value[1..]) : new BrainId(value);
    }

    private static string DeploymentKey(string brainId, string appKey)
        => new NeuronId(brainId is ['@', .. var sys] ? BrainId.System(sys) : new BrainId(brainId), "app", appKey).FullKey();
}
