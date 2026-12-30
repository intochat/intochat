using Google.Software.Calendar.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Orleans;
using Orleans;
using Orleans.Runtime;

namespace Google.Software.Calendar.Internal;

[GenerateSerializer, Alias("google.calendar.connection-state")]
internal sealed record GoogleCalendarConnectionState : ConnectionState
{
    [Id(10)]
    public string[] GrantedScopes { get; init; } = [];

    [Id(11)]
    public string? AccountEmail { get; init; }
}

/// <summary>
/// Non-reentrant Orleans grain managing Google Calendar read-only OAuth 2.1 tokens.
/// Requests strictly <c>https://www.googleapis.com/auth/calendar.readonly</c> so IntoChat never
/// modifies or deletes user calendar events.
/// </summary>
[GrainType("google-calendar")]
internal sealed class GoogleCalendarConnection(
    [PersistentState("google-calendar-connection", "brain-state")] IPersistentState<GoogleCalendarConnectionState> state)
    : ConnectionGrainBase<GoogleCalendarConnectionState>(state), IGoogleCalendarConnection
{
    public static readonly ConnectorDefinition Definition = new(
        Id: "google-calendar",
        DisplayName: "Google Calendar",
        AuthMethods: ["google-calendar-oauth"],
        RequiredIntegrations: ["google"])
    {
        OAuthMethods =
        [
            new OAuthMethod(
                Id: "google-calendar-oauth",
                AuthorizationEndpoint: "https://accounts.google.com/o/oauth2/v2/auth",
                TokenEndpoint: "https://oauth2.googleapis.com/token",
                Scopes:
                [
                    GoogleCalendarSoftware.ReadOnlyScope,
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
            ? ConnectionProbeResult.Connected(State.AccountEmail ?? "google-calendar-account")
            : ConnectionProbeResult.Failing("Missing Google Calendar OAuth access token."));
    }
}
