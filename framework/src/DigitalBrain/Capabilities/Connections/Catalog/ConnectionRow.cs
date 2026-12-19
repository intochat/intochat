namespace DigitalBrain.Capabilities.Connections.Catalog;

public sealed record ConnectionRow(
    string Key,
    string ConnectorId,
    string ConnectionId,
    string DisplayName,
    string? Subtitle,
    ConnectionStatus Status,
    string? Detail,
    int ToolCount,
    ConnectionKind Kind,
    string[] Provides,
    DateTimeOffset? LastProbedAt);

[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<ConnectionKind>))]
public enum ConnectionKind
{
    Account = 0,
    ToolServer = 1,
}

public sealed record ConnectorOfferRow(
    string Id,
    string DisplayName,
    string? Subtitle,
    bool HasNeuron,
    AuthMethodRow[] AuthMethods,
    string? ExistingConnectionId,
    ConnectionStatus? ExistingStatus);

public sealed record AuthMethodRow(
    string Id,
    string DisplayName,
    string Kind,
    bool Ready,
    string? NotReadyReason);

public sealed record ConnectionsView(ConnectionRow[] Rows, ConnectorOfferRow[] Offers);
