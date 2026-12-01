using System.Collections.Concurrent;
using System.Reflection;
using DigitalBrain.Invocation;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Sandbox;

/// <summary>
/// Hosts named C# script assemblies inside collectible <see cref="AppLoadContext"/> instances with
/// <see cref="CancellationTokenSource"/> lifecycles for the sandbox worker's <c>/scripts/*</c> endpoints.
/// </summary>
public sealed class ScriptSandboxHost : IAsyncDisposable
{
    private static readonly TimeSpan StopGracePeriod = TimeSpan.FromSeconds(5);

    private readonly ConcurrentDictionary<string, HostedScriptSlot> _scripts = new(StringComparer.Ordinal);
    private readonly ILogger<ScriptSandboxHost> _logger;
    private readonly string? _contractsDirectory;

    public ScriptSandboxHost(ILogger<ScriptSandboxHost>? logger = null, string? contractsDirectory = null)
    {
        _logger = logger ?? SandboxConsoleLog.For<ScriptSandboxHost>();
        _contractsDirectory = string.IsNullOrWhiteSpace(contractsDirectory) ? null : contractsDirectory;
        AppLoadContext.ConfigureContractsDirectory(_contractsDirectory);
    }

    public int HostedScriptCount => _scripts.Count;

    public async Task<SandboxHostedScriptResponse> DeployAsync(DeployScriptRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.BrainId);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Name);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.AssemblyBase64);

        var key = Key(request.BrainId, request.Name);
        var bytes = Convert.FromBase64String(request.AssemblyBase64);

        if (_scripts.TryGetValue(key, out var previous))
        {
            await StopSlotAsync(previous, cancellationToken).ConfigureAwait(false);
        }

        var slot = new HostedScriptSlot(
            request.BrainId,
            request.Name,
            string.IsNullOrWhiteSpace(request.Version) ? "1.0.0" : request.Version,
            bytes,
            request.AllowedContracts ?? [],
            request.SubscribedSignals ?? []);
        _scripts[key] = slot;

        return request.AutoStart
            ? await StartAsync(request.BrainId, request.Name, cancellationToken).ConfigureAwait(false)
            : slot.ToResponse();
    }

    public async Task<SandboxHostedScriptResponse> StartAsync(string brainId, string name, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var key = Key(brainId, name);
        if (!_scripts.TryGetValue(key, out var slot))
        {
            throw new KeyNotFoundException($"Sandbox script '{key}' is not deployed.");
        }

        await StopSlotAsync(slot, cancellationToken).ConfigureAwait(false);

        var loadContext = new AppLoadContext($"script:{key}@{slot.Version}", _contractsDirectory);
        MethodInfo? entryMethod;
        try
        {
            using var stream = new MemoryStream(slot.AssemblyBytes, writable: false);
            var assembly = loadContext.LoadFromStream(stream);
            entryMethod = DiscoverEntryMethod(assembly);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to load sandbox script {BrainId}/{Name}.", brainId, name);
            RuntimeProtocol.Forget(loadContext);
            loadContext.Unload();
            slot.Status = "Faulted";
            slot.StartedAt = null;
            slot.LastError = ex.Message;
            return slot.ToResponse();
        }

        var cts = new CancellationTokenSource();
        slot.LoadContext = loadContext;
        slot.Cts = cts;
        slot.Status = "Running";
        slot.StartedAt = DateTimeOffset.UtcNow;
        slot.LastError = null;

        if (entryMethod is not null)
        {
            var capturedMethod = entryMethod;
            slot.ExecutionTask = Task.Run(async () =>
            {
                try
                {
                    var args = capturedMethod.GetParameters().Length == 1 ? new object?[] { cts.Token } : [];
                    var result = capturedMethod.Invoke(null, args);
                    if (result is Task task)
                    {
                        await task.ConfigureAwait(false);
                    }
                    else if (result is ValueTask valueTask)
                    {
                        await valueTask.ConfigureAwait(false);
                    }

                    if (!cts.IsCancellationRequested)
                    {
                        slot.Status = "Stopped";
                        slot.StartedAt = null;
                    }
                }
                catch (OperationCanceledException) when (cts.IsCancellationRequested)
                {
                }
                catch (TargetInvocationException ex) when (ex.InnerException is OperationCanceledException && cts.IsCancellationRequested)
                {
                }
                catch (Exception ex)
                {
                    var unwrapped = ex is TargetInvocationException { InnerException: { } inner } ? inner : ex;
                    _logger.LogWarning(unwrapped, "Sandbox script {BrainId}/{Name} faulted.", brainId, name);
                    slot.Status = "Faulted";
                    slot.StartedAt = null;
                    slot.LastError = unwrapped.Message;
                }
            }, CancellationToken.None);
        }

        return slot.ToResponse();
    }

    public async Task<SandboxHostedScriptResponse> StopAsync(string brainId, string name, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var key = Key(brainId, name);
        if (!_scripts.TryGetValue(key, out var slot))
        {
            throw new KeyNotFoundException($"Sandbox script '{key}' is not deployed.");
        }

        await StopSlotAsync(slot, cancellationToken).ConfigureAwait(false);
        return slot.ToResponse();
    }

    public SandboxHostedScriptResponse[] List(string? brainId = null)
        => _scripts.Values
            .Where(s => string.IsNullOrWhiteSpace(brainId) || string.Equals(s.BrainId, brainId, StringComparison.Ordinal))
            .OrderBy(static s => s.BrainId, StringComparer.Ordinal)
            .ThenBy(static s => s.Name, StringComparer.Ordinal)
            .Select(static s => s.ToResponse())
            .ToArray();

    public async ValueTask DisposeAsync()
    {
        foreach (var slot in _scripts.Values)
        {
            await StopSlotAsync(slot, CancellationToken.None).ConfigureAwait(false);
        }
    }

    private async Task StopSlotAsync(HostedScriptSlot slot, CancellationToken cancellationToken)
    {
        var cts = slot.Cts;
        var task = slot.ExecutionTask;
        var loadContext = slot.LoadContext;

        slot.Cts = null;
        slot.ExecutionTask = null;
        slot.LoadContext = null;

        if (cts is not null)
        {
            try
            {
                await cts.CancelAsync().ConfigureAwait(false);
                if (task is not null)
                {
                    try
                    {
                        await task.WaitAsync(StopGracePeriod, cancellationToken).ConfigureAwait(false);
                    }
                    catch (TimeoutException)
                    {
                        _logger.LogWarning("Sandbox script {BrainId}/{Name} did not exit within grace period.", slot.BrainId, slot.Name);
                    }
                    catch (OperationCanceledException)
                    {
                    }
                }
            }
            finally
            {
                cts.Dispose();
            }
        }

        if (loadContext is not null)
        {
            RuntimeProtocol.Forget(loadContext);
            loadContext.Unload();
        }

        if (slot.Status == "Running")
        {
            slot.Status = "Stopped";
            slot.StartedAt = null;
        }
    }

    private static MethodInfo? DiscoverEntryMethod(Assembly assembly)
    {
        Type[] types;
        try
        {
            types = assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            types = [.. ex.Types.Where(static t => t is not null).Cast<Type>()];
        }

        foreach (var type in types)
        {
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            {
                if (method.Name is not ("RunAsync" or "Run"))
                {
                    continue;
                }

                var parameters = method.GetParameters();
                if (parameters.Length == 0 || (parameters.Length == 1 && parameters[0].ParameterType == typeof(CancellationToken)))
                {
                    return method;
                }
            }
        }

        return null;
    }

    private static string Key(string brainId, string name) => $"{brainId}/{name}";

    private sealed class HostedScriptSlot(
        string brainId,
        string name,
        string version,
        byte[] assemblyBytes,
        string[] allowedContracts,
        string[] subscribedSignals)
    {
        public string BrainId { get; } = brainId;
        public string Name { get; } = name;
        public string Version { get; } = version;
        public byte[] AssemblyBytes { get; } = assemblyBytes;
        public string[] AllowedContracts { get; } = allowedContracts;
        public string[] SubscribedSignals { get; } = subscribedSignals;
        public string Status { get; set; } = "Deployed";
        public DateTimeOffset? StartedAt { get; set; }
        public string? LastError { get; set; }
        public AppLoadContext? LoadContext { get; set; }
        public CancellationTokenSource? Cts { get; set; }
        public Task? ExecutionTask { get; set; }

        public SandboxHostedScriptResponse ToResponse() => new(
            BrainId,
            Name,
            Version,
            Status,
            AllowedContracts,
            SubscribedSignals,
            StartedAt,
            LastError);
    }
}
