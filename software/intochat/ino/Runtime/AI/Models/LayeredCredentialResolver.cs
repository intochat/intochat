using IntoChat.Access;
using IntoChat.Capabilities.Connections.Connectors;
using IntoChat.Host.Orleans;
using IntoChat.Host.Vault;
using IntoChat.Modules.AI.Models;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.Modules.AI;

internal sealed partial class LayeredCredentialResolver(
    IConfiguration? configuration = null,
    IServiceProvider? services = null,
    CallerAuthority? edge = null,
    ILogger<LayeredCredentialResolver>? logger = null) : ICredentialResolver
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<LayeredCredentialResolver>.Instance;

    public async ValueTask<ResolvedCredentials> ResolveAsync(BrainId? brainId, AiProvider provider, CancellationToken ct = default)
    {
        if (!AiIntegrations.IsKeyed(provider) && provider != AiProvider.TypeSafe)
        {
            return new ResolvedCredentials(null);
        }

        var integrationId = AiIntegrations.IdOf(provider);
        var apiKey = AiIntegrations.IsKeyed(provider)
            ? await TryReadBrainVaultKeyAsync(brainId, integrationId, ct).ConfigureAwait(false)
            : null;
        var deploymentEndpoint = configuration?.IntegrationValue(integrationId, AiIntegrations.EndpointField);
        apiKey ??= configuration?.IntegrationValue(integrationId, AiIntegrations.ApiKeyField);

        return new ResolvedCredentials(
            string.IsNullOrWhiteSpace(apiKey) ? null : apiKey,
            string.IsNullOrWhiteSpace(deploymentEndpoint) ? null : deploymentEndpoint);
    }

    private async Task<string?> TryReadBrainVaultKeyAsync(BrainId? brainId, string integrationId, CancellationToken ct)
    {
        if (brainId is not { } brain || brain.IsSystem || services is null || edge is null || !BrainId.IsValid(brain.Value))
        {
            return null;
        }

        try
        {
            var secretRef = new SecretRef { Reference = $"secret://{brain.Value}/{IVault.ProviderSecret(integrationId)}", Label = integrationId, Status = SecretStatus.Set };
            var vaultKey = await edge.AsKernel(brain, () => SiloNeurons.Get<IVault>(services, IVault.ForBrain(brain.Value)).Resolve(secretRef).WaitAsync(ct)).ConfigureAwait(false);
            return vaultKey is { Length: > 0 } ? vaultKey : null;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            LogVaultKeyMissing(_logger, ex, brain.Value, integrationId);
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Brain vault key missing for brain '{BrainId}' integration '{IntegrationId}'.")]
    private static partial void LogVaultKeyMissing(ILogger logger, Exception exception, string brainId, string integrationId);
}
