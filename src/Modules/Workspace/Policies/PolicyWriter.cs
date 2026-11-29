using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Limits;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps;

internal sealed class PolicyWriter(
    IPolicyModel model,
    INeuronProxies brain,
    TimeProvider clock,
    ILogger<PolicyWriter> logger)
{
    public const int MaxRetries = 1;
    public const int MaxRequestLength = 1000;

    /// <summary>The most characters of a refusal reason shown to the person; longer or multi-line text is cut here.</summary>
    public const int MaxReasonLength = 200;

    /// <summary>How long the model may take to answer, its correction included, before the sentence is refused.</summary>
    public static readonly TimeSpan ModelBudget = TimeSpan.FromSeconds(60);

    public async Task<ProposalOutcome> Write(string brainId, string sentence, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        ArgumentException.ThrowIfNullOrWhiteSpace(sentence);
        if (sentence.Length > MaxRequestLength)
        {
            throw new ArgumentException($"Describe the promise in at most {MaxRequestLength} characters.", nameof(sentence));
        }

        var policies = brain.Get<IPolicies>(NeuronId.Parse(IPolicies.Key(brainId)));
        var actions = await policies.Actions(ct);
        ActionDescriptor? declared = null;
        PolicyRule? rule = null;
        PolicyDraft draft;
        try
        {
            using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
            budget.CancelAfter(ModelBudget);
            var descriptor = await model.Describe(brainId, budget.Token);
            draft = await ModelReply.Ask((request, token) => model.Generate(brainId, request, token), descriptor,
                [new AiMessage("system", [new AiText(PolicyPrompts.System)]), new AiMessage("user", [new AiText(PolicyPrompts.Author(actions, sentence))])],
                PolicyJson.Default.PolicyDraft, MaxRetries, budget.Token,
                check: candidate =>
                {
                    // A refusal or an undeclared action is answered without asking again; only the grammar goes back.
                    declared = actions.FirstOrDefault(a => string.Equals(a.Name, candidate.Action?.Trim(), StringComparison.Ordinal));
                    if (candidate.Refuse is not null || declared is null) { return null; }
                    try
                    {
                        rule = PolicyGrammar.Parse(Guid.NewGuid().ToString("N")[..12], declared.Name, candidate.Measure ?? string.Empty,
                            candidate.Window ?? string.Empty, candidate.Limit ?? -1m, candidate.Condition?.Fact, candidate.Condition?.Op,
                            candidate.Condition?.Value, declared, clock);
                        return null;
                    }
                    catch (PolicyGrammarException error) { return error.Message; }
                },
                prose: reply => Refusal(reply) is { } reason ? new PolicyDraft(null, null, null, null, null, reason) : null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            logger.LogWarning("PolicyWriter model did not answer within {Budget} for brain {BrainId}", ModelBudget, brainId);
            return Refused("the model did not answer in time");
        }
        catch (InvalidDataException error)
        {
            logger.LogInformation(error, "PolicyWriter exhausted its correction for brain {BrainId}", brainId);
            return Refused(error.Message.StartsWith("grammar:", StringComparison.Ordinal) ? error.Message : $"grammar: invalid JSON policy row ({error.Message})");
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // The provider's message is for the log, never for the person.
            logger.LogWarning(error, "PolicyWriter model failed for brain {BrainId}", brainId);
            return Refused("the model did not answer");
        }

        if (draft.Refuse is { } refusal)
        {
            var reason = refusal.Trim().Length > 0 ? refusal.Trim() : "the model refused the policy request";
            logger.LogInformation("PolicyWriter refused sentence for brain {BrainId}: {Reason}", brainId, reason);
            return Refused(reason);
        }

        if (declared is null || rule is null)
        {
            var actionName = draft.Action?.Trim() ?? string.Empty;
            logger.LogInformation("PolicyWriter refused undeclared action {Action} for brain {BrainId}", actionName, brainId);
            return Refused($"unknown action '{actionName}'");
        }

        return await policies.Propose(rule, ct);
    }

    // Every refusal reason is one bounded line: model text and parser messages alike are cut before they reach the person.
    private static ProposalOutcome Refused(string reason) => new(ProposalStatus.Refused, null, string.Empty, null, Bound(reason));

    internal static string Bound(string reason)
    {
        var line = reason.ReplaceLineEndings(" ").Trim();
        return line.Length <= MaxReasonLength ? line : line[..MaxReasonLength].TrimEnd() + "\u2026";
    }

    // A model that answers in prose may still refuse in a "REFUSE: <reason>" line; the prompt asks for {"refuse": ...}.
    internal static string? Refusal(string reply)
    {
        var line = reply
            .Replace("```", "", StringComparison.Ordinal)
            .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault();
        if (line is null || !line.StartsWith(PolicyPrompts.Refusal, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var reason = line[PolicyPrompts.Refusal.Length..].Trim();
        return reason.Length > 0 ? reason : "the model refused the policy request";
    }

}

// One policy row as the model writes it; Refuse carries the reason when the sentence cannot be one.
internal sealed record PolicyDraft(
    string? Action,
    string? Measure,
    string? Window,
    decimal? Limit,
    PolicyConditionDraft? Condition,
    string? Refuse = null);

internal sealed record PolicyConditionDraft(
    string? Fact,
    string? Op,
    string? Value);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(PolicyDraft))]
internal sealed partial class PolicyJson : JsonSerializerContext;
