using System.Collections.Concurrent;
using System.Text.Json;
using IntoChat.Provisioning.Software;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Connectors.Http;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Tools;
using IntoChat.Software;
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
    IConfiguration? configuration = null,
    TimeProvider? clock = null) : ISoftwareMcpToolProvider, IAsyncDisposable
{
    public const string HttpClientName = "IntoChat.Provisioning.Mcp";
    private static readonly TimeSpan ToolCacheTtl = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan FailureBackoffTtl = TimeSpan.FromSeconds(60);

    private readonly IEgress _egress = egress ?? throw new ArgumentNullException(nameof(egress));
    private readonly ISoftwareRegistry? _registry = registry;
    private readonly McpVaultSecretResolver? _vaultSecretResolver = vaultSecretResolver;
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly IReadOnlyDictionary<SoftwareId, SoftwareDescriptor> _compiled =
        (compiledDescriptors ?? [])
            .GroupBy(static d => d.Id)
            .ToDictionary(static g => g.Key, static g => g.Last());
    private readonly ConcurrentDictionary<string, McpClient> _clients = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, CachedToolList> _toolCache = new(StringComparer.Ordinal);

    private sealed record CachedToolList(IReadOnlyList<SoftwareMcpToolInfo> Tools, DateTimeOffset ExpiresAt);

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
        var useCache = authHeaders is null || authHeaders.Count == 0;
        var brainKey = OrleansCallerAmbient.Instance.Current?.Brain.Value ?? "default";
        var cacheKey = $"{brainKey}:{descriptor.Id.FullName}";

        if (useCache
            && _toolCache.TryGetValue(cacheKey, out var cached)
            && _clock.GetUtcNow() < cached.ExpiresAt)
        {
            return cached.Tools;
        }

        IReadOnlyDictionary<string, string>? effectiveHeaders = authHeaders;
        if (useCache)
        {
            if (mcp.Transport is SoftwareMcpTransport.StreamableHttp or SoftwareMcpTransport.Sse)
            {
                var (ready, resolvedHeaders) = await TryResolveRequiredHttpSecretsAsync(mcp, ct).ConfigureAwait(false);
                if (!ready)
                {
                    _toolCache[cacheKey] = new CachedToolList([], _clock.GetUtcNow() + FailureBackoffTtl);
                    return [];
                }

                effectiveHeaders = resolvedHeaders;
            }
            else if (mcp.Transport == SoftwareMcpTransport.Stdio && !IsExecutableAvailable(mcp.CommandOrEndpoint))
            {
                _toolCache[cacheKey] = new CachedToolList([], _clock.GetUtcNow() + FailureBackoffTtl);
                return [];
            }
        }

        try
        {
            var client = await GetOrConnectAsync(descriptor, mcp, effectiveHeaders, ct).ConfigureAwait(false);
            var tools = await client.ListToolsAsync(cancellationToken: ct).ConfigureAwait(false);
            IReadOnlyList<SoftwareMcpToolInfo> mapped =
            [
                .. tools.Select(static t => new SoftwareMcpToolInfo(
                    t.Name,
                    t.Description ?? string.Empty,
                    t.JsonSchema.ValueKind == JsonValueKind.Undefined ? "{}" : t.JsonSchema.GetRawText())),
            ];

            if (useCache)
            {
                _toolCache[cacheKey] = new CachedToolList(mapped, _clock.GetUtcNow() + ToolCacheTtl);
            }

            return mapped;
        }
        catch (Exception ex) when (useCache && ex is not OperationCanceledException)
        {
            _ = ex;
            _toolCache[cacheKey] = new CachedToolList([], _clock.GetUtcNow() + FailureBackoffTtl);
            throw;
        }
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
        foreach (var k in _toolCache.Keys.Where(k => string.Equals(k, softwareId, StringComparison.Ordinal) || k.EndsWith($":{softwareId}", StringComparison.Ordinal)).ToArray())
        {
            _toolCache.TryRemove(k, out _);
        }

        foreach (var k in _clients.Keys.Where(k => string.Equals(k, softwareId, StringComparison.Ordinal) || k.EndsWith($":{softwareId}", StringComparison.Ordinal)).ToArray())
        {
            if (_clients.TryRemove(k, out var client))
            {
                await client.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private SoftwareDescriptor ResolveDescriptor(SoftwareId softwareId)
    {
        if (_compiled.TryGetValue(softwareId, out var compiled))
        {
            return compiled;
        }

        if (_registry?.Find(softwareId) is { } discovered)
        {
            return discovered;
        }

        throw new KeyNotFoundException($"Software '{softwareId}' is not registered.");
    }

    private async ValueTask<(bool Ready, IReadOnlyDictionary<string, string>? Headers)> TryResolveRequiredHttpSecretsAsync(
        SoftwareMcp mcp,
        CancellationToken ct)
    {
        if (mcp.EnvironmentSecrets is null || mcp.EnvironmentSecrets.Count == 0)
        {
            return (true, null);
        }

        string? bearerToken = null;
        foreach (var (_, rawRef) in mcp.EnvironmentSecrets)
        {
            if (string.IsNullOrWhiteSpace(rawRef))
            {
                continue;
            }

            var trimmed = rawRef.Trim();
            if (!trimmed.StartsWith("vault:", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (_vaultSecretResolver is null)
            {
                return (false, null);
            }

            var secretKey = trimmed["vault:".Length..].Trim();
            if (string.IsNullOrEmpty(secretKey))
            {
                return (false, null);
            }

            var resolved = await _vaultSecretResolver(secretKey, ct).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(resolved))
            {
                return (false, null);
            }

            bearerToken ??= resolved;
        }

        if (string.IsNullOrWhiteSpace(bearerToken))
        {
            return (true, null);
        }

        return (true, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Authorization"] = $"Bearer {bearerToken}",
        });
    }

    private static bool IsExecutableAvailable(string command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return false;
        }

        var trimmed = command.Trim();
        if (Path.IsPathRooted(trimmed) || trimmed.Contains(Path.DirectorySeparatorChar) || trimmed.Contains(Path.AltDirectorySeparatorChar))
        {
            return File.Exists(trimmed);
        }

        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathEnv))
        {
            return false;
        }

        var extensions = OperatingSystem.IsWindows()
            ? (Environment.GetEnvironmentVariable("PATHEXT") ?? ".EXE;.CMD;.BAT;.COM")
                .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : [string.Empty];

        var hasExtension = Path.HasExtension(trimmed);
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var basePath = Path.Combine(dir, trimmed);
            if (hasExtension)
            {
                if (File.Exists(basePath))
                {
                    return true;
                }

                continue;
            }

            foreach (var ext in extensions)
            {
                if (File.Exists(basePath + ext))
                {
                    return true;
                }
            }
        }

        return false;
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
        var brainKey = OrleansCallerAmbient.Instance.Current?.Brain.Value ?? "default";
        var key = $"{brainKey}:{descriptor.Id.FullName}";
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
