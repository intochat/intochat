using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using IntoChat.Sdk.Memory;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Compute;
using IntoChat.Sdk.AI.Models;
using IntoChat.Sdk.Storage.Cas;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.Orleans;
using IntoChat.Software.Chat.Contracts;
using IntoChat.Software.Chat.Options;
using IntoChat.Telemetry;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Orleans.Runtime;
using Orleans.Utilities;

namespace IntoChat.Software.Chat.Internal;

[GenerateSerializer, Alias("chat.conversation-meta")]
internal sealed record ConversationMeta(
    [property: Id(0)] string Title,
    [property: Id(1)] ThreadKind Kind,
    [property: Id(2)] ThreadTrustPosture TrustPosture,
    [property: Id(3)] string OwnerBrainId,
    [property: Id(4)] string LeadAgentHandle,
    [property: Id(5)] string[] SpecialistHandles,
    [property: Id(6)] RoomParticipant[] Participants,
    [property: Id(7)] bool IncludeRoomOnlyIno,
    [property: Id(8)] ModelId? ExplicitModel = null)
{
    public ConversationMeta()
        : this("New chat", ThreadKind.DirectAssistant, ThreadTrustPosture.OwnerTrusted, string.Empty, ChatDefaults.DefaultAgentId, [], [], false)
    {
    }

    public MemoryScope MemoryScope => Kind switch
    {
        ThreadKind.SpecialistAssistant => MemoryScope.Agent(LeadAgentHandle),
        _ => MemoryScope.Brain,
    };

    public string[] RoutedAgentsFor(string[]? mentionedHandles)
    {
        var mentions = (mentionedHandles ?? [])
            .Where(static m => !string.IsNullOrWhiteSpace(m))
            .Select(static m => m.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (TrustPosture == ThreadTrustPosture.CrossBrainShared)
        {
            if (!IncludeRoomOnlyIno)
            {
                return [];
            }

            return mentions.Any(m => string.Equals(m, LeadAgentHandle, StringComparison.OrdinalIgnoreCase)
                || string.Equals(m, ChatDefaults.DefaultAgentId, StringComparison.OrdinalIgnoreCase))
                ? [LeadAgentHandle]
                : [];
        }

        if (Kind == ThreadKind.AgentSquad)
        {
            var seated = SpecialistHandles
                .Where(s => mentions.Contains(s, StringComparer.OrdinalIgnoreCase))
                .ToArray();

            return seated.Length > 0 ? seated : [LeadAgentHandle];
        }

        return [LeadAgentHandle];
    }
}

[GenerateSerializer, Alias("chat.conversation-state")]
internal sealed record ConversationState(
    [property: Id(0)] ConversationMeta Meta,
    [property: Id(1)] List<ChatMessageDto> Messages,
    [property: Id(2)] long Revision,
    [property: Id(3)] string? ActiveRunId = null,
    [property: Id(4)] string? ActiveAgentHandle = null,
    [property: Id(5)] string? ActiveInReplyTo = null,
    [property: Id(6)] DateTimeOffset? ActiveRunStartedAt = null)
{
    public ConversationState() : this(new ConversationMeta(), [], 0)
    {
    }
}

[GrainType(IConversation.TypeName)]
internal sealed partial class Conversation(
    [PersistentState("conversation", "brain-state")] IPersistentState<ConversationState> state,
    IOptions<ChatOptions> options,
    IFastCdcInformationStore? cas = null,
    IGrainSignalSink? signalSink = null,
    IAgentTurnDispatcher? turnDispatcher = null) : Neuron<ConversationState>(state), IConversation
{
    private static readonly TimeSpan TurnTimeout = TimeSpan.FromMinutes(3);

    private readonly StringBuilder _activeBuffer = new();
    private readonly StringBuilder _activeThinking = new();
    private readonly List<ChatToolCallDto> _activeTools = [];
    private AgentTaskProgressDto? _activeProgress;
    private ComputeQuotaNotice? _activeQuota;
    private DateTimeOffset? _thinkingStartedAt;
    private DateTimeOffset? _thinkingEndedAt;
    private bool _needsThinkingSeparator;
    private IGrainTimer? _turnWatchdog;
    private ObserverManager<IConversationObserver>? _observers;

    private ObserverManager<IConversationObserver> Observers
        => _observers ??= new ObserverManager<IConversationObserver>(
            TimeSpan.FromMinutes(10),
            (IsAttached ? Services.GetService<ILoggerFactory>()?.CreateLogger<Conversation>() : null) ?? (ILogger)NullLogger.Instance);

    public Task SubscribeAsync(IConversationObserver observer)
    {
        ArgumentNullException.ThrowIfNull(observer);
        Observers.Subscribe(observer, observer);
        return Task.CompletedTask;
    }

    public Task UnsubscribeAsync(IConversationObserver observer)
    {
        ArgumentNullException.ThrowIfNull(observer);
        _observers?.Unsubscribe(observer);
        return Task.CompletedTask;
    }

    public override Task OnDeactivateAsync(DeactivationReason reason, CancellationToken cancellationToken)
    {
        DisarmWatchdog();
        return base.OnDeactivateAsync(reason, cancellationToken);
    }

    public override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        await base.OnActivateAsync(cancellationToken);
        if (State.ActiveRunId is not null
            && State.ActiveRunStartedAt is { } started
            && Clock.GetUtcNow() - started > TurnTimeout)
        {
            var cleared = State with
            {
                ActiveRunId = null,
                ActiveAgentHandle = null,
                ActiveInReplyTo = null,
                ActiveRunStartedAt = null,
                Revision = State.Revision + 1,
            };
            await Save(cleared, new ConversationChanged(Id.Key, cleared.Revision));
            if (_observers is not null)
            {
                await _observers.Notify(o => o.OnConversationChanged(cleared.Revision));
            }
        }
    }

    private void ArmWatchdog(string replyId)
    {
        DisarmWatchdog();
        _turnWatchdog = this.RegisterGrainTimer(
            static async (state, ct) =>
            {
                var (self, id) = state;
                await self.FailReplyAsync(
                    id,
                    new AgentTurnFailure(
                        Code: AgentTurnErrorCodes.TurnTimedOut,
                        UserMessage: "The response timed out before finishing. Check whether it completed, retry, or switch models.",
                        TechnicalDetail: "Turn timed out."),
                    ct);
            },
            (this, replyId),
            new GrainTimerCreationOptions
            {
                DueTime = TurnTimeout,
                Period = Timeout.InfiniteTimeSpan,
            });
    }

    private void DisarmWatchdog()
    {
        _turnWatchdog?.Dispose();
        _turnWatchdog = null;
    }

    private void ClearActiveBuffers()
    {
        _activeBuffer.Clear();
        _activeThinking.Clear();
        _activeTools.Clear();
        _activeProgress = null;
        _thinkingStartedAt = null;
        _thinkingEndedAt = null;
        _needsThinkingSeparator = false;
    }

    [GeneratedRegex(@"(?:^|[\s(\[""',:;])@([a-zA-Z0-9][a-zA-Z0-9._-]{0,63})(?=$|[\s,.:;!?)\]\""'])", RegexOptions.CultureInvariant)]
    private static partial Regex MentionPattern();

    public async Task InitializeAsync(InitializeConversationCommand command, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var meta = new ConversationMeta(
            Title: command.Title,
            Kind: command.Kind,
            TrustPosture: command.TrustPosture,
            OwnerBrainId: command.OwnerBrainId,
            LeadAgentHandle: command.LeadAgentHandle,
            SpecialistHandles: command.SpecialistHandles ?? [],
            Participants: command.Participants ?? [],
            IncludeRoomOnlyIno: command.IncludeRoomOnlyIno,
            ExplicitModel: command.ExplicitModel);

        var next = State with { Meta = meta, Revision = State.Revision + 1 };
        await Save(next, new ConversationChanged(Id.Key, next.Revision));
        if (_observers is not null)
        {
            await _observers.Notify(o => o.OnConversationChanged(next.Revision));
        }
    }

    public Task<ChatThreadPageDto> ReadPageAsync(long sinceRevision = 0, CancellationToken ct = default)
    {
        RequireAuthorizedCaller(null, null);
        return Task.FromResult(new ChatThreadPageDto(
            ThreadId: Id.Key,
            Title: State.Meta.Title,
            Kind: State.Meta.Kind,
            TrustPosture: State.Meta.TrustPosture,
            Messages: [.. State.Messages],
            Revision: State.Revision,
            ActiveRunId: State.ActiveRunId,
            ActiveStreamBuffer: State.ActiveRunId is not null ? _activeBuffer.ToString() : null,
            ActiveThinkingBuffer: State.ActiveRunId is not null && _activeThinking.Length > 0 ? _activeThinking.ToString() : null,
            ActiveToolCalls: State.ActiveRunId is not null && _activeTools.Count > 0 ? [.. _activeTools] : null,
            ActiveProgress: State.ActiveRunId is not null ? _activeProgress : null,
            ActiveQuota: _activeQuota));
    }

    public async Task<ChatMessageDto> PostUserMessageAsync(PostMessageCommand command, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var callerId = RequireAuthorizedCaller(command.CallerAccount, command.CallerBrainId);

        if (!string.IsNullOrWhiteSpace(command.ClientMessageId)
            && State.Messages.FirstOrDefault(m => string.Equals(m.ClientMessageId, command.ClientMessageId, StringComparison.Ordinal)) is { } existing)
        {
            return existing;
        }

        var turnAuthority = BuildTurnAuthority();

        var msg = new ChatMessageDto(
            EntryId: $"m-{Guid.NewGuid():N}",
            Role: "user",
            AuthorId: callerId,
            AuthorName: callerId,
            Text: command.Text,
            At: Clock.GetUtcNow(),
            ClientMessageId: command.ClientMessageId,
            AttachmentPaths: command.AttachmentPaths);

        var updatedMessages = new List<ChatMessageDto>(State.Messages) { msg };
        var max = Math.Max(1, options.Value.MaxRecentMessages);
        if (updatedMessages.Count > max)
        {
            updatedMessages.RemoveRange(0, updatedMessages.Count - max);
        }

        string? autoTitle = null;
        var nextMeta = State.Meta;
        if (State.Messages.Count == 0
            && (string.IsNullOrWhiteSpace(State.Meta.Title)
                || string.Equals(State.Meta.Title, "New chat", StringComparison.OrdinalIgnoreCase)))
        {
            autoTitle = DeriveAutoTitle(command.Text);
            if (!string.IsNullOrWhiteSpace(autoTitle))
            {
                nextMeta = State.Meta with { Title = autoTitle };
            }
        }

        var next = State with { Meta = nextMeta, Messages = updatedMessages, Revision = State.Revision + 1 };
        var signals = new List<Signal> { new ChatMessagePosted(Id.Key, msg) };
        var dispatchedTurns = new List<AgentTurnRequested>();

        if (command.TriggerAssistant)
        {
            var mentioned = command.MentionedHandles is { Length: > 0 }
                ? command.MentionedHandles
                : ExtractMentions(command.Text);

            foreach (var agentHandle in State.Meta.RoutedAgentsFor(mentioned))
            {
                var req = new AgentTurnRequested(
                    ConversationId: Id.Key,
                    UserEntryId: msg.EntryId,
                    AgentHandle: agentHandle,
                    Prompt: msg.Text,
                    Authority: turnAuthority,
                    ReplySink: Id,
                    ExplicitModel: State.Meta.ExplicitModel,
                    AttachmentPaths: msg.AttachmentPaths);
                signals.Add(req);
                dispatchedTurns.Add(req);
            }
        }

        await SaveAndPublishAsync(next, signals, ct);
        IntoChatTelemetry.ChatMessagesSent.Add(1);

        var historyGrain = Get<IChatHistory>(this.PeerId<IChatHistory>(ChatDefaults.HistoryDefaultKey));
        if (!string.IsNullOrWhiteSpace(autoTitle))
        {
            try { await historyGrain.RenameThreadAsync(Id.Key, autoTitle, ct); }
            catch (KeyNotFoundException) { }
        }

        await historyGrain.TouchThreadAsync(Id.Key, msg.Text, msg.At, ct);

        if (turnDispatcher is not null && dispatchedTurns.Count > 0)
        {
            var history = updatedMessages
                .Where(static m => !m.Deleted)
                .Select(static m => new ChatTurnMessage(m.Role, m.AuthorName, m.Text))
                .ToArray();
            foreach (var req in dispatchedTurns)
            {
                await turnDispatcher.DispatchAsync(Id.Brain, req, history, ct);
            }
        }

        return msg;
    }

    private AgentTurnAuthority BuildTurnAuthority() =>
        // Non-negotiable trust invariant: CrossBrainShared rooms NEVER grant OwnerTrusted memory or host tool authority!
        State.Meta.TrustPosture == ThreadTrustPosture.CrossBrainShared
            ? AgentTurnAuthority.SharedRoomOnly(State.Meta.Title)
            : AgentTurnAuthority.OwnerTrusted(State.Meta.Kind == ThreadKind.SpecialistAssistant
                ? $"agent:{State.Meta.LeadAgentHandle}"
                : "owner");

    public async Task<string> BeginReplyAsync(string agentHandle, string? inReplyToEntryId = null, CancellationToken ct = default)
    {
        var replyId = $"r-{Guid.NewGuid():N}";
        ClearActiveBuffers();
        var next = State with
        {
            ActiveRunId = replyId,
            ActiveAgentHandle = string.IsNullOrWhiteSpace(agentHandle) ? State.Meta.LeadAgentHandle : agentHandle.Trim(),
            ActiveInReplyTo = inReplyToEntryId,
            ActiveRunStartedAt = Clock.GetUtcNow(),
            Revision = State.Revision + 1,
        };
        ArmWatchdog(replyId);
        await SaveAndPublishAsync(next, [new ConversationChanged(Id.Key, next.Revision)], ct);
        return replyId;
    }

    public async Task StreamDeltaAsync(string replyId, string chunk, CancellationToken ct = default)
    {
        if (!string.Equals(State.ActiveRunId, replyId, StringComparison.Ordinal) || string.IsNullOrEmpty(chunk))
        {
            return;
        }

        _activeBuffer.Append(chunk);
        var ev = new AgentTurnStreamEvent(replyId, AgentTurnEventKind.TextDelta, chunk);
        if (_observers is not null)
        {
            await _observers.Notify(o => o.OnStreamEvent(ev));
        }
        if (signalSink is not null)
        {
            await signalSink.PublishAsync(
                Id,
                new ChatTurnStreamed(Id.Key, ev),
                ephemeral: true,
                ct);
        }
    }

    public async Task StreamEventAsync(AgentTurnStreamEvent ev, CancellationToken ct = default)
    {
        if (!string.Equals(State.ActiveRunId, ev.ReplyId, StringComparison.Ordinal))
        {
            return;
        }

        switch (ev.Kind)
        {
            case AgentTurnEventKind.TextDelta when !string.IsNullOrEmpty(ev.Text):
                if (_thinkingStartedAt is not null && _thinkingEndedAt is null) { _thinkingEndedAt = Clock.GetUtcNow(); }
                _activeBuffer.Append(ev.Text);
                break;

            case AgentTurnEventKind.ThinkingDelta when !string.IsNullOrEmpty(ev.Text):
                _thinkingStartedAt ??= Clock.GetUtcNow();
                if (_needsThinkingSeparator && _activeThinking.Length > 0)
                {
                    _activeThinking.Append("\n\n");
                    _needsThinkingSeparator = false;
                }

                _activeThinking.Append(ev.Text);
                break;

            case AgentTurnEventKind.ToolCallStarted:
                if (_thinkingStartedAt is not null && _thinkingEndedAt is null) { _thinkingEndedAt = Clock.GetUtcNow(); }
                if (_activeThinking.Length > 0) { _needsThinkingSeparator = true; }
                _activeTools.Add(new ChatToolCallDto(
                    CallId: ev.CallId ?? Guid.NewGuid().ToString("N"),
                    ToolName: ev.ToolName ?? "tool",
                    ArgumentsJson: ev.ArgumentsJson ?? "{}",
                    Status: "running",
                    OutputPreview: null));
                break;

            case AgentTurnEventKind.ToolCallCompleted:
                {
                    var idx = _activeTools.FindIndex(t => string.Equals(t.CallId, ev.CallId, StringComparison.Ordinal));
                    var status = ev.Succeeded == false ? "failed" : "completed";
                    if (idx >= 0)
                    {
                        _activeTools[idx] = _activeTools[idx] with
                        {
                            Status = status,
                            OutputPreview = ev.Text,
                        };
                    }
                    else
                    {
                        _activeTools.Add(new ChatToolCallDto(
                            CallId: ev.CallId ?? Guid.NewGuid().ToString("N"),
                            ToolName: ev.ToolName ?? "tool",
                            ArgumentsJson: ev.ArgumentsJson ?? "{}",
                            Status: status,
                            OutputPreview: ev.Text));
                    }

                    break;
                }

            case AgentTurnEventKind.ToolApprovalRequested:
                {
                    var idx = _activeTools.FindIndex(t => string.Equals(t.CallId, ev.CallId, StringComparison.Ordinal));
                    if (idx >= 0)
                    {
                        _activeTools[idx] = _activeTools[idx] with { Status = "approval_required" };
                    }
                    else
                    {
                        _activeTools.Add(new ChatToolCallDto(
                            CallId: ev.CallId ?? Guid.NewGuid().ToString("N"),
                            ToolName: ev.ToolName ?? "tool",
                            ArgumentsJson: ev.ArgumentsJson ?? "{}",
                            Status: "approval_required",
                            OutputPreview: ev.Text));
                    }

                    break;
                }

            case AgentTurnEventKind.TaskProgressUpdated when ev.Progress is not null:
                _activeProgress = ev.Progress;
                break;

            case AgentTurnEventKind.QuotaUpdated when ev.Quota is not null:
                _activeQuota = ev.Quota;
                break;
        }

        if (_observers is not null)
        {
            await _observers.Notify(o => o.OnStreamEvent(ev));
        }
        if (signalSink is not null)
        {
            await signalSink.PublishAsync(
                Id,
                new ChatTurnStreamed(Id.Key, ev),
                ephemeral: true,
                ct);
        }
    }

    public async Task CompleteReplyAsync(string replyId, UiCardPayload[]? cards = null, string? modelId = null, CancellationToken ct = default)
    {
        if (!string.Equals(State.ActiveRunId, replyId, StringComparison.Ordinal))
        {
            return;
        }

        DisarmWatchdog();
        var replyText = _activeBuffer.ToString();
        var thinkingText = _activeThinking.Length > 0 ? _activeThinking.ToString() : null;
        int? thinkingDurationMs = _thinkingStartedAt is { } started
            ? Math.Max(100, (int)Math.Round(((_thinkingEndedAt ?? Clock.GetUtcNow()) - started).TotalMilliseconds))
            : null;
        var toolCalls = _activeTools.Count > 0 ? _activeTools.ToArray() : null;
        var finalProgress = _activeProgress;
        ClearActiveBuffers();

        var agentHandle = State.ActiveAgentHandle ?? State.Meta.LeadAgentHandle;
        (replyText, thinkingText) = SanitizeFinalReply(replyText, thinkingText);

        var mappedCards = MapCards(cards);
        if (mappedCards is { Length: > 0 })
        {
            IntoChatTelemetry.ChatCardsRendered.Add(mappedCards.Length);
        }

        var hyperlinks = ExtractHyperlinks(mappedCards, State.Messages.LastOrDefault(m => m.Role == "user" && !m.Deleted)?.AttachmentPaths);
        var visibleCards = mappedCards?.Where(static c => !string.Equals(c.Kind, "hyperlink", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (visibleCards is { Length: 0 })
        {
            visibleCards = null;
        }

        var assistantMsg = new ChatMessageDto(
            EntryId: replyId,
            Role: "assistant",
            AuthorId: agentHandle,
            AuthorName: agentHandle,
            Text: replyText,
            At: Clock.GetUtcNow(),
            Cards: visibleCards,
            ModelId: modelId,
            ThinkingText: thinkingText,
            ToolCalls: toolCalls,
            Progress: finalProgress,
            Hyperlinks: hyperlinks)
        {
            ThinkingDurationMs = thinkingDurationMs,
        };

        var updatedMessages = new List<ChatMessageDto>(State.Messages) { assistantMsg };
        var max = Math.Max(1, options.Value.MaxRecentMessages);
        if (updatedMessages.Count > max)
        {
            updatedMessages.RemoveRange(0, updatedMessages.Count - max);
        }

        var settled = State with
        {
            Messages = updatedMessages,
            Revision = State.Revision + 1,
            ActiveRunId = null,
            ActiveAgentHandle = null,
            ActiveInReplyTo = null,
            ActiveRunStartedAt = null,
        };

        var signals = new List<Signal> { new ConversationChanged(Id.Key, settled.Revision) };

        if (State.Meta.TrustPosture == ThreadTrustPosture.OwnerTrusted)
        {
            var lastUserPrompt = State.Messages.LastOrDefault(m => m.Role == "user" && !m.Deleted)?.Text ?? string.Empty;
            var transcriptBytes = Encoding.UTF8.GetBytes($"User: {lastUserPrompt}\nAssistant: {replyText}");
            StorageRef[] groundingRefs = [];
            if (cas is not null)
            {
                var put = await cas.PutAsync(transcriptBytes, "text/markdown", ct);
                groundingRefs =
                [
                    new StorageRef(
                        StorageUri.For("cloud", $"transcripts/{Id.Key}/{replyId}.md"),
                        put.Manifest.RootCid,
                        MediaType: "text/markdown"),
                ];
            }

            signals.Add(new EpisodeCaptured(
                Scope: State.Meta.MemoryScope,
                SourceSoftware: ChatSoftware.PackageId.FullName,
                SourceRef: $"{Id.Key}/{replyId}",
                Title: State.Meta.Title,
                VerbatimExcerpt: replyText.Length <= 280 ? replyText : replyText[..280],
                GroundingRefs: groundingRefs,
                OccurredAt: Clock.GetUtcNow()));
        }

        await SaveAndPublishAsync(settled, signals, ct);

        await Get<IChatHistory>(this.PeerId<IChatHistory>(ChatDefaults.HistoryDefaultKey))
            .TouchThreadAsync(Id.Key, replyText, assistantMsg.At, ct);

        if (settled.Messages.Count <= 2
            && State.Meta.TrustPosture == ThreadTrustPosture.OwnerTrusted
            && !string.IsNullOrWhiteSpace(replyText))
        {
            await TryRefineTitleWithLightModelAsync(settled, ct);
        }
    }

    private async Task TryRefineTitleWithLightModelAsync(ConversationState settled, CancellationToken ct)
    {
        var firstUser = settled.Messages.FirstOrDefault(static m => string.Equals(m.Role, "user", StringComparison.OrdinalIgnoreCase))?.Text;
        if (string.IsNullOrWhiteSpace(firstUser))
        {
            return;
        }

        try
        {
            using var titleCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            titleCts.CancelAfter(TimeSpan.FromSeconds(6));
            var light = Get<ILightModel>(this.PeerId<ILightModel>(ILightModel.DefaultKey));
            var prompt = $"Write a short 3 to 5 word title for this conversation. Return ONLY the title with no quotes or punctuation.\n\nUser: {firstUser}";
            var res = await light.AskAsync(prompt, "You generate concise chat titles.", titleCts.Token);
            var candidate = CleanGeneratedTitle(res.Text);
            if (!string.IsNullOrWhiteSpace(candidate)
                && !string.Equals(candidate, State.Meta.Title, StringComparison.Ordinal))
            {
                var renamed = State with
                {
                    Meta = State.Meta with { Title = candidate },
                    Revision = State.Revision + 1,
                };
                await SaveAndPublishAsync(renamed, [new ConversationChanged(Id.Key, renamed.Revision)], ct);
                await Get<IChatHistory>(this.PeerId<IChatHistory>(ChatDefaults.HistoryDefaultKey))
                    .RenameThreadAsync(Id.Key, candidate, ct);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ = ex;
        }
    }

    internal static (string CleanText, string? ThinkingText) SanitizeFinalReply(string rawText, string? existingThinking)
    {
        if (string.IsNullOrEmpty(rawText))
        {
            return (rawText, existingThinking);
        }

        const string closeTag = "</think>";
        const string openTag = "<think>";
        var closeIdx = rawText.LastIndexOf(closeTag, StringComparison.OrdinalIgnoreCase);
        if (closeIdx < 0)
        {
            return (rawText.Replace(openTag, string.Empty, StringComparison.OrdinalIgnoreCase), existingThinking);
        }

        var leakedReasoning = rawText[..closeIdx]
            .Replace(openTag, string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace(closeTag, string.Empty, StringComparison.OrdinalIgnoreCase)
            .Trim();
        var cleanAfter = rawText[(closeIdx + closeTag.Length)..].TrimStart();
        var mergedThinking = string.IsNullOrWhiteSpace(leakedReasoning)
            ? existingThinking
            : string.IsNullOrWhiteSpace(existingThinking)
                ? leakedReasoning
                : $"{existingThinking.TrimEnd()}\n\n{leakedReasoning}";
        return (cleanAfter, mergedThinking);
    }

    private static string? CleanGeneratedTitle(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var firstLine = raw.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? string.Empty;
        firstLine = firstLine.Trim('"', '\'', '`', '*', '#', '-', ' ', '.', ':', '!');
        if (firstLine.Length is < 2 or > 52)
        {
            return null;
        }

        return firstLine;
    }

    public Task FailReplyAsync(string replyId, string error, CancellationToken ct = default)
    {
        AgentTurnFailure failure;
        if (ComputeQuotaParser.TryParseErrorText(error, out var quotaNotice) && quotaNotice is not null)
        {
            _activeQuota = quotaNotice;
            failure = new AgentTurnFailure(
                Code: AgentTurnErrorCodes.ProviderBillingLimit,
                UserMessage: ComputeQuotaParser.FormatUserMessage(quotaNotice),
                TechnicalDetail: error);
        }
        else if (!string.IsNullOrWhiteSpace(error)
            && error.Contains(AgentTurnErrorCodes.NoProviderConfigured, StringComparison.OrdinalIgnoreCase))
        {
            failure = new AgentTurnFailure(
                Code: AgentTurnErrorCodes.NoProviderConfigured,
                UserMessage: "No AI model provider is configured yet. Open Settings to connect an API key or select a local model.",
                TechnicalDetail: error);
        }
        else if (!string.IsNullOrWhiteSpace(error)
            && error.Contains("timed out", StringComparison.OrdinalIgnoreCase))
        {
            failure = new AgentTurnFailure(
                Code: AgentTurnErrorCodes.TurnTimedOut,
                UserMessage: "The response timed out before finishing. Check whether it completed, retry, or switch models.",
                TechnicalDetail: error);
        }
        else
        {
            var detail = string.IsNullOrWhiteSpace(error) ? "Unknown error." : error;
            failure = new AgentTurnFailure(
                Code: AgentTurnErrorCodes.UnknownError,
                UserMessage: $"Couldn't complete reply: {detail}",
                TechnicalDetail: detail);
        }

        return FailReplyAsync(replyId, failure, ct);
    }

    public async Task FailReplyAsync(string replyId, AgentTurnFailure failure, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(failure);
        if (!string.Equals(State.ActiveRunId, replyId, StringComparison.Ordinal))
        {
            return;
        }

        DisarmWatchdog();

        var thinkingText = _activeThinking.Length > 0 ? _activeThinking.ToString() : null;
        int? thinkingDurationMs = _thinkingStartedAt is { } started
            ? Math.Max(100, (int)Math.Round(((_thinkingEndedAt ?? Clock.GetUtcNow()) - started).TotalMilliseconds))
            : null;
        var finalProgress = _activeProgress;
        var userMessage = string.IsNullOrWhiteSpace(failure.UserMessage)
            ? "Couldn't complete the reply. Please try again."
            : failure.UserMessage;
        var errorCode = string.IsNullOrWhiteSpace(failure.Code)
            ? AgentTurnErrorCodes.UnknownError
            : failure.Code;
        var errorDetail = string.IsNullOrWhiteSpace(failure.TechnicalDetail)
            ? userMessage
            : failure.TechnicalDetail;

        ChatToolCallDto[]? toolCalls = _activeTools.Count > 0
            ? _activeTools
                .Select(tc => string.Equals(tc.Status, "running", StringComparison.OrdinalIgnoreCase)
                    ? tc with
                    {
                        Status = "failed",
                        OutputPreview = string.IsNullOrWhiteSpace(tc.OutputPreview) ? userMessage : tc.OutputPreview,
                    }
                    : tc)
                .ToArray()
            : null;

        ClearActiveBuffers();

        if (ComputeQuotaParser.TryParseErrorText(errorDetail, out var parsedQuota) && parsedQuota is not null)
        {
            _activeQuota = parsedQuota;
        }

        var agentHandle = State.ActiveAgentHandle ?? State.Meta.LeadAgentHandle;
        var errorMsg = new ChatMessageDto(
            EntryId: replyId,
            Role: "assistant",
            AuthorId: agentHandle,
            AuthorName: agentHandle,
            Text: userMessage,
            At: Clock.GetUtcNow(),
            ModelId: "system/diagnostic",
            ThinkingText: thinkingText,
            ToolCalls: toolCalls,
            Progress: finalProgress)
        {
            ThinkingDurationMs = thinkingDurationMs,
            ErrorCode = errorCode,
            ErrorDetail = errorDetail,
            IsError = true,
        };

        var updatedMessages = new List<ChatMessageDto>(State.Messages) { errorMsg };
        var max = Math.Max(1, options.Value.MaxRecentMessages);
        if (updatedMessages.Count > max)
        {
            updatedMessages.RemoveRange(0, updatedMessages.Count - max);
        }

        var next = State with
        {
            Messages = updatedMessages,
            ActiveRunId = null,
            ActiveAgentHandle = null,
            ActiveInReplyTo = null,
            ActiveRunStartedAt = null,
            Revision = State.Revision + 1,
        };
        await SaveAndPublishAsync(next, [new ConversationChanged(Id.Key, next.Revision)], ct);
    }

    public async Task RetryTurnAsync(string? failedEntryId = null, CancellationToken ct = default)
    {
        RequireAuthorizedCaller(null, null);
        if (State.ActiveRunId is not null)
        {
            return;
        }

        var searchEnd = State.Messages.Count - 1;
        if (!string.IsNullOrWhiteSpace(failedEntryId))
        {
            var failedIdx = State.Messages.FindIndex(m => string.Equals(m.EntryId, failedEntryId, StringComparison.Ordinal));
            if (failedIdx >= 0)
            {
                searchEnd = failedIdx - 1;
            }
        }

        ChatMessageDto? targetUser = null;
        for (var i = searchEnd; i >= 0; i--)
        {
            var candidate = State.Messages[i];
            if (string.Equals(candidate.Role, "user", StringComparison.OrdinalIgnoreCase) && !candidate.Deleted)
            {
                targetUser = candidate;
                break;
            }
        }

        if (targetUser is null)
        {
            return;
        }

        var routedAgents = State.Meta.RoutedAgentsFor(ExtractMentions(targetUser.Text));
        if (routedAgents.Length == 0)
        {
            return;
        }

        var turnAuthority = BuildTurnAuthority();
        var dispatchedTurns = new List<AgentTurnRequested>(routedAgents.Length);
        foreach (var agentHandle in routedAgents)
        {
            dispatchedTurns.Add(new AgentTurnRequested(
                ConversationId: Id.Key,
                UserEntryId: targetUser.EntryId,
                AgentHandle: agentHandle,
                Prompt: targetUser.Text,
                Authority: turnAuthority,
                ReplySink: Id,
                ExplicitModel: State.Meta.ExplicitModel,
                AttachmentPaths: targetUser.AttachmentPaths));
        }

        var next = State with { Revision = State.Revision + 1 };
        var signals = new List<Signal>(1 + dispatchedTurns.Count)
        {
            new ConversationChanged(Id.Key, next.Revision),
        };
        signals.AddRange(dispatchedTurns);
        await SaveAndPublishAsync(next, signals, ct);

        if (turnDispatcher is not null)
        {
            var history = State.Messages
                .Where(static m => !m.Deleted
                    && !m.IsError
                    && !string.Equals(m.ModelId, "system/diagnostic", StringComparison.OrdinalIgnoreCase))
                .Select(static m => new ChatTurnMessage(m.Role, m.AuthorName, m.Text))
                .ToArray();
            foreach (var req in dispatchedTurns)
            {
                await turnDispatcher.DispatchAsync(Id.Brain, req, history, ct);
            }
        }
    }

    public async Task StopActiveTurnAsync(CancellationToken ct = default)
    {
        RequireAuthorizedCaller(null, null);
        if (State.ActiveRunId is not { } runId)
        {
            return;
        }

        DisarmWatchdog();
        ClearActiveBuffers();
        var next = State with
        {
            ActiveRunId = null,
            ActiveAgentHandle = null,
            ActiveInReplyTo = null,
            ActiveRunStartedAt = null,
            Revision = State.Revision + 1,
        };

        var cancelSignal = new AgentTurnCancelled(Id.Key, runId, Id);
        await SaveAndPublishAsync(next, [
            new ConversationChanged(Id.Key, next.Revision),
            cancelSignal,
        ], ct);

        if (turnDispatcher is not null)
        {
            await turnDispatcher.CancelAsync(Id.Brain, cancelSignal, ct);
        }
    }

    public async Task SetExplicitModelAsync(ModelId? explicitModel, CancellationToken ct = default)
    {
        RequireAuthorizedCaller(null, null);
        var next = State with
        {
            Meta = State.Meta with { ExplicitModel = explicitModel },
            Revision = State.Revision + 1,
        };
        await SaveAndPublishAsync(next, [new ConversationChanged(Id.Key, next.Revision)], ct);
    }

    public async Task RenameAsync(string title, CancellationToken ct = default)
    {
        RequireAuthorizedCaller(null, null);
        if (string.IsNullOrWhiteSpace(title))
        {
            return;
        }

        var clean = title.Trim();
        var next = State with
        {
            Meta = State.Meta with { Title = clean },
            Revision = State.Revision + 1,
        };
        await SaveAndPublishAsync(next, [new ConversationChanged(Id.Key, next.Revision)], ct);
        var historyGrain = Get<IChatHistory>(this.PeerId<IChatHistory>(ChatDefaults.HistoryDefaultKey));
        await historyGrain.RenameThreadAsync(Id.Key, clean, ct);
    }

    private static ChatHyperlinkDto[]? ExtractHyperlinks(ChatCardStateDto[]? cards, string[]? attachments)
    {
        var list = new List<ChatHyperlinkDto>();
        if (cards is not null)
        {
            foreach (var c in cards)
            {
                if (string.Equals(c.Kind, "hyperlink", StringComparison.OrdinalIgnoreCase))
                {
                    c.Fields.TryGetValue("brandAsset", out var brandAsset);
                    c.Fields.TryGetValue("appId", out var appId);
                    if (!c.Fields.TryGetValue("path", out var path) || string.IsNullOrWhiteSpace(path))
                    {
                        c.Fields.TryGetValue("documentPath", out path);
                    }

                    var assoc = !string.IsNullOrWhiteSpace(path) ? FileAssociationCatalog.Resolve(path) : null;
                    var resolvedAppId = !string.IsNullOrWhiteSpace(appId) ? appId.Trim() : assoc?.AppId ?? "gridcraft";
                    var targetUri = !string.IsNullOrWhiteSpace(path)
                        ? $"{resolvedAppId}?doc={Uri.EscapeDataString(path.Trim())}"
                        : resolvedAppId;

                    list.Add(new ChatHyperlinkDto(
                        Key: $"pill:link:{c.CardId}",
                        Label: c.Title,
                        BrandAsset: brandAsset ?? assoc?.IconAsset ?? "assets/brands/artcraft/gridcraft.png",
                        AppIcon: resolvedAppId,
                        TargetUri: targetUri));
                }
            }
        }

        if (attachments is not null)
        {
            foreach (var att in attachments)
            {
                if (string.IsNullOrWhiteSpace(att))
                {
                    continue;
                }

                var fileName = Path.GetFileName(att);
                var assoc = FileAssociationCatalog.Resolve(fileName);
                list.Add(new ChatHyperlinkDto(
                    Key: $"pill:att:{fileName}",
                    Label: $"@{fileName}",
                    BrandAsset: assoc.IconAsset,
                    AppIcon: assoc.AppId,
                    TargetUri: $"{assoc.AppId}?doc={Uri.EscapeDataString(att.Trim())}"));
            }
        }

        return list.Count > 0 ? [.. list] : null;
    }

    internal async Task SaveAndPublishAsync(ConversationState next, IReadOnlyList<Signal> signals, CancellationToken ct)
    {
        await Save(next, signals);
        if (_observers is not null)
        {
            await _observers.Notify(o => o.OnConversationChanged(next.Revision));
        }
        if (signalSink is not null)
        {
            for (var i = 0; i < signals.Count; i++)
            {
                await signalSink.PublishAsync(Id, signals[i], ephemeral: false, ct);
            }
        }
    }

    private string RequireAuthorizedCaller(string? explicitAccount, string? explicitBrainId)
    {
        var callerAccount = explicitAccount ?? Id.Brain.Value;
        var callerBrain = explicitBrainId ?? Id.Brain.Value;

        if (State.Meta.TrustPosture != ThreadTrustPosture.CrossBrainShared)
        {
            return callerAccount;
        }

        if (string.Equals(callerBrain, State.Meta.OwnerBrainId, StringComparison.OrdinalIgnoreCase)
            || string.Equals(callerAccount, State.Meta.OwnerBrainId, StringComparison.OrdinalIgnoreCase))
        {
            return callerAccount;
        }

        var isParticipant = State.Meta.Participants.Any(p =>
            string.Equals(p.Brain.Value, callerBrain, StringComparison.OrdinalIgnoreCase)
            || string.Equals(p.Account.Value, callerAccount, StringComparison.OrdinalIgnoreCase));

        if (!isParticipant)
        {
            throw new UnauthorizedAccessException($"Caller '{callerAccount}' ({callerBrain}) is not an authorized participant of shared room '{State.Meta.Title}'.");
        }

        return callerAccount;
    }

    private static string DeriveAutoTitle(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return "New chat";
        }

        var collapsed = string.Join(' ', text.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        collapsed = collapsed.TrimStart('#', '*', '-', '>', '`', ' ');
        if (collapsed.Length <= 44)
        {
            return collapsed.Length > 0 ? collapsed : "New chat";
        }

        var cut = collapsed.LastIndexOf(' ', 44);
        var slice = cut >= 16 ? collapsed[..cut] : collapsed[..44];
        return slice.TrimEnd() + "…";
    }

    private static string[] ExtractMentions(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        foreach (Match match in MentionPattern().Matches(text))
        {
            var handle = match.Groups[1].Value;
            if (seen.Add(handle))
            {
                result.Add(handle);
            }
        }

        return [.. result];
    }

    private static ChatCardStateDto[]? MapCards(UiCardPayload[]? cards)
    {
        if (cards is not { Length: > 0 })
        {
            return null;
        }

        var mapped = new ChatCardStateDto[cards.Length];
        for (var i = 0; i < cards.Length; i++)
        {
            var c = cards[i];
            var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var cardId = c.Title;
            if (!string.IsNullOrWhiteSpace(c.JsonPayload))
            {
                try
                {
                    using var doc = JsonDocument.Parse(c.JsonPayload);
                    if (doc.RootElement.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var prop in doc.RootElement.EnumerateObject())
                        {
                            if (string.Equals(prop.Name, "cardId", StringComparison.OrdinalIgnoreCase) && prop.Value.ValueKind == JsonValueKind.String)
                            {
                                cardId = prop.Value.GetString() ?? cardId;
                            }
                            else
                            {
                                fields[prop.Name] = prop.Value.ValueKind == JsonValueKind.String
                                    ? prop.Value.GetString() ?? string.Empty
                                    : prop.Value.GetRawText();
                            }
                        }
                    }
                }
                catch (JsonException)
                {
                    fields["payload"] = c.JsonPayload;
                }
            }

            mapped[i] = new ChatCardStateDto(cardId, c.Kind, c.Title, fields);
        }

        return mapped;
    }
}
