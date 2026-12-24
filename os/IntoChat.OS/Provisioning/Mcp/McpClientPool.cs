using System.Collections.Concurrent;
using IntoChat.Capabilities.Http;
using IntoChat.Software;
using Microsoft.Extensions.AI;
using ModelContextProtocol.Client;

namespace IntoChat.Provisioning.Mcp;

public sealed class McpClientPool(
    IEgress egress,
    bool allowStdio = true) : IAsyncDisposable
{
    public const string HttpClientName = "IntoChat.Provisioning.Mcp";

    private readonly IEgress _egress = egress ?? throw new ArgumentNullException(nameof(egress));
    private readonly ConcurrentDictionary<string, McpClient> _clients = new(StringComparer.Ordinal);

    public bool AllowStdio { get; } = allowStdio;

    public async Task<IReadOnlyList<AITool>> GetToolsAsync(
        SoftwareDescriptor software,
        IReadOnlyDictionary<string, string>? authHeaders = null,
        IReadOnlySet<string>? allowedTools = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(software);
        var mcp = software.Mcp ?? throw new InvalidOperationException($"Software '{software.Id}' has no MCP endpoint.");
        var client = await GetOrConnectAsync(software.Id.FullName, mcp, authHeaders, ct).ConfigureAwait(false);
        var tools = await client.ListToolsAsync(cancellationToken: ct).ConfigureAwait(false);
        return allowedTools is null
            ? [.. tools]
            : [.. tools.Where(t => allowedTools.Contains(t.Name))];
    }

    public async Task EvictAsync(string softwareId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(softwareId);
        if (_clients.TryRemove(softwareId, out var client))
        {
            await client.DisposeAsync().ConfigureAwait(false);
        }
    }

    private async Task<McpClient> GetOrConnectAsync(
        string key,
        SoftwareMcp mcp,
        IReadOnlyDictionary<string, string>? authHeaders,
        CancellationToken ct)
    {
        if (_clients.TryGetValue(key, out var existing)) { return existing; }

        var transport = CreateTransport(key, mcp, authHeaders);
        var created = await McpClient.CreateAsync(transport, cancellationToken: ct).ConfigureAwait(false);
        if (_clients.TryAdd(key, created)) { return created; }
        await created.DisposeAsync().ConfigureAwait(false);
        return _clients[key];
    }

    internal IClientTransport CreateTransport(
        string key,
        SoftwareMcp mcp,
        IReadOnlyDictionary<string, string>? authHeaders) => mcp.Transport switch
    {
        SoftwareMcpTransport.StreamableHttp or SoftwareMcpTransport.Sse => new HttpClientTransport(
            new HttpClientTransportOptions
            {
                Endpoint = ValidateHttpEndpoint(mcp.CommandOrEndpoint),
                AdditionalHeaders = authHeaders is null ? null : new Dictionary<string, string>(authHeaders, StringComparer.OrdinalIgnoreCase),
            },
            _egress.Client(HttpClientName),
            ownsHttpClient: true),

        SoftwareMcpTransport.Stdio when AllowStdio => new StdioClientTransport(
            new StdioClientTransportOptions
            {
                Name = key,
                Command = mcp.CommandOrEndpoint,
                Arguments = [.. mcp.Arguments],
            }),

        SoftwareMcpTransport.Stdio => throw new NotSupportedException(
            $"Stdio MCP transport ('{key}') is disabled in this host."),

        _ => throw new NotSupportedException($"Unsupported MCP transport '{mcp.Transport}'."),
    };

    private static Uri ValidateHttpEndpoint(string url)
    {
        if (string.IsNullOrWhiteSpace(url)
            || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https")
            || !string.IsNullOrEmpty(uri.UserInfo))
        {
            throw new ArgumentException("An MCP HTTP endpoint must be an absolute http(s) URL without credentials.", nameof(url));
        }

        return uri;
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
