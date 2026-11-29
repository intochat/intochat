using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Apps;

internal sealed class CreatorPolicyModel(IServiceProvider plain, IOptions<AppsOptions> options) : IPolicyModel
{
    private string Model => options.Value.AuthorModel ?? KnownModels.Gpt56Luna.Id.Value;

    public Task<ModelDescriptor?> Describe(string brainId, CancellationToken ct)
        => CreatorModel.Describe(plain, brainId, Model, ct);

    public Task<InferenceResult> Generate(string brainId, InferenceRequest request, CancellationToken ct)
        => CreatorModel.Generate(plain, brainId, Model, request, ct);
}
