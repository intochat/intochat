using System.ComponentModel;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.AI.Memory;

/// <summary>
/// Scope-addressed form of <see cref="IMemory"/>: the same operations with the logical <see cref="MemoryScope"/> key
/// passed explicitly. The one brain-scoped <c>ai.memory</c> neuron implements it; a caller that still addresses a legacy
/// per-scope key (<c>memory/bots/{id}</c>, <c>memory/squads/{id}</c>, <c>memory/apps/{id}</c>) forwards through this
/// contract to the baseline neuron, which owns every scope in its one aggregate. Not a script-facing contract.
/// </summary>
[NeuronAlias("ai.memory.scoped"), DefaultNeuronType("ai.memory"), DefaultNeuronKey(IMemory.DefaultKey)]
public interface IMemoryScoped
{
    [ReadOnlyCall, Interleaves]
    Task<MemorySnapshot> Read(string scope);

    [ReadOnlyCall, Interleaves]
    Task<MemorySnapshot> Export(string scope, CancellationToken ct = default);

    [ReadOnlyCall, Interleaves]
    Task<MemoryNote[]> ListRules(string scope, string? filter = null, CancellationToken ct = default);

    [ReadOnlyCall, Interleaves]
    Task<MemoryFact[]> ListFacts(string scope, CancellationToken ct = default);

    Task<MemoryEpisode> RecordEpisode(string scope, string agent, string summary, int importance = 5);

    Task<MemoryEpisode> CaptureEpisode(string scope, string agent, string summary, int importance = 5);

    Task<MemoryFact> RememberFact(string scope, string subject, string text, int importance = 5);

    Task<MemoryNote> RememberPreference(string scope, string methodScope, string subject, string body, int importance = 8);

    Task<MemoryNote> RememberRule(string scope, string subject, string ruleText, string methodScope = "owner", int importance = 9);

    Task<MemoryNote> PromoteNote(string scope, string noteId);

    Task<bool> Delete(string scope, string itemId, CancellationToken ct = default);

    Task<MemoryGraphEdge> LinkEntities(string scope, string sourceEntity, string relation, string targetEntity, double weight = 1.0);

    [ReadOnlyCall, Interleaves]
    Task<MemoryRecallHit[]> Recall(string scope, string query, int limit = 5);

    [ReadOnlyCall, Interleaves]
    Task<MemoryRecallPack> RecallPack(string scope, string query, string? activeScope = null, int limit = 5);

    [ReadOnlyCall, Interleaves]
    Task<MemorySearchHit[]> Search(string scope, string query, int limit = 8, bool ownScopeOnly = false);

    [ReadOnlyCall, Interleaves]
    Task<MemoryExpansion> Expand(string scope, string hitRef, int neighbors = 4);

    [ReadOnlyCall, Interleaves]
    Task<MemoryTranscript> ReadTranscript(string scope, string conversationId, string turnId, int around = 1);
}
