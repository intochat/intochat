namespace IntoChat.OS.Kernel.Mcp.Tools;

public sealed record BrainSynapseDto(
    string Id,
    string Source,
    string Target,
    float BaseWeight,
    float PersonalDelta,
    float EffectiveWeight,
    bool IsPlastic,
    string? SignalType,
    string? KnowledgeId);

public sealed record BrainSynapseInputDto(
    string Id,
    string SourceType,
    string? SourceKey,
    string TargetType,
    string? TargetKey,
    float BaseWeight,
    float PersonalDelta = 0f,
    bool IsPlastic = false,
    string? SignalType = null,
    string? KnowledgeId = null);

public sealed record BrainImpulseDto(
    string CauseId,
    string Source,
    string SignalType,
    string? Channel,
    string? Payload,
    string? Tag);

public sealed record BrainMountResult(string BrainId, string NeuronId, bool Mounted);

public sealed record BrainSendResult(string BrainId, string CauseId);

public sealed record BrainPropagateResult(string BrainId, BrainImpulseDto[] Impulses);

public sealed record BrainLearnResult(string BrainId, string CauseId, float Valence, BrainSynapseDto[] Synapses);

public sealed record BrainMergeResult(
    string BrainId,
    string Operation,
    int AddedCount,
    int RebasedCount,
    int ConflictCount,
    int UnsatisfiedCount,
    int RemovedCount,
    BrainSynapseDto[] Synapses);

public sealed record BrainReloadResult(
    string BrainId,
    string PersistenceStoreType,
    int PersistedNeuronCount,
    int PersistedSynapseCount,
    BrainSynapseDto[] Synapses);
