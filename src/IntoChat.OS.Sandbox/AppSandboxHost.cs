using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using DigitalBrain.Invocation;
using IntoChat.OS.Host.Http;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Sandbox;

public sealed class AppSandboxHost
{
    private static readonly Uri FallbackKernelUri = new("http://localhost:8080", UriKind.Absolute);
    private static readonly TimeSpan UnloadDrainTimeout = TimeSpan.FromSeconds(5);

    private readonly ConcurrentDictionary<string, LoadedScript> _scripts = new(StringComparer.Ordinal);
    private readonly HttpClient _httpClient;
    private readonly Uri _defaultKernelUri;
    private readonly ILogger<AppSandboxHost> _logger;
    private readonly string? _contractsDirectory;

    [ActivatorUtilitiesConstructor]
    public AppSandboxHost(HttpClient httpClient, IConfiguration configuration, ILogger<AppSandboxHost> logger)
        : this(httpClient, ScriptEntryPointInvoker.ResolveKernelUri(configuration["SANDBOX_KERNEL_URL"], FallbackKernelUri), logger, configuration["contracts-dir"] ?? configuration["SANDBOX_CONTRACTS_DIR"])
    {
    }

    public AppSandboxHost(HttpClient httpClient, Uri? defaultKernelUri = null, ILogger<AppSandboxHost>? logger = null, string? contractsDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        _httpClient = httpClient;
        _defaultKernelUri = defaultKernelUri ?? FallbackKernelUri;
        _logger = logger ?? SandboxConsoleLog.For<AppSandboxHost>();
        _contractsDirectory = string.IsNullOrWhiteSpace(contractsDirectory) ? null : contractsDirectory;
        AppLoadContext.ConfigureContractsDirectory(_contractsDirectory);
    }

    public int LoadedAppCount => _scripts.Count;

    public async Task<DeployAppResponse> DeployAsync(DeployAppRequest request, CancellationToken cancellationToken = default)
    {
        ValidateDeployRequest(request, cancellationToken);
        var key = ScriptEntryPointInvoker.DeploymentKey(request.BrainId, request.AppKey);
        var loaded = LoadAndStartScript(request, key);
        if (_scripts.TryRemove(key, out var previous))
        {
            await UnloadInstanceAsync(previous, cancellationToken).ConfigureAwait(false);
        }

        _scripts[key] = loaded;
        await loaded.Client.WaitForSubscriptionOrExitAsync(loaded.RunTask, TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(false);
        if (loaded.Signals.Length > 0 && loaded.Fault is { } startupFault)
        {
            await CleanupFailedDeployAsync(key, startupFault, cancellationToken).ConfigureAwait(false);
        }

        _logger.LogInformation("Deployed sandbox behavior {BrainId}/{AppKey} version {Version} ({SignalCount} signals).", request.BrainId, request.AppKey, request.Version, loaded.Signals.Length);
        return new DeployAppResponse(request.BrainId, request.AppKey, request.Version, request.Digest, request.AppKey, string.Empty, [], loaded.Signals, [], null, null);
    }

    public async Task<DispatchAppResponse> DispatchAsync(DispatchAppRequest request, CancellationToken cancellationToken = default)
    {
        ValidateDispatchRequest(request);
        var key = ScriptEntryPointInvoker.DeploymentKey(request.BrainId, request.AppKey);
        if (!_scripts.TryGetValue(key, out var loaded))
        {
            throw new KeyNotFoundException($"Sandbox app '{key}' is not deployed.");
        }

        await loaded.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            UpdateClientBindingsIfNeeded(loaded, request);
            return await ExecuteDispatchKindAsync(loaded, request, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            loaded.Gate.Release();
        }
    }

    public async Task<UnloadAppResponse> UnloadAsync(string brainId, string appKey, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        ArgumentException.ThrowIfNullOrWhiteSpace(appKey);
        var key = ScriptEntryPointInvoker.DeploymentKey(brainId, appKey);
        if (!_scripts.TryRemove(key, out var loaded))
        {
            return new UnloadAppResponse(false, brainId, appKey);
        }

        await UnloadInstanceAsync(loaded, cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("Unloaded sandbox behavior {BrainId}/{AppKey}.", brainId, appKey);
        return new UnloadAppResponse(true, brainId, appKey);
    }

    internal static bool TryExtractUnixSocketPath(string? rawUriOrPath, out string socketPath)
        => UnixSocketReadinessProbe.TryExtractSocketPath(rawUriOrPath, out socketPath);

    internal static string ToUnixUri(string socketPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(socketPath);
        var normalized = Path.GetFullPath(socketPath).Replace('\\', '/');
        return normalized.StartsWith('/') ? $"unix://{normalized}" : $"unix:///{normalized}";
    }

    private LoadedScript LoadAndStartScript(DeployAppRequest request, string key)
    {
        var assemblyBytes = Convert.FromBase64String(request.AssemblyBase64);
        var loadContext = new AppLoadContext($"{key}@{request.Version}", _contractsDirectory);
        try
        {
            using var stream = new MemoryStream(assemblyBytes, writable: false);
            var assembly = loadContext.LoadFromStream(stream);
            return ScriptEntryPointInvoker.CreateAndStart(request, assembly, loadContext, ScriptEntryPointInvoker.ResolveKernelUri(request.KernelUrl, _defaultKernelUri), _httpClient, _logger);
        }
        catch
        {
            RuntimeProtocol.Forget(loadContext);
            loadContext.Unload();
            throw;
        }
    }

    private async Task CleanupFailedDeployAsync(string key, Exception startupFault, CancellationToken ct)
    {
        if (_scripts.TryRemove(key, out var failed))
        {
            await UnloadInstanceAsync(failed, ct).ConfigureAwait(false);
        }

        ExceptionDispatchInfo.Throw(startupFault);
    }

    private void UpdateClientBindingsIfNeeded(LoadedScript loaded, DispatchAppRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.KernelUrl) && request.AppToken is null)
        {
            return;
        }

        var updatedUri = !string.IsNullOrWhiteSpace(request.KernelUrl)
            ? ScriptEntryPointInvoker.ResolveKernelUri(request.KernelUrl, _defaultKernelUri)
            : _defaultKernelUri;
        loaded.Client.UpdateBindings(updatedUri, request.AppToken);
    }

    private async Task<DispatchAppResponse> ExecuteDispatchKindAsync(LoadedScript loaded, DispatchAppRequest request, CancellationToken ct)
        => request.Kind.ToLowerInvariant() switch
        {
            "signal" => await DispatchSignalAsync(loaded, request, ct).ConfigureAwait(false),
            "command" => await DispatchCommandAsync(loaded, ct).ConfigureAwait(false),
            _ => new DispatchAppResponse(false, null, null, null, $"Unsupported dispatch kind '{request.Kind}'."),
        };

    private async Task<DispatchAppResponse> DispatchSignalAsync(LoadedScript loaded, DispatchAppRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return new DispatchAppResponse(false, null, null, null);
        }

        try
        {
            var handled = await loaded.Client.EnqueueSignalEventAsync(request.Name, request.PayloadJson, cancellationToken: ct).ConfigureAwait(false);
            return !handled && loaded.Fault is { } existingFault
                ? new DispatchAppResponse(true, null, null, null, existingFault.Message)
                : new DispatchAppResponse(handled, null, null, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Error dispatching signal '{Name}' to {BrainId}/{AppKey}.", request.Name, request.BrainId, request.AppKey);
            return new DispatchAppResponse(true, null, null, null, ex.Message);
        }
    }

    private static async Task<DispatchAppResponse> DispatchCommandAsync(LoadedScript loaded, CancellationToken ct)
    {
        await loaded.RunTask.WaitAsync(ct).ConfigureAwait(false);
        if (loaded.Fault is { } fault)
        {
            return new DispatchAppResponse(true, null, null, null, fault.Message);
        }

        var resultJson = loaded.Result is null ? null : JsonSerializer.Serialize(loaded.Result, loaded.Result.GetType(), IntoChatClient.JsonOptions);
        return new DispatchAppResponse(true, resultJson, null, null);
    }

    private async Task UnloadInstanceAsync(LoadedScript loaded, CancellationToken ct)
    {
        try
        {
            await loaded.Cts.CancelAsync().ConfigureAwait(false);
        }
        catch (ObjectDisposedException error)
        {
            _logger.LogDebug(error, "Behavior cancellation source already disposed.");
        }

        loaded.Client.MarkCanceled(loaded.Cts.Token);
        await DrainScriptTaskAsync(loaded.RunTask, ct).ConfigureAwait(false);
        loaded.Cts.Dispose();
        await loaded.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            RuntimeProtocol.Forget(loaded.LoadContext);
            loaded.LoadContext.Unload();
        }
        finally
        {
            loaded.Gate.Release();
            loaded.Gate.Dispose();
        }
    }

    private async Task DrainScriptTaskAsync(Task runTask, CancellationToken ct)
    {
        try
        {
            await runTask.WaitAsync(UnloadDrainTimeout, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex)
        {
            _logger.LogDebug(ex, "Sandboxed behavior script drained via cancellation.");
        }
        catch (TimeoutException error)
        {
            _logger.LogWarning(error, "Sandboxed behavior script did not drain cleanly before unload.");
        }
    }

    private static void ValidateDeployRequest(DeployAppRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.BrainId);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.AppKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.AssemblyBase64);
        ct.ThrowIfCancellationRequested();
    }
    private static void ValidateDispatchRequest(DispatchAppRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.BrainId);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.AppKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Kind);
    }
}
