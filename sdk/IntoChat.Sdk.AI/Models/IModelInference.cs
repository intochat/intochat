using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Audio;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Inference;

namespace IntoChat.Sdk.AI.Models;

public interface IModelInference
{
    bool HasProfile(string name);

    Task<ModelDescriptor> Describe(ModelSelection? selection, ModelId? model, CancellationToken cancellationToken, string? brainId);

    Task<InferenceResult> Generate(InferenceRequest request, ModelId? model, CancellationToken cancellationToken, string? brainId);

    IAsyncEnumerable<InferenceUpdate> GenerateStreaming(InferenceRequest request, ModelId? model, CancellationToken cancellationToken, string? brainId);
}
