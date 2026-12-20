using DigitalBrain;
using DigitalBrain.Access;
using IntoChat.OS.Contracts.Decisions;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.SystemOne;
using IntoChat.OS.Modules.AI.SystemOne.Signals;
using IntoChat.OS.Modules.AI.Venn;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI;

[Neuron("ai.systemone")]
internal sealed partial class SystemOneNeuron(
    ILogger<SystemOneNeuron> logger,
    HttpSystemOne? client = null,
    IServiceProvider? services = null,
    IntoChat.OS.Host.Conversations.ConversationDefaults? defaults = null,
    EdgeAuthority? edgeAuthority = null,
    Resonance.BrainResonanceCoordinator? resonance = null,
    IMemoryEmbedder? embedder = null) : Neuron, ISystemOne
{
    private const int MaxSummaryChars = 2000;
    private const double LearnConfidenceThreshold = 0.6;
    internal const string VennModelName = "venn-local";
    private readonly ILogger _logger = logger;

    private IVennSystemOne Venn => Brain.Get<IVennSystemOne>(IVennSystemOne.DefaultKey(Id.Brain));

    public async Task<ConversationRouteDecision> RouteConversationAsync(ConversationRouteRequest request, CancellationToken ct = default)
    {
        var text = request.UserMessage.Trim();
        if (ConversationRoutingPolicy.TryMatchExplicitMention(text, request.AvailableAgents) is { } mention)
        {
            return mention;
        }

        var criteria = ConversationRoutingPolicy.BuildCriteria(request.AvailableAgents);
        if (await TryRouteViaDecisionGateAsync(text, criteria, ct).ConfigureAwait(true) is { } gateDecision)
        {
            return gateDecision;
        }

        var askReq = new SystemOneRequest(text, new Dictionary<string, SystemOneQuestion>(StringComparer.Ordinal)
        {
            ["route"] = new SystemOneQuestion.Choice("Route the user message to the right handler.", criteria),
        });
        var result = await Ask(askReq, ct).ConfigureAwait(true);
        if (result.Answers.TryGetValue("route", out var ans) && ans is SystemOneAnswer.Choice chosen && !string.IsNullOrWhiteSpace(chosen.Value))
        {
            return ConversationRoutingPolicy.ParseDecision(chosen.Value, chosen.Confidence, result.Model);
        }

        var defaultAgent = (defaults ?? IntoChat.OS.Host.Conversations.ConversationDefaults.Generic).DefaultAgentId;
        return new ConversationRouteDecision("DirectInoTurn", TargetAgent: defaultAgent, Confidence: 0.5, Model: result.Model);
    }

    public async Task<SystemOneResult> Ask(SystemOneRequest request, CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentNullException.ThrowIfNull(request);

        var answers = new Dictionary<string, SystemOneAnswer>(StringComparer.Ordinal);
        var abstained = new Dictionary<string, SystemOneQuestion>(StringComparer.Ordinal);
        var venn = Venn;
        var enrichedState = await EnrichStateWithResonanceAsync(request.State, ct).ConfigureAwait(true);

        if (!string.IsNullOrWhiteSpace(enrichedState))
        {
            foreach (var (key, question) in request.Questions)
            {
                var answer = await TryAnswerLocallyAsync(venn, key, enrichedState, question, ct).ConfigureAwait(true);
                if (answer is not null) { answers[key] = answer; }
                else { abstained[key] = question; }
            }
        }
        else
        {
            foreach (var (key, question) in request.Questions) { abstained[key] = question; }
        }

        var (model, inputTokens, outputTokens) = await EscalateAbstainedAsync(venn, enrichedState, answers, abstained, ct).ConfigureAwait(true);
        var result = new SystemOneResult(model, answers, inputTokens, outputTokens);
        var summary = request.State.Length <= MaxSummaryChars ? request.State : request.State[..MaxSummaryChars];
        await Publish(new SystemOneDecided(summary, result.Answers, Confidence(result)));
        return result;
    }

    private async Task<(string Model, int InputTokens, int OutputTokens)> EscalateAbstainedAsync(
        IVennSystemOne venn,
        string enrichedState,
        Dictionary<string, SystemOneAnswer> answers,
        Dictionary<string, SystemOneQuestion> abstained,
        CancellationToken ct)
    {
        if (abstained.Count == 0)
        {
            return (VennModelName, 0, 0);
        }

        using var moduleScope = edgeAuthority?.Enter(edgeAuthority.Module(AIModule.ModuleName, Id.Brain));
        var escalatedRequest = new SystemOneRequest(enrichedState, abstained);
        var escalated = client is not null && await client.IsReadyAsync(ct).ConfigureAwait(true)
            ? await client.Ask(escalatedRequest, ct).ConfigureAwait(true)
            : await LocalSystemOneEscalator.TryAskAsync(services, Id.Brain, escalatedRequest, ct, _logger).ConfigureAwait(true);

        if (escalated is null)
        {
            return (VennModelName, 0, 0);
        }

        var model = answers.Count > 0 ? $"{VennModelName}+{escalated.Model}" : escalated.Model;
        foreach (var (key, answer) in escalated.Answers)
        {
            answers[key] = answer;
            await RecordEscalationOutcomeAsync(venn, key, enrichedState, answer).ConfigureAwait(true);
        }

        return (model, escalated.InputTokens, escalated.OutputTokens);
    }

    private async Task<ConversationRouteDecision?> TryRouteViaDecisionGateAsync(string text, Dictionary<string, string?> criteria, CancellationToken ct)
    {
        if (Context.ClassOf("ai.decision-gate") is null || string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        try
        {
            var gate = await Brain.Get<IDecisionGate>().EvaluateAsync(new DecisionStimulus("ino.route", text, [.. criteria.Keys]), ct).ConfigureAwait(true);
            return !gate.Abstained && !string.IsNullOrWhiteSpace(gate.ChosenAction)
                ? ConversationRoutingPolicy.ParseDecision(gate.ChosenAction, gate.Confidence, gate.Source)
                : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            DecisionGatePreCheckSkipped(_logger, ex);
            return null;
        }
    }

    private async Task<SystemOneAnswer?> TryAnswerLocallyAsync(IVennSystemOne venn, string key, string state, SystemOneQuestion question, CancellationToken ct)
    {
        if (question is SystemOneQuestion.Choice choice && choice.Criteria.Count > 0)
        {
            if (Context.ClassOf("ai.decision-gate") is not null)
            {
                var gate = await Brain.Get<IDecisionGate>().EvaluateAsync(new DecisionStimulus(key, state, [.. choice.Criteria.Keys]), ct).ConfigureAwait(true);
                if (!gate.Abstained && !string.IsNullOrWhiteSpace(gate.ChosenAction))
                {
                    return new SystemOneAnswer.Choice(gate.ChosenAction, new Dictionary<string, double>(StringComparer.Ordinal) { [gate.ChosenAction] = gate.Confidence }, gate.Confidence);
                }
            }

            var res = await venn.ChooseForText(state, [.. choice.Criteria.Keys]).ConfigureAwait(true);
            return res.Abstained || string.IsNullOrEmpty(res.ChosenAction)
                ? null
                : new SystemOneAnswer.Choice(res.ChosenAction, NormalizeScores(res.Scores), res.Confidence);
        }

        if (question is SystemOneQuestion.Score)
        {
            var res = await venn.ScoreForText(state).ConfigureAwait(true);
            return res.Abstained ? null : new SystemOneAnswer.Score(res.PredictedScore, [], res.Confidence);
        }

        if (question is SystemOneQuestion.Noul)
        {
            var res = await venn.NoulForText(state, key).ConfigureAwait(true);
            return res.Abstained ? null : new SystemOneAnswer.Noul(res.Probability);
        }

        return null;
    }

    private async ValueTask<string> EnrichStateWithResonanceAsync(string rawState, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(rawState)) { return rawState; }
        var coord = resonance ?? services?.GetService(typeof(Resonance.BrainResonanceCoordinator)) as Resonance.BrainResonanceCoordinator;
        if (coord is null) { return rawState; }

        var mind = coord.HostFor(Id.Brain);
        if ((await mind.ArenaFor(Id.Brain).ConfigureAwait(true)).NodeCount == 0) { return rawState; }

        try
        {
            var emb = embedder ?? services?.GetService(typeof(IMemoryEmbedder)) as IMemoryEmbedder;
            var vec = emb is not null ? await emb.EmbedAsync(rawState, ct).ConfigureAwait(true) : HybridMemoryEmbedder.LocalDeterministicEmbed(rawState);
            var wave = await mind.ResonateFromSensoryInputAsync(Id.Brain, [vec], lexicalQuery: rawState, learnHebbian: false, topKSpotlight: 6, ct: ct).ConfigureAwait(true);
            if (wave.ActiveKnots.Count == 0) { return rawState; }
            var tags = string.Join(", ", wave.ActiveKnots.Take(5).Select(static n => $"{n.KnotId}({n.Activation:F2})"));
            return $"{rawState}\n[ResonantBrainContext: {tags}]";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ResonanceEnrichmentSkipped(_logger, ex);
            return rawState;
        }
    }

    private async Task RecordEscalationOutcomeAsync(IVennSystemOne venn, string domain, string state, SystemOneAnswer answer)
    {
        if (string.IsNullOrWhiteSpace(state)) { return; }
        var (action, score) = answer switch
        {
            SystemOneAnswer.Choice c when c.Confidence >= LearnConfidenceThreshold && !string.IsNullOrWhiteSpace(c.Value) => (c.Value, c.Confidence),
            SystemOneAnswer.Noul n when n.Value is >= 0.85 or <= 0.15 => (n.Value >= 0.85 ? domain : $"not:{domain}", n.Value >= 0.85 ? 1.0 : 0.9),
            _ => (null, 0.0),
        };
        if (action is null) { return; }

        await venn.LearnFromText(domain, state, action, score, autoCompile: true).ConfigureAwait(true);
        if (Context.ClassOf("ai.decision-gate") is null) { return; }
        try { await Publish(new DecisionOutcome(domain, state, action, score)).ConfigureAwait(true); }
        catch (Exception ex) when (ex is not OperationCanceledException) { GateOutcomeSkipped(_logger, ex); }
    }

    private static Dictionary<string, double> NormalizeScores(Dictionary<string, double> scores)
    {
        if (scores.Count == 0) { return []; }
        var max = scores.Values.Max();
        var exp = scores.ToDictionary(static kv => kv.Key, kv => Math.Exp((kv.Value - max) * 4.0), StringComparer.Ordinal);
        var sum = exp.Values.Sum();
        return sum <= 0 ? new Dictionary<string, double>(scores, StringComparer.Ordinal) : exp.ToDictionary(static kv => kv.Key, kv => kv.Value / sum, StringComparer.Ordinal);
    }

    private static double Confidence(SystemOneResult result)
        => result.Answers.Values.Select(static a => a switch
        {
            SystemOneAnswer.Choice c => c.Confidence,
            SystemOneAnswer.Score s => s.Confidence,
            _ => 0.0,
        }).DefaultIfEmpty(0.0).Max();

    [LoggerMessage(Level = LogLevel.Debug, Message = "SystemOneNeuron DecisionGate pre-check skipped.")]
    private static partial void DecisionGatePreCheckSkipped(ILogger logger, Exception ex);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Graph B context enrichment for SystemOneNeuron skipped.")]
    private static partial void ResonanceEnrichmentSkipped(ILogger logger, Exception ex);

    [LoggerMessage(Level = LogLevel.Debug, Message = "SystemOneNeuron DecisionGate outcome signal emission skipped.")]
    private static partial void GateOutcomeSkipped(ILogger logger, Exception ex);
}
