using Orleans.Concurrency;
using System.Text;
using System.Text.Json.Serialization;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Secrets;
using IntoChat.Contracts;

namespace IntoChat.Sdk.Connectors.Connections;

[JsonConverter(typeof(JsonStringEnumConverter<ConnectionStatus>))]
public enum ConnectionStatus
{
    Connected = 0,
    Expired = 1,
    Failing = 2,
    Disconnected = 3,
}

[NeuronAlias("connection"), ConnectionContract]
public interface IConnection
{
    [ReadOnly] Task<ConnectionView> Read();
    Task<ConnectionView> Connect(string authMethodId, string value);
    Task<ConnectionView> Probe();
    Task Disconnect();

    [Internal] Task<ConnectionView> Adopt(string authMethodId, string? account);

    [Internal] Task<Dictionary<string, SealedSecret>> ExportFor(string brainId);

    [Internal] Task<ConnectionView> Import(string authMethodId, string? account, Dictionary<string, SealedSecret> secrets, ConnectionStatus status, string? detail);

    [Internal] Task ShareInto(string brainId, string app);

    [Internal, AlwaysInterleave] Task<bool> IsSharedInto(string brainId, string app);

    [Internal] Task UnshareFrom(string brainId, string app);

    [Internal] Task ShareWith(string principalId);

    [Internal, AlwaysInterleave] Task<bool> IsSharedWith(string principalId);

    [Internal] Task UnshareWith(string principalId);
}

[NeuronAlias("connection.inbound"), ConnectionContract]
public interface IConnectionInbound
{
    Task<ConnectionView> AcceptGrant(OAuthGrant grant);
}

public sealed record ConnectionView(
    string ConnectorId,
    string ConnectionId,
    string AuthMethodId,
    ConnectionStatus Status,
    string? Account,
    DateTimeOffset? ExpiresAt,
    DateTimeOffset? LastProbedAt,
    string? Detail);

public sealed record OAuthGrant(
    string AuthMethodId,
    string AccessToken,
    string? RefreshToken,
    DateTimeOffset? ExpiresAt,
    string Scopes,
    string? Target,
    string Response)
{
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Record PrintMembers override signature.")]
    private bool PrintMembers(StringBuilder builder) => builder.Append("<redacted>") is not null;
}

public sealed record Credential(string Value, string? Refresh)
{
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Record PrintMembers override signature.")]
    private bool PrintMembers(StringBuilder builder) => builder.Append("<redacted>") is not null;
}

public enum ConnectionProbeOutcome { Connected = 0, Expired = 1, Failing = 2 }

public sealed record ConnectionProbeResult(ConnectionProbeOutcome Outcome, string Detail)
{
    public static ConnectionProbeResult Connected(string detail = "The connector probe succeeded.") => new(ConnectionProbeOutcome.Connected, detail);
    public static ConnectionProbeResult Expired(string detail) => new(ConnectionProbeOutcome.Expired, detail);
    public static ConnectionProbeResult Failing(string detail) => new(ConnectionProbeOutcome.Failing, detail);
}

public interface IBrainOwnerDispatch
{
    Task<bool> RunAsync(string brainId, string originKey, Func<Task> work, object? trace = null,
        CancellationToken cancellationToken = default);
}
