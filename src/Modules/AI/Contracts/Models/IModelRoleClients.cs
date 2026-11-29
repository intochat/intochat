using DigitalBrain;
using IntoChat.OS.Modules.AI.Inference;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Models;

// The model seam for modules that do not own the model catalog: a role resolves to a chat client and the model behind it. The AI
// module registers it in process; it is not a wire contract (an IChatClient never crosses a grain call).
public interface IModelRoleClients
{
    // The role's model for the brain: the explicit selection when it resolves, else the brain's choice for the role. Throws
    // NoProviderConfiguredException when no provider can serve the role.
    Task<IModelRoleClient> ResolveAsync(BrainId? brain, ModelRole role, ModelRoleClientRequest? request = null, CancellationToken ct = default);

    // A keyed cloud frontier model for the role, or null when no cloud provider is keyed.
    Task<IModelRoleClient?> ResolveFrontierAsync(BrainId? brain, ModelRole role, bool requiresTools = false, CancellationToken ct = default);

    // The selection the catalog decides for the role, or null when this host has no catalog and the inference default applies.
    Task<ModelSelection?> DecideAsync(BrainId? brain, ModelRole role, CancellationToken ct = default);
}

public sealed record ModelRoleClientRequest(ModelSelection? ExplicitSelection = null, bool RequiresTools = false, int? OllamaContextWindowTokens = null);

// A chat client resolved for a role, with the model it resolved to. Disposing disposes the client.
public interface IModelRoleClient : IDisposable
{
    IChatClient Client { get; }

    ResolvedModel Model { get; }

    ModelDescriptor Descriptor { get; }

    ModelSelection? Selection { get; }

    Task<InferenceResult> GenerateAsync(InferenceRequest request, CancellationToken ct = default);
}
