using System.Reflection;
using System.Runtime.CompilerServices;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Invocation;
using DigitalBrain.Kernel;
using DigitalBrain.Scripting;
using IntoChat.OS.Host.Surface;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps.Scripts;

internal sealed record MountedBehaviorContext(
    IBrain Brain,
    BrainId BrainId,
    Caller? Caller,
    IHeldSynapses? Held,
    ISignalHistory? SignalHistory,
    TimeProvider Clock,
    Func<MountedBehaviorInstance, string, string[], string, string?, long, CancellationToken, Task> AckStream);

internal sealed partial class MountedBehaviorInstance(
    string scriptId, string source, BehaviorCapabilities capabilities, Dictionary<string, PersistedBehaviorCursor> cursors,
    string? experienceId, DateTimeOffset mountedAt, long processedCount, string? ownerPrincipalId, string? ownerAccountId,
    bool isRemote, IBehaviorSandboxExecutor? remoteExecutor)
{
    private readonly Lock _cursorLock = new();
    private readonly Dictionary<string, PersistedBehaviorCursor> _cursors = new(cursors, StringComparer.Ordinal);
    private readonly CancellationTokenSource _cts = new();
    private IAsyncDisposable? _scriptHandle;
    private Task? _loopTask;
    private long _processedCount = processedCount;
    private int _status = (int)BehaviorMountStatus.Mounted;
    private string? _lastError;

    public string ScriptId { get; } = scriptId;
    public string Source { get; } = source;
    public BehaviorCapabilities Capabilities { get; } = capabilities;
    public string? ExperienceId { get; } = experienceId;
    public DateTimeOffset MountedAt { get; } = mountedAt;
    public string? OwnerPrincipalId { get; } = ownerPrincipalId;
    public string? OwnerAccountId { get; } = ownerAccountId;
    public bool IsRemote { get; } = isRemote;
    public IBehaviorSandboxExecutor? RemoteExecutor { get; } = remoteExecutor;
    public BehaviorMountStatus Status { get => (BehaviorMountStatus)Volatile.Read(ref _status); set => Volatile.Write(ref _status, (int)value); }
    public string? LastError { get => Volatile.Read(ref _lastError); set => Volatile.Write(ref _lastError, value); }
    public long ProcessedCount => Interlocked.Read(ref _processedCount);

    public void SetScriptHandle(IAsyncDisposable handle) => _scriptHandle = handle;
    public void StartLoop(Func<CancellationToken, Task> runner) => _loopTask = Task.Run(() => runner(_cts.Token));
    public long GetCursor(string streamKey) { lock (_cursorLock) { return _cursors.TryGetValue(streamKey, out var c) ? c.Position : 0; } }
    public static string StreamKeyOf(IReadOnlyCollection<string> aliases, string? from) => $"{from ?? "*"}|{string.Join(',', aliases.Order(StringComparer.Ordinal))}";
    public static string SignalAliasOf(Type signal) => signal.GetCustomAttribute<SignalAttribute>(inherit: false)?.Alias ?? signal.Name;
    public static string SignalAliasOf(Signal signal) => SignalAliasOf(signal.GetType());

    public void UpdateCursor(string streamKey, string alias, long position, string? sourceFilter)
    {
        Interlocked.Increment(ref _processedCount);
        lock (_cursorLock)
        {
            if (_cursors.TryGetValue(streamKey, out var existing) && existing.Position >= position) { return; }
            _cursors[streamKey] = new PersistedBehaviorCursor(streamKey, alias, position, sourceFilter);
        }
    }

    public PersistedBehaviorCursor[] SnapshotCursors()
    {
        lock (_cursorLock) { return [.. _cursors.Values.OrderBy(static c => c.StreamKey, StringComparer.Ordinal)]; }
    }

    public PersistedBehaviorScript ToPersisted() => new(
        Capabilities.Sha256 is not null ? ScriptId : ScriptId, Capabilities.Sha256 ?? string.Empty, Source,
        Capabilities.ScopedContracts, Capabilities.SubscribedSignals, Status, SnapshotCursors(),
        ExperienceId, MountedAt, LastError, ProcessedCount, OwnerPrincipalId, OwnerAccountId);

    public async Task CancelAndDrainAsync(TimeSpan timeout, ILogger log)
    {
        if (_scriptHandle is { } handle)
        {
            _scriptHandle = null;
            try { await handle.DisposeAsync().ConfigureAwait(false); }
            catch (Exception error) when (error is not OperationCanceledException) { LogDisposeFailed(log, error, ScriptId); }
        }
        try { await _cts.CancelAsync().ConfigureAwait(false); }
        catch (ObjectDisposedException error) { LogCtsDisposed(log, error, ScriptId); }
        await DrainLoopAsync(timeout, log).ConfigureAwait(false);
        _cts.Dispose();
    }

    private async Task DrainLoopAsync(TimeSpan timeout, ILogger log)
    {
        if (_loopTask is not { } task) { return; }
        try { await task.WaitAsync(timeout).ConfigureAwait(false); }
        catch (OperationCanceledException ex) { log.LogDebug(ex, "Behavior loop cancelled for '{ScriptId}'.", ScriptId); }
        catch (TimeoutException error) { LogLoopTimeout(log, error, ScriptId, timeout.TotalSeconds); }
        catch (Exception error) { LogLoopError(log, error, ScriptId); }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Simulated script handle disposal failed for '{ScriptId}'.")]
    private static partial void LogDisposeFailed(ILogger logger, Exception error, string scriptId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Behavior cancellation source already disposed for '{ScriptId}'.")]
    private static partial void LogCtsDisposed(ILogger logger, Exception error, string scriptId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Behavior loop '{ScriptId}' did not finish draining within {Timeout}s.")]
    private static partial void LogLoopTimeout(ILogger logger, Exception error, string scriptId, double timeout);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Behavior loop '{ScriptId}' ended with an error during drain.")]
    private static partial void LogLoopError(ILogger logger, Exception error, string scriptId);
}

internal sealed class MountedBehaviorBrain(
    MountedBehaviorContext host, MountedBehaviorInstance instance, EdgeAuthority? edge, Caller? caller) : IBrain
{
    private const int ReadPageSize = 128;
    private static readonly TimeSpan ArrivalWait = TimeSpan.FromSeconds(5);
    private readonly HashSet<string> _allowedScopes = new(instance.Capabilities.ScopedContracts, StringComparer.OrdinalIgnoreCase);
    private TaskCompletionSource? _readyTcs;

    public BrainId Id => host.BrainId;
    public ValueTask<IReadOnlyList<ISynapse>> GetSynapsesAsync(CancellationToken ct = default) { using var s = EnterCallerScope(); return host.Brain.GetSynapsesAsync(ct); }
    public ValueTask MountAsync(INeuron neuron, CancellationToken ct = default) { using var s = EnterCallerScope(); return host.Brain.MountAsync(neuron, ct); }
    public ValueTask UnmountAsync(NeuronId id, CancellationToken ct = default) { using var s = EnterCallerScope(); return host.Brain.UnmountAsync(id, ct); }
    public ValueTask ConnectAsync(ISynapse synapse, CancellationToken ct = default) { using var s = EnterCallerScope(); return host.Brain.ConnectAsync(synapse, ct); }
    public ValueTask DisconnectAsync(SynapseId id, CancellationToken ct = default) { using var s = EnterCallerScope(); return host.Brain.DisconnectAsync(id, ct); }
    public ValueTask<CauseId> SendAsync(Signal signal, CancellationToken ct = default) { using var s = EnterCallerScope(); return host.Brain.SendAsync(signal, ct); }
    public ValueTask<Impulse<TReply>> AskAsync<TReply>(Signal request, CancellationToken ct = default) where TReply : Signal { using var s = EnterCallerScope(); return host.Brain.AskAsync<TReply>(request, ct); }
    public IAsyncEnumerable<Impulse<Signal>> PropagateAsync(Signal signal, CancellationToken ct = default) { using var s = EnterCallerScope(); return host.Brain.PropagateAsync(signal, ct); }
    public IAsyncEnumerable<Impulse<TSignal>> On<TSignal>(CancellationToken ct = default) where TSignal : Signal { using var s = EnterCallerScope(); return host.Brain.On<TSignal>(ct); }
    public IAsyncEnumerable<Impulse<TSignal>> On<TSignal>(NeuronTarget source, CancellationToken ct = default) where TSignal : Signal { using var s = EnterCallerScope(); return host.Brain.On<TSignal>(source, ct); }
    public IAsyncEnumerable<Impulse<TSignal>> On<TSignal>(INeuron source, CancellationToken ct = default) where TSignal : Signal { using var s = EnterCallerScope(); return host.Brain.On<TSignal>(source, ct); }
    public ValueTask LearnAsync(CauseId cause, Outcome outcome, CancellationToken ct = default) { using var s = EnterCallerScope(); return host.Brain.LearnAsync(cause, outcome, ct); }
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    public void SetReadySignal(TaskCompletionSource readyTcs) => _readyTcs = readyTcs;
    public IDisposable? EnterCallerScope() => edge is not null && caller is not null ? edge.Enter(caller) : null;
    public T Get<T>() where T : class { EnsureScopedContract(typeof(T)); using var s = EnterCallerScope(); return host.Brain.Get<T>(); }
    public T Get<T>(string key) where T : class { EnsureScopedContract(typeof(T)); using var s = EnterCallerScope(); return host.Brain.Get<T>(key); }
    public T Get<T>(NeuronId id) where T : class { EnsureScopedContract(typeof(T)); using var s = EnterCallerScope(); return host.Brain.Get<T>(id); }
    public async ValueTask Publish<TSignal>(TSignal signal, CancellationToken ct = default) where TSignal : Signal { using var s = EnterCallerScope(); _ = await host.Brain.SendAsync(signal, ct).ConfigureAwait(false); }

    public IAsyncEnumerable<BrainEvent<TSignal>> On<TSignal>(string? from = null, CancellationToken ct = default) where TSignal : Signal
        => StreamTypedAsync<TSignal>(from, ct);

    public async IAsyncEnumerable<BrainEvent<Signal>> On(
        Type[] signalTypes, string? from = null, [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(signalTypes);
        var aliases = signalTypes.Select(MountedBehaviorInstance.SignalAliasOf).ToArray();
        var byAlias = signalTypes.ToDictionary(MountedBehaviorInstance.SignalAliasOf, StringComparer.Ordinal);
        var streamKey = MountedBehaviorInstance.StreamKeyOf(aliases, from);
        if (host.Held is { } held)
        {
            await foreach (var ev in ReadHeldAsync(held, aliases, byAlias, streamKey, from, ct).ConfigureAwait(false)) { yield return ev; }
            yield break;
        }
        await foreach (var ev in WatchHistoryAsync(aliases, byAlias, streamKey, from, ct).ConfigureAwait(false)) { yield return ev; }
    }

    private async IAsyncEnumerable<BrainEvent<Signal>> ReadHeldAsync(
        IHeldSynapses held, string[] aliases, Dictionary<string, Type> byAlias,
        string streamKey, string? from, [EnumeratorCancellation] CancellationToken ct)
    {
        var source = IScriptCursor.Publisher(from);
        var stream = new HeldStream(IScriptCursor.Subscriber(Id.Value, instance.ScriptId, source), aliases, source);
        var readPos = instance.GetCursor(streamKey);
        using (EnterCallerScope()) { await held.Hold(stream, readPos, ct).ConfigureAwait(false); }
        _readyTcs?.TrySetResult();
        while (!ct.IsCancellationRequested)
        {
            HeldPage page;
            using (EnterCallerScope()) { page = await held.Read(stream, readPos, ReadPageSize, ct).ConfigureAwait(false); }
            foreach (var sig in page.Signals)
            {
                if (!byAlias.TryGetValue(sig.Alias, out var signalType)) { continue; }
                if (RuntimeProtocol.Deserialize(sig.Json.Span, signalType) is not Signal decoded) { continue; }
                yield return new BrainEvent<Signal>(sig.Position, sig.Publisher, string.Empty, host.Clock.GetUtcNow(), decoded);
                await host.AckStream(instance, streamKey, aliases, sig.Alias, from, sig.Position, ct).ConfigureAwait(false);
            }
            readPos = page.Read;
            if (!page.More) { await held.Arrival(stream, readPos, ArrivalWait, ct).ConfigureAwait(false); }
        }
    }

    private async IAsyncEnumerable<BrainEvent<Signal>> WatchHistoryAsync(
        string[] aliases, Dictionary<string, Type> byAlias, string streamKey, string? from, [EnumeratorCancellation] CancellationToken ct)
    {
        var history = host.SignalHistory ?? throw new NotSupportedException("Behavior host context provides no signal history.");
        _readyTcs?.TrySetResult();
        await foreach (var entry in history.Watch(instance.GetCursor(streamKey), ct).ConfigureAwait(false))
        {
            if (!BrainSourceFilter.Matches(entry.Publisher, from)) { continue; }
            var alias = MountedBehaviorInstance.SignalAliasOf(entry.Signal);
            if (!byAlias.ContainsKey(alias)) { continue; }
            yield return new BrainEvent<Signal>(entry.Sequence, entry.Publisher, entry.TraceId ?? string.Empty, entry.At, entry.Signal);
            await host.AckStream(instance, streamKey, aliases, alias, from, entry.Sequence, ct).ConfigureAwait(false);
        }
    }

    private async IAsyncEnumerable<BrainEvent<TSignal>> StreamTypedAsync<TSignal>(string? from, [EnumeratorCancellation] CancellationToken ct) where TSignal : Signal
    {
        await foreach (var ev in On([typeof(TSignal)], from, ct).ConfigureAwait(false))
        {
            if (ev.Signal is TSignal typed) { yield return new BrainEvent<TSignal>(ev.Sequence, ev.Publisher, ev.TraceId, ev.Timestamp, typed); }
        }
    }

    private void EnsureScopedContract(Type contractType)
    {
        if (NeuronContractDiscovery.IsAuthorityOrInternal(contractType))
        {
            throw new UnauthorizedAccessException($"Behavior script '{instance.ScriptId}' cannot access authority contract '{contractType.FullName}'.");
        }
        if (!NeuronContractDiscovery.IsContractAllowed(contractType.FullName ?? contractType.Name, contractType, _allowedScopes))
        {
            var granted = _allowedScopes.Count == 0 ? "<none>" : string.Join(", ", _allowedScopes.Order(StringComparer.Ordinal));
            throw new UnauthorizedAccessException($"Contract '{contractType.FullName}' is outside behavior script '{instance.ScriptId}' ScopedContracts [{granted}].");
        }
    }
}
