using System.Runtime.CompilerServices;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models.Signals;

namespace IntoChat.OS.Modules.AI.Models;

// One LLM neuron for every model, keyed either {brain}/models (the brain's Chat role) or
// {brain}/llm/{modelId} (pinned to that card). Calls interleave concurrently; signal publishing
// takes one gate so journaled inference signals stay ordered.
[Neuron("ai.llm")]
[DigitalBrain.Neurons.InterleavesWhen(nameof(Interleaves))]
internal sealed class LlmNeuron(IModelInference inference) : StatelessAiNeuron, ILLM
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

    public IAsyncEnumerable<string> StreamTurn(
        string prompt,
        string? systemPrompt = null,
        string[]? toolContracts = null,
        string? conversationKey = null,
        ModelSelection? model = null,
        bool includeOpenAppOperations = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        return StreamAsync(prompt, systemPrompt, model, cancellationToken);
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
