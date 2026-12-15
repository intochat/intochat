using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Connections.Integrations;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Identity.Contracts.Entries;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI;

/// <summary>
/// Resolves cloud AI provider credentials by checking the brain's Vault first (<see cref="IBrainProviderKeys"/>)
/// and falling back to deployment integration handles (<see cref="IModuleIntegrations{TModule}"/>).
/// </summary>
internal sealed partial class LayeredCredentialResolver(
    IModuleIntegrations<AIModule>? integrations = null,
    IBrainProviderKeys? brainKeys = null,
    EdgeAuthority? edge = null,
    ILogger<LayeredCredentialResolver>? logger = null) : ICredentialResolver
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<LayeredCredentialResolver>.Instance;

    public async ValueTask<ResolvedCredentials> ResolveAsync(BrainId? brainId, AiProvider provider, CancellationToken ct = default)
    {
        if (!AiIntegrations.KeyedProviders.Contains(provider))
        {
            return new ResolvedCredentials(null);
        }

        var integrationId = AiIntegrations.IdOf(provider);
        string? apiKey = null;

        if (brainId is { } brain && !brain.IsSystem && brainKeys is not null && BrainScope.IsValidId(brain.Value))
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
                // Brain or integration key not present in Vault; fall back to deployment integration.
            }
        }

        string? endpoint = null;
        if (integrations is not null)
        {
            try
            {
                using var own = edge?.Enter(edge.Module(AIModule.ModuleName, BrainId.Kernel));
                var handle = integrations.Get(integrationId);
                var snapshot = await handle.ReadAsync(ct).ConfigureAwait(false);
                if (snapshot.Settings.TryGetValue(AiIntegrations.EndpointField, out var configuredEndpoint)
                    && !string.IsNullOrWhiteSpace(configuredEndpoint))
                {
                    endpoint = configuredEndpoint;
                }

                if (apiKey is null && snapshot.Status == IntegrationStatus.Ready)
                {
                    var released = await handle.ReleaseAsync(ct).ConfigureAwait(false);
                    if (released.Values.TryGetValue(AiIntegrations.ApiKeyField, out var releasedKey)
                        && !string.IsNullOrWhiteSpace(releasedKey))
                    {
                        apiKey = releasedKey;
                    }
                }
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Warn_resolving_deployment_AI_integration_(_logger, error);
            }
        }

        return new ResolvedCredentials(
            string.IsNullOrWhiteSpace(apiKey) ? null : apiKey,
            string.IsNullOrWhiteSpace(endpoint) ? null : endpoint);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "resolving deployment AI integration credentials")]
    private static partial void Warn_resolving_deployment_AI_integration_(ILogger logger, Exception exception);
}
