using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Connections.Integrations;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Identity.Contracts.Entries;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI;

internal sealed partial class LayeredCredentialResolver(
    IModuleIntegrations<AIModule>? integrations = null,
    IBrainProviderKeys? brainKeys = null,
    EdgeAuthority? edge = null,
    ILogger<LayeredCredentialResolver>? logger = null) : ICredentialResolver
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<LayeredCredentialResolver>.Instance;

    public async ValueTask<ResolvedCredentials> ResolveAsync(BrainId? brainId, AiProvider provider, CancellationToken ct = default)
    {
        if (!AiIntegrations.KeyedProviders.Contains(provider)) { return new ResolvedCredentials(null); }

        var integrationId = AiIntegrations.IdOf(provider);
        var apiKey = await TryReadBrainVaultKeyAsync(brainId, integrationId, ct).ConfigureAwait(false);
        var (deploymentEndpoint, deploymentKey) = await TryReadDeploymentIntegrationAsync(integrationId, apiKey is null, ct).ConfigureAwait(false);
        apiKey ??= deploymentKey;

        return new ResolvedCredentials(
            string.IsNullOrWhiteSpace(apiKey) ? null : apiKey,
            string.IsNullOrWhiteSpace(deploymentEndpoint) ? null : deploymentEndpoint);
    }

    private async Task<string?> TryReadBrainVaultKeyAsync(BrainId? brainId, string integrationId, CancellationToken ct)
    {
        if (brainId is not { } brain || brain.IsSystem || brainKeys is null || !BrainScope.IsValidId(brain.Value))
        {
            return null;
        }

        using var own = edge?.Enter(edge.Module(AIModule.ModuleName, brain));
        try
        {
            var vaultKey = await brainKeys.Release(brain.Value, integrationId, ct).ConfigureAwait(false);
            return vaultKey is { Length: > 0 } ? vaultKey : null;
        }
        catch (ArgumentException ex)
        {
            LogVaultKeyMissing(_logger, ex, brain.Value, integrationId);
            return null;
        }
    }

    private async Task<(string? Endpoint, string? ApiKey)> TryReadDeploymentIntegrationAsync(
        string integrationId,
        bool needKey,
        CancellationToken ct)
    {
        if (integrations is null) { return (null, null); }
        try
        {
            using var own = edge?.Enter(edge.Module(AIModule.ModuleName, BrainId.Kernel));
            var handle = integrations.Get(integrationId);
            var snapshot = await handle.ReadAsync(ct).ConfigureAwait(false);
            var endpoint = snapshot.Settings.TryGetValue(AiIntegrations.EndpointField, out var configured) && !string.IsNullOrWhiteSpace(configured)
                ? configured
                : null;
            if (!needKey || snapshot.Status != IntegrationStatus.Ready) { return (endpoint, null); }

            var released = await handle.ReleaseAsync(ct).ConfigureAwait(false);
            var key = released.Values.TryGetValue(AiIntegrations.ApiKeyField, out var releasedKey) && !string.IsNullOrWhiteSpace(releasedKey)
                ? releasedKey
                : null;
            return (endpoint, key);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            WarnResolvingDeploymentIntegration(_logger, error);
            return (null, null);
        }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Brain vault key missing for brain '{BrainId}' integration '{IntegrationId}'.")]
    private static partial void LogVaultKeyMissing(ILogger logger, Exception exception, string brainId, string integrationId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed resolving deployment AI integration credentials.")]
    private static partial void WarnResolvingDeploymentIntegration(ILogger logger, Exception exception);
}
