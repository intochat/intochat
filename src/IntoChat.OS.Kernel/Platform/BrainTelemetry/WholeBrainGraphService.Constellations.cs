using System.Globalization;
using DigitalBrain;
using DigitalBrain.Graph;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.RelateDb;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Kernel.Platform.BrainTelemetry;

public sealed partial class WholeBrainGraphService
{
    private async Task<JarvisReadinessScorecard?> PopulateTier2ConstellationsAsync(
        BrainId brain,
        BrainTopologyGraph graph,
        IReadOnlyDictionary<string, string> contractByAlias,
        CancellationToken ct)
    {
        await AddTier2MemoryAsync(brain, graph, contractByAlias, ct).ConfigureAwait(false);
        await AddTier2RelateDbAsync(brain, graph, ct).ConfigureAwait(false);
        return await AddTier2ResonanceConstellationAsync(brain, graph).ConfigureAwait(false);
    }

    private async Task AddTier2MemoryAsync(
        BrainId brain,
        BrainTopologyGraph graph,
        IReadOnlyDictionary<string, string> contractByAlias,
        CancellationToken ct)
    {
        if ((contractByAlias.Count > 0 && !contractByAlias.ContainsKey("ai.memory"))
            || TryGetNeuronProxy<IMemory>(new NeuronId(brain, "ai.memory", IMemory.DefaultKey)) is not { } memory)
        {
            return;
        }

        var snapshot = await TryReadAsync<MemorySnapshot?>(
            async () => await memory.Read().WaitAsync(ct).ConfigureAwait(false),
            null,
            "WholeBrainGraphService failed to read IMemory snapshot for Tier 2 constellations.").ConfigureAwait(false);
        if (snapshot is null) { return; }
        AddMemoryNotes(graph, snapshot);
        AddMemoryFactsAndEpisodes(graph, snapshot);
        AddMemoryEntityEdges(graph, snapshot);
    }

    private static void AddMemoryNotes(BrainTopologyGraph graph, MemorySnapshot snapshot)
    {
        foreach (var note in snapshot.Notes.OrderByDescending(static n => n.Trust).ThenByDescending(static n => n.Importance).ThenByDescending(static n => n.RecordedAt).Take(MaxTier2MemoryItemsPerKind))
        {
            var id = $"mem:note:{note.Id}";
            var isOwnerRule = note.Trust == MemoryTrust.Owner;
            var label = Truncate(string.IsNullOrWhiteSpace(note.Subject) ? note.Body : note.Subject, 48);
            graph.UpsertNode(id, label, isOwnerRule ? "memory_rule" : "memory_note", tier: 2, "lobe:memory", note.Scope, Math.Clamp(note.Importance / 10.0, 0.25, 1.5), active: false);
            graph.UpsertEdge($"mem:{id}->lobe:memory", "lobe:memory", id, "constellation", isOwnerRule ? "rule" : note.Kind);
        }
    }

    private static void AddMemoryFactsAndEpisodes(BrainTopologyGraph graph, MemorySnapshot snapshot)
    {
        foreach (var fact in snapshot.Facts.OrderByDescending(static f => f.Importance).ThenByDescending(static f => f.RecordedAt).Take(MaxTier2MemoryItemsPerKind))
        {
            var id = $"mem:fact:{fact.Id}";
            var label = Truncate(string.IsNullOrWhiteSpace(fact.Subject) ? fact.Text : fact.Subject, 48);
            graph.UpsertNode(id, label, "memory_fact", tier: 2, "lobe:memory", "fact", Math.Clamp(fact.Importance / 10.0, 0.25, 1.5), active: false);
            graph.UpsertEdge($"mem:{id}->lobe:memory", "lobe:memory", id, "constellation", "fact");
        }

        foreach (var episode in snapshot.Episodes.OrderByDescending(static e => e.Importance).ThenByDescending(static e => e.RecordedAt).Take(MaxTier2MemoryItemsPerKind))
        {
            var id = $"mem:ep:{episode.Id}";
            graph.UpsertNode(id, Truncate(episode.Summary, 48), "memory_episode", tier: 2, "lobe:memory", episode.Agent, Math.Clamp(episode.Importance / 10.0, 0.25, 1.5), active: false);
            graph.UpsertEdge($"mem:{id}->lobe:memory", "lobe:memory", id, "constellation", episode.Agent);
        }
    }

    private static void AddMemoryEntityEdges(BrainTopologyGraph graph, MemorySnapshot snapshot)
    {
        var entityBudget = MaxTier2MemoryEntities;
        foreach (var edge in snapshot.Edges.OrderByDescending(static e => e.Weight))
        {
            var srcId = $"mem:entity:{edge.SourceEntity}";
            var dstId = $"mem:entity:{edge.TargetEntity}";
            EnsureEntityNode(graph, srcId, edge.SourceEntity, ref entityBudget);
            EnsureEntityNode(graph, dstId, edge.TargetEntity, ref entityBudget);
            if (graph.HasNode(srcId) && graph.HasNode(dstId))
            {
                graph.UpsertEdge($"mem:rel:{srcId}->{dstId}:{edge.Relation}", srcId, dstId, "memory_link", edge.Relation);
            }
        }
    }

    private static void EnsureEntityNode(BrainTopologyGraph graph, string id, string rawEntity, ref int budget)
    {
        if (!graph.HasNode(id) && budget > 0)
        {
            budget--;
            graph.UpsertNode(id, Truncate(rawEntity, 40), "memory_entity", tier: 2, "lobe:memory", "entity", 0.65, active: false);
        }
    }

    private async Task AddTier2RelateDbAsync(BrainId brain, BrainTopologyGraph graph, CancellationToken ct)
    {
        if (_services.GetService<IRelateGraphs>()?.For(brain) is not { IsAvailable: true } store) { return; }
        var snap = await TryReadAsync<RelateGraphSnapshot?>(
            async () => await store.SnapshotAsync(MaxTier2RelateNodes, MaxTier2RelateEdges, ct).ConfigureAwait(false),
            null,
            "WholeBrainGraphService failed to read RelateDB snapshot for Tier 2 constellations.").ConfigureAwait(false);
        if (snap is not { IsAvailable: true }) { return; }
        var snappedIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in snap.Nodes)
        {
            var id = $"relate:{node.ElementId}";
            _ = snappedIds.Add(node.ElementId);
            var primaryLabel = node.Labels.Count > 0 ? node.Labels[0] : "Node";
            graph.UpsertNode(id, Truncate(ExtractRelateNodeLabel(node, primaryLabel), 48), "relate_node", tier: 2, "lobe:relatedb", primaryLabel, 0.75, active: false);
            graph.UpsertEdge($"relate:orbit:{id}", "lobe:relatedb", id, "constellation", primaryLabel);
        }

        foreach (var rel in snap.Relationships.Where(r => snappedIds.Contains(r.StartNodeElementId) && snappedIds.Contains(r.EndNodeElementId)))
        {
            graph.UpsertEdge($"relate:edge:{rel.ElementId}", $"relate:{rel.StartNodeElementId}", $"relate:{rel.EndNodeElementId}", "relate_link", rel.Type);
        }
    }

    private async Task<JarvisReadinessScorecard?> AddTier2ResonanceConstellationAsync(BrainId brain, BrainTopologyGraph graph)
    {
        if (_services.GetService<BrainResonanceCoordinator>() is not { } coordinator) { return null; }
        var mind = coordinator.HostFor(brain);
        var scorecard = await mind.GetReadinessScorecard(brain).ConfigureAwait(false);
        var delta = await mind.GetLatestVizDelta(brain).ConfigureAwait(false);
        var arena = await mind.ArenaFor(brain).ConfigureAwait(false);
        var zettelById = (await mind.GetRegisteredZettels(brain).ConfigureAwait(false)).ToDictionary(static z => z.KnotId, StringComparer.Ordinal);
        AddResonanceScorecardNode(graph, scorecard);
        var patternKnotIds = AddResonanceRules(graph, arena);
        if (delta is not null)
        {
            AddResonanceDeltaNodesAndEdges(graph, delta, arena, zettelById, patternKnotIds);
        }

        return scorecard;
    }

    private static void AddResonanceScorecardNode(BrainTopologyGraph graph, JarvisReadinessScorecard scorecard)
    {
        if (scorecard.KnotCount <= 0 && scorecard.PromotedRuleCount <= 0) { return; }
        var hudSummary = $"S1 {scorecard.System1OffloadPercent:F0}% · D_B {scorecard.FractalDimension:F2} · {scorecard.PromotedRuleCount} rules";
        graph.UpsertNode("res:gi:scorecard", $"GI Resonance ({scorecard.System1OffloadPercent:F0}% S1)", "resonance_abstraction", tier: 2,
            "lobe:memory", hudSummary, 1.45, scorecard.System1FastPathHits > 0, "abstraction", isStablePattern: true);
        graph.UpsertEdge("res:orbit:scorecard", "lobe:memory", "res:gi:scorecard", "constellation", "GI");
    }

    private static HashSet<string> AddResonanceRules(BrainTopologyGraph graph, ResonanceArena arena)
    {
        var patternKnotIds = new HashSet<string>(StringComparer.Ordinal);
        lock (arena)
        {
            foreach (var knotId in arena.ConsolidatedPatterns.SelectMany(static p => p.KnotIds)) { _ = patternKnotIds.Add(knotId); }
            foreach (var (ruleId, rule) in arena.Rules.Take(24))
            {
                var vizRuleId = $"res:{ruleId}";
                graph.UpsertNode(vizRuleId, Truncate(ruleId, 42), "resonance_rule", tier: 2, "lobe:memory",
                    $"L{rule.HierarchyLevel} Rule (score={rule.VerificationScore:F2})", Math.Clamp(1.0 + rule.Score * 0.5, 1.0, 2.0), true, "rule", isStablePattern: true);
                graph.UpsertEdge($"res:rule-orbit:{ruleId}", "res:gi:scorecard", vizRuleId, "hebbian", $"L{rule.HierarchyLevel}");
            }
        }

        return patternKnotIds;
    }

    private static void AddResonanceDeltaNodesAndEdges(
        BrainTopologyGraph graph,
        ResonanceVizDelta delta,
        ResonanceArena arena,
        IReadOnlyDictionary<string, ZettelKnotRecord> zettelById,
        HashSet<string> patternKnotIds)
    {
        var activeSet = delta.ActiveKnots.ToDictionary(static n => n.KnotId, static n => n.Activation, StringComparer.Ordinal);
        foreach (var (nodeId, activation, level) in delta.ActiveKnots.Take(48))
        {
            var nodeKind = nodeId.StartsWith("rule:", StringComparison.Ordinal) ? "resonance_rule" : (level > 0 || nodeId.StartsWith("override:", StringComparison.Ordinal) ? "resonance_abstraction" : "resonance_concept");
            var (modality, isStable) = ResolveResonanceKnotMetadata(nodeId, level, arena, zettelById, patternKnotIds);
            graph.UpsertNode($"res:{nodeId}", nodeId, nodeKind, tier: 2, "lobe:memory", $"L{level} (D_B={delta.FractalDimension:F2})",
                Math.Clamp(0.55 + activation, 0.55, 2.0), activation >= 0.22f, modality, isStable);
        }

        var synapses = delta.UpdatedSynapses
            .Where(static s => MathF.Abs(s.Weight) >= 0.08f)
            .OrderByDescending(s => (s.Weight < 0f ? 2 : 0) + (activeSet.ContainsKey(s.FromId) ? 1 : 0) + (activeSet.ContainsKey(s.ToId) ? 1 : 0))
            .ThenByDescending(static s => MathF.Abs(s.Weight))
            .Take(96);
        foreach (var (fromId, toId, weight, _) in synapses)
        {
            var u = EnsureResonanceGraphNode(graph, fromId, activeSet, arena, zettelById, patternKnotIds);
            var v = EnsureResonanceGraphNode(graph, toId, activeSet, arena, zettelById, patternKnotIds);
            graph.UpsertEdge($"res:{fromId}->{toId}", u, v, weight < 0f ? "inhibits" : "hebbian", weight.ToString("F2", CultureInfo.InvariantCulture), Math.Clamp(Math.Abs((double)weight), 0.1, 4.0));
        }
    }

    private static string EnsureResonanceGraphNode(
        BrainTopologyGraph graph, string knotId, IReadOnlyDictionary<string, float> activeSet,
        ResonanceArena arena, IReadOnlyDictionary<string, ZettelKnotRecord> zettelById, HashSet<string> patternKnotIds)
    {
        var vizId = $"res:{knotId}";
        if (!graph.HasNode(vizId))
        {
            var kind = knotId.StartsWith("rule:", StringComparison.Ordinal) ? "resonance_rule" : "resonance_concept";
            var (modality, stable) = ResolveResonanceKnotMetadata(knotId, 0, arena, zettelById, patternKnotIds);
            graph.UpsertNode(vizId, knotId, kind, tier: 2, "lobe:memory", "GraphB", 0.65, activeSet.ContainsKey(knotId), modality, stable);
        }

        return vizId;
    }
}
