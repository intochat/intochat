using IntoChat.Graph;
using IntoChat.Knowledge.Contracts;
using IntoChat.Modules.AI.Resonance;

namespace IntoChat.Knowledge;

public sealed partial class KnowledgeArenaHost
{
    public async Task<PortableKnowledgeGraph> ExportPackAsync(
        BrainId brain, string packId, string? domainPrefix = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packId);
        var arena = await GetOrHydrateAsync(brain, ct).ConfigureAwait(false);
        var entry = _arenas[brain.Value];
        await entry.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var (zettels, synapses) = CollectSanitizedTopology(arena, domainPrefix);
            return new PortableKnowledgeGraph(
                packId.Trim(), PortableKnowledgeGraph.CurrentSchemaVersion, packId.Trim(),
                string.IsNullOrWhiteSpace(domainPrefix) ? "general" : domainPrefix.Trim(),
                _clock.GetUtcNow().ToUnixTimeMilliseconds(),
                [], zettels, synapses, [], CollectSanitizedRules(arena), [], [], []);
        }
        finally { entry.Gate.Release(); }
    }

    public async Task<int> ImportPackAsync(BrainId brain, PortableKnowledgeGraph pack, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pack);
        var arena = await GetOrHydrateAsync(brain, ct).ConfigureAwait(false);
        var entry = _arenas[brain.Value];
        await entry.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var nowMs = _clock.GetUtcNow().ToUnixTimeMilliseconds();
            var imported = ImportZettels(arena, pack, nowMs, personalDelta: null, out _)
                + ImportSynapses(arena, pack, preserveInhibitions: false, out _)
                + ImportRules(arena, pack);
            if (imported > 0) { await _csrStore.SaveSnapshotAsync(brain, arena.ExportCsrBinary(), ct).ConfigureAwait(false); }
            return imported;
        }
        finally { entry.Gate.Release(); }
    }

    public async Task<PortableKnowledgeMergeOutcome> MergeUpstreamPackAsync(
        BrainId brain, PortableKnowledgeGraph pack, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pack);
        var arena = await GetOrHydrateAsync(brain, ct).ConfigureAwait(false);
        var entry = _arenas[brain.Value];
        await entry.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var nowMs = _clock.GetUtcNow().ToUnixTimeMilliseconds();
            var mergedKnots = ImportZettels(arena, pack, nowMs, entry.PersonalDeltaKnots, out var preservedPersonal);
            var mergedSynapses = ImportSynapses(arena, pack, preserveInhibitions: true, out var preservedInhibitions);
            var mergedRules = ImportRules(arena, pack);
            if (mergedKnots + mergedSynapses + mergedRules > 0)
            {
                await _csrStore.SaveSnapshotAsync(brain, arena.ExportCsrBinary(), ct).ConfigureAwait(false);
            }

            return new PortableKnowledgeMergeOutcome(
                pack.PackId, mergedKnots, mergedSynapses, mergedRules, preservedPersonal, preservedInhibitions);
        }
        finally { entry.Gate.Release(); }
    }

    private static (GiExportedZettel[] Zettels, WeightedKnowledgeSynapse[] Synapses) CollectSanitizedTopology(
        ResonanceArena arena, string? domainPrefix)
    {
        var zettels = new List<GiExportedZettel>();
        var synapses = new List<WeightedKnowledgeSynapse>();
        for (var i = 0; i < arena.NodeCount; i++)
        {
            var slot = arena.GetKnotSlotAt(i);
            if (ContainsPrivateOrLocalPath(slot.Id) || ContainsPrivateOrLocalPath(slot.Anchor)) { continue; }
            if (!string.IsNullOrWhiteSpace(domainPrefix) && !slot.Id.Contains(domainPrefix, StringComparison.OrdinalIgnoreCase)) { continue; }

            var modality = Enum.TryParse<KnotModality>(slot.Modality, ignoreCase: true, out var parsed) ? parsed : KnotModality.Text;
            var tied = CollectSanitizedEdges(arena, i, slot.Id, synapses);
            zettels.Add(new GiExportedZettel(slot.Id, slot.Id, modality, slot.Anchor ?? "knowledge", tied));
        }

        return ([.. zettels], [.. synapses]);
    }

    private static string[] CollectSanitizedEdges(
        ResonanceArena arena, int sourceIndex, string sourceId, List<WeightedKnowledgeSynapse> synapses)
    {
        var tied = new List<string>();
        HebbianPlasticity.ForEachEdge(arena, sourceIndex, edge =>
        {
            if (edge.TargetIndex < 0 || edge.TargetIndex >= arena.NodeCount) { return; }
            var targetId = arena.GetKnotSlotAt(edge.TargetIndex).Id;
            if (ContainsPrivateOrLocalPath(targetId)) { return; }
            tied.Add(targetId);
            synapses.Add(new WeightedKnowledgeSynapse(sourceId, targetId, edge.Weight, edge.Weight < 0f ? "inhibitory" : "excitatory"));
        });

        return [.. tied];
    }

    private static GiExportedRule[] CollectSanitizedRules(ResonanceArena arena)
        => arena.Rules.Values
            .Where(static r => !ContainsPrivateOrLocalPath(r.RuleId) && !ContainsPrivateOrLocalPath(r.CSharpExpressionSource))
            .Select(static r => new GiExportedRule(
                r.RuleId, r.CSharpExpressionSource, (int)Math.Clamp(r.Seed, 0, int.MaxValue), [], r.VerificationScore, r.HierarchyLevel, []))
            .ToArray();

    private static int ImportZettels(
        ResonanceArena arena, PortableKnowledgeGraph pack, long nowMs, HashSet<string>? personalDelta, out int preservedPersonal)
    {
        var imported = 0;
        preservedPersonal = 0;
        foreach (var zettel in pack.Zettels ?? [])
        {
            if (string.IsNullOrWhiteSpace(zettel.KnotId)) { continue; }
            var knotId = zettel.KnotId.Trim();
            if (personalDelta is not null && personalDelta.Contains(knotId)) { preservedPersonal++; continue; }

            var anchor = string.IsNullOrWhiteSpace(zettel.EnvironmentAnchor) ? pack.Domain : zettel.EnvironmentAnchor;
            arena.BindContextRay(new ContextKnot(knotId, nowMs, zettel.Modality.ToString(), anchor), zettel.TiedKnotIds ?? []);
            imported++;
        }

        return imported;
    }

    private static int ImportSynapses(
        ResonanceArena arena, PortableKnowledgeGraph pack, bool preserveInhibitions, out int preservedInhibitions)
    {
        var imported = 0;
        preservedInhibitions = 0;
        foreach (var synapse in pack.Synapses ?? [])
        {
            if (string.IsNullOrWhiteSpace(synapse.FromKnotId) || string.IsNullOrWhiteSpace(synapse.ToKnotId)) { continue; }
            var fromId = synapse.FromKnotId.Trim();
            var toId = synapse.ToKnotId.Trim();
            if (preserveInhibitions && arena.GetEdgeWeight(fromId, toId) <= InhibitionBlockThreshold)
            {
                preservedInhibitions++;
                continue;
            }

            HebbianPlasticity.UpsertDirectedEdge(
                arena, arena.EnsureKnot(fromId, KnotKind.Sensory), arena.EnsureKnot(toId, KnotKind.Sensory), synapse.Weight);
            imported++;
        }

        return imported;
    }

    private static int ImportRules(ResonanceArena arena, PortableKnowledgeGraph pack)
    {
        var imported = 0;
        foreach (var rule in pack.Rules ?? [])
        {
            if (string.IsNullOrWhiteSpace(rule.RuleId)) { continue; }
            var expr = new RuleExpression(
                rule.RuleId.Trim(), rule.CSharpExpressionSource ?? string.Empty, rule.SupportCount,
                new Dictionary<string, string>(StringComparer.Ordinal), rule.VerificationScore, rule.HierarchyLevel, VerificationScore: rule.VerificationScore);
            arena.RegisterRuleNode(expr, rule.KnotAnchors ?? []);
            imported++;
        }

        return imported;
    }

    private static bool ContainsPrivateOrLocalPath(string? value)
        => !string.IsNullOrWhiteSpace(value)
            && (value.StartsWith("chat:msg:", StringComparison.OrdinalIgnoreCase)
                || value.StartsWith("episode:", StringComparison.OrdinalIgnoreCase)
                || value.StartsWith("turn:", StringComparison.OrdinalIgnoreCase)
                || value.Contains(":\\", StringComparison.Ordinal)
                || value.Contains("/Users/", StringComparison.OrdinalIgnoreCase)
                || value.Contains("/home/", StringComparison.OrdinalIgnoreCase)
                || value.Contains("/var/", StringComparison.OrdinalIgnoreCase)
                || value.Contains("/tmp/", StringComparison.OrdinalIgnoreCase));
}
