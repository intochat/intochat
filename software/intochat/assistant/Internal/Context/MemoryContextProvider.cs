using IntoChat.Invocation;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Resonance;
using IntoChat.Sdk.Memory;
using Microsoft.Agents.AI;

namespace IntoChat.Software.Assistant.Internal.Context;

/// <summary>
/// Plane-A MAF <see cref="AIContextProvider"/>:
/// - <see cref="ProvideAIContextAsync"/> recalls standing rules, preferences, and relevant memories via <see cref="IMemory.GetContextAsync"/>.
/// - <see cref="StoreAIContextAsync"/> records post-turn learning outcomes into DigitalBrain (<see cref="IKnowledge.ObserveAsync"/>).
/// </summary>
internal sealed class MemoryContextProvider(
    Func<IMemory> getMemory,
    AgentTurnRequested req,
    int maxWokenZettels,
    INeuronProxies? neuronProxies = null,
    BrainId? brain = null) : AIContextProvider
{
    public const string StateKey = "intochat.context.memory";

    private static readonly string[] s_stateKeys = [StateKey];

    private AIContext? _cached;

    public override IReadOnlyList<string> StateKeys => s_stateKeys;

    protected override async ValueTask<AIContext> ProvideAIContextAsync(
        InvokingContext context,
        CancellationToken cancellationToken = default)
    {
        if (_cached is not null)
        {
            return _cached;
        }

        if (!req.Authority.AllowsOwnerMemory)
        {
            return _cached = new AIContext();
        }

        MemoryContext recalled;
        try
        {
            var memory = getMemory();
            recalled = await memory.GetContextAsync(req.Prompt, MemoryScope.Brain, maxWokenZettels, cancellationToken);
        }
        catch (ArgumentException)
        {
            return _cached = new AIContext();
        }

        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(recalled.PromptBlock))
        {
            parts.Add(recalled.PromptBlock.Trim());
        }

        var snippets = recalled.Memories
            .Select(static h => h.Snippet)
            .Where(static s => !string.IsNullOrWhiteSpace(s))
            .ToArray();
        if (snippets.Length > 0)
        {
            parts.Add(string.Join("\n", snippets));
        }

        return _cached = parts.Count > 0
            ? new AIContext { Instructions = $"<user_memory>\n{string.Join("\n", parts)}\n</user_memory>" }
            : new AIContext();
    }

    protected override async ValueTask StoreAIContextAsync(
        InvokedContext context,
        CancellationToken cancellationToken = default)
    {
        if (!req.Authority.AllowsOwnerMemory || neuronProxies is null || brain is null || context.InvokeException is not null)
        {
            return;
        }

        try
        {
            var knowledge = neuronProxies.Get<IKnowledge>(new NeuronId(brain.Value, IKnowledge.TypeName, IKnowledge.DefaultKey));
            await knowledge.ObserveAsync(
                new KnotObservation(
                    PrimaryKnotId: $"turn:{req.ConversationId}",
                    Modality: KnotModality.Text,
                    ContentCasSha256: null,
                    EnvironmentAnchor: "conversation",
                    TiedKnotIds: [],
                    OutcomeScore: 1.0f,
                    Summary: req.Prompt.Length <= 160 ? req.Prompt : req.Prompt[..160]),
                cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ = ex;
        }
    }
}
