namespace DigitalBrain.Capabilities.Connections.Catalog;

using DigitalBrain.Capabilities.Connections.Requests;

public sealed record CatalogRow(
    string Key,
    string ConnectorId,
    string ConnectionId,
    ConnectionStatus Status,
    string? Account,
    DateTimeOffset? LastProbedAt)
{
    public string? DisplayName { get; init; }
    public string? Endpoint { get; init; }
    public int ToolCount { get; init; }
    public string? Detail { get; init; }
}

public sealed record ConnectionCatalog
{
    public CatalogRow[] Rows { get; init; } = [];

    public ConnectionRef[] Pending { get; init; } = [];

    public long Revision { get; init; }

    public string[] Order { get; init; } = [];

    public CatalogRow? RowOf(string key)
        => Rows.FirstOrDefault(r => string.Equals(r.Key, key, StringComparison.Ordinal));

    public ConnectionCatalog Put(CatalogRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        var existingIndex = Array.FindIndex(Rows, r => string.Equals(r.Key, row.Key, StringComparison.Ordinal));
        if (existingIndex >= 0)
        {
            var existing = Rows[existingIndex];
            if (existing == row)
            {
                return this;
            }

            var updated = (CatalogRow[])Rows.Clone();
            updated[existingIndex] = row;
            return this with { Rows = updated };
        }

        return this with { Rows = [.. Rows, row] };
    }

    public ConnectionCatalog Without(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var filtered = Rows.Where(r => !string.Equals(r.Key, key, StringComparison.Ordinal)).ToArray();
        return filtered.Length == Rows.Length ? this : this with { Rows = filtered };
    }

    public bool Resolved(string connectorId)
        => Rows.Any(r => string.Equals(r.ConnectorId, connectorId, StringComparison.Ordinal) && r.Status != ConnectionStatus.Disconnected);
}
