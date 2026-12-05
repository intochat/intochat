using System.Runtime.CompilerServices;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Http.Surface;
using IntoChat.OS.Host.Surface;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models.Signals;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.AI.Models;

// One LLM neuron for every model, keyed either {brain}/models (the brain's Chat role) or
// {brain}/llm/{modelId} (pinned to that card). Calls interleave concurrently; signal publishing
// takes one gate so journaled inference signals stay ordered.
[Neuron("ai.llm")]
[DigitalBrain.Neurons.InterleavesWhen(nameof(Interleaves))]
internal sealed class LlmNeuron(IModelInference inference, IServiceProvider? services = null) : StatelessAiNeuron, ILLM
{
    private const string ModelKeyPrefix = "llm/";
    private readonly SemaphoreSlim _publishing = new(1, 1);

    public static bool Interleaves(RuntimeInvocation request)
        => request.Method is nameof(ILLM.Generate) or nameof(ILLM.Describe) or nameof(ILLM.Ask) or nameof(ILLM.ClassifyJson) or nameof(ILLM.StreamTurn);

    public Task<ModelDescriptor> Describe(ModelSelection? selection = null)
        => inference.Describe(Selection(selection), PinnedModel, CancellationToken.None, BrainKey);

    public async Task<InferenceResult> Generate(InferenceRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var id = Guid.NewGuid().ToString("N");
        var key = FullKey;
        await Signal(new InferenceStarted(key, id));
        try
        {
            var result = await inference.Generate(request with { Model = Selection(request.Model) }, PinnedModel, cancellationToken, BrainKey);
            await Signal(new InferenceCompleted(key, id));
            return result;
        }
        catch (Exception error)
        {
            await Signal(new InferenceFailed(key, id, error is OperationCanceledException ? "Cancelled" : error.GetType().Name));
            throw;
        }
    }

    public async IAsyncEnumerable<InferenceUpdate> GenerateStreaming(
        InferenceRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var id = Guid.NewGuid().ToString("N");
        var key = FullKey;
        var completed = false;
        await Signal(new InferenceStarted(key, id));
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        try
        {
            await foreach (var update in inference.GenerateStreaming(request with { Model = Selection(request.Model) }, PinnedModel, lifetime.Token, BrainKey))
            {
                yield return update;
            }
            completed = true;
        }
        finally
        {
            await lifetime.CancelAsync();
            if (completed) { await Signal(new InferenceCompleted(key, id)); }
            else { await Signal(new InferenceFailed(key, id, "Stream cancelled, failed or abandoned")); }
        }
    }

    public async Task<string> Ask(string prompt, string? systemPrompt = null, ModelSelection? model = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        var result = await Generate(new InferenceRequest(BuildMessages(systemPrompt, prompt), model), cancellationToken).ConfigureAwait(true);
        return string.Join('\n', result.Messages.SelectMany(static m => m.Content).OfType<AiText>().Select(static t => t.Text)).Trim();
    }

    public async IAsyncEnumerable<string> StreamAsync(
        string prompt,
        string? systemPrompt = null,
        ModelSelection? model = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        await foreach (var update in GenerateStreaming(new InferenceRequest(BuildMessages(systemPrompt, prompt), model), cancellationToken).ConfigureAwait(true))
        {
            foreach (var part in update.Content)
            {
                if (part is AiText { Text.Length: > 0 } text)
                {
                    yield return text.Text;
                }
            }
        }
    }

    public async IAsyncEnumerable<string> StreamTurn(
        string prompt,
        string? systemPrompt = null,
        string[]? toolContracts = null,
        string? conversationKey = null,
        ModelSelection? model = null,
        bool includeOpenAppOperations = false,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        using var serviceScope = services?.CreateScope();
        var scopedServices = serviceScope?.ServiceProvider ?? services;
        if (inference is not InferenceService || scopedServices?.GetService<ModelCatalog>() is null || scopedServices.GetService<NeuronSurface>() is null)
        {
            await foreach (var delta in StreamAsync(prompt, systemPrompt, model, cancellationToken).ConfigureAwait(true))
            {
                yield return delta;
            }
            yield break;
        }

        var capturedCaller = Context.Caller;
        var allowedContracts = await ResolveCallerAllowedContractsAsync(capturedCaller, toolContracts, cancellationToken).ConfigureAwait(true);
        var normalizedConv = string.IsNullOrWhiteSpace(conversationKey)
            ? $"{BrainKey}/conversations/main"
            : (conversationKey.StartsWith(BrainKey + "/", StringComparison.Ordinal) ? conversationKey : $"{BrainKey}/{conversationKey}");
        var runId = Guid.NewGuid().ToString("N");
        var defaultAgent = (scopedServices.GetService<IntoChat.OS.Host.Conversations.ConversationDefaults>()
            ?? IntoChat.OS.Host.Conversations.ConversationDefaults.Generic).DefaultAgentId;
        var instructions = string.IsNullOrWhiteSpace(systemPrompt)
            ? "You are the helpful reactive assistant of IntoChat OS."
            : systemPrompt;

        var plan = new TurnPlan(
            ScopeId: BrainKey,
            Conversation: normalizedConv,
            RunId: runId,
            Transcript: [],
            Summary: null,
            Input: new AiMessage("user", [new AiText(prompt)]),
            Instructions: instructions,
            Contracts: allowedContracts,
            Contexts: [],
            Model: Selection(model),
            Options: null,
            MaxModelCalls: 16,
            Streaming: true)
        {
            AgentName = defaultAgent,
            IncludeComponentOperations = includeOpenAppOperations && allowedContracts.Length > 0,
        };

        var edge = scopedServices.GetService<EdgeAuthority>();
        var loop = new AgentTurnLoop(scopedServices);
        var id = Guid.NewGuid().ToString("N");
        var key = FullKey;
        await Signal(new InferenceStarted(key, id)).ConfigureAwait(true);
        var completed = false;
        try
        {
            await using var enumerator = loop.Run(plan, cancellationToken).GetAsyncEnumerator(cancellationToken);
            while (true)
            {
                bool moved;
                using (edge is not null && capturedCaller is not null ? edge.Enter(capturedCaller) : null)
                {
                    moved = await enumerator.MoveNextAsync().ConfigureAwait(true);
                }
                if (!moved)
                {
                    break;
                }

                switch (enumerator.Current)
                {
                    case AgentTurnEvent.TextChunk chunk when !string.IsNullOrEmpty(chunk.Content):
                        yield return chunk.Content;
                        break;
                    case AgentTurnEvent.TurnFailed failed when !failed.Cancelled:
                        throw new InvalidOperationException(failed.Message);
                }
            }
            completed = true;
        }
        finally
        {
            if (completed) { await Signal(new InferenceCompleted(key, id)).ConfigureAwait(true); }
            else { await Signal(new InferenceFailed(key, id, "Stream cancelled, failed or abandoned")).ConfigureAwait(true); }
        }
    }

    private async Task<string[]> ResolveCallerAllowedContractsAsync(
        Caller? caller,
        string[]? requestedContracts,
        CancellationToken ct)
    {
        if (requestedContracts is not { Length: > 0 })
        {
            return [];
        }

        var cleaned = requestedContracts
            .Where(static c => !string.IsNullOrWhiteSpace(c) && !NeuronContractDiscovery.IsAuthorityContract(c))
            .Select(static c => c.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (cleaned.Length == 0)
        {
            return [];
        }

        if (caller?.Actor is not Actor.App app)
        {
            return ResolveFullContractNames(cleaned);
        }

        var identity = services?.GetService<IIdentityClient>();
        if (identity is null)
        {
            return ResolveFullContractNames(cleaned);
        }

        var grants = await identity.ListGrants(BrainKey).WaitAsync(ct).ConfigureAwait(true);
        var grantee = $"app:{app.Key}";
        var expectedOwner = $"brain:{BrainKey}";
        var now = Context.Time.GetUtcNow();
        var grantedPrefixes = grants
            .Where(g => !g.Revoked && (g.Expires is null || g.Expires > now)
                && string.Equals(g.Grantee, grantee, StringComparison.Ordinal)
                && string.Equals(g.Owner, expectedOwner, StringComparison.Ordinal))
            .Select(g =>
            {
                var t = g.Target;
                var idx = t.IndexOf($"/{BrainKey}/", StringComparison.Ordinal);
                return idx > 0 ? t[..idx] : t;
            })
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (grantedPrefixes.Contains("*"))
        {
            return ResolveFullContractNames(cleaned);
        }

        var assemblies = services?.GetService<IContractAssemblySource>()?.ContractAssemblies();
        var discovered = NeuronContractDiscovery.Discover(assemblies: assemblies, filterAliases: cleaned);
        var permitted = new List<string>();
        foreach (var contract in discovered)
        {
            var isPermitted = grantedPrefixes.Contains(contract.FullName)
                || grantedPrefixes.Contains(contract.Alias)
                || (contract.DefaultNeuronType is { Length: > 0 } dnt && grantedPrefixes.Contains(dnt))
                || contract.AllAliases.Any(grantedPrefixes.Contains);
            if (isPermitted)
            {
                permitted.Add(contract.FullName);
            }
        }
        return [.. permitted.Distinct(StringComparer.Ordinal)];
    }

    private string[] ResolveFullContractNames(string[] requested)
    {
        var assemblies = services?.GetService<IContractAssemblySource>()?.ContractAssemblies();
        var discovered = NeuronContractDiscovery.Discover(assemblies: assemblies, filterAliases: requested);
        return discovered.Length > 0
            ? [.. discovered.Select(static d => d.FullName).Distinct(StringComparer.Ordinal)]
            : requested;
    }

    public async Task<string> ClassifyJson(
        string prompt,
        string jsonSchema,
        string? systemPrompt = null,
        ModelSelection? model = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        ArgumentException.ThrowIfNullOrWhiteSpace(jsonSchema);
        var descriptor = await Describe(model).ConfigureAwait(true);
        var messages = BuildMessages(systemPrompt, prompt);
        InferenceOptions? options = null;
        if (descriptor.StructuredOutput == CapabilitySupport.Supported)
        {
            options = new InferenceOptions(ResponseSchemaJson: jsonSchema);
        }
        else
        {
            messages = [new AiMessage("system", [new AiText($"Reply with one JSON object matching:\n{jsonSchema}")]), .. messages];
        }

        var result = await Generate(new InferenceRequest(messages, model, options), cancellationToken).ConfigureAwait(true);
        return ModelReply.Text(result);
    }

    private static AiMessage[] BuildMessages(string? systemPrompt, string prompt)
        => string.IsNullOrWhiteSpace(systemPrompt)
            ? [new AiMessage("user", [new AiText(prompt)])]
            : [new AiMessage("system", [new AiText(systemPrompt)]), new AiMessage("user", [new AiText(prompt)])];

    protected override Task AdmitSynapse(DigitalBrain.NeuronId subscriber, IReadOnlyList<Type> signals)
    {
        if (subscriber.Brain != Id.Brain)
        { throw new UnauthorizedAccessException($"Neuron {subscriber} of another brain may not subscribe to the model {Id}."); }
        return Task.CompletedTask;
    }

    private async Task Signal(DigitalBrain.Signal signal)
    {
        await _publishing.WaitAsync();
        try { await Publish(signal); }
        finally { _publishing.Release(); }
    }

    private string BrainKey => Id.Brain.Value;

    private ModelId? PinnedModel =>
        Id.Key.StartsWith(ModelKeyPrefix, StringComparison.Ordinal) && Id.Key.Length > ModelKeyPrefix.Length
            ? new ModelId(Id.Key[ModelKeyPrefix.Length..])
            : null;

    private ModelSelection? Selection(ModelSelection? selection)
    {
        if (selection is not null) { return selection; }
        var unnamed = FullKey == ModelAddress.Key(BrainKey);
        return unnamed || (PinnedModel is not null && !inference.HasProfile(Id.Key)) ? null : new(Id.Key);
    }
}
