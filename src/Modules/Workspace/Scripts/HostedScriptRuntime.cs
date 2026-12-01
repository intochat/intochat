using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Synapses;
using IntoChat.OS.Host.Surface;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps.Scripts;

/// <summary>Live runtime status snapshot for a hosted script managed by <see cref="HostedScriptRuntime"/>.</summary>
internal sealed record LiveHostedScriptState(
    HostedScriptStatus Status,
    DateTimeOffset? StartedAt,
    string? LastError);

/// <summary>
/// Manages collectible <see cref="CollectibleScriptAssembly"/> instances, <see cref="CancellationTokenSource"/> lifecycles,
/// least-privilege <see cref="IScriptBrain"/> handles, and <see cref="IHeldSynapses"/> cleanup for hosted C# scripts.
/// </summary>
internal sealed class HostedScriptRuntime : IAsyncDisposable
{
    private static readonly string[] ForbiddenAssemblyPrefixes =
    [
        "System.Diagnostics.Process",
        "System.Net.Sockets",
        "Microsoft.AspNetCore",
        "IntoChat.OS.Kernel",
        "IntoChat.OS.Host",
        "IntoChat.OS.Modules.Identity",
        "IntoChat.OS.AppHost",
        "IntoChat.OS.Sandbox",
        "DigitalBrain.Runtime.Orleans",
        "DigitalBrain.Identity",
    ];

    private static readonly TimeSpan StopGracePeriod = TimeSpan.FromSeconds(5);

    private readonly ConcurrentDictionary<string, RunningHostedScript> _running = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, LiveHostedScriptState> _liveStates = new(StringComparer.Ordinal);
    private readonly IHeldSynapses _heldSynapses;
    private readonly INeuronProxies _proxies;
    private readonly EdgeAuthority? _edgeAuthority;
    private readonly TimeProvider _time;
    private readonly ILogger<HostedScriptRuntime>? _logger;

    [ActivatorUtilitiesConstructor]
    public HostedScriptRuntime(
        IHeldSynapses heldSynapses,
        INeuronProxies proxies,
        EdgeAuthority? edgeAuthority = null,
        TimeProvider? time = null,
        ILogger<HostedScriptRuntime>? logger = null)
    {
        _heldSynapses = heldSynapses ?? throw new ArgumentNullException(nameof(heldSynapses));
        _proxies = proxies ?? throw new ArgumentNullException(nameof(proxies));
        _edgeAuthority = edgeAuthority;
        _time = time ?? TimeProvider.System;
        _logger = logger;
    }

    public static string[] NormalizeAndValidateAllowedContracts(IEnumerable<string>? allowedContracts)
    {
        var normalized = NeuronContractDiscovery.NormalizeScopeList(allowedContracts ?? []);
        var forbidden = normalized
            .Where(static c =>
                NeuronContractDiscovery.IsAuthorityContract(c)
                || c.Contains('*', StringComparison.Ordinal)
                || string.Equals(c, "identity", StringComparison.OrdinalIgnoreCase)
                || string.Equals(c, "grants", StringComparison.OrdinalIgnoreCase)
                || string.Equals(c, "accounts", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (forbidden.Length > 0)
        {
            throw new UnauthorizedAccessException(
                $"Hosted scripts may not be granted authority or wildcard contract(s): {string.Join(", ", forbidden)}.");
        }

        return normalized;
    }

    public LiveHostedScriptState? TryGetLiveState(BrainId brainId, string scriptName)
        => _liveStates.TryGetValue(Key(brainId, scriptName), out var state) ? state : null;

    public async Task<DateTimeOffset> StartAsync(
        BrainId brainId,
        SkillManifest manifest,
        byte[] assemblyBytes,
        Caller? caller,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(assemblyBytes);

        var allowed = NormalizeAndValidateAllowedContracts(manifest.AllowedContracts);
        var key = Key(brainId, manifest.Name);

        await StopAsync(brainId, manifest.Name, cancellationToken).ConfigureAwait(false);

        var loadedAssembly = CollectibleScriptAssembly.Load(
            $"script.{brainId.Value}.{manifest.Name}@{manifest.Version}",
            assemblyBytes,
            ForbiddenAssemblyPrefixes);
        MethodInfo entryPoint;
        try
        {
            entryPoint = DiscoverEntryPoint(loadedAssembly.Assembly);
        }
        catch
        {
            loadedAssembly.Unload();
            throw;
        }

        var subscriber = IScriptCursor.Subscriber(brainId.Value, manifest.Name, from: null);
        if (manifest.SubscribedSignals is { Length: > 0 })
        {
            var validAliases = manifest.SubscribedSignals
                .Where(static s => !string.IsNullOrWhiteSpace(s))
                .Select(static s => s.Trim())
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            if (validAliases.Length > 0)
            {
                await _heldSynapses.Hold(new HeldStream(subscriber, validAliases), from: 0, cancellationToken).ConfigureAwait(false);
            }
        }

        var cts = new CancellationTokenSource();
        var brain = new HostedScriptBrain(brainId, manifest.Name, allowed, _heldSynapses, _proxies);
        var startedAt = _time.GetUtcNow();
        _liveStates[key] = new LiveHostedScriptState(HostedScriptStatus.Running, startedAt, null);

        var executionTask = Task.Run(async () =>
        {
            using var scope = _edgeAuthority is not null && caller is not null
                ? _edgeAuthority.Enter(caller)
                : null;
            try
            {
                var invokeResult = entryPoint.Invoke(null, BuildEntryArgs(entryPoint, brain, cts.Token));
                if (invokeResult is Task task)
                {
                    await task.ConfigureAwait(false);
                }
                else if (invokeResult is ValueTask valueTask)
                {
                    await valueTask.ConfigureAwait(false);
                }

                if (!cts.IsCancellationRequested)
                {
                    _liveStates[key] = new LiveHostedScriptState(HostedScriptStatus.Stopped, null, null);
                }
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested)
            {
                // Clean shutdown requested by StopAsync.
            }
            catch (TargetInvocationException ex) when (ex.InnerException is OperationCanceledException && cts.IsCancellationRequested)
            {
                // Clean shutdown requested by StopAsync.
            }
            catch (Exception ex)
            {
                var unwrapped = ex is TargetInvocationException { InnerException: { } inner } ? inner : ex;
                _logger?.LogWarning(unwrapped, "Hosted script {BrainId}/{ScriptName} faulted.", brainId.Value, manifest.Name);
                _liveStates[key] = new LiveHostedScriptState(HostedScriptStatus.Faulted, null, unwrapped.Message);
            }
        }, CancellationToken.None);

        var handle = new RunningHostedScript(brainId, manifest.Name, loadedAssembly, brain, cts, executionTask);
        _running[key] = handle;
        return startedAt;
    }

    public async Task StopAsync(BrainId brainId, string scriptName, CancellationToken cancellationToken = default)
    {
        var key = Key(brainId, scriptName);
        if (_running.TryRemove(key, out var handle))
        {
            try
            {
                await handle.Cts.CancelAsync().ConfigureAwait(false);
                try
                {
                    await handle.ExecutionTask.WaitAsync(StopGracePeriod, cancellationToken).ConfigureAwait(false);
                }
                catch (TimeoutException)
                {
                    _logger?.LogWarning("Hosted script {BrainId}/{ScriptName} did not exit within {Timeout}s.", brainId.Value, scriptName, StopGracePeriod.TotalSeconds);
                }
                catch (OperationCanceledException)
                {
                    // Expected on shutdown.
                }
            }
            finally
            {
                handle.Brain.Dispose();
                handle.Cts.Dispose();
                handle.LoadedAssembly.Unload();
            }
        }

        var subscriber = IScriptCursor.Subscriber(brainId.Value, scriptName, from: null);
        await _heldSynapses.Release(subscriber, cancellationToken).ConfigureAwait(false);
        _liveStates[key] = new LiveHostedScriptState(HostedScriptStatus.Stopped, null, null);
    }

    public async ValueTask DisposeAsync()
    {
        var handles = _running.Values.ToArray();
        foreach (var handle in handles)
        {
            await StopAsync(handle.BrainId, handle.ScriptName, CancellationToken.None).ConfigureAwait(false);
        }
    }

    private static string Key(BrainId brainId, string scriptName) => $"{brainId.Value}/{scriptName}";

    private static MethodInfo DiscoverEntryPoint(Assembly assembly)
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
                if (parameters.Length == 2
                    && typeof(IScriptBrain).IsAssignableFrom(parameters[0].ParameterType)
                    && parameters[1].ParameterType == typeof(CancellationToken))
                {
                    return method;
                }

                if (parameters.Length == 1 && typeof(IScriptBrain).IsAssignableFrom(parameters[0].ParameterType))
                {
                    return method;
                }
            }
        }

        throw new InvalidOperationException(
            "Hosted script must contain top-level statements or declare a static RunAsync(IScriptBrain, CancellationToken) entry method.");
    }

    private static object?[] BuildEntryArgs(MethodInfo entryPoint, IScriptBrain brain, CancellationToken ct)
        => entryPoint.GetParameters().Length == 2 ? [brain, ct] : [brain];

    private sealed record RunningHostedScript(
        BrainId BrainId,
        string ScriptName,
        CollectibleScriptAssembly LoadedAssembly,
        HostedScriptBrain Brain,
        CancellationTokenSource Cts,
        Task ExecutionTask);
}

/// <summary>
/// Least-privilege <see cref="IScriptBrain"/> implementation bound to a brain's <see cref="IHeldSynapses"/>
/// and <see cref="INeuronProxies"/>.
/// </summary>
internal sealed class HostedScriptBrain : IScriptBrain
{
    private const int ReadPageSize = 256;
    private static readonly TimeSpan ArrivalWait = TimeSpan.FromSeconds(5);

    private readonly HashSet<string> _allowedContracts;
    private readonly IHeldSynapses _heldSynapses;
    private readonly INeuronProxies _proxies;
    private bool _disposed;

    public HostedScriptBrain(
        BrainId brainId,
        string scriptName,
        IEnumerable<string> allowedContracts,
        IHeldSynapses heldSynapses,
        INeuronProxies proxies)
    {
        BrainId = brainId;
        ScriptName = scriptName;
        _allowedContracts = new HashSet<string>(allowedContracts, StringComparer.OrdinalIgnoreCase);
        _heldSynapses = heldSynapses;
        _proxies = proxies;
    }

    public BrainId BrainId { get; }

    public string ScriptName { get; }

    public T Get<T>() where T : class
        => Get<T>(DefaultNeuronKeyAttribute.Of(typeof(T))
            ?? throw new InvalidOperationException($"{typeof(T).Name} declares no [DefaultNeuronKey]; pass its key: brain.Get<{typeof(T).Name}>(key)."));

    public T Get<T>(string key) where T : class
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var contractName = NeuronProxy.ContractName(typeof(T));
        EnsureContractAllowed(contractName, typeof(T));
        return _proxies.Get<T>(new NeuronId(BrainId, contractName, key));
    }

    public async IAsyncEnumerable<ScriptEvent<T>> On<T>(NeuronId? from = null, [EnumeratorCancellation] CancellationToken ct = default) where T : Signal
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var alias = AliasOf(typeof(T));
        await foreach (var raw in FollowRaw([alias], from, ct).ConfigureAwait(false))
        {
            var signal = (T)RuntimeProtocol.Deserialize(raw.Json.Span, typeof(T))!;
            yield return new ScriptEvent<T>(raw.Position, raw.Publisher.ToString(), signal);
        }
    }

    public IAsyncEnumerable<ScriptEvent<T>> On<T>(string? from, CancellationToken ct = default) where T : Signal
        => On<T>(ParsePublisher(from), ct);

    public IAsyncEnumerable<ScriptEvent<Signal>> On(params Type[] signalTypes)
        => On(from: null, signalTypes, ct: default);

    public async IAsyncEnumerable<ScriptEvent<Signal>> On(NeuronId? from, Type[] signalTypes, [EnumeratorCancellation] CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(signalTypes);
        if (signalTypes.Length == 0)
        {
            throw new ArgumentException("At least one signal type is required.", nameof(signalTypes));
        }

        var typesByAlias = new Dictionary<string, Type>(StringComparer.Ordinal);
        foreach (var type in signalTypes)
        {
            if (type is null || !typeof(Signal).IsAssignableFrom(type))
            {
                throw new ArgumentException($"{type?.Name ?? "null"} is not a Signal type.", nameof(signalTypes));
            }

            typesByAlias[AliasOf(type)] = type;
        }

        var aliases = typesByAlias.Keys.ToArray();
        await foreach (var raw in FollowRaw(aliases, from, ct).ConfigureAwait(false))
        {
            var signalType = typesByAlias.GetValueOrDefault(raw.Alias) ?? signalTypes[0];
            var signal = (Signal)RuntimeProtocol.Deserialize(raw.Json.Span, signalType)!;
            yield return new ScriptEvent<Signal>(raw.Position, raw.Publisher.ToString(), signal);
        }
    }

    private async IAsyncEnumerable<HeldSignal> FollowRaw(
        string[] aliases,
        NeuronId? source,
        [EnumeratorCancellation] CancellationToken ct)
    {
        // This follow's own stream: its cursor is never moved by another follow of the script.
        var stream = new HeldStream(IScriptCursor.Subscriber(BrainId.Value, ScriptName, source), aliases, source);
        await _heldSynapses.Hold(stream, from: 0, ct).ConfigureAwait(false);

        long read = 0;
        while (!ct.IsCancellationRequested)
        {
            var page = await _heldSynapses.Read(stream, read, ReadPageSize, ct).ConfigureAwait(false);
            foreach (var signal in page.Signals)
            {
                ct.ThrowIfCancellationRequested();
                yield return signal;
                await _heldSynapses.Advance(stream, signal.Position, ct).ConfigureAwait(false);
            }

            read = page.Read;
            if (!page.More)
            {
                await _heldSynapses.Arrival(stream, read, ArrivalWait, ct).ConfigureAwait(false);
            }
        }
    }

    private void EnsureContractAllowed(string contractAlias, Type contractType)
    {
        if (_allowedContracts.Contains(contractAlias)
            || _allowedContracts.Contains(contractType.Name)
            || (contractType.FullName is { } fullName && _allowedContracts.Contains(fullName)))
        {
            return;
        }

        throw new UnauthorizedAccessException(
            $"Hosted script '{ScriptName}' is not granted contract '{contractAlias}'. AllowedContracts: [{string.Join(", ", _allowedContracts.Order(StringComparer.Ordinal))}].");
    }

    private static string AliasOf(Type type)
        => type.GetCustomAttribute<SignalAttribute>()?.Alias
           ?? throw new ArgumentException($"{type.Name} is not a [Signal] record.");

    private static NeuronId? ParsePublisher(string? from)
    {
        if (string.IsNullOrWhiteSpace(from))
        {
            return null;
        }

        return NeuronId.TryParse(from, out var id)
            ? id
            : throw new ArgumentException($"'{from}' is not a valid NeuronId.", nameof(from));
    }

    public void Dispose() => _disposed = true;
}
