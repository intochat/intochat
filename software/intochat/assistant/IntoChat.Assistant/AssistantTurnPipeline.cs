using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using IntoChat.Chat.Contracts;
using IntoChat.Contracts;
using IntoChat.Invocation;
using IntoChat.Knowledge.Contracts;
using IntoChat.Modules.AI.Agents;
using IntoChat.Modules.AI.Memory;
using IntoChat.Modules.AI.Resonance;
using IntoChat.Modules.Apps.Scripts;
using IntoChat.Software;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace IntoChat.Assistant;

public sealed record ResonanceTurnRequest(
    string BrainId,
    string Prompt,
    string? Instructions = null,
    string? EnvironmentAnchor = null,
    IReadOnlyCollection<string>? RequiredCapabilities = null,
    IResonanceField? ResonanceField = null,
    IBrainMemory? BrainMemory = null,
    IBehaviorHost? BehaviorHost = null,
    IConversation? Conversation = null,
    IChatClient? ChatClient = null,
    ISoftwareContractDispatcher? ContractDispatcher = null,
    ISoftwareMcpToolProvider? McpTools = null);

public sealed record ResonanceTurnResult(
    string ReplyText,
    string? ModelId,
    GiTurnReceipt Receipt,
    CapabilityGapAdvisory Advisory);

public sealed class AssistantTurnPipeline
{
    private readonly CognitiveTurnPreflight _preflight;
    private readonly CapabilityGapAdvisor _advisor;
    private readonly IOptions<AssistantOptions> _options;
    private readonly TimeProvider _time;
    private readonly ISoftwareContractDispatcher? _contractDispatcher;
    private readonly ISoftwareMcpToolProvider? _mcpTools;
    private readonly IGrainSignalSink? _signalSink;

    public AssistantTurnPipeline(
        CognitiveTurnPreflight preflight,
        CapabilityGapAdvisor advisor,
        IOptions<AssistantOptions> options,
        TimeProvider? time = null,
        ISoftwareContractDispatcher? contractDispatcher = null,
        IGrainSignalSink? signalSink = null,
        ISoftwareMcpToolProvider? mcpTools = null)
    {
        _preflight = preflight ?? throw new ArgumentNullException(nameof(preflight));
        _advisor = advisor ?? throw new ArgumentNullException(nameof(advisor));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _time = time ?? TimeProvider.System;
        _contractDispatcher = contractDispatcher;
        _signalSink = signalSink;
        _mcpTools = mcpTools;
    }

    public async IAsyncEnumerable<AssistantTurnEvent> StreamTurnAsync(
        ResonanceTurnRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var opts = _options.Value;
        var preflightResult = await PreparePreflightAsync(request, opts, cancellationToken).ConfigureAwait(false);
        var advisory = _advisor.Evaluate(preflightResult, request.RequiredCapabilities);
        var messages = BuildMessages(request, preflightResult, advisory);

        var replyId = request.Conversation is not null
            ? await request.Conversation.BeginReplyAsync("assistant", ct: cancellationToken).ConfigureAwait(false)
            : $"r-{Guid.NewGuid():N}";

        var fullReply = new StringBuilder();
        string? modelId = null;
        string[] toolsCalled = [];

        if (request.ChatClient is not null)
        {
            var dispatcher = request.ContractDispatcher ?? _contractDispatcher;
            var mcpTools = request.McpTools ?? _mcpTools;
            SoftwareContractToolset? toolset = (dispatcher is not null || mcpTools is not null)
                ? new SoftwareContractToolset(dispatcher, mcpTools, request.BrainId)
                : null;
            var builtTools = toolset?.BuildTools();
            var chatOptions = builtTools is { Count: > 0 }
                ? new ChatOptions { Tools = builtTools }
                : null;

            IChatClient innerClient = builtTools is { Count: > 0 }
                ? new FunctionInvokingChatClient(request.ChatClient)
                : request.ChatClient;
            using var fastPathClient = new SystemOneFastPathChatClient(
                innerClient,
                preflightResult,
                opts.EnableSystemOneFastPath);

            await foreach (var update in fastPathClient
                .GetStreamingResponseAsync(messages, chatOptions, cancellationToken: cancellationToken)
                .ConfigureAwait(false))
            {
                if (!string.IsNullOrWhiteSpace(update.ModelId))
                {
                    modelId = update.ModelId;
                }

                if (!string.IsNullOrEmpty(update.Text))
                {
                    fullReply.Append(update.Text);
                    if (request.Conversation is not null)
                    {
                        await request.Conversation.StreamDeltaAsync(replyId, update.Text, cancellationToken).ConfigureAwait(false);
                    }

                    yield return new AssistantTurnEvent(replyId, "delta", update.Text, modelId);
                }
            }

            toolsCalled = toolset?.ToolsCalled ?? [];
        }
        else
        {
            var fallbackText = BuildFallbackReply(request, preflightResult, opts, out modelId, out _);
            fullReply.Append(fallbackText);
            if (request.Conversation is not null && !string.IsNullOrWhiteSpace(fallbackText))
            {
                await request.Conversation.StreamDeltaAsync(replyId, fallbackText, cancellationToken).ConfigureAwait(false);
            }

            yield return new AssistantTurnEvent(replyId, "delta", fallbackText, modelId);
        }

        if (request.Conversation is not null && fullReply.Length > 0)
        {
            await request.Conversation.CompleteReplyAsync(replyId, cancellationToken).ConfigureAwait(false);
        }

        var turnId = Guid.NewGuid().ToString("N");
        if (_signalSink is not null)
        {
            var source = new NeuronId(new BrainId(request.BrainId), "ai.ask", "default");
            await _signalSink.PublishAsync(
                source,
                new AssistantTurnCompleted(turnId, request.BrainId, fullReply.ToString(), toolsCalled),
                ephemeral: false,
                ct: cancellationToken).ConfigureAwait(false);
        }

        yield return new AssistantTurnEvent(replyId, "completed", fullReply.ToString(), modelId);
    }

    public async Task<ResonanceTurnResult> ExecuteTurnAsync(
        ResonanceTurnRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var opts = _options.Value;
        var sw = Stopwatch.StartNew();

        var preflightResult = await PreparePreflightAsync(request, opts, cancellationToken).ConfigureAwait(false);
        var advisory = _advisor.Evaluate(preflightResult, request.RequiredCapabilities);
        var messages = BuildMessages(request, preflightResult, advisory);

        string replyText;
        string? modelId = null;
        bool usedFastPath;
        string[] toolsCalled = [];
        var dispatcher = request.ContractDispatcher ?? _contractDispatcher;
        var mcpTools = request.McpTools ?? _mcpTools;

        if (request.ChatClient is not null)
        {
            SoftwareContractToolset? toolset = (dispatcher is not null || mcpTools is not null)
                ? new SoftwareContractToolset(dispatcher, mcpTools, request.BrainId)
                : null;
            var builtTools = toolset?.BuildTools();
            var chatOptions = builtTools is { Count: > 0 }
                ? new ChatOptions { Tools = builtTools }
                : null;

            IChatClient innerClient = builtTools is { Count: > 0 }
                ? new FunctionInvokingChatClient(request.ChatClient)
                : request.ChatClient;
            using var fastPathClient = new SystemOneFastPathChatClient(
                innerClient,
                preflightResult,
                opts.EnableSystemOneFastPath);

            if (request.Conversation is not null)
            {
                var replyId = await request.Conversation.BeginReplyAsync("assistant", ct: cancellationToken).ConfigureAwait(false);
                var sb = new StringBuilder();
                await foreach (var update in fastPathClient
                    .GetStreamingResponseAsync(messages, chatOptions, cancellationToken: cancellationToken)
                    .ConfigureAwait(false))
                {
                    if (!string.IsNullOrWhiteSpace(update.ModelId)) { modelId = update.ModelId; }
                    if (!string.IsNullOrEmpty(update.Text))
                    {
                        sb.Append(update.Text);
                        await request.Conversation.StreamDeltaAsync(replyId, update.Text, cancellationToken).ConfigureAwait(false);
                    }
                }

                replyText = sb.ToString();
                if (!string.IsNullOrWhiteSpace(replyText))
                {
                    await request.Conversation.CompleteReplyAsync(replyId, cancellationToken).ConfigureAwait(false);
                }
            }
            else
            {
                var response = await fastPathClient
                    .GetResponseAsync(messages, chatOptions, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                replyText = response.Text ?? string.Empty;
                modelId = response.ModelId;
            }

            usedFastPath = fastPathClient.UsedSystemOneFastPath;
            toolsCalled = toolset?.ToolsCalled ?? [];
        }
        else
        {
            replyText = BuildFallbackReply(request, preflightResult, opts, out modelId, out usedFastPath);
            if (request.Conversation is not null && !string.IsNullOrWhiteSpace(replyText))
            {
                var replyId = await request.Conversation.BeginReplyAsync("assistant", ct: cancellationToken).ConfigureAwait(false);
                await request.Conversation.StreamDeltaAsync(replyId, replyText, cancellationToken).ConfigureAwait(false);
                await request.Conversation.CompleteReplyAsync(replyId, cancellationToken).ConfigureAwait(false);
            }
        }

        sw.Stop();

        var turnId = Guid.NewGuid().ToString("N");
        var combinedSkills = toolsCalled.Length == 0
            ? preflightResult.ActiveSkillIds
            : [.. preflightResult.ActiveSkillIds, .. toolsCalled];

        if (_signalSink is not null)
        {
            var source = new NeuronId(new BrainId(request.BrainId), "ai.ask", "default");
            await _signalSink.PublishAsync(
                source,
                new AssistantTurnCompleted(turnId, request.BrainId, replyText, toolsCalled),
                ephemeral: false,
                ct: cancellationToken).ConfigureAwait(false);
        }

        var receipt = new GiTurnReceipt(
            TurnId: turnId,
            TimestampUtc: _time.GetUtcNow(),
            UsedSystemOneFastPath: usedFastPath,
            ExecutionPath: usedFastPath ? "system-1-fast-path" : "system-2-assisted",
            DecisionGateMode: usedFastPath ? "VennCompiled" : "Abstain",
            ActiveVennHeadId: preflightResult.FastPathRoute,
            SelectedRoute: preflightResult.FastPathRoute ?? "system-2",
            Confidence: preflightResult.Confidence,
            GateLatencyMs: sw.Elapsed.TotalMilliseconds,
            WokenZettelCount: preflightResult.WokenZettelIds.Length,
            WokenZettelIds: preflightResult.WokenZettelIds,
            StoredEntityIds: [],
            EstimatedTokensOffloaded: usedFastPath ? Math.Max(256, replyText.Length / 4) : 0,
            ActiveSkillIds: combinedSkills,
            OutcomeStatus: "Completed",
            TriggeredRecompile: false,
            AutoCompileVersion: 1);

        return new ResonanceTurnResult(replyText, modelId, receipt, advisory);
    }

    private Task<CognitivePreflightResult> PreparePreflightAsync(
        ResonanceTurnRequest request,
        AssistantOptions opts,
        CancellationToken cancellationToken)
        => _preflight.PrepareAsync(
            new CognitivePreflightRequest(
                BrainId: request.BrainId,
                Query: request.Prompt,
                EnvironmentAnchor: request.EnvironmentAnchor,
                ResonanceField: request.ResonanceField,
                BrainMemory: request.BrainMemory,
                BehaviorHost: request.BehaviorHost,
                SystemOneThreshold: opts.SystemOneConfidenceThreshold,
                MaxWokenZettels: opts.MaxWokenZettels),
            cancellationToken);

    private static List<ChatMessage> BuildMessages(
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

    private static string BuildFallbackReply(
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

    private static string? CombineSystemPrompt(string? explicitInstructions, string? contextInstructions)
    {
        if (string.IsNullOrWhiteSpace(explicitInstructions)) { return contextInstructions; }
        if (string.IsNullOrWhiteSpace(contextInstructions)) { return explicitInstructions; }
        return $"{explicitInstructions}\n\n{contextInstructions}";
    }
}
