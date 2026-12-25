using System.Collections.Concurrent;
using IntoChat.Graph;
using IntoChat.Modules.AI.Resonance;

namespace IntoChat.Knowledge;

/// <summary>
/// Manages per-brain Graph B <see cref="ResonanceArena"/> instances backed by <see cref="IGraphBCsrStore"/>.
/// </summary>
public sealed partial class KnowledgeArenaHost(IGraphBCsrStore csrStore, TimeProvider? clock = null)
{
    private const float FastPathActivationThreshold = 0.75f;
    private const float InhibitionBlockThreshold = -0.15f;

    private readonly IGraphBCsrStore _csrStore = csrStore ?? throw new ArgumentNullException(nameof(csrStore));
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly ConcurrentDictionary<string, BrainArenaEntry> _arenas = new(StringComparer.Ordinal);

    public async Task<ResonanceArena> GetOrHydrateAsync(BrainId brain, CancellationToken ct = default)
    {
        var entry = _arenas.GetOrAdd(brain.Value, static _ => new BrainArenaEntry());
        await entry.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!entry.Hydrated)
            {
                var bytes = await _csrStore.TryLoadSnapshotAsync(brain, ct).ConfigureAwait(false);
                if (bytes is { Length: > 0 }) { entry.Arena.HydrateFromCsrBinary(bytes); }
                entry.Hydrated = true;
            }

            return entry.Arena;
        }
        finally { entry.Gate.Release(); }
    }

    public async Task PersistAsync(BrainId brain, CancellationToken ct = default)
    {
        if (!_arenas.TryGetValue(brain.Value, out var entry)) { return; }
        await entry.Gate.WaitAsync(ct).ConfigureAwait(false);
        try { await _csrStore.SaveSnapshotAsync(brain, entry.Arena.ExportCsrBinary(), ct).ConfigureAwait(false); }
        finally { entry.Gate.Release(); }
    }

    public async Task<string> ObserveAsync(BrainId brain, KnotObservation observation, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(observation);
        var arena = await GetOrHydrateAsync(brain, ct).ConfigureAwait(false);
        var entry = _arenas[brain.Value];
        await entry.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var nowMs = _clock.GetUtcNow().ToUnixTimeMilliseconds();
            var primaryId = string.IsNullOrWhiteSpace(observation.PrimaryKnotId) ? $"knot:{nowMs:x}" : observation.PrimaryKnotId.Trim();
            var ctx = new ContextKnot(primaryId, nowMs, observation.Modality.ToString(), observation.EnvironmentAnchor);
            arena.BindContextRay(ctx, observation.TiedKnotIds ?? []);
            entry.PersonalDeltaKnots.Add(primaryId);
            await _csrStore.SaveSnapshotAsync(brain, arena.ExportCsrBinary(), ct).ConfigureAwait(false);
            return primaryId;
        }
        finally { entry.Gate.Release(); }
    }

    public async Task<int> InhibitAsync(BrainId brain, KnotInhibition inhibition, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(inhibition);
        var arena = await GetOrHydrateAsync(brain, ct).ConfigureAwait(false);
        var entry = _arenas[brain.Value];
        await entry.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var count = ApplyInhibitionEdges(arena, inhibition);
            if (count > 0) { await _csrStore.SaveSnapshotAsync(brain, arena.ExportCsrBinary(), ct).ConfigureAwait(false); }
            return count;
        }
        finally { entry.Gate.Release(); }
    }

    public async Task<GiReadinessSnapshot> SnapshotAsync(BrainId brain, CancellationToken ct = default)
    {
        var arena = await GetOrHydrateAsync(brain, ct).ConfigureAwait(false);
        var entry = _arenas[brain.Value];
        await entry.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var totalTurns = entry.System1FastPathHits + entry.System2TeacherEscalations;
            var offloadPct = totalTurns > 0 ? (double)entry.System1FastPathHits / totalTurns * 100.0 : 0.0;
            return new GiReadinessSnapshot(
                BrainId: brain.Value,
                NodeCount: arena.NodeCount,
                EdgeCount: arena.TotalEdgeCount,
                ConsolidatedPatternCount: arena.ConsolidatedPatterns.Count,
                PromotedRuleCount: arena.Rules.Count,
                RejectedPoisonedRuleCount: entry.RejectedPoisonedRuleCount,
                ActivePlaybookCount: 0,
                System1FastPathHits: entry.System1FastPathHits,
                System2TeacherEscalations: entry.System2TeacherEscalations,
                System1OffloadPercent: offloadPct,
                LastFastPathLatencyMs: entry.LastFastPathLatencyMs,
                HeadMerkleCommitCid: arena.LastMerkleCommitCid,
                PromotedRuleIds: [.. arena.Rules.Keys],
                PlaybookIds: []);
        }
        finally { entry.Gate.Release(); }
    }

    public async Task<GiReadinessSnapshot> ConsolidateAsync(BrainId brain, CancellationToken ct = default)
    {
        var arena = await GetOrHydrateAsync(brain, ct).ConfigureAwait(false);
        var entry = _arenas[brain.Value];
        await entry.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            arena.CompactCsr(materializeDecay: false);
            await _csrStore.SaveSnapshotAsync(brain, arena.ExportCsrBinary(), ct).ConfigureAwait(false);
        }
        finally { entry.Gate.Release(); }

        return await SnapshotAsync(brain, ct).ConfigureAwait(false);
    }

    private static int ApplyInhibitionEdges(ResonanceArena arena, KnotInhibition inhibition)
    {
        if (string.IsNullOrWhiteSpace(inhibition.TriggerKnotId) || inhibition.RetiredKnotIds is not { Length: > 0 }) { return 0; }
        var triggerIdx = arena.EnsureKnot(inhibition.TriggerKnotId.Trim(), KnotKind.ContextRay);
        var weight = Math.Min(inhibition.Weight, -0.01f);
        var count = 0;
        foreach (var retired in inhibition.RetiredKnotIds)
        {
            if (string.IsNullOrWhiteSpace(retired)) { continue; }
            HebbianPlasticity.UpsertDirectedEdge(arena, triggerIdx, arena.EnsureKnot(retired.Trim(), KnotKind.Sensory), weight);
            count++;
        }

        return count;
    }

    private static (string NodeId, float SeedActivation)[] ExtractSeeds(string utterance)
    {
        if (string.IsNullOrWhiteSpace(utterance)) { return []; }
        return utterance
            .Split([' ', '\t', '\r', '\n', ',', '.', '!', '?', ':', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(16)
            .Select(static token => (token.ToLowerInvariant(), 1.0f))
            .ToArray();
    }

    private sealed class BrainArenaEntry
    {
        public SemaphoreSlim Gate { get; } = new(1, 1);
        public ResonanceArena Arena { get; set; } = new();
        public bool Hydrated { get; set; }
        public HashSet<string> PersonalDeltaKnots { get; } = new(StringComparer.Ordinal);
        public int System1FastPathHits { get; set; }
        public int System2TeacherEscalations { get; set; }
        public int RejectedPoisonedRuleCount { get; set; }
        public double LastFastPathLatencyMs { get; set; }
    }
}
