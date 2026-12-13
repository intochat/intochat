using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Invocation;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Sandbox;

/// <summary>DI singleton hosting isolated collectible <see cref="AppLoadContext"/> instances for compiled top-level <see cref="IBrain"/> behavior scripts.</summary>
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
    public AppSandboxHost(
        HttpClient httpClient,
        IConfiguration configuration,
        ILogger<AppSandboxHost> logger)
        : this(
            httpClient,
            ResolveKernelUri(configuration["SANDBOX_KERNEL_URL"], FallbackKernelUri),
            logger,
            configuration["contracts-dir"] ?? configuration["SANDBOX_CONTRACTS_DIR"])
    {
    }

    public AppSandboxHost(
        HttpClient httpClient,
        Uri? defaultKernelUri = null,
        ILogger<AppSandboxHost>? logger = null,
        string? contractsDirectory = null)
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
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.BrainId);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.AppKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.AssemblyBase64);
        cancellationToken.ThrowIfCancellationRequested();

        var key = DeploymentKey(request.BrainId, request.AppKey);
        var assemblyBytes = Convert.FromBase64String(request.AssemblyBase64);
        var loadContext = new AppLoadContext($"{key}@{request.Version}", _contractsDirectory);

        LoadedScript loaded;
        try
        {
            using var stream = new MemoryStream(assemblyBytes, writable: false);
            var assembly = loadContext.LoadFromStream(stream);
            loaded = CreateLoadedScript(request, assembly, loadContext);
        }
        catch
        {
            RuntimeProtocol.Forget(loadContext);
            loadContext.Unload();
            throw;
        }

        if (_scripts.TryRemove(key, out var previous))
        {
            await UnloadInstanceAsync(previous, cancellationToken).ConfigureAwait(false);
        }

        _scripts[key] = loaded;

        await loaded.Client.WaitForSubscriptionOrExitAsync(loaded.RunTask, TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(false);

        if (loaded.Signals.Length > 0 && loaded.Fault is { } startupFault)
        {
            if (_scripts.TryRemove(key, out var failed))
            {
                await UnloadInstanceAsync(failed, cancellationToken).ConfigureAwait(false);
            }

            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(startupFault);
        }

        _logger.LogInformation(
            "Deployed sandbox behavior {BrainId}/{AppKey} version {Version} ({SignalCount} signals).",
            request.BrainId,
            request.AppKey,
            request.Version,
            loaded.Signals.Length);

        return new DeployAppResponse(
            request.BrainId,
            request.AppKey,
            request.Version,
            request.Digest,
            Title: request.AppKey,
            Summary: string.Empty,
            Commands: [],
            Signals: loaded.Signals,
            Schedules: [],
            InitialViewJson: null,
            StateJson: null);
    }

    public async Task<DispatchAppResponse> DispatchAsync(DispatchAppRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.BrainId);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.AppKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Kind);

        var key = DeploymentKey(request.BrainId, request.AppKey);
        if (!_scripts.TryGetValue(key, out var loaded))
        {
            throw new KeyNotFoundException($"Sandbox app '{key}' is not deployed.");
        }

        await loaded.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!string.IsNullOrWhiteSpace(request.KernelUrl) || request.AppToken is not null)
            {
                var updatedKernelUri = !string.IsNullOrWhiteSpace(request.KernelUrl)
                    ? ResolveKernelUri(request.KernelUrl, _defaultKernelUri)
                    : _defaultKernelUri;
                loaded.Client.UpdateBindings(updatedKernelUri, request.AppToken);
            }

            switch (request.Kind.ToLowerInvariant())
            {
                case "signal":
                    if (string.IsNullOrWhiteSpace(request.Name))
                    {
                        return new DispatchAppResponse(false, null, null, null);
                    }

                    try
                    {
                        var handled = await loaded.Client.EnqueueSignalEventAsync(
                            request.Name,
                            request.PayloadJson,
                            cancellationToken: cancellationToken).ConfigureAwait(false);

                        if (!handled && loaded.Fault is { } existingFault)
                        {
                            return new DispatchAppResponse(true, null, null, null, existingFault.Message);
                        }

                        return new DispatchAppResponse(handled, null, null, null);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        _logger.LogError(
                            ex,
                            "Error dispatching signal '{Name}' to {BrainId}/{AppKey}.",
                            request.Name,
                            request.BrainId,
                            request.AppKey);
                        return new DispatchAppResponse(true, null, null, null, ex.Message);
                    }

                case "command":
                    await loaded.RunTask.WaitAsync(cancellationToken).ConfigureAwait(false);
                    if (loaded.Fault is { } fault)
                    {
                        return new DispatchAppResponse(true, null, null, null, fault.Message);
                    }

                    var resultJson = loaded.Result is null
                        ? null
                        : JsonSerializer.Serialize(loaded.Result, loaded.Result.GetType(), IntoChatClient.JsonOptions);
                    return new DispatchAppResponse(true, resultJson, null, null);

                default:
                    return new DispatchAppResponse(
                        Handled: false,
                        ResultJson: null,
                        UpdatedStateJson: null,
                        UpdatedViewJson: null,
                        Error: $"Unsupported dispatch kind '{request.Kind}'.");
            }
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

        var key = DeploymentKey(brainId, appKey);
        if (!_scripts.TryRemove(key, out var loaded))
        {
            return new UnloadAppResponse(Unloaded: false, brainId, appKey);
        }

        await UnloadInstanceAsync(loaded, cancellationToken).ConfigureAwait(false);
        _logger.LogInformation(
            "Unloaded sandbox behavior {BrainId}/{AppKey}.",
            brainId,
            appKey);
        return new UnloadAppResponse(Unloaded: true, brainId, appKey);
    }

    private LoadedScript CreateLoadedScript(DeployAppRequest request, Assembly assembly, AppLoadContext loadContext)
    {
        var (runMethod, usesScriptGlobals) = ResolveEntryPoint(assembly);
        var kernelUri = ResolveKernelUri(request.KernelUrl, _defaultKernelUri);
        var appToken = request.AppToken ?? string.Empty;
        var client = new IntoChatClient(request.BrainId, request.AppKey, kernelUri, appToken, _httpClient, _logger);
        var subscribedSignals = ParseBehaviorSignals(request.SettingsJson);
        var cts = new CancellationTokenSource();

        var loaded = new LoadedScript(loadContext, client, cts, subscribedSignals);
        loaded.RunTask = Task.Run(async () =>
        {
            try
            {
                object? raw = usesScriptGlobals
                    ? runMethod.Invoke(null, [client, cts.Token])
                    : InvokeAssemblyEntryPoint(runMethod);

                loaded.Result = await UnwrapInvocationOutcomeAsync(raw, runMethod.ReturnType, cts.Token).ConfigureAwait(false);
                client.MarkCompleted();
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested)
            {
                client.MarkCanceled(cts.Token);
            }
            catch (TargetInvocationException ex) when (ex.InnerException is OperationCanceledException && cts.IsCancellationRequested)
            {
                client.MarkCanceled(cts.Token);
            }
            catch (Exception ex)
            {
                var unwrapped = ex is TargetInvocationException { InnerException: { } inner } ? inner : ex;
                loaded.Fault = unwrapped;
                client.MarkFaulted(unwrapped);
                _logger.LogWarning(unwrapped, "Sandboxed behavior script {BrainId}/{AppKey} faulted.", request.BrainId, request.AppKey);
            }
        });

        return loaded;
    }

    private static (MethodInfo Method, bool UsesScriptGlobals) ResolveEntryPoint(Assembly assembly)
    {
        var globalsType = assembly.GetType("DigitalBrainScriptBootstrap", throwOnError: false);
        var runMethod = globalsType?.GetMethod(
            "RunEntryPointAsync",
            BindingFlags.Public | BindingFlags.Static,
            binder: null,
            [typeof(IBrain), typeof(CancellationToken)],
            modifiers: null);
        if (runMethod is not null)
        {
            return (runMethod, true);
        }

        if (assembly.EntryPoint is { } entryPoint)
        {
            return (entryPoint, false);
        }

        throw new InvalidOperationException(
            $"Assembly '{assembly.GetName().Name}' contains no DigitalBrainScriptBootstrap.RunEntryPointAsync or EntryPoint.");
    }

    private static object? InvokeAssemblyEntryPoint(MethodInfo entryPoint)
    {
        var parameters = entryPoint.GetParameters();
        return parameters.Length switch
        {
            0 => entryPoint.Invoke(null, null),
            1 when parameters[0].ParameterType == typeof(string[]) => entryPoint.Invoke(null, [Array.Empty<string>()]),
            _ => throw new InvalidOperationException($"Unsupported EntryPoint signature on '{entryPoint.DeclaringType?.FullName}.{entryPoint.Name}'."),
        };
    }

    private static async Task<object?> UnwrapInvocationOutcomeAsync(object? raw, Type returnType, CancellationToken ct)
    {
        if (raw is Task task)
        {
            await task.WaitAsync(ct).ConfigureAwait(false);
            return returnType.IsGenericType
                ? task.GetType().GetProperty("Result", BindingFlags.Instance | BindingFlags.Public)?.GetValue(task)
                : null;
        }

        if (raw is ValueTask valueTask)
        {
            await valueTask.ConfigureAwait(false);
            return null;
        }

        if (raw is not null && raw.GetType() is { IsGenericType: true } vtType && vtType.GetGenericTypeDefinition() == typeof(ValueTask<>))
        {
            var asTask = (Task)vtType.GetMethod("AsTask", BindingFlags.Instance | BindingFlags.Public)!.Invoke(raw, null)!;
            await asTask.WaitAsync(ct).ConfigureAwait(false);
            return asTask.GetType().GetProperty("Result", BindingFlags.Instance | BindingFlags.Public)?.GetValue(asTask);
        }

        return raw;
    }

    private async Task UnloadInstanceAsync(LoadedScript loaded, CancellationToken cancellationToken)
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

        try
        {
            await loaded.RunTask.WaitAsync(UnloadDrainTimeout, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (TimeoutException error)
        {
            _logger.LogWarning(error, "Sandboxed behavior script did not drain cleanly before unload.");
        }

        loaded.Cts.Dispose();

        await loaded.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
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

    private static string[] ParseBehaviorSignals(string? settingsJson)
    {
        if (string.IsNullOrWhiteSpace(settingsJson))
        {
            return [];
        }

        try
        {
            using var doc = JsonDocument.Parse(settingsJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return [];
            }

            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (string.Equals(prop.Name, "signals", StringComparison.OrdinalIgnoreCase)
                    && prop.Value.ValueKind == JsonValueKind.Array)
                {
                    return
                    [
                        .. prop.Value.EnumerateArray()
                            .Where(static e => e.ValueKind == JsonValueKind.String)
                            .Select(static e => e.GetString()!)
                            .Where(static s => !string.IsNullOrWhiteSpace(s))
                            .Distinct(StringComparer.OrdinalIgnoreCase),
                    ];
                }
            }
        }
        catch (JsonException ex)
        {
            SandboxConsoleLog.For(typeof(AppSandboxHost)).LogDebug(ex, "Malformed sandbox settings JSON while parsing behavior signals.");
        }

        return [];
    }

    private static string DeploymentKey(string brainId, string appKey)
        => new NeuronId(brainId is ['@', .. var sys] ? BrainId.System(sys) : new BrainId(brainId), "app", appKey).FullKey();

    internal static bool TryExtractUnixSocketPath(string? rawUriOrPath, out string socketPath)
    {
        socketPath = string.Empty;
        if (string.IsNullOrWhiteSpace(rawUriOrPath))
        {
            return false;
        }

        var trimmed = rawUriOrPath.Trim();
        const string prefix = "unix://";
        if (!trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var pathPart = trimmed[prefix.Length..];
        if (string.IsNullOrWhiteSpace(pathPart))
        {
            return false;
        }

        if (OperatingSystem.IsWindows()
            && pathPart.Length >= 3
            && pathPart[0] == '/'
            && char.IsAsciiLetter(pathPart[1])
            && pathPart[2] == ':')
        {
            pathPart = pathPart[1..];
        }

        socketPath = Path.GetFullPath(pathPart);
        return true;
    }

    internal static string ToUnixUri(string socketPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(socketPath);
        var normalized = Path.GetFullPath(socketPath).Replace('\\', '/');
        return normalized.StartsWith('/') ? $"unix://{normalized}" : $"unix:///{normalized}";
    }

    private static Uri ResolveKernelUri(string? candidate, Uri fallback)
    {
        if (TryExtractUnixSocketPath(candidate, out _))
        {
            return new Uri("http://localhost", UriKind.Absolute);
        }

        var resolved = !string.IsNullOrWhiteSpace(candidate) && Uri.TryCreate(candidate, UriKind.Absolute, out var parsed)
            ? parsed
            : fallback;

        if (resolved.IsLoopback
            && string.Equals(Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER"), "true", StringComparison.OrdinalIgnoreCase))
        {
            return new UriBuilder(resolved) { Host = "host.docker.internal" }.Uri;
        }

        return resolved;
    }

    private sealed class LoadedScript(
        AppLoadContext loadContext,
        IntoChatClient client,
        CancellationTokenSource cts,
        string[] signals)
    {
        public SemaphoreSlim Gate { get; } = new(1, 1);
        public AppLoadContext LoadContext { get; } = loadContext;
        public IntoChatClient Client { get; } = client;
        public CancellationTokenSource Cts { get; } = cts;
        public string[] Signals { get; } = signals;
        public Task RunTask { get; set; } = Task.CompletedTask;
        public object? Result { get; set; }
        public Exception? Fault { get; set; }
    }
}
