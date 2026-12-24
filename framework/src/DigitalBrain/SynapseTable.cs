using Orleans;

namespace DigitalBrain;

[GenerateSerializer, Immutable]
public sealed record SynapseEdge(
    [property: Id(0)] SynapseId Id,
    [property: Id(1)] NeuronTarget Source,
    [property: Id(2)] NeuronTarget Target,
    [property: Id(3)] float BaseWeight = 1.0f,
    [property: Id(4)] float PersonalDelta = 0.0f,
    [property: Id(5)] bool IsPlastic = true,
    [property: Id(6)] string? SignalType = null,
    [property: Id(7)] string? Scope = null) : ISynapse
{
    public float EffectiveWeight => Math.Clamp(BaseWeight + PersonalDelta, -2.0f, 2.0f);
}

[GenerateSerializer]
public sealed class SynapseTable
{
    private const int MaxCausalHistory = 256;

    [Id(0)]
    public List<SynapseEdge> Edges { get; set; } = [];

    [Id(1)]
    public Dictionary<CauseId, List<SynapseId>> RecentCauses { get; set; } = [];

    public void Upsert(SynapseEdge edge)
    {
        ArgumentNullException.ThrowIfNull(edge);
        var idx = Edges.FindIndex(e => e.Id == edge.Id);
        if (idx >= 0)
        {
            Edges[idx] = edge;
        }
        else
        {
            Edges.Add(edge);
        }
    }

    public bool Remove(SynapseId id)
    {
        var idx = Edges.FindIndex(e => e.Id == id);
        if (idx < 0) { return false; }
        Edges.RemoveAt(idx);
        return true;
    }

    public List<SynapseEdge> Match(Signal signal)
    {
        if (Edges.Count == 0) { return []; }
        var typeName = signal.GetType().Name;
        var fullName = signal.GetType().FullName;
        var matched = new List<SynapseEdge>();
        for (var i = 0; i < Edges.Count; i++)
        {
            var edge = Edges[i];
            if (edge.EffectiveWeight <= 0f) { continue; }
            if (string.IsNullOrWhiteSpace(edge.SignalType)
                || string.Equals(edge.SignalType, typeName, StringComparison.Ordinal)
                || string.Equals(edge.SignalType, fullName, StringComparison.Ordinal))
            {
                matched.Add(edge);
            }
        }

        return matched;
    }

    public void RecordTrace(CauseId cause, IReadOnlyList<SynapseEdge> fired)
    {
        if (cause.IsEmpty || fired.Count == 0) { return; }
        if (RecentCauses.Count >= MaxCausalHistory)
        {
            var firstKey = RecentCauses.Keys.First();
            RecentCauses.Remove(firstKey);
        }

        if (!RecentCauses.TryGetValue(cause, out var list))
        {
            list = [];
            RecentCauses[cause] = list;
        }

        for (var i = 0; i < fired.Count; i++)
        {
            if (!list.Contains(fired[i].Id))
            {
                list.Add(fired[i].Id);
            }
        }
    }

    public bool ApplyStdp(CauseId cause, Outcome outcome, float learningRate = 0.05f)
    {
        if (cause.IsEmpty || !RecentCauses.TryGetValue(cause, out var ids) || ids.Count == 0)
        {
            return false;
        }

        var changed = false;
        var delta = outcome.Valence * learningRate;
        for (var i = 0; i < Edges.Count; i++)
        {
            var edge = Edges[i];
            if (!edge.IsPlastic || !ids.Contains(edge.Id)) { continue; }
            Edges[i] = edge with { PersonalDelta = Math.Clamp(edge.PersonalDelta + delta, -1.0f, 1.0f) };
            changed = true;
        }

        RecentCauses.Remove(cause);
        return changed;
    }

    public SynapseEdge[] ToArray() => [.. Edges];
}
