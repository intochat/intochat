using System.Collections.Concurrent;
using System.Text.Json;
using IntoChat.Sdk.Connectors.Http;
using IntoChat.Provisioning.Software;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Software;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Tools;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace IntoChat.Provisioning.Mcp;

public sealed class McpClientPool(
    IEgress egress,
    bool allowStdio = true,
    ISoftwareRegistry? registry = null,
    IEnumerable<SoftwareDescriptor>? compiledDescriptors = null,
    McpVaultSecretResolver? vaultSecretResolver = null,
    IConfiguration? configuration = null) : ISoftwareMcpToolProvider, IAsyncDisposable
{
    public const string HttpClientName = "IntoChat.Provisioning.Mcp";

    private readonly IEgress _egress = egress ?? throw new ArgumentNullException(nameof(egress));
    private readonly ISoftwareRegistry? _registry = registry;
    private readonly McpVaultSecretResolver? _vaultSecretResolver = vaultSecretResolver;
    private readonly IReadOnlyDictionary<SoftwareId, SoftwareDescriptor> _compiled =
        (compiledDescriptors ?? [])
            .GroupBy(static d => d.Id)
            .ToDictionary(static g => g.Key, static g => g.Last());
    private readonly ConcurrentDictionary<string, McpClient> _clients = new(StringComparer.Ordinal);

    public bool AllowStdio { get; } = allowStdio;

    public IReadOnlyList<SoftwareDescriptor> ListMcpSoftware()
    {
        var merged = new Dictionary<SoftwareId, SoftwareDescriptor>();
        if (_registry is not null)
        {
            foreach (var item in _registry.All)
            {
                if (IsMcpActive(item.Descriptor.Mcp))
                {
                    merged[item.Descriptor.Id] = item.Descriptor;
                }
            }
        }

        foreach (var (id, descriptor) in _compiled)
        {
            if (IsMcpActive(descriptor.Mcp))
            {
                merged[id] = descriptor;
            }
        }

        return [.. merged.Values.OrderBy(static d => d.Id.FullName, StringComparer.OrdinalIgnoreCase)];
    }

    private bool IsMcpActive(SoftwareMcp? mcp)
        => mcp is not null
            && (string.IsNullOrWhiteSpace(mcp.WorkingDirectoryConfigurationKey)
                || !string.IsNullOrWhiteSpace(configuration?[mcp.WorkingDirectoryConfigurationKey]));

    public async Task<IReadOnlyList<SoftwareMcpToolInfo>> ListToolsAsync(
        SoftwareId softwareId,
        IReadOnlyDictionary<string, string>? authHeaders = null,
        CancellationToken ct = default)
    {
        var descriptor = ResolveDescriptor(softwareId);
        var mcp = descriptor.Mcp ?? throw new InvalidOperationException($"Software '{softwareId}' has no MCP endpoint.");
        var client = await GetOrConnectAsync(descriptor, mcp, authHeaders, ct).ConfigureAwait(false);
        var tools = await client.ListToolsAsync(cancellationToken: ct).ConfigureAwait(false);
        return
        [
            .. tools.Select(static t => new SoftwareMcpToolInfo(
                t.Name,
                t.Description ?? string.Empty,
                t.JsonSchema.ValueKind == JsonValueKind.Undefined ? "{}" : t.JsonSchema.GetRawText())),
        ];
    }

    public async Task<SoftwareMcpCallResult> InvokeToolAsync(
        SoftwareId softwareId,
        string toolName,
        string argumentsJson = "{}",
        IReadOnlyDictionary<string, string>? authHeaders = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(toolName);
        var descriptor = ResolveDescriptor(softwareId);
        var mcp = descriptor.Mcp ?? throw new InvalidOperationException($"Software '{softwareId}' has no MCP endpoint.");
        var client = await GetOrConnectAsync(descriptor, mcp, authHeaders, ct).ConfigureAwait(false);

        var args = ParseArguments(argumentsJson);
        var response = await client.CallToolAsync(toolName, args, cancellationToken: ct).ConfigureAwait(false);
        var text = string.Join(
            '\n',
            response.Content.OfType<TextContentBlock>().Select(static b => b.Text));

        return response.IsError == true
            ? new SoftwareMcpCallResult(false, text, string.IsNullOrWhiteSpace(text) ? "MCP tool returned an error." : text)
            : new SoftwareMcpCallResult(true, text);
    }

    public async Task<IReadOnlyList<AITool>> GetToolsAsync(
        SoftwareDescriptor software,
        IReadOnlyDictionary<string, string>? authHeaders = null,
        IReadOnlySet<string>? allowedTools = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(software);
        var mcp = software.Mcp ?? throw new InvalidOperationException($"Software '{software.Id}' has no MCP endpoint.");
        var client = await GetOrConnectAsync(software, mcp, authHeaders, ct).ConfigureAwait(false);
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

    private SoftwareDescriptor ResolveDescriptor(SoftwareId softwareId)
    {
        if (_registry?.Find(softwareId) is { } discovered)
        {
            return discovered;
        }

        if (_compiled.TryGetValue(softwareId, out var compiled))
        {
            return compiled;
        }

        throw new KeyNotFoundException($"Software '{softwareId}' is not registered.");
    }

    private static Dictionary<string, object?> ParseArguments(string argumentsJson)
    {
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(argumentsJson))
        {
            return result;
        }

        using var doc = JsonDocument.Parse(argumentsJson);
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
        {
            return result;
        }

        foreach (var prop in doc.RootElement.EnumerateObject())
        {
            result[prop.Name] = prop.Value.ValueKind switch
            {
                JsonValueKind.String => prop.Value.GetString(),
                JsonValueKind.Number when prop.Value.TryGetInt64(out var l) => l,
                JsonValueKind.Number => prop.Value.GetDouble(),
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.Null => null,
                _ => prop.Value.Clone(),
            };
        }

        return result;
    }

    private async Task<McpClient> GetOrConnectAsync(
        SoftwareDescriptor descriptor,
        SoftwareMcp mcp,
        IReadOnlyDictionary<string, string>? authHeaders,
        CancellationToken ct)
    {
        var key = descriptor.Id.FullName;
        if (_clients.TryGetValue(key, out var existing)) { return existing; }

        var transport = await CreateTransportAsync(key, mcp, authHeaders, descriptor.AllowedEgressSniHosts, ct).ConfigureAwait(false);
        var created = await McpClient.CreateAsync(transport, cancellationToken: ct).ConfigureAwait(false);
        if (_clients.TryAdd(key, created)) { return created; }
        await created.DisposeAsync().ConfigureAwait(false);
        return _clients[key];
    }

    internal async Task<IClientTransport> CreateTransportAsync(
        string key,
        SoftwareMcp mcp,
        IReadOnlyDictionary<string, string>? authHeaders,
        IReadOnlyList<string>? allowedEgressSniHosts = null,
        CancellationToken ct = default) => mcp.Transport switch
    {
        SoftwareMcpTransport.StreamableHttp or SoftwareMcpTransport.Sse => new HttpClientTransport(
            new HttpClientTransportOptions
            {
                Endpoint = McpTransportSecurity.ValidateHttpEndpoint(mcp.CommandOrEndpoint, allowedEgressSniHosts, AllowStdio),
                AdditionalHeaders = await McpTransportSecurity.ResolveAuthHeadersAsync(authHeaders, _vaultSecretResolver, ct).ConfigureAwait(false),
            },
            _egress.Client(HttpClientName),
            ownsHttpClient: true),

        SoftwareMcpTransport.Stdio when AllowStdio => new StdioClientTransport(
            new StdioClientTransportOptions
            {
                Name = key,
                Command = mcp.CommandOrEndpoint,
                Arguments = [.. mcp.Arguments],
                WorkingDirectory = string.IsNullOrWhiteSpace(mcp.WorkingDirectoryConfigurationKey)
                    ? null
                    : configuration?[mcp.WorkingDirectoryConfigurationKey]?.Trim(),
            }),

        SoftwareMcpTransport.Stdio => throw new NotSupportedException(
            $"Stdio MCP transport ('{key}') is disabled in this host."),

        _ => throw new NotSupportedException($"Unsupported MCP transport '{mcp.Transport}'."),
    };

    public async ValueTask DisposeAsync()
    {
        foreach (var client in _clients.Values)
        {
            await client.DisposeAsync().ConfigureAwait(false);
        }
        _clients.Clear();
    }
}
