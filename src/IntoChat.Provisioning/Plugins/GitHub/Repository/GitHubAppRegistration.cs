using IntoChat.Capabilities.Connections.Connectors;
using Microsoft.Extensions.Configuration;

namespace IntoChat.Modules.Microsoft.GitHub;

internal sealed record GitHubAppCredentials(long AppId, string PrivateKeyPem);

internal sealed class GitHubAppRegistration(IConfiguration configuration)
{
    private const string IntegrationId = "github";
    private const string AppIdField = "AppId";
    private const string PrivateKeyField = "PrivateKeyPem";
    private const string ClientIdField = "ClientId";
    private const string ClientSecretField = "ClientSecret";

    internal Task<long?> ReadAppIdAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var text = configuration.IntegrationValue(IntegrationId, AppIdField);
        return Task.FromResult(long.TryParse(text, out var appId) && appId > 0 ? appId : (long?)null);
    }

    internal Task<string?> ReadOptionalSecretAsync(string field, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(configuration.IntegrationValue(IntegrationId, field));
    }

    internal Task<(string ClientId, string ClientSecret)?> ReadOAuthClientAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var clientId = configuration.IntegrationValue(IntegrationId, ClientIdField);
        var secret = configuration.IntegrationValue(IntegrationId, ClientSecretField);
        return Task.FromResult(string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(secret)
            ? ((string, string)?)null
            : (clientId.Trim(), secret));
    }

    internal Task<GitHubAppCredentials> ReleaseAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var text = configuration.IntegrationValue(IntegrationId, AppIdField);
        var key = configuration.IntegrationValue(IntegrationId, PrivateKeyField);
        if (!long.TryParse(text, out var appId) || appId <= 0 || string.IsNullOrWhiteSpace(key))
        {
            throw new GitHubUnavailableException("The GitHub App is not registered for this deployment.");
        }
        return Task.FromResult(new GitHubAppCredentials(appId, key.Replace("\\n", "\n", StringComparison.Ordinal)));
    }
}
