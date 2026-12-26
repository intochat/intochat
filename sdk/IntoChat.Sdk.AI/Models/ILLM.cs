using Orleans;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Audio;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Tools;
using IntoChat.Sdk.AI.Inference;

namespace IntoChat.Sdk.AI.Models;

[NeuronAlias("ai.llm"), DefaultNeuronType("ai.llm"), DefaultNeuronKey(DefaultKey)]
[Shared]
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
    [ResponseTimeout("00:10:00")] Task<InferenceResult> Generate(InferenceRequest request, CancellationToken cancellationToken = default);
    [ResponseTimeout("00:10:00")] IAsyncEnumerable<InferenceUpdate> GenerateStreaming(InferenceRequest request, CancellationToken cancellationToken = default);
    [ResponseTimeout("00:10:00")] Task<string> Ask(string prompt, string? systemPrompt = null, ModelSelection? model = null, CancellationToken cancellationToken = default);
    [ResponseTimeout("00:10:00")] IAsyncEnumerable<string> StreamAsync(string prompt, string? systemPrompt = null, ModelSelection? model = null, CancellationToken cancellationToken = default);
    [ResponseTimeout("00:10:00")] Task<string> ClassifyJson(string prompt, string jsonSchema, string? systemPrompt = null, ModelSelection? model = null, CancellationToken cancellationToken = default);
}
