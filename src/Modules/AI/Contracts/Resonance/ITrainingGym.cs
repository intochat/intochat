using System.ComponentModel;
using System.Text.Json.Serialization;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.AI.Resonance;

[JsonConverter(typeof(JsonStringEnumConverter<CurriculumSplit>)), GenerateSerializer, Alias("gi.gym.curriculum-split")]
public enum CurriculumSplit
{
    Train = 0,
    Selection = 1,
    HeldOutReport = 2,
}

[GenerateSerializer, Alias("gi.gym.episode")]
public sealed record CurriculumEpisode(
    [property: Id(0)] string EpisodeId,
    [property: Id(1)] string Domain,
    [property: Id(2)] CurriculumSplit Split,
    [property: Id(3)] string Prompt,
    [property: Id(4)] string ExpectedOracleSpecJson,
    [property: Id(5)] string? ProjectSlug = null,
    [property: Id(6)] string[]? FoilPrompts = null)
{
    public CurriculumEpisode() : this("", "", CurriculumSplit.Train, "", "{}", null, null) { }
}

[GenerateSerializer, Alias("gi.gym.verdict")]
public sealed record EpisodeVerdict(
    [property: Id(0)] string EpisodeId,
    [property: Id(1)] CurriculumSplit Split,
    [property: Id(2)] bool PassedFirstTry,
    [property: Id(3)] int TokensUsed,
    [property: Id(4)] double WallClockMs,
    [property: Id(5)] bool HitSystemOneOrSkill,
    [property: Id(6)] bool OfficialDocsConsulted,
    [property: Id(7)] bool PreferencesObeyed,
    [property: Id(8)] string? FailureDetail = null)
{
    public EpisodeVerdict() : this("", CurriculumSplit.Train, false, 0, 0d, false, false, false, null) { }
}

[GenerateSerializer, Alias("gi.gym.scorecard")]
public sealed record BrainIntelligenceScorecard(
    [property: Id(0)] int Epoch,
    [property: Id(1)] double HeldOutPassAt1,
    [property: Id(2)] double System1OffloadRatio,
    [property: Id(3)] double MeanTokensPerTask,
    [property: Id(4)] double MeanLatencyMs,
    [property: Id(5)] double ExpectedCalibrationError,
    [property: Id(6)] int CounterfactualFoilFalsePositives)
{
    public BrainIntelligenceScorecard() : this(0, 0d, 0d, 0d, 0d, 0d, 0) { }
}

/// <summary>
/// Per-brain Training Gym coordinating curriculum epochs, verifiable episode verdicts, held-out evaluations,
/// and per-epoch <see cref="BrainIntelligenceScorecard"/> history.
/// </summary>
[NeuronAlias("ai.training-gym"), DefaultNeuronType("ai.training-gym"), DefaultNeuronKey(DefaultKey)]
[Description("Runs curriculum training epochs, records verifiable episode verdicts, evaluates held-out report splits, and returns BrainIntelligenceScorecard telemetry.")]
public interface ITrainingGym
{
    const string DefaultKey = "main";

    [Description("Run a training epoch over the supplied curriculum episodes and compile updated decision heads.")]
    Task<BrainIntelligenceScorecard> RunEpoch(
        int epoch,
        CurriculumEpisode[] episodes,
        CancellationToken ct = default);

    [Description("Record one verifiable episode verdict for calibration, System-1 learning, and scorecard tracking.")]
    Task RecordVerdict(
        EpisodeVerdict verdict,
        CancellationToken ct = default);

    [Description("Evaluate held-out curriculum episodes without updating weights and return the held-out BrainIntelligenceScorecard.")]
    Task<BrainIntelligenceScorecard> EvaluateHeldOut(
        int epoch,
        CurriculumEpisode[] episodes,
        CancellationToken ct = default);

    [ReadOnlyCall, Description("Read recorded BrainIntelligenceScorecard snapshots across training epochs.")]
    Task<BrainIntelligenceScorecard[]> ReadScorecards(CancellationToken ct = default);
}
