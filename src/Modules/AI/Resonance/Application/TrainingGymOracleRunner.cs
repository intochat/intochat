using System.Diagnostics;
using DigitalBrain;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Entities;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Perception;
using IntoChat.OS.Modules.Apps.DevBox;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Resonance.Application;

internal static partial class TrainingGymOracleRunner
{
    public static async Task<(CurriculumEpisode Episode, EvaluatedEpisodeResult Result)> EvaluateEpisodeAsync(
        CurriculumEpisode episode, CompartmentSlotLease? lease, bool hasGate, bool hasDocs, bool hasPerception,
        IBrain brain, BrainId brainId, ICompartmentSlotPool? slotPool, IModelRoleClients? clients,
        EntityPerceptionService localPerception, ILogger logger, CancellationToken ct)
    {
        var oracle = TrainingGymSpecParser.Parse(episode.ExpectedOracleSpecJson);
        var perception = await InspectPerceptionAsync(episode, oracle, hasPerception, brain, localPerception, logger, ct).ConfigureAwait(true);

        var (chosen, hitS1, tokens, decisionMs) = await TryEvaluateGateAsync(episode, oracle, perception, hasGate, brain, logger, ct).ConfigureAwait(true);
        var docsConsulted = await TryConsultDocsAsync(episode, oracle, perception, hasDocs, brain, logger, ct).ConfigureAwait(true);
        var failureDetail = await TryRunCompartmentOracleAsync(lease, slotPool, oracle, ct).ConfigureAwait(true);

        if (chosen is null && !hitS1)
        {
            var s2 = await TryResolveSystemTwoAsync(episode, oracle, brainId, clients, logger, ct).ConfigureAwait(true);
            decisionMs += s2.ElapsedMs;
            chosen = s2.Action ?? oracle.FallbackAction;
            tokens = s2.Action is not null ? s2.Tokens : (oracle.BaselineTokens > 0 ? oracle.BaselineTokens : 450);
        }

        var prefsOk = string.IsNullOrWhiteSpace(oracle.ForbiddenAction) || !string.Equals(chosen, oracle.ForbiddenAction, StringComparison.Ordinal);
        var passed = failureDetail is null && prefsOk && (!oracle.RequireOfficialDocs || docsConsulted)
            && (string.IsNullOrWhiteSpace(oracle.ExpectedAction) || string.Equals(chosen, oracle.ExpectedAction, StringComparison.Ordinal));
        failureDetail ??= passed ? null : $"Expected '{oracle.ExpectedAction}', got '{chosen ?? "<abstained>"}'.";

        var verdict = new EpisodeVerdict(episode.EpisodeId, episode.Split, passed, tokens, decisionMs, hitS1, docsConsulted, prefsOk, passed ? null : failureDetail);
        return (episode, new EvaluatedEpisodeResult(verdict, perception, oracle.ExpectedAction ?? chosen, chosen));
    }

    private static async Task<EntityPerceptionVector> InspectPerceptionAsync(
        CurriculumEpisode episode, OracleSpec oracle, bool hasPerception, IBrain brain, EntityPerceptionService localPerception, ILogger logger, CancellationToken ct)
    {
        var isImage = episode.Domain.Contains("image", StringComparison.OrdinalIgnoreCase)
            || episode.Domain.Contains("remove-bg", StringComparison.OrdinalIgnoreCase)
            || episode.Domain.Contains("photocraft", StringComparison.OrdinalIgnoreCase)
            || episode.Domain.Contains("png", StringComparison.OrdinalIgnoreCase);
        var target = isImage ? TrainingGymSpecParser.ResolveImageTarget(episode, oracle) : episode.Prompt;

        if (hasPerception)
        {
            try
            {
                var grain = brain.Get<IEntityPerception>();
                return isImage
                    ? await grain.InspectImageAsync(target, ct).ConfigureAwait(true)
                    : await grain.InspectCodeTaskAsync(episode.ProjectSlug ?? string.Empty, episode.Prompt, ct).ConfigureAwait(true);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                PerceptionFallback(logger, ex);
            }
        }

        return isImage
            ? await localPerception.InspectImageAsync(target, ct).ConfigureAwait(true)
            : await localPerception.InspectCodeTaskAsync(episode.ProjectSlug ?? string.Empty, episode.Prompt, ct).ConfigureAwait(true);
    }

    private static async Task<(string? Chosen, bool HitS1, int Tokens, double ElapsedMs)> TryEvaluateGateAsync(
        CurriculumEpisode episode, OracleSpec oracle, EntityPerceptionVector perception, bool hasGate, IBrain brain, ILogger logger, CancellationToken ct)
    {
        if (!hasGate || oracle.CandidateActions.Length == 0) { return (null, false, 0, perception.ElapsedMs); }
        var sw = Stopwatch.StartNew();
        try
        {
            var gate = brain.Get<IDecisionGate>();
            var useVec = await ShouldUsePerceptionVectorAsync(gate, episode.Domain, perception.Representation, ct).ConfigureAwait(true);
            var stimulus = useVec
                ? new DecisionStimulus(episode.Domain, episode.Prompt, oracle.CandidateActions, perception.Vector, perception.Representation)
                : new DecisionStimulus(episode.Domain, episode.Prompt, oracle.CandidateActions);
            var res = await gate.EvaluateAsync(stimulus, ct).ConfigureAwait(true);
            sw.Stop();
            if (res.Abstained || string.IsNullOrWhiteSpace(res.ChosenAction)) { return (null, false, 0, perception.ElapsedMs + sw.Elapsed.TotalMilliseconds); }
            if (res.Source is "venn-head" or "outcome-store" or "skill-circuit")
            {
                return (res.ChosenAction, true, 0, perception.ElapsedMs + (res.ElapsedMs > 0 ? res.ElapsedMs : sw.Elapsed.TotalMilliseconds));
            }

            return (res.ChosenAction, false, oracle.BaselineTokens > 0 ? oracle.BaselineTokens : 450, perception.ElapsedMs + sw.Elapsed.TotalMilliseconds);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            sw.Stop();
            GateProbeFailed(logger, ex, episode.EpisodeId);
            return (null, false, 0, perception.ElapsedMs);
        }
    }

    private static async Task<bool> ShouldUsePerceptionVectorAsync(
        IDecisionGate gate, string domain, string perceptionRep, CancellationToken ct)
    {
        var heads = await gate.ReadHeadsAsync(ct).ConfigureAwait(true);
        var match = heads.FirstOrDefault(h =>
            string.Equals(h.Domain, domain, StringComparison.OrdinalIgnoreCase)
            || string.Equals(h.OwnerSkillId, domain, StringComparison.OrdinalIgnoreCase));
        if (match is null || string.IsNullOrWhiteSpace(match.Representation)) { return true; }
        return string.Equals(match.Representation, perceptionRep, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<bool> TryConsultDocsAsync(CurriculumEpisode episode, OracleSpec oracle, EntityPerceptionVector perception, bool hasDocs, IBrain brain, ILogger logger, CancellationToken ct)
    {
        if (!hasDocs || (!oracle.RequireOfficialDocs && perception.DetectedSdks is not { Length: > 0 })) { return false; }
        try
        {
            var query = perception.DetectedSdks is { Length: > 0 } ? string.Join(' ', perception.DetectedSdks) : episode.Prompt[..Math.Min(80, episode.Prompt.Length)];
            return (await brain.Get<IDocumentationEntity>().SearchOfficialDocsAsync(query, maxResults: 2, ct).ConfigureAwait(true)).Length > 0;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            DocsLookupSkipped(logger, ex, episode.EpisodeId);
            return false;
        }
    }

    private static async Task<string?> TryRunCompartmentOracleAsync(CompartmentSlotLease? lease, ICompartmentSlotPool? slotPool, OracleSpec oracle, CancellationToken ct)
    {
        if (lease is null || slotPool is null || string.IsNullOrWhiteSpace(oracle.SlotCommand)) { return null; }
        var execRes = await slotPool.ExecAsync(lease.Holder, lease.SlotId, ["sh", "-c", oracle.SlotCommand], ct: ct).ConfigureAwait(true);
        return execRes.Ok ? null : $"Compartment command failed (exit {execRes.ExitCode}): {execRes.Stderr}";
    }

    private static async Task<(string? Action, int Tokens, double ElapsedMs)> TryResolveSystemTwoAsync(
        CurriculumEpisode episode, OracleSpec oracle, BrainId brainId, IModelRoleClients? clients, ILogger logger, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        if (clients is null || oracle.CandidateActions.Length == 0) { sw.Stop(); return (null, 0, sw.Elapsed.TotalMilliseconds); }
        try
        {
            using var roleClient = await clients.ResolveAsync(brainId, ModelRole.Chat, ct: ct).ConfigureAwait(true);
            var prompt = $"Select the best action from [{string.Join(", ", oracle.CandidateActions)}] for task: {episode.Prompt}. Reply with ONLY the exact action string.";
            var response = await roleClient.GenerateAsync(new InferenceRequest([new AiMessage("user", [new AiText(prompt)])], roleClient.Selection, new InferenceOptions(Temperature: 0f)), ct).ConfigureAwait(true);
            sw.Stop();
            var reply = string.Concat(response.Messages.SelectMany(static m => m.Content).OfType<AiText>().Select(static t => t.Text)).Trim();
            var matched = oracle.CandidateActions.FirstOrDefault(a => reply.Contains(a, StringComparison.OrdinalIgnoreCase));
            var tokens = (int)((response.Usage?.InputTokens ?? 120) + (response.Usage?.OutputTokens ?? 20));
            return (matched, tokens, sw.Elapsed.TotalMilliseconds);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            sw.Stop();
            SystemTwoSkipped(logger, ex, episode.EpisodeId);
            return (null, 0, sw.Elapsed.TotalMilliseconds);
        }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "IEntityPerception grain call failed; falling back to local EntityPerceptionService.")]
    private static partial void PerceptionFallback(ILogger logger, Exception ex);

    [LoggerMessage(Level = LogLevel.Debug, Message = "TrainingGym DecisionGate probe failed for episode '{EpisodeId}'.")]
    private static partial void GateProbeFailed(ILogger logger, Exception ex, string episodeId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "TrainingGym IDocumentationEntity lookup skipped for episode '{EpisodeId}'.")]
    private static partial void DocsLookupSkipped(ILogger logger, Exception ex, string episodeId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Local System-2 escalation skipped in TrainingGym for episode '{EpisodeId}'.")]
    private static partial void SystemTwoSkipped(ILogger logger, Exception ex, string episodeId);
}
