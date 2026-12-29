using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Orleans;
using Orleans;
using Orleans.Concurrency;
using Orleans.Runtime;

namespace Microsoft.Software.Orleans.Serialization;

[GenerateSerializer, Alias("brain.state")]
internal struct BrainStateSurrogate
{
    [Id(0)] public Owner Owner;
    [Id(1)] public DateTimeOffset CreatedAt;
}

[RegisterConverter]
internal sealed class BrainStateSurrogateConverter : IConverter<BrainState, BrainStateSurrogate>
{
    public BrainState ConvertFromSurrogate(in BrainStateSurrogate surrogate) => new(surrogate.Owner, surrogate.CreatedAt);
    public BrainStateSurrogate ConvertToSurrogate(in BrainState value) => new() { Owner = value.Owner, CreatedAt = value.CreatedAt };
}

[GenerateSerializer, Alias("connection.view")]
internal struct ConnectionViewSurrogate
{
    [Id(0)] public string ConnectorId;
    [Id(1)] public string ConnectionId;
    [Id(2)] public string AuthMethodId;
    [Id(3)] public ConnectionStatus Status;
    [Id(4)] public string? Account;
    [Id(5)] public DateTimeOffset? ExpiresAt;
    [Id(6)] public DateTimeOffset? LastProbedAt;
    [Id(7)] public string? Detail;
}

[RegisterConverter]
internal sealed class ConnectionViewSurrogateConverter : IConverter<ConnectionView, ConnectionViewSurrogate>
{
    public ConnectionView ConvertFromSurrogate(in ConnectionViewSurrogate s)
        => new(s.ConnectorId, s.ConnectionId, s.AuthMethodId, s.Status, s.Account, s.ExpiresAt, s.LastProbedAt, s.Detail);

    public ConnectionViewSurrogate ConvertToSurrogate(in ConnectionView v) => new()
    {
        ConnectorId = v.ConnectorId,
        ConnectionId = v.ConnectionId,
        AuthMethodId = v.AuthMethodId,
        Status = v.Status,
        Account = v.Account,
        ExpiresAt = v.ExpiresAt,
        LastProbedAt = v.LastProbedAt,
        Detail = v.Detail,
    };
}

[GenerateSerializer, Alias("connection.oauth-grant")]
internal struct OAuthGrantSurrogate
{
    [Id(0)] public string AuthMethodId;
    [Id(1)] public string AccessToken;
    [Id(2)] public string? RefreshToken;
    [Id(3)] public DateTimeOffset? ExpiresAt;
    [Id(4)] public string Scopes;
    [Id(5)] public string? Target;
    [Id(6)] public string Response;
}

[RegisterConverter]
internal sealed class OAuthGrantSurrogateConverter : IConverter<OAuthGrant, OAuthGrantSurrogate>
{
    public OAuthGrant ConvertFromSurrogate(in OAuthGrantSurrogate s)
        => new(s.AuthMethodId, s.AccessToken, s.RefreshToken, s.ExpiresAt, s.Scopes, s.Target, s.Response);

    public OAuthGrantSurrogate ConvertToSurrogate(in OAuthGrant v) => new()
    {
        AuthMethodId = v.AuthMethodId,
        AccessToken = v.AccessToken,
        RefreshToken = v.RefreshToken,
        ExpiresAt = v.ExpiresAt,
        Scopes = v.Scopes,
        Target = v.Target,
        Response = v.Response,
    };
}

[GenerateSerializer, Alias("connection.probe-result")]
internal struct ConnectionProbeResultSurrogate
{
    [Id(0)] public ConnectionProbeOutcome Outcome;
    [Id(1)] public string Detail;
}

[RegisterConverter]
internal sealed class ConnectionProbeResultSurrogateConverter : IConverter<ConnectionProbeResult, ConnectionProbeResultSurrogate>
{
    public ConnectionProbeResult ConvertFromSurrogate(in ConnectionProbeResultSurrogate s) => new(s.Outcome, s.Detail);
    public ConnectionProbeResultSurrogate ConvertToSurrogate(in ConnectionProbeResult v) => new() { Outcome = v.Outcome, Detail = v.Detail };
}

[GenerateSerializer, Alias("integration.registration.snapshot")]
internal struct IntegrationSnapshotSurrogate
{
    [Id(0)] public string IntegrationId;
    [Id(1)] public IntegrationStatus Status;
    [Id(2)] public string[] MissingFields;
    [Id(3)] public Dictionary<string, string> Settings;
    [Id(4)] public long Revision;
}

[RegisterConverter]
internal sealed class IntegrationSnapshotSurrogateConverter : IConverter<IntegrationSnapshot, IntegrationSnapshotSurrogate>
{
    public IntegrationSnapshot ConvertFromSurrogate(in IntegrationSnapshotSurrogate s) => new()
    {
        IntegrationId = s.IntegrationId ?? string.Empty,
        Status = s.Status,
        MissingFields = s.MissingFields ?? [],
        Settings = s.Settings ?? [],
        Revision = s.Revision,
    };

    public IntegrationSnapshotSurrogate ConvertToSurrogate(in IntegrationSnapshot v) => new()
    {
        IntegrationId = v.IntegrationId,
        Status = v.Status,
        MissingFields = v.MissingFields,
        Settings = v.Settings,
        Revision = v.Revision,
    };
}

[GenerateSerializer, Alias("integration.registration.configure")]
internal struct ConfigureIntegrationSurrogate
{
    [Id(0)] public Dictionary<string, string> Values;
}

[RegisterConverter]
internal sealed class ConfigureIntegrationSurrogateConverter : IConverter<ConfigureIntegration, ConfigureIntegrationSurrogate>
{
    public ConfigureIntegration ConvertFromSurrogate(in ConfigureIntegrationSurrogate s) => new() { Values = s.Values ?? [] };
    public ConfigureIntegrationSurrogate ConvertToSurrogate(in ConfigureIntegration v) => new() { Values = v.Values };
}

[GenerateSerializer, Alias("integration.registration.released")]
internal struct ReleasedIntegrationSurrogate
{
    [Id(0)] public Dictionary<string, string> Values;
    [Id(1)] public IntegrationSnapshot Snapshot;
}

[RegisterConverter]
internal sealed class ReleasedIntegrationSurrogateConverter : IConverter<ReleasedIntegration, ReleasedIntegrationSurrogate>
{
    public ReleasedIntegration ConvertFromSurrogate(in ReleasedIntegrationSurrogate s) => new() { Values = s.Values ?? [], Snapshot = s.Snapshot ?? new() };
    public ReleasedIntegrationSurrogate ConvertToSurrogate(in ReleasedIntegration v) => new() { Values = v.Values, Snapshot = v.Snapshot };
}
