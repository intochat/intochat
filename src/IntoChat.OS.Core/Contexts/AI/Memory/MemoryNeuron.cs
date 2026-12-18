using System.Diagnostics;
using DigitalBrain;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Memory;

/// <summary>
/// Thin <c>[Neuron]</c> shell for <c>ai.memory</c> keyed by <see cref="IMemory.DefaultKey"/> ("memory").
/// Delegates scope-bound operations to <see cref="MemoryNeuronScopedOps"/> and domain state to <see cref="MemoryAggregate"/>.
/// </summary>
[Neuron("ai.memory", State = "memory")]
internal sealed partial class MemoryNeuron : Neuron<MemoryAggregateState>, IMemory, IMemoryScoped
{
    private readonly IBrainActivityTap? _activityTap;

    internal IMemoryEmbedder Embedder { get; }
    internal MemoryAggregate Aggregate { get; private set; } = MemoryAggregate.Empty();
    internal DateTimeOffset NowUtc => Context.Time.GetUtcNow();

    public MemoryNeuron(
        IMemoryEmbedder embedder,
        IBrainActivityTap? activityTap = null,
        ILogger<MemoryNeuron>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(embedder);
        Embedder = embedder;
        _activityTap = activityTap;
        _ = logger;
    }

    protected override Task OnActivate(CancellationToken cancellationToken)
    {
        Aggregate = MemoryAggregate.Load(State);
        return Task.CompletedTask;
    }

    private bool IsBaselineKey => string.Equals(Id.Key, IMemory.DefaultKey, StringComparison.Ordinal);
    private MemoryNeuronScopedOps Memory => new(this, MemoryScope.Brain);
    private IMemoryScoped Baseline => Brain.Get<IMemoryScoped>(IMemory.DefaultKey);

    public Task<MemorySnapshot> Read() => IsBaselineKey ? Memory.Read() : Baseline.Read(Id.Key);
    public Task<MemorySnapshot> Export(CancellationToken ct = default) => IsBaselineKey ? Memory.Export(ct) : Baseline.Export(Id.Key, ct);
    public Task<MemoryNote[]> ListRules(string? scope = null, CancellationToken ct = default) => IsBaselineKey ? Memory.ListRules(scope, ct) : Baseline.ListRules(Id.Key, scope, ct);
    public Task<MemoryFact[]> ListFacts(CancellationToken ct = default) => IsBaselineKey ? Memory.ListFacts(ct) : Baseline.ListFacts(Id.Key, ct);
    public Task<MemoryEpisode> RecordEpisode(string agent, string summary, int importance = 5) => IsBaselineKey ? Memory.RecordEpisode(agent, summary, importance) : Baseline.RecordEpisode(Id.Key, agent, summary, importance);
    public Task<MemoryEpisode> CaptureEpisode(string agent, string summary, int importance = 5) => IsBaselineKey ? Memory.CaptureEpisode(agent, summary, importance) : Baseline.CaptureEpisode(Id.Key, agent, summary, importance);
    public Task<MemoryFact> RememberFact(string subject, string text, int importance = 5) => IsBaselineKey ? Memory.RememberFact(subject, text, importance) : Baseline.RememberFact(Id.Key, subject, text, importance);
    public Task<MemoryNote> RememberRule(string subject, string ruleText, string scope = "owner", int importance = 9) => IsBaselineKey ? Memory.RememberRule(subject, ruleText, scope, importance) : Baseline.RememberRule(Id.Key, subject, ruleText, scope, importance);
    public Task<MemoryNote> RememberPreference(string scope, string subject, string body, int importance = 8) => IsBaselineKey ? Memory.RememberPreference(scope, subject, body, importance) : Baseline.RememberPreference(Id.Key, scope, subject, body, importance);
    public Task<MemoryNote> PromoteNote(string noteId) => IsBaselineKey ? Memory.PromoteNote(noteId) : Baseline.PromoteNote(Id.Key, noteId);
    public Task<bool> Delete(string itemId, CancellationToken ct = default) => IsBaselineKey ? Memory.Delete(itemId, ct) : Baseline.Delete(Id.Key, itemId, ct);
    public Task<MemoryGraphEdge> LinkEntities(string sourceEntity, string relation, string targetEntity, double weight = 1.0) => IsBaselineKey ? Memory.LinkEntities(sourceEntity, relation, targetEntity, weight) : Baseline.LinkEntities(Id.Key, sourceEntity, relation, targetEntity, weight);
    public Task<MemoryRecallHit[]> Recall(string query, int limit = 5) => IsBaselineKey ? Memory.Recall(query, limit) : Baseline.Recall(Id.Key, query, limit);
    public Task<MemoryRecallPack> RecallPack(string query, string? activeScope = null, int limit = 5) => IsBaselineKey ? Memory.RecallPack(query, activeScope, limit) : Baseline.RecallPack(Id.Key, query, activeScope, limit);
    public Task<MemorySearchHit[]> Search(string query, int limit = 8, bool ownScopeOnly = false) => IsBaselineKey ? Memory.Search(query, limit, ownScopeOnly) : Baseline.Search(Id.Key, query, limit, ownScopeOnly);
    public Task<MemoryExpansion> Expand(string hitRef, int neighbors = 4) => IsBaselineKey ? Memory.Expand(hitRef, neighbors) : Baseline.Expand(Id.Key, hitRef, neighbors);
    public Task<MemoryTranscript> ReadTranscript(string conversationId, string turnId, int around = 1) => IsBaselineKey ? Memory.ReadTranscript(conversationId, turnId, around) : Baseline.ReadTranscript(Id.Key, conversationId, turnId, around);

    Task<MemorySnapshot> IMemoryScoped.Read(string scope) => ForScope(scope).Read();
    Task<MemorySnapshot> IMemoryScoped.Export(string scope, CancellationToken ct) => ForScope(scope).Export(ct);
    Task<MemoryNote[]> IMemoryScoped.ListRules(string scope, string? filter, CancellationToken ct) => ForScope(scope).ListRules(filter, ct);
    Task<MemoryFact[]> IMemoryScoped.ListFacts(string scope, CancellationToken ct) => ForScope(scope).ListFacts(ct);
    Task<MemoryEpisode> IMemoryScoped.RecordEpisode(string scope, string agent, string summary, int importance) => ForScope(scope).RecordEpisode(agent, summary, importance);
    Task<MemoryEpisode> IMemoryScoped.CaptureEpisode(string scope, string agent, string summary, int importance) => ForScope(scope).CaptureEpisode(agent, summary, importance);
    Task<MemoryFact> IMemoryScoped.RememberFact(string scope, string subject, string text, int importance) => ForScope(scope).RememberFact(subject, text, importance);
    Task<MemoryNote> IMemoryScoped.RememberPreference(string scope, string methodScope, string subject, string body, int importance) => ForScope(scope).RememberPreference(methodScope, subject, body, importance);
    Task<MemoryNote> IMemoryScoped.RememberRule(string scope, string subject, string ruleText, string methodScope, int importance) => ForScope(scope).RememberRule(subject, ruleText, methodScope, importance);
    Task<MemoryNote> IMemoryScoped.PromoteNote(string scope, string noteId) => ForScope(scope).PromoteNote(noteId);
    Task<bool> IMemoryScoped.Delete(string scope, string itemId, CancellationToken ct) => ForScope(scope).Delete(itemId, ct);
    Task<MemoryGraphEdge> IMemoryScoped.LinkEntities(string scope, string sourceEntity, string relation, string targetEntity, double weight) => ForScope(scope).LinkEntities(sourceEntity, relation, targetEntity, weight);
    Task<MemoryRecallHit[]> IMemoryScoped.Recall(string scope, string query, int limit) => ForScope(scope).Recall(query, limit);
    Task<MemoryRecallPack> IMemoryScoped.RecallPack(string scope, string query, string? activeScope, int limit) => ForScope(scope).RecallPack(query, activeScope, limit);
    Task<MemorySearchHit[]> IMemoryScoped.Search(string scope, string query, int limit, bool ownScopeOnly) => ForScope(scope).Search(query, limit, ownScopeOnly);
    Task<MemoryExpansion> IMemoryScoped.Expand(string scope, string hitRef, int neighbors) => ForScope(scope).Expand(hitRef, neighbors);
    Task<MemoryTranscript> IMemoryScoped.ReadTranscript(string scope, string conversationId, string turnId, int around) => ForScope(scope).ReadTranscript(conversationId, turnId, around);

    private MemoryNeuronScopedOps ForScope(string scopeKey)
    {
        if (!MemoryScope.TryParseKey(scopeKey, out var scope))
        {
            throw new ArgumentException($"'{scopeKey}' is not a memory scope key.", nameof(scopeKey));
        }

        if (!IsBaselineKey)
        {
            throw new InvalidOperationException("A legacy key instance cannot serve another scope; it forwards to the baseline neuron.");
        }

        return new MemoryNeuronScopedOps(this, scope);
    }

    internal bool IsAgentCaller() => Context.Caller?.Actor is DigitalBrain.Access.Actor.Agent;
    internal void RequireSameBrainAccess() => RequireSameBrain();
    internal Task<ConversationView> ReadConversationAsync(ConversationId convId)
        => Get<IConversation>(new NeuronId(Id.Brain, IConversation.Type, IConversation.KeyOf(convId))).Read();

    internal async Task EnsureLegacyMigratedAsync(MemoryScope scope)
    {
        if (scope == MemoryScope.Brain)
        {
            return;
        }

        var key = scope.ToString();
        if (Aggregate.IsLegacyMigrated(key))
        {
            return;
        }

        var legacyId = new NeuronId(Id.Brain, "ai.memory", key);
        var stored = await Context.ReadStoredStateAsync(legacyId, "memory", CancellationToken.None)
            ?? await Context.ReadStoredStateAsync(legacyId, "state", CancellationToken.None);
        if (stored is not null && !stored.Bytes.IsEmpty)
        {
            var legacy = MemoryAggregate.DeserializeLegacy(stored.Bytes);
            if (legacy is not null && Aggregate.MergeLegacy(key, legacy, scope))
            {
                await CommitAsync();
                return;
            }
        }

        Aggregate.MarkLegacyMigrated(key);
    }

    internal async Task CommitAsync()
    {
        var revision = Aggregate.Revision + 1;
        var state = Aggregate.Materialize(revision);
        var changed = new MemoryChanged(revision, state.Episodes.Length, state.Facts.Length) { NoteCount = state.Notes.Length };
        await Save(state, changed);
        Aggregate = MemoryAggregate.Load(state);
    }

    internal async Task<T> Tracked<T>(string method, BrainActivityKind kind, Func<Task<T>> operation)
    {
        var start = Stopwatch.GetTimestamp();
        var result = await operation();
        if (_activityTap is { IsEnabled: true } tap)
        {
            tap.Record(new BrainActivityEvent(
                kind,
                Id.Brain,
                SourceNeuron: null,
                Id,
                "ai.memory",
                method,
                TraceId: null,
                (long)Stopwatch.GetElapsedTime(start).TotalMicroseconds,
                IsError: false,
                Context.Time.GetUtcNow()));
        }

        return result;
    }
}
