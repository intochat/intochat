using DigitalBrain;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Models;

// IModelRoleClients over this host's model catalog, falling back to a registered IModelInference when the host runs without one.
internal sealed class ModelRoleClients(
    IServiceProvider services,
    ILogger<ModelCatalog>? logger = null,
    ILoggerFactory? loggerFactory = null) : IModelRoleClients
{
    public async Task<IModelRoleClient> ResolveAsync(BrainId? brain, ModelRole role, ModelRoleClientRequest? request = null, CancellationToken ct = default)
        => await ModelCatalog.ResolveRoleClientAsync(
            services,
            brain,
            role,
            request?.ExplicitSelection,
            requiresTools: request?.RequiresTools ?? false,
            ollamaContextWindowTokens: request?.OllamaContextWindowTokens,
            ct: ct,
            logger: logger,
            loggerFactory: loggerFactory).ConfigureAwait(false);

    public async Task<IModelRoleClient?> ResolveFrontierAsync(BrainId? brain, ModelRole role, bool requiresTools = false, CancellationToken ct = default)
        => services.GetService<ModelCatalog>() is { } catalog
            ? await catalog.ResolveFrontierClientAsync(brain, role, requiresTools, ct: ct).ConfigureAwait(false)
            : null;

    public async Task<ModelSelection?> DecideAsync(BrainId? brain, ModelRole role, CancellationToken ct = default)
    {
        if (services.GetService<ModelCatalog>() is not { } catalog)
        {
            return null;
        }

        var resolved = await catalog.Decide(brain?.Value, role, null, requiresTools: false, ct).ConfigureAwait(false);
        return new ModelSelection(resolved.Model, resolved.Profile);
    }
}
