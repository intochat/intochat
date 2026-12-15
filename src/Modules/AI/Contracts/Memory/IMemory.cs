using System.ComponentModel;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.AI.Memory;

public enum MemoryTrust
{
    Agent = 0,
    Owner = 1,
}

public sealed record MemoryEpisode(
    string Id,
    string Agent,
    string Summary,
    int Importance,
    DateTimeOffset RecordedAt);

public sealed record MemoryFact(
    string Id,
    string Subject,
    string Text,
    int Importance,
    DateTimeOffset RecordedAt);

public sealed record MemoryGraphEdge(
    string SourceEntity,
    string TargetEntity,
    string Relation,
    double Weight = 1.0);

public sealed record MemoryNote(
    string Id,
    string Kind,
    string Scope,
    MemoryTrust Trust,
    string Subject,
    string Body,
    int Importance,
    DateTimeOffset RecordedAt,
    float[]? Embedding = null,
    string[]? Entities = null);

public sealed record MemoryRecallHit(
    string Id,
    string Kind,
    string Text,
    double Score);

public sealed record MemoryRecallPack(
    MemoryNote[] OwnerRules,
    MemoryRecallHit[] RecalledItems);

public sealed record MemorySnapshot(
    long Revision,
    MemoryEpisode[] Episodes,
    MemoryFact[] Facts)
{
    public MemoryNote[] Notes { get; init; } = [];
    public MemoryGraphEdge[] Edges { get; init; } = [];
}

/// <summary>One rung-1 hit: a short snippet and a <see cref="Ref"/> (<c>{scope}#{id}</c>) that <see cref="IMemory.Expand"/> opens.</summary>
public sealed record MemorySearchHit(
    string Ref,
    string Scope,
    string Kind,
    string Snippet,
    double Score,
    DateTimeOffset RecordedAt);

/// <summary>Rung 2: the whole item behind a hit plus the items linked to it by entity, subject, graph edge or time.</summary>
public sealed record MemoryExpansion(
    string Ref,
    string Scope,
    string Kind,
    string Text,
    MemorySearchHit[] Neighbors);

public sealed record MemoryTranscriptEntry(
    string EntryId,
    string Speaker,
    DateTimeOffset At,
    string Text);

/// <summary>Rung 3: the exact bounded window of one turn read from an owner-trusted conversation log.</summary>
public sealed record MemoryTranscript(
    string ConversationId,
    string TurnId,
    MemoryTranscriptEntry[] Entries,
    bool Truncated);

[DigitalBrain.Signal("ai.memory.changed")]
public sealed record MemoryChanged(
    long Revision,
    int EpisodeCount,
    int FactCount) : DigitalBrain.Signal
{
    public int NoteCount { get; init; }
}

[NeuronAlias("ai.memory"), DefaultNeuronType("ai.memory"), DefaultNeuronKey(DefaultKey)]
[MemoryScoped]
[Description("Durable hybrid memory of owner preferences, facts, episodes, and entity links for a brain, persisted locally with zero external database dependency.")]
public interface IMemory
{
    const string DefaultKey = "memory";

    [DigitalBrain.Contracts.ReadOnlyCall, DigitalBrain.Contracts.Interleaves]
    Task<MemorySnapshot> Read();

    [Description("Record a summarized conversation episode.")]
    Task<MemoryEpisode> CaptureEpisode(string agent, string summary, int importance = 5);

    [Description("Record a summarized conversation episode.")]
    Task<MemoryEpisode> RecordEpisode(string agent, string summary, int importance = 5);

    [Description("Record a durable fact about the user or brain.")]
    [CoreTool]
    Task<MemoryFact> RememberFact(string subject, string text, int importance = 5);

    [Description("Store a durable preference, coding convention, or correction under scope ('owner', 'global', or 'repo:<name>').")]
    [CoreTool]
    Task<MemoryNote> RememberPreference(string scope, string subject, string body, int importance = 8);

    [Description("Store a deterministic Slot P2 rule under scope ('owner', 'global', or 'repo:<name>').")]
    Task<MemoryNote> RememberRule(string subject, string ruleText, string scope = "owner", int importance = 9);

    [Description("Promote a memory note to owner-confirmed rule trust.")]
    Task<MemoryNote> PromoteNote(string noteId);

    [Description("Delete a memory note, episode, or fact by id.")]
    Task<bool> Delete(string itemId, CancellationToken ct = default);

    [Description("Export the full memory snapshot for this scope.")]
    [DigitalBrain.Contracts.ReadOnlyCall, DigitalBrain.Contracts.Interleaves]
    Task<MemorySnapshot> Export(CancellationToken ct = default);

    [Description("List durable rules and preferences stored in this memory scope.")]
    [DigitalBrain.Contracts.ReadOnlyCall, DigitalBrain.Contracts.Interleaves]
    Task<MemoryNote[]> ListRules(string? scope = null, CancellationToken ct = default);

    [Description("List durable facts stored in this memory scope.")]
    [DigitalBrain.Contracts.ReadOnlyCall, DigitalBrain.Contracts.Interleaves]
    Task<MemoryFact[]> ListFacts(CancellationToken ct = default);

    [Description("Link two entities in the memory graph (for example 'repo:os', 'uses', 'xUnit v3').")]
    Task<MemoryGraphEdge> LinkEntities(string sourceEntity, string relation, string targetEntity, double weight = 1.0);

    [Description("Recall the most relevant facts, preferences, and episodes matching the query.")]
    [DigitalBrain.Contracts.ReadOnlyCall, DigitalBrain.Contracts.Interleaves]
    Task<MemoryRecallHit[]> Recall(string query, int limit = 5);

    [Description("Recall both scoped owner rules (Slot P2) and hybrid top-K memories (Slot P6) for a turn.")]
    [DigitalBrain.Contracts.ReadOnlyCall, DigitalBrain.Contracts.Interleaves]
    Task<MemoryRecallPack> RecallPack(string query, string? activeScope = null, int limit = 5);

    [Description("Rung 1 of recall: short ranked snippets (lexical, vector, graph, authority and recency) across the scopes this memory may read. Open a hit with ai_memory_expand when its snippet is not enough.")]
    [DigitalBrain.Contracts.ReadOnlyCall, DigitalBrain.Contracts.Interleaves]
    [CoreTool]
    Task<MemorySearchHit[]> Search(string query, int limit = 8, bool ownScopeOnly = false);

    [Description("Rung 2 of recall: the full text of one search hit by its ref, with the items linked to it.")]
    [DigitalBrain.Contracts.ReadOnlyCall, DigitalBrain.Contracts.Interleaves]
    [CoreTool]
    Task<MemoryExpansion> Expand(string hitRef, int neighbors = 4);

    [Description("Rung 3 of recall: the exact entries of one turn (its run id) of an owner-trusted conversation, with up to 'around' neighbouring turns either side.")]
    [DigitalBrain.Contracts.ReadOnlyCall, DigitalBrain.Contracts.Interleaves]
    Task<MemoryTranscript> ReadTranscript(string conversationId, string turnId, int around = 1);
}
