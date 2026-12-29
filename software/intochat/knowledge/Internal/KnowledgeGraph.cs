using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Models;
using IntoChat.Sdk.AI.Resonance;
using Orleans.Runtime;

namespace IntoChat.Software.Knowledge.Internal;

[GenerateSerializer]
internal sealed class KnowledgeGraphState
{
    [Id(0)] public HashSet<string> PersonalDeltaKnots { get; set; } = new(StringComparer.Ordinal);
    [Id(1)] public HashSet<string> MountedPackIds { get; set; } = new(StringComparer.Ordinal);
    [Id(2)] public Dictionary<string, float> EdgeWeights { get; set; } = new(StringComparer.Ordinal);
    [Id(3)] public Dictionary<string, string> KnotSummaries { get; set; } = new(StringComparer.Ordinal);
    [Id(4)] public int System1FastPathHits { get; set; }
    [Id(5)] public int System2TeacherEscalations { get; set; }
}

[GrainType(IKnowledge.TypeName)]
internal sealed class KnowledgeGraph(
    [PersistentState("state", BrainStorage.Store)] IPersistentState<KnowledgeGraphState> state,
    [PersistentState("synapses", BrainStorage.Store)] IPersistentState<SynapseTable> synapses,
    TimeProvider clock)
    : Neuron<KnowledgeGraphState>(state, synapses), IKnowledge
{
    private const float InhibitionFloor = -0.15f;

    public Task<PortableKnowledgeGraph> ExportPackAsync(
        string packId,
        string? domainPrefix = null,
        CancellationToken ct = default)
    {
        var zettels = State.KnotSummaries
            .Where(kv => string.IsNullOrWhiteSpace(domainPrefix) || kv.Key.StartsWith(domainPrefix, StringComparison.Ordinal))
            .Select(kv => new GiExportedZettel(kv.Key, kv.Value, KnotModality.Text, domainPrefix ?? "general", [], 1.0f))
            .ToArray();

        var exportedSynapses = State.EdgeWeights
            .Select(static kv =>
            {
                var arrow = kv.Key.IndexOf("->", StringComparison.Ordinal);
                if (arrow <= 0 || arrow + 2 >= kv.Key.Length) { return null; }
                var from = kv.Key[..arrow];
                var to = kv.Key[(arrow + 2)..];
                var kind = kv.Value < 0f ? "inhibitory" : "excitatory";
                return new WeightedKnowledgeSynapse(from, to, kv.Value, kind);
            })
            .Where(s => s is not null && (string.IsNullOrWhiteSpace(domainPrefix)
                || s.FromKnotId.StartsWith(domainPrefix, StringComparison.Ordinal)
                || s.ToKnotId.StartsWith(domainPrefix, StringComparison.Ordinal)))
            .Cast<WeightedKnowledgeSynapse>()
            .ToArray();

        return Task.FromResult(new PortableKnowledgeGraph(
            PackId: packId,
            Version: "2.0.0",
            Title: $"Exported pack {packId}",
            Domain: domainPrefix ?? "general",
            ExportedAtUnixMs: clock.GetUtcNow().ToUnixTimeMilliseconds(),
            SharedNeurons: [],
            Zettels: zettels,
            Synapses: exportedSynapses,
            Recipes: [],
            Rules: [],
            Scripts: [],
            FeatureSpecs: []));
    }

    public async Task<int> ImportPackAsync(
        PortableKnowledgeGraph pack,
        bool mountVerifiedScripts = true,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pack);
        var outcome = await MergePackAsync(pack, ct);
        _ = mountVerifiedScripts;
        return outcome.MergedKnotCount;
    }

    public async Task<PortableKnowledgeMergeOutcome> MergePackAsync(
        PortableKnowledgeGraph pack,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pack);
        var mergedKnots = 0;
        var preservedPersonal = 0;
        var preservedInhibition = 0;

        foreach (var zettel in pack.Zettels ?? [])
        {
            if (State.PersonalDeltaKnots.Contains(zettel.KnotId))
            {
                preservedPersonal++;
                continue;
            }

            State.KnotSummaries[zettel.KnotId] = zettel.Summary;
            mergedKnots++;
        }

        var mergedSynapses = 0;
        foreach (var synapse in pack.Synapses ?? [])
        {
            var key = $"{synapse.FromKnotId}->{synapse.ToKnotId}";
            if (State.EdgeWeights.TryGetValue(key, out var existing) && existing <= InhibitionFloor)
            {
                preservedInhibition++;
                continue;
            }

            State.EdgeWeights[key] = synapse.Weight;
            mergedSynapses++;
        }

        State.MountedPackIds.Add(pack.PackId);
        await Store(State);

        await Emit(new KnowledgePackMounted(
            pack.PackId,
            pack.Version,
            pack.Domain,
            mergedKnots,
            pack.Scripts?.Length ?? 0), ct);

        return new PortableKnowledgeMergeOutcome(
            pack.PackId,
            mergedKnots,
            mergedSynapses,
            pack.Rules?.Length ?? 0,
            preservedPersonal,
            preservedInhibition);
    }

    public async Task<string> ObserveAsync(KnotObservation observation, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(observation);
        var knotId = observation.PrimaryKnotId;
        State.PersonalDeltaKnots.Add(knotId);
        State.KnotSummaries[knotId] = observation.Summary ?? observation.PrimaryKnotId;
        await Store(State);
        return knotId;
    }
}
