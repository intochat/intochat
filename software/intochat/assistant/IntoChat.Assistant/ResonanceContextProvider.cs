using Microsoft.Agents.AI;

namespace IntoChat.Assistant;

public sealed class ResonanceContextProvider : AIContextProvider
{
    private readonly CognitivePreflightResult? _preflight;
    private readonly CapabilityGapAdvisory? _advisory;
    private readonly ContextBudgetAllocator _allocator;
    private readonly IReadOnlyList<ConversationTurn>? _history;
    private readonly string? _rollingSummary;
    private readonly string? _staticInstructions;

    public ContextAllocationReport? LastReport { get; private set; }

    public ResonanceContextProvider(string? staticInstructions)
    {
        _staticInstructions = string.IsNullOrWhiteSpace(staticInstructions) ? null : staticInstructions;
        _allocator = new ContextBudgetAllocator();
    }

    public ResonanceContextProvider(
        CognitivePreflightResult preflight,
        CapabilityGapAdvisory? advisory = null,
        ContextBudgetAllocator? allocator = null,
        IReadOnlyList<ConversationTurn>? history = null,
        string? rollingSummary = null)
    {
        _preflight = preflight ?? throw new ArgumentNullException(nameof(preflight));
        _advisory = advisory;
        _allocator = allocator ?? new ContextBudgetAllocator();
        _history = history;
        _rollingSummary = rollingSummary;
    }

    public string? BuildInstructions()
    {
        if (_preflight is null)
        {
            return _staticInstructions;
        }

        var allocation = _allocator.Allocate(new ContextBudgetInput(
            StandingRules: _preflight.StandingRules,
            LearnedPreferences: _preflight.LearnedPreferences,
            WorkingScratchpad: _preflight.WorkingScratchpad,
            ZettelMemories: _preflight.MemorySnippets,
            NeighborMemories: _preflight.NeighborMemorySnippets,
            ResonantKnowledge: _preflight.PlaybookInstructions,
            CapabilityAdvisory: _advisory is { HasGap: true } ? _advisory.Guidance : null,
            ConversationTurns: _history,
            ExistingRollingSummary: _rollingSummary));

        LastReport = allocation.Report;
        return allocation.Instructions;
    }

    protected override ValueTask<AIContext> ProvideAIContextAsync(
        InvokingContext context,
        CancellationToken cancellationToken = default)
        => ValueTask.FromResult(new AIContext { Instructions = BuildInstructions() });
}
