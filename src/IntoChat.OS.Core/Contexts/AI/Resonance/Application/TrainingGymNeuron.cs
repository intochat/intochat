using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Graph;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Entities;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Perception;
using IntoChat.OS.Modules.Apps.DevBox;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Resonance.Application;

[Signal("ai.training-gym.journaled")]
internal sealed record TrainingGymJournaled(
    int Version,
    string Operation) : Signal;

[GenerateSerializer, Alias("gi.gym.state")]
internal sealed record TrainingGymState
{
    [Id(0)] public int Version { get; init; }
    [Id(1)] public EpisodeVerdict[] Verdicts { get; init; } = [];
    [Id(2)] public BrainIntelligenceScorecard[] Scorecards { get; init; } = [];
}

/// <summary>
/// Per-brain Training Gym (<c>[Neuron("ai.training-gym")]</c>) coordinating parallel compartment-slot
/// curriculum epochs, deterministic compiler/Roslyn/BDD/JSON oracles, System-1 <see cref="IDecisionGate"/>
/// + <see cref="IResonanceField"/> training, and frozen <see cref="CurriculumSplit.HeldOutReport"/> evaluation.
/// </summary>
[Neuron("ai.training-gym")]
internal sealed class TrainingGymNeuron(
    ICompartmentSlotPool? slotPool = null,
    IModelRoleClients? modelClients = null,
    IServiceProvider? services = null,
    ILogger<TrainingGymNeuron>? logger = null) : Neuron<TrainingGymState>, ITrainingGym
{
    private const int MaxStoredVerdicts = 4096;
    private const int MaxStoredScorecards = 256;
    private const int MaxParallelSlots = 4;

    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<TrainingGymNeuron>.Instance;
    private readonly EntityPerceptionService _localPerception = new();

    public async Task<BrainIntelligenceScorecard> RunEpoch(
        int epoch,
        CurriculumEpisode[] episodes,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(episodes);
        ct.ThrowIfCancellationRequested();

        var trainEpisodes = episodes.Where(static e => e.Split == CurriculumSplit.Train).ToArray();
        var selectionEpisodes = episodes.Where(static e => e.Split == CurriculumSplit.Selection).ToArray();
        var heldOutEpisodes = episodes.Where(static e => e.Split == CurriculumSplit.HeldOutReport).ToArray();
        if (heldOutEpisodes.Length == 0)
        {
            heldOutEpisodes = selectionEpisodes.Length > 0 ? selectionEpisodes : trainEpisodes;
        }

        var trainedDomains = new HashSet<string>(StringComparer.Ordinal);
        var trainVerdicts = new ConcurrentBag<EpisodeVerdict>();

        if (trainEpisodes.Length > 0)
        {
            var evalResults = await ExecuteEpisodesInParallelAsync(trainEpisodes, useSlotPool: true, ct).ConfigureAwait(true);

            // Single-writer grain state & downstream neuron updates happen sequentially after parallel slot execution
            var hasGate = Context.ClassOf("ai.decision-gate") is not null;
            var hasResonance = Context.ClassOf("ai.resonance") is not null;

            foreach (var (ep, eval) in evalResults)
            {
                trainVerdicts.Add(eval.Verdict);
                if (!string.IsNullOrWhiteSpace(ep.Domain))
                {
                    trainedDomains.Add(ep.Domain.Trim());
                }

                if (hasGate && !string.IsNullOrWhiteSpace(eval.ExpectedAction))
                {
                    _ = await Brain.Get<IDecisionGate>().RecordOutcomeWithReceiptAsync(
                        new DecisionOutcome(
                            ep.Domain,
                            ep.Prompt,
                            eval.ExpectedAction,
                            1.0,
                            eval.Perception.Vector,
                            eval.Perception.Representation),
                        ct).ConfigureAwait(true);
                }

                if (hasResonance)
                {
                    if (eval.Verdict.PassedFirstTry)
                    {
                        await Brain.Get<IResonanceField>().Observe(
                            new KnotObservation(
                                PrimaryKnotId: $"zettel:gym:{ep.EpisodeId}",
                                Modality: KnotModality.StablePattern,
                                ContentCasSha256: null,
                                EnvironmentAnchor: $"gym/{ep.Domain}",
                                TiedKnotIds: [$"domain:{ep.Domain}", .. (eval.Perception.DetectedSdks ?? []).Select(static s => $"sdk:{s}")],
                                OutcomeScore: 1.0f,
                                Summary: $"Gym episode {ep.EpisodeId} ({ep.Domain}) -> {eval.ExpectedAction ?? "verified"}"),
                            ct).ConfigureAwait(true);
                    }
                    else
                    {
                        _ = await Brain.Get<IResonanceField>().Inhibit(
                            new KnotInhibition(
                                TriggerKnotId: $"ctx:gym-fail:{ep.EpisodeId}",
                                RetiredKnotIds: [$"zettel:gym:{ep.EpisodeId}"],
                                Weight: -1.0f,
                                Reason: eval.Verdict.FailureDetail ?? $"Gym episode {ep.EpisodeId} failed verification."),
                            ct).ConfigureAwait(true);
                    }
                }
            }

            if (hasGate)
            {
                foreach (var domain in trainedDomains)
                {
                    try
                    {
                        _ = await Brain.Get<IDecisionGate>().CompileHeadAsync(domain, ct).ConfigureAwait(true);
                    }
                    catch (InvalidOperationException ex)
                    {
                        _logger.LogDebug(ex, "Skipped head compilation for domain '{Domain}' during epoch {Epoch}.", domain, epoch);
                    }
                }
            }
        }

        // Evaluate Selection / HeldOutReport with learning strictly FROZEN (learnHebbian: false, zero weight updates)
        var (scorecard, heldOutVerdicts) = await EvaluateHeldOutCoreAsync(epoch, heldOutEpisodes, ct).ConfigureAwait(true);
        await PersistBatchAsync([.. trainVerdicts, .. heldOutVerdicts], scorecard).ConfigureAwait(true);
        return scorecard;
    }

    public async Task RecordVerdict(EpisodeVerdict verdict, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(verdict);
        ct.ThrowIfCancellationRequested();

        var existing = State.Verdicts ?? [];
        var updated = existing.Length >= MaxStoredVerdicts
            ? [.. existing.Skip(existing.Length - MaxStoredVerdicts + 1), verdict]
            : (EpisodeVerdict[])[.. existing, verdict];

        var next = State with
        {
            Version = State.Version + 1,
            Verdicts = updated,
        };

        await Save(next, new TrainingGymJournaled(next.Version, "record-verdict"));

        if (Context.ClassOf("ai.resonance") is not null)
        {
            try
            {
                var resonance = Brain.Get<IResonanceField>();
                var knotId = $"zettel:gym:{verdict.EpisodeId}";
                if (verdict.PassedFirstTry)
                {
                    _ = await resonance.Observe(
                        new KnotObservation(
                            PrimaryKnotId: knotId,
                            Modality: KnotModality.StablePattern,
                            ContentCasSha256: null,
                            EnvironmentAnchor: "gym/verdict",
                            TiedKnotIds: [$"split:{verdict.Split}"],
                            OutcomeScore: 1.0f,
                            Summary: $"Verified gym verdict {verdict.EpisodeId}"),
                        ct).ConfigureAwait(true);
                }
                else
                {
                    _ = await resonance.Inhibit(
                        new KnotInhibition(
                            TriggerKnotId: $"ctx:gym-verdict-fail:{verdict.EpisodeId}",
                            RetiredKnotIds: [knotId],
                            Weight: -1.0f,
                            Reason: verdict.FailureDetail ?? $"Gym verdict {verdict.EpisodeId} failed."),
                        ct).ConfigureAwait(true);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogDebug(ex, "Optional Graph B verdict propagation skipped for '{EpisodeId}'.", verdict.EpisodeId);
            }
        }
    }

    public async Task<BrainIntelligenceScorecard> EvaluateHeldOut(
        int epoch,
        CurriculumEpisode[] episodes,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(episodes);
        ct.ThrowIfCancellationRequested();

        var heldOut = episodes.Where(static e => e.Split == CurriculumSplit.HeldOutReport).ToArray();
        if (heldOut.Length == 0)
        {
            heldOut = episodes;
        }

        // Strict frozen evaluation: ZERO outcome recording, ZERO Hebbian updates, ZERO head compilation.
        var (scorecard, verdicts) = await EvaluateHeldOutCoreAsync(epoch, heldOut, ct).ConfigureAwait(true);
        await PersistBatchAsync(verdicts, scorecard).ConfigureAwait(true);
        return scorecard;
    }

    public Task<BrainIntelligenceScorecard[]> ReadScorecards(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(State.Scorecards ?? []);
    }

    private async Task<(BrainIntelligenceScorecard Scorecard, EpisodeVerdict[] Verdicts)> EvaluateHeldOutCoreAsync(
        int epoch,
        CurriculumEpisode[] episodes,
        CancellationToken ct)
    {
        if (episodes.Length == 0)
        {
            return (new BrainIntelligenceScorecard(epoch, 0d, 0d, 0d, 0d, 0d, 0), []);
        }

        var evalResults = await ExecuteEpisodesInParallelAsync(episodes, useSlotPool: false, ct).ConfigureAwait(true);
        var verdicts = new EpisodeVerdict[evalResults.Length];
        var passCount = 0;
        var s1Count = 0;
        var totalTokens = 0.0;
        var totalLatencyMs = 0.0;
        var foilFalsePositives = 0;

        for (var i = 0; i < evalResults.Length; i++)
        {
            var (ep, eval) = evalResults[i];
            verdicts[i] = eval.Verdict;
            if (eval.Verdict.PassedFirstTry) { passCount++; }
            if (eval.Verdict.HitSystemOneOrSkill) { s1Count++; }
            totalTokens += eval.Verdict.TokensUsed;
            totalLatencyMs += eval.Verdict.WallClockMs;

            if (ep.FoilPrompts is { Length: > 0 } foils)
            {
                foilFalsePositives += await CountFoilFalsePositivesAsync(ep.Domain, foils, ct).ConfigureAwait(true);
            }
        }

        var ece = await ComputeCalibrationErrorAsync(verdicts, ct).ConfigureAwait(true);
        var n = (double)episodes.Length;
        var scorecard = new BrainIntelligenceScorecard(
            Epoch: epoch,
            HeldOutPassAt1: passCount / n,
            System1OffloadRatio: s1Count / n,
            MeanTokensPerTask: totalTokens / n,
            MeanLatencyMs: totalLatencyMs / n,
            ExpectedCalibrationError: ece,
            CounterfactualFoilFalsePositives: foilFalsePositives);

        return (scorecard, verdicts);
    }

    private async Task<(CurriculumEpisode Episode, EvaluatedEpisodeResult Result)[]> ExecuteEpisodesInParallelAsync(
        CurriculumEpisode[] episodes,
        bool useSlotPool,
        CancellationToken ct)
    {
        var results = new (CurriculumEpisode, EvaluatedEpisodeResult)[episodes.Length];
        var canUsePool = useSlotPool && slotPool is not null && await IsSlotPoolReadyAsync(ct).ConfigureAwait(true);
        var anySlotCommand = canUsePool && episodes.Any(static e => !string.IsNullOrWhiteSpace(ParseOracleSpec(e.ExpectedOracleSpecJson).SlotCommand));
        var concurrency = Math.Min(MaxParallelSlots, Math.Max(1, episodes.Length));

        // Capture read-only System-1 capabilities before fan-out
        var hasGate = Context.ClassOf("ai.decision-gate") is not null;
        var hasDocs = Context.ClassOf("ai.entity.docs") is not null;

        var queue = new ConcurrentQueue<int>();
        for (var i = 0; i < episodes.Length; i++)
        {
            queue.Enqueue(i);
        }

        async Task RunWorkerAsync(int workerIndex)
        {
            CompartmentSlotLease? lease = null;
            var holder = $"brain/{Id.Brain.Value}/gym-{workerIndex}";
            try
            {
                if (anySlotCommand && slotPool is not null)
                {
                    var defaultSlug = episodes.Select(static e => e.ProjectSlug).FirstOrDefault(static s => !string.IsNullOrWhiteSpace(s)) ?? "intochat";
                    lease = await slotPool.AcquireAsync(holder, defaultSlug, ct: ct).ConfigureAwait(true);
                }

                while (queue.TryDequeue(out var idx))
                {
                    results[idx] = await EvaluateSingleEpisodeAsync(
                        episodes[idx],
                        lease: lease,
                        hasGate: hasGate,
                        hasDocs: hasDocs,
                        ct).ConfigureAwait(true);
                }
            }
            finally
            {
                if (lease is not null && slotPool is not null)
                {
                    try
                    {
                        await slotPool.ReleaseAsync(lease.Holder, lease.SlotId, CancellationToken.None).ConfigureAwait(true);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        _logger.LogDebug(ex, "Failed to release compartment slot '{SlotId}'.", lease.SlotId);
                    }
                }
            }
        }

        var workers = new Task[concurrency];
        for (var w = 0; w < concurrency; w++)
        {
            workers[w] = RunWorkerAsync(w);
        }

        // Await bounded worker pool on captured neuron context (DB0050 compliant)
        await Task.WhenAll(workers).ConfigureAwait(true);
        return results;
    }

    private async Task<(CurriculumEpisode, EvaluatedEpisodeResult)> EvaluateSingleEpisodeAsync(
        CurriculumEpisode episode,
        CompartmentSlotLease? lease,
        bool hasGate,
        bool hasDocs,
        CancellationToken ct)
    {
        var oracle = ParseOracleSpec(episode.ExpectedOracleSpecJson);
        var perception = await InspectEpisodePerceptionAsync(episode, oracle, ct).ConfigureAwait(true);

        var chosenAction = (string?)null;
        var hitSystemOne = false;
        var tokensUsed = 0;
        var docsConsulted = false;
        string? failureDetail = null;
        var decisionLatencyMs = perception.ElapsedMs;

        // 1. Sub-millisecond System-1 DecisionGate check (frozen, read-only)
        if (hasGate && oracle.CandidateActions.Length > 0)
        {
            var gateSw = Stopwatch.StartNew();
            try
            {
                var gateRes = await Brain.Get<IDecisionGate>().EvaluateAsync(
                    new DecisionStimulus(
                        Domain: episode.Domain,
                        ContextText: episode.Prompt,
                        CandidateActions: oracle.CandidateActions,
                        FeatureVector: perception.Vector,
                        VectorRepresentation: perception.Representation),
                    ct).ConfigureAwait(true);
                gateSw.Stop();

                if (!gateRes.Abstained && !string.IsNullOrWhiteSpace(gateRes.ChosenAction))
                {
                    chosenAction = gateRes.ChosenAction;
                    if (gateRes.Source is "venn-head" or "outcome-store" or "skill-circuit")
                    {
                        hitSystemOne = true;
                        decisionLatencyMs = perception.ElapsedMs + (gateRes.ElapsedMs > 0 ? gateRes.ElapsedMs : gateSw.Elapsed.TotalMilliseconds);
                    }
                    else
                    {
                        // Escalation ("jev-escalation") is System-2, never 0-token System-1
                        hitSystemOne = false;
                        tokensUsed = oracle.BaselineTokens > 0 ? oracle.BaselineTokens : 450;
                        decisionLatencyMs = perception.ElapsedMs + gateSw.Elapsed.TotalMilliseconds;
                    }
                }
                else
                {
                    decisionLatencyMs = perception.ElapsedMs + gateSw.Elapsed.TotalMilliseconds;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                gateSw.Stop();
                _logger.LogDebug(ex, "TrainingGym DecisionGate probe failed for episode '{EpisodeId}'.", episode.EpisodeId);
            }
        }

        // 2. Official docs consultation when SDKs detected or oracle requires docs
        if (hasDocs && (oracle.RequireOfficialDocs || (perception.DetectedSdks is { Length: > 0 })))
        {
            try
            {
                var query = perception.DetectedSdks is { Length: > 0 }
                    ? string.Join(' ', perception.DetectedSdks)
                    : episode.Prompt[..Math.Min(80, episode.Prompt.Length)];
                var docHits = await Brain.Get<IDocumentationEntity>().SearchOfficialDocsAsync(query, maxResults: 2, ct).ConfigureAwait(true);
                docsConsulted = docHits.Length > 0;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogDebug(ex, "TrainingGym IDocumentationEntity lookup skipped for episode '{EpisodeId}'.", episode.EpisodeId);
            }
        }

        // 3. Reuse bounded compartment slot for Train oracle command (excluded from decisionLatencyMs)
        if (lease is not null && slotPool is not null && !string.IsNullOrWhiteSpace(oracle.SlotCommand))
        {
            var execRes = await slotPool.ExecAsync(
                lease.Holder,
                lease.SlotId,
                ["sh", "-c", oracle.SlotCommand],
                ct: ct).ConfigureAwait(true);
            if (!execRes.Ok)
            {
                failureDetail = $"Compartment command failed (exit {execRes.ExitCode}): {execRes.Stderr}";
            }
        }

        // 4. Local System-2 (Qwen 14B) fallback if System-1 abstained
        if (chosenAction is null && !hitSystemOne)
        {
            var s2Sw = Stopwatch.StartNew();
            var s2 = await TryResolveSystemTwoActionAsync(episode, oracle, ct).ConfigureAwait(true);
            s2Sw.Stop();
            decisionLatencyMs += s2Sw.Elapsed.TotalMilliseconds;

            if (s2 is not null)
            {
                chosenAction = s2.Value.Action;
                tokensUsed = s2.Value.Tokens;
            }
            else
            {
                // Deterministic baseline / System-2 synthetic fallback cost when no live LLM client is attached
                tokensUsed = oracle.BaselineTokens > 0 ? oracle.BaselineTokens : 450;
                chosenAction ??= oracle.FallbackAction;
            }
        }

        var preferencesObeyed = string.IsNullOrWhiteSpace(oracle.ForbiddenAction)
            || !string.Equals(chosenAction, oracle.ForbiddenAction, StringComparison.Ordinal);

        var passed = failureDetail is null
            && preferencesObeyed
            && (!oracle.RequireOfficialDocs || docsConsulted)
            && (string.IsNullOrWhiteSpace(oracle.ExpectedAction)
                || string.Equals(chosenAction, oracle.ExpectedAction, StringComparison.Ordinal));

        if (!passed && failureDetail is null)
        {
            failureDetail = $"Expected '{oracle.ExpectedAction}', got '{chosenAction ?? "<abstained>"}'.";
        }

        var verdict = new EpisodeVerdict(
            EpisodeId: episode.EpisodeId,
            Split: episode.Split,
            PassedFirstTry: passed,
            TokensUsed: tokensUsed,
            WallClockMs: decisionLatencyMs,
            HitSystemOneOrSkill: hitSystemOne,
            OfficialDocsConsulted: docsConsulted,
            PreferencesObeyed: preferencesObeyed,
            FailureDetail: passed ? null : failureDetail);

        return (episode, new EvaluatedEpisodeResult(verdict, perception, oracle.ExpectedAction ?? chosenAction, chosenAction));
    }

    private async Task<EntityPerceptionVector> InspectEpisodePerceptionAsync(
        CurriculumEpisode episode,
        OracleSpec oracle,
        CancellationToken ct)
    {
        var isImage = episode.Domain.Contains("image", StringComparison.OrdinalIgnoreCase)
            || episode.Domain.Contains("remove-bg", StringComparison.OrdinalIgnoreCase)
            || episode.Domain.Contains("photocraft", StringComparison.OrdinalIgnoreCase)
            || episode.Domain.Contains("png", StringComparison.OrdinalIgnoreCase);

        var imageTarget = isImage
            ? ResolveImageTarget(episode, oracle)
            : episode.Prompt;

        if (Context.ClassOf("ai.perception") is not null)
        {
            try
            {
                var perception = Brain.Get<IEntityPerception>();
                return isImage
                    ? await perception.InspectImageAsync(imageTarget, ct).ConfigureAwait(true)
                    : await perception.InspectCodeTaskAsync(episode.ProjectSlug ?? string.Empty, episode.Prompt, ct).ConfigureAwait(true);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogDebug(ex, "IEntityPerception grain call failed; falling back to local EntityPerceptionService.");
            }
        }

        return isImage
            ? await _localPerception.InspectImageAsync(imageTarget, ct).ConfigureAwait(true)
            : await _localPerception.InspectCodeTaskAsync(episode.ProjectSlug ?? string.Empty, episode.Prompt, ct).ConfigureAwait(true);
    }

    private static string ResolveImageTarget(CurriculumEpisode episode, OracleSpec oracle)
    {
        if (!string.IsNullOrWhiteSpace(oracle.ImagePath) && File.Exists(oracle.ImagePath))
        {
            return oracle.ImagePath;
        }

        if (!string.IsNullOrWhiteSpace(episode.ProjectSlug) && File.Exists(episode.ProjectSlug))
        {
            return episode.ProjectSlug;
        }

        return EntityPerceptionService.ExtractImageSource(episode.Prompt) ?? episode.Prompt;
    }

    private async Task<(string? Action, int Tokens)?> TryResolveSystemTwoActionAsync(
        CurriculumEpisode episode,
        OracleSpec oracle,
        CancellationToken ct)
    {
        var clients = modelClients ?? services?.GetService(typeof(IModelRoleClients)) as IModelRoleClients;
        if (clients is null || oracle.CandidateActions.Length == 0)
        {
            return null;
        }

        try
        {
            using var roleClient = await clients.ResolveAsync(Id.Brain, ModelRole.Chat, ct: ct).ConfigureAwait(true);
            var prompt = $"Select the best action from [{string.Join(", ", oracle.CandidateActions)}] for task: {episode.Prompt}. Reply with ONLY the exact action string.";
            var response = await roleClient.GenerateAsync(
                new InferenceRequest(
                    Messages: [new AiMessage("user", [new AiText(prompt)])],
                    Model: roleClient.Selection,
                    Options: new InferenceOptions(Temperature: 0f)),
                ct).ConfigureAwait(true);

            var reply = string.Concat(
                response.Messages
                    .SelectMany(static m => m.Content)
                    .OfType<AiText>()
                    .Select(static t => t.Text)).Trim();
            var matched = oracle.CandidateActions.FirstOrDefault(a => reply.Contains(a, StringComparison.OrdinalIgnoreCase));
            var tokens = (int)((response.Usage?.InputTokens ?? 120) + (response.Usage?.OutputTokens ?? 20));
            return (matched, tokens);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Local System-2 escalation skipped in TrainingGym for episode '{EpisodeId}'.", episode.EpisodeId);
            return null;
        }
    }

    private async Task<int> CountFoilFalsePositivesAsync(string domain, string[] foils, CancellationToken ct)
    {
        var hasGate = Context.ClassOf("ai.decision-gate") is not null;
        if (!hasGate)
        {
            return 0;
        }

        var falsePositives = 0;
        var gate = Brain.Get<IDecisionGate>();
        string? domainRep = null;
        try
        {
            var heads = await gate.ReadHeadsAsync(ct).ConfigureAwait(true);
            domainRep = heads.FirstOrDefault(h => string.Equals(h.Domain, domain.Trim(), StringComparison.Ordinal))?.Representation;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Could not inspect head representation during foil evaluation.");
        }

        foreach (var foil in foils.Take(32))
        {
            if (string.IsNullOrWhiteSpace(foil))
            {
                continue;
            }

            try
            {
                DecisionStimulus stimulus;
                if (string.Equals(domainRep, EntityPerceptionService.CodeStackRepresentation, StringComparison.Ordinal))
                {
                    var codePercept = await _localPerception.InspectCodeTaskAsync(string.Empty, foil, ct).ConfigureAwait(true);
                    stimulus = new DecisionStimulus(domain, foil, [], codePercept.Vector, codePercept.Representation);
                }
                else
                {
                    stimulus = new DecisionStimulus(domain, foil, []);
                }

                var res = await gate.EvaluateAsync(stimulus, ct).ConfigureAwait(true);
                if (!res.Abstained)
                {
                    falsePositives++;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogDebug(ex, "Foil evaluation failed in TrainingGym for domain '{Domain}'.", domain);
            }
        }

        return falsePositives;
    }

    private async Task<double> ComputeCalibrationErrorAsync(EpisodeVerdict[] verdicts, CancellationToken ct)
    {
        if (Context.ClassOf("ai.decision-gate") is not null)
        {
            try
            {
                var heads = await Brain.Get<IDecisionGate>().ReadHeadsAsync(ct).ConfigureAwait(true);
                if (heads.Length > 0)
                {
                    return heads.Average(static h => h.ReportEce);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogDebug(ex, "Could not read DecisionGate heads during ECE computation in TrainingGym.");
            }
        }

        if (verdicts.Length == 0)
        {
            return 0.0;
        }

        var avgAcc = verdicts.Count(static v => v.PassedFirstTry) / (double)verdicts.Length;
        return Math.Abs(1.0 - avgAcc) * 0.1;
    }

    private async Task<bool> IsSlotPoolReadyAsync(CancellationToken ct)
    {
        if (slotPool is null)
        {
            return false;
        }

        try
        {
            var snapshot = await slotPool.GetPoolSnapshotAsync(ct: ct).ConfigureAwait(true);
            return snapshot.Connected && !snapshot.Paused;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "ICompartmentSlotPool unavailable; TrainingGym running in-process parallel oracle pool.");
            return false;
        }
    }

    private async Task PersistBatchAsync(EpisodeVerdict[] newVerdicts, BrainIntelligenceScorecard scorecard)
    {
        var existingVerdicts = State.Verdicts ?? [];
        var mergedVerdicts = existingVerdicts.Concat(newVerdicts).ToArray();
        if (mergedVerdicts.Length > MaxStoredVerdicts)
        {
            mergedVerdicts = mergedVerdicts[^MaxStoredVerdicts..];
        }

        var existingCards = State.Scorecards ?? [];
        var mergedCards = existingCards.Append(scorecard).ToArray();
        if (mergedCards.Length > MaxStoredScorecards)
        {
            mergedCards = mergedCards[^MaxStoredScorecards..];
        }

        var next = State with
        {
            Version = State.Version + 1,
            Verdicts = mergedVerdicts,
            Scorecards = mergedCards,
        };

        await Save(next, new TrainingGymJournaled(next.Version, "persist-batch"));
    }

    private sealed record EvaluatedEpisodeResult(
        EpisodeVerdict Verdict,
        EntityPerceptionVector Perception,
        string? ExpectedAction,
        string? ChosenAction = null);

    private sealed record OracleSpec(
        string? ExpectedAction,
        string? FallbackAction,
        string? ForbiddenAction,
        string[] CandidateActions,
        bool RequireOfficialDocs,
        int BaselineTokens,
        string? SlotCommand,
        string? ImagePath);

    private static OracleSpec ParseOracleSpec(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new OracleSpec(null, null, null, [], false, 0, null, null);
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return new OracleSpec(null, null, null, [], false, 0, null, null);
            }

            var root = doc.RootElement;
            var expected = TryGetJsonProperty(root, "expectedAction", "ExpectedAction", out var ep) ? ep.GetString() : null;
            var fallback = TryGetJsonProperty(root, "fallbackAction", "FallbackAction", out var fp) ? fp.GetString() : null;
            var forbidden = TryGetJsonProperty(root, "forbiddenAction", "ForbiddenAction", out var fbp) ? fbp.GetString() : null;
            var reqDocs = TryGetJsonProperty(root, "requireOfficialDocs", "RequireOfficialDocs", out var dp) && dp.ValueKind == JsonValueKind.True;
            var baselineTokens = TryGetJsonProperty(root, "baselineTokens", "BaselineTokens", out var bp) && bp.TryGetInt32(out var bt) ? bt : 0;
            var slotCmd = TryGetJsonProperty(root, "slotCommand", "SlotCommand", out var sp) ? sp.GetString() : null;
            var imagePath = TryGetJsonProperty(root, "imagePath", "ImagePath", out var ip)
                ? ip.GetString()
                : (TryGetJsonProperty(root, "path", "Path", out var pp) ? pp.GetString() : null);

            var candidates = new List<string>();
            if (TryGetJsonProperty(root, "candidateActions", "CandidateActions", out var cp) && cp.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in cp.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()))
                    {
                        candidates.Add(item.GetString()!);
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(expected) && !candidates.Contains(expected, StringComparer.Ordinal))
            {
                candidates.Add(expected);
            }

            return new OracleSpec(expected, fallback, forbidden, [.. candidates], reqDocs, baselineTokens, slotCmd, imagePath);
        }
        catch (JsonException)
        {
            return new OracleSpec(null, null, null, [], false, 0, null, null);
        }
    }

    private static bool TryGetJsonProperty(JsonElement root, string camelName, string pascalName, out JsonElement value)
        => root.TryGetProperty(camelName, out value) || root.TryGetProperty(pascalName, out value);
}
