using System.Collections.Concurrent;
using Microsoft.Extensions.AI;
using ModelContextProtocol.Client;

namespace IntoChat.Modules.Mcp;

public sealed record McpServerSpec(
    string Id,
    Uri? Endpoint = null,
    string? Command = null,
    string[]? Arguments = null,
    string? WorkingDirectory = null,
    string? HeaderName = null,
    string? HeaderPrefix = null,
    string? AccessToken = null);

internal sealed class McpToolRegistry(McpClientSession session) : IAsyncDisposable
{
    private readonly ConcurrentDictionary<string, McpClient> _clients = new(StringComparer.Ordinal);

    public async Task<IReadOnlyList<AITool>> ConnectAsync(McpServerSpec spec, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var client = await GetOrConnectAsync(spec, ct).ConfigureAwait(false);
        var tools = await client.ListToolsAsync(cancellationToken: ct).ConfigureAwait(false);
        return [.. tools];
    }

    private async Task<McpClient> GetOrConnectAsync(McpServerSpec spec, CancellationToken ct)
    {
        if (_clients.TryGetValue(spec.Id, out var existing)) { return existing; }

        McpClient created;
        if (!string.IsNullOrWhiteSpace(spec.Command))
        {
            created = await session.CreateStdioClientAsync(
                spec.Id, spec.Command, spec.Arguments, spec.WorkingDirectory, ct).ConfigureAwait(false);
        }
        else if (spec.Endpoint is not null)
        {
            var headers = McpClientSession.BuildHeaders(spec.HeaderName, spec.HeaderPrefix, spec.AccessToken);
            created = await session.CreateClientAsync(spec.Endpoint, headers, ct).ConfigureAwait(false);
        }
        else
        {
            throw new ArgumentException($"MCP server '{spec.Id}' requires either Endpoint or Command.", nameof(spec));
        }

        if (_clients.TryAdd(spec.Id, created)) { return created; }
        await created.DisposeAsync().ConfigureAwait(false);
        return _clients[spec.Id];
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var client in _clients.Values)
        {
            await client.DisposeAsync().ConfigureAwait(false);
        }
        _clients.Clear();
    }
}
