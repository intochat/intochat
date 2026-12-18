using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Scripting;
using IntoChat.OS.Host.Surface;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Idn = DigitalBrain.Capabilities.Identity;

namespace IntoChat.OS.Modules.Apps.Scripts;

[GenerateSerializer, Alias("scripts.persisted-cursor")]
internal sealed record PersistedBehaviorCursor(
    [property: Id(0)] string StreamKey,
    [property: Id(1)] string SignalAlias,
    [property: Id(2)] long Position,
    [property: Id(3)] string? SourceFilter = null);

[GenerateSerializer, Alias("scripts.persisted-behavior")]
internal sealed record PersistedBehaviorScript(
    [property: Id(0)] string ScriptId,
    [property: Id(1)] string Sha256,
    [property: Id(2)] string CSharpSource,
    [property: Id(3)] string[] ScopedContracts,
    [property: Id(4)] string[] SubscribedSignals,
    [property: Id(5)] BehaviorMountStatus Status,
    [property: Id(6)] PersistedBehaviorCursor[] Cursors,
    [property: Id(7)] string? ExperienceId = null,
    [property: Id(8)] DateTimeOffset? MountedAt = null,
    [property: Id(9)] string? LastError = null,
    [property: Id(10)] long ProcessedCount = 0,
    [property: Id(11)] string? OwnerPrincipalId = null,
    [property: Id(12)] string? OwnerAccountId = null);

[GenerateSerializer, Alias("scripts.behavior-host-state")]
internal sealed record BehaviorHostState(
    [property: Id(0)] PersistedBehaviorScript[]? Mounted = null)
{
    public BehaviorHostState() : this([]) { }
}

/// <summary>
/// Plane A behavior host neuron backing <see cref="IBehaviorHost"/>: inspects, compiles, validates,
/// hot-mounts, drains/unmounts, and supervises reactive C# behavior scripts over <see cref="IBrain"/>
/// and durable <see cref="IHeldSynapses"/> cursors. Production hosts execute compiled assemblies
/// out-of-process via <see cref="IBehaviorSandboxExecutor"/>; <c>TestOS</c> runs them via
/// <see cref="ISimulatedScriptRunner"/>.
/// </summary>
[Neuron("behavior.host")]
[OwnerSurface]
internal sealed class BehaviorHostNeuron(
    IServiceProvider? services = null,
    IBehaviorScriptCompiler? compiler = null,
    IHeldSynapses? held = null,
    ISandboxRuntimeBridge? sandboxBridge = null,
    IBehaviorSandboxExecutor? sandboxExecutor = null,
    ISimulatedScriptRunner? simulatedRunner = null,
    ILogger<BehaviorHostNeuron>? logger = null)
    : Neuron<BehaviorHostState>, IBehaviorHost
{
    private static readonly TimeSpan DrainTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ArrivalWait = TimeSpan.FromSeconds(5);
    private const int ReadPageSize = 128;

    private readonly IHeldSynapses? _held = held;
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<BehaviorHostNeuron>.Instance;
    private readonly ConcurrentDictionary<string, MountedBehaviorInstance> _mounted = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _mountGate = new(1, 1);

    private IBehaviorScriptCompiler ResolveCompiler()
        => compiler
            ?? ResolveService<IBehaviorScriptCompiler>()
            ?? IBehaviorScriptCompiler.TestDefault
            ?? throw new InvalidOperationException($"{nameof(IBehaviorScriptCompiler)} is not registered.");

    static BehaviorHostNeuron()
    {
        RuntimeProtocol.Register(BehaviorHostJsonContext.Default);
    }

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        var persisted = State.Mounted ?? [];
        if (persisted.Length == 0)
        {
            return;
        }

        foreach (var record in persisted)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            try
            {
                await ActivatePersistedAsync(record, cancellationToken).ConfigureAwait(true);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                _logger.LogWarning(error, "Failed to restore mounted behavior script '{ScriptId}' on activation.", record.ScriptId);
            }
        }
    }

    protected override async Task OnDeactivate(DeactivationCause cause, CancellationToken cancellationToken)
    {
        var snapshot = _mounted.Values.ToArray();
        foreach (var instance in snapshot)
        {
            await DrainAndUnloadAsync(instance, releaseCursors: false, cancellationToken).ConfigureAwait(true);
        }

        _mounted.Clear();
        if ((State.Mounted?.Length ?? 0) > 0)
        {
            var updated = snapshot.Select(static s => s.ToPersisted()).ToArray();
            try
            {
                await Store(State with { Mounted = updated }).ConfigureAwait(true);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                _logger.LogWarning(error, "Failed to flush behavior host state during deactivation.");
            }
        }
    }

    public Task<BehaviorCapabilities> InspectCapabilities(string scriptId, string csharpSource, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptId);
        ct.ThrowIfCancellationRequested();
        return ResolveCompiler().InspectBehaviorCapabilitiesAsync(scriptId.Trim(), csharpSource ?? string.Empty, ct);
    }

    public async Task<BehaviorMountResult> Mount(
        string scriptId,
        string csharpSource,
        string approvedSha256,
        string? experienceId = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptId);
        var normalizedId = IScriptCursor.Name(scriptId.Trim());
        var source = csharpSource ?? string.Empty;
        var actualSha = BehaviorScriptCompilation.ComputeSha256(source);

        RequireMountAuthority();

        if (string.IsNullOrWhiteSpace(approvedSha256)
            || !string.Equals(approvedSha256.Trim(), actualSha, StringComparison.OrdinalIgnoreCase))
        {
            return new BehaviorMountResult(
                Succeeded: false,
                Manifest: null,
                Errors: [$"Approval digest mismatch for '{normalizedId}': expected '{approvedSha256}', actual '{actualSha}'."]);
        }

        var compilation = await ResolveCompiler().CompileBehaviorScriptAsync(normalizedId, source, ct).ConfigureAwait(true);
        if (!compilation.Succeeded)
        {
            return new BehaviorMountResult(false, null, compilation.Errors);
        }

        await _mountGate.WaitAsync(ct).ConfigureAwait(true);
        try
        {
            string? ownerPrincipalId = Context.Caller?.For?.Principal;
            string? ownerAccountId = Context.Caller?.For?.Account;

            var preservedCursors = new Dictionary<string, PersistedBehaviorCursor>(StringComparer.Ordinal);
            if (_mounted.TryRemove(normalizedId, out var existing))
            {
                ownerPrincipalId ??= existing.OwnerPrincipalId;
                ownerAccountId ??= existing.OwnerAccountId;
                foreach (var cursor in existing.SnapshotCursors())
                {
                    preservedCursors[cursor.StreamKey] = cursor;
                }

                await DrainAndUnloadAsync(existing, releaseCursors: false, ct).ConfigureAwait(true);
            }
            else if ((State.Mounted ?? []).FirstOrDefault(r => string.Equals(r.ScriptId, normalizedId, StringComparison.Ordinal)) is { } prior)
            {
                ownerPrincipalId ??= prior.OwnerPrincipalId;
                ownerAccountId ??= prior.OwnerAccountId;
                foreach (var cursor in prior.Cursors)
                {
                    preservedCursors[cursor.StreamKey] = cursor;
                }
            }

            await EnsureGrantsIfIdentityPresentAsync(
                normalizedId,
                compilation.Capabilities.ScopedContracts,
                ownerPrincipalId,
                ownerAccountId,
                ct).ConfigureAwait(true);

            var initialHead = await ReadJournalHeadAsync(ct).ConfigureAwait(true);
            if (compilation.Capabilities.SubscribedSignals.Length > 0)
            {
                var aliases = compilation.Capabilities.SubscribedSignals;
                var multiKey = StreamKeyOf(aliases, null);
                if (!preservedCursors.ContainsKey(multiKey))
                {
                    preservedCursors[multiKey] = new PersistedBehaviorCursor(multiKey, aliases[0], initialHead, null);
                }

                if (_held is not null)
                {
                    var subscriber = IScriptCursor.Subscriber(Id.Brain.Value, normalizedId, null);
                    await _held.Hold(new HeldStream(subscriber, aliases, null), preservedCursors[multiKey].Position, ct).ConfigureAwait(true);
                }
            }

            var mountedAt = Context.Time.GetUtcNow();
            var instance = await StartMountAsync(
                normalizedId,
                source,
                compilation,
                preservedCursors,
                experienceId,
                mountedAt,
                processedCount: 0,
                ownerPrincipalId,
                ownerAccountId,
                ct).ConfigureAwait(true);

            _mounted[normalizedId] = instance;
            await PersistMountedSnapshotAsync().ConfigureAwait(true);

            var manifest = await BuildManifestAsync(instance, ct).ConfigureAwait(true);
            return new BehaviorMountResult(true, manifest, []);
        }
        finally
        {
            _mountGate.Release();
        }
    }

    public async Task<bool> Unmount(string scriptId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptId);
        var normalizedId = IScriptCursor.Name(scriptId.Trim());
        RequireMountAuthority();

        await _mountGate.WaitAsync(ct).ConfigureAwait(true);
        try
        {
            var removedLive = _mounted.TryRemove(normalizedId, out var existing);
            if (existing is not null)
            {
                await DrainAndUnloadAsync(existing, releaseCursors: true, ct).ConfigureAwait(true);
            }
            else if (_held is not null)
            {
                await _held.Release(IScriptCursor.Subscriber(Id.Brain.Value, normalizedId, null), ct).ConfigureAwait(true);
            }

            var current = State.Mounted ?? [];
            var next = current.Where(r => !string.Equals(r.ScriptId, normalizedId, StringComparison.Ordinal)).ToArray();
            var removedPersisted = next.Length != current.Length;
            if (removedPersisted)
            {
                await Store(State with { Mounted = next }).ConfigureAwait(true);
            }

            await RevokeGrantsIfIdentityPresentAsync(normalizedId, ct).ConfigureAwait(true);

            return removedLive || removedPersisted;
        }
        finally
        {
            _mountGate.Release();
        }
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
            if (seen.Contains(persisted.ScriptId))
            {
                continue;
            }

            var cursors = persisted.Cursors
                .Select(static c => new BehaviorSignalCursor(c.SignalAlias, c.Position, c.Position, c.SourceFilter))
                .ToArray();
            list.Add(new BehaviorScriptManifest(
                persisted.ScriptId,
                persisted.Sha256,
                persisted.ScopedContracts,
                persisted.SubscribedSignals,
                persisted.Status,
                cursors,
                persisted.ExperienceId,
                persisted.MountedAt,
                persisted.LastError,
                persisted.ProcessedCount,
                persisted.CSharpSource));
        }

        return [.. list];
    }

    private async Task ActivatePersistedAsync(PersistedBehaviorScript record, CancellationToken ct)
    {
        if (_mounted.ContainsKey(record.ScriptId))
        {
            return;
        }

        var compilation = await ResolveCompiler().CompileBehaviorScriptAsync(record.ScriptId, record.CSharpSource, ct).ConfigureAwait(true);
        if (!compilation.Succeeded)
        {
            _logger.LogWarning(
                "Persisted behavior script '{ScriptId}' failed validation on restore: {Errors}",
                record.ScriptId,
                string.Join("; ", compilation.Errors));
            return;
        }

        var cursors = record.Cursors.ToDictionary(static c => c.StreamKey, StringComparer.Ordinal);
        if (_held is not null && compilation.Capabilities.SubscribedSignals.Length > 0)
        {
            var aliases = compilation.Capabilities.SubscribedSignals;
            var subscriber = IScriptCursor.Subscriber(Id.Brain.Value, record.ScriptId, null);
            var streamKey = StreamKeyOf(aliases, null);
            var fromPos = cursors.TryGetValue(streamKey, out var multiCursor)
                ? multiCursor.Position
                : aliases
                    .Select(a => cursors.Values.FirstOrDefault(c => string.Equals(c.SignalAlias, a, StringComparison.Ordinal))?.Position ?? 0)
                    .DefaultIfEmpty(0)
                    .Min();
            await _held.Hold(new HeldStream(subscriber, aliases, null), fromPos, ct).ConfigureAwait(true);
        }

        await EnsureGrantsIfIdentityPresentAsync(
            record.ScriptId,
            compilation.Capabilities.ScopedContracts,
            record.OwnerPrincipalId,
            record.OwnerAccountId,
            ct).ConfigureAwait(true);

        var instance = await StartMountAsync(
            record.ScriptId,
            record.CSharpSource,
            compilation,
            cursors,
            record.ExperienceId,
            record.MountedAt ?? Context.Time.GetUtcNow(),
            record.ProcessedCount,
            record.OwnerPrincipalId,
            record.OwnerAccountId,
            ct).ConfigureAwait(true);

        _mounted[record.ScriptId] = instance;
    }

    private async Task<MountedBehaviorInstance> StartMountAsync(
        string scriptId,
        string source,
        BehaviorScriptCompilation compilation,
        Dictionary<string, PersistedBehaviorCursor> cursors,
        string? experienceId,
        DateTimeOffset mountedAt,
        long processedCount,
        string? ownerPrincipalId,
        string? ownerAccountId,
        CancellationToken ct)
    {
        var caller = CaptureScriptCaller(scriptId, ownerPrincipalId, ownerAccountId);
        var edge = ResolveService<EdgeAuthority>();

        var remoteExecutor = sandboxExecutor
            ?? sandboxBridge as IBehaviorSandboxExecutor
            ?? ResolveService<IBehaviorSandboxExecutor>();

        if (remoteExecutor is not null)
        {
            var deploy = await remoteExecutor.DeployBehaviorAsync(
                Id.Brain,
                scriptId,
                compilation.Capabilities.Sha256,
                compilation.AssemblyBytes,
                compilation.Capabilities.ScopedContracts,
                compilation.Capabilities.SubscribedSignals,
                ct).ConfigureAwait(true);

            if (!deploy.Succeeded)
            {
                throw new InvalidOperationException(deploy.Error ?? $"Remote sandbox rejected behavior '{scriptId}'.");
            }

            var remoteInstance = new MountedBehaviorInstance(
                scriptId,
                source,
                compilation.Capabilities,
                cursors,
                experienceId,
                mountedAt,
                processedCount,
                ownerPrincipalId,
                ownerAccountId,
                isRemote: true,
                remoteExecutor);

            remoteInstance.StartLoop(loopCt => RunRemotePumpAsync(remoteInstance, remoteExecutor, loopCt));
            return remoteInstance;
        }

        var runner = simulatedRunner ?? ResolveService<ISimulatedScriptRunner>();
        if (runner is null)
        {
            throw new InvalidOperationException(
                $"Behavior execution is unavailable for '{scriptId}': neither {nameof(IBehaviorSandboxExecutor)} nor {nameof(ISimulatedScriptRunner)} is registered.");
        }

        var instance = new MountedBehaviorInstance(
            scriptId,
            source,
            compilation.Capabilities,
            cursors,
            experienceId,
            mountedAt,
            processedCount,
            ownerPrincipalId,
            ownerAccountId,
            isRemote: false,
            remoteExecutor: null);

        var scopedBrain = new MountedBehaviorBrain(
            this,
            instance,
            edge,
            caller);

        var readyTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        scopedBrain.SetReadySignal(readyTcs);
        instance.Status = BehaviorMountStatus.Running;

        IAsyncDisposable scriptHandle;
        using (scopedBrain.EnterCallerScope())
        {
            scriptHandle = runner.StartScript(
                compilation.AssemblyBytes,
                scopedBrain,
                error =>
                {
                    instance.LastError = error.Message;
                    instance.Status = BehaviorMountStatus.Faulted;
                    readyTcs.TrySetResult();
                    _logger.LogWarning(error, "Mounted behavior script '{ScriptId}' faulted on brain '{Brain}'.", instance.ScriptId, Id.Brain.Value);
                });
        }
        instance.SetScriptHandle(scriptHandle);

        using var readyTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(2), Context.Time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, readyTimeout.Token);
        try
        {
            await readyTcs.Task.WaitAsync(linked.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // Script started synchronously or did not subscribe immediately; proceed without blocking Mount.
        }

        return instance;
    }

    private async Task RunRemotePumpAsync(
        MountedBehaviorInstance instance,
        IBehaviorSandboxExecutor remoteExecutor,
        CancellationToken loopCt)
    {
        instance.Status = BehaviorMountStatus.Running;
        var history = Context.SignalHistory;
        if (history is null && _held is null)
        {
            return;
        }

        var aliases = instance.Capabilities.SubscribedSignals;
        if (aliases.Length == 0)
        {
            return;
        }

        var streamKey = StreamKeyOf(aliases, null);
        var subscriber = IScriptCursor.Subscriber(Id.Brain.Value, instance.ScriptId, null);
        var stream = new HeldStream(subscriber, aliases, null);
        var after = instance.GetCursor(streamKey);

        try
        {
            while (!loopCt.IsCancellationRequested)
            {
                if (_held is not null)
                {
                    var page = await _held.Read(stream, after, ReadPageSize, loopCt).ConfigureAwait(true);
                    foreach (var sig in page.Signals)
                    {
                        var payloadJson = System.Text.Encoding.UTF8.GetString(sig.Json.Span);
                        var delivered = await DispatchRemoteSignalWithRetryAsync(
                            instance,
                            remoteExecutor,
                            sig.Alias,
                            payloadJson,
                            loopCt).ConfigureAwait(true);

                        if (delivered)
                        {
                            await AckStreamAsync(instance, streamKey, aliases, sig.Alias, null, sig.Position, loopCt).ConfigureAwait(true);
                        }
                    }

                    after = page.Read;
                    if (!page.More)
                    {
                        await _held.Arrival(stream, after, ArrivalWait, loopCt).ConfigureAwait(true);
                    }
                }
                else if (history is not null)
                {
                    await foreach (var entry in history.Watch(after, loopCt).ConfigureAwait(true))
                    {
                        var alias = SignalAliasOf(entry.Signal);
                        if (!aliases.Contains(alias, StringComparer.OrdinalIgnoreCase))
                        {
                            after = Math.Max(after, entry.Sequence);
                            continue;
                        }

                        var payloadJson = System.Text.Encoding.UTF8.GetString(
                            RuntimeProtocol.SerializeToUtf8Bytes(entry.Signal, entry.Signal.GetType()));
                        var delivered = await DispatchRemoteSignalWithRetryAsync(
                            instance,
                            remoteExecutor,
                            alias,
                            payloadJson,
                            loopCt).ConfigureAwait(true);

                        if (delivered)
                        {
                            await AckStreamAsync(instance, streamKey, aliases, alias, null, entry.Sequence, loopCt).ConfigureAwait(true);
                        }

                        after = Math.Max(after, entry.Sequence);
                    }
                }
            }
        }
        catch (OperationCanceledException) when (loopCt.IsCancellationRequested)
        {
        }
        catch (Exception error)
        {
            instance.LastError = error.Message;
            instance.Status = BehaviorMountStatus.Faulted;
            _logger.LogWarning(error, "Remote behavior pump '{ScriptId}' faulted on brain '{Brain}'.", instance.ScriptId, Id.Brain.Value);
        }
    }

    private async Task<bool> DispatchRemoteSignalWithRetryAsync(
        MountedBehaviorInstance instance,
        IBehaviorSandboxExecutor remoteExecutor,
        string signalAlias,
        string payloadJson,
        CancellationToken loopCt)
    {
        const int maxAttempts = 3;
        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                var dispatch = await remoteExecutor.DispatchBehaviorSignalAsync(
                    Id.Brain.Value,
                    instance.ScriptId,
                    signalAlias,
                    payloadJson,
                    loopCt).ConfigureAwait(true);

                if (string.IsNullOrWhiteSpace(dispatch.Error))
                {
                    return true;
                }

                if (!IsTransientTransportError(dispatch.Error))
                {
                    throw new InvalidOperationException(dispatch.Error);
                }

                instance.LastError = dispatch.Error;
                if (attempt < maxAttempts)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(250 * attempt), Context.Time, loopCt).ConfigureAwait(true);
                    continue;
                }

                _logger.LogWarning(
                    "Remote behavior pump '{ScriptId}' skipped signal '{SignalAlias}' on brain '{Brain}' after {Attempts} transient transport/SSL failures: {Error}",
                    instance.ScriptId,
                    signalAlias,
                    Id.Brain.Value,
                    maxAttempts,
                    dispatch.Error);
                return false;
            }
            catch (OperationCanceledException) when (loopCt.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception error) when (IsTransientTransportError(error.Message) || error is System.Net.Http.HttpRequestException or System.Security.Authentication.AuthenticationException)
            {
                instance.LastError = error.Message;
                if (attempt < maxAttempts)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(250 * attempt), Context.Time, loopCt).ConfigureAwait(true);
                    continue;
                }

                _logger.LogWarning(
                    error,
                    "Remote behavior pump '{ScriptId}' skipped signal '{SignalAlias}' on brain '{Brain}' after {Attempts} transient transport/SSL exceptions.",
                    instance.ScriptId,
                    signalAlias,
                    Id.Brain.Value,
                    maxAttempts);
                return false;
            }
        }

        return false;
    }

    internal static bool IsTransientTransportError(string? error)
    {
        if (string.IsNullOrWhiteSpace(error))
        {
            return false;
        }

        return error.Contains("SSL connection could not be established", StringComparison.OrdinalIgnoreCase)
            || error.Contains("AuthenticationException", StringComparison.OrdinalIgnoreCase)
            || error.Contains("remote certificate", StringComparison.OrdinalIgnoreCase)
            || error.Contains("HttpRequestException", StringComparison.OrdinalIgnoreCase)
            || error.Contains("Connection refused", StringComparison.OrdinalIgnoreCase)
            || error.Contains("actively refused", StringComparison.OrdinalIgnoreCase);
    }

    private async Task DrainAndUnloadAsync(MountedBehaviorInstance instance, bool releaseCursors, CancellationToken ct)
    {
        instance.Status = BehaviorMountStatus.Draining;
        await instance.CancelAndDrainAsync(DrainTimeout, _logger).ConfigureAwait(true);

        if (instance.IsRemote && instance.RemoteExecutor is not null)
        {
            try
            {
                await instance.RemoteExecutor.UnloadBehaviorAsync(Id.Brain.Value, instance.ScriptId, ct).ConfigureAwait(true);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                _logger.LogWarning(error, "Remote sandbox unload failed for '{ScriptId}'.", instance.ScriptId);
            }
        }

        if (releaseCursors && _held is not null)
        {
            await _held.Release(IScriptCursor.Subscriber(Id.Brain.Value, instance.ScriptId, null), ct).ConfigureAwait(true);
        }
    }

    private async Task PersistMountedSnapshotAsync()
    {
        var records = _mounted.Values
            .OrderBy(static i => i.ScriptId, StringComparer.Ordinal)
            .Select(static i => i.ToPersisted())
            .ToArray();
        await Store(State with { Mounted = records }).ConfigureAwait(true);
    }

    private async Task AckStreamAsync(
        MountedBehaviorInstance instance,
        string streamKey,
        string[] streamAliases,
        string signalAlias,
        string? sourceFilter,
        long sequence,
        CancellationToken ct)
    {
        instance.UpdateCursor(streamKey, signalAlias, sequence, sourceFilter);

        if (_held is not null)
        {
            var source = IScriptCursor.Publisher(sourceFilter);
            var stream = new HeldStream(
                IScriptCursor.Subscriber(Id.Brain.Value, instance.ScriptId, source),
                streamAliases.Length > 0 ? streamAliases : [signalAlias],
                source);
            await _held.Advance(stream, sequence, ct).ConfigureAwait(true);
        }
    }

    private async Task<BehaviorScriptManifest> BuildManifestAsync(MountedBehaviorInstance instance, CancellationToken ct)
    {
        long head = await ReadJournalHeadAsync(ct).ConfigureAwait(true);
        var heldByAlias = new Dictionary<string, HeldSynapseSummary>(StringComparer.OrdinalIgnoreCase);

        if (_held is not null)
        {
            var summaries = await _held.List(Id.Brain, ct).ConfigureAwait(true);
            foreach (var summary in summaries)
            {
                if (string.Equals(IScriptCursor.ScriptOf(summary.Subscriber), instance.ScriptId, StringComparison.Ordinal))
                {
                    head = Math.Max(head, summary.StreamHead);
                    foreach (var alias in summary.Aliases)
                    {
                        heldByAlias[alias] = summary;
                    }
                }
            }
        }

        var cursors = instance.SnapshotCursors()
            .Select(c =>
            {
                var pos = heldByAlias.TryGetValue(c.SignalAlias, out var h)
                    ? Math.Max(c.Position, h.Cursor)
                    : c.Position;
                return new BehaviorSignalCursor(c.SignalAlias, pos, Math.Max(head, pos), c.SourceFilter);
            })
            .ToArray();

        return new BehaviorScriptManifest(
            instance.ScriptId,
            instance.Capabilities.Sha256,
            instance.Capabilities.ScopedContracts,
            instance.Capabilities.SubscribedSignals,
            instance.Status,
            cursors,
            instance.ExperienceId,
            instance.MountedAt,
            instance.LastError,
            instance.ProcessedCount,
            instance.Source);
    }

    private async Task<long> ReadJournalHeadAsync(CancellationToken ct)
    {
        if (Context.SignalHistory is { } history)
        {
            var page = await history.Read(long.MaxValue, 1, ct).ConfigureAwait(true);
            return page.Last;
        }

        return 0;
    }

    private void RequireMountAuthority()
    {
        if (Context.Caller is { } caller && caller.Actor is not (Actor.Person or Actor.Kernel))
        {
            throw new UnauthorizedAccessException(
                $"Mounting or unmounting behavior scripts requires a Person or Kernel caller (received {caller.Actor.GetType().Name}).");
        }
    }

    private Caller? CaptureScriptCaller(string scriptId, string? ownerPrincipalId, string? ownerAccountId)
    {
        var edge = ResolveService<EdgeAuthority>();
        if (edge is null)
        {
            return null;
        }

        var appId = $"script.{scriptId}";
        var person = Context.Caller?.For
            ?? (!string.IsNullOrWhiteSpace(ownerPrincipalId) && !string.IsNullOrWhiteSpace(ownerAccountId)
                ? new Actor.Person(ownerPrincipalId, ownerAccountId)
                : new Actor.Person(AppPrincipal.Id(appId), Id.Brain.Value));
        return edge.App(appId, person, Id.Brain);
    }

    private async Task EnsureGrantsIfIdentityPresentAsync(
        string scriptId,
        string[] scopedContracts,
        string? ownerPrincipalId,
        string? ownerAccountId,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var identityClient = ResolveService<IIdentityClient>();
        if (identityClient is null)
        {
            return;
        }

        var appId = $"script.{scriptId}";
        var grantee = $"app:{appId}";
        var brainId = Id.Brain.Value;
        var contractAssemblies = ResolveService<DigitalBrain.Runtime.Http.Surface.IContractAssemblySource>()?.ContractAssemblies();
        var effectiveContracts = ExpandCompanionContracts(scopedContracts, contractAssemblies);

        var caller = Context.Caller;
        IDisposable? elevatedOwnerScope = null;
        try
        {
            if (caller?.Actor is not Actor.Person)
            {
                var edge = ResolveService<EdgeAuthority>();
                if (edge is null)
                {
                    return;
                }
                var stamp = await BrainOwners.ResolveOrFallbackStampAsync(identityClient, Id.Brain, ct).ConfigureAwait(true);
                var account = !string.IsNullOrWhiteSpace(ownerAccountId) ? ownerAccountId! : stamp.AccountId;
                var principal = !string.IsNullOrWhiteSpace(ownerPrincipalId) ? ownerPrincipalId! : stamp.PrincipalId;
                elevatedOwnerScope = edge.Enter(edge.Person(principal, account, Id.Brain));
            }

            var existingGrants = await identityClient.ListGrants(brainId).ConfigureAwait(true);
            var alreadyGrantedTargets = new HashSet<string>(
                existingGrants
                    .Where(g => !g.Revoked
                        && string.Equals(g.Grantee, grantee, StringComparison.Ordinal)
                        && string.Equals(g.Scope, Idn.GrantRelations.Run, StringComparison.Ordinal))
                    .Select(static g => g.Target),
                StringComparer.Ordinal);

            foreach (var contract in effectiveContracts)
            {
                var target = $"{contract}/{brainId}/*";
                if (alreadyGrantedTargets.Add(target))
                {
                    var tuple = Idn.Grant.Tuple($"brain:{brainId}", grantee, target, Idn.GrantRelations.Run);
                    await identityClient.GrantAsOwner(brainId, tuple).ConfigureAwait(true);
                }
            }

            var cursorTarget = $"{IScriptCursor.SubscriberType}/{brainId}/*";
            if (alreadyGrantedTargets.Add(cursorTarget))
            {
                var cursorTuple = Idn.Grant.Tuple($"brain:{brainId}", grantee, cursorTarget, Idn.GrantRelations.Run);
                await identityClient.GrantAsOwner(brainId, cursorTuple).ConfigureAwait(true);
            }
        }
        catch (UnauthorizedAccessException ex)
        {
            _logger.LogDebug(ex, "Skipping grant provisioning for behavior '{ScriptId}' in brain '{Brain}'.", scriptId, brainId);
        }
        finally
        {
            elevatedOwnerScope?.Dispose();
        }
    }

    private async Task RevokeGrantsIfIdentityPresentAsync(string scriptId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var identityClient = ResolveService<IIdentityClient>();
        if (identityClient is null)
        {
            return;
        }

        var appId = $"script.{scriptId}";
        var grantee = $"app:{appId}";
        var brainId = Id.Brain.Value;
        var caller = Context.Caller;
        IDisposable? elevatedOwnerScope = null;
        try
        {
            if (caller?.Actor is not Actor.Person)
            {
                var edge = ResolveService<EdgeAuthority>();
                if (edge is null)
                {
                    return;
                }

                var stamp = await BrainOwners.ResolveOrFallbackStampAsync(identityClient, Id.Brain, ct).ConfigureAwait(true);
                elevatedOwnerScope = edge.Enter(edge.Person(stamp.PrincipalId, stamp.AccountId, Id.Brain));
            }

            var active = await identityClient.ListGrants(brainId).ConfigureAwait(true);
            var matching = active
                .Where(g => string.Equals(g.Grantee, grantee, StringComparison.Ordinal)
                    || string.Equals(g.AppId, appId, StringComparison.Ordinal))
                .ToArray();

            foreach (var grant in matching)
            {
                await identityClient.RevokeAsOwner(brainId, grant.Id).ConfigureAwait(true);
            }
        }
        catch (UnauthorizedAccessException ex)
        {
            _logger.LogDebug(ex, "Skipping grant revocation for behavior '{ScriptId}' in brain '{Brain}'.", scriptId, brainId);
        }
        finally
        {
            elevatedOwnerScope?.Dispose();
        }
    }

    private TService? ResolveService<TService>() where TService : class
        => services?.GetService(typeof(TService)) as TService;

    private static string[] ExpandCompanionContracts(
        IReadOnlyList<string> scopedContracts,
        IEnumerable<System.Reflection.Assembly>? assemblies = null)
    {
        var expanded = new HashSet<string>(scopedContracts, StringComparer.Ordinal);
        foreach (var discovered in NeuronContractDiscovery.Discover(assemblies: assemblies, filterAliases: [.. scopedContracts]))
        {
            if (!string.IsNullOrWhiteSpace(discovered.DefaultNeuronType))
            {
                expanded.Add(discovered.DefaultNeuronType);
            }
            if (!string.IsNullOrWhiteSpace(discovered.Alias))
            {
                expanded.Add(discovered.Alias);
            }
            foreach (var alias in discovered.AllAliases)
            {
                if (!string.IsNullOrWhiteSpace(alias))
                {
                    expanded.Add(alias);
                }
            }
        }

        if (expanded.Contains("github.issue")
            || expanded.Contains("github.pull-request")
            || expanded.Contains("github.repository"))
        {
            expanded.Add("github.repository-index");
            expanded.Add("github");
            expanded.Add("policies");
        }

        if (expanded.Contains("linear.issue")
            || expanded.Contains("linear.team")
            || expanded.Contains("linear.project"))
        {
            expanded.Add("linear.issue");
            expanded.Add("linear.team");
            expanded.Add("linear.project");
            expanded.Add("connections.catalog");
        }

        if (expanded.Contains("devbox.roslyn") || expanded.Contains("devbox.aspire"))
        {
            expanded.Add("devbox");
        }

        if (expanded.Contains("conversation"))
        {
            expanded.Add("threads");
        }

        if (expanded.Contains("ai.memory"))
        {
            expanded.Add("knowledge.store");
        }

        return [.. expanded];
    }

    private static string StreamKeyOf(IReadOnlyCollection<string> aliases, string? from)
        => $"{from ?? "*"}|{string.Join(',', aliases.Order(StringComparer.Ordinal))}";

    private static string SignalAliasOf(Type signal)
        => signal.GetCustomAttribute<SignalAttribute>(inherit: false)?.Alias ?? signal.Name;

    private static string SignalAliasOf(Signal signal)
        => SignalAliasOf(signal.GetType());

    private sealed class MountedBehaviorInstance
    {
        private readonly Lock _cursorLock = new();
        private readonly Dictionary<string, PersistedBehaviorCursor> _cursors;
        private readonly CancellationTokenSource _cts = new();
        private IAsyncDisposable? _scriptHandle;
        private Task? _loopTask;
        private long _processedCount;
        private int _status;
        private string? _lastError;

        public MountedBehaviorInstance(
            string scriptId,
            string source,
            BehaviorCapabilities capabilities,
            Dictionary<string, PersistedBehaviorCursor> cursors,
            string? experienceId,
            DateTimeOffset mountedAt,
            long processedCount,
            string? ownerPrincipalId,
            string? ownerAccountId,
            bool isRemote,
            IBehaviorSandboxExecutor? remoteExecutor)
        {
            ScriptId = scriptId;
            Source = source;
            Capabilities = capabilities;
            _cursors = new Dictionary<string, PersistedBehaviorCursor>(cursors, StringComparer.Ordinal);
            ExperienceId = experienceId;
            MountedAt = mountedAt;
            _processedCount = processedCount;
            OwnerPrincipalId = ownerPrincipalId;
            OwnerAccountId = ownerAccountId;
            IsRemote = isRemote;
            RemoteExecutor = remoteExecutor;
            _status = (int)BehaviorMountStatus.Mounted;
        }

        public string ScriptId { get; }
        public string Source { get; }
        public BehaviorCapabilities Capabilities { get; }
        public string? ExperienceId { get; }
        public DateTimeOffset MountedAt { get; }
        public string? OwnerPrincipalId { get; }
        public string? OwnerAccountId { get; }
        public bool IsRemote { get; }
        public IBehaviorSandboxExecutor? RemoteExecutor { get; }

        public BehaviorMountStatus Status
        {
            get => (BehaviorMountStatus)Volatile.Read(ref _status);
            set => Volatile.Write(ref _status, (int)value);
        }

        public string? LastError
        {
            get => Volatile.Read(ref _lastError);
            set => Volatile.Write(ref _lastError, value);
        }

        public long ProcessedCount => Interlocked.Read(ref _processedCount);

        public void SetScriptHandle(IAsyncDisposable handle) => _scriptHandle = handle;

        public void StartLoop(Func<CancellationToken, Task> runner)
            => _loopTask = Task.Run(() => runner(_cts.Token));

        public long GetCursor(string streamKey)
        {
            lock (_cursorLock)
            {
                return _cursors.TryGetValue(streamKey, out var cursor) ? cursor.Position : 0;
            }
        }

        public void UpdateCursor(string streamKey, string alias, long position, string? sourceFilter)
        {
            Interlocked.Increment(ref _processedCount);
            lock (_cursorLock)
            {
                if (_cursors.TryGetValue(streamKey, out var existing) && existing.Position >= position)
                {
                    return;
                }

                _cursors[streamKey] = new PersistedBehaviorCursor(streamKey, alias, position, sourceFilter);
            }
        }

        public PersistedBehaviorCursor[] SnapshotCursors()
        {
            lock (_cursorLock)
            {
                return [.. _cursors.Values.OrderBy(static c => c.StreamKey, StringComparer.Ordinal)];
            }
        }

        public PersistedBehaviorScript ToPersisted() => new(
            ScriptId,
            Capabilities.Sha256,
            Source,
            Capabilities.ScopedContracts,
            Capabilities.SubscribedSignals,
            Status,
            SnapshotCursors(),
            ExperienceId,
            MountedAt,
            LastError,
            ProcessedCount,
            OwnerPrincipalId,
            OwnerAccountId);

        public async Task CancelAndDrainAsync(TimeSpan timeout, ILogger log)
        {
            if (_scriptHandle is { } handle)
            {
                _scriptHandle = null;
                try
                {
                    await handle.DisposeAsync().ConfigureAwait(true);
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    log.LogWarning(error, "Simulated script handle disposal failed for '{ScriptId}'.", ScriptId);
                }
            }

            try
            {
                await _cts.CancelAsync().ConfigureAwait(true);
            }
            catch (ObjectDisposedException error)
            {
                log.LogDebug(error, "Behavior cancellation source already disposed for '{ScriptId}'.", ScriptId);
            }

            if (_loopTask is { } task)
            {
                try
                {
                    await task.WaitAsync(timeout).ConfigureAwait(true);
                }
                catch (OperationCanceledException)
                {
                }
                catch (TimeoutException error)
                {
                    log.LogWarning(error, "Behavior loop '{ScriptId}' did not finish draining within {Timeout}s.", ScriptId, timeout.TotalSeconds);
                }
                catch (Exception error)
                {
                    log.LogWarning(error, "Behavior loop '{ScriptId}' ended with an error during drain.", ScriptId);
                }
            }

            _cts.Dispose();
        }
    }

    private sealed class MountedBehaviorBrain(
        BehaviorHostNeuron host,
        MountedBehaviorInstance instance,
        EdgeAuthority? edge,
        Caller? caller) : DigitalBrain.IBrain
    {
        private readonly HashSet<string> _allowedScopes = new(instance.Capabilities.ScopedContracts, StringComparer.OrdinalIgnoreCase);
        private TaskCompletionSource? _readyTcs;

        public BrainId Id => host.Id.Brain;

        public void SetReadySignal(TaskCompletionSource readyTcs) => _readyTcs = readyTcs;

        public IDisposable? EnterCallerScope()
            => edge is not null && caller is not null ? edge.Enter(caller) : null;

        public T Get<T>() where T : class
        {
            EnsureScopedContract(typeof(T));
            using var scope = EnterCallerScope();
            return host.Brain.Get<T>();
        }

        public T Get<T>(string key) where T : class
        {
            EnsureScopedContract(typeof(T));
            using var scope = EnterCallerScope();
            return host.Brain.Get<T>(key);
        }

        public T Get<T>(NeuronId id) where T : class
        {
            EnsureScopedContract(typeof(T));
            using var scope = EnterCallerScope();
            return host.Brain.Get<T>(id);
        }

        public ValueTask Publish<TSignal>(TSignal signal, CancellationToken ct = default) where TSignal : Signal
        {
            using var scope = EnterCallerScope();
            return host.Brain.Publish(signal, ct);
        }

        public IAsyncEnumerable<BrainEvent<TSignal>> On<TSignal>(string? from = null, CancellationToken ct = default)
            where TSignal : Signal
            => StreamTypedAsync<TSignal>(from, ct);

        public async IAsyncEnumerable<BrainEvent<Signal>> On(
            Type[] signalTypes,
            string? from = null,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(signalTypes);
            var aliases = signalTypes.Select(SignalAliasOf).ToArray();
            var byAlias = signalTypes.ToDictionary(SignalAliasOf, StringComparer.Ordinal);
            var streamKey = StreamKeyOf(aliases, from);
            var source = IScriptCursor.Publisher(from);
            var subscriber = IScriptCursor.Subscriber(Id.Value, instance.ScriptId, source);
            var stream = new HeldStream(subscriber, aliases, source);
            var cursor = instance.GetCursor(streamKey);

            if (host._held is { } held)
            {
                using (EnterCallerScope())
                {
                    await held.Hold(stream, cursor, ct).ConfigureAwait(true);
                }

                _readyTcs?.TrySetResult();
                long readPos = cursor;
                while (!ct.IsCancellationRequested)
                {
                    HeldPage page;
                    using (EnterCallerScope())
                    {
                        page = await held.Read(stream, readPos, ReadPageSize, ct).ConfigureAwait(true);
                    }

                    foreach (var sig in page.Signals)
                    {
                        if (!byAlias.TryGetValue(sig.Alias, out var signalType))
                        {
                            continue;
                        }

                        var decoded = (Signal?)RuntimeProtocol.Deserialize(sig.Json.Span, signalType);
                        if (decoded is null)
                        {
                            continue;
                        }

                        yield return new BrainEvent<Signal>(
                            sig.Position,
                            sig.Publisher,
                            string.Empty,
                            host.Context.Time.GetUtcNow(),
                            decoded);

                        await host.AckStreamAsync(instance, streamKey, aliases, sig.Alias, from, sig.Position, ct).ConfigureAwait(true);
                    }

                    readPos = page.Read;
                    if (!page.More)
                    {
                        await held.Arrival(stream, readPos, ArrivalWait, ct).ConfigureAwait(true);
                    }
                }

                yield break;
            }

            var history = host.Context.SignalHistory
                ?? throw new NotSupportedException("Behavior host context provides no signal history.");
            _readyTcs?.TrySetResult();

            await foreach (var entry in history.Watch(cursor, ct).ConfigureAwait(true))
            {
                if (!MatchesPublisher(entry.Publisher, from))
                {
                    continue;
                }

                var alias = SignalAliasOf(entry.Signal);
                if (!byAlias.ContainsKey(alias))
                {
                    continue;
                }

                yield return new BrainEvent<Signal>(
                    entry.Sequence,
                    entry.Publisher,
                    entry.TraceId ?? string.Empty,
                    entry.At,
                    entry.Signal);

                await host.AckStreamAsync(instance, streamKey, aliases, alias, from, entry.Sequence, ct).ConfigureAwait(true);
            }
        }

        private async IAsyncEnumerable<BrainEvent<TSignal>> StreamTypedAsync<TSignal>(
            string? from,
            [EnumeratorCancellation] CancellationToken ct)
            where TSignal : Signal
        {
            await foreach (var ev in On([typeof(TSignal)], from, ct).ConfigureAwait(true))
            {
                if (ev.Signal is TSignal typed)
                {
                    yield return new BrainEvent<TSignal>(ev.Sequence, ev.Publisher, ev.TraceId, ev.Timestamp, typed);
                }
            }
        }

        private void EnsureScopedContract(Type contractType)
        {
            if (NeuronContractDiscovery.IsAuthorityOrInternal(contractType))
            {
                throw new UnauthorizedAccessException(
                    $"Behavior script '{instance.ScriptId}' cannot access authority contract '{contractType.FullName}'.");
            }

            if (!NeuronContractDiscovery.IsContractAllowed(contractType.FullName ?? contractType.Name, contractType, _allowedScopes))
            {
                var granted = _allowedScopes.Count == 0 ? "<none>" : string.Join(", ", _allowedScopes.Order(StringComparer.Ordinal));
                throw new UnauthorizedAccessException(
                    $"Contract '{contractType.FullName}' is outside behavior script '{instance.ScriptId}' ScopedContracts [{granted}].");
            }
        }

        private static bool MatchesPublisher(NeuronId publisher, string? from)
            => BrainSourceFilter.Matches(publisher, from);
    }
}
