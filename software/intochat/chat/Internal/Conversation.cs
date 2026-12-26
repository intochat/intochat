using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using IntoChat.AI.Memory;
using IntoChat.AI.Models;
using IntoChat.Capabilities.Cas;
using IntoChat.Invocation;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.Memory;
using IntoChat.Sdk.Storage;
using Microsoft.Extensions.Options;
using Orleans.Runtime;

namespace IntoChat.Chat.Internal;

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
    [property: Id(5)] string? ActiveInReplyTo = null)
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
    IGrainSignalSink? signalSink = null) : Neuron<ConversationState>(state), IConversation
{
    private readonly StringBuilder _activeBuffer = new();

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
            ActiveStreamBuffer: State.ActiveRunId is not null ? _activeBuffer.ToString() : null));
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

        // Non-negotiable trust invariant: CrossBrainShared rooms NEVER grant OwnerTrusted memory or host tool authority!
        var turnAuthority = State.Meta.TrustPosture == ThreadTrustPosture.CrossBrainShared
            ? AgentTurnAuthority.SharedRoomOnly(State.Meta.Title)
            : AgentTurnAuthority.OwnerTrusted(State.Meta.Kind == ThreadKind.SpecialistAssistant
                ? $"agent:{State.Meta.LeadAgentHandle}"
                : "owner");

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

        var next = State with { Messages = updatedMessages, Revision = State.Revision + 1 };
        var signals = new List<Signal> { new ChatMessagePosted(Id.Key, msg) };

        if (command.TriggerAssistant)
        {
            var mentioned = command.MentionedHandles is { Length: > 0 }
                ? command.MentionedHandles
                : ExtractMentions(command.Text);

            foreach (var agentHandle in State.Meta.RoutedAgentsFor(mentioned))
            {
                signals.Add(new AgentTurnRequested(
                    ConversationId: Id.Key,
                    UserEntryId: msg.EntryId,
                    AgentHandle: agentHandle,
                    Prompt: msg.Text,
                    Authority: turnAuthority,
                    ReplySink: Id,
                    ExplicitModel: State.Meta.ExplicitModel,
                    AttachmentPaths: msg.AttachmentPaths));
            }
        }

        await SaveAndPublishAsync(next, signals, ct);
        return msg;
    }

    public async Task<string> BeginReplyAsync(string agentHandle, string? inReplyToEntryId = null, CancellationToken ct = default)
    {
        var replyId = $"r-{Guid.NewGuid():N}";
        _activeBuffer.Clear();
        var next = State with
        {
            ActiveRunId = replyId,
            ActiveAgentHandle = string.IsNullOrWhiteSpace(agentHandle) ? State.Meta.LeadAgentHandle : agentHandle.Trim(),
            ActiveInReplyTo = inReplyToEntryId,
            Revision = State.Revision + 1,
        };
        await Save(next, new ConversationChanged(Id.Key, next.Revision));
        return replyId;
    }

    public Task StreamDeltaAsync(string replyId, string chunk, CancellationToken ct = default)
    {
        if (string.Equals(State.ActiveRunId, replyId, StringComparison.Ordinal) && !string.IsNullOrEmpty(chunk))
        {
            _activeBuffer.Append(chunk);
        }

        return Task.CompletedTask;
    }

    public async Task CompleteReplyAsync(string replyId, UiCardPayload[]? cards = null, string? modelId = null, CancellationToken ct = default)
    {
        if (!string.Equals(State.ActiveRunId, replyId, StringComparison.Ordinal))
        {
            return;
        }

        var replyText = _activeBuffer.ToString();
        _activeBuffer.Clear();

        var agentHandle = State.ActiveAgentHandle ?? State.Meta.LeadAgentHandle;
        var mappedCards = MapCards(cards);
        var assistantMsg = new ChatMessageDto(
            EntryId: replyId,
            Role: "assistant",
            AuthorId: agentHandle,
            AuthorName: agentHandle,
            Text: replyText,
            At: Clock.GetUtcNow(),
            Cards: mappedCards,
            ModelId: modelId);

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
        };

        var signals = new List<Signal> { new ConversationChanged(Id.Key, settled.Revision) };

        if (State.Meta.TrustPosture == ThreadTrustPosture.OwnerTrusted)
        {
            var lastUserPrompt = State.Messages.LastOrDefault(m => m.Role == "user")?.Text ?? string.Empty;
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
    }

    public async Task FailReplyAsync(string replyId, string error, CancellationToken ct = default)
    {
        if (!string.Equals(State.ActiveRunId, replyId, StringComparison.Ordinal))
        {
            return;
        }

        _activeBuffer.Clear();
        var next = State with
        {
            ActiveRunId = null,
            ActiveAgentHandle = null,
            ActiveInReplyTo = null,
            Revision = State.Revision + 1,
        };
        await Save(next, new ConversationChanged(Id.Key, next.Revision));
    }

    public async Task StopActiveTurnAsync(CancellationToken ct = default)
    {
        RequireAuthorizedCaller(null, null);
        if (State.ActiveRunId is not { } runId)
        {
            return;
        }

        _activeBuffer.Clear();
        var next = State with
        {
            ActiveRunId = null,
            ActiveAgentHandle = null,
            ActiveInReplyTo = null,
            Revision = State.Revision + 1,
        };

        await SaveAndPublishAsync(next, [
            new ConversationChanged(Id.Key, next.Revision),
            new AgentTurnCancelled(Id.Key, runId, Id),
        ], ct);
    }

    internal async Task SaveAndPublishAsync(ConversationState next, IReadOnlyList<Signal> signals, CancellationToken ct)
    {
        await Save(next, signals);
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
