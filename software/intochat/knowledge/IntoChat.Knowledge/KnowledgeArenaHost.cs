using System.Collections.Concurrent;
using System.Diagnostics;
using IntoChat.Graph;
using IntoChat.Modules.AI.Resonance;

namespace IntoChat.Knowledge;

/// <summary>
/// Manages per-brain Graph B <see cref="ResonanceArena"/> instances backed by <see cref="IGraphBCsrStore"/>.
/// </summary>
public sealed class KnowledgeArenaHost(
    IGraphBCsrStore csrStore,
    TimeProvider? clock = null)
{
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
                if (bytes is { Length: > 0 })
                {
                    entry.Arena.HydrateFromCsrBinary(bytes);
                }

                entry.Hydrated = true;
            }

            return entry.Arena;
        }
        finally
        {
            entry.Gate.Release();
        }
    }

    public async Task PersistAsync(BrainId brain, CancellationToken ct = default)
    {
        if (!_arenas.TryGetValue(brain.Value, out var entry))
        {
            return;
        }

        await entry.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var payload = entry.Arena.ExportCsrBinary();
            await _csrStore.SaveSnapshotAsync(brain, payload, ct).ConfigureAwait(false);
        }
        finally
        {
            entry.Gate.Release();
        }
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
            var primaryId = string.IsNullOrWhiteSpace(observation.PrimaryKnotId)
                ? $"knot:{nowMs:x}"
                : observation.PrimaryKnotId.Trim();

            var ctx = new ContextKnot(
                ContextId: primaryId,
                TimestampUnixMs: nowMs,
                Modality: observation.Modality.ToString(),
                EnvironmentAnchor: observation.EnvironmentAnchor);

            var tied = observation.TiedKnotIds ?? [];
            arena.BindContextRay(ctx, tied);
            await _csrStore.SaveSnapshotAsync(brain, arena.ExportCsrBinary(), ct).ConfigureAwait(false);
            return primaryId;
        }
        finally
        {
            entry.Gate.Release();
        }
    }

    public async Task<int> InhibitAsync(BrainId brain, KnotInhibition inhibition, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(inhibition);
        var arena = await GetOrHydrateAsync(brain, ct).ConfigureAwait(false);
        var entry = _arenas[brain.Value];
        await entry.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (string.IsNullOrWhiteSpace(inhibition.TriggerKnotId) || inhibition.RetiredKnotIds is not { Length: > 0 })
            {
                return 0;
            }

            var triggerIdx = arena.EnsureKnot(inhibition.TriggerKnotId.Trim(), KnotKind.ContextRay);
            var weight = Math.Min(inhibition.Weight, -0.01f);
            var count = 0;
            foreach (var retired in inhibition.RetiredKnotIds)
            {
                if (string.IsNullOrWhiteSpace(retired))
                {
                    continue;
                }

                var targetIdx = arena.EnsureKnot(retired.Trim(), KnotKind.Sensory);
                HebbianPlasticity.UpsertDirectedEdge(arena, triggerIdx, targetIdx, weight);
                count++;
            }

            if (count > 0)
            {
                await _csrStore.SaveSnapshotAsync(brain, arena.ExportCsrBinary(), ct).ConfigureAwait(false);
            }

            return count;
        }
        finally
        {
            entry.Gate.Release();
        }
    }

    public async Task<ResonanceFieldGateOutcome> EvaluateTurnAsync(
        BrainId brain,
        string utterance,
        string modality,
        string anchor,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var arena = await GetOrHydrateAsync(brain, ct).ConfigureAwait(false);
        var entry = _arenas[brain.Value];
        await entry.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var seeds = ExtractSeeds(utterance);
            var wave = arena.Propagate(seeds, learnHebbian: false, computeFractalDimension: false);
            sw.Stop();

            var topKnots = wave.ActiveKnots
                .Take(8)
                .Select(static n => $"{n.KnotId}:{n.Activation:F2}")
                .ToArray();

            var topologyBlock = topKnots.Length > 0
                ? $"[GraphB:{modality}@{anchor}] {string.Join(", ", topKnots)}"
                : null;

            return new ResonanceFieldGateOutcome(
                HitFastPath: false,
                WinningRuleId: null,
                GroundedReplyText: null,
                PlannedCalls: [],
                ResonantTopologyBlock: topologyBlock,
                PreferredToolHints: null,
                ElapsedMilliseconds: sw.Elapsed.TotalMilliseconds);
        }
        finally
        {
            entry.Gate.Release();
        }
    }

    public async Task<GiReadinessSnapshot> SnapshotAsync(BrainId brain, CancellationToken ct = default)
    {
        var arena = await GetOrHydrateAsync(brain, ct).ConfigureAwait(false);
        var entry = _arenas[brain.Value];
        await entry.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return new GiReadinessSnapshot(
                BrainId: brain.Value,
                NodeCount: arena.NodeCount,
                EdgeCount: arena.TotalEdgeCount,
                ConsolidatedPatternCount: arena.ConsolidatedPatterns.Count,
                PromotedRuleCount: arena.Rules.Count,
                RejectedPoisonedRuleCount: 0,
                ActivePlaybookCount: 0,
                System1FastPathHits: 0,
                System2TeacherEscalations: 0,
                System1OffloadPercent: 0,
                LastFastPathLatencyMs: 0,
                HeadMerkleCommitCid: arena.LastMerkleCommitCid,
                PromotedRuleIds: [.. arena.Rules.Keys],
                PlaybookIds: []);
        }
        finally
        {
            entry.Gate.Release();
        }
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
        finally
        {
            entry.Gate.Release();
        }

        return await SnapshotAsync(brain, ct).ConfigureAwait(false);
    }

    public async Task<PortableKnowledgeGraph> ExportPackAsync(
        BrainId brain,
        string packId,
        string? domainPrefix = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packId);
        var arena = await GetOrHydrateAsync(brain, ct).ConfigureAwait(false);
        var entry = _arenas[brain.Value];
        await entry.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var zettels = new List<GiExportedZettel>();
            var synapses = new List<WeightedKnowledgeSynapse>();
            for (var i = 0; i < arena.NodeCount; i++)
            {
                var slot = arena.GetKnotSlotAt(i);
                if (!string.IsNullOrWhiteSpace(domainPrefix)
                    && !slot.Id.Contains(domainPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var modality = Enum.TryParse<KnotModality>(slot.Modality, ignoreCase: true, out var parsed)
                    ? parsed
                    : KnotModality.Text;

                var tied = new List<string>();
                HebbianPlasticity.ForEachEdge(arena, i, edge =>
                {
                    if (edge.TargetIndex >= 0 && edge.TargetIndex < arena.NodeCount)
                    {
                        var targetId = arena.GetKnotSlotAt(edge.TargetIndex).Id;
                        tied.Add(targetId);
                        synapses.Add(new WeightedKnowledgeSynapse(
                            FromKnotId: slot.Id,
                            ToKnotId: targetId,
                            Weight: edge.Weight,
                            Kind: edge.Weight < 0f ? "inhibitory" : "excitatory"));
                    }
                });

                zettels.Add(new GiExportedZettel(
                    KnotId: slot.Id,
                    Summary: slot.Id,
                    Modality: modality,
                    EnvironmentAnchor: slot.Anchor ?? "knowledge",
                    TiedKnotIds: [.. tied]));
            }

            var rules = arena.Rules.Values
                .Select(static r => new GiExportedRule(
                    RuleId: r.RuleId,
                    CSharpExpressionSource: r.CSharpExpressionSource,
                    SupportCount: (int)Math.Clamp(r.Seed, 0, int.MaxValue),
                    ContextBindings: [],
                    VerificationScore: r.VerificationScore,
                    HierarchyLevel: r.HierarchyLevel,
                    KnotAnchors: []))
                .ToArray();

            return new PortableKnowledgeGraph(
                PackId: packId.Trim(),
                Version: PortableKnowledgeGraph.CurrentSchemaVersion,
                Title: packId.Trim(),
                Domain: string.IsNullOrWhiteSpace(domainPrefix) ? "general" : domainPrefix.Trim(),
                ExportedAtUnixMs: _clock.GetUtcNow().ToUnixTimeMilliseconds(),
                SharedNeurons: [],
                Zettels: [.. zettels],
                Synapses: [.. synapses],
                Recipes: [],
                Rules: rules,
                Scripts: [],
                FeatureSpecs: [],
                DecisionHeads: []);
        }
        finally
        {
            entry.Gate.Release();
        }
    }

    public async Task<int> ImportPackAsync(BrainId brain, PortableKnowledgeGraph pack, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pack);
        var arena = await GetOrHydrateAsync(brain, ct).ConfigureAwait(false);
        var entry = _arenas[brain.Value];
        await entry.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var imported = 0;
            var nowMs = _clock.GetUtcNow().ToUnixTimeMilliseconds();

            foreach (var zettel in pack.Zettels ?? [])
            {
                if (string.IsNullOrWhiteSpace(zettel.KnotId))
                {
                    continue;
                }

                var ctx = new ContextKnot(
                    ContextId: zettel.KnotId.Trim(),
                    TimestampUnixMs: nowMs,
                    Modality: zettel.Modality.ToString(),
                    EnvironmentAnchor: string.IsNullOrWhiteSpace(zettel.EnvironmentAnchor) ? pack.Domain : zettel.EnvironmentAnchor);

                arena.BindContextRay(ctx, zettel.TiedKnotIds ?? []);
                imported++;
            }

            foreach (var synapse in pack.Synapses ?? [])
            {
                if (string.IsNullOrWhiteSpace(synapse.FromKnotId) || string.IsNullOrWhiteSpace(synapse.ToKnotId))
                {
                    continue;
                }

                var fromIdx = arena.EnsureKnot(synapse.FromKnotId.Trim(), KnotKind.Sensory);
                var toIdx = arena.EnsureKnot(synapse.ToKnotId.Trim(), KnotKind.Sensory);
                HebbianPlasticity.UpsertDirectedEdge(arena, fromIdx, toIdx, synapse.Weight);
                imported++;
            }

            foreach (var rule in pack.Rules ?? [])
            {
                if (string.IsNullOrWhiteSpace(rule.RuleId))
                {
                    continue;
                }

                var expr = new RuleExpression(
                    RuleId: rule.RuleId.Trim(),
                    CSharpExpressionSource: rule.CSharpExpressionSource ?? string.Empty,
                    Seed: rule.SupportCount,
                    ContextBindings: new Dictionary<string, string>(StringComparer.Ordinal),
                    Score: rule.VerificationScore,
                    HierarchyLevel: rule.HierarchyLevel,
                    VerificationScore: rule.VerificationScore);
                arena.RegisterRuleNode(expr, rule.KnotAnchors ?? []);
                imported++;
            }

            if (imported > 0)
            {
                await _csrStore.SaveSnapshotAsync(brain, arena.ExportCsrBinary(), ct).ConfigureAwait(false);
            }

            return imported;
        }
        finally
        {
            entry.Gate.Release();
        }
    }

    private static (string NodeId, float SeedActivation)[] ExtractSeeds(string utterance)
    {
        if (string.IsNullOrWhiteSpace(utterance))
        {
            return [];
        }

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
    }
}
