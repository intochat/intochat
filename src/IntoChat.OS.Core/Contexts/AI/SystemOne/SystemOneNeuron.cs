using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.SystemOne;
using IntoChat.OS.Modules.AI.SystemOne.Signals;
using IntoChat.OS.Modules.AI.Venn;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI;

// Day-1 System One: tries in-process VENN (<1ms, 0 VRAM) first, escalates only abstained
// questions to hosted TypeSafe (if configured) or the brain's local System 2 chat model,
// and feeds high-confidence escalations back into VENN so recurring decisions self-accelerate.
[Neuron("ai.systemone")]
internal sealed class SystemOneNeuron(
    HttpSystemOne? client = null,
    IServiceProvider? services = null,
    IntoChat.OS.Host.Conversations.ConversationDefaults? defaults = null,
    EdgeAuthority? edgeAuthority = null,
    Resonance.BrainResonanceCoordinator? resonance = null,
    Memory.IMemoryEmbedder? embedder = null,
    ILogger<SystemOneNeuron>? logger = null) : DigitalBrain.Neurons.Neuron, ISystemOne
{
    private const int MaxSummaryChars = 2000;
    private const double LearnConfidenceThreshold = 0.6;
    internal const string VennModelName = "venn-local";
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<SystemOneNeuron>.Instance;

    private IVennSystemOne Venn => Brain.Get<IVennSystemOne>(IVennSystemOne.DefaultKey(Id.Brain));

    public async Task<ConversationRouteDecision> RouteConversationAsync(ConversationRouteRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var text = request.UserMessage.Trim();

        // 1. Deterministic <1ms @mention routing when explicitly addressed.
        if (text.StartsWith('@') && request.AvailableAgents is { Length: > 0 })
        {
            var token = text[1..].Split([' ', '\t', '\r', '\n', ':', ','], 2, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(token))
            {
                var match = request.AvailableAgents.FirstOrDefault(a => string.Equals(a, token, StringComparison.OrdinalIgnoreCase));
                if (match is not null)
                {
                    return new ConversationRouteDecision("TargetAgent", TargetAgent: match, Confidence: 1.0, Model: "deterministic-mention");
                }
            }
        }

        // 2. Fast System-1 classification (VENN <1ms -> Jev -> local fallback).
        var criteria = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["DirectInoTurn"] = "General conversation or task for the default assistant",
            ["StandingOwnerRule"] = "Owner states a standing rule or preference to remember",
        };
        if (request.AvailableAgents is { Length: > 0 })
        {
            foreach (var agent in request.AvailableAgents)
            {
                criteria[$"TargetAgent:{agent}"] = $"Route directly to specialist agent {agent}";
            }
        }

        // Fast unified DecisionGate (<0.5ms Venn head -> outcome store -> Jev) when registered.
        if (Context.ClassOf("ai.decision-gate") is not null && !string.IsNullOrWhiteSpace(text))
        {
            try
            {
                var gateResult = await Brain.Get<IDecisionGate>().EvaluateAsync(
                    new DecisionStimulus("ino.route", text, [.. criteria.Keys]),
                    ct).ConfigureAwait(true);
                if (!gateResult.Abstained && !string.IsNullOrWhiteSpace(gateResult.ChosenAction))
                {
                    if (gateResult.ChosenAction.StartsWith("TargetAgent:", StringComparison.OrdinalIgnoreCase))
                    {
                        return new ConversationRouteDecision(
                            "TargetAgent",
                            TargetAgent: gateResult.ChosenAction["TargetAgent:".Length..],
                            Confidence: gateResult.Confidence,
                            Model: gateResult.Source);
                    }

                    return new ConversationRouteDecision(
                        gateResult.ChosenAction,
                        TargetAgent: null,
                        Confidence: gateResult.Confidence,
                        Model: gateResult.Source);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogDebug(ex, "SystemOneNeuron DecisionGate pre-check skipped.");
            }
        }

        var result = await Ask(new SystemOneRequest(
            State: text,
            Questions: new Dictionary<string, SystemOneQuestion>(StringComparer.Ordinal)
            {
                ["route"] = new SystemOneQuestion.Choice("Route the user message to the right handler.", criteria),
            }), ct).ConfigureAwait(true);

        if (result.Answers.TryGetValue("route", out var answer) && answer is SystemOneAnswer.Choice chosen && !string.IsNullOrWhiteSpace(chosen.Value))
        {
            var label = chosen.Value;
            if (label.StartsWith("TargetAgent:", StringComparison.OrdinalIgnoreCase))
            {
                return new ConversationRouteDecision("TargetAgent", TargetAgent: label["TargetAgent:".Length..], Confidence: chosen.Confidence, Model: result.Model);
            }
            return new ConversationRouteDecision(label, TargetAgent: null, Confidence: chosen.Confidence, Model: result.Model);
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

        // Enrich closed-world decision state with active 3-hop Graph B personal context when available
        var enrichedState = await EnrichStateWithResonanceAsync(request.State, ct).ConfigureAwait(true);

        // 1. Fast path: in-process VENN (<1ms, zero external dependencies).
        if (!string.IsNullOrWhiteSpace(enrichedState))
        {
            foreach (var (key, question) in request.Questions)
            {
                var answer = await TryAnswerWithVennAsync(venn, key, enrichedState, question).ConfigureAwait(true);
                if (answer is not null)
                {
                    answers[key] = answer;
                }
                else
                {
                    abstained[key] = question;
                }
            }
        }
        else
        {
            foreach (var (key, question) in request.Questions)
            {
                abstained[key] = question;
            }
        }

        var model = VennModelName;
        var inputTokens = 0;
        var outputTokens = 0;

        // 2. Escalate only abstained questions (hosted TypeSafe if ready, else local LocalJev / Fast device or System 2 model).
        if (abstained.Count > 0)
        {
            using var moduleScope = edgeAuthority?.Enter(edgeAuthority.Module(AIModule.ModuleName, Id.Brain));
            var escalatedRequest = request with { State = enrichedState, Questions = abstained };
            var escalated = client is not null && await client.IsReadyAsync(ct).ConfigureAwait(true)
                ? await client.Ask(escalatedRequest, ct).ConfigureAwait(true)
                : await LocalSystemOneEscalator.TryAskAsync(services, Id.Brain, escalatedRequest, ct, _logger).ConfigureAwait(true);

            if (escalated is not null)
            {
                model = answers.Count > 0 ? $"{VennModelName}+{escalated.Model}" : escalated.Model;
                inputTokens = escalated.InputTokens;
                outputTokens = escalated.OutputTokens;

                foreach (var (key, answer) in escalated.Answers)
                {
                    answers[key] = answer;
                    await LearnFromEscalationAsync(venn, key, enrichedState, answer).ConfigureAwait(true);
                    await RecordGateOutcomeFromEscalationAsync(key, enrichedState, answer).ConfigureAwait(true);
                }
            }
        }

        var result = new SystemOneResult(model, answers, inputTokens, outputTokens);
        var summary = request.State.Length <= MaxSummaryChars ? request.State : request.State[..MaxSummaryChars];
        await Publish(new SystemOneDecided(summary, result.Answers, Confidence(result)));
        return result;
    }

    private static async Task<SystemOneAnswer?> TryAnswerWithVennAsync(
        IVennSystemOne venn,
        string key,
        string state,
        SystemOneQuestion question)
    {
        switch (question)
        {
            case SystemOneQuestion.Choice choice when choice.Criteria.Count > 0:
                {
                    var candidates = choice.Criteria.Keys.ToArray();
                    var res = await venn.ChooseForText(state, candidates).ConfigureAwait(true);
                    if (res.Abstained || string.IsNullOrEmpty(res.ChosenAction))
                    {
                        return null;
                    }
                    return new SystemOneAnswer.Choice(res.ChosenAction, NormalizeScores(res.Scores), res.Confidence);
                }
            case SystemOneQuestion.Score:
                {
                    var res = await venn.ScoreForText(state).ConfigureAwait(true);
                    if (res.Abstained)
                    {
                        return null;
                    }
                    return new SystemOneAnswer.Score(res.PredictedScore, [], res.Confidence);
                }
            case SystemOneQuestion.Noul:
                {
                    var res = await venn.NoulForText(state, key).ConfigureAwait(true);
                    if (res.Abstained)
                    {
                        return null;
                    }
                    return new SystemOneAnswer.Noul(res.Probability);
                }
            default:
                return null;
        }
    }

    private async ValueTask<string> EnrichStateWithResonanceAsync(string rawState, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(rawState))
        {
            return rawState;
        }

        var coord = resonance ?? services?.GetService(typeof(Resonance.BrainResonanceCoordinator)) as Resonance.BrainResonanceCoordinator;
        if (coord is null)
        {
            return rawState;
        }

        var mind = coord.HostFor(Id.Brain);
        if ((await mind.ArenaFor(Id.Brain).ConfigureAwait(true)).NodeCount == 0)
        {
            return rawState;
        }

        try
        {
            var emb = embedder ?? services?.GetService(typeof(Memory.IMemoryEmbedder)) as Memory.IMemoryEmbedder;
            var vec = emb is not null
                ? await emb.EmbedAsync(rawState, ct).ConfigureAwait(true)
                : Memory.HybridMemoryEmbedder.LocalDeterministicEmbed(rawState);
            var wave = await mind.ResonateFromSensoryInputAsync(
                Id.Brain,
                [vec],
                lexicalQuery: rawState,
                learnHebbian: false,
                topKSpotlight: 6,
                ct: ct).ConfigureAwait(true);
            if (wave.ActiveKnots.Count == 0)
            {
                return rawState;
            }

            var contextTags = string.Join(", ", wave.ActiveKnots.Take(5).Select(static n => $"{n.KnotId}({n.Activation:F2})"));
            return $"{rawState}\n[ResonantBrainContext: {contextTags}]";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Graph B context enrichment for SystemOneNeuron skipped.");
            return rawState;
        }
    }

    private static async Task LearnFromEscalationAsync(
        IVennSystemOne venn,
        string domain,
        string state,
        SystemOneAnswer answer)
    {
        if (string.IsNullOrWhiteSpace(state))
        {
            return;
        }

        switch (answer)
        {
            case SystemOneAnswer.Choice choice when choice.Confidence >= LearnConfidenceThreshold && !string.IsNullOrWhiteSpace(choice.Value):
                await venn.LearnFromText(domain, state, choice.Value, choice.Confidence, autoCompile: true).ConfigureAwait(true);
                break;
            case SystemOneAnswer.Noul noul when noul.Value is >= 0.85 or <= 0.15:
                var action = noul.Value >= 0.85 ? domain : $"not:{domain}";
                await venn.LearnFromText(domain, state, action, noul.Value >= 0.85 ? 1.0 : 0.9, autoCompile: true).ConfigureAwait(true);
                break;
        }
    }

    private async Task RecordGateOutcomeFromEscalationAsync(
        string domain,
        string state,
        SystemOneAnswer answer)
    {
        if (string.IsNullOrWhiteSpace(state) || Context.ClassOf("ai.decision-gate") is null)
        {
            return;
        }

        try
        {
            // Publish asynchronously rather than invoking IDecisionGate synchronously to prevent
            // Orleans non-reentrant activation deadlocks when DecisionGateNeuron escalates to SystemOne.
            switch (answer)
            {
                case SystemOneAnswer.Choice choice when choice.Confidence >= LearnConfidenceThreshold && !string.IsNullOrWhiteSpace(choice.Value):
                    await Publish(new DecisionOutcome(domain, state, choice.Value, choice.Confidence)).ConfigureAwait(true);
                    break;
                case SystemOneAnswer.Noul noul when noul.Value is >= 0.85 or <= 0.15:
                    var action = noul.Value >= 0.85 ? domain : $"not:{domain}";
                    await Publish(new DecisionOutcome(domain, state, action, noul.Value >= 0.85 ? 1.0 : 0.9)).ConfigureAwait(true);
                    break;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "SystemOneNeuron DecisionGate outcome signal emission skipped.");
        }
    }

    private static Dictionary<string, double> NormalizeScores(Dictionary<string, double> scores)
    {
        if (scores.Count == 0)
        {
            return [];
        }
        var max = scores.Values.Max();
        var exp = new Dictionary<string, double>(scores.Count, StringComparer.Ordinal);
        var sum = 0.0;
        foreach (var (k, v) in scores)
        {
            var e = Math.Exp((v - max) * 4.0);
            exp[k] = e;
            sum += e;
        }
        if (sum <= 0)
        {
            return new Dictionary<string, double>(scores, StringComparer.Ordinal);
        }
        var probs = new Dictionary<string, double>(scores.Count, StringComparer.Ordinal);
        foreach (var (k, e) in exp)
        {
            probs[k] = e / sum;
        }
        return probs;
    }

    private static double Confidence(SystemOneResult result)
    {
        var best = 0.0;
        foreach (var answer in result.Answers.Values)
        {
            var confidence = answer switch
            {
                SystemOneAnswer.Choice choice => choice.Confidence,
                SystemOneAnswer.Score score => score.Confidence,
                _ => 0.0,
            };
            if (confidence > best) { best = confidence; }
        }
        return best;
    }
}
