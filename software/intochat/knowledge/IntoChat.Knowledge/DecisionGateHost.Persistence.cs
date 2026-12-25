namespace IntoChat.Knowledge;

public sealed partial class DecisionGateHost
{
    private BrainGateState GetState(BrainId brain) => _brains.GetOrAdd(brain, LoadOrCreateState);

    private BrainGateState LoadOrCreateState(BrainId brain)
    {
        var state = new BrainGateState();
        var snap = _snapshotStore?.TryLoad(brain);
        if (snap is null)
        {
            return state;
        }

        state.GateVersion = snap.GateVersion;
        foreach (var (domain, entry) in snap.Heads)
        {
            state.Heads[domain] = new HeadEntry(entry.Head, entry.CalScores, entry.CalLabels);
        }

        foreach (var (domain, outcomes) in snap.Outcomes)
        {
            state.Outcomes[domain] = outcomes
                .Select(static o => new OutcomeRecord(o.Action, o.Score, o.Vector, o.RecordedAt))
                .ToList();
        }

        foreach (var (domain, count) in snap.OutcomesSinceCompile)
        {
            state.OutcomesSinceCompile[domain] = count;
        }

        foreach (var skill in snap.InhibitedSkills)
        {
            state.InhibitedSkills.Add(skill);
        }

        return state;
    }

    private static DecisionGateBrainSnapshot CaptureSnapshot(BrainGateState state)
    {
        var heads = state.Heads.ToDictionary(
            static kv => kv.Key,
            static kv => new PersistedDecisionHeadEntryDto(kv.Value.Head, [.. kv.Value.CalScores], [.. kv.Value.CalLabels]),
            StringComparer.Ordinal);
        var outcomes = state.Outcomes.ToDictionary(
            static kv => kv.Key,
            static kv => kv.Value.Select(static o => new PersistedDecisionOutcomeDto(o.Action, o.Score, [.. o.Vector], o.RecordedAt)).ToArray(),
            StringComparer.Ordinal);
        var since = new Dictionary<string, int>(state.OutcomesSinceCompile, StringComparer.Ordinal);
        return new DecisionGateBrainSnapshot(state.GateVersion, heads, outcomes, since, [.. state.InhibitedSkills]);
    }

    private ValueTask PersistSnapshotAsync(BrainId brain, DecisionGateBrainSnapshot? snapshot, CancellationToken ct)
        => snapshot is not null && _snapshotStore is { IsEnabled: true }
            ? _snapshotStore.SaveAsync(brain, snapshot, ct)
            : ValueTask.CompletedTask;
}
