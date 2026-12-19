using System.Text.Json.Serialization;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Models;
using Orleans;

namespace IntoChat.OS.Modules.Flutter.Conversations;

public sealed record SeatedAgentSummary(
    string AgentId,
    string DisplayName,
    string? Handle = null,
    string? MemoryScopeKey = null,
    bool IsLead = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ModelId? Model = null);

[GenerateSerializer, Alias("conversation.reply-handle")]
public sealed record ReplyHandle(
    [property: Id(0)] string ReplyId,
    [property: Id(1)] EntryId EntryId,
    [property: Id(2)] string AgentHandle,
    [property: Id(3)] long Revision);

[GenerateSerializer, Alias("conversation.turn-slice")]
public sealed record TurnSlice(
    [property: Id(0)] ReplyHandle Reply,
    [property: Id(1)] long PriorRevision,
    [property: Id(2)] ThreadTrustPosture TrustPosture,
    [property: Id(3)] string? Title,
    [property: Id(4)] AgentDefinition? SeatedAgent,
    [property: Id(5)] Said? CurrentSaid,
    [property: Id(6)] string? LatestSummary,
    [property: Id(7)] EntryId? SummaryUpTo,
    [property: Id(8)] ConversationEntry[] PostSummaryEntries,
    [property: Id(9)] bool AlreadyAnswered = false);

public sealed record ConversationState(
    ConversationId Id,
    long Revision,
    Participant[] Participants,
    ConversationEntry[] Entries,
    AgentRun? Active,
    AgentRun[] Runs,
    bool Blocked,
    string[] Contexts)
{
    public EntryId? Replacing { get; init; }
    public string? BlockedReason { get; init; }
    public ThreadTrustPosture TrustPosture { get; init; } = ThreadTrustPosture.OwnerTrusted;
    public ThreadKind Kind { get; init; } = ThreadKind.DirectAssistant;
    public string? Title { get; init; }
    public string? LeadAgentId { get; init; }
    public PinnedScreen[] PinnedScreens { get; init; } = [];
    public string[] PresentAccounts { get; init; } = [];
    public SeatedAgentSummary[] SeatedAgents { get; init; } = [];
    public string? HandoffLimitNotice { get; init; }
    public bool Archived { get; init; }

    public ConversationView ToView(ConversationEntry[]? filteredEntries = null)
        => new(Id, Revision, Participants, filteredEntries ?? Entries, Active, Runs, Blocked, Contexts)
        {
            Replacing = Replacing,
            BlockedReason = BlockedReason,
            TrustPosture = TrustPosture,
            Kind = Kind,
            Title = Title,
            LeadAgentId = LeadAgentId,
            PinnedScreens = PinnedScreens,
            PresentAccounts = PresentAccounts,
            SeatedAgents = SeatedAgents,
            HandoffLimitNotice = HandoffLimitNotice,
        };
}

public sealed record ConversationView(
    ConversationId Id,
    long Revision,
    Participant[] Participants,
    ConversationEntry[] Entries,
    AgentRun? Active,
    AgentRun[] Runs,
    bool Blocked,
    string[] Contexts)
{
    public EntryId? Replacing { get; init; }
    public string? BlockedReason { get; init; }
    public ThreadTrustPosture TrustPosture { get; init; } = ThreadTrustPosture.OwnerTrusted;
    public ThreadKind Kind { get; init; } = ThreadKind.DirectAssistant;
    public string? Title { get; init; }
    public string? LeadAgentId { get; init; }
    public PinnedScreen[] PinnedScreens { get; init; } = [];
    public string[] PresentAccounts { get; init; } = [];
    public SeatedAgentSummary[] SeatedAgents { get; init; } = [];
    public string? HandoffLimitNotice { get; init; }
}
