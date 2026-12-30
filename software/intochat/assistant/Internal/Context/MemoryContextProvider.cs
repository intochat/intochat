using IntoChat.Invocation;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Resonance;
using IntoChat.Sdk.Memory;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace IntoChat.Software.Assistant.Internal.Context;

/// <summary>
/// Stateless, reusable Plane-A MAF <see cref="AIContextProvider"/>:
/// - <see cref="ProvideAIContextAsync"/> recalls standing rules, preferences, and relevant memories via <see cref="IMemory.GetContextAsync"/>.
/// - <see cref="StoreAIContextAsync"/> records post-turn learning outcomes into DigitalBrain (<see cref="IKnowledge.ObserveAsync"/>).
/// All per-session/turn data is carried in <see cref="AgentSession.StateBag"/> (zero mutable instance fields).
/// </summary>
internal sealed class MemoryContextProvider(
    int maxWokenZettels,
    INeuronProxies? neuronProxies = null) : AIContextProvider
{
    public const string StateKey = "intochat.context.memory";
    public const string BrainKey = "intochat.context.memory.brain";
    public const string ConversationKey = "intochat.context.memory.conversation";
    public const string AllowsMemoryKey = "intochat.context.memory.allows";
    public const string PromptKey = "intochat.context.memory.prompt";

    private static readonly string[] s_stateKeys = [StateKey, BrainKey, ConversationKey, AllowsMemoryKey, PromptKey];
    private static readonly AsyncLocal<Func<IMemory>?> s_ambientMemoryResolver = new();

    public override IReadOnlyList<string> StateKeys => s_stateKeys;

    public static void BindTurnContext(
        AgentSession session,
        BrainId brain,
        AgentTurnRequested req)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(req);
        session.StateBag.SetValue(BrainKey, brain.Value, AgentAbstractionsJsonUtilities.DefaultOptions);
        session.StateBag.SetValue(ConversationKey, req.ConversationId, AgentAbstractionsJsonUtilities.DefaultOptions);
        session.StateBag.SetValue(AllowsMemoryKey, req.Authority.AllowsOwnerMemory ? "true" : "false", AgentAbstractionsJsonUtilities.DefaultOptions);
        session.StateBag.SetValue(PromptKey, req.Prompt, AgentAbstractionsJsonUtilities.DefaultOptions);
    }

    public static IDisposable EnterMemoryResolverScope(Func<IMemory> getMemory)
    {
        var previous = s_ambientMemoryResolver.Value;
        s_ambientMemoryResolver.Value = getMemory;
        return new ResolverScope(previous);
    }

    protected override async ValueTask<AIContext> ProvideAIContextAsync(
        InvokingContext context,
        CancellationToken cancellationToken = default)
    {
        var session = context.Session;
        if (session is null
            || !session.StateBag.TryGetValue<string>(AllowsMemoryKey, out var allowsRaw, AgentAbstractionsJsonUtilities.DefaultOptions)
            || !string.Equals(allowsRaw, "true", StringComparison.Ordinal))
        {
            return new AIContext();
        }

        _ = session.StateBag.TryGetValue<string>(BrainKey, out var brainValue, AgentAbstractionsJsonUtilities.DefaultOptions);
        _ = session.StateBag.TryGetValue<string>(PromptKey, out var boundPrompt, AgentAbstractionsJsonUtilities.DefaultOptions);
        var query = context.AIContext?.Messages?.LastOrDefault(static m => m.Role == ChatRole.User)?.Text ?? boundPrompt;
        if (string.IsNullOrWhiteSpace(query))
        {
            return new AIContext();
        }

        MemoryContext recalled;
        try
        {
            IMemory? memory = s_ambientMemoryResolver.Value?.Invoke();
            if (memory is null && neuronProxies is not null && !string.IsNullOrWhiteSpace(brainValue))
            {
                memory = neuronProxies.Get<IMemory>(new NeuronId(new BrainId(brainValue), IMemory.TypeName, IMemory.DefaultKey));
            }

            if (memory is null)
            {
                return new AIContext();
            }

            recalled = await memory.GetContextAsync(query, MemoryScope.Brain, maxWokenZettels, cancellationToken);
        }
        catch (ArgumentException)
        {
            return new AIContext();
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

        return parts.Count > 0
            ? new AIContext { Instructions = $"<user_memory>\n{string.Join("\n", parts)}\n</user_memory>" }
            : new AIContext();
    }

    protected override async ValueTask StoreAIContextAsync(
        InvokedContext context,
        CancellationToken cancellationToken = default)
    {
        var session = context.Session;
        if (session is null
            || neuronProxies is null
            || context.InvokeException is not null
            || !session.StateBag.TryGetValue<string>(AllowsMemoryKey, out var allowsRaw, AgentAbstractionsJsonUtilities.DefaultOptions)
            || !string.Equals(allowsRaw, "true", StringComparison.Ordinal)
            || !session.StateBag.TryGetValue<string>(BrainKey, out var brainValue, AgentAbstractionsJsonUtilities.DefaultOptions)
            || string.IsNullOrWhiteSpace(brainValue))
        {
            return;
        }

        _ = session.StateBag.TryGetValue<string>(ConversationKey, out var conversationId, AgentAbstractionsJsonUtilities.DefaultOptions);
        _ = session.StateBag.TryGetValue<string>(PromptKey, out var prompt, AgentAbstractionsJsonUtilities.DefaultOptions);
        prompt ??= string.Empty;

        try
        {
            var knowledge = neuronProxies.Get<IKnowledge>(new NeuronId(new BrainId(brainValue), IKnowledge.TypeName, IKnowledge.DefaultKey));
            await knowledge.ObserveAsync(
                new KnotObservation(
                    PrimaryKnotId: $"turn:{conversationId ?? "direct"}",
                    Modality: KnotModality.Text,
                    ContentCasSha256: null,
                    EnvironmentAnchor: "conversation",
                    TiedKnotIds: [],
                    OutcomeScore: 1.0f,
                    Summary: prompt.Length <= 160 ? prompt : prompt[..160]),
                cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ = ex;
        }
    }

    private sealed class ResolverScope(Func<IMemory>? previous) : IDisposable
    {
        public void Dispose() => s_ambientMemoryResolver.Value = previous;
    }
}
