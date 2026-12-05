using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using DigitalBrain.Access;
using DigitalBrain.Contracts;
using IntoChat.OS.Modules.AI.Inference;

namespace IntoChat.OS.Modules.AI.Models;

[NeuronAlias("ai.llm"), DefaultNeuronType("ai.llm"), DefaultNeuronKey(DefaultKey)]
// One model serves every brain; each caller is metered and granted as its own brain.
[DigitalBrain.Access.Shared]
public interface ILLM
{
    const string DefaultKey = "models";

    static string Key(string brainId, ModelId model)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        if (brainId.Contains('/')) { throw new ArgumentException($"'{brainId}' is a neuron key, not a brain id.", nameof(brainId)); }
        ArgumentException.ThrowIfNullOrWhiteSpace(model.Value);
        return $"{brainId}/llm/{model.Value}";
    }

    Task<ModelDescriptor> Describe(ModelSelection? selection = null);
    [DigitalBrain.Contracts.CallTimeout(600000)] Task<InferenceResult> Generate(InferenceRequest request, CancellationToken cancellationToken = default);
    [DigitalBrain.Contracts.CallTimeout(600000)] IAsyncEnumerable<InferenceUpdate> GenerateStreaming(InferenceRequest request, CancellationToken cancellationToken = default);

    [DigitalBrain.Contracts.CallTimeout(600000)]
    Task<string> Ask(string prompt, string? systemPrompt = null, ModelSelection? model = null, CancellationToken cancellationToken = default);

    [DigitalBrain.Contracts.CallTimeout(600000)]
    IAsyncEnumerable<string> StreamAsync(string prompt, string? systemPrompt = null, ModelSelection? model = null, CancellationToken cancellationToken = default);

    [DigitalBrain.Contracts.CallTimeout(600000)]
    IAsyncEnumerable<string> StreamTurn(
        string prompt,
        string? systemPrompt = null,
        string[]? toolContracts = null,
        string? conversationKey = null,
        ModelSelection? model = null,
        bool includeOpenAppOperations = false,
        CancellationToken cancellationToken = default);

    [DigitalBrain.Contracts.CallTimeout(600000)]
    Task<string> ClassifyJson(string prompt, string jsonSchema, string? systemPrompt = null, ModelSelection? model = null, CancellationToken cancellationToken = default);
}

public static class LlmExtensions
{
    public static ILLM For(this ILLM llm, ModelRole role)
    {
        ArgumentNullException.ThrowIfNull(llm);
        return new ScopedLlm(llm, new ModelSelection(Model: role.ToString().ToLowerInvariant()));
    }

    public static ILLM For(this ILLM llm, ModelCard model)
    {
        ArgumentNullException.ThrowIfNull(llm);
        ArgumentNullException.ThrowIfNull(model);
        return new ScopedLlm(llm, new ModelSelection(Model: model.Id.Value));
    }

    private sealed class ScopedLlm(ILLM inner, ModelSelection defaultSelection) : ILLM
    {
        public Task<ModelDescriptor> Describe(ModelSelection? selection = null)
            => inner.Describe(selection ?? defaultSelection);

        public Task<InferenceResult> Generate(InferenceRequest request, CancellationToken cancellationToken = default)
            => inner.Generate(request.Model is null ? request with { Model = defaultSelection } : request, cancellationToken);

        public IAsyncEnumerable<InferenceUpdate> GenerateStreaming(InferenceRequest request, CancellationToken cancellationToken = default)
            => inner.GenerateStreaming(request.Model is null ? request with { Model = defaultSelection } : request, cancellationToken);

        public Task<string> Ask(string prompt, string? systemPrompt = null, ModelSelection? model = null, CancellationToken cancellationToken = default)
            => inner.Ask(prompt, systemPrompt, model ?? defaultSelection, cancellationToken);

        public IAsyncEnumerable<string> StreamAsync(string prompt, string? systemPrompt = null, ModelSelection? model = null, CancellationToken cancellationToken = default)
            => inner.StreamAsync(prompt, systemPrompt, model ?? defaultSelection, cancellationToken);

        public IAsyncEnumerable<string> StreamTurn(
            string prompt,
            string? systemPrompt = null,
            string[]? toolContracts = null,
            string? conversationKey = null,
            ModelSelection? model = null,
            bool includeOpenAppOperations = false,
            CancellationToken cancellationToken = default)
            => inner.StreamTurn(prompt, systemPrompt, toolContracts, conversationKey, model ?? defaultSelection, includeOpenAppOperations, cancellationToken);

        public Task<string> ClassifyJson(string prompt, string jsonSchema, string? systemPrompt = null, ModelSelection? model = null, CancellationToken cancellationToken = default)
            => inner.ClassifyJson(prompt, jsonSchema, systemPrompt, model ?? defaultSelection, cancellationToken);
    }

    public static Task<T> ClassifyAsync<T>(
        this ILLM llm,
        string prompt,
        JsonTypeInfo<T> jsonTypeInfo,
        string? systemPrompt = null,
        ModelSelection? model = null,
        int maxCorrections = ModelReply.Corrections,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(llm);
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        ArgumentNullException.ThrowIfNull(jsonTypeInfo);
        AiMessage[] messages = string.IsNullOrWhiteSpace(systemPrompt)
            ? [new("user", [new AiText(prompt)])]
            : [new("system", [new AiText(systemPrompt)]), new("user", [new AiText(prompt)])];
        return ClassifyCoreAsync(llm, messages, model, jsonTypeInfo, maxCorrections, cancellationToken);
    }

    [RequiresUnreferencedCode("Use the JsonTypeInfo<T> overload for AOT-compiled callers.")]
    [RequiresDynamicCode("Use the JsonTypeInfo<T> overload for AOT-compiled callers.")]
    public static async Task<T> ClassifyAsync<T>(
        this ILLM llm,
        string prompt,
        string? systemPrompt = null,
        ModelSelection? model = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(llm);
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        var props = typeof(T).GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
            .Select(p => $"\"{char.ToLowerInvariant(p.Name[0])}{p.Name[1..]}\": {p.PropertyType.Name}");
        var schema = $$"""{"type":"object","description":"{{typeof(T).Name}} ({{string.Join(", ", props)}})"}""";
        var raw = await llm.ClassifyJson(prompt, schema, systemPrompt, model, cancellationToken).ConfigureAwait(false);
        var obj = ModelReply.Object(raw);
        return JsonSerializer.Deserialize<T>(obj.GetRawText(), JsonSerializerOptions.Web)
            ?? throw new InvalidDataException($"Could not deserialize LLM response as {typeof(T).Name}.");
    }

    private static async Task<T> ClassifyCoreAsync<T>(
        ILLM llm,
        AiMessage[] messages,
        ModelSelection? model,
        JsonTypeInfo<T> jsonTypeInfo,
        int maxCorrections,
        CancellationToken ct)
    {
        var descriptor = await llm.Describe(model).ConfigureAwait(false);
        return await ModelReply.Ask(
            (request, token) => llm.Generate(request with { Model = model }, token),
            descriptor,
            messages,
            jsonTypeInfo,
            maxCorrections,
            ct).ConfigureAwait(false);
    }
}
