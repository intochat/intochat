namespace DigitalBrain.Engine;

public enum MergeResolutionPolicy
{
    PreferPersonalDelta,
    PreferIncomingBase,
    InhibitorySafetyWins
}

public sealed record SynapseConflict(
    SynapseId SynapseId,
    WeightedSynapse Current,
    WeightedSynapse Incoming,
    bool OppositePolarity,
    float WeightDelta);

public sealed record KnowledgeMergeReport(
    IReadOnlyList<WeightedSynapse> UnsatisfiedTargets,
    IReadOnlyList<WeightedSynapse> Added,
    IReadOnlyList<WeightedSynapse> Rebased,
    IReadOnlyList<SynapseConflict> Conflicts,
    IReadOnlyList<WeightedSynapse> MergedSynapses)
{
    public IReadOnlyList<ISynapse> PreservedSynapses { get; init; } = [];
}
