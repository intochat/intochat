using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Catalog;
using Microsoft.Extensions.Logging;
using IBrain = DigitalBrain.IBrain;

namespace IntoChat.OS.Modules.Linear;

internal static partial class LinearTwinSupport
{
    public const int MaxSeenEvents = 512;

    public static async Task<NeuronId?> FindActiveConnectionAsync(IBrain brain, BrainId ownerBrain, ILogger logger)
    {
        try
        {
            var catalog = await brain.Get<IConnectionCatalog>().Read().ConfigureAwait(true);
            var row = catalog.Rows.FirstOrDefault(static r => r.ConnectorId == LinearModule.ManifestName && r.Status == ConnectionStatus.Connected);
            return row is null ? null : LinearKeys.ConnectionId(ownerBrain, row.ConnectionId);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            DebugLocalTwinFallback(logger, error);
            return null;
        }
    }

    public static async Task<T?> QueryFirstConnectedAsync<T>(
        IBrain brain, BrainId ownerBrain, ILogger logger, LinearTwinOp op, Func<LinearTwinResult, T?> select, CancellationToken ct) where T : class
    {
        if (await FindActiveConnectionAsync(brain, ownerBrain, logger).ConfigureAwait(true) is not { } connId) { return null; }
        try { return select(await brain.Get<ILinearInbound>(connId).Query(op, ct).ConfigureAwait(true)); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            DebugRemoteQueryFallback(logger, error, op.Kind, op.Key);
            return null;
        }
    }

    public static async Task<LinearTwinResult?> MutateFirstConnectedAsync(
        IBrain brain, BrainId ownerBrain, ILogger logger, LinearTwinOp op, CancellationToken ct)
        => await FindActiveConnectionAsync(brain, ownerBrain, logger).ConfigureAwait(true) is { } connId
            ? await brain.Get<ILinearInbound>(connId).Mutate(op, ct).ConfigureAwait(true)
            : null;

    public static async Task<LinearTeamState[]> ReadTeamStatesAsync(IBrain brain, string[]? teamKeys, CancellationToken ct)
    {
        if (teamKeys is not { Length: > 0 }) { return []; }
        var states = new LinearTeamState[teamKeys.Length];
        for (var i = 0; i < teamKeys.Length; i++)
        {
            states[i] = await brain.Get<ILinearTeam>(LinearKeys.NormalizeTeamKey(teamKeys[i])).State(ct).ConfigureAwait(true);
        }
        return states;
    }

    public static void RequireSyncCaller(Caller? caller, NeuronId id, string kind)
    {
        if (!IsSameOrModuleCaller(caller, id.Brain))
        {
            throw new UnauthorizedAccessException($"Caller may not synchronize Linear {kind} twin '{id.Key}'.");
        }
    }

    public static string SubjectOf(string? organizationId, string issueId)
        => $"linear:{(string.IsNullOrWhiteSpace(organizationId) ? "local" : organizationId)}:issue:{issueId}";

    public static string[] RecordEventKey(string[] existing, string key)
        => string.IsNullOrWhiteSpace(key) || existing.Contains(key, StringComparer.Ordinal)
            ? existing
            : [.. existing.Append(key).TakeLast(MaxSeenEvents)];

    public static bool HasSeen(string[] existing, string key)
        => !string.IsNullOrWhiteSpace(key) && existing.Contains(key, StringComparer.Ordinal);

    public static LinearIssueSummary[] UpsertSummary(LinearIssueSummary[] existing, LinearIssueSummary summary)
        => [.. existing.Where(item => !MatchesIssue(item, summary.Id, summary.Identifier)).Append(summary).OrderByDescending(static item => item.UpdatedAt)];

    public static LinearIssueSummary[] RemoveSummary(LinearIssueSummary[] existing, string issueId, string? identifier)
        => [.. existing.Where(item => !MatchesIssue(item, issueId, identifier))];

    public static string[] MergeUnique(string[] existing, IEnumerable<string>? additions, StringComparer comparer)
    {
        if (additions is null) { return existing; }
        var seen = new HashSet<string>(existing, comparer);
        var merged = new List<string>(existing);
        foreach (var item in additions)
        {
            if (!string.IsNullOrWhiteSpace(item) && seen.Add(item.Trim())) { merged.Add(item.Trim()); }
        }
        return [.. merged];
    }

    public static bool IsSameOrModuleCaller(Caller? caller, BrainId brain)
        => caller is not null
            && (caller.Actor is Actor.Kernel
                || (caller.Actor is Actor.Module { Id: LinearModule.ManifestName } && caller.Brain == brain)
                || caller.Brain == brain);

    private static bool MatchesIssue(LinearIssueSummary item, string issueId, string? identifier)
        => (!string.IsNullOrWhiteSpace(issueId) && string.Equals(item.Id, issueId, StringComparison.Ordinal))
            || (!string.IsNullOrWhiteSpace(identifier) && string.Equals(item.Identifier, identifier, StringComparison.OrdinalIgnoreCase));

    [LoggerMessage(Level = LogLevel.Debug, Message = "No Linear connection catalog entry is available; running in local twin mode.")]
    private static partial void DebugLocalTwinFallback(ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Reading remote Linear {Kind} {Key} fell back to local state.")]
    private static partial void DebugRemoteQueryFallback(ILogger logger, Exception error, LinearTwinOpKind kind, string key);
}
