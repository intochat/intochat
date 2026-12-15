using System.ComponentModel;
using DigitalBrain.Access;
using DigitalBrain.Contracts;
using Orleans;

namespace IntoChat.OS.Modules.AI.Memory;

/// <summary>
/// Unified single-hop pre-turn memory pack combining standing owner rules, frozen working-memory profile slice,
/// RelateDB graph context, and bilingual Qdrant/hybrid episodic hits.
/// </summary>
[GenerateSerializer, Alias("ai.brain-memory.turn-pack")]
public sealed record BrainMemoryTurnPack(
    [property: Id(0)] string[] StandingRules,
    [property: Id(1)] string[] LearnedPreferences,
    [property: Id(2)] string[] RecalledLines,
    [property: Id(3)] string FormattedInstructionsBlock);

/// <summary>
/// Unified search hit across scoped facts/notes/episodes (<see cref="IMemory"/>) and per-memory episodic grains (<see cref="IPersonalMemory"/>).
/// </summary>
[GenerateSerializer, Alias("ai.brain-memory.hit")]
public sealed record BrainMemoryHit(
    [property: Id(0)] string Id,
    [property: Id(1)] string Kind,
    [property: Id(2)] string Title,
    [property: Id(3)] string Snippet,
    [property: Id(4)] double Score,
    [property: Id(5)] DateTimeOffset? OccurredAt = null);

/// <summary>
/// Expanded authoritative detail for one recalled memory pointer (<c>scope#id</c> or <c>MemoryId</c>).
/// </summary>
[GenerateSerializer, Alias("ai.brain-memory.detail")]
public sealed record BrainMemoryDetail(
    [property: Id(0)] string Id,
    [property: Id(1)] string Kind,
    [property: Id(2)] string Title,
    [property: Id(3)] string Body,
    [property: Id(4)] string[] Decisions,
    [property: Id(5)] string[] ActionItems);

/// <summary>
/// Unified Memory Bounded Context facade (<c>ai.brain-memory</c>) exposing 6 compact model-facing tools (~650 tokens total)
/// plus single-hop turn preload and rolling daily episode consolidation without multi-silo write amplification.
/// </summary>
[NeuronAlias(NeuronType), DefaultNeuronType(NeuronType), DefaultNeuronKey(DefaultKey)]
[MemoryScoped]
[Description("Unified brain memory: search episodes/calls/meetings/facts, open memory details, save facts or standing rules, manage working notes, and fetch collaborator briefs.")]
public interface IBrainMemory
{
    const string NeuronType = "ai.brain-memory";
    const string DefaultKey = "main";

    [Description("Search memories (conversations, calls, meetings, recordings, facts, and preferences) by query and optional person or ISO date window.")]
    [CoreTool, ReadOnlyCall, Interleaves]
    Task<BrainMemoryHit[]> SearchMemory(
        string query,
        string? person = null,
        string? fromIso = null,
        string? toIso = null,
        int limit = 8,
        CancellationToken ct = default);

    [Description("Open full details, transcript excerpts, decisions, and action items for a memory hit id or ref.")]
    [ReadOnlyCall, Interleaves]
    [CoreTool]
    Task<BrainMemoryDetail?> ReadMemoryDetail(string memoryIdOrRef, CancellationToken ct = default);

    [Description("Save a durable fact, user preference, or standing rule ('fact', 'preference', or 'rule').")]
    [CoreTool]
    Task<string> RememberFactOrRule(
        string subject,
        string text,
        string kind = "fact",
        string scope = "owner",
        int importance = 7,
        CancellationToken ct = default);

    [Description("Forget and delete a memory entry, fact, or note by id.")]
    Task<bool> ForgetMemory(string memoryIdOrItemId, CancellationToken ct = default);

    [Description("Read or update the active working-memory scratchpad or user profile note ('scratchpad' or 'user'). Omit content to read.")]
    Task<string> UpsertWorkingNote(string slice = "scratchpad", string? content = null, CancellationToken ct = default);

    [Description("Fetch a collaborator brief (organization, shared meetings, and open commitments) by name or email.")]
    [ReadOnlyCall, Interleaves]
    [CoreTool]
    Task<PersonBriefResult?> PersonBrief(string nameOrEmail, CancellationToken ct = default);

    /// <summary>Single-hop pre-turn memory assembly for <c>AgentTurnEngineNeuron</c>, <c>AgentAskNeuron</c>, and <c>VoiceContextAssembler</c>.</summary>
    [Internal]
    [ReadOnlyCall, Interleaves]
    Task<BrainMemoryTurnPack> AssembleTurnPack(
        string query,
        string? activeScope = "owner",
        int limit = 8,
        CancellationToken ct = default);

    /// <summary>Single-pass post-turn consolidation appending to a rolling daily conversation episode without duplicate per-turn grains.</summary>
    [Internal]
    Task RecordSettledTurn(
        string conversationId,
        string runId,
        string agentId,
        string? userText,
        string? replyText,
        string? memoryScopeKey = null,
        string? squadScopeKey = null,
        CancellationToken ct = default);
}
