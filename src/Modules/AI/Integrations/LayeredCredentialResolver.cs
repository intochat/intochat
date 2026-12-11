using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Connections.Connectors;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Identity.Contracts.Entries;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Modules.AI;

/// <summary>
/// Resolves cloud AI provider credentials by checking the brain's Vault first and falling back to
/// <see cref="IConfiguration"/> (e.g. Aspire-injected parameters).
/// </summary>
internal sealed class LayeredCredentialResolver(
    IConfiguration? configuration = null,
    IBrainProviderKeys? brainKeys = null,
    EdgeAuthority? edge = null) : ICredentialResolver
{
    public async ValueTask<ResolvedCredentials> ResolveAsync(BrainId? brainId, AiProvider provider, CancellationToken ct = default)
    {
        if (!AiIntegrations.KeyedProviders.Contains(provider))
        {
            return new ResolvedCredentials(null);
        }

        var integrationId = AiIntegrations.IdOf(provider);
        string? apiKey = null;

        if (brainId is { } brain && brainKeys is not null && BrainScope.IsValidId(brain.Value))
        {
            using var own = edge?.Enter(edge.Module(AIModule.ModuleName, brain));
            try
            {
                var vaultKey = await brainKeys.Release(brain.Value, integrationId, ct).ConfigureAwait(false);
                if (vaultKey is { Length: > 0 })
                {
                    apiKey = vaultKey;
                }
            }
            catch (ArgumentException)
            {
                // Brain or integration key not present in Vault; fall back to configuration.
            }
        }

        apiKey ??= configuration?[IntegrationSchema.Key(integrationId, AiIntegrations.ApiKeyField)];
        var endpoint = configuration?[IntegrationSchema.Key(integrationId, AiIntegrations.EndpointField)];

        return new ResolvedCredentials(
            string.IsNullOrWhiteSpace(apiKey) ? null : apiKey,
            string.IsNullOrWhiteSpace(endpoint) ? null : endpoint);
    }
}
