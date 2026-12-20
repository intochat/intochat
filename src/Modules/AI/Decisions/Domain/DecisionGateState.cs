using DigitalBrain;
using IntoChat.OS.Contracts.Decisions;

namespace IntoChat.OS.Modules.AI.Decisions;

[GenerateSerializer, Alias("ai.decision.outcome-record")]
internal sealed record DecisionOutcomeRecord(
    [property: Id(0)] string Domain,
    [property: Id(1)] string ContextText,
    [property: Id(2)] string Action,
    [property: Id(3)] double OutcomeScore,
    [property: Id(4)] float[] Vector,
    [property: Id(5)] string Representation,
    [property: Id(6)] long RecordedAtUnixMs)
{
    public DecisionOutcomeRecord() : this("", "", "", 0d, [], "", 0L) { }
}

[GenerateSerializer, Alias("ai.decision.domain-counter")]
internal sealed record DomainRecompileCounter(
    [property: Id(0)] string Domain,
    [property: Id(1)] int OutcomesSinceCompile)
{
    public DomainRecompileCounter() : this("", 0) { }

    [Id(2)] public int CompileCount { get; init; }
}

[GenerateSerializer, Alias("ai.decision.skill-mounted-head")]
internal sealed record SkillMountedHead(
    [property: Id(0)] string SkillId,
    [property: Id(1)] string SkillDomainKey,
    [property: Id(2)] CompiledDecisionHeadDto Head,
    [property: Id(3)] bool Inhibited,
    [property: Id(4)] float[] PrototypeVectors,
    [property: Id(5)] string[] PrototypeActions)
{
    public SkillMountedHead() : this("", "", new CompiledDecisionHeadDto(), false, [], []) { }
}

[Signal("ai.decision.gate-journaled")]
internal sealed record DecisionGateJournaled(
    string Domain,
    int Version,
    string Operation) : Signal;

[GenerateSerializer, Alias("ai.decision.gate-state")]
internal sealed record DecisionGateState
{
    [Id(0)] public int Version { get; init; }
    [Id(1)] public CompiledDecisionHeadDto[] Heads { get; init; } = [];
    [Id(2)] public DecisionOutcomeRecord[] Outcomes { get; init; } = [];
    [Id(3)] public DomainRecompileCounter[] DomainCounts { get; init; } = [];
    [Id(4)] public SkillMountedHead[] SkillHeads { get; init; } = [];
}
