using DigitalBrain;
using IntoChat.OS.Modules.AI.Inference;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Models;

public interface IModelRoleClients
{
    Task<IModelRoleClient> ResolveAsync(BrainId? brain, ModelRole role, ModelRoleClientRequest? request = null, CancellationToken ct = default);
    Task<IModelRoleClient?> ResolveFrontierAsync(BrainId? brain, ModelRole role, bool requiresTools = false, CancellationToken ct = default);
    Task<ModelSelection?> DecideAsync(BrainId? brain, ModelRole role, CancellationToken ct = default);
}

public sealed record ModelRoleClientRequest(ModelSelection? ExplicitSelection = null, bool RequiresTools = false, int? OllamaContextWindowTokens = null);

public interface IModelRoleClient : IDisposable
{
    IChatClient Client { get; }
    ResolvedModel Model { get; }
    ModelDescriptor Descriptor { get; }
    ModelSelection? Selection { get; }
    Task<InferenceResult> GenerateAsync(InferenceRequest request, CancellationToken ct = default);
}
