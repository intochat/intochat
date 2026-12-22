using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Integrations;
using Orleans;

namespace IntoChat.OS.Host.Runtime.Serialization;

[GenerateSerializer, Alias("brain.residency")]
internal struct BrainResidencySurrogate
{
    [Id(0)] public bool IsEphemeral;
    [Id(1)] public int MaxMemoryBytes;
    [Id(2)] public TimeSpan IdleTtl;
    [Id(3)] public int MaxTrialTurns;
    [Id(4)] public string? OwnerPrincipalId;
}

[RegisterConverter]
internal sealed class BrainResidencySurrogateConverter : IConverter<BrainResidency, BrainResidencySurrogate>
{
    public BrainResidency ConvertFromSurrogate(in BrainResidencySurrogate surrogate)
        => surrogate.IsEphemeral
            ? new BrainResidency.Ephemeral(
                surrogate.MaxMemoryBytes > 0 ? surrogate.MaxMemoryBytes : BrainResidency.Ephemeral.DefaultMaxMemoryBytes,
                surrogate.IdleTtl,
                surrogate.MaxTrialTurns)
            : string.IsNullOrWhiteSpace(surrogate.OwnerPrincipalId)
                ? null!
                : new BrainResidency.Persistent(surrogate.OwnerPrincipalId);

    public BrainResidencySurrogate ConvertToSurrogate(in BrainResidency value) => value switch
    {
        null => default,
        BrainResidency.Ephemeral ephemeral => new()
        {
            IsEphemeral = true,
            MaxMemoryBytes = ephemeral.MaxMemoryBytes,
            IdleTtl = ephemeral.IdleTtl,
            MaxTrialTurns = ephemeral.MaxTrialTurns,
        },
        BrainResidency.Persistent persistent => new() { IsEphemeral = false, OwnerPrincipalId = persistent.OwnerPrincipalId },
        _ => throw new InvalidOperationException($"Unknown residency type {value.GetType().Name}."),
    };
}

[RegisterConverter]
internal sealed class EphemeralBrainResidencySurrogateConverter : IConverter<BrainResidency.Ephemeral, BrainResidencySurrogate>
{
    public BrainResidency.Ephemeral ConvertFromSurrogate(in BrainResidencySurrogate surrogate)
        => !surrogate.IsEphemeral && surrogate.MaxMemoryBytes <= 0
            ? null!
            : new(
                surrogate.MaxMemoryBytes > 0 ? surrogate.MaxMemoryBytes : BrainResidency.Ephemeral.DefaultMaxMemoryBytes,
                surrogate.IdleTtl,
                surrogate.MaxTrialTurns);

    public BrainResidencySurrogate ConvertToSurrogate(in BrainResidency.Ephemeral value)
        => value is null
            ? default
            : new() { IsEphemeral = true, MaxMemoryBytes = value.MaxMemoryBytes, IdleTtl = value.IdleTtl, MaxTrialTurns = value.MaxTrialTurns };
}

[RegisterConverter]
internal sealed class PersistentBrainResidencySurrogateConverter : IConverter<BrainResidency.Persistent, BrainResidencySurrogate>
{
    public BrainResidency.Persistent ConvertFromSurrogate(in BrainResidencySurrogate surrogate)
        => string.IsNullOrWhiteSpace(surrogate.OwnerPrincipalId) ? null! : new(surrogate.OwnerPrincipalId);

    public BrainResidencySurrogate ConvertToSurrogate(in BrainResidency.Persistent value)
        => value is null ? default : new() { IsEphemeral = false, OwnerPrincipalId = value.OwnerPrincipalId };
}

[GenerateSerializer, Alias("brain.state")]
internal struct BrainStateSurrogate
{
    [Id(0)] public Owner Owner;
    [Id(1)] public DateTimeOffset CreatedAt;
    [Id(2)] public BrainResidency? Residency;
}

[RegisterConverter]
internal sealed class BrainStateSurrogateConverter : IConverter<BrainState, BrainStateSurrogate>
{
    public BrainState ConvertFromSurrogate(in BrainStateSurrogate surrogate) => new(surrogate.Owner, surrogate.CreatedAt) { Residency = surrogate.Residency };
    public BrainStateSurrogate ConvertToSurrogate(in BrainState value) => new() { Owner = value.Owner, CreatedAt = value.CreatedAt, Residency = value.Residency };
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
        ConnectorId = v.ConnectorId, ConnectionId = v.ConnectionId, AuthMethodId = v.AuthMethodId, Status = v.Status,
        Account = v.Account, ExpiresAt = v.ExpiresAt, LastProbedAt = v.LastProbedAt, Detail = v.Detail,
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
        AuthMethodId = v.AuthMethodId, AccessToken = v.AccessToken, RefreshToken = v.RefreshToken,
        ExpiresAt = v.ExpiresAt, Scopes = v.Scopes, Target = v.Target, Response = v.Response,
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
        IntegrationId = s.IntegrationId ?? string.Empty, Status = s.Status,
        MissingFields = s.MissingFields ?? [], Settings = s.Settings ?? [], Revision = s.Revision,
    };

    public IntegrationSnapshotSurrogate ConvertToSurrogate(in IntegrationSnapshot v) => new()
    {
        IntegrationId = v.IntegrationId, Status = v.Status, MissingFields = v.MissingFields, Settings = v.Settings, Revision = v.Revision,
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
