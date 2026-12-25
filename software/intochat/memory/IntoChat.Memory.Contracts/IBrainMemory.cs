using System.ComponentModel;
using IntoChat.Access;
using IntoChat.Contracts;

namespace IntoChat.Modules.AI.Memory;

[GenerateSerializer, Alias("ai.brain-memory.turn-pack")]
public sealed record BrainMemoryTurnPack(
    [property: Id(0)] string[] StandingRules, [property: Id(1)] string[] LearnedPreferences,
    [property: Id(2)] string[] RecalledLines, [property: Id(3)] string FormattedInstructionsBlock);

[GenerateSerializer, Alias("ai.brain-memory.hit")]
public sealed record BrainMemoryHit(
    [property: Id(0)] string Id, [property: Id(1)] string Kind, [property: Id(2)] string Title,
    [property: Id(3)] string Snippet, [property: Id(4)] double Score, [property: Id(5)] DateTimeOffset? OccurredAt = null);

[GenerateSerializer, Alias("ai.brain-memory.detail")]
public sealed record BrainMemoryDetail(
    [property: Id(0)] string Id, [property: Id(1)] string Kind, [property: Id(2)] string Title,
    [property: Id(3)] string Body, [property: Id(4)] string[] Decisions, [property: Id(5)] string[] ActionItems);

[GenerateSerializer, Alias("ai.brain-memory.person-brief")]
public sealed record PersonBriefResult(
    [property: Id(0)] string Name, [property: Id(1)] string? Email, [property: Id(2)] string? Organization,
    [property: Id(3)] int SharedMeetingCount, [property: Id(4)] string[] RecentMeetings, [property: Id(5)] string[] OpenCommitments);

[NeuronAlias(NeuronType), DefaultNeuronType(NeuronType), DefaultNeuronKey(DefaultKey)]
[MemoryScoped]
[Description("Unified brain memory: search episodes/calls/meetings/facts, open memory details, save facts or standing rules, manage working notes, and fetch collaborator briefs.")]
public interface IBrainMemory
{
    const string NeuronType = "ai.brain-memory";
    const string DefaultKey = "main";

    [Description("Search memories (conversations, calls, meetings, recordings, facts, and preferences) by query and optional person or ISO date window.")]
    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    Task<BrainMemoryHit[]> SearchMemory(string query, string? person = null, string? fromIso = null, string? toIso = null, int limit = 8, CancellationToken ct = default);

    [Description("Open full details, transcript excerpts, decisions, and action items for a memory hit id or ref.")]
    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    Task<BrainMemoryDetail?> ReadMemoryDetail(string memoryIdOrRef, CancellationToken ct = default);

    [Description("Expand semantically related neighbor memories for a given memory id.")]
    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    Task<BrainMemoryHit[]> ExpandMemoryNeighbors(string memoryId, int limit = 6, CancellationToken ct = default);

    [Description("Read the verbatim raw transcript stored in CAS for a memory id, falling back to its summary content.")]
    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    Task<string?> ReadMemoryTranscript(string memoryId, CancellationToken ct = default);

    [Description("Update an existing memory entry's subject, text, and optional kind or importance.")]
    Task<bool> UpdateMemory(string memoryId, string subject, string text, string? kind = null, int? importance = null, CancellationToken ct = default);

    [Description("Import memories from an archive payload ('ics', 'plaud', or 'json') into the given scope.")]
    Task<int> ImportMemoryArchive(string format, string payload, string scope = "owner", CancellationToken ct = default);

    [Description("Save a durable fact, user preference, or standing rule ('fact', 'preference', or 'rule').")]
    Task<string> RememberFactOrRule(string subject, string text, string kind = "fact", string scope = "owner", int importance = 7, CancellationToken ct = default);

    [Description("Forget and delete a memory entry, fact, or note by id.")]
    Task<bool> ForgetMemory(string memoryIdOrItemId, CancellationToken ct = default);

    [Description("Read or update the active working-memory scratchpad or user profile note ('scratchpad' or 'user'). Omit content to read.")]
    Task<string> UpsertWorkingNote(string slice = "scratchpad", string? content = null, CancellationToken ct = default);

    [Description("Fetch a collaborator brief (organization, shared meetings, and open commitments) by name or email.")]
    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    Task<PersonBriefResult?> PersonBrief(string nameOrEmail, CancellationToken ct = default);

    [Internal, Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    Task<BrainMemoryTurnPack> AssembleTurnPack(string query, string? activeScope = "owner", int limit = 8, CancellationToken ct = default);

    [Internal]
    Task RecordSettledTurn(
        string conversationId, string runId, string agentId, string? userText, string? replyText,
        string? memoryScopeKey = null, string? squadScopeKey = null, CancellationToken ct = default);
}
