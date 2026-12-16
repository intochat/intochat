using System.Text.Json.Serialization;

namespace IntoChat.OS.Modules.AI.Resonance;

/// <summary>
/// Immutable per-turn GI observability receipt emitted by <c>ResonanceContextProvider</c>
/// capturing System-1 vs System-2 routing, DecisionGate mode, woken Graph B Zettels,
/// offloaded tokens, active skills, and closed-loop outcome/recompilation status.
/// </summary>
[GenerateSerializer, Alias("ai.resonance.gi-turn-receipt")]
public sealed record GiTurnReceipt(
    [property: Id(0)] string TurnId,
    [property: Id(1)] DateTimeOffset TimestampUtc,
    [property: Id(2)] bool UsedSystemOneFastPath,
    [property: Id(3)] string ExecutionPath,
    [property: Id(4)] string DecisionGateMode,
    [property: Id(5), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ActiveVennHeadId,
    [property: Id(6)] string SelectedRoute,
    [property: Id(7)] double Confidence,
    [property: Id(8)] double GateLatencyMs,
    [property: Id(9)] int WokenZettelCount,
    [property: Id(10)] string[] WokenZettelIds,
    [property: Id(11)] string[] StoredEntityIds,
    [property: Id(12)] int EstimatedTokensOffloaded,
    [property: Id(13)] string[] ActiveSkillIds,
    [property: Id(14)] string OutcomeStatus,
    [property: Id(15)] bool TriggeredRecompile,
    [property: Id(16)] int AutoCompileVersion)
{
    public GiTurnReceipt()
        : this(
            TurnId: string.Empty,
            TimestampUtc: DateTimeOffset.UnixEpoch,
            UsedSystemOneFastPath: false,
            ExecutionPath: "system-2-assisted",
            DecisionGateMode: "Abstain",
            ActiveVennHeadId: null,
            SelectedRoute: "none",
            Confidence: 0.0,
            GateLatencyMs: 0.0,
            WokenZettelCount: 0,
            WokenZettelIds: [],
            StoredEntityIds: [],
            EstimatedTokensOffloaded: 0,
            ActiveSkillIds: [],
            OutcomeStatus: "Pending",
            TriggeredRecompile: false,
            AutoCompileVersion: 0)
    {
    }
}
