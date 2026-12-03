using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Channels;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using DigitalBrain.Kernel;
using DigitalBrain.Log;
using DigitalBrain.Neurons;
using IntoChat.OS.Host.Logging;
using IntoChat.OS.Host.Surface;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using Microsoft.Extensions.Logging;
using Orleans.Concurrency;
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
    [property: Id(10)] long ProcessedCount = 0);

[GenerateSerializer, Alias("scripts.behavior-host-state")]
internal sealed record BehaviorHostState(
    [property: Id(0)] PersistedBehaviorScript[]? Mounted = null)
{
    public BehaviorHostState() : this([]) { }
}

/// <summary>
/// Plane A behavior host neuron backing <see cref="IBehaviorHost"/>: inspects, compiles, validates,
/// hot-mounts, drains/unmounts, and runs reactive C# behavior scripts over <see cref="IBrain"/>
/// and durable <see cref="IHeldSynapses"/> cursors.
/// </summary>
[Neuron("behavior.host")]
[OwnerSurface]
internal sealed class BehaviorHostNeuron(
    IServiceProvider? services = null,
    AppPackageCompiler? compiler = null,
    IHeldSynapses? held = null,
    ISandboxRuntimeBridge? sandboxBridge = null,
    ICodeOrchestrationAstSanitizer? sanitizer = null)
    : Neuron<BehaviorHostState>, IBehaviorHost
{
    private static readonly TimeSpan DrainTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ArrivalWait = TimeSpan.FromSeconds(5);
    private const int ReadPageSize = 128;

    private readonly AppPackageCompiler _compiler = compiler ?? AppPackageCompiler.Shared;
    private readonly IHeldSynapses? _held = held;
    private readonly ConcurrentDictionary<string, MountedBehaviorInstance> _mounted = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _mountGate = new(1, 1);

    static BehaviorHostNeuron()
    {
        RuntimeProtocol.Register(BehaviorHostJsonContext.Default);
    }

    private ILogger Log => OsConsoleLog.For<BehaviorHostNeuron>();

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
                Log.LogWarning(error, "Failed to restore mounted behavior script '{ScriptId}' on activation.", record.ScriptId);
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
                Log.LogWarning(error, "Failed to flush behavior host state during deactivation.");
            }
        }
    }

    public Task<BehaviorCapabilities> InspectCapabilities(string scriptId, string csharpSource, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptId);
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(_compiler.InspectBehaviorCapabilities(scriptId.Trim(), csharpSource ?? string.Empty, sanitizer));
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
        var actualSha = AppPackageCompiler.ComputeSha256(source);

        RequireMountAuthority();

        if (string.IsNullOrWhiteSpace(approvedSha256)
            || !string.Equals(approvedSha256.Trim(), actualSha, StringComparison.OrdinalIgnoreCase))
        {
            return new BehaviorMountResult(
                Succeeded: false,
                Manifest: null,
                Errors: [$"Approval digest mismatch for '{normalizedId}': expected '{approvedSha256}', actual '{actualSha}'."]);
        }

        var compilation = _compiler.CompileBehaviorScript(normalizedId, source, sanitizer);
        if (!compilation.Succeeded)
        {
            return new BehaviorMountResult(false, null, compilation.Errors);
        }

        await _mountGate.WaitAsync(ct).ConfigureAwait(true);
        try
        {
            var preservedCursors = new Dictionary<string, PersistedBehaviorCursor>(StringComparer.Ordinal);
            if (_mounted.TryRemove(normalizedId, out var existing))
            {
                foreach (var cursor in existing.SnapshotCursors())
                {
                    preservedCursors[cursor.StreamKey] = cursor;
                }

                await DrainAndUnloadAsync(existing, releaseCursors: false, ct).ConfigureAwait(true);
            }
            else if ((State.Mounted ?? []).FirstOrDefault(r => string.Equals(r.ScriptId, normalizedId, StringComparison.Ordinal)) is { } prior)
            {
                foreach (var cursor in prior.Cursors)
                {
                    preservedCursors[cursor.StreamKey] = cursor;
                }
            }

            await EnsureGrantsIfIdentityPresentAsync(normalizedId, compilation.Capabilities.ScopedContracts, ct).ConfigureAwait(true);

            var initialHead = await ReadJournalHeadAsync(ct).ConfigureAwait(true);
            foreach (var signalAlias in compilation.Capabilities.SubscribedSignals)
            {
                var key = StreamKeyOf([signalAlias], null);
                if (!preservedCursors.ContainsKey(key))
                {
                    preservedCursors[key] = new PersistedBehaviorCursor(key, signalAlias, initialHead, null);
                }

                if (_held is not null)
                {
                    var subscriber = IScriptCursor.Subscriber(Id.Brain.Value, normalizedId, null);
                    await _held.Hold(new HeldStream(subscriber, [signalAlias], null), preservedCursors[key].Position, ct).ConfigureAwait(true);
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
                persisted.ProcessedCount));
        }

        return [.. list];
    }

    private async Task ActivatePersistedAsync(PersistedBehaviorScript record, CancellationToken ct)
    {
        if (_mounted.ContainsKey(record.ScriptId))
        {
            return;
        }

        var compilation = _compiler.CompileBehaviorScript(record.ScriptId, record.CSharpSource, sanitizer);
        if (!compilation.Succeeded)
        {
            Log.LogWarning(
                "Persisted behavior script '{ScriptId}' failed validation on restore: {Errors}",
                record.ScriptId,
                string.Join("; ", compilation.Errors));
            return;
        }

        var cursors = record.Cursors.ToDictionary(static c => c.StreamKey, StringComparer.Ordinal);
        if (_held is not null)
        {
            foreach (var alias in compilation.Capabilities.SubscribedSignals)
            {
                var subscriber = IScriptCursor.Subscriber(Id.Brain.Value, record.ScriptId, null);
                var fromPos = cursors.Values.FirstOrDefault(c => string.Equals(c.SignalAlias, alias, StringComparison.Ordinal))?.Position ?? 0;
                await _held.Hold(new HeldStream(subscriber, [alias], null), fromPos, ct).ConfigureAwait(true);
            }
        }

        var instance = await StartMountAsync(
            record.ScriptId,
            record.CSharpSource,
            compilation,
            cursors,
            record.ExperienceId,
            record.MountedAt ?? Context.Time.GetUtcNow(),
            record.ProcessedCount,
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
        CancellationToken ct)
    {
        var caller = CaptureScriptCaller(scriptId);
        var edge = services?.GetService(typeof(EdgeAuthority)) as EdgeAuthority;

        if (sandboxBridge is IBehaviorSandboxExecutor { IsRemoteConfigured: true } remoteExecutor)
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
                loadHandle: null,
                isRemote: true,
                remoteExecutor);

            remoteInstance.StartLoop(loopCt => RunRemotePumpAsync(remoteInstance, remoteExecutor, loopCt));
            return remoteInstance;
        }

        var loadHandle = CollectibleScriptHandle.Load(
            $"behavior:{Id.Brain.Value}:{scriptId}@{compilation.Capabilities.Sha256[..8]}",
            compilation.AssemblyBytes,
            compilation.SymbolsBytes);

        var instance = new MountedBehaviorInstance(
            scriptId,
            source,
            compilation.Capabilities,
            cursors,
            experienceId,
            mountedAt,
            processedCount,
            loadHandle,
            isRemote: false,
            remoteExecutor: null);

        var scopedBrain = new MountedBehaviorBrain(
            this,
            instance,
            edge,
            caller);

        var readyTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        instance.StartLoop(loopCt => RunInProcessBehaviorAsync(instance, loadHandle.EntryPoint, scopedBrain, readyTcs, loopCt));

        using var readyTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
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

    private async Task RunInProcessBehaviorAsync(
        MountedBehaviorInstance instance,
        IBehaviorScript entryPoint,
        MountedBehaviorBrain scopedBrain,
        TaskCompletionSource readyTcs,
        CancellationToken loopCt)
    {
        instance.Status = BehaviorMountStatus.Running;
        try
        {
            scopedBrain.SetReadySignal(readyTcs);
            using var scope = scopedBrain.EnterCallerScope();
            await entryPoint.RunAsync(scopedBrain, loopCt).ConfigureAwait(true);
            readyTcs.TrySetResult();
            await scopedBrain.AckTrailingIfCompletedAsync(loopCt).ConfigureAwait(true);
            if (!loopCt.IsCancellationRequested && instance.Status != BehaviorMountStatus.Draining)
            {
                instance.Status = BehaviorMountStatus.Mounted;
            }
        }
        catch (OperationCanceledException) when (loopCt.IsCancellationRequested)
        {
            readyTcs.TrySetResult();
        }
        catch (Exception error)
        {
            readyTcs.TrySetResult();
            instance.LastError = error.Message;
            instance.Status = BehaviorMountStatus.Faulted;
            Log.LogWarning(error, "Mounted behavior script '{ScriptId}' faulted on brain '{Brain}'.", instance.ScriptId, Id.Brain.Value);
        }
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
                        var dispatch = await remoteExecutor.DispatchBehaviorSignalAsync(
                            Id.Brain.Value,
                            instance.ScriptId,
                            sig.Alias,
                            payloadJson,
                            loopCt).ConfigureAwait(true);
                        if (!string.IsNullOrWhiteSpace(dispatch.Error))
                        {
                            throw new InvalidOperationException(dispatch.Error);
                        }

                        await AckStreamAsync(instance, streamKey, aliases, sig.Alias, null, sig.Position, loopCt).ConfigureAwait(true);
                    }

                    after = page.Read;
                    if (!page.More)
                    {
                        await _held.Arrival(stream, after, ArrivalWait, loopCt).ConfigureAwait(true);
                    }
                }
                else if (history is not null)
                {
                    var page = await history.Read(after, ReadPageSize, loopCt).ConfigureAwait(true);
                    foreach (var entry in page.Signals)
                    {
                        var alias = SignalAliasOf(entry.Signal);
                        if (!aliases.Contains(alias, StringComparer.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        var payloadJson = System.Text.Encoding.UTF8.GetString(
                            RuntimeProtocol.SerializeToUtf8Bytes(entry.Signal, entry.Signal.GetType()));
                        var dispatch = await remoteExecutor.DispatchBehaviorSignalAsync(
                            Id.Brain.Value,
                            instance.ScriptId,
                            alias,
                            payloadJson,
                            loopCt).ConfigureAwait(true);
                        if (!string.IsNullOrWhiteSpace(dispatch.Error))
                        {
                            throw new InvalidOperationException(dispatch.Error);
                        }

                        await AckStreamAsync(instance, streamKey, aliases, alias, null, entry.Sequence, loopCt).ConfigureAwait(true);
                    }

                    after = page.Signals.Count == 0 ? Math.Max(after, page.Last) : page.Signals[^1].Sequence;
                    if (page.Signals.Count < ReadPageSize)
                    {
                        await Task.Delay(TimeSpan.FromMilliseconds(15), loopCt).ConfigureAwait(true);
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
            Log.LogWarning(error, "Remote behavior pump '{ScriptId}' faulted on brain '{Brain}'.", instance.ScriptId, Id.Brain.Value);
        }
    }

    private async Task DrainAndUnloadAsync(MountedBehaviorInstance instance, bool releaseCursors, CancellationToken ct)
    {
        instance.Status = BehaviorMountStatus.Draining;
        await instance.CancelAndDrainAsync(DrainTimeout, Log).ConfigureAwait(true);

        if (instance.IsRemote && instance.RemoteExecutor is not null)
        {
            try
            {
                await instance.RemoteExecutor.UnloadBehaviorAsync(Id.Brain.Value, instance.ScriptId, ct).ConfigureAwait(true);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Log.LogWarning(error, "Remote sandbox unload failed for '{ScriptId}'.", instance.ScriptId);
            }
        }

        instance.DisposeLoadHandle();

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
            return;
        }

        // Persist durable cursor on TestOS / in-memory journal turns cleanly without racing concurrent turns.
        Defer(async () =>
        {
            var records = State.Mounted ?? [];
            var updated = new List<PersistedBehaviorScript>(records.Length);
            var found = false;
            foreach (var record in records)
            {
                if (string.Equals(record.ScriptId, instance.ScriptId, StringComparison.Ordinal))
                {
                    found = true;
                    updated.Add(instance.ToPersisted());
                }
                else
                {
                    updated.Add(record);
                }
            }

            if (found)
            {
                await Store(State with { Mounted = [.. updated] }).ConfigureAwait(true);
            }
        });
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
            instance.ProcessedCount);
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

    private Caller? CaptureScriptCaller(string scriptId)
    {
        if (services?.GetService(typeof(EdgeAuthority)) is not EdgeAuthority edge)
        {
            return null;
        }

        var appId = $"script.{scriptId}";
        var person = Context.Caller?.For ?? new Actor.Person(AppPrincipal.Id(appId), Id.Brain.Value);
        return edge.App(appId, person, Id.Brain);
    }

    private async Task EnsureGrantsIfIdentityPresentAsync(string scriptId, string[] scopedContracts, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (services?.GetService(typeof(IIdentityClient)) is not IIdentityClient identityClient)
        {
            return;
        }

        var appId = $"script.{scriptId}";
        var grantee = $"app:{appId}";
        var brainId = Id.Brain.Value;
        var caller = Context.Caller;
        var effectiveContracts = ExpandCompanionContracts(scopedContracts);
        if (caller?.Actor is Actor.Kernel)
        {
            var grants = effectiveContracts
                .Select(contract => Idn.Grant.Tuple($"brain:{brainId}", grantee, $"{contract}/{brainId}/*", Idn.GrantRelations.Run))
                .Append(Idn.Grant.Tuple($"brain:{brainId}", grantee, $"{IScriptCursor.SubscriberType}/{brainId}/*", Idn.GrantRelations.Run))
                .ToArray();
            await identityClient.GrantShipped(brainId, grants).ConfigureAwait(true);
            return;
        }

        if (caller?.Actor is Actor.Person)
        {
            foreach (var contract in effectiveContracts)
            {
                var tuple = Idn.Grant.Tuple($"brain:{brainId}", grantee, $"{contract}/{brainId}/*", Idn.GrantRelations.Run);
                await identityClient.GrantAsOwner(brainId, tuple).ConfigureAwait(true);
            }

            var cursorTuple = Idn.Grant.Tuple($"brain:{brainId}", grantee, $"{IScriptCursor.SubscriberType}/{brainId}/*", Idn.GrantRelations.Run);
            await identityClient.GrantAsOwner(brainId, cursorTuple).ConfigureAwait(true);
        }
    }

    private static string[] ExpandCompanionContracts(IReadOnlyList<string> scopedContracts)
    {
        var expanded = new HashSet<string>(scopedContracts, StringComparer.Ordinal);
        foreach (var discovered in NeuronContractDiscovery.Discover(filterAliases: [.. scopedContracts]))
        {
            if (!string.IsNullOrWhiteSpace(discovered.DefaultNeuronType))
            {
                expanded.Add(discovered.DefaultNeuronType);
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
            expanded.Add("secrets");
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
        private readonly CollectibleScriptHandle? _loadHandle;
        private readonly CancellationTokenSource _cts = new();
        private Task? _loopTask;
        private long _processedCount;

        public MountedBehaviorInstance(
            string scriptId,
            string source,
            BehaviorCapabilities capabilities,
            Dictionary<string, PersistedBehaviorCursor> cursors,
            string? experienceId,
            DateTimeOffset mountedAt,
            long processedCount,
            CollectibleScriptHandle? loadHandle,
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
            _loadHandle = loadHandle;
            IsRemote = isRemote;
            RemoteExecutor = remoteExecutor;
            Status = BehaviorMountStatus.Mounted;
        }

        public string ScriptId { get; }
        public string Source { get; }
        public BehaviorCapabilities Capabilities { get; }
        public string? ExperienceId { get; }
        public DateTimeOffset MountedAt { get; }
        public bool IsRemote { get; }
        public IBehaviorSandboxExecutor? RemoteExecutor { get; }
        public BehaviorMountStatus Status { get; set; }
        public string? LastError { get; set; }
        public long ProcessedCount => Interlocked.Read(ref _processedCount);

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
            ProcessedCount);

        public async Task CancelAndDrainAsync(TimeSpan timeout, ILogger log)
        {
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

        public void DisposeLoadHandle() => _loadHandle?.Dispose();
    }

    private sealed class MountedBehaviorBrain(
        BehaviorHostNeuron host,
        MountedBehaviorInstance instance,
        EdgeAuthority? edge,
        Caller? caller) : DigitalBrain.IBrain
    {
        private readonly HashSet<string> _allowedScopes = new(instance.Capabilities.ScopedContracts, StringComparer.OrdinalIgnoreCase);
        private TaskCompletionSource? _readyTcs;
        private (string StreamKey, string[] StreamAliases, string Alias, string? From, long Position)? _trailingUnacked;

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

                        _trailingUnacked = (streamKey, aliases, sig.Alias, from, sig.Position);
                        yield return new BrainEvent<Signal>(
                            sig.Position,
                            sig.Publisher,
                            string.Empty,
                            host.Context.Time.GetUtcNow(),
                            decoded);

                        await host.AckStreamAsync(instance, streamKey, aliases, sig.Alias, from, sig.Position, ct).ConfigureAwait(true);
                        _trailingUnacked = null;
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

            var since = cursor;
            while (!ct.IsCancellationRequested)
            {
                var page = await history.Read(since, ReadPageSize, ct).ConfigureAwait(true);
                foreach (var entry in page.Signals)
                {
                    if (!MatchesPublisher(entry.Publisher, from))
                    {
                        since = Math.Max(since, entry.Sequence);
                        continue;
                    }

                    var alias = SignalAliasOf(entry.Signal);
                    if (!byAlias.ContainsKey(alias))
                    {
                        continue;
                    }

                    _trailingUnacked = (streamKey, aliases, alias, from, entry.Sequence);
                    yield return new BrainEvent<Signal>(
                        entry.Sequence,
                        entry.Publisher,
                        entry.TraceId ?? string.Empty,
                        entry.At,
                        entry.Signal);

                    await host.AckStreamAsync(instance, streamKey, aliases, alias, from, entry.Sequence, ct).ConfigureAwait(true);
                    _trailingUnacked = null;
                    since = Math.Max(since, entry.Sequence);
                }

                since = Math.Max(since, page.Signals.Count == 0 ? page.Last : page.Signals[^1].Sequence);
                if (page.Signals.Count < ReadPageSize)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(15), ct).ConfigureAwait(true);
                }
            }
        }

        public async Task AckTrailingIfCompletedAsync(CancellationToken ct)
        {
            if (_trailingUnacked is { } pending)
            {
                await host.AckStreamAsync(instance, pending.StreamKey, pending.StreamAliases, pending.Alias, pending.From, pending.Position, ct).ConfigureAwait(true);
                _trailingUnacked = null;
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
        {
            if (string.IsNullOrWhiteSpace(from))
            {
                return true;
            }

            if (string.Equals(publisher.ToString(), from, StringComparison.Ordinal)
                || string.Equals(publisher.Key, from, StringComparison.Ordinal)
                || string.Equals(publisher.Type, from, StringComparison.Ordinal))
            {
                return true;
            }

            if (from.IndexOf('/') > 0)
            {
                return MatchesTwoSegmentPublisher(publisher, from);
            }

            return false;
        }

        private static bool MatchesTwoSegmentPublisher(NeuronId publisher, string from)
        {
            var slash = from.IndexOf('/');
            if (slash <= 0)
            {
                return false;
            }

            var left = from.AsSpan(0, slash);
            var right = from.AsSpan(slash + 1);
            return right.Equals(publisher.Key, StringComparison.Ordinal)
                && (left.Equals(publisher.Brain.Value, StringComparison.Ordinal)
                    || left.Equals(publisher.Type, StringComparison.Ordinal));
        }
    }

    private sealed class CollectibleScriptHandle : IDisposable
    {
        private static readonly Type? LoadContextType = Type.GetType(
            string.Concat("System.Runtime.Loader.", "Assembly", "Load", "Context, System.Runtime.Loader"),
            throwOnError: false);

        private static readonly MethodInfo? LoadFromStreamMethod = LoadContextType?.GetMethod(
            "LoadFromStream",
            BindingFlags.Instance | BindingFlags.Public,
            binder: null,
            [typeof(Stream), typeof(Stream)],
            modifiers: null);

        private static readonly MethodInfo? UnloadMethod = LoadContextType?.GetMethod(
            "Unload",
            BindingFlags.Instance | BindingFlags.Public,
            binder: null,
            Type.EmptyTypes,
            modifiers: null);

        private static readonly MethodInfo? ForgetMethod = LoadContextType is null
            ? null
            : typeof(RuntimeProtocol).GetMethod(
                nameof(RuntimeProtocol.Forget),
                BindingFlags.Public | BindingFlags.Static,
                binder: null,
                [LoadContextType],
                modifiers: null);

        private readonly object _loadContext;
        private int _disposed;

        private CollectibleScriptHandle(object loadContext, IBehaviorScript entryPoint)
        {
            _loadContext = loadContext;
            EntryPoint = entryPoint;
        }

        public IBehaviorScript EntryPoint { get; }

        public static CollectibleScriptHandle Load(string name, byte[] assemblyBytes, byte[] symbolsBytes)
        {
            if (LoadContextType is null || LoadFromStreamMethod is null || UnloadMethod is null)
            {
                throw new NotSupportedException("Collectible script load context is unavailable on this runtime.");
            }

            var loadContext = Activator.CreateInstance(LoadContextType, name, true)
                ?? throw new InvalidOperationException("Failed to create collectible load context.");

            try
            {
                using var peStream = new MemoryStream(assemblyBytes, writable: false);
                using var pdbStream = symbolsBytes.Length > 0 ? new MemoryStream(symbolsBytes, writable: false) : null;
                var assembly = (Assembly)(LoadFromStreamMethod.Invoke(loadContext, [peStream, pdbStream])
                    ?? throw new InvalidOperationException("Failed to load compiled behavior assembly."));

                var entryType = assembly.GetTypes()
                    .FirstOrDefault(static t => t is { IsClass: true, IsAbstract: false } && typeof(IBehaviorScript).IsAssignableFrom(t))
                    ?? throw new InvalidOperationException("Compiled behavior assembly contains no concrete IBehaviorScript entry point.");

                var entryPoint = (IBehaviorScript)(Activator.CreateInstance(entryType)
                    ?? throw new InvalidOperationException($"Failed to instantiate behavior entry point '{entryType.FullName}'."));

                return new CollectibleScriptHandle(loadContext, entryPoint);
            }
            catch
            {
                ForgetMethod?.Invoke(null, [loadContext]);
                UnloadMethod.Invoke(loadContext, null);
                throw;
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            try
            {
                ForgetMethod?.Invoke(null, [_loadContext]);
            }
            finally
            {
                UnloadMethod?.Invoke(_loadContext, null);
            }
        }
    }
}
