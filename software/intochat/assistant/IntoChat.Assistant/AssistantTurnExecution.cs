using System.Text;
using IntoChat.Contracts;
using IntoChat.Invocation;
using IntoChat.Knowledge.Contracts;
using IntoChat.Modules.AI.Agents;
using IntoChat.Modules.AI.Resonance;
using IntoChat.Software;
using Microsoft.Extensions.AI;

namespace IntoChat.Assistant;

internal sealed record PreparedChatTurn(
    SystemOneFastPathChatClient Client,
    ChatOptions? Options,
    CapabilityBelt? Belt) : IDisposable
{
    public void Dispose() => Client.Dispose();
}

internal static class AssistantTurnExecution
{
    public static async Task<PreparedChatTurn> BuildChatPipelineAsync(
        ResonanceTurnRequest request,
        CognitivePreflightResult preflightResult,
        AssistantOptions opts,
        ISoftwareContractDispatcher? defaultDispatcher,
        ISoftwareMcpToolProvider? defaultMcpTools,
        CancellationToken cancellationToken)
    {
        var dispatcher = request.ContractDispatcher ?? defaultDispatcher;
        var mcpTools = request.McpTools ?? defaultMcpTools;
        CapabilityBelt? belt = null;

        if (dispatcher is not null || mcpTools is not null)
        {
            var toolset = new SoftwareContractToolset(dispatcher, mcpTools, request.BrainId);
            belt = await toolset.BuildBeltAsync(
                preflightResult.ActiveSkillIds,
                request.RequiredCapabilities,
                request.Prompt,
                cancellationToken).ConfigureAwait(false);
        }

        var activeTools = belt?.ActiveTools;
        var chatOptions = activeTools is { Count: > 0 }
            ? new ChatOptions { Tools = activeTools }
            : null;

        var recoveredClient = new ToolCallRecoveryChatClient(request.ChatClient!);
        IChatClient innerClient = activeTools is { Count: > 0 }
            ? new FunctionInvokingChatClient(recoveredClient)
            : recoveredClient;
        var fastPathClient = new SystemOneFastPathChatClient(
            innerClient,
            preflightResult,
            opts.EnableSystemOneFastPath);

        return new PreparedChatTurn(fastPathClient, chatOptions, belt);
    }

    public static List<ChatMessage> BuildMessages(
        ResonanceTurnRequest request,
        CognitivePreflightResult preflightResult,
        CapabilityGapAdvisory advisory)
    {
        var contextProvider = new ResonanceContextProvider(preflightResult, advisory);
        var contextInstructions = contextProvider.BuildInstructions();
        var messages = new List<ChatMessage>(3);
        var combinedSystem = CombineSystemPrompt(request.Instructions, contextInstructions);
        if (!string.IsNullOrWhiteSpace(combinedSystem))
        {
            messages.Add(new ChatMessage(ChatRole.System, combinedSystem));
        }

        messages.Add(new ChatMessage(ChatRole.User, request.Prompt));
        return messages;
    }

    public static string BuildFallbackReply(
        ResonanceTurnRequest request,
        CognitivePreflightResult preflightResult,
        AssistantOptions opts,
        out string modelId,
        out bool usedFastPath)
    {
        if (opts.EnableSystemOneFastPath && preflightResult.CanUseSystemOneFastPath && preflightResult.FastPathReply is not null)
        {
            modelId = $"gi-system1:{preflightResult.FastPathRoute}";
            usedFastPath = true;
            return preflightResult.FastPathReply;
        }

        modelId = "assistant-local-fallback";
        usedFastPath = false;
        return preflightResult.PlaybookInstructions is not null
            ? $"[assistant-local] {preflightResult.PlaybookInstructions}"
            : $"[assistant-local] {request.Prompt}";
    }

    public static string? CombineSystemPrompt(string? explicitInstructions, string? contextInstructions)
    {
        if (string.IsNullOrWhiteSpace(explicitInstructions)) { return contextInstructions; }
        if (string.IsNullOrWhiteSpace(contextInstructions)) { return explicitInstructions; }
        return $"{explicitInstructions}\n\n{contextInstructions}";
    }

    public static async Task PublishCompletedAsync(
        IGrainSignalSink? signalSink,
        string turnId,
        string brainId,
        string replyText,
        string[] toolsCalled,
        CancellationToken cancellationToken)
    {
        if (signalSink is null) { return; }

        var source = new NeuronId(new BrainId(brainId), "ai.ask", "default");
        await signalSink.PublishAsync(
            source,
            new AssistantTurnCompleted(turnId, brainId, replyText, toolsCalled),
            ephemeral: false,
            ct: cancellationToken).ConfigureAwait(false);
    }

    public static GiTurnReceipt BuildReceipt(
        string turnId,
        DateTimeOffset timestampUtc,
        CognitivePreflightResult preflightResult,
        bool usedFastPath,
        string replyText,
        string[] toolsCalled,
        double gateLatencyMs)
    {
        var combinedSkills = toolsCalled.Length == 0
            ? preflightResult.ActiveSkillIds
            : [.. preflightResult.ActiveSkillIds, .. toolsCalled];

        return new GiTurnReceipt(
            TurnId: turnId,
            TimestampUtc: timestampUtc,
            UsedSystemOneFastPath: usedFastPath,
            ExecutionPath: usedFastPath ? "system-1-fast-path" : "system-2-assisted",
            DecisionGateMode: usedFastPath ? "VennCompiled" : "Abstain",
            ActiveVennHeadId: preflightResult.FastPathRoute,
            SelectedRoute: preflightResult.FastPathRoute ?? "system-2",
            Confidence: preflightResult.Confidence,
            GateLatencyMs: gateLatencyMs,
            WokenZettelCount: preflightResult.WokenZettelIds.Length,
            WokenZettelIds: preflightResult.WokenZettelIds,
            StoredEntityIds: [],
            EstimatedTokensOffloaded: usedFastPath ? Math.Max(256, replyText.Length / 4) : 0,
            ActiveSkillIds: combinedSkills,
            OutcomeStatus: "Completed",
            TriggeredRecompile: false,
            AutoCompileVersion: 1);
    }
}
