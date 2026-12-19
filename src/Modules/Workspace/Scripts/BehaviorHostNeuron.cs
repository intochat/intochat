using System.Collections.Concurrent;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Invocation;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Scripting;
using IntoChat.OS.Host.Surface;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Apps.Scripts;

[Neuron("behavior.host")]
[OwnerSurface]
internal sealed partial class BehaviorHostNeuron(
    IServiceProvider? services = null,
    IBehaviorScriptCompiler? compiler = null,
    IHeldSynapses? held = null,
    ISandboxRuntimeBridge? sandboxBridge = null,
    IBehaviorSandboxExecutor? sandboxExecutor = null,
    ISimulatedScriptRunner? simulatedRunner = null,
    ILogger<BehaviorHostNeuron>? logger = null) : Neuron<BehaviorHostState>, IBehaviorHost
{
    private static readonly TimeSpan DrainTimeout = TimeSpan.FromSeconds(5);
    private readonly IHeldSynapses? _held = held;
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<BehaviorHostNeuron>.Instance;
    private readonly ConcurrentDictionary<string, MountedBehaviorInstance> _mounted = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _mountGate = new(1, 1);
    private readonly BehaviorGrantCoordinator _grants = new(services, (ILogger?)logger ?? NullLogger<BehaviorHostNeuron>.Instance);
    private readonly BehaviorCompilationService _compilerService = new(services, compiler, sandboxBridge, sandboxExecutor, simulatedRunner, (ILogger?)logger ?? NullLogger<BehaviorHostNeuron>.Instance);

    static BehaviorHostNeuron() => RuntimeProtocol.Register(BehaviorHostJsonContext.Default);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        foreach (var record in State.Mounted ?? [])
        {
            if (cancellationToken.IsCancellationRequested) { break; }
            try { await ActivatePersistedAsync(record, cancellationToken).ConfigureAwait(true); }
            catch (Exception error) when (error is not OperationCanceledException) { LogRestoreFailed(_logger, error, record.ScriptId); }
        }
    }

    protected override async Task OnDeactivate(DeactivationCause cause, CancellationToken cancellationToken)
    {
        var snapshot = _mounted.Values.ToArray();
        foreach (var instance in snapshot) { await DrainAndUnloadAsync(instance, releaseCursors: false, cancellationToken).ConfigureAwait(true); }
        _mounted.Clear();
        if ((State.Mounted?.Length ?? 0) > 0)
        {
            try { await Store(State with { Mounted = [.. snapshot.Select(static s => s.ToPersisted())] }).ConfigureAwait(true); }
            catch (Exception error) when (error is not OperationCanceledException) { LogDeactivateFlushFailed(_logger, error); }
        }
    }

    public Task<BehaviorCapabilities> InspectCapabilities(string scriptId, string csharpSource, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptId);
        ct.ThrowIfCancellationRequested();
        return _compilerService.ResolveCompiler().InspectBehaviorCapabilitiesAsync(scriptId.Trim(), csharpSource ?? string.Empty, ct);
    }

    public async Task<BehaviorMountResult> Mount(string scriptId, string csharpSource, string approvedSha256, string? experienceId = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptId);
        var normalizedId = IScriptCursor.Name(scriptId.Trim());
        var source = csharpSource ?? string.Empty;
        BehaviorGrantCoordinator.RequireMountAuthority(Context.Caller);
        if (!BehaviorCompilationService.VerifyApprovedDigest(normalizedId, source, approvedSha256, out var digestError))
        {
            return new BehaviorMountResult(false, null, [digestError!]);
        }
        var compilation = await _compilerService.ResolveCompiler().CompileBehaviorScriptAsync(normalizedId, source, ct).ConfigureAwait(true);
        if (!compilation.Succeeded) { return new BehaviorMountResult(false, null, compilation.Errors); }
        await _mountGate.WaitAsync(ct).ConfigureAwait(true);
        try { return await MountLockedAsync(normalizedId, source, compilation, experienceId, ct).ConfigureAwait(true); }
        finally { _mountGate.Release(); }
    }

    public async Task<bool> Unmount(string scriptId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptId);
        var normalizedId = IScriptCursor.Name(scriptId.Trim());
        BehaviorGrantCoordinator.RequireMountAuthority(Context.Caller);
        await _mountGate.WaitAsync(ct).ConfigureAwait(true);
        try
        {
            var removedLive = _mounted.TryRemove(normalizedId, out var existing);
            if (existing is not null) { await DrainAndUnloadAsync(existing, releaseCursors: true, ct).ConfigureAwait(true); }
            else if (_held is not null) { await _held.Release(IScriptCursor.Subscriber(Id.Brain.Value, normalizedId, null), ct).ConfigureAwait(true); }
            var current = State.Mounted ?? [];
            var next = current.Where(r => !string.Equals(r.ScriptId, normalizedId, StringComparison.Ordinal)).ToArray();
            if (next.Length != current.Length) { await Store(State with { Mounted = next }).ConfigureAwait(true); }
            await _grants.RevokeGrantsAsync(Id.Brain, Context.Caller, normalizedId, ct).ConfigureAwait(true);
            return removedLive || next.Length != current.Length;
        }
        finally { _mountGate.Release(); }
    }

    public async Task<BehaviorScriptManifest[]> ListMounted(CancellationToken ct = default)
    {
        var list = new List<BehaviorScriptManifest>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var instance in _mounted.Values.OrderBy(static i => i.ScriptId, StringComparer.Ordinal))
        {
            seen.Add(instance.ScriptId);
            list.Add(await BuildManifestAsync(instance, ct).ConfigureAwait(true));
        }
        foreach (var persisted in (State.Mounted ?? []).OrderBy(static r => r.ScriptId, StringComparer.Ordinal))
        {
            if (seen.Contains(persisted.ScriptId)) { continue; }
            var cursors = persisted.Cursors.Select(static c => new BehaviorSignalCursor(c.SignalAlias, c.Position, c.Position, c.SourceFilter)).ToArray();
            list.Add(new(persisted.ScriptId, persisted.Sha256, persisted.ScopedContracts, persisted.SubscribedSignals, persisted.Status, cursors,
                persisted.ExperienceId, persisted.MountedAt, persisted.LastError, persisted.ProcessedCount, persisted.CSharpSource));
        }
        return [.. list];
    }

    private async Task<BehaviorMountResult> MountLockedAsync(
        string normalizedId, string source, BehaviorScriptCompilation compilation, string? experienceId, CancellationToken ct)
    {
        var (ownerPrincipalId, ownerAccountId, preservedCursors) = await PrepareMountCursorsAsync(normalizedId, compilation.Capabilities.SubscribedSignals, ct).ConfigureAwait(true);
        await _grants.EnsureGrantsAsync(Id.Brain, Context.Caller, normalizedId, compilation.Capabilities.ScopedContracts, ownerPrincipalId, ownerAccountId, ct).ConfigureAwait(true);
        var instance = await _compilerService.StartMountAsync(HostContext(), normalizedId, source, compilation, preservedCursors,
            experienceId, Context.Time.GetUtcNow(), 0, ownerPrincipalId, ownerAccountId, ct).ConfigureAwait(true);
        _mounted[normalizedId] = instance;
        await Store(State with { Mounted = [.. _mounted.Values.OrderBy(static i => i.ScriptId, StringComparer.Ordinal).Select(static i => i.ToPersisted())] }).ConfigureAwait(true);
        return new BehaviorMountResult(true, await BuildManifestAsync(instance, ct).ConfigureAwait(true), []);
    }

    private async Task<(string? Principal, string? Account, Dictionary<string, PersistedBehaviorCursor> Cursors)> PrepareMountCursorsAsync(
        string normalizedId, string[] aliases, CancellationToken ct)
    {
        string? ownerPrincipal = Context.Caller?.For?.Principal;
        string? ownerAccount = Context.Caller?.For?.Account;
        var cursors = new Dictionary<string, PersistedBehaviorCursor>(StringComparer.Ordinal);
        if (_mounted.TryRemove(normalizedId, out var existing))
        {
            ownerPrincipal ??= existing.OwnerPrincipalId;
            ownerAccount ??= existing.OwnerAccountId;
            foreach (var c in existing.SnapshotCursors()) { cursors[c.StreamKey] = c; }
            await DrainAndUnloadAsync(existing, releaseCursors: false, ct).ConfigureAwait(true);
        }
        else if ((State.Mounted ?? []).FirstOrDefault(r => string.Equals(r.ScriptId, normalizedId, StringComparison.Ordinal)) is { } prior)
        {
            ownerPrincipal ??= prior.OwnerPrincipalId;
            ownerAccount ??= prior.OwnerAccountId;
            foreach (var c in prior.Cursors) { cursors[c.StreamKey] = c; }
        }
        if (aliases.Length > 0)
        {
            var multiKey = MountedBehaviorInstance.StreamKeyOf(aliases, null);
            if (!cursors.ContainsKey(multiKey)) { cursors[multiKey] = new(multiKey, aliases[0], await ReadJournalHeadAsync(ct).ConfigureAwait(true), null); }
            if (_held is not null) { await _held.Hold(new(IScriptCursor.Subscriber(Id.Brain.Value, normalizedId, null), aliases, null), cursors[multiKey].Position, ct).ConfigureAwait(true); }
        }
        return (ownerPrincipal, ownerAccount, cursors);
    }

    private async Task ActivatePersistedAsync(PersistedBehaviorScript record, CancellationToken ct)
    {
        if (_mounted.ContainsKey(record.ScriptId)) { return; }
        var compilation = await _compilerService.ResolveCompiler().CompileBehaviorScriptAsync(record.ScriptId, record.CSharpSource, ct).ConfigureAwait(true);
        if (!compilation.Succeeded) { LogRestoreCompileFailed(_logger, record.ScriptId, string.Join("; ", compilation.Errors)); return; }
        var cursors = record.Cursors.ToDictionary(static c => c.StreamKey, StringComparer.Ordinal);
        if (_held is not null && compilation.Capabilities.SubscribedSignals.Length > 0)
        {
            var aliases = compilation.Capabilities.SubscribedSignals;
            var key = MountedBehaviorInstance.StreamKeyOf(aliases, null);
            var pos = cursors.TryGetValue(key, out var mc) ? mc.Position : aliases.Select(a => cursors.Values.FirstOrDefault(c => c.SignalAlias == a)?.Position ?? 0).DefaultIfEmpty(0).Min();
            await _held.Hold(new(IScriptCursor.Subscriber(Id.Brain.Value, record.ScriptId, null), aliases, null), pos, ct).ConfigureAwait(true);
        }
        await _grants.EnsureGrantsAsync(Id.Brain, Context.Caller, record.ScriptId, compilation.Capabilities.ScopedContracts, record.OwnerPrincipalId, record.OwnerAccountId, ct).ConfigureAwait(true);
        _mounted[record.ScriptId] = await _compilerService.StartMountAsync(HostContext(), record.ScriptId, record.CSharpSource, compilation,
            cursors, record.ExperienceId, record.MountedAt ?? Context.Time.GetUtcNow(), record.ProcessedCount, record.OwnerPrincipalId, record.OwnerAccountId, ct).ConfigureAwait(true);
    }

    private MountedBehaviorContext HostContext()
        => new(Brain, Id.Brain, Context.Caller, _held, Context.SignalHistory, Context.Time, AckStreamAsync);

    private async Task AckStreamAsync(MountedBehaviorInstance instance, string streamKey, string[] streamAliases, string signalAlias, string? sourceFilter, long sequence, CancellationToken ct)
    {
        instance.UpdateCursor(streamKey, signalAlias, sequence, sourceFilter);
        if (_held is not null)
        {
            var source = IScriptCursor.Publisher(sourceFilter);
            await _held.Advance(new(IScriptCursor.Subscriber(Id.Brain.Value, instance.ScriptId, source), streamAliases.Length > 0 ? streamAliases : [signalAlias], source), sequence, ct).ConfigureAwait(true);
        }
    }

    private async Task DrainAndUnloadAsync(MountedBehaviorInstance instance, bool releaseCursors, CancellationToken ct)
    {
        instance.Status = BehaviorMountStatus.Draining;
        await instance.CancelAndDrainAsync(DrainTimeout, _logger).ConfigureAwait(true);
        if (instance.IsRemote && instance.RemoteExecutor is not null)
        {
            try { await instance.RemoteExecutor.UnloadBehaviorAsync(Id.Brain.Value, instance.ScriptId, ct).ConfigureAwait(true); }
            catch (Exception error) when (error is not OperationCanceledException) { LogUnloadFailed(_logger, error, instance.ScriptId); }
        }
        if (releaseCursors && _held is not null) { await _held.Release(IScriptCursor.Subscriber(Id.Brain.Value, instance.ScriptId, null), ct).ConfigureAwait(true); }
    }

    private async Task<BehaviorScriptManifest> BuildManifestAsync(MountedBehaviorInstance instance, CancellationToken ct)
    {
        var head = await ReadJournalHeadAsync(ct).ConfigureAwait(true);
        var heldByAlias = new Dictionary<string, HeldSynapseSummary>(StringComparer.OrdinalIgnoreCase);
        if (_held is not null)
        {
            foreach (var summary in await _held.List(Id.Brain, ct).ConfigureAwait(true))
            {
                if (!string.Equals(IScriptCursor.ScriptOf(summary.Subscriber), instance.ScriptId, StringComparison.Ordinal)) { continue; }
                head = Math.Max(head, summary.StreamHead);
                foreach (var alias in summary.Aliases) { heldByAlias[alias] = summary; }
            }
        }
        var cursors = instance.SnapshotCursors().Select(c =>
        {
            var pos = heldByAlias.TryGetValue(c.SignalAlias, out var h) ? Math.Max(c.Position, h.Cursor) : c.Position;
            return new BehaviorSignalCursor(c.SignalAlias, pos, Math.Max(head, pos), c.SourceFilter);
        }).ToArray();
        return new(instance.ScriptId, instance.Capabilities.Sha256, instance.Capabilities.ScopedContracts, instance.Capabilities.SubscribedSignals,
            instance.Status, cursors, instance.ExperienceId, instance.MountedAt, instance.LastError, instance.ProcessedCount, instance.Source);
    }

    private async Task<long> ReadJournalHeadAsync(CancellationToken ct)
        => Context.SignalHistory is { } history ? (await history.Read(long.MaxValue, 1, ct).ConfigureAwait(true)).Last : 0;

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to restore mounted behavior script '{ScriptId}' on activation.")]
    private static partial void LogRestoreFailed(ILogger logger, Exception error, string scriptId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to flush behavior host state during deactivation.")]
    private static partial void LogDeactivateFlushFailed(ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Persisted behavior script '{ScriptId}' failed validation on restore: {Errors}")]
    private static partial void LogRestoreCompileFailed(ILogger logger, string scriptId, string errors);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Remote sandbox unload failed for '{ScriptId}'.")]
    private static partial void LogUnloadFailed(ILogger logger, Exception error, string scriptId);
}
