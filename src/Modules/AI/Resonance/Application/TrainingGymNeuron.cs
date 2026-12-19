using System.Collections.Concurrent;
using DigitalBrain;
using DigitalBrain.Graph;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Perception;
using IntoChat.OS.Modules.Apps.DevBox;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Resonance.Application;

[Signal("ai.training-gym.journaled")]
internal sealed record TrainingGymJournaled(int Version, string Operation) : Signal;

[GenerateSerializer, Alias("gi.gym.state")]
internal sealed record TrainingGymState
{
    [Id(0)] public int Version { get; init; }
    [Id(1)] public EpisodeVerdict[] Verdicts { get; init; } = [];
    [Id(2)] public BrainIntelligenceScorecard[] Scorecards { get; init; } = [];
}

[Neuron("ai.training-gym")]
internal sealed partial class TrainingGymNeuron(
    ICompartmentSlotPool? slotPool = null,
    IModelRoleClients? modelClients = null,
    IServiceProvider? services = null,
    ILogger<TrainingGymNeuron>? logger = null) : Neuron<TrainingGymState>, ITrainingGym
{
    private const int MaxStoredVerdicts = 4096;
    private const int MaxStoredScorecards = 256;

    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<TrainingGymNeuron>.Instance;
    private readonly EntityPerceptionService _localPerception = new();

    public async Task<BrainIntelligenceScorecard> RunEpoch(int epoch, CurriculumEpisode[] episodes, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(episodes);
        ct.ThrowIfCancellationRequested();

        var trainEpisodes = episodes.Where(static e => e.Split == CurriculumSplit.Train).ToArray();
        var selectionEpisodes = episodes.Where(static e => e.Split == CurriculumSplit.Selection).ToArray();
        var heldOutEpisodes = episodes.Where(static e => e.Split == CurriculumSplit.HeldOutReport).ToArray();
        if (heldOutEpisodes.Length == 0) { heldOutEpisodes = selectionEpisodes.Length > 0 ? selectionEpisodes : trainEpisodes; }

        var trainVerdicts = new ConcurrentBag<EpisodeVerdict>();
        if (trainEpisodes.Length > 0)
        {
            var trainedDomains = await RecordAndTrainAsync(epoch, trainEpisodes, trainVerdicts, ct).ConfigureAwait(true);
            await CompileTrainedDomainsAsync(epoch, trainedDomains, ct).ConfigureAwait(true);
        }

        var (scorecard, heldOutVerdicts) = await EvaluateHeldOutCoreAsync(epoch, heldOutEpisodes, ct).ConfigureAwait(true);
        await PersistBatchAsync([.. trainVerdicts, .. heldOutVerdicts], scorecard).ConfigureAwait(true);
        return scorecard;
    }

    public async Task RecordVerdict(EpisodeVerdict verdict, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(verdict);
        ct.ThrowIfCancellationRequested();

        var existing = State.Verdicts ?? [];
        var updated = existing.Length >= MaxStoredVerdicts ? [.. existing.Skip(existing.Length - MaxStoredVerdicts + 1), verdict] : (EpisodeVerdict[])[.. existing, verdict];
        var next = State with { Version = State.Version + 1, Verdicts = updated };
        await Save(next, new TrainingGymJournaled(next.Version, "record-verdict"));
        await PropagateVerdictToResonanceAsync(verdict, ct).ConfigureAwait(true);
    }

    public async Task<BrainIntelligenceScorecard> EvaluateHeldOut(int epoch, CurriculumEpisode[] episodes, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(episodes);
        ct.ThrowIfCancellationRequested();
        var heldOut = episodes.Where(static e => e.Split == CurriculumSplit.HeldOutReport).ToArray();
        var (scorecard, verdicts) = await EvaluateHeldOutCoreAsync(epoch, heldOut.Length > 0 ? heldOut : episodes, ct).ConfigureAwait(true);
        await PersistBatchAsync(verdicts, scorecard).ConfigureAwait(true);
        return scorecard;
    }

    public Task<BrainIntelligenceScorecard[]> ReadScorecards(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(State.Scorecards ?? []);
    }

    private async Task<HashSet<string>> RecordAndTrainAsync(int epoch, CurriculumEpisode[] trainEpisodes, ConcurrentBag<EpisodeVerdict> trainVerdicts, CancellationToken ct)
    {
        _ = epoch;
        var trainedDomains = new HashSet<string>(StringComparer.Ordinal);
        var clients = modelClients ?? services?.GetService(typeof(IModelRoleClients)) as IModelRoleClients;
        var evalResults = await TrainingGymEvaluator.ExecuteEpisodesInParallelAsync(trainEpisodes, useSlotPool: true, slotPool, clients, Brain, Context, Id.Brain, _localPerception, _logger, ct).ConfigureAwait(true);
        var hasGate = Context.ClassOf("ai.decision-gate") is not null;
        var hasResonance = Context.ClassOf("ai.resonance") is not null;

        foreach (var (ep, eval) in evalResults)
        {
            trainVerdicts.Add(eval.Verdict);
            if (!string.IsNullOrWhiteSpace(ep.Domain)) { trainedDomains.Add(ep.Domain.Trim()); }
            if (hasGate && !string.IsNullOrWhiteSpace(eval.ExpectedAction))
            {
                _ = await Brain.Get<IDecisionGate>().RecordOutcomeWithReceiptAsync(new DecisionOutcome(ep.Domain, ep.Prompt, eval.ExpectedAction, 1.0, eval.Perception.Vector, eval.Perception.Representation), ct).ConfigureAwait(true);
            }
            if (hasResonance) { await ObserveOrInhibitEpisodeAsync(ep, eval, ct).ConfigureAwait(true); }
        }

        return trainedDomains;
    }

    private async Task ObserveOrInhibitEpisodeAsync(CurriculumEpisode ep, EvaluatedEpisodeResult eval, CancellationToken ct)
    {
        if (eval.Verdict.PassedFirstTry)
        {
            await Brain.Get<IResonanceField>().Observe(new KnotObservation($"zettel:gym:{ep.EpisodeId}", KnotModality.StablePattern, null, $"gym/{ep.Domain}", [$"domain:{ep.Domain}", .. (eval.Perception.DetectedSdks ?? []).Select(static s => $"sdk:{s}")], OutcomeScore: 1.0f, Summary: $"Gym episode {ep.EpisodeId} ({ep.Domain}) -> {eval.ExpectedAction ?? "verified"}"), ct).ConfigureAwait(true);
        }
        else
        {
            _ = await Brain.Get<IResonanceField>().Inhibit(new KnotInhibition($"ctx:gym-fail:{ep.EpisodeId}", [$"zettel:gym:{ep.EpisodeId}"], -1.0f, eval.Verdict.FailureDetail ?? $"Gym episode {ep.EpisodeId} failed verification."), ct).ConfigureAwait(true);
        }
    }

    private async Task CompileTrainedDomainsAsync(int epoch, HashSet<string> trainedDomains, CancellationToken ct)
    {
        if (Context.ClassOf("ai.decision-gate") is null) { return; }
        foreach (var domain in trainedDomains)
        {
            try { _ = await Brain.Get<IDecisionGate>().CompileHeadAsync(domain, ct).ConfigureAwait(true); }
            catch (InvalidOperationException ex) { CompileHeadSkipped(_logger, ex, domain, epoch); }
        }
    }

    private async Task PropagateVerdictToResonanceAsync(EpisodeVerdict verdict, CancellationToken ct)
    {
        if (Context.ClassOf("ai.resonance") is null) { return; }
        try
        {
            var resonance = Brain.Get<IResonanceField>();
            var knotId = $"zettel:gym:{verdict.EpisodeId}";
            if (verdict.PassedFirstTry) { _ = await resonance.Observe(new KnotObservation(knotId, KnotModality.StablePattern, null, "gym/verdict", [$"split:{verdict.Split}"], null, 1.0f, $"Verified gym verdict {verdict.EpisodeId}"), ct).ConfigureAwait(true); }
            else { _ = await resonance.Inhibit(new KnotInhibition($"ctx:gym-verdict-fail:{verdict.EpisodeId}", [knotId], -1.0f, verdict.FailureDetail ?? $"Gym verdict {verdict.EpisodeId} failed."), ct).ConfigureAwait(true); }
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { VerdictPropagationSkipped(_logger, ex, verdict.EpisodeId); }
    }

    private async Task<(BrainIntelligenceScorecard Scorecard, EpisodeVerdict[] Verdicts)> EvaluateHeldOutCoreAsync(int epoch, CurriculumEpisode[] episodes, CancellationToken ct)
    {
        if (episodes.Length == 0) { return (new BrainIntelligenceScorecard(epoch, 0d, 0d, 0d, 0d, 0d, 0), []); }
        var clients = modelClients ?? services?.GetService(typeof(IModelRoleClients)) as IModelRoleClients;
        var evalResults = await TrainingGymEvaluator.ExecuteEpisodesInParallelAsync(episodes, useSlotPool: false, slotPool, clients, Brain, Context, Id.Brain, _localPerception, _logger, ct).ConfigureAwait(true);
        var verdicts = new EpisodeVerdict[evalResults.Length];
        int passCount = 0, s1Count = 0, foilFp = 0;
        double totalTokens = 0.0, totalLatency = 0.0;

        for (var i = 0; i < evalResults.Length; i++)
        {
            var (ep, eval) = evalResults[i];
            verdicts[i] = eval.Verdict;
            if (eval.Verdict.PassedFirstTry) { passCount++; }
            if (eval.Verdict.HitSystemOneOrSkill) { s1Count++; }
            totalTokens += eval.Verdict.TokensUsed;
            totalLatency += eval.Verdict.WallClockMs;
            if (ep.FoilPrompts is { Length: > 0 } foils) { foilFp += await TrainingGymEvaluator.CountFoilFalsePositivesAsync(Brain, Context, _localPerception, ep.Domain, foils, _logger, ct).ConfigureAwait(true); }
        }

        var ece = await TrainingGymEvaluator.ComputeCalibrationErrorAsync(Brain, Context, verdicts, _logger, ct).ConfigureAwait(true);
        var n = (double)episodes.Length;
        return (new BrainIntelligenceScorecard(epoch, passCount / n, s1Count / n, totalTokens / n, totalLatency / n, ece, foilFp), verdicts);
    }

    private async Task PersistBatchAsync(EpisodeVerdict[] newVerdicts, BrainIntelligenceScorecard scorecard)
    {
        var mergedVerdicts = (State.Verdicts ?? []).Concat(newVerdicts).ToArray();
        if (mergedVerdicts.Length > MaxStoredVerdicts) { mergedVerdicts = mergedVerdicts[^MaxStoredVerdicts..]; }
        var mergedCards = (State.Scorecards ?? []).Append(scorecard).ToArray();
        if (mergedCards.Length > MaxStoredScorecards) { mergedCards = mergedCards[^MaxStoredScorecards..]; }
        var next = State with { Version = State.Version + 1, Verdicts = mergedVerdicts, Scorecards = mergedCards };
        await Save(next, new TrainingGymJournaled(next.Version, "persist-batch"));
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Skipped head compilation for domain '{Domain}' during epoch {Epoch}.")]
    private static partial void CompileHeadSkipped(ILogger logger, Exception ex, string domain, int epoch);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional Graph B verdict propagation skipped for '{EpisodeId}'.")]
    private static partial void VerdictPropagationSkipped(ILogger logger, Exception ex, string episodeId);
}
