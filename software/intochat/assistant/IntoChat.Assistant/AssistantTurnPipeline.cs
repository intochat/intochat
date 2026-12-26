using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using IntoChat.Sdk.AI;
using IntoChat.Contracts;
using IntoChat.Invocation;
using IntoChat.Knowledge.Contracts;
using IntoChat.AI.Agents;
using IntoChat.AI.Memory;
using IntoChat.AI.Resonance;
using GiTurnReceipt = IntoChat.AI.Resonance.GiTurnReceipt;
using IntoChat.Apps.Scripts;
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
    IntoChat.Sdk.Sandbox.ISoftwareHost? BehaviorHost = null,
    IAgentTurnSink? Conversation = null,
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
    private readonly IContractBridgeResolver? _contractBridge;
    private readonly TurnZettelExtractor _zettelExtractor = new();

    public AssistantTurnPipeline(
        CognitiveTurnPreflight preflight,
        CapabilityGapAdvisor advisor,
        IOptions<AssistantOptions> options,
        TimeProvider? time = null,
        ISoftwareContractDispatcher? contractDispatcher = null,
        IGrainSignalSink? signalSink = null,
        ISoftwareMcpToolProvider? mcpTools = null,
        IContractBridgeResolver? contractBridge = null)
    {
        _preflight = preflight ?? throw new ArgumentNullException(nameof(preflight));
        _advisor = advisor ?? throw new ArgumentNullException(nameof(advisor));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _time = time ?? TimeProvider.System;
        _contractDispatcher = contractDispatcher;
        _signalSink = signalSink;
        _mcpTools = mcpTools;
        _contractBridge = contractBridge;
    }

    public async IAsyncEnumerable<AssistantTurnEvent> StreamTurnAsync(
        ResonanceTurnRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var opts = _options.Value;
        var preflightResult = await PreparePreflightAsync(request, opts, cancellationToken).ConfigureAwait(false);
        var advisory = _advisor.Evaluate(preflightResult, request.RequiredCapabilities);
        var messages = AssistantTurnExecution.BuildMessages(request, preflightResult, advisory);

        var replyId = request.Conversation is not null
            ? await request.Conversation.BeginReplyAsync("assistant", ct: cancellationToken).ConfigureAwait(false)
            : $"r-{Guid.NewGuid():N}";

        var fullReply = new StringBuilder();
        string? modelId = null;
        string[] toolsCalled = [];

        if (request.ChatClient is not null)
        {
            using var prepared = await AssistantTurnExecution.BuildChatPipelineAsync(
                request, preflightResult, opts, _contractDispatcher, _mcpTools, cancellationToken).ConfigureAwait(false);

            await foreach (var update in prepared.Client
                .GetStreamingResponseAsync(messages, prepared.Options, cancellationToken: cancellationToken)
                .ConfigureAwait(false))
            {
                if (!string.IsNullOrWhiteSpace(update.ModelId)) { modelId = update.ModelId; }
                if (string.IsNullOrEmpty(update.Text)) { continue; }

                fullReply.Append(update.Text);
                if (request.Conversation is not null)
                {
                    await request.Conversation.StreamDeltaAsync(replyId, update.Text, cancellationToken).ConfigureAwait(false);
                }

                yield return new AssistantTurnEvent(replyId, "delta", update.Text, modelId);
            }

            toolsCalled = prepared.Belt?.ToolsCalled ?? [];
        }
        else
        {
            var fallbackText = AssistantTurnExecution.BuildFallbackReply(request, preflightResult, opts, out modelId, out _);
            fullReply.Append(fallbackText);
            if (request.Conversation is not null && !string.IsNullOrWhiteSpace(fallbackText))
            {
                await request.Conversation.StreamDeltaAsync(replyId, fallbackText, cancellationToken).ConfigureAwait(false);
            }

            yield return new AssistantTurnEvent(replyId, "delta", fallbackText, modelId);
        }

        if (request.Conversation is not null && fullReply.Length > 0)
        {
            await request.Conversation.CompleteReplyAsync(replyId, ct: cancellationToken).ConfigureAwait(false);
        }

        var turnId = Guid.NewGuid().ToString("N");
        var replyText = fullReply.ToString();
        await CaptureSettledTurnAsync(request, turnId, replyText, cancellationToken).ConfigureAwait(false);
        await AssistantTurnExecution.PublishCompletedAsync(
            _signalSink, turnId, request.BrainId, replyText, toolsCalled, cancellationToken).ConfigureAwait(false);
        yield return new AssistantTurnEvent(replyId, "completed", replyText, modelId);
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
        var messages = AssistantTurnExecution.BuildMessages(request, preflightResult, advisory);

        var (replyText, modelId, usedFastPath, toolsCalled) = request.ChatClient is not null
            ? await ExecuteWithChatClientAsync(request, preflightResult, opts, messages, cancellationToken).ConfigureAwait(false)
            : await ExecuteFallbackAsync(request, preflightResult, opts, cancellationToken).ConfigureAwait(false);

        sw.Stop();
        var turnId = Guid.NewGuid().ToString("N");
        await CaptureSettledTurnAsync(request, turnId, replyText, cancellationToken).ConfigureAwait(false);
        await AssistantTurnExecution.PublishCompletedAsync(
            _signalSink, turnId, request.BrainId, replyText, toolsCalled, cancellationToken).ConfigureAwait(false);

        var receipt = AssistantTurnExecution.BuildReceipt(
            turnId, _time.GetUtcNow(), preflightResult, usedFastPath, replyText, toolsCalled, sw.Elapsed.TotalMilliseconds);
        return new ResonanceTurnResult(replyText, modelId, receipt, advisory);
    }

    private async Task<(string ReplyText, string? ModelId, bool UsedFastPath, string[] ToolsCalled)> ExecuteWithChatClientAsync(
        ResonanceTurnRequest request,
        CognitivePreflightResult preflightResult,
        AssistantOptions opts,
        List<ChatMessage> messages,
        CancellationToken cancellationToken)
    {
        using var prepared = await AssistantTurnExecution.BuildChatPipelineAsync(
            request, preflightResult, opts, _contractDispatcher, _mcpTools, cancellationToken).ConfigureAwait(false);

        string replyText;
        string? modelId = null;

        if (request.Conversation is not null)
        {
            var replyId = await request.Conversation.BeginReplyAsync("assistant", ct: cancellationToken).ConfigureAwait(false);
            var sb = new StringBuilder();
            await foreach (var update in prepared.Client
                .GetStreamingResponseAsync(messages, prepared.Options, cancellationToken: cancellationToken)
                .ConfigureAwait(false))
            {
                if (!string.IsNullOrWhiteSpace(update.ModelId)) { modelId = update.ModelId; }
                if (string.IsNullOrEmpty(update.Text)) { continue; }
                sb.Append(update.Text);
                await request.Conversation.StreamDeltaAsync(replyId, update.Text, cancellationToken).ConfigureAwait(false);
            }

            replyText = sb.ToString();
            if (!string.IsNullOrWhiteSpace(replyText))
            {
                await request.Conversation.CompleteReplyAsync(replyId, ct: cancellationToken).ConfigureAwait(false);
            }
        }
        else
        {
            var response = await prepared.Client
                .GetResponseAsync(messages, prepared.Options, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            replyText = response.Text ?? string.Empty;
            modelId = response.ModelId;
        }

        return (replyText, modelId, prepared.Client.UsedSystemOneFastPath, prepared.Belt?.ToolsCalled ?? []);
    }

    private static async Task<(string ReplyText, string? ModelId, bool UsedFastPath, string[] ToolsCalled)> ExecuteFallbackAsync(
        ResonanceTurnRequest request, CognitivePreflightResult preflightResult, AssistantOptions opts, CancellationToken ct)
    {
        var replyText = AssistantTurnExecution.BuildFallbackReply(request, preflightResult, opts, out var modelId, out var usedFastPath);
        if (request.Conversation is not null && !string.IsNullOrWhiteSpace(replyText))
        {
            var replyId = await request.Conversation.BeginReplyAsync("assistant", ct: ct).ConfigureAwait(false);
            await request.Conversation.StreamDeltaAsync(replyId, replyText, ct).ConfigureAwait(false);
            await request.Conversation.CompleteReplyAsync(replyId, ct: ct).ConfigureAwait(false);
        }

        return (replyText, modelId, usedFastPath, []);
    }

    private Task CaptureSettledTurnAsync(ResonanceTurnRequest request, string turnId, string replyText, CancellationToken ct)
    {
        var memory = ResolveMemory(request);
        if (memory is null) { return Task.CompletedTask; }
        var scope = string.IsNullOrWhiteSpace(request.BrainId) ? "owner" : request.BrainId;
        var conversationId = request.EnvironmentAnchor ?? "conversations/main";
        return _zettelExtractor.CaptureAsync(memory, new TurnZettelCaptureRequest(conversationId, turnId, "assistant", request.Prompt, replyText, scope), ct);
    }

    private IBrainMemory? ResolveMemory(ResonanceTurnRequest request)
        => request.BrainMemory ?? TryResolveNeuron<IBrainMemory>(
            new NeuronId(new BrainId(string.IsNullOrWhiteSpace(request.BrainId) ? "owner" : request.BrainId), IBrainMemory.NeuronType, IBrainMemory.DefaultKey));

    private Task<CognitivePreflightResult> PreparePreflightAsync(ResonanceTurnRequest request, AssistantOptions opts, CancellationToken ct)
    {
        var brainId = new BrainId(string.IsNullOrWhiteSpace(request.BrainId) ? "owner" : request.BrainId);
        var resonance = request.ResonanceField ?? TryResolveNeuron<IResonanceField>(new NeuronId(brainId, "ai.resonance", IResonanceField.DefaultKey));
        return _preflight.PrepareAsync(
            new CognitivePreflightRequest(request.BrainId, request.Prompt, request.EnvironmentAnchor, resonance, ResolveMemory(request), request.BehaviorHost,
                opts.SystemOneConfidenceThreshold, opts.MaxWokenZettels),
            ct);
    }

    private TContract? TryResolveNeuron<TContract>(NeuronId id) where TContract : class
        => _contractBridge is not null && _contractBridge.TryResolve<TContract>(id, out var typed) ? typed : null;
}
