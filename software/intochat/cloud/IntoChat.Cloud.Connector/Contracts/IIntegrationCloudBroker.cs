using IntoChat.Sdk.Wire.Cloud;

namespace IntoChat.Software.IntoChat.Cloud;

public interface IIntegrationCloudBroker
{
    ValueTask<bool> IsAvailableAsync(CancellationToken ct = default);
    Task<BrokerTokens> RefreshTokenAsync(string service, string refreshToken, CancellationToken ct = default);
    Task<BrokerRevocation> RevokeTokenAsync(string service, BrokerTokenRevokeRequest request, CancellationToken ct = default);
    Task<BrokerInstallationToken> InstallationTokenAsync(BrokerInstallationTokenRequest request, CancellationToken ct = default);
    Task<BrokerOAuthStart> StartOAuthAsync(string service, BrokerOAuthStartRequest request, CancellationToken ct = default);
    Task<BrokerTokens?> CompleteOAuthAsync(string service, BrokerOAuthCompleteRequest request, CancellationToken ct = default);
    Task<GitHubHookRegistered> RegisterGitHubHookAsync(GitHubHookRegistration registration, CancellationToken ct = default);
    Task<bool> UnregisterGitHubHookAsync(long installationId, CancellationToken ct = default);
    Task<int> CatchUpGitHubAsync(long installationId, DateTimeOffset since, CancellationToken ct = default);
}
