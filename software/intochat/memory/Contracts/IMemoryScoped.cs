using IntoChat.Contracts;

namespace IntoChat.Modules.AI.Memory;

[NeuronAlias("ai.memory.scoped"), DefaultNeuronType("ai.memory"), DefaultNeuronKey(IMemory.DefaultKey)]
public interface IMemoryScoped
{
    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave] Task<MemorySnapshot> Read(string scope);
    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave] Task<MemorySnapshot> Export(string scope, CancellationToken ct = default);
    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave] Task<MemoryNote[]> ListRules(string scope, string? filter = null, CancellationToken ct = default);
    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave] Task<MemoryFact[]> ListFacts(string scope, CancellationToken ct = default);
    Task<MemoryEpisode> RecordEpisode(string scope, string agent, string summary, int importance = 5);
    Task<MemoryEpisode> CaptureEpisode(string scope, string agent, string summary, int importance = 5);
    Task<MemoryFact> RememberFact(string scope, string subject, string text, int importance = 5);
    Task<MemoryNote> RememberPreference(string scope, string methodScope, string subject, string body, int importance = 8);
    Task<MemoryNote> RememberRule(string scope, string subject, string ruleText, string methodScope = "owner", int importance = 9);
    Task<MemoryNote> PromoteNote(string scope, string noteId);
    Task<bool> Delete(string scope, string itemId, CancellationToken ct = default);
    Task<MemoryGraphEdge> LinkEntities(string scope, string sourceEntity, string relation, string targetEntity, double weight = 1.0);
    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave] Task<MemoryRecallHit[]> Recall(string scope, string query, int limit = 5);
    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave] Task<MemoryRecallPack> RecallPack(string scope, string query, string? activeScope = null, int limit = 5);
    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave] Task<MemorySearchHit[]> Search(string scope, string query, int limit = 8, bool ownScopeOnly = false);
    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave] Task<MemoryExpansion> Expand(string scope, string hitRef, int neighbors = 4);
    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave] Task<MemoryTranscript> ReadTranscript(string scope, string conversationId, string turnId, int around = 1);
}
