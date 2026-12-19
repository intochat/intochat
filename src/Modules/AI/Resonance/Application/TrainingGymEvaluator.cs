using System.Collections.Concurrent;
using DigitalBrain;
using DigitalBrain.Graph;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Perception;
using IntoChat.OS.Modules.Apps.DevBox;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Resonance.Application;

internal static partial class TrainingGymEvaluator
{
    private const int MaxParallelSlots = 4;

    public static async Task<(CurriculumEpisode Episode, EvaluatedEpisodeResult Result)[]> ExecuteEpisodesInParallelAsync(
        CurriculumEpisode[] episodes,
        bool useSlotPool,
        ICompartmentSlotPool? slotPool,
        IModelRoleClients? clients,
        IBrain brain,
        INeuronContext context,
        BrainId brainId,
        EntityPerceptionService localPerception,
        ILogger logger,
        CancellationToken ct)
    {
        var results = new (CurriculumEpisode, EvaluatedEpisodeResult)[episodes.Length];
        var canUsePool = useSlotPool && slotPool is not null && await IsSlotPoolReadyAsync(slotPool, logger, ct).ConfigureAwait(false);
        var anySlotCommand = canUsePool && episodes.Any(static e => !string.IsNullOrWhiteSpace(TrainingGymSpecParser.Parse(e.ExpectedOracleSpecJson).SlotCommand));
        var concurrency = Math.Min(MaxParallelSlots, Math.Max(1, episodes.Length));
        bool hasGate = context.ClassOf("ai.decision-gate") is not null, hasDocs = context.ClassOf("ai.entity.docs") is not null, hasPerc = context.ClassOf("ai.perception") is not null;

        var queue = new ConcurrentQueue<int>();
        for (var i = 0; i < episodes.Length; i++) { queue.Enqueue(i); }
        var workers = Enumerable.Range(0, concurrency).Select(w => RunWorkerAsync(w, queue, results, episodes, anySlotCommand, hasGate, hasDocs, hasPerc, brain, brainId, slotPool, clients, localPerception, logger, ct)).ToArray();
        await Task.WhenAll(workers).ConfigureAwait(false);
        return results;
    }

    public static async Task<int> CountFoilFalsePositivesAsync(
        IBrain brain, INeuronContext context, EntityPerceptionService localPerception, string domain, string[] foils, ILogger logger, CancellationToken ct)
    {
        if (context.ClassOf("ai.decision-gate") is null) { return 0; }
        var gate = brain.Get<IDecisionGate>();
        string? domainRep = null;
        try { domainRep = (await gate.ReadHeadsAsync(ct).ConfigureAwait(false)).FirstOrDefault(h => string.Equals(h.Domain, domain.Trim(), StringComparison.Ordinal))?.Representation; }
        catch (Exception ex) when (ex is not OperationCanceledException) { FoilHeadReadSkipped(logger, ex); }

        var fp = 0;
        foreach (var foil in foils.Take(32).Where(static f => !string.IsNullOrWhiteSpace(f)))
        {
            try
            {
                var stimulus = string.Equals(domainRep, EntityPerceptionService.CodeStackRepresentation, StringComparison.Ordinal)
                    ? await BuildCodeFoilStimulusAsync(localPerception, domain, foil, ct).ConfigureAwait(false)
                    : new DecisionStimulus(domain, foil, []);
                if (!(await gate.EvaluateAsync(stimulus, ct).ConfigureAwait(false)).Abstained) { fp++; }
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { FoilEvalSkipped(logger, ex, domain); }
        }

        return fp;
    }

    public static async Task<double> ComputeCalibrationErrorAsync(IBrain brain, INeuronContext context, EpisodeVerdict[] verdicts, ILogger logger, CancellationToken ct)
    {
        if (context.ClassOf("ai.decision-gate") is not null)
        {
            try
            {
                var heads = await brain.Get<IDecisionGate>().ReadHeadsAsync(ct).ConfigureAwait(false);
                if (heads.Length > 0) { return heads.Average(static h => h.ReportEce); }
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { CalibrationReadSkipped(logger, ex); }
        }

        return verdicts.Length == 0 ? 0.0 : Math.Abs(1.0 - (verdicts.Count(static v => v.PassedFirstTry) / (double)verdicts.Length)) * 0.1;
    }

    private static async Task RunWorkerAsync(
        int workerIndex, ConcurrentQueue<int> queue, (CurriculumEpisode, EvaluatedEpisodeResult)[] results, CurriculumEpisode[] episodes,
        bool anySlotCommand, bool hasGate, bool hasDocs, bool hasPerc, IBrain brain, BrainId brainId, ICompartmentSlotPool? slotPool,
        IModelRoleClients? clients, EntityPerceptionService localPerception, ILogger logger, CancellationToken ct)
    {
        CompartmentSlotLease? lease = null;
        try
        {
            if (anySlotCommand && slotPool is not null)
            {
                var slug = episodes.Select(static e => e.ProjectSlug).FirstOrDefault(static s => !string.IsNullOrWhiteSpace(s)) ?? "intochat";
                lease = await slotPool.AcquireAsync($"brain/{brainId.Value}/gym-{workerIndex}", slug, ct: ct).ConfigureAwait(false);
            }

            while (queue.TryDequeue(out var idx))
            {
                results[idx] = await TrainingGymOracleRunner.EvaluateEpisodeAsync(episodes[idx], lease, hasGate, hasDocs, hasPerc, brain, brainId, slotPool, clients, localPerception, logger, ct).ConfigureAwait(false);
            }
        }
        finally
        {
            if (lease is not null && slotPool is not null)
            {
                try { await slotPool.ReleaseAsync(lease.Holder, lease.SlotId, CancellationToken.None).ConfigureAwait(false); }
                catch (Exception ex) when (ex is not OperationCanceledException) { SlotReleaseFailed(logger, ex, lease.SlotId); }
            }
        }
    }

    private static async Task<DecisionStimulus> BuildCodeFoilStimulusAsync(EntityPerceptionService localPerception, string domain, string foil, CancellationToken ct)
    {
        var p = await localPerception.InspectCodeTaskAsync(string.Empty, foil, ct).ConfigureAwait(false);
        return new DecisionStimulus(domain, foil, [], p.Vector, p.Representation);
    }

    private static async Task<bool> IsSlotPoolReadyAsync(ICompartmentSlotPool slotPool, ILogger logger, CancellationToken ct)
    {
        try { var s = await slotPool.GetPoolSnapshotAsync(ct: ct).ConfigureAwait(false); return s.Connected && !s.Paused; }
        catch (Exception ex) when (ex is not OperationCanceledException) { SlotPoolUnavailable(logger, ex); return false; }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Failed to release compartment slot '{SlotId}'.")]
    private static partial void SlotReleaseFailed(ILogger logger, Exception ex, string slotId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Could not inspect head representation during foil evaluation.")]
    private static partial void FoilHeadReadSkipped(ILogger logger, Exception ex);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Foil evaluation failed in TrainingGym for domain '{Domain}'.")]
    private static partial void FoilEvalSkipped(ILogger logger, Exception ex, string domain);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Could not read DecisionGate heads during ECE computation in TrainingGym.")]
    private static partial void CalibrationReadSkipped(ILogger logger, Exception ex);

    [LoggerMessage(Level = LogLevel.Debug, Message = "ICompartmentSlotPool unavailable; TrainingGym running in-process parallel oracle pool.")]
    private static partial void SlotPoolUnavailable(ILogger logger, Exception ex);
}
