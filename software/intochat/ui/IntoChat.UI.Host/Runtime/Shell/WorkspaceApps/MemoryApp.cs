using IntoChat.Modules.AI.Memory;
using IntoChat.Modules.AI.Resonance;
using IntoChat.UI;
using Microsoft.Extensions.DependencyInjection;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Apps.WorkspaceApps;

[Signal("memory.refresh")]
public sealed partial record MemoryRefreshSignal(string? Scope = null, string? Query = null) : Signal;

[Signal("memory.search")]
public sealed partial record MemorySearchSignal(string? Value = null) : Signal;

[Signal("memory.remember")]
public sealed partial record MemoryRememberSignal(string Subject, string Text, string Kind = "fact", string Scope = "owner") : Signal;

[Signal("memory.quick-remember")]
public sealed partial record MemoryQuickRememberSignal(string? Subject = null, string? Text = null, string? Kind = null) : Signal;

[Signal("memory.edit")]
public sealed partial record MemoryEditSignal(string MemoryId, string Subject, string Text, string Kind = "fact", string Scope = "owner") : Signal;

[Signal("memory.forget")]
public sealed partial record MemoryForgetSignal(string MemoryId) : Signal;

[GenerateSerializer, Alias("app.memory.row")]
public sealed partial record MemoryRowItem(
    [property: Id(0)] string Id,
    [property: Id(1)] string Kind,
    [property: Id(2)] string Title,
    [property: Id(3)] string Snippet,
    [property: Id(4)] double Score);

[GenerateSerializer, Alias("app.memory.state")]
public sealed partial record MemoryAppState(
    [property: Id(0)] string ActiveScope,
    [property: Id(1)] string Query,
    [property: Id(2)] MemoryRowItem[] Items,
    [property: Id(3)] long System1Hits,
    [property: Id(4)] int PromotedRules,
    [property: Id(5)] int GraphBKnots,
    [property: Id(6)] string Status)
{
    public MemoryAppState() : this("owner", "", [], 0, 0, 0, "Ready.") { }
}

[GrainType("app.memory"), Screen("app.memory", Title = "Memory", Icon = "brain", Category = "AI", Dock = 3)]
public sealed partial class MemoryApp : WorkbenchScreenBase<MemoryAppState>
{
    [ActivatorUtilitiesConstructor]
    public MemoryApp([PersistentState("app-memory", "brain-state")] IPersistentState<MemoryAppState> state)
        : base(state)
    {
    }

    internal MemoryApp() : this(new InMemoryPersistentState<MemoryAppState>()) { }

    public static SoftwareAppPackage Bundle => SoftwareAppPackage.FromScreen<MemoryApp>(
        "memory",
        "1.0.0",
        description: "Inspect indexed memories, scopes, promoted rules, and Graph B resonance metrics.",
        operations:
        [
            new("refresh", "Refresh memory index and resonance metrics."),
            new("search", "Filter indexed memories by search query."),
            new("remember", "Store a durable fact, preference, or standing rule."),
            new("quick-remember", "Quickly store a durable fact or standing rule in the active scope."),
            new("edit", "Replace an existing memory entry with updated text."),
            new("forget", "Delete a memory entry by id."),
        ]);

    public new MemoryAppState State => base.State;

    public View Render() => PreviewView(State);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        await ReloadAsync(State.ActiveScope, State.Query, "Loaded live memory.");
    }

    [On]
    public Task Refresh(MemoryRefreshSignal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        var scope = NormalizeScope(signal.Scope ?? State.ActiveScope);
        var query = signal.Query ?? State.Query;
        return ReloadAsync(scope, query, $"Loaded {scope} memory.");
    }

    [On]
    public Task Search(MemorySearchSignal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        var query = signal.Value?.Trim() ?? string.Empty;
        var status = string.IsNullOrEmpty(query)
            ? $"Loaded {State.ActiveScope} memory."
            : $"Filtered {State.ActiveScope} memory for '{query}'.";
        return ReloadAsync(State.ActiveScope, query, status);
    }

    [On]
    public Task QuickRemember(MemoryQuickRememberSignal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        var subject = signal.Subject?.Trim() ?? string.Empty;
        var text = signal.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(subject) || string.IsNullOrEmpty(text))
        {
            return Show(State with { Status = "Provide both a subject and text to remember." });
        }

        var kind = string.IsNullOrWhiteSpace(signal.Kind) ? "fact" : signal.Kind.Trim();
        return Remember(new MemoryRememberSignal(subject, text, kind, State.ActiveScope));
    }

    [On]
    public async Task Remember(MemoryRememberSignal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        var scope = NormalizeScope(signal.Scope);
        var memory = IsAttached ? TryNeuron<IBrainMemory>(IBrainMemory.DefaultKey) : null;
        if (memory is null)
        {
            await Show(State with { ActiveScope = scope, Status = "Memory service unavailable." });
            return;
        }

        await memory.RememberFactOrRule(signal.Subject, signal.Text, signal.Kind, scope);
        await ReloadAsync(scope, State.Query, $"Remembered '{signal.Subject}' in {scope}.");
    }

    [On]
    public async Task Edit(MemoryEditSignal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        var scope = NormalizeScope(signal.Scope);
        var memory = IsAttached ? TryNeuron<IBrainMemory>(IBrainMemory.DefaultKey) : null;
        if (memory is null)
        {
            await Show(State with { ActiveScope = scope, Status = "Memory service unavailable." });
            return;
        }

        await memory.ForgetMemory(signal.MemoryId);
        await memory.RememberFactOrRule(signal.Subject, signal.Text, signal.Kind, scope);
        await ReloadAsync(scope, State.Query, $"Updated '{signal.Subject}'.");
    }

    [On]
    public async Task Forget(MemoryForgetSignal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        var memory = IsAttached ? TryNeuron<IBrainMemory>(IBrainMemory.DefaultKey) : null;
        if (memory is null)
        {
            await Show(State with { Status = "Memory service unavailable." });
            return;
        }

        var removed = await memory.ForgetMemory(signal.MemoryId);
        var status = removed ? $"Forgot memory '{signal.MemoryId}'." : $"Memory '{signal.MemoryId}' not found.";
        await ReloadAsync(State.ActiveScope, State.Query, status);
    }

    private async Task ReloadAsync(string scope, string query, string status)
    {
        var normalizedQuery = query?.Trim() ?? string.Empty;
        var memory = IsAttached ? TryNeuron<IBrainMemory>(IBrainMemory.DefaultKey) : null;
        var field = IsAttached ? TryNeuron<IResonanceField>(IResonanceField.DefaultKey) : null;
        var hits = memory is not null ? await memory.SearchMemory(normalizedQuery, limit: 24) : [];
        var snapshot = field is not null ? await field.Snapshot() : new GiReadinessSnapshot();
        var items = hits
            .Select(static h => new MemoryRowItem(h.Id, h.Kind, h.Title, h.Snippet, h.Score))
            .ToArray();
        await Show(new MemoryAppState(
            scope,
            normalizedQuery,
            items,
            snapshot.System1FastPathHits,
            snapshot.PromotedRuleCount,
            snapshot.NodeCount,
            status));
    }

    protected override Node RenderNode(MemoryAppState state)
        => MemoryAppViewRenderer.Render(state);

    private static string NormalizeScope(string? scope) =>
        scope?.Trim().ToLowerInvariant() is "workspace" or "squad" ? scope.Trim().ToLowerInvariant() : "owner";
}
