using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Connections.Connectors;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Identity.Contracts.Entries;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Modules.AI;

/// <summary>
/// Resolves cloud AI provider API keys by checking the brain's Vault first and falling back to
/// <see cref="IConfiguration"/> (e.g. Aspire-injected parameters).
/// </summary>
internal sealed class LayeredCredentialResolver(
    IConfiguration? configuration = null,
    IBrainProviderKeys? brainKeys = null,
    EdgeAuthority? edge = null) : ICredentialResolver
{
    public async ValueTask<string?> ResolveApiKeyAsync(BrainId brainId, AiProvider provider, CancellationToken ct = default)
    {
        if (!AiIntegrations.KeyedProviders.Contains(provider))
        {
            return null;
        }

        var integrationId = AiIntegrations.IdOf(provider);

        if (brainKeys is not null && BrainScope.IsValidId(brainId.Value))
        {
            using var own = edge?.Enter(edge.Module(AIModule.ModuleName, brainId));
            try
            {
                var vaultKey = await brainKeys.Release(brainId.Value, integrationId, ct).ConfigureAwait(false);
                if (vaultKey is { Length: > 0 })
                {
                    return vaultKey;
                }
            }
            catch (ArgumentException)
            {
                // Brain or integration key not present in Vault; fall back to configuration.
            }
        }

        var configKey = configuration?[IntegrationSchema.Key(integrationId, AiIntegrations.ApiKeyField)];
        return configKey is { Length: > 0 } ? configKey : null;
    }
}
