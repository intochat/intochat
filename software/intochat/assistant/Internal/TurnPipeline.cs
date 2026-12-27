using IntoChat.Software.Assistant.Contracts;
using ModelRole = IntoChat.Sdk.AI.ModelRole;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using IntoChat.Telemetry;
using IntoChat.Sdk.Memory;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Models;
using IntoChat.Software.Assistant.Internal.Providers;
using IntoChat.Software.Assistant.Internal.Tools;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Audio;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.Tools;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace IntoChat.Software.Assistant.Internal;

internal sealed class BrainMemoryContextProvider(
    Func<IMemory> getMemory,
    AgentTurnRequested req,
    int maxWokenZettels) : AIContextProvider
{
    protected override async ValueTask<AIContext> ProvideAIContextAsync(
        InvokingContext context,
        CancellationToken cancellationToken = default)
    {
        if (!req.Authority.AllowsOwnerMemory)
        {
            return new AIContext();
        }

        IReadOnlyList<MemoryHit> recalled;
        try
        {
            var memory = getMemory();
            recalled = await memory.SearchAsync(
                new MemoryQuery(req.Prompt, MemoryScope.Brain, maxWokenZettels),
                cancellationToken);
        }
        catch (ArgumentException)
        {
            return new AIContext();
        }

        var snippets = recalled
            .Select(static h => h.Snippet)
            .Where(static s => !string.IsNullOrWhiteSpace(s))
            .ToArray();

        return snippets.Length > 0
            ? new AIContext { Instructions = string.Join("\n", snippets) }
            : new AIContext();
    }
}

internal sealed class TurnPipeline(
    IProviderChatClientFactory clientFactory,
    CapabilityBelt belt,
    IOptions<AssistantOptions> options,
    TimeProvider clock,
    IEnumerable<ISoftwareToolContributor>? toolContributors = null,
    IGrainSignalSink? signalSink = null)
{
    public async Task<AiAskResult> ExecuteTurnAsync(
        BrainId brain,
        Func<IDecisionGate> getDecisionGate,
        Func<IMemory> getMemory,
        AgentTurnRequested req,
        ChatTurnMessage[] history,
        IAgentTurnSink? sink,
        Action<string>? onReplyStarted = null,
        Func<IAiModels>? getModels = null,
        CancellationToken ct = default)
    {
        var startTs = Stopwatch.GetTimestamp();
        string? replyId = null;
        if (sink is not null)
        {
            replyId = await sink.BeginReplyAsync(req.AgentHandle, req.UserEntryId, ct);
            onReplyStarted?.Invoke(replyId);
        }

        try
        {
            // 1. System-1 Fast-Path & Policy Gate via IDecisionGate (<1ms, 0 LLM tokens)
            if (options.Value.EnableSystemOneFastPath)
            {
                var gate = getDecisionGate();
                var receipt = await gate.EvaluateTurnAsync(req.ConversationId, req.AgentHandle, req.Prompt, ct);
                if (!receipt.Allowed)
                {
                    var blockedReason = string.IsNullOrWhiteSpace(receipt.Reason) ? "skill_inhibited" : receipt.Reason;
                    if (sink is not null && replyId is not null)
                    {
                        await sink.FailReplyAsync(replyId, $"Turn inhibited by policy ({blockedReason}).", ct);
                    }

                    return new AiAskResult(string.Empty, Error: blockedReason);
                }

                if (!string.IsNullOrWhiteSpace(receipt.Reason)
                    && receipt.Reason.StartsWith("fastpath:", StringComparison.OrdinalIgnoreCase))
                {
                    var fastAnswer = receipt.Reason["fastpath:".Length..].Trim();
                    if (fastAnswer.Length > 0)
                    {
                        if (sink is not null && replyId is not null)
                        {
                            await sink.StreamEventAsync(
                                new AgentTurnStreamEvent(replyId, AgentTurnEventKind.TextDelta, fastAnswer, ModelId: "system1/venn"),
                                ct);
                            await sink.CompleteReplyAsync(replyId, modelId: "system1/venn", ct: ct);
                        }

                        return new AiAskResult(fastAnswer, ModelId: "system1/venn");
                    }
                }
            }

            // 2. Resolve provider client & build HarnessAgent with BrainMemoryContextProvider
            var requestedModel = req.ExplicitModel;
            if (requestedModel is null && getModels is not null)
            {
                try
                {
                    var router = await getModels().ReadRouterAsync(ct);
                    if (!string.IsNullOrWhiteSpace(router.SelectedModelId)
                        && !string.Equals(router.SelectedModelId, "auto", StringComparison.OrdinalIgnoreCase))
                    {
                        requestedModel = new ModelId(router.SelectedModelId);
                    }
                }
                catch (InvalidOperationException)
                {
                }
            }

            var (rawClient, modelId) = await clientFactory.CreateAsync(brain, req.Role, requestedModel, ct);
            IntoChatTelemetry.AiRouterSelectedProvider.Add(1, new KeyValuePair<string, object?>("model", modelId));
            var tools = belt.SelectForTurn(req.Authority, maxLocalSlots: 12);
            var contextProviders = new List<AIContextProvider>
            {
                new BrainMemoryContextProvider(getMemory, req, options.Value.MaxWokenZettels),
                new OsCapabilityContextProvider(brain, req.Authority, signalSink, toolContributors ?? []),
            };

            var agent = new HarnessAgent(rawClient, new HarnessAgentOptions
            {
                Name = req.AgentHandle,
                MaxOutputTokens = options.Value.MaxOutputTokens,
                MaximumIterationsPerRequest = 12,
                ChatOptions = new ChatOptions { Tools = tools.Count > 0 ? tools : null },
                AIContextProviders = contextProviders,
                DisableFileMemory = true,
                DisableWebSearch = true,
                DisableAgentSkillsProvider = true,
                DisableTodoProvider = !req.Authority.IsOwnerTrusted,
                DisableAgentModeProvider = !req.Authority.IsOwnerTrusted,
            });

            var messages = new List<ChatMessage>();
            foreach (var h in history)
            {
                if (string.IsNullOrWhiteSpace(h.Text))
                {
                    continue;
                }

                var role = string.Equals(h.Role, "assistant", StringComparison.OrdinalIgnoreCase)
                    ? ChatRole.Assistant
                    : ChatRole.User;
                messages.Add(new ChatMessage(role, h.Text));
            }

            if (messages.Count == 0 || !string.Equals(messages[^1].Text, req.Prompt, StringComparison.Ordinal))
            {
                messages.Add(new ChatMessage(ChatRole.User, req.Prompt));
            }

            var buffer = new StringBuilder();
            var cards = new List<UiCardPayload>();
            var progressSteps = new List<AgentTaskProgressStepDto>();
            var callNames = new Dictionary<string, string>(StringComparer.Ordinal);

            await foreach (var update in agent.RunStreamingAsync(messages, cancellationToken: ct))
            {
                foreach (var content in update.Contents)
                {
                    switch (content)
                    {
                        case TextReasoningContent reasoning when !string.IsNullOrEmpty(reasoning.Text):
                            if (sink is not null && replyId is not null)
                            {
                                await sink.StreamEventAsync(
                                    new AgentTurnStreamEvent(replyId, AgentTurnEventKind.ThinkingDelta, reasoning.Text, ModelId: modelId),
                                    ct);
                            }

                            break;

                        case FunctionCallContent call:
                            callNames[call.CallId] = call.Name;
                            progressSteps.Add(new AgentTaskProgressStepDto($"Running {call.Name}", "working"));
                            if (sink is not null && replyId is not null)
                            {
                                var argsJson = call.Arguments is { Count: > 0 }
                                    ? SerializeArgs(call.Arguments)
                                    : "{}";
                                await sink.StreamEventAsync(
                                    new AgentTurnStreamEvent(
                                        replyId,
                                        AgentTurnEventKind.ToolCallStarted,
                                        CallId: call.CallId,
                                        ToolName: call.Name,
                                        ArgumentsJson: argsJson,
                                        ModelId: modelId),
                                    ct);
                                await sink.StreamEventAsync(
                                    new AgentTurnStreamEvent(
                                        replyId,
                                        AgentTurnEventKind.TaskProgressUpdated,
                                        ModelId: modelId,
                                        Progress: new AgentTaskProgressDto($"Live Task Progress · Step {progressSteps.Count}", [.. progressSteps])),
                                    ct);
                            }

                            break;

                        case FunctionResultContent result:
                            var preview = result.Exception?.Message ?? result.Result?.ToString() ?? string.Empty;
                            var toolName = callNames.TryGetValue(result.CallId, out var tn) ? tn : "tool";
                            var stepStatus = result.Exception is null ? "done" : "error";
                            var existingIdx = progressSteps.FindLastIndex(s => s.Status == "working");
                            if (existingIdx >= 0)
                            {
                                progressSteps[existingIdx] = new AgentTaskProgressStepDto(
                                    result.Exception is null ? $"Completed {toolName}" : $"Failed {toolName}",
                                    stepStatus);
                            }
                            else
                            {
                                progressSteps.Add(new AgentTaskProgressStepDto($"Completed {toolName}", stepStatus));
                            }

                            TryAppendWorkbookCard(preview, cards);

                            if (sink is not null && replyId is not null)
                            {
                                await sink.StreamEventAsync(
                                    new AgentTurnStreamEvent(
                                        replyId,
                                        AgentTurnEventKind.ToolCallCompleted,
                                        Text: preview,
                                        CallId: result.CallId,
                                        ToolName: toolName,
                                        Succeeded: result.Exception is null,
                                        ModelId: modelId),
                                    ct);
                                await sink.StreamEventAsync(
                                    new AgentTurnStreamEvent(
                                        replyId,
                                        AgentTurnEventKind.TaskProgressUpdated,
                                        ModelId: modelId,
                                        Progress: new AgentTaskProgressDto($"Live Task Progress · Step {progressSteps.Count}", [.. progressSteps])),
                                    ct);
                            }

                            break;

                        case TextContent text when !string.IsNullOrEmpty(text.Text):
                            buffer.Append(text.Text);
                            if (sink is not null && replyId is not null)
                            {
                                await sink.StreamEventAsync(
                                    new AgentTurnStreamEvent(replyId, AgentTurnEventKind.TextDelta, text.Text, ModelId: modelId),
                                    ct);
                            }

                            break;
                    }
                }
            }

            var fullText = buffer.ToString();
            if (sink is not null && replyId is not null)
            {
                await sink.CompleteReplyAsync(
                    replyId,
                    cards: cards.Count > 0 ? [.. cards] : null,
                    modelId: modelId,
                    ct: ct);
            }

            var elapsedMs = Stopwatch.GetElapsedTime(startTs).TotalMilliseconds;
            IntoChatTelemetry.AiTurnDurationMs.Record(elapsedMs, new KeyValuePair<string, object?>("model", modelId));
            _ = clock.GetUtcNow();
            return new AiAskResult(fullText, ModelId: modelId, Cards: cards.Count > 0 ? [.. cards] : null);
        }
        catch (NoProviderConfiguredException ex)
        {
            if (sink is not null && replyId is not null)
            {
                await sink.FailReplyAsync(replyId, ex.Message, ct);
            }

            return new AiAskResult(string.Empty, Error: "no_provider_configured");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (sink is not null && replyId is not null)
            {
                await sink.FailReplyAsync(replyId, ex.Message, ct);
            }

            throw;
        }
    }

    public Task<AiAskResult> AskDirectAsync(
        BrainId brain,
        Func<IDecisionGate> getDecisionGate,
        Func<IMemory> getMemory,
        string systemPrompt,
        string userPrompt,
        ModelRole role,
        ModelId? explicitModel,
        CancellationToken ct)
    {
        var prompt = string.IsNullOrWhiteSpace(systemPrompt)
            ? userPrompt
            : $"{systemPrompt}\n\n{userPrompt}";

        var req = new AgentTurnRequested(
            ConversationId: "direct",
            UserEntryId: Guid.NewGuid().ToString("N"),
            AgentHandle: "ino",
            Prompt: prompt,
            Authority: AgentTurnAuthority.OwnerTrusted(),
            ReplySink: null,
            Role: role,
            ExplicitModel: explicitModel);

        return ExecuteTurnAsync(brain, getDecisionGate, getMemory, req, [], sink: null, ct: ct);
    }

    private static void TryAppendWorkbookCard(string preview, List<UiCardPayload> cards)
    {
        if (string.IsNullOrWhiteSpace(preview) || !preview.TrimStart().StartsWith('{'))
        {
            return;
        }

        try
        {
            using var doc = JsonDocument.Parse(preview);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("kind", out var kindProp)
                && string.Equals(kindProp.GetString(), "gridcraft_workbook", StringComparison.OrdinalIgnoreCase))
            {
                var fileName = root.TryGetProperty("fileName", out var fn) ? fn.GetString() ?? "Book1.xlsx" : "Book1.xlsx";
                cards.Add(new UiCardPayload("hyperlink", $"@{fileName}", preview));
            }
        }
        catch (JsonException)
        {
        }
    }

    private static string SerializeArgs(IDictionary<string, object?> args)
    {
        using var ms = new MemoryStream();
        using (var writer = new Utf8JsonWriter(ms))
        {
            writer.WriteStartObject();
            foreach (var (k, v) in args)
            {
                writer.WriteString(k, v?.ToString() ?? string.Empty);
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(ms.ToArray());
    }
}
