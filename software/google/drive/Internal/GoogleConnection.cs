using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Orleans;
using Orleans;
using Orleans.Runtime;

namespace Google.Software.Drive.Internal;

[GenerateSerializer, Alias("google.connection-state")]
internal sealed record GoogleConnectionState : ConnectionState
{
    [Id(10)]
    public string[] GrantedScopes { get; init; } = [];

    [Id(11)]
    public string? AccountEmail { get; init; }
}

public interface IGoogleConnection : IConnection, IGrainWithStringKey
{
    Task<string?> GetAccessTokenAsync(string[]? requiredScopes = null, bool forceRefresh = false, CancellationToken ct = default);
}

/// <summary>
/// Non-reentrant Orleans grain managing Google Workspace OAuth 2.1 tokens (Drive + Gmail).
/// Because Orleans executes non-reentrant grain turns sequentially, concurrent Drive and Gmail
/// calls automatically share a cluster-wide single-flight refresh lock.
/// </summary>
[GrainType("google")]
internal sealed class GoogleConnection(
    [PersistentState("google-connection", "brain-state")] IPersistentState<GoogleConnectionState> state)
    : ConnectionGrainBase<GoogleConnectionState>(state), IGoogleConnection
{
    public static readonly ConnectorDefinition Definition = new(
        Id: "google",
        DisplayName: "Google Workspace (Drive & Gmail)",
        AuthMethods: ["google-oauth"],
        RequiredIntegrations: ["google"])
    {
        OAuthMethods =
        [
            new OAuthMethod(
                Id: "google-oauth",
                AuthorizationEndpoint: "https://accounts.google.com/o/oauth2/v2/auth",
                TokenEndpoint: "https://oauth2.googleapis.com/token",
                Scopes:
                [
                    "https://www.googleapis.com/auth/drive.file",
                    "https://www.googleapis.com/auth/drive.readonly",
                    "https://www.googleapis.com/auth/gmail.readonly",
                    "https://www.googleapis.com/auth/gmail.compose",
                ],
                IntegrationId: "google",
                Pkce: true)
            {
                AuthorizationParameters = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["access_type"] = "offline",
                    ["prompt"] = "consent",
                    ["include_granted_scopes"] = "true",
                },
            },
        ],
    };

    public async Task<string?> GetAccessTokenAsync(
        string[]? requiredScopes = null,
        bool forceRefresh = false,
        CancellationToken ct = default)
    {
        _ = requiredScopes;
        if (State.Status != ConnectionStatus.Connected)
        {
            return null;
        }

        return await UseCredentialAsync(async (cred, token) =>
        {
            if (forceRefresh && !string.IsNullOrWhiteSpace(cred.Refresh))
            {
                var rotated = await RefreshAsync(cred, token);
                await AcceptGrant(rotated);
                return rotated.AccessToken;
            }

            return cred.Value;
        }, ct);
    }

    protected override Task<ConnectionProbeResult> ProbeAsync(Credential credential, CancellationToken ct)
    {
        _ = ct;
        var ok = !string.IsNullOrWhiteSpace(credential.Value);
        return Task.FromResult(ok
            ? ConnectionProbeResult.Connected(State.AccountEmail ?? "google-account")
            : ConnectionProbeResult.Failing("Missing Google OAuth access token."));
    }
}
