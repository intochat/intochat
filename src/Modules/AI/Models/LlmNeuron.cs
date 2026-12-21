using System.Runtime.CompilerServices;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Brains;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models.Signals;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.AI.Models;

[Neuron("ai.llm")]
[InterleavesWhen(nameof(Interleaves))]
internal sealed class LlmNeuron(IServiceProvider? services = null) : DigitalBrain.Neurons.Neuron, ILLM
{
    private const string ModelKeyPrefix = "llm/";
    private readonly SemaphoreSlim _publishing = new(1, 1);
    private string FullKey => $"{Id.Brain.Value}/{Id.Key}";

    public static bool Interleaves(RuntimeInvocation request)
        => request.Method is nameof(ILLM.Generate) or nameof(ILLM.Describe) or nameof(ILLM.Ask) or nameof(ILLM.ClassifyJson) or nameof(ILLM.StreamAsync);

    public async Task<ModelDescriptor> Describe(ModelSelection? selection = null)
    {
        var effectiveSelection = Selection(selection);
        if (services?.GetService<IModelInference>() is { } customInference)
        {
            return await customInference.Describe(effectiveSelection, PinnedModel, CancellationToken.None, BrainKey).ConfigureAwait(true);
        }

        using var resolved = await ResolveClientAsync(effectiveSelection, requiresTools: false, CancellationToken.None).ConfigureAwait(true);
        return resolved.Descriptor;
    }

    public async Task<InferenceResult> Generate(InferenceRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Messages is not { Count: > 0 }) { throw new ArgumentException("At least one message is required.", nameof(request)); }

        var (id, key) = (Guid.NewGuid().ToString("N"), FullKey);
        await Signal(new InferenceStarted(key, id)).ConfigureAwait(true);
        try
        {
            var result = await ExecuteGenerateAsync(request, cancellationToken).ConfigureAwait(true);
            await Signal(new InferenceCompleted(key, id)).ConfigureAwait(true);
            return result;
        }
        catch (Exception error)
        {
            await Signal(new InferenceFailed(key, id, error is OperationCanceledException ? "Cancelled" : error.GetType().Name)).ConfigureAwait(true);
            throw;
        }
    }

    public async IAsyncEnumerable<InferenceUpdate> GenerateStreaming(
        InferenceRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Messages is not { Count: > 0 }) { throw new ArgumentException("At least one message is required.", nameof(request)); }

        var (id, key, completed) = (Guid.NewGuid().ToString("N"), FullKey, false);
        await Signal(new InferenceStarted(key, id)).ConfigureAwait(true);
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        try
        {
            await foreach (var update in StreamCoreAsync(request with { Model = Selection(request.Model) }, lifetime.Token).ConfigureAwait(true))
            {
                yield return update;
            }
            completed = true;
        }
        finally
        {
            await lifetime.CancelAsync();
            await Signal(completed ? new InferenceCompleted(key, id) : new InferenceFailed(key, id, "Stream cancelled, failed or abandoned")).ConfigureAwait(true);
        }
    }

    public async Task<string> Ask(string prompt, string? systemPrompt = null, ModelSelection? model = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        var result = await Generate(new InferenceRequest(BuildMessages(systemPrompt, prompt), model), cancellationToken).ConfigureAwait(true);
        return string.Join('\n', result.Messages.SelectMany(static m => m.Content).OfType<AiText>().Select(static t => t.Text)).Trim();
    }

    public async IAsyncEnumerable<string> StreamAsync(
        string prompt, string? systemPrompt = null, ModelSelection? model = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        await foreach (var update in GenerateStreaming(new InferenceRequest(BuildMessages(systemPrompt, prompt), model), cancellationToken).ConfigureAwait(true))
        {
            foreach (var part in update.Content)
            {
                if (part is AiText { Text.Length: > 0 } text) { yield return text.Text; }
            }
        }
    }

    public async Task<string> ClassifyJson(string prompt, string jsonSchema, string? systemPrompt = null, ModelSelection? model = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        ArgumentException.ThrowIfNullOrWhiteSpace(jsonSchema);
        var descriptor = await Describe(model).ConfigureAwait(true);
        var messages = BuildMessages(systemPrompt, prompt);
        InferenceOptions? options = null;
        if (descriptor.StructuredOutput == CapabilitySupport.Supported) { options = new InferenceOptions(ResponseSchemaJson: jsonSchema); }
        else { messages = [new AiMessage("system", [new AiText($"Reply with one JSON object matching:\n{jsonSchema}")]), .. messages]; }

        return ModelReply.Text(await Generate(new InferenceRequest(messages, model, options), cancellationToken).ConfigureAwait(true));
    }

    protected override Task AdmitSynapse(NeuronId subscriber, IReadOnlyList<Type> signals)
        => subscriber.Brain == Id.Brain
            ? Task.CompletedTask
            : throw new UnauthorizedAccessException($"Neuron {subscriber} of another brain may not subscribe to the model {Id}.");

    private async Task<InferenceResult> ExecuteGenerateAsync(InferenceRequest request, CancellationToken ct)
    {
        var effectiveRequest = request with { Model = Selection(request.Model) };
        if (services?.GetService<IModelInference>() is { } customInference)
        {
            return await customInference.Generate(effectiveRequest, PinnedModel, ct, BrainKey).ConfigureAwait(true);
        }

        using var resolved = await ResolveClientAsync(effectiveRequest.Model, effectiveRequest.Tools is { Count: > 0 }, ct, effectiveRequest.Options).ConfigureAwait(true);
        return await resolved.GenerateAsync(effectiveRequest, ct).ConfigureAwait(true);
    }

    private async IAsyncEnumerable<InferenceUpdate> StreamCoreAsync(InferenceRequest effectiveRequest, [EnumeratorCancellation] CancellationToken ct)
    {
        if (services?.GetService<IModelInference>() is { } customInference)
        {
            await foreach (var update in customInference.GenerateStreaming(effectiveRequest, PinnedModel, ct, BrainKey).ConfigureAwait(true)) { yield return update; }
            yield break;
        }

        using var resolved = await ResolveClientAsync(effectiveRequest.Model, effectiveRequest.Tools is { Count: > 0 }, ct, effectiveRequest.Options).ConfigureAwait(true);
        var (_, settings) = InferenceMapping.Merge(resolved.Selection ?? effectiveRequest.Model, effectiveRequest.Options);
        InferenceMapping.ValidateRequest(effectiveRequest, resolved.Descriptor);
        var options = InferenceMapping.CreateOptions(resolved.Model, settings, resolved.Descriptor);
        AttachStreamTools(effectiveRequest, options);

        await foreach (var update in resolved.Client.GetStreamingResponseAsync(effectiveRequest.Messages.Select(InferenceMapping.ToChatMessage).ToList(), options, ct).ConfigureAwait(true))
        {
            yield return new InferenceUpdate(update.Role?.Value, update.Contents.Where(static c => c is not UsageContent).Select(InferenceMapping.FromContent).ToArray(),
                update.FinishReason?.Value, InferenceMapping.Usage(update.Contents.OfType<UsageContent>().LastOrDefault()?.Details), update.ResponseId, update.MessageId, update.ModelId ?? resolved.Model.Model);
        }
    }

    private static void AttachStreamTools(InferenceRequest effectiveRequest, ChatOptions options)
    {
        if (effectiveRequest.Tools is not { Count: > 0 }) { return; }
        if (effectiveRequest.Tools.Select(static t => t.Name).Distinct(StringComparer.Ordinal).Count() != effectiveRequest.Tools.Count)
        {
            throw new ArgumentException("Tool names must be unique.", nameof(effectiveRequest));
        }

        options.Tools = effectiveRequest.Tools.Select(static tool =>
        {
            using var doc = JsonDocument.Parse(tool.ParametersJson);
            return (AITool)AIFunctionFactory.CreateDeclaration(tool.Name, tool.Description, doc.RootElement.Clone());
        }).ToList();
    }

    private async Task<IModelRoleClient> ResolveClientAsync(ModelSelection? selection, bool requiresTools, CancellationToken ct, InferenceOptions? options = null)
    {
        var (mergedSelection, _) = InferenceMapping.Merge(selection, options);
        var card = PinnedModel is { Value.Length: > 0 } pinned ? KnownModels.Find(pinned.Value) : null;
        var pinnedId = card?.Id.Value ?? PinnedModel?.Value.Trim();
        if (pinnedId is not null && string.IsNullOrWhiteSpace(mergedSelection?.Model)) { mergedSelection = (mergedSelection ?? new()) with { Model = pinnedId }; }

        var brainId = BrainScope.IsValidId(BrainKey) ? Id.Brain : (BrainId?)null;
        var client = services?.GetService<IModelRoleClients>() is { } roleClients
            ? await roleClients.ResolveAsync(brainId, ModelRole.Chat, new ModelRoleClientRequest(mergedSelection, RequiresTools: requiresTools), ct).ConfigureAwait(true)
            : await ModelCatalog.ResolveRoleClientAsync(services, brainId, ModelRole.Chat, mergedSelection, requiresTools: requiresTools, ct: ct).ConfigureAwait(true);

        await ValidatePinnedClientMatchAsync(client, pinnedId, card, selection, requiresTools, ct).ConfigureAwait(true);
        return client;
    }

    private async Task ValidatePinnedClientMatchAsync(IModelRoleClient client, string? pinnedId, ModelCard? card, ModelSelection? selection, bool requiresTools, CancellationToken ct)
    {
        _ = selection;
        if (pinnedId is null || services?.GetService<ModelCatalog>() is not { } catalog) { return; }
        try
        {
            var expected = await catalog.Resolve(BrainKey, new(pinnedId), requiresTools: false, ct).ConfigureAwait(true);
            var toolsFallbackFromDevice = requiresTools && expected.Provider == AiProvider.Device && client.Model.Provider != AiProvider.Device;
            if (!toolsFallbackFromDevice && (client.Model.Provider != expected.Provider || !string.Equals(client.Model.Model, expected.Model, StringComparison.OrdinalIgnoreCase)))
            {
                throw new ArgumentException($"The selected profile does not match pinned model '{card?.Id.Value ?? pinnedId}'.", nameof(selection));
            }
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private static AiMessage[] BuildMessages(string? systemPrompt, string prompt)
        => string.IsNullOrWhiteSpace(systemPrompt)
            ? [new AiMessage("user", [new AiText(prompt)])]
            : [new AiMessage("system", [new AiText(systemPrompt)]), new AiMessage("user", [new AiText(prompt)])];

    private async Task Signal(Signal signal)
    {
        await _publishing.WaitAsync();
        try { await Publish(signal); }
        finally { _publishing.Release(); }
    }

    private string BrainKey => Id.Brain.Value;
    private ModelId? PinnedModel => Id.Key.StartsWith(ModelKeyPrefix, StringComparison.Ordinal) && Id.Key.Length > ModelKeyPrefix.Length ? new ModelId(Id.Key[ModelKeyPrefix.Length..]) : null;

    private ModelSelection? Selection(ModelSelection? selection)
    {
        if (selection is not null) { return selection; }
        var unnamed = FullKey == ModelAddress.Key(BrainKey);
        var hasProfile = services?.GetService<ModelCatalog>()?.HasProfile(Id.Key) ?? services?.GetService<IModelInference>()?.HasProfile(Id.Key) ?? false;
        return unnamed || (PinnedModel is not null && !hasProfile) ? null : new(Id.Key);
    }
}
