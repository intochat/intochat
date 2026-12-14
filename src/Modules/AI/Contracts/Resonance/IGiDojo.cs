using System.ComponentModel;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.AI.Resonance;

[GenerateSerializer, Alias("gi.dojo.request")]
public sealed record GiDojoSessionRequest(
    [property: Id(0)] int DurationMinutes = 5,
    [property: Id(1)] string? FocusTopic = null,
    [property: Id(2)] string? RepositoryPath = null,
    [property: Id(3)] string? DesignDirectoryPath = null,
    [property: Id(4)] bool UseTeacherModel = true)
{
    public GiDojoSessionRequest() : this(5, null, null, null, true) { }
}

[GenerateSerializer, Alias("gi.dojo.status")]
public sealed record GiDojoSessionStatus(
    [property: Id(0)] string SessionId,
    [property: Id(1)] string State,
    [property: Id(2)] int RequestedMinutes,
    [property: Id(3)] double ElapsedSeconds,
    [property: Id(4)] string ActivePhase,
    [property: Id(5)] int IndexedCodeFiles,
    [property: Id(6)] int IndexedDesignNodes,
    [property: Id(7)] int SynthesizedPlaybooks,
    [property: Id(8)] int CompletedDrills,
    [property: Id(9)] int VerifiedGreenDrills,
    [property: Id(10)] int PromotedExecutableRules,
    [property: Id(11)] int RejectedCounterfactualRules,
    [property: Id(12)] int GraphBNodeCount,
    [property: Id(13)] int GraphBEdgeCount,
    [property: Id(14)] string? LatestCommitCid,
    [property: Id(15)] string? TeacherModelUsed,
    [property: Id(16)] string Summary)
{
    public GiDojoSessionStatus() : this("", "idle", 0, 0, "idle", 0, 0, 0, 0, 0, 0, 0, 0, 0, null, null, "No GI Dojo session has run yet.") { }
}

[GenerateSerializer, Alias("gi.dojo.readiness")]
public sealed record GiReadinessSnapshot(
    [property: Id(0)] string BrainId,
    [property: Id(1)] int NodeCount,
    [property: Id(2)] int EdgeCount,
    [property: Id(3)] int ConsolidatedPatternCount,
    [property: Id(4)] int PromotedRuleCount,
    [property: Id(5)] int RejectedPoisonedRuleCount,
    [property: Id(6)] int ActivePlaybookCount,
    [property: Id(7)] long System1FastPathHits,
    [property: Id(8)] long System2TeacherEscalations,
    [property: Id(9)] double System1OffloadPercent,
    [property: Id(10)] double LastFastPathLatencyMs,
    [property: Id(11)] string? HeadMerkleCommitCid,
    [property: Id(12)] string[] PromotedRuleIds,
    [property: Id(13)] string[] PlaybookIds)
{
    public GiReadinessSnapshot() : this("", 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, null, [], []) { }
}

/// <summary>
/// Owner-only autonomous GI Training Dojo for <c>@ino</c>.
/// Runs timed <c>2m</c>, <c>5m</c>, <c>10m</c>, <c>15m</c>, or <c>30m</c> closed-loop curriculum sessions that incrementally
/// ingest the C#/Dart codebase and <c>intochat-ui-kit.figcraft</c> design system, practice verified engineering &amp; UI redesign
/// drills with DeepSeek / local GPU Teacher, crystallize multi-step C# rules + resonant <c>EngineeringPlaybook</c>s, and durably
/// persist everything into <c>graphb.csr</c>, <c>vectors.slab</c>, <c>RelateDB</c>, and FastCDC Merkle snapshots.
/// </summary>
[NeuronAlias("ai.gi-dojo"), DefaultNeuronType("ai.gi-dojo"), DefaultNeuronKey(DefaultKey)]
[Description("Autonomous Node-GI Training Dojo for Ino: runs 2m, 5m, 10m, 15m, or 30m timed training sessions indexing codebase + FigCraft UI Kit, practicing Roslyn/Dart/UI drills, and persisting GI rules & playbooks.")]
public interface IGiDojo
{
    const string DefaultKey = "main";

    [Description("Start a timed background GI Training Dojo session (2, 5, 10, 15, or 30 minutes) so Ino learns the codebase, FigCraft UI Kit, build-break recovery, and multi-step engineering workflows.")]
    Task<GiDojoSessionStatus> StartSession(int durationMinutes = 5, string? focusTopic = null, CancellationToken ct = default);

    [Description("Run a bounded GI Training Dojo curriculum synchronously and wait for its verified completion report.")]
    Task<GiDojoSessionStatus> RunBoundedSession(GiDojoSessionRequest request, CancellationToken ct = default);

    [ReadOnlyCall, Description("Read live progress, metrics, promoted rule count, and Graph B node/synapse counts for the active or most recent GI Training Dojo session.")]
    Task<GiDojoSessionStatus> Status(CancellationToken ct = default);

    [Description("Gracefully stop an active background GI Training Dojo session after checkpointing everything learned so far to disk.")]
    Task<GiDojoSessionStatus> StopSession(CancellationToken ct = default);

    [ReadOnlyCall, Description("Read the complete hydrated Graph B GI Readiness Snapshot (nodes, synapses, promoted C# rule IDs, active playbook IDs, System-1 offload %, and FastCDC Merkle commit CID).")]
    Task<GiReadinessSnapshot> Scorecard(CancellationToken ct = default);

    [Description("Run an immediate Counterfactual 32-Foil Sleep Consolidation cycle to synthesize, verify, promote, and durably flush new C# rules and Graph B state to disk.")]
    Task<GiReadinessSnapshot> ConsolidateNow(CancellationToken ct = default);
}
