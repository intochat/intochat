using System.Collections.Concurrent;
using DigitalBrain;
using DigitalBrain.Kernel;
using DigitalBrain.Scripting;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps.Scripts;

internal static partial class BehaviorHostLifecycleHelper
{
    private static readonly TimeSpan DrainTimeout = TimeSpan.FromSeconds(5);

    public static async Task ActivatePersistedAsync(
        PersistedBehaviorScript record,
        MountedBehaviorContext host,
        ConcurrentDictionary<string, MountedBehaviorInstance> mounted,
        BehaviorGrantCoordinator grants,
        BehaviorCompilationService compilerService,
        ILogger logger,
        CancellationToken ct)
    {
        if (mounted.ContainsKey(record.ScriptId)) { return; }
        var compilation = await compilerService.ResolveCompiler().CompileBehaviorScriptAsync(record.ScriptId, record.CSharpSource, ct).ConfigureAwait(false);
        if (!compilation.Succeeded) { LogRestoreCompileFailed(logger, record.ScriptId, string.Join("; ", compilation.Errors)); return; }
        var cursors = record.Cursors.ToDictionary(static c => c.StreamKey, StringComparer.Ordinal);
        if (host.Held is not null && compilation.Capabilities.SubscribedSignals.Length > 0)
        {
            var aliases = compilation.Capabilities.SubscribedSignals;
            var key = MountedBehaviorInstance.StreamKeyOf(aliases, null);
            var pos = cursors.TryGetValue(key, out var mc) ? mc.Position : aliases.Select(a => cursors.Values.FirstOrDefault(c => c.SignalAlias == a)?.Position ?? 0).DefaultIfEmpty(0).Min();
            await host.Held.Hold(new(IScriptCursor.Subscriber(host.BrainId.Value, record.ScriptId, null), aliases, null), pos, ct).ConfigureAwait(false);
        }
        await grants.EnsureGrantsAsync(host.BrainId, host.Caller, record.ScriptId, compilation.Capabilities.ScopedContracts, record.OwnerPrincipalId, record.OwnerAccountId, ct).ConfigureAwait(false);
        mounted[record.ScriptId] = await compilerService.StartMountAsync(host, record.ScriptId, record.CSharpSource, compilation,
            cursors, record.ExperienceId, record.MountedAt ?? host.Clock.GetUtcNow(), record.ProcessedCount, record.OwnerPrincipalId, record.OwnerAccountId, ct).ConfigureAwait(false);
    }

    public static async Task DrainAndUnloadAsync(
        MountedBehaviorInstance instance, BrainId brainId, IHeldSynapses? held, bool releaseCursors, ILogger logger, CancellationToken ct)
    {
        instance.Status = BehaviorMountStatus.Draining;
        await instance.CancelAndDrainAsync(DrainTimeout, logger).ConfigureAwait(false);
        if (instance.IsRemote && instance.RemoteExecutor is not null)
        {
            try { await instance.RemoteExecutor.UnloadBehaviorAsync(brainId.Value, instance.ScriptId, ct).ConfigureAwait(false); }
            catch (Exception error) when (error is not OperationCanceledException) { LogUnloadFailed(logger, error, instance.ScriptId); }
        }
        if (releaseCursors && held is not null) { await held.Release(IScriptCursor.Subscriber(brainId.Value, instance.ScriptId, null), ct).ConfigureAwait(false); }
    }

    public static async Task<BehaviorScriptManifest> BuildManifestAsync(
        MountedBehaviorInstance instance, BrainId brainId, IHeldSynapses? held, ISignalHistory? history, CancellationToken ct)
    {
        var head = history is not null ? (await history.Read(long.MaxValue, 1, ct).ConfigureAwait(false)).Last : 0;
        var heldByAlias = new Dictionary<string, HeldSynapseSummary>(StringComparer.OrdinalIgnoreCase);
        if (held is not null)
        {
            foreach (var summary in await held.List(brainId, ct).ConfigureAwait(false))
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

    [LoggerMessage(Level = LogLevel.Warning, Message = "Persisted behavior script '{ScriptId}' failed validation on restore: {Errors}")]
    private static partial void LogRestoreCompileFailed(ILogger logger, string scriptId, string errors);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Remote sandbox unload failed for '{ScriptId}'.")]
    private static partial void LogUnloadFailed(ILogger logger, Exception error, string scriptId);
}
